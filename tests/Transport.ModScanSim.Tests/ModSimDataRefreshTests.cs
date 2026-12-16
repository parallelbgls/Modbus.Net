using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using ModCommon.Models;
using ModCommon.Services;
using Xunit;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     从站视图必须跟随存储（P4 剩余项 1）：参考件 ModSim32 在远端主站写入后
    ///     立刻显示新值，而复刻件只靠本地编辑/Auto Simulation 触发重绘，
    ///     远端 FC16 写进 DataStore 后网格仍停在旧值。
    ///     <para>
    ///         引擎因此观察已发布区间的存储快照，外部写入后发一次
    ///         <see cref="ModSimEngine.DataChanged" />；视图订阅它重绘。
    ///         这些用例只钉引擎侧的通知（不涉及 UI 线程），视图重绘由
    ///         Transport.ModScanSim.UiTests 的 headless 用例锁。
    ///     </para>
    /// </summary>
    [Collection("modsim-tcp")]
    public class ModSimDataRefreshTests
    {
        private static int FreePort()
        {
            TcpListener probe = new(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        /// <summary>发一条 FC16 请求，返回应答 PDU（MBAP 之后）。</summary>
        private static async Task<byte[]> WriteRegistersAsync(int port, int start, params ushort[] values)
        {
            using TcpClient client = new();
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(20));
            await client.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
            NetworkStream stream = client.GetStream();

            List<byte> pdu =
            [
                0x10,
                (byte)(start >> 8), (byte)(start & 0xFF),
                (byte)(values.Length >> 8), (byte)(values.Length & 0xFF),
                (byte)(values.Length * 2),
            ];
            foreach (ushort value in values)
            {
                pdu.Add((byte)(value >> 8));
                pdu.Add((byte)(value & 0xFF));
            }

            int length = pdu.Count + 1;
            byte[] frame = [0x00, 0x01, 0x00, 0x00, (byte)(length >> 8), (byte)(length & 0xFF), 0x01, .. pdu];
            await stream.WriteAsync(frame, timeout.Token);

            byte[] header = new byte[7];
            await stream.ReadExactlyAsync(header, timeout.Token);
            int bodyLength = (header[4] << 8) | header[5];
            byte[] body = new byte[bodyLength - 1];
            await stream.ReadExactlyAsync(body, timeout.Token);
            return body;
        }

        /// <summary>发一条 FC03 请求，返回应答 PDU（MBAP 之后）。</summary>
        private static async Task<byte[]> ReadRegistersAsync(int port, int start, int quantity)
        {
            using TcpClient client = new();
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(20));
            await client.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
            NetworkStream stream = client.GetStream();

            byte[] frame =
            [
                0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x01,
                0x03,
                (byte)(start >> 8), (byte)(start & 0xFF),
                (byte)(quantity >> 8), (byte)(quantity & 0xFF),
            ];
            await stream.WriteAsync(frame, timeout.Token);

            byte[] header = new byte[7];
            await stream.ReadExactlyAsync(header, timeout.Token);
            int bodyLength = (header[4] << 8) | header[5];
            byte[] body = new byte[bodyLength - 1];
            await stream.ReadExactlyAsync(body, timeout.Token);
            return body;
        }

        [Fact]
        public async Task RemoteFc16Write_RaisesDataChanged()
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 0, 100)]);

            TaskCompletionSource raised = new(TaskCreationOptions.RunContinuationsAsynchronously);
            sim.DataChanged += (_, _) => raised.TrySetResult();
            await sim.StartAsync(port);

            byte[] pdu = await WriteRegistersAsync(port, 0, 16286, 0x1234);

            Assert.Equal(0x10, pdu[0]);
            Assert.True(
                await WaitAsync(raised.Task, TimeSpan.FromSeconds(10)),
                "Remote FC16 write did not raise DataChanged within 2 s");
            Assert.Equal(16286, sim.GetHoldingRegister(0));
            Assert.Equal(0x1234, sim.GetHoldingRegister(1));
        }

        [Fact]
        public async Task RemoteFc05write_RaisesDataChanged()
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.PublishDocuments([new SlaveRange(PointType.CoilStatus, 1, 0, 100)]);

            TaskCompletionSource raised = new(TaskCreationOptions.RunContinuationsAsynchronously);
            sim.DataChanged += (_, _) => raised.TrySetResult();
            await sim.StartAsync(port);

            using TcpClient client = new();
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(20));
            await client.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
            NetworkStream stream = client.GetStream();
            byte[] frame = [0x00, 0x01, 0x00, 0x00, 0x00, 0x06, 0x01, 0x05, 0x00, 0x07, 0xFF, 0x00];
            await stream.WriteAsync(frame, timeout.Token);
            byte[] header = new byte[12];
            await stream.ReadExactlyAsync(header, timeout.Token);

            Assert.True(
                await WaitAsync(raised.Task, TimeSpan.FromSeconds(10)),
                "Remote FC05 write did not raise DataChanged within 2 s");
            Assert.True(sim.GetCoil(7));
        }

        /// <summary>
        ///     只读请求不改存储 ⇒ 不得发通知，否则主站 10 Hz 轮询会让从站每 100 ms
        ///     重绘 400 行（参考件只在值变化时重绘）。
        /// </summary>
        [Fact]
        public async Task ReadOnlyRequests_DoNotRaiseDataChanged()
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 0, 100)]);

            int raised = 0;
            sim.DataChanged += (_, _) => Interlocked.Increment(ref raised);
            await sim.StartAsync(port);

            for (int i = 0; i < 3; i++)
            {
                byte[] pdu = await ReadRegistersAsync(port, 0, 4);
                Assert.Equal(0x03, pdu[0]);
            }

            await Task.Delay(400);
            Assert.Equal(0, Volatile.Read(ref raised));
        }

        /// <summary>
        ///     本地编辑（Write Register 对话框 / 单元格提交）也走同一存储，
        ///     通知要一并覆盖，视图才不会因为“自己改的就不刷新”而漏掉格式重绘。
        /// </summary>
        [Fact]
        public async Task LocalEdit_RaisesDataChanged_WhileTheServerIsRunning()
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 0, 100)]);
            await sim.StartAsync(port);

            TaskCompletionSource raised = new(TaskCreationOptions.RunContinuationsAsynchronously);
            sim.DataChanged += (_, _) => raised.TrySetResult();

            sim.SetHoldingRegister(3, 4242);

            Assert.True(
                await WaitAsync(raised.Task, TimeSpan.FromSeconds(10)),
                "Local edit did not raise DataChanged within 2 s");
        }

        /// <summary>服务器停止后不再观察存储（参考件停在 STOPPED 时也不重绘）。</summary>
        [Fact]
        public async Task AfterStop_DataChangesAreNotObserved()
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 0, 100)]);
            await sim.StartAsync(port);
            await sim.StopAsync();

            int raised = 0;
            sim.DataChanged += (_, _) => Interlocked.Increment(ref raised);

            sim.SetHoldingRegister(5, 777);
            await Task.Delay(400);

            Assert.Equal(0, Volatile.Read(ref raised));
        }

        private static async Task<bool> WaitAsync(Task task, TimeSpan timeout)
        {
            Task finished = await Task.WhenAny(task, Task.Delay(timeout));
            return ReferenceEquals(finished, task);
        }
    }
}
