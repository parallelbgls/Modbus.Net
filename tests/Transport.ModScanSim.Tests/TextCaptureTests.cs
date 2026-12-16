using ModCommon.Models;
using ModCommon.Services;
using ModScanSharp.ViewModels;
using Transport;
using Transport.Modbus.Codec;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     Setup ▸ Text Capture 的格式与落盘锁（parity §6）：每次查询追写一行、按当前显示格式、
    ///     错误写错误信息、**无回卷**、`Capture Off` 停止。行内格式无一手取证（§A A7）→ 采用
    ///     「值以单空格分隔、LF 结尾」并在实现处标为推断。
    /// </summary>
    public class TextCaptureTests
    {
        private static PollDefinition HoldingPoll(int length = 2) => new()
        {
            StartAddress = 100,
            Length = length,
            DeviceId = 1,
            PointType = PointType.HoldingRegister,
        };

        [Fact]
        public void FormatPollLine_FollowsTheCurrentDisplayFormat()
        {
            byte[] data = [0x00, 0x0A, 0x00, 0x14]; // registers 10, 20
            PollResultEventArgs success = new(HoldingPoll(), data, null);

            Assert.Equal("10 20", TextCaptureSink.FormatPollLine(success, DisplayFormat.Decimal, ByteOrder.BigEndian));
            Assert.Equal("000A 0014", TextCaptureSink.FormatPollLine(success, DisplayFormat.Hex, ByteOrder.BigEndian));
            Assert.Equal("0000000000001010 0000000000010100",
                TextCaptureSink.FormatPollLine(success, DisplayFormat.Binary, ByteOrder.BigEndian));
        }

        [Fact]
        public void FormatPollLine_FloatFormat_UsesTheReferenceFloatRendering()
        {
            byte[] data = [0x3F, 0x80, 0x00, 0x00, 0x40, 0x00, 0x00, 0x00]; // 1.0f, 2.0f
            PollResultEventArgs success = new(HoldingPoll(4), data, null);

            Assert.Equal("1.0000 2.0000",
                TextCaptureSink.FormatPollLine(success, DisplayFormat.Float, ByteOrder.BigEndian));
        }

        [Fact]
        public void FormatPollLine_BitArea_WritesOneBitPerPoint()
        {
            PollDefinition poll = new()
            {
                StartAddress = 100,
                Length = 8,
                DeviceId = 1,
                PointType = PointType.CoilStatus,
            };
            PollResultEventArgs success = new(poll, [0x05], null); // bit0 + bit2

            Assert.Equal("1 0 1 0 0 0 0 0",
                TextCaptureSink.FormatPollLine(success, DisplayFormat.Decimal, ByteOrder.BigEndian));
        }

        [Fact]
        public void FormatPollLine_FailedTransaction_WritesTheErrorMessageInsteadOfData()
        {
            PollResultEventArgs failure = new(HoldingPoll(), null, "Modbus exception 2");

            Assert.Equal("Modbus exception 2",
                TextCaptureSink.FormatPollLine(failure, DisplayFormat.Decimal, ByteOrder.BigEndian));
        }

        [Fact]
        public void Sink_AppendsLines_WithoutRollingOver()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-capture-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "capture.txt");
                File.WriteAllText(path, "OLD LINE\n");
                TextCaptureSink sink = new(path);

                sink.Append("10 20");
                sink.Append("Modbus exception 2");

                Assert.Equal("OLD LINE\n10 20\nModbus exception 2\n", File.ReadAllText(path));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public async Task ModScanViewModel_AppendsPerPoll_IncludesErrorLine_AndStopsOnCaptureOff()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-capture-vm-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "capture.txt");
                CaptureTransport transport = new();
                ModScanViewModel document = new(_ => (transport, new ModbusTcpMSpecCodec()));
                document.PollIntervalText = "60000";
                await document.ConnectCommand.ExecuteAsync(null);
                Assert.True(document.IsConnected, document.LastError);
                document.StopPollCommand.Execute(null);
                await Task.Delay(80);

                try
                {
                    Assert.True(document.StartTextCapture(path));
                    Assert.True(document.TextCapture);

                    // 第 1 行：成功查询（Decimal：10 20）。
                    Assert.True(await document.Engine.PollOnceAsync(HoldingPoll()));

                    // 第 2 行：异常应答 → 写错误信息。
                    transport.ResponsePdu = [0x83, 0x02];
                    Assert.False(await document.Engine.PollOnceAsync(HoldingPoll()));

                    Assert.Equal(["10 20", "Modbus exception 2"], File.ReadAllLines(path));

                    // Capture Off：停止追写。
                    document.StopTextCapture();
                    Assert.False(document.TextCapture);

                    transport.ResponsePdu = [0x03, 0x04, 0x00, 0x0A, 0x00, 0x14];
                    Assert.True(await document.Engine.PollOnceAsync(HoldingPoll()));
                    Assert.Equal(2, File.ReadAllLines(path).Length);

                    // 再次开启同一文件：续写不回卷。
                    Assert.True(document.StartTextCapture(path));
                    Assert.True(await document.Engine.PollOnceAsync(HoldingPoll()));
                    Assert.Equal(["10 20", "Modbus exception 2", "10 20"], File.ReadAllLines(path));
                    document.StopTextCapture();
                }
                finally
                {
                    document.DisconnectCommand.Execute(null);
                }
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>
    ///     Minimal ITransport double whose response PDU is fixed / switchable between polls
    ///     (echoes the MBAP transaction id/unit of the last request). Used by Text Capture
    ///     and Run Script view-model tests.
    /// </summary>
    internal sealed class CaptureTransport : ITransport
    {
        public List<byte[]> Sent { get; } = [];
        public byte[] ResponsePdu { get; set; } = [0x03, 0x04, 0x00, 0x0A, 0x00, 0x14];

        public string ConnectionToken => "capture-fixed";
        public bool IsConnected { get; private set; }
        public int ReceiveCapacity => 512;

        public Task ConnectAsync(CancellationToken ct = default)
        {
            IsConnected = true;
            return Task.CompletedTask;
        }

        public Task DisconnectAsync(CancellationToken ct = default)
        {
            IsConnected = false;
            return Task.CompletedTask;
        }

        public Task SendAsync(byte[] data, CancellationToken ct = default)
        {
            Sent.Add(data);
            return Task.CompletedTask;
        }

        public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            byte[] request = Sent.Count > 0 ? Sent[^1] : [];
            byte[] pdu = ResponsePdu;
            byte[] frame = new byte[7 + pdu.Length];
            if (request.Length >= 7)
            {
                frame[0] = request[0];
                frame[1] = request[1];
                frame[6] = request[6];
            }

            frame[4] = (byte)((pdu.Length + 1) >> 8);
            frame[5] = (byte)(pdu.Length + 1);
            pdu.CopyTo(frame.AsSpan(7));

            int n = Math.Min(frame.Length, buffer.Length);
            frame.AsMemory(0, n).CopyTo(buffer);
            return ValueTask.FromResult(n);
        }

        public ValueTask DisposeAsync()
        {
            IsConnected = false;
            return ValueTask.CompletedTask;
        }
    }
}
