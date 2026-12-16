using ModCommon.Models;
using ModCommon.Services;
using Transport;
using Transport.Modbus.Codec;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     Setup ▸ Extended 的线级锁（parity §4.5）：Force Coils（FC15）/ Preset Regs（FC16）/
    ///     Mask Write（FC22）三条写路径各用**真实 MBAP 帧逐字节**比对（真 codec：ModbusTcpMSpecCodec）。
    /// </summary>
    public class ExtendedWriteFramesTests
    {
        [Fact]
        public async Task ForceCoils_SendsFC15_WithPackedBitmap()
        {
            ModbusEchoTransport transport = new();
            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusTcpMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig { UseTcp = true });

            await engine.WriteMultipleCoilsAsync(1, 0x0013,
                [true, false, true, true, false, false, false, false, true, false]);

            // MBAP(7) + FC15 + 起始地址(2) + 数量(2) + 字节数(1) + 位图(2)
            AssertFrame(transport.LastSent, [
                0x00, 0x01,             // 事务号（新 codec 从 1 起）
                0x00, 0x00,             // 协议号 = MODBUS
                0x00, 0x09,             // 长度 = unitId(1) + PDU(8)
                0x01,                   // unitId
                0x0F,                   // FC15 Force Multiple Coils
                0x00, 0x13,             // 起始地址 19
                0x00, 0x0A,             // 数量 10
                0x02,                   // 字节数 = 10 个线圈 → 2 字节
                0x0D,                   // 线圈 0/2/3 = ON，其余 OFF → 0b00001101
                0x01,                   // 线圈 8 = ON → 0x01
            ]);

            await engine.DisposeAsync();
        }

        [Fact]
        public async Task PresetRegs_SendsFC16_WithBigEndianRegisterWords()
        {
            ModbusEchoTransport transport = new();
            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusTcpMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig { UseTcp = true });

            await engine.WriteMultipleRegistersAsync(1, 0x0064, [0x1234, 0xABCD]);

            // MBAP(7) + FC16 + 起始地址(2) + 数量(2) + 字节数(1) + 值(4)
            AssertFrame(transport.LastSent, [
                0x00, 0x01,
                0x00, 0x00,
                0x00, 0x0B,             // 长度 = unitId(1) + PDU(10)
                0x01,
                0x10,                   // FC16 Preset Multiple Registers
                0x00, 0x64,             // 起始地址 100
                0x00, 0x02,             // 数量 2
                0x04,                   // 字节数 = 2 × 2
                0x12, 0x34,             // 寄存器 0（大端）
                0xAB, 0xCD,             // 寄存器 1（大端）
            ]);

            await engine.DisposeAsync();
        }

        [Fact]
        public async Task MaskWrite_SendsFC22_WithReferenceAddressAndBothMasks()
        {
            ModbusEchoTransport transport = new();
            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusTcpMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig { UseTcp = true });

            await engine.MaskWriteRegisterAsync(1, 0x0004, 0x00F2, 0x0025);

            // MBAP(7) + FC22 + referenceAddress(2) + andMask(2) + orMask(2)
            AssertFrame(transport.LastSent, [
                0x00, 0x01,
                0x00, 0x00,
                0x00, 0x08,             // 长度 = unitId(1) + PDU(7)
                0x01,
                0x16,                   // FC22 Mask Write Register
                0x00, 0x04,             // referenceAddress 4
                0x00, 0xF2,             // andMask 0x00F2
                0x00, 0x25,             // orMask 0x0025
            ]);

            await engine.DisposeAsync();
        }

        private static void AssertFrame(byte[]? actual, byte[] expected)
        {
            Assert.NotNull(actual);
            Assert.Equal(Convert.ToHexString(expected), Convert.ToHexString(actual!));
        }
    }

    /// <summary>
    ///     User Msg（Setup ▸ Extended ▸ User Msg）的引擎锁（parity §4.5）：
    ///     自定义命令串原样上线；**收满整个连接超时时间**（把连续到达的分片拼起来，
    ///     直到超时/传输层超时/空读）；**绝不计入** TxCount / RxCount / PollCount / ValidResponses。
    /// </summary>
    public class UserMsgEngineTests
    {
        [Fact]
        public async Task SendUserMessage_SendsTheRawCommand_AndCollectsUntilTimeout()
        {
            ScriptedTransport transport = new();
            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusTcpMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig { UseTcp = true });

            // 应答分两片到达，随后读窗口到点（TimeoutException）—— 两片都要拼进结果。
            transport.EnqueueResponse([0x01, 0x03, 0x02]);
            transport.EnqueueResponse([0x00, 0x0A]);
            transport.EnqueueTimeout();

            byte[] response = await engine.SendUserMessageAsync([0x01, 0x03, 0x00, 0x00, 0x00, 0x01]);

            Assert.Equal([0x01, 0x03, 0x00, 0x00, 0x00, 0x01], Assert.Single(transport.Sent));
            Assert.Equal([0x01, 0x03, 0x02, 0x00, 0x0A], response);

            // 🔴 不计入消息计数器（§4.5）。
            Assert.Equal(0, engine.TxCount);
            Assert.Equal(0, engine.RxCount);
            Assert.Equal(0, engine.PollCount);
            Assert.Equal(0, engine.ValidResponses);

            await engine.DisposeAsync();
        }

        [Fact]
        public async Task SendUserMessage_StopsOnEmptyRead()
        {
            ScriptedTransport transport = new();
            ModScanEngine engine = new(transportFactory: _ => (transport, new ModbusTcpMSpecCodec()));
            await engine.ConnectAsync(new ModScanConnectionConfig { UseTcp = true });

            transport.EnqueueResponse([0x01, 0x03, 0x02, 0x00, 0x0A]);

            byte[] response = await engine.SendUserMessageAsync([0x01, 0x03, 0x00, 0x00, 0x00, 0x01]);

            Assert.Equal([0x01, 0x03, 0x02, 0x00, 0x0A], response);
            Assert.Equal(0, engine.TxCount);
            Assert.Equal(0, engine.RxCount);
            await engine.DisposeAsync();
        }

        [Fact]
        public async Task SendUserMessage_WithoutConnection_Throws()
        {
            ModScanEngine engine = new();
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => engine.SendUserMessageAsync([0x01, 0x03]));
            await engine.DisposeAsync();
        }
    }
}
