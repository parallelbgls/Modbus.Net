using Transport.Modbus.Codec;
using Xunit;

namespace Transport.Modbus.Tests.Codec
{
    /// <summary>
    ///     路线 a 片2 — Modbus TCP 三态成帧（用户决策 4 确认：offset 4 / adjustment 6）。
    ///
    ///     上游对标（双重印证）：
    ///       `plc4j/drivers/modbus/.../tcp/ModbusTcpMessageCodec.java`
    ///         getMinimumHeaderSize()      = MODBUS_TCP_HEADER_SIZE = **6**
    ///         calculateTotalMessageSize() = MODBUS_TCP_HEADER_SIZE + length
    ///                                       （length = header[4..5] big-endian）
    ///       `plc4j/drivers/modbus/.../tcp/discovery/ModbusPlcDiscoverer.java`
    ///         MODBUS_TCP_MAX_ADU_SIZE = **260**
    ///         注释："the MBAP header, a unit identifier and a PDU of at most **253** bytes.
    ///                A declared length past this is not a Modbus response, whatever else it may be."
    ///         aduLength(): `total <= 6 || total > 260 → -1`（即 declared ∈ [1, 254]）
    ///
    ///     ⚠️ **行为收紧**（决策 1「对齐上游」授权）：
    ///       迁移前 CheckFrame 的边界是 `declaredLength < 2 || > 256 → Invalid`（total ∈ [8, 262]）；
    ///       迁移后取上游值 total ∈ [7, 260]。即 declared=1 从 Invalid 变为合法、
    ///       declared=255/256 从 Complete 变为畸形。
    ///       现有测试未锁定这些边界值（已全仓核查），故不产生回归。
    /// </summary>
    public class ModbusTcpFramingTests
    {
        private readonly ModbusTcpMSpecCodec _codec = new();

        /// <summary>构造 MBAP 头 + 指定 declared length 的缓冲。</summary>
        private static byte[] Mbap(ushort declaredLength, int fillTo = 260)
        {
            byte[] buffer = new byte[fillTo];
            buffer[0] = 0x00; buffer[1] = 0x01;                     // transaction id
            buffer[2] = 0x00; buffer[3] = 0x00;                     // protocol id
            buffer[4] = (byte)(declaredLength >> 8);                // length (BE)
            buffer[5] = (byte)(declaredLength & 0xFF);
            buffer[6] = 0x01;                                       // unit id
            return buffer;
        }

        // MinimumHeaderSize — 对齐上游 MODBUS_TCP_HEADER_SIZE = 6

        [Fact]
        public void MinimumHeaderSize_IsSix_AligningUpstreamMbapHeader()
        {
            // 上游 getMinimumHeaderSize() = MODBUS_TCP_HEADER_SIZE = 6
            // （长度字段在 offset 4..5，读到 6 字节即可定长）
            // 注意与 MinFrameSize(=7，最小完整帧) 语义不同。
            Assert.Equal(6, _codec.MinimumHeaderSize);
        }

        // 正常成帧

        [Fact]
        public void GetFrameLength_ReadResponse_ReturnsTotalIncludingMbap()
        {
            // declared = 6（unitId 1 + fc 1 + byteCount 1 + data 2 + ... ）→ total = 6 + 6 = 12
            byte[] buffer = Mbap(6);

            Assert.Equal(12, _codec.GetFrameLength(buffer, buffer.Length));
        }

        [Fact]
        public void GetFrameLength_LengthFieldArrivedButBodyNot_ReturnsDeclaredTotal()
        {
            // **关键契约**：只到了 MBAP 头（6 字节），声明 total=12。
            // 必须返回 12 而非 NeedMoreData —— 否则调用方拿不到声明长度，
            // 无法做 ReceiveCapacity 上界校验（上游修的静默永久等待）。
            byte[] buffer = Mbap(6);

            Assert.Equal(12, _codec.GetFrameLength(buffer, 6));
        }

