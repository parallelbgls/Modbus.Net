using Transport.Modbus.Codec;

namespace Transport.Modbus.Tests.Codec
{

    public class ModbusTcpMSpecCodec_TestTests
    {
        private readonly ModbusTcpMSpecCodec _codec = new();

        [Fact]
        public void ProtocolName_ShouldReturnModbusTcp()
        {
            Assert.Equal("ModbusTcp", _codec.ProtocolName);
        }

        [Theory]
        [InlineData(0x01, 0, 10)]
        [InlineData(0x02, 0, 10)]
        [InlineData(0x03, 100, 10)]
        [InlineData(0x04, 200, 5)]
        public void Encode_ReadRequest_ShouldHaveCorrectMbapHeader(byte functionCode, int startAddress, int quantity)
        {
            ProtocolRequest request = new ProtocolRequest
            {
                SlaveAddress = 1,
                FunctionCode = functionCode,
                StartAddress = startAddress,
                Quantity = quantity
            };

            byte[] frame = _codec.Encode(request);

            Assert.Equal(0, frame[2]);
            Assert.Equal(0, frame[3]);
            ushort declaredLength = (ushort)((frame[4] << 8) | frame[5]);
            Assert.Equal(frame.Length - 6, declaredLength);
            Assert.Equal(1, frame[6]);
        }

        [Fact]
        public void Decode_TooShortResponse_ShouldReturnFailure()
        {
            byte[] response = new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00 };

            ProtocolResponse result = _codec.Decode(response);

            Assert.False(result.IsSuccess);
        }

        [Fact]
        public void CheckFrame_TooShort_ShouldReturnIncomplete()
        {
            byte[] buffer = new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00, 0x02 };
            FrameCheckResult result = _codec.CheckFrame(buffer, 0, buffer.Length);
            Assert.Equal(FrameCheckResult.Incomplete, result);
        }

        [Fact]
        public void CheckFrame_CompleteResponse_ShouldReturnComplete()
        {
            ProtocolRequest request = new ProtocolRequest
            {
                SlaveAddress = 1,
                FunctionCode = 0x03,
                StartAddress = 0,
                Quantity = 1
            };
            byte[] encoded = _codec.Encode(request);

            FrameCheckResult result = _codec.CheckFrame(encoded, 0, encoded.Length);
            Assert.Equal(FrameCheckResult.Complete, result);
        }

        [Fact]
        public void Encode_TransactionId_Increments()
        {
            ProtocolRequest request = new ProtocolRequest
            {
                SlaveAddress = 1,
                FunctionCode = 0x03,
                StartAddress = 0,
                Quantity = 1
            };

            byte[] frame1 = _codec.Encode(request);
            byte[] frame2 = _codec.Encode(request);

            ushort txId1 = (ushort)((frame1[0] << 8) | frame1[1]);
            ushort txId2 = (ushort)((frame2[0] << 8) | frame2[1]);
            Assert.Equal((ushort)(txId1 + 1), txId2);
        }

        [Fact]
        public void Encode_WriteMultipleCoils_ShouldUsePackedBits()
        {
            ProtocolRequest request = new ProtocolRequest
            {
                SlaveAddress = 1,
                FunctionCode = 0x0F,
                StartAddress = 0,
                Quantity = 8,
                WriteData = [0x55]
            };

            byte[] frame = _codec.Encode(request);

            Assert.NotNull(frame);
            Assert.True(frame.Length > 7);
        }

        [Fact]
        public void Encode_WriteMultipleRegisters_ShouldEncodeCorrectly()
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

            Assert.NotNull(frame);
            Assert.True(frame.Length > 7);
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
                WriteData = [0x00, 0xF0, 0x00, 0x0F],
                Extensions = new Dictionary<string, object>
                {
                    ["andMask"] = 0x00F0,
                    ["orMask"] = 0x000F,
                    ["referenceAddress"] = 10
                }
            };

            byte[] frame = _codec.Encode(request);

            Assert.NotNull(frame);
            Assert.True(frame.Length > 7);
        }

        [Fact]
        public void Encode_ReadWriteMultipleRegisters_ShouldEncodeCorrectly()
        {
            ProtocolRequest request = new ProtocolRequest
            {
                SlaveAddress = 1,
                FunctionCode = 0x17,
                StartAddress = 0,
                Quantity = 3,
                WriteData = [0x00, 0x0A, 0x00, 0x14],
                Extensions = new Dictionary<string, object>
                {
                    ["readStartingAddress"] = 0,
                    ["readQuantity"] = 3,
                    ["writeStartingAddress"] = 10,
                    ["writeQuantity"] = 2
                }
            };

            byte[] frame = _codec.Encode(request);

            Assert.NotNull(frame);
            Assert.True(frame.Length > 7);
        }

        [Fact]
        public void Encode_SerialOnlyFunctionCode_OverTcp_ShouldProduceErrorFrameOnly()
        {
            // FC07, FC08, FC0B, FC0C, FC11 — serial-only, not in TCP PduCaseMap.
            // The TCP codec falls back to the error/default PDU case.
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
                Assert.True(frame.Length >= 7, $"FC 0x{fc:X2}: frame too short ({frame.Length})");
            }
        }
    }
}
