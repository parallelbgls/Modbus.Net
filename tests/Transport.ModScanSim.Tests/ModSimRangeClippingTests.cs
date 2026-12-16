using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using ModCommon.Models;
using ModCommon.Services;
using Xunit;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     端到端：ModSim 从站**只应答已发布文档区间**，区间外回异常 02（字节级）。
    ///     这条走真实 TCP → <c>ProcessRequestAdu</c> 路径（不是纯 PDU 入口），
    ///     正是 ModSim32 在 <c>docs/modscansim-parity.md</c> §7 里被实测到的行为。
    ///     A18 对齐：FC03 不做 125 上限、
    ///     qty=0 回 <c>03 00</c>、unit≠文档 Device Id 一律 <c>83 02</c> 且应答 unit 原样回填。
    /// </summary>
    [Collection("modsim-tcp")]
    public class ModSimRangeClippingTests
    {
        private static int FreePort()
        {
            TcpListener probe = new(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        /// <summary>发一条请求，返回整帧应答（MBAP + PDU）。</summary>
        private static async Task<byte[]> ExchangeRawAsync(
            int port, byte unit, byte functionCode, int start, int quantity)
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
            byte[] mbap = [0x00, 0x01, 0x00, 0x00, 0x00, (byte)(pdu.Length + 1), unit];
            byte[] frame = [.. mbap, .. pdu];
            await stream.WriteAsync(frame, timeout.Token);

            byte[] header = new byte[7];
            await stream.ReadExactlyAsync(header, timeout.Token);
            int length = (header[4] << 8) | header[5];
            byte[] body = new byte[length - 1];
            await stream.ReadExactlyAsync(body, timeout.Token);
            return [.. header, .. body];
        }

        /// <summary>发一条 FC03 请求，返回应答 PDU（MBAP 之后的字节）。</summary>
        private static async Task<byte[]> ReadPduAsync(int port, byte functionCode, int start, int quantity) =>
            (await ExchangeRawAsync(port, 0x01, functionCode, start, quantity))[7..];

        [Fact]
        public async Task ReadsInsideTheDocumentRange_ServeTheStoredValue()
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.DataStore.HoldingRegisters[599] = 0x1234;
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 599, 5)]);
            await sim.StartAsync(port);

            byte[] pdu = await ReadPduAsync(port, 0x03, 599, 1);

            Assert.Equal(0x03, pdu[0]);
            Assert.Equal(0x12, pdu[2]);
            Assert.Equal(0x34, pdu[3]);
        }

        [Theory]
        [InlineData(598)]   // start - 1
        [InlineData(604)]   // start + length
        [InlineData(0)]
        public async Task ReadsOutsideTheDocumentRange_ReturnException02(int address)
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 599, 5)]);
            await sim.StartAsync(port);

            byte[] pdu = await ReadPduAsync(port, 0x03, address, 1);

            Assert.Equal([0x83, 0x02], pdu);
        }

        /// <summary>
        ///     参考件实测 A18：
        ///     FC03 **不做** Modbus 125 寄存器上限；文档范围内 qty=124/125/126/200/500/1000 都回数据，
        ///     byte_count 单字节按 2·qty mod 256 回绕，MBAP length = 2·qty + 3。
        ///     docB = Address 0100 / Length 1000（线地址 99..1098）。
        /// </summary>
        [Theory]
        [InlineData(124, 0xF8)]
        [InlineData(125, 0xFA)]
        [InlineData(126, 0xFC)]
        [InlineData(200, 0x90)]
        [InlineData(500, 0xE8)]
        [InlineData(1000, 0xD0)]
        public async Task Fc03QuantityAbove125_WithinDocumentRange_ReturnsDataWithWrappedByteCount(int quantity, int expectedBoundedByteCount)
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.DataStore.HoldingRegisters[99] = 0x1234;
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 99, 1000)]);
            await sim.StartAsync(port);

            byte[] raw = await ExchangeRawAsync(port, 0x01, 0x03, 99, quantity);

            int mbapLength = (raw[4] << 8) | raw[5];
            Assert.Equal((2 * quantity) + 3, mbapLength);
            Assert.Equal(raw.Length, 6 + mbapLength);

            byte[] pdu = raw[7..];
            Assert.Equal(0x03, pdu[0]);
            Assert.Equal((byte)expectedBoundedByteCount, pdu[1]);
            Assert.Equal(2 + (2 * quantity), pdu.Length);
            Assert.Equal(0x12, pdu[2]);
            Assert.Equal(0x34, pdu[3]);
        }

        /// <summary>
        ///     参考件实测 A18：qty=0 不报错，回 <c>03 00</c>（byte_count=0，正常空数据）。
        /// </summary>
        [Fact]
        public async Task Fc03QuantityZero_ReturnsEmptyData_NotAnException()
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 99, 1000)]);
            await sim.StartAsync(port);

            byte[] raw = await ExchangeRawAsync(port, 0x01, 0x03, 99, 0);

            Assert.Equal(3, (raw[4] << 8) | raw[5]);
            Assert.Equal([0x03, 0x00], raw[7..]);
        }

        /// <summary>
        ///     参考件实测 A18：唯一的检查是**文档地址范围**；尾部越界回 02，绝不回 03
        ///     （docB: addr99 qty1001、addr1098 qty2、addr1099 qty1、addr0 qty1000 全是 02）。
        /// </summary>
        [Theory]
        [InlineData(99, 1001)]
        [InlineData(1098, 2)]
        [InlineData(1099, 1)]
        [InlineData(0, 1000)]
        [InlineData(0, 126)]
        public async Task ReadsBeyondTheDocumentRange_ReturnException02_NeverException03(int start, int quantity)
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 99, 1000)]);
            await sim.StartAsync(port);

            byte[] pdu = await ReadPduAsync(port, 0x03, start, quantity);

            Assert.Equal([0x83, 0x02], pdu);
        }

        /// <summary>
        ///     qty=126 在短文档（len 5）里是**尾越界**而不是数量非法 → 02（A18：全程从未出现异常 03）。
        /// </summary>
        [Fact]
        public async Task QuantityAboveTheShortDocumentLength_ReturnsException02()
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 599, 5)]);
            await sim.StartAsync(port);

            byte[] pdu = await ReadPduAsync(port, 0x03, 599, 126);

            Assert.Equal([0x83, 0x02], pdu);
        }

        [Fact]
        public async Task CoilsWithoutACoilDocument_ReturnException02()
        {
            // 只开 holding 文档 ⇒ FC01 一律 02（实测：01 81 02）。
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 599, 5)]);
            await sim.StartAsync(port);

            byte[] pdu = await ReadPduAsync(port, 0x01, 599, 1);

            Assert.Equal([0x81, 0x02], pdu);
        }

        [Fact]
        public async Task TwoDocuments_ServeTheUnionOnly()
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.DataStore.HoldingRegisters[99] = 0x0001;
            sim.DataStore.HoldingRegisters[299] = 0x0002;
            sim.PublishDocuments(
            [
                new SlaveRange(PointType.HoldingRegister, 1, 99, 100),
                new SlaveRange(PointType.HoldingRegister, 1, 299, 100),
            ]);
            await sim.StartAsync(port);

            Assert.Equal(0x01, (await ReadPduAsync(port, 0x03, 99, 1))[3]);
            Assert.Equal(0x02, (await ReadPduAsync(port, 0x03, 299, 1))[3]);
            Assert.Equal([0x83, 0x02], await ReadPduAsync(port, 0x03, 199, 1));  // 两文档之间的空洞
        }

        [Fact]
        public async Task RepublishingTheRange_MovesTheAnswerWindow()
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 599, 5)]);
            await sim.StartAsync(port);

            Assert.Equal(0x03, (await ReadPduAsync(port, 0x03, 599, 1))[0]);

            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 1000, 5)]);

            Assert.Equal([0x83, 0x02], await ReadPduAsync(port, 0x03, 599, 1));
            Assert.Equal(0x03, (await ReadPduAsync(port, 0x03, 1000, 1))[0]);
        }

        /// <summary>
        ///     参考件实测 A18 §二：TCP 从站不对 unit id 静默过滤 —— 任何 unit 都回一帧，
        ///     应答 MBAP 的 unit 字段**原样回填**请求的 unit。
        /// </summary>
        [Theory]
        [InlineData(73)]
        [InlineData(255)]
        [InlineData(2)]
        public async Task UnitNotMatchingDocumentDeviceId_ReturnsException02_AndEchoesTheRequestedUnit(byte unit)
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.DataStore.HoldingRegisters[99] = 0x1234;
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 99, 100)]);
            await sim.StartAsync(port);

            byte[] valid = await ExchangeRawAsync(port, unit, 0x03, 99, 1);
            byte[] wrongAddress = await ExchangeRawAsync(port, unit, 0x03, 0, 1);
            byte[] wrongQuantity = await ExchangeRawAsync(port, unit, 0x03, 99, 2);

            foreach (byte[] raw in new[] { valid, wrongAddress, wrongQuantity })
            {
                Assert.Equal(unit, raw[6]);
                Assert.Equal([0x83, 0x02], raw[7..]);
            }
        }

        /// <summary>
        ///     A18 §二：unit == 文档 Device Id（1）或 unit == 0 都回正常 FC03 数据，unit 原样回填。
        /// </summary>
        [Theory]
        [InlineData((byte)1)]
        [InlineData((byte)0)]
        public async Task UnitMatchingDocumentDeviceIdOrZero_ServesData_AndEchoesUnit(byte unit)
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.DataStore.HoldingRegisters[99] = 0x1234;
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 99, 100)]);
            await sim.StartAsync(port);

            byte[] raw = await ExchangeRawAsync(port, unit, 0x03, 99, 1);

            Assert.Equal(unit, raw[6]);
            Assert.Equal([0x03, 0x02, 0x12, 0x34], raw[7..]);
        }

        /// <summary>A18 §二：unit 过滤优先于 qty=0 —— 错 unit 仍回 02。</summary>
        [Fact]
        public async Task WrongUnitWithZeroQuantity_StillReturnsException02()
        {
            int port = FreePort();
            await using ModSimEngine sim = new();
            sim.PublishDocuments([new SlaveRange(PointType.HoldingRegister, 1, 99, 100)]);
            await sim.StartAsync(port);

            byte[] raw = await ExchangeRawAsync(port, 73, 0x03, 99, 0);

            Assert.Equal(73, raw[6]);
            Assert.Equal([0x83, 0x02], raw[7..]);
        }
    }
}
