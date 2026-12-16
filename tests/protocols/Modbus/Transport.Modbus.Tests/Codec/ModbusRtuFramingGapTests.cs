using Transport.Modbus.Codec;
using Xunit;

namespace Transport.Modbus.Tests.Codec
{
    /// <summary>
    ///     RTU 响应定长表的**补齐面**：FC07 / 08 / 0B / 0C / 11 / 16 / 18 / 2B。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         缺口来源：上游 <c>ModbusRtuMessageCodec.calculateTotalMessageSize</c> 只覆盖
    ///         01-04/05/06/0F/10/14/15/17 + 异常响应，其余功能码一律 DESYNCHRONIZED。本仓逐条对齐上游，
    ///         因此这 8 个功能码的响应在 <c>FrameReader</c> 长度驱动路径上必然判失步 —— 即使 Device 层
    ///         能发出请求也永远收不到响应（F-6 审计 §2-④-8 实测：8 条全部 <c>-2</c>）。
    ///     </para>
    ///     <para>
    ///         几何逐条来自 Modbus 应用协议 V1.1b3（§6.7 / §6.8 / §6.11 / §6.12 / §6.14 / §6.16 /
    ///         §6.18 / §6.21）与仓内 <c>modbus.mspec</c> 的响应类型定义；断言只比**数值**，
    ///         不依赖任何 echo 回读，因此表一改就红。
    ///     </para>
    /// </remarks>
    public class ModbusRtuFramingGapTests
    {
        private readonly ModbusRtuMSpecCodec _rtu = new();

        // 定长分支（无长度字段）

        [Fact]
        public void Rtu_Fc07_ReadExceptionStatus_IsFiveBytes()
        {
            // addr + fc + outputData(1) + crc(2) = 5（V1.1b3 §6.7）
            byte[] buf = [0x01, 0x07, 0x6D, 0xAA, 0xBB];

            Assert.Equal(5, _rtu.GetFrameLength(buf, buf.Length));
        }

        [Fact]
        public void Rtu_Fc08_Diagnostic_IsEightBytes()
        {
            // addr + fc + subFunction(2) + data(2) + crc(2) = 8（§6.8）
            byte[] buf = [0x01, 0x08, 0x00, 0x00, 0x12, 0x34, 0xAA, 0xBB];

            Assert.Equal(8, _rtu.GetFrameLength(buf, buf.Length));
        }

        [Fact]
        public void Rtu_Fc0B_CommEventCounter_IsEightBytes()
        {
            // addr + fc + status(2) + eventCount(2) + crc(2) = 8（§6.11）
            byte[] buf = [0x01, 0x0B, 0x00, 0x00, 0x00, 0x05, 0xAA, 0xBB];

            Assert.Equal(8, _rtu.GetFrameLength(buf, buf.Length));
        }

        [Fact]
        public void Rtu_Fc16_MaskWriteEcho_IsTenBytes()
        {
            // addr + fc + referenceAddress(2) + andMask(2) + orMask(2) + crc(2) = 10（§6.16）
            byte[] buf = [0x01, 0x16, 0x00, 0x04, 0x00, 0xF2, 0x00, 0x25, 0xAA, 0xBB];

            Assert.Equal(10, _rtu.GetFrameLength(buf, buf.Length));
        }

        // 变长分支：1 字节 byteCount（读类同形）

        [Fact]
        public void Rtu_Fc0C_CommEventLog_IsFivePlusByteCount()
        {
            // byteCount = 6(状态/事件计数/报文计数) + events(N)；此处 N=2 ⇒ byteCount=8
            // ADU = addr(1)+fc(1)+byteCount(1)+data(8)+crc(2) = 13
            byte[] buf =
            [
                0x01, 0x0C, 0x08,
                0x00, 0x00, 0x00, 0x05, 0x00, 0x02, 0xAA, 0xBB,
                0xAA, 0xBB
            ];

            Assert.Equal(13, _rtu.GetFrameLength(buf, buf.Length));
        }

        [Fact]
        public void Rtu_Fc11_ReportServerId_IsFivePlusByteCount()
        {
            // FC11 与 FC01-04 同形：byteCount = serverId 字节数（此处 3）
            byte[] buf = [0x01, 0x11, 0x03, 0x01, 0x02, 0x03, 0xAA, 0xBB];

            Assert.Equal(5 + 3, _rtu.GetFrameLength(buf, buf.Length));
        }

        [Theory]
        [InlineData(0x0C)]
        [InlineData(0x11)]
        public void Rtu_VariableLengthCode_ByteCountNotArrived_ReturnsNeedMoreData(byte fc)
        {
            byte[] buf = [0x01, fc];

            Assert.Equal(FrameFraming.NeedMoreData, _rtu.GetFrameLength(buf, buf.Length));
        }