        [Fact]
        public void GetFrameLength_BelowMinimumHeaderSize_ReturnsNeedMoreData()
        {
            byte[] buffer = Mbap(6);

            // 长度字段在 offset 4..5，只到 5 字节 → 算不出长度
            Assert.Equal(FrameFraming.NeedMoreData, _codec.GetFrameLength(buffer, 5));
        }

        // 边界校验 — 对齐上游 MODBUS_TCP_MAX_ADU_SIZE = 260

        [Theory]
        [InlineData(0)]   // total = 6，只有 MBAP 头，连 unitId 都没有 → 上游 `total <= 6` 拒绝
        public void GetFrameLength_DeclaredBelowUpstreamMinimum_ReturnsDesynchronized(ushort declared)
        {
            byte[] buffer = Mbap(declared);

            Assert.Equal(FrameFraming.Desynchronized, _codec.GetFrameLength(buffer, buffer.Length));
        }

        [Theory]
        [InlineData(1)]    // total = 7 = 上游下界（MBAP 6 + unitId 1）
        [InlineData(254)]  // total = 260 = 上游 MODBUS_TCP_MAX_ADU_SIZE
        public void GetFrameLength_DeclaredAtUpstreamBounds_IsAccepted(ushort declared)
        {
            byte[] buffer = Mbap(declared);

            int len = _codec.GetFrameLength(buffer, buffer.Length);

            Assert.Equal(6 + declared, len);
        }

        [Theory]
        [InlineData(255)]    // total = 261 > 260
        [InlineData(0xFFFF)] // total = 65541，远超 ADU 上界
        public void GetFrameLength_DeclaredAboveUpstreamMaximum_ReturnsDesynchronized(ushort declared)
        {
            byte[] buffer = Mbap(declared, fillTo: 70000);

            Assert.Equal(FrameFraming.Desynchronized, _codec.GetFrameLength(buffer, buffer.Length));
        }

        // 无符号读取（上游 bug 教训）

        [Fact]
        public void GetFrameLength_DeclaredTopOfField_NeverNegative()
        {
            // 上游 aduLength L67-70 注释：按 signed short 读会让接近字段顶部的声明长度
            // 变负，"and the next thing done with it was to allocate an array that long"。
            // 这里 declared=0xFFFF 会因超上界被判畸形，但**绝不允许返回负数帧长**
            // （负数会被误读成 NeedMoreData/Desynchronized 之外的第三种状态）。
            byte[] buffer = Mbap(0xFFFF, fillTo: 70000);

            int len = _codec.GetFrameLength(buffer, buffer.Length);

            Assert.True(len == FrameFraming.Desynchronized || len > 0,
                $"帧长只能是三态哨兵或正数，实得 {len}");
        }

        // CheckFrame 与 GetFrameLength 一致性（桥接期契约）

        [Fact]
        public void CheckFrame_AgreesWithGetFrameLength()
        {
            byte[] complete = Mbap(6);
            Assert.Equal(FrameCheckResult.Complete, _codec.CheckFrame(complete, 0, 12));
            Assert.Equal(12, _codec.GetFrameLength(complete, 12));

            // 声明 12 但只到 8 → 三态给长度、布尔给 Incomplete
            Assert.Equal(12, _codec.GetFrameLength(complete, 8));
            Assert.Equal(FrameCheckResult.Incomplete, _codec.CheckFrame(complete, 0, 8));
        }

        [Fact]
        public void CheckFrame_NonZeroOffset_StillFrames()
        {
            // 池化缓冲切片形态：帧不在 offset 0
            byte[] buffer = new byte[32];
            Array.Fill(buffer, (byte)0xEE);
            byte[] frame = Mbap(6, fillTo: 12);
            Array.Copy(frame, 0, buffer, 5, 12);

            Assert.Equal(12, _codec.GetFrameLength(buffer.AsSpan(5, 12), 12));
            Assert.Equal(FrameCheckResult.Complete, _codec.CheckFrame(buffer, 5, 12));
        }
    }
}
