using Transport.Modbus.Codec;

namespace Transport.Modbus.Tests.Codec
{

    public class ModbusRtuMSpecCodec_TestTests
    {
        private readonly ModbusRtuMSpecCodec _codec = new();

        [Fact]
        public void ProtocolName_ShouldReturnModbusRtu()
        {
            Assert.Equal("ModbusRtu", _codec.ProtocolName);
        }

        [Theory]
        [InlineData(0x01, 0, 10)]
        [InlineData(0x02, 0, 10)]
        [InlineData(0x03, 0, 10)]
        [InlineData(0x04, 0, 10)]
        public void Encode_ReadRequest_ShouldProduceValidRtuFrame(byte functionCode, int startAddress, int quantity)
        {
            ProtocolRequest request = new ProtocolRequest
            {
                SlaveAddress = 1,
                FunctionCode = functionCode,
                StartAddress = startAddress,
                Quantity = quantity
            };

            byte[] frame = _codec.Encode(request);

            Assert.Equal(1, frame[0]);
            ushort crc = Crc16Helper.Calculate(frame, 0, frame.Length - 2);
            ushort receivedCrc = (ushort)(frame[frame.Length - 2] | (frame[frame.Length - 1] << 8));
            Assert.Equal(crc, receivedCrc);
        }

        [Fact]
        public void Decode_ValidReadResponse_ShouldReturnData()
        {
            ProtocolRequest request = new ProtocolRequest
            {
                SlaveAddress = 1,
                FunctionCode = 0x03,
                StartAddress = 0,
                Quantity = 1
            };

            byte[] encoded = _codec.Encode(request);

            ProtocolResponse result = _codec.Decode(encoded);

            Assert.True(result.IsSuccess);
        }

        [Fact]
        public void Decode_InvalidCrc_ShouldReturnFailure()
        {
            byte[] response = new byte[]
            {
            0x01, 0x03, 0x02, 0x00, 0x64, 0xFF, 0xFF
            };

            ProtocolResponse result = _codec.Decode(response);

            Assert.False(result.IsSuccess);
        }

        [Fact]
        public void Decode_TooShortResponse_ShouldReturnFailure()
        {
            byte[] response = new byte[] { 0x01, 0x03 };

            ProtocolResponse result = _codec.Decode(response);

            Assert.False(result.IsSuccess);
        }

        [Fact]
        public void CheckFrame_TooShort_ShouldReturnIncomplete()
        {
            byte[] buffer = new byte[] { 0x01, 0x03 };
            FrameCheckResult result = _codec.CheckFrame(buffer, 0, buffer.Length);
            Assert.Equal(FrameCheckResult.Incomplete, result);
        }

        [Fact]
        public void CheckFrame_ReadResponseMissingData_ShouldReturnIncomplete()
        {
            byte[] buffer = new byte[] { 0x01, 0x03, 0x04, 0x00, 0x64 };
            FrameCheckResult result = _codec.CheckFrame(buffer, 0, buffer.Length);
            Assert.Equal(FrameCheckResult.Incomplete, result);
        }

        [Fact]
        public void CheckFrame_CompleteReadResponse_ShouldReturnComplete()
        {
            byte[] response = new byte[]
            {
            0x01, 0x03, 0x02, 0x00, 0x64, 0x00, 0x00
            };

            ushort crc = Crc16Helper.Calculate(response, 0, response.Length - 2);
            response[response.Length - 2] = (byte)(crc & 0xFF);
            response[response.Length - 1] = (byte)((crc >> 8) & 0xFF);

            FrameCheckResult result = _codec.CheckFrame(response, 0, response.Length);
            Assert.Equal(FrameCheckResult.Complete, result);
        }

        [Fact]
        public void Encode_SerialOnlyFunctionCode_OverRtu_ShouldEncodeSuccessfully()
        {
            byte[] serialOnlyFcs = new byte[] { 0x07, 0x08, 0x0B, 0x0C, 0x11 };
            foreach (byte fc in serialOnlyFcs)
            {
                ProtocolRequest request = new ProtocolRequest
                {
                    SlaveAddress = 1,
                    FunctionCode = fc,
                    StartAddress = 0,
                    Quantity = 0
                };
                byte[] frame = _codec.Encode(request);
                Assert.NotNull(frame);
                Assert.True(frame.Length >= 4);
            }
        }

        [Fact]
        public void Encode_MaskWriteRegister_WithExtensions_ShouldEncodeCorrectly()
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
            Assert.NotNull(frame);
            Assert.True(frame.Length >= 6);
        }
    }
}