        // FC18：byteCount 占 **2 字节（大端）**，与其余「第 3 字节 = byteCount」不同

        [Fact]
        public void Rtu_Fc18_FifoQueue_UsesTwoByteByteCount()
        {
            // byteCount = 2(FIFO 计数) + 2*N(2 个寄存器) = 6；ADU = 6 + byteCount = 12
            byte[] buf =
            [
                0x01, 0x18, 0x00, 0x06,
                0x00, 0x02, 0x00, 0x0A, 0x00, 0x14,
                0xAA, 0xBB
            ];

            Assert.Equal(12, _rtu.GetFrameLength(buf, buf.Length));
        }

        [Fact]
        public void Rtu_Fc18_EmptyFifo_IsEightBytes()
        {
            // 空 FIFO：byteCount = 2（只有 FIFO 计数）+ 0 个值 ⇒ ADU = 6 + 2 = 8
            byte[] buf = [0x01, 0x18, 0x00, 0x02, 0x00, 0x00, 0xAA, 0xBB];

            Assert.Equal(8, _rtu.GetFrameLength(buf, buf.Length));
        }

        [Fact]
        public void Rtu_Fc18_TwoByteCountNotArrived_ReturnsNeedMoreData()
        {
            byte[] buf = [0x01, 0x18, 0x00];

            Assert.Equal(FrameFraming.NeedMoreData, _rtu.GetFrameLength(buf, buf.Length));
        }

        // FC2B：无长度字段，按 numberOfObjects 逐对象走

        [Fact]
        public void Rtu_Fc2B_ZeroObjects_IsTenBytes()
        {
            // addr + fc + meiType + level + conformity + moreFollows + nextObjectId + numberOfObjects(0)
            //   + crc = 10
            byte[] buf = [0x01, 0x2B, 0x0E, 0x01, 0x01, 0x00, 0x00, 0x00, 0xAA, 0xBB];

            Assert.Equal(10, _rtu.GetFrameLength(buf, buf.Length));
        }

        [Fact]
        public void Rtu_Fc2B_SpecGoldenResponse_IsFiftyEightBytes()
        {
            // 金帧：Modbus V1.1b3 §6.21 响应（3 个对象 22/15/5 字节）
            // 对应 S43-RESP.RTU
            byte[] buf = Convert.FromHexString(
                "012b0e01010000030016436f6d70616e79206964656e74696669636174696f6e" +
                "010f50726f6475637420636f6465205858" +
                "020556322e3131" +
                "fc21");

            Assert.Equal(58, _rtu.GetFrameLength(buf, buf.Length));
        }

        [Fact]
        public void Rtu_Fc2B_PartialObjects_ReturnsNeedMoreData()
        {
            // 金帧截断到 30 字节：对象表还没走完 ⇒ 必须等，不能提前交付
            byte[] full = Convert.FromHexString(
                "012b0e01010000030016436f6d70616e79206964656e74696669636174696f6e" +
                "010f50726f6475637420636f6465205858" +
                "020556322e3131" +
                "fc21");

            Assert.Equal(FrameFraming.NeedMoreData, _rtu.GetFrameLength(full.AsSpan(0, 30), 30));
        }

        [Fact]
        public void Rtu_Fc2B_NumberOfObjectsNotArrived_ReturnsNeedMoreData()
        {
            // 只有 7 字节：numberOfObjects 在第 8 字节
            byte[] buf = [0x01, 0x2B, 0x0E, 0x01, 0x01, 0x00, 0x00];

            Assert.Equal(FrameFraming.NeedMoreData, _rtu.GetFrameLength(buf, buf.Length));
        }

        [Fact]
        public void Rtu_Fc2B_SelfContradictingObjectTable_ReturnsDesynchronized()
        {
            // numberOfObjects = 1，对象声明 0xFF 字节数据 ⇒ 超 ADU 上限 256 ⇒ 不是本协议响应
            byte[] buf = [0x01, 0x2B, 0x0E, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0xFF, 0x00, 0x00];

            Assert.Equal(FrameFraming.Desynchronized, _rtu.GetFrameLength(buf, buf.Length));
        }

        // 未在其列的功能码仍判失步（不得因扩表而放宽）

        [Fact]
        public void Rtu_UnknownFunctionCode_StillDesynchronized()
        {
            byte[] buf = [0x01, 0x60, 0x00, 0x00];

            Assert.Equal(FrameFraming.Desynchronized, _rtu.GetFrameLength(buf, buf.Length));
        }
    }
}
