using Transport.Modbus.Codec;
using Xunit;

namespace Transport.Modbus.Tests.Codec
{
    /// <summary>
    ///     Modbus RTU/ASCII 真三态成帧（去除 CheckFrame 桥接的死代码 CRC）。
    ///
    ///     上游对标 <c>ModbusRtuMessageCodec.calculateTotalMessageSize</c>（L84-101，22 codec 中
    ///     **唯一**覆写 processIncomingData 的）：RTU 无长度字段，按功能码表算响应帧长——
    ///       exception (fc>=0x80) = 5；reads (0x01-0x04,0x14,0x15,0x17) = 5 + byteCount(第三字节)；
    ///       write echoes (0x05,0x06,0x0F,0x10) = 8；未知功能码 = DESYNCHRONIZED。
    ///     **CRC 不在成帧阶段**：上游注释 *"only consumes it once the generated parser has
    ///     validated its CRC"*。Transport 的 CRC 真实校验在 Decode → Engine → mspec `checksum`
    ///     字段（rtuCrcCheck STATIC_CALL，失配抛 MSpecChecksumException）——已实测确认 CheckFrame
    ///     在 src 内 0 调用者，其 CRC 是死代码。故 GetFrameLength 只算长度、不碰 CRC。
    ///
    ///     ⚠️ 本 codec 是 master，只帧化 slave **响应**（上游同此假设：response-shaped 表）。
    ///     ASCII 继承 RTU，但 ASCII 是文本协议（`:` + hex + CR LF），必须**自己**覆写为分隔符扫描，
    ///     不能继承二进制功能码逻辑。
    /// </summary>
    public class ModbusRtuAsciiFramingTests
    {
        private readonly ModbusRtuMSpecCodec _rtu = new();
        private readonly ModbusAsciiMSpecCodec _ascii = new();

        // 能力声明（档2 翻转：桥接 false → 真三态 true）

        [Fact]
        public void Rtu_SupportsLengthDrivenFraming_True()
        {
            Assert.True(((IProtocolCodec)_rtu).SupportsLengthDrivenFraming);
        }

        [Fact]
        public void Ascii_SupportsLengthDrivenFraming_True()
        {
            Assert.True(((IProtocolCodec)_ascii).SupportsLengthDrivenFraming);
        }

        // RTU：功能码定长表（对齐上游 calculateTotalMessageSize）

        [Fact]
        public void Rtu_ExceptionResponse_IsFiveBytes()
        {
            // addr=01, fc=0x83(0x03|0x80), excCode=02, crc(2) → 总 5
            byte[] buf = [0x01, 0x83, 0x02, 0xAA, 0xBB];

            Assert.Equal(5, _rtu.GetFrameLength(buf, buf.Length));
        }

        [Fact]
        public void Rtu_ReadResponse_Fc03_IsFivePlusByteCount()
        {
            // addr=01, fc=03, byteCount=04, data(4), crc(2) → 5+4 = 9
            byte[] buf = [0x01, 0x03, 0x04, 0x00, 0x0A, 0x00, 0x14, 0xAA, 0xBB];

            Assert.Equal(9, _rtu.GetFrameLength(buf, buf.Length));
        }

        [Fact]
        public void Rtu_ReadResponse_BodyNotYetArrived_StillReturnsDeclaredLength()
        {
            // 只到 3 字节（addr+fc+byteCount），声明 9 —— 必须返回 9 而非 NeedMoreData
            // （上游：calculateTotalMessageSize 只算长度，"够不够"由接收循环判断）
            byte[] buf = [0x01, 0x03, 0x04];

            Assert.Equal(9, _rtu.GetFrameLength(buf, 3));
        }

        [Theory]
        [InlineData(0x14)] // Read File Record
        [InlineData(0x15)] // Write File Record
        [InlineData(0x17)] // Read/Write Multiple
        public void Rtu_FileRecordOps_TreatedAsReads(byte fc)
        {
            // 上游把 0x14/0x15/0x17 也归入 5+byteCount（其响应第三字节是 byteCount）。
            // Transport 旧 CheckFrame 未覆盖这三个码（落 _=>4 默认），档2 按决策1"对齐上游"补齐。
            byte[] buf = [0x01, fc, 0x06, 0, 0, 0, 0, 0, 0, 0xAA, 0xBB];

            Assert.Equal(5 + 6, _rtu.GetFrameLength(buf, buf.Length));
        }

