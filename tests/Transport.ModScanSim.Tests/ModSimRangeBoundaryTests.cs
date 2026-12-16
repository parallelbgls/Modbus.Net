using System;
using System.IO.Ports;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using ModCommon.Models;
using ModCommon.Services;
using Transport;
using Transport.Configuration;
using Xunit;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     P4 验收的「区间边界三探针」：文档 <c>Start=599 / Length=5</c> 时，
    ///     wire 598 与 604 必须回异常 02，599 与 603（首尾两格）必须正常应答。
    ///     同时锁住「没有对应文档的功能码一律拒」——FC04 无输入寄存器文档时是 <c>01 84 02</c>
    ///     （与 FC01 的 <c>01 81 02</c> 同一语义、不同功能码）。
    /// </summary>
    /// <remarks>
    ///     TCP 段走真实 socket（MBAP + PDU 整帧），RTU 段走真串口对（COM6 从站 / COM5 主站）
    ///     并断言 CRC —— 只比 PDU 会漏掉成帧层的错误。串口段依赖 com0com，端口不存在时跳过。
    /// </remarks>
    [Collection("modsim-tcp")]
    public class ModSimRangeBoundaryTests
    {
        private const int DocStart = 599;
        private const int DocLength = 5;
        private const int DocEndInclusive = DocStart + DocLength - 1; // 603

        private const string RtuSlavePort = "COM6";
        private const string RtuMasterPort = "COM5";

        private static bool HasSerialPair
        {
            get
            {
                string[] names = SerialPort.GetPortNames();
                return names.Contains(RtuSlavePort) && names.Contains(RtuMasterPort);
            }
        }

        // ── TCP: boundary probes on the real socket path ────────────────

        [Theory]
        [InlineData(DocStart - 1)]        // 598 — one before the window
        [InlineData(DocStart)]
        [InlineData(DocEndInclusive)]     // 603 — last cell inside
        [InlineData(DocEndInclusive + 1)] // 604 — one past the window
        public async Task Tcp_BoundaryProbe_AnswersExactlyInsideTheWindow(int address)
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.DataStore.HoldingRegisters[address] = 0x4242;
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, DocStart, DocLength)]);
            await sim.StartAsync(port);

            byte[] pdu = await ReadPduAsync(port, 0x03, address, 1);
            bool inside = address >= DocStart && address <= DocEndInclusive;

            if (inside)
            {
                Assert.Equal([0x03, 0x02, 0x42, 0x42], pdu);
            }
            else
            {
                Assert.Equal([0x83, 0x02], pdu);
            }
        }

        /// <summary>窗口跨越右界：起始在界内、长度顶出去 ⇒ 整条请求按 02 拒（不部分应答）。</summary>
        [Fact]
        public async Task Tcp_QuantityStraddlingTheRightEdge_IsRejectedWholesale()
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, DocStart, DocLength)]);
            await sim.StartAsync(port);

            byte[] pdu = await ReadPduAsync(port, 0x03, DocEndInclusive, 2);

            Assert.Equal([0x83, 0x02], pdu);
        }

        /// <summary>
        ///     没有输入寄存器文档 ⇒ FC04 回 <c>01 84 02</c>（功能码 + 0x80 的异常帧），
        ///     与「没有线圈文档时 FC01 回 01 81 02」是同一判据的不同功能码。
        /// </summary>
        [Fact]
        public async Task Tcp_Fc04WithoutAnInputRegisterDocument_Returns_01_84_02()
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, DocStart, DocLength)]);
            await sim.StartAsync(port);

            byte[] pdu = await ReadPduAsync(port, 0x04, DocStart, 1);

            Assert.Equal([0x84, 0x02], pdu);
        }

        // ── RTU: same probes over the real serial pair, CRC included ────

        [Theory]
        [InlineData(DocStart - 1)]
        [InlineData(DocStart)]
        [InlineData(DocEndInclusive)]
        [InlineData(DocEndInclusive + 1)]
        public async Task Rtu_BoundaryProbe_AnswersExactlyInsideTheWindow(int address)
        {
            if (!HasSerialPair) return;

            await using ModSimEngine sim = new();
            sim.DataStore.HoldingRegisters[address] = 0x4242;
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, DocStart, DocLength)]);
            Assert.True(await sim.TryStartSerialAsync(RtuSlavePort, 9600, 1), sim.LastError);

            ComTransport transport = new(new ComTransportOptions
            {
                PortName = RtuMasterPort,
                BaudRate = 9600,
                DataBits = 8,
                Parity = Parity.None,
                StopBits = StopBits.One,
                // 虚拟串口对偶发抖动可能拖慢一次往返；e2e 只验帧内容/CRC，读窗口给足余量。
                ReadTimeoutMs = 10_000,
            });

            try
            {
                await transport.ConnectAsync();

                Transport.Modbus.Codec.ModbusRtuMSpecCodec codec = new();
                byte[] request = codec.Encode(new ProtocolRequest
                {
                    FunctionCode = 3,
                    SlaveAddress = 1,
                    StartAddress = address,
                    Quantity = 1,
                });

                byte[] response;
                {
                    await transport.SendAsync(request, CancellationToken.None);
                    byte[] buffer = new byte[transport.ReceiveCapacity];
                    int count = await transport.ReceiveAsync(buffer, CancellationToken.None);
                    response = buffer[..count];
                }
                bool inside = address >= DocStart && address <= DocEndInclusive;

                // Frame shape first: an exception answer is 5 bytes, a data answer 7.
                Assert.Equal(inside ? 7 : 5, response.Length);
                Assert.Equal(0x01, response[0]);
                Assert.Equal(inside ? 0x03 : 0x83, response[1]);

                if (inside)
                {
                    Assert.Equal([0x02, 0x42, 0x42], response[2..5]);
                }
                else
                {
                    Assert.Equal(0x02, response[2]);
                }

                // CRC over everything but the trailing two bytes must match the trailer,
                // otherwise the slave emitted a frame no real master would accept.
                ushort expected = Crc16Helper.Calculate(response, 0, response.Length - 2);
                ushort actual = (ushort)(response[^2] | (response[^1] << 8));
                Assert.Equal(expected, actual);
            }
            finally
            {
                await transport.DisconnectAsync();
                await transport.DisposeAsync();
                await sim.StopAsync();
            }
        }

        // ── helpers ────────────────────────────────────────────────────

        private static int FreePort()
        {
            TcpListener probe = new(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private static async Task<byte[]> ReadPduAsync(int port, byte functionCode, int start, int quantity)
        {
            using TcpClient client = new();
            using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(20));
            await client.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
            NetworkStream stream = client.GetStream();

            byte[] pdu =
            [
                functionCode,
                (byte)(start >> 8), (byte)(start & 0xFF),
                (byte)(quantity >> 8), (byte)(quantity & 0xFF),
            ];
            byte[] mbap = [0x00, 0x01, 0x00, 0x00, 0x00, (byte)(pdu.Length + 1), 0x01];
            byte[] frame = [.. mbap, .. pdu];
            await stream.WriteAsync(frame, timeout.Token);

            byte[] header = new byte[7];
            await stream.ReadExactlyAsync(header, timeout.Token);
            int length = (header[4] << 8) | header[5];
            byte[] body = new byte[length - 1];
            await stream.ReadExactlyAsync(body, timeout.Token);
            return body;
        }
    }
}
