using Transport.Modbus.Codec;

namespace Transport.Modbus.Tests.Codec
{

    public class ModbusAsciiMSpecCodec_TestTests
    {
        private readonly ModbusAsciiMSpecCodec _codec = new();

        [Fact]
        public void ProtocolName_ShouldReturnModbusAscii()
        {
            Assert.Equal("ModbusAscii", _codec.ProtocolName);
        }

        [Theory]
        [InlineData(0x01, 0, 10)]
        [InlineData(0x02, 0, 10)]
        [InlineData(0x03, 100, 5)]
        [InlineData(0x04, 200, 3)]
        public void Encode_ReadRequest_ShouldProduceAsciiFrame(byte functionCode, int startAddress, int quantity)
        {
            ProtocolRequest request = new ProtocolRequest
            {
                SlaveAddress = 1,
                FunctionCode = functionCode,
                StartAddress = startAddress,
                Quantity = quantity
            };

            byte[] frame = _codec.Encode(request);

            Assert.Equal((byte)':', frame[0]);
            Assert.Equal(0x0D, frame[frame.Length - 2]);
            Assert.Equal(0x0A, frame[frame.Length - 1]);

            for (int i = 1; i < frame.Length - 2; i++)
            {
                Assert.True(IsHexDigit(frame[i]), $"Non-hex char at position {i}: 0x{frame[i]:X2}");
            }
        }

        [Fact]
        public void Decode_InvalidStartChar_ShouldReturnFailure()
        {
            byte[] response = System.Text.Encoding.ASCII.GetBytes("@0103020064FA\r\n");

            ProtocolResponse result = _codec.Decode(response);

            Assert.False(result.IsSuccess);
        }

        [Fact]
        public void Decode_InvalidLrc_ShouldReturnFailure()
        {
            byte[] response = System.Text.Encoding.ASCII.GetBytes(":0103020064FF\r\n");

            ProtocolResponse result = _codec.Decode(response);

            Assert.False(result.IsSuccess);
        }

        [Fact]
        public void Decode_TooShortResponse_ShouldReturnFailure()
        {
            byte[] response = System.Text.Encoding.ASCII.GetBytes(":01\r\n");

            ProtocolResponse result = _codec.Decode(response);

            Assert.False(result.IsSuccess);
        }

        [Fact]
        public void CheckFrame_TooShort_ShouldReturnIncomplete()
        {
            byte[] buffer = System.Text.Encoding.ASCII.GetBytes(":01");
            FrameCheckResult result = _codec.CheckFrame(buffer, 0, buffer.Length);
            Assert.Equal(FrameCheckResult.Incomplete, result);
        }

        [Fact]
        public void CheckFrame_InvalidStartChar_ShouldReturnInvalid()
        {
            byte[] buffer = System.Text.Encoding.ASCII.GetBytes("@0103020064FA\r\n");
            FrameCheckResult result = _codec.CheckFrame(buffer, 0, buffer.Length);
            Assert.Equal(FrameCheckResult.Invalid, result);
        }

        [Fact]
        public void CheckFrame_CompleteFrame_ShouldReturnComplete()
        {
            byte[] buffer = System.Text.Encoding.ASCII.GetBytes(":0103020064FA\r\n");
            FrameCheckResult result = _codec.CheckFrame(buffer, 0, buffer.Length);
            Assert.Equal(FrameCheckResult.Complete, result);
        }

        [Fact]
        public void CheckFrame_MissingCrLf_ShouldReturnIncomplete()
        {
            byte[] buffer = System.Text.Encoding.ASCII.GetBytes(":0103020064FA\x0D");
            FrameCheckResult result = _codec.CheckFrame(buffer, 0, buffer.Length);
            Assert.Equal(FrameCheckResult.Incomplete, result);
        }

        [Fact]
        public void Decode_NonHexChars_ShouldReturnFailure()
        {
            // CheckFrame override 删除后 hex 字符校验不再在成帧层
            //（CRLF 扫描只看分隔符）；真实校验在 Decode → HexDecode（非 hex → null → 错误码 2）。
            byte[] response = System.Text.Encoding.ASCII.GetBytes(":01GG020064FA\r\n");

            ProtocolResponse result = _codec.Decode(response);

            Assert.False(result.IsSuccess);
            Assert.Equal(2, result.ErrorCode);
        }

        [Fact]
        public void Decode_ValidFrame_ShouldReturnSuccess()
        {
            byte[] response = System.Text.Encoding.ASCII.GetBytes(":010302006496\r\n");

            ProtocolResponse result = _codec.Decode(response);

            Assert.True(result.IsSuccess);
            Assert.NotNull(result.Data);
        }

        [Fact]
        public void Encode_WriteSingleRegister_ShouldProduceValidAsciiFrame()
        {
            ProtocolRequest request = new ProtocolRequest
            {
                SlaveAddress = 1,
                FunctionCode = 0x06,
                StartAddress = 0,
                Quantity = 1,
                WriteData = [0x12, 0x34]
            };

            byte[] frame = _codec.Encode(request);

            Assert.Equal((byte)':', frame[0]);
            Assert.Equal(0x0D, frame[^2]);
            Assert.Equal(0x0A, frame[^1]);
            for (int i = 1; i < frame.Length - 2; i++)
                Assert.True(IsHexDigit(frame[i]));
        }

        [Fact]
        public void Encode_WriteMultipleCoils_ShouldProduceValidAsciiFrame()
        {
            ProtocolRequest request = new ProtocolRequest
            {
                SlaveAddress = 1,
                FunctionCode = 0x0F,
                StartAddress = 0,
                Quantity = 5,
                WriteData = [0x15]
            };

            byte[] frame = _codec.Encode(request);

            Assert.Equal((byte)':', frame[0]);
            Assert.Equal(0x0D, frame[^2]);
            Assert.Equal(0x0A, frame[^1]);
        }

        [Fact]
        public void Encode_WriteMultipleRegisters_ShouldProduceValidAsciiFrame()
        {
            ProtocolRequest request = new ProtocolRequest
            {
                SlaveAddress = 1,
                FunctionCode = 0x10,
                StartAddress = 0,
                Quantity = 2,
                WriteData = [0x00, 0x64, 0x00, 0xC8]
            };

            byte[] frame = _codec.Encode(request);

            Assert.Equal((byte)':', frame[0]);
            Assert.Equal(0x0D, frame[^2]);
            Assert.Equal(0x0A, frame[^1]);
        }

        [Fact]
        public void Encode_MaskWriteRegister_WithExtensions_ShouldProduceValidAsciiFrame()
        {
            ProtocolRequest request = new ProtocolRequest
            {
                SlaveAddress = 1,
                FunctionCode = 0x16,
                StartAddress = 10,
                Quantity = 1,
                Extensions = new Dictionary<string, object>
                {
                    ["referenceAddress"] = 10,
                    ["andMask"] = 0x00F0,
                    ["orMask"] = 0x000F
                }
            };

            byte[] frame = _codec.Encode(request);

            Assert.Equal((byte)':', frame[0]);
            Assert.Equal(0x0D, frame[^2]);
            Assert.Equal(0x0A, frame[^1]);
        }

        private static bool IsHexDigit(byte b)
        {
            return (b >= (byte)'0' && b <= (byte)'9')
                || (b >= (byte)'A' && b <= (byte)'F')
                || (b >= (byte)'a' && b <= (byte)'f');
        }
    }
}