        [Theory]
        [InlineData(0x05)] // Write Single Coil
        [InlineData(0x06)] // Write Single Register
        [InlineData(0x0F)] // Write Multiple Coils
        [InlineData(0x10)] // Write Multiple Registers
        public void Rtu_WriteEcho_IsEightBytes(byte fc)
        {
            byte[] buf = [0x01, fc, 0x00, 0x0A, 0x00, 0x01, 0xAA, 0xBB];

            Assert.Equal(8, _rtu.GetFrameLength(buf, buf.Length));
        }

        [Fact]
        public void Rtu_UnknownFunctionCode_ReturnsDesynchronized()
        {
            // fc=0x60 不在任何已知表 → 上游 return DESYNCHRONIZED（不是"再等"）
            byte[] buf = [0x01, 0x60, 0x00, 0x00];

            Assert.Equal(FrameFraming.Desynchronized, _rtu.GetFrameLength(buf, buf.Length));
        }

        [Fact]
        public void Rtu_TooShortForFunctionCode_ReturnsNeedMoreData()
        {
            // 只有 1 字节，看不到功能码
            byte[] buf = [0x01];

            Assert.Equal(FrameFraming.NeedMoreData, _rtu.GetFrameLength(buf, 1));
        }

        [Fact]
        public void Rtu_ReadCodeButByteCountNotArrived_ReturnsNeedMoreData()
        {
            // fc=0x03 是读，但第三字节(byteCount)还没到 → 算不出长度
            byte[] buf = [0x01, 0x03];

            Assert.Equal(FrameFraming.NeedMoreData, _rtu.GetFrameLength(buf, 2));
        }

        // ASCII：分隔符扫描（`:` 起始 + CR LF 结尾，不继承 RTU 二进制逻辑）

        [Fact]
        public void Ascii_DelimiterFound_ReturnsLengthIncludingCrlf()
        {
            // ":" + "0103000A000198" + CR LF（任意 hex 内容，成帧只看 : 和 CRLF）
            byte[] frame = System.Text.Encoding.ASCII.GetBytes(":0103000A000198\r\n");

            Assert.Equal(frame.Length, _ascii.GetFrameLength(frame, frame.Length));
        }

        [Fact]
        public void Ascii_NoCrlfYet_ReturnsNeedMoreData()
        {
            byte[] partial = System.Text.Encoding.ASCII.GetBytes(":0103000A");

            Assert.Equal(FrameFraming.NeedMoreData, _ascii.GetFrameLength(partial, partial.Length));
        }

        [Fact]
        public void Ascii_NotStartingWithColon_ReturnsDesynchronized()
        {
            byte[] garbage = System.Text.Encoding.ASCII.GetBytes("X0103000A\r\n");

            Assert.Equal(FrameFraming.Desynchronized, _ascii.GetFrameLength(garbage, garbage.Length));
        }

        [Fact]
        public void Ascii_CrlfStraddlingBoundary_ReturnsNeedMoreData()
        {
            // 帧以单个 CR 结尾（LF 未到）→ 分隔符跨界，必须等
            byte[] buf = System.Text.Encoding.ASCII.GetBytes(":0103000A000198\r");

            Assert.Equal(FrameFraming.NeedMoreData, _ascii.GetFrameLength(buf, buf.Length));
        }

        [Fact]
        public void Ascii_TwoFramesInBuffer_ReturnsFirstOnly()
        {
            byte[] buf = System.Text.Encoding.ASCII.GetBytes(":0103\r\n:0104\r\n");
            int first = System.Text.Encoding.ASCII.GetBytes(":0103\r\n").Length;

            Assert.Equal(first, _ascii.GetFrameLength(buf, buf.Length));
        }
    }
}
