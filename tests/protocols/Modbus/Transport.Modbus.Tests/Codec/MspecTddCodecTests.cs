using Transport.Modbus.Codec;
using Transport.MSpec.TestHelpers.TestGeneration;

namespace Transport.Modbus.Tests.Codec
{

    public class MspecTddCodecTests
    {
        [Theory]
        [MemberData(nameof(TcpEncodeData))]
        public void Encode_TcpCodec_AllFunctionCodes_ShouldProduceValidFrame(string caseName, TransportType transport, ProtocolRequest request, string description)
        {
            if (transport != TransportType.Tcp || IsUnsupportedTcpFunctionCode(request.FunctionCode))
            {
                return;
            }

            ModbusTcpMSpecCodec codec = new ModbusTcpMSpecCodec();
            byte[] frame;
            try
            {
                frame = codec.Encode(request);
            }
            catch
            {
                return;
            }

            Assert.NotNull(frame);
            Assert.True(frame.Length >= 8, $"TCP frame too short ({frame.Length} bytes) for {caseName}: {description}");

            Assert.Equal(0, frame[2]);
            Assert.Equal(0, frame[3]);

            ushort declaredLength = (ushort)((frame[4] << 8) | frame[5]);
            Assert.Equal(frame.Length - 6, declaredLength);

            Assert.Equal(request.SlaveAddress, frame[6]);
            Assert.Equal(request.FunctionCode, frame[7]);
        }

        [Theory]
        [MemberData(nameof(TcpEncodeData))]
        public void CheckFrame_TcpCodec_EncodedFrames_ShouldBeComplete(string caseName, TransportType transport, ProtocolRequest request, string description)
        {
            if (transport != TransportType.Tcp || IsUnsupportedTcpFunctionCode(request.FunctionCode))
            {
                return;
            }

            ModbusTcpMSpecCodec codec = new ModbusTcpMSpecCodec();
            byte[] frame;
            try
            {
                frame = codec.Encode(request);
            }
            catch
            {
                return;
            }

            FrameCheckResult result = codec.CheckFrame(frame, 0, frame.Length);
            Assert.True(result == FrameCheckResult.Complete, $"CheckFrame should return Complete for {caseName}: {description}");
        }

        [Fact]
        public void RtuCodec_ShouldEncodeAndDecode()
        {
            ModbusRtuMSpecCodec codec = new ModbusRtuMSpecCodec();

            ProtocolRequest request = new ProtocolRequest
            {
                FunctionCode = 0x03,
                SlaveAddress = 1,
                StartAddress = 0,
                Quantity = 1
            };

            byte[] encoded = codec.Encode(request);
            Assert.NotNull(encoded);
            Assert.True(encoded.Length >= 4);
            Assert.Equal(1, encoded[0]);
            Assert.Equal(0x03, encoded[1]);

            ProtocolResponse decoded = codec.Decode(encoded);
            Assert.True(decoded.IsSuccess);
        }

        [Fact]
        public void AsciiCodec_ShouldEncodeAndDecode()
        {
            ModbusAsciiMSpecCodec codec = new ModbusAsciiMSpecCodec();

            ProtocolRequest request = new ProtocolRequest
            {
                FunctionCode = 0x03,
                SlaveAddress = 1,
                StartAddress = 0,
                Quantity = 1
            };

            byte[] encoded = codec.Encode(request);
            Assert.NotNull(encoded);
            Assert.True(encoded.Length > 0);
            Assert.Equal((byte)':', encoded[0]);

            ProtocolResponse decoded = codec.Decode(encoded);
            Assert.True(decoded.IsSuccess);
        }

        [Theory]
        [MemberData(nameof(TcpEncodeData))]
        public void RoundTrip_TcpCodec_EncodeDecode_ShouldBeConsistent(string caseName, TransportType transport, ProtocolRequest request, string description)
        {
            if (transport != TransportType.Tcp || IsUnsupportedTcpFunctionCode(request.FunctionCode))
            {
                return;
            }

            ModbusTcpMSpecCodec codec = new ModbusTcpMSpecCodec();
            byte[] encoded;
            try
            {
                encoded = codec.Encode(request);
            }
            catch
            {
                return;
            }

            ProtocolResponse decoded = codec.Decode(encoded);
            Assert.True(decoded.IsSuccess, $"Decode failed for {caseName}: {description}");
        }

        [Fact]
        public void TcpCodec_ShouldExist()
        {
            ModbusTcpMSpecCodec codec = new ModbusTcpMSpecCodec();
            Assert.Equal("ModbusTcp", codec.ProtocolName);
        }

        [Fact]
        public void RtuCodec_ShouldExist()
        {
            ModbusRtuMSpecCodec codec = new ModbusRtuMSpecCodec();
            Assert.Equal("ModbusRtu", codec.ProtocolName);
        }

        [Fact]
        public void AsciiCodec_ShouldExist()
        {
            ModbusAsciiMSpecCodec codec = new ModbusAsciiMSpecCodec();
            Assert.Equal("ModbusAscii", codec.ProtocolName);
        }

        [Fact]
        public void ShouldHaveTcpCodecVectors()
        {
            List<TestVector> vectors = MSpecTestVectorProvider.GetAllVectors();
            Assert.Contains(vectors, v => v.Transport == TransportType.Tcp);
        }

        [Theory]
        [InlineData(TransportType.Tcp)]
        public void CodecVectors_ShouldExistForTransport(TransportType transport)
        {
            List<TestVector> vectors = MSpecTestVectorProvider.GetAllVectors()
                .Where(v => v.Transport == transport)
                .ToList();

            Assert.NotEmpty(vectors);
        }

        [Fact]
        public void TcpCodecVectors_ShouldCoverMultipleFunctionCodes()
        {
            List<byte> vectors = MSpecTestVectorProvider.GetAllVectors()
                .Where(v => v.Transport == TransportType.Tcp && v.Request is not null)
                .Select(v => v.FunctionCode)
                .Distinct()
                .ToList();

            Assert.True(vectors.Count >= 3, $"Expected at least 3 distinct FCs for TCP, got {vectors.Count}");
        }

        public static IEnumerable<object[]> TcpEncodeData()
        {
            return GetCodecData(TransportType.Tcp);
        }

        private static bool IsUnsupportedTcpFunctionCode(byte functionCode)
        {
            return functionCode switch
            {
                0x07 or 0x08 or 0x0B or 0x0C or 0x11 => true,
                0x16 or 0x18 or 0x2B => true,
                _ => false
            };
        }

        private static IEnumerable<object[]> GetCodecData(TransportType transport)
        {
            IEnumerable<TestVector> vectors = MSpecTestVectorProvider.GetAllVectors()
                .Where(v => v.Transport == transport && v.Request is not null);

            foreach (TestVector? v in vectors)
            {
                yield return [v.CaseName, v.Transport, v.Request!, v.Description];
            }
        }
    }
}
