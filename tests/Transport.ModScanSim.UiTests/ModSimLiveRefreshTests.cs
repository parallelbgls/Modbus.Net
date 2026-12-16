using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Headless.XUnit;
using ModSimSharp.ViewModels;
using ModSimSharp.Views;
using Xunit;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     从站视图跟随存储（P4 剩余项 1）：
    ///     远端主站写进 DataStore 后，参考件 ModSim32 立刻显示新值；复刻件先前停在
    ///     <c>&lt;00000&gt;</c>，因为只有本地编辑与 Auto Simulation 会触发重绘。
    ///     <para>
    ///         这里走真实 TCP 环回（裸 FC16，不经过任何 UI），再由 headless dispatcher
    ///         驱动重绘 —— 断言的是**渲染出来的行文本**，不是引擎内部状态。
    ///     </para>
    /// </summary>
    public class ModSimLiveRefreshTests
    {
        private static int FreePort()
        {
            TcpListener probe = new(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        /// <summary>裸 FC16 写入（环回、真实线格式），返回应答 PDU。</summary>
        private static async Task<byte[]> WriteRegistersAsync(int port, int start, params ushort[] values)
        {
            using TcpClient client = new();
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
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

        /// <summary>
        ///     Run one wire-level exchange without ever blocking the UI thread — the
        ///     headless rule from WindowSmokeHarness: wait by pumping, never by
        ///     <c>.GetAwaiter().GetResult()</c> on the test body's own thread.
        /// </summary>
        private static byte[] WriteRegistersOffUi(int port, int start, params ushort[] values)
        {
            Task<byte[]> write = Task.Run(() => WriteRegistersAsync(port, start, values));
            Assert.True(
                SmokeUi.PumpUntil(() => write.IsCompleted, 12_000),
                "FC16 exchange never completed — the slave did not answer");
            return write.GetAwaiter().GetResult();
        }

        [AvaloniaFact]
        public void RemoteFc16Write_RepaintsTheVisibleGrid()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            ModSimShellViewModel shell = (ModSimShellViewModel)window.DataContext!;
            try
            {
                ModSimViewModel document = shell.Documents[0];
                Assert.Equal("40001:<00000>", document.HoldingRegisters[0].Text);

                int port = FreePort();
                _ = document.StartOnPortAsync(port);
                Assert.True(SmokeUi.PumpUntil(() => document.IsRunning, 10_000), "slave server never started");

                byte[] pdu = WriteRegistersOffUi(port, 0, 16286, 0x1234);

                Assert.Equal(0x10, pdu[0]);
                Assert.True(
                    SmokeUi.PumpUntil(() => document.HoldingRegisters[0].Text.Contains("16286"), 5_000),
                    $"grid did not follow the remote write (cell = '{document.HoldingRegisters[0].Text}')");
                Assert.Equal("40001:<16286>", document.HoldingRegisters[0].Text);
                Assert.Equal("40002:<04660>", document.HoldingRegisters[1].Text);
            }
            finally
            {
                SmokeUi.DisposeEngines([() => shell.DisposeAsync().AsTask()]);
                SmokeUi.CloseModSim(window);
            }
        }

        /// <summary>
        ///     多文档共享一个引擎：一次远端写入必须落到**每一份**打开文档的网格上
        ///     （参考件每个子窗口都显示同一存储）。只刷活动文档会漏。
        /// </summary>
        [AvaloniaFact]
        public void RemoteWrite_RepaintsEveryOpenDocument()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            ModSimShellViewModel shell = (ModSimShellViewModel)window.DataContext!;
            try
            {
                ModSimViewModel first = shell.Documents[0];
                ModSimViewModel second = shell.NewDocumentCore();
                SmokeUi.Pump(4);

                int port = FreePort();
                _ = first.StartOnPortAsync(port);
                Assert.True(SmokeUi.PumpUntil(() => shell.IsRunning, 10_000), "slave server never started");

                byte[] pdu = WriteRegistersOffUi(port, 3, 991);

                Assert.Equal(0x10, pdu[0]);
                Assert.True(
                    SmokeUi.PumpUntil(() => first.HoldingRegisters[3].Text.Contains("00991"), 5_000),
                    $"first document did not repaint (cell = '{first.HoldingRegisters[3].Text}')");
                Assert.True(
                    SmokeUi.PumpUntil(() => second.HoldingRegisters[3].Text.Contains("00991"), 5_000),
                    $"second document did not repaint (cell = '{second.HoldingRegisters[3].Text}')");
                Assert.Equal("40004:<00991>", second.HoldingRegisters[3].Text);
            }
            finally
            {
                SmokeUi.DisposeEngines([() => shell.DisposeAsync().AsTask()]);
                SmokeUi.CloseModSim(window);
            }
        }
    }
}
