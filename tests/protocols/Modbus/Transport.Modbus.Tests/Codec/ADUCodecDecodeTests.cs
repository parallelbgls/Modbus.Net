#pragma warning disable CS0612
using Transport.Modbus.Codec;

namespace Transport.Modbus.Tests.Codec
{

    public class ModbusTcpMSpecCodec_TestDecodeTests
    {
        private readonly ModbusTcpMSpecCodec _codec = new();

        [Fact]
        public void Decode_ReadHoldingRegistersResponse_ReturnsData()
        {
            byte[] response = new byte[]
            {
                0x00, 0x01, // Transaction ID
                0x00, 0x00, // Protocol ID
                0x00, 0x05, // Length
                0x01,       // Unit ID
                0x03,       // Function code (Read Holding Registers)
                0x02,       // Byte count
                0x00, 0x64  // Data (100)
            };

            ProtocolResponse decoded = _codec.Decode(response);

            Assert.True(decoded.IsSuccess);
            Assert.NotNull(decoded.Data);
        }

        [Fact]
        public void Decode_ReadCoilsResponse_ReturnsData()
        {
            byte[] response = new byte[]
            {
                0x00, 0x01, // Transaction ID
                0x00, 0x00, // Protocol ID
                0x00, 0x04, // Length
                0x01,       // Unit ID
                0x01,       // Function code (Read Coils)
                0x01,       // Byte count
                0xFF        // Data (8 coils all ON)
            };

            ProtocolResponse decoded = _codec.Decode(response);

            Assert.True(decoded.IsSuccess);
            Assert.NotNull(decoded.Data);
        }

        [Fact]
        public void Decode_WriteSingleRegisterResponse_EchoesRequest()
        {
            byte[] response = new byte[]
            {
                0x00, 0x01, // Transaction ID
                0x00, 0x00, // Protocol ID
                0x00, 0x06, // Length
                0x01,       // Unit ID
                0x06,       // Function code (Write Single Register)
                0x00, 0x0A, // Address
                0x00, 0x64  // Value (100)
            };

            ProtocolResponse decoded = _codec.Decode(response);

            Assert.True(decoded.IsSuccess);
        }

        [Fact]
        public void Decode_WriteMultipleRegistersResponse_EchoesRequest()
        {
            byte[] response = new byte[]
            {
                0x00, 0x01, // Transaction ID
                0x00, 0x00, // Protocol ID
                0x00, 0x06, // Length
                0x01,       // Unit ID
                0x10,       // Function code (Write Multiple Registers)
                0x00, 0x0A, // Start address
                0x00, 0x03  // Quantity (3 registers)
            };

            ProtocolResponse decoded = _codec.Decode(response);

            Assert.True(decoded.IsSuccess);
        }

        [Fact]
        public void Decode_ErrorResponse_ReturnsErrorCode()
        {
            byte[] response = new byte[]
            {
                0x00, 0x01, // Transaction ID
                0x00, 0x00, // Protocol ID
                0x00, 0x03, // Length
                0x01,       // Unit ID
                0x83,       // Function code + 0x80 (error)
                0x02        // Error code (Illegal Data Address)
            };

            ProtocolResponse decoded = _codec.Decode(response);

            Assert.False(decoded.IsSuccess);
            Assert.Equal(0x02, decoded.ErrorCode);
        }

        [Fact]
        public void Decode_ReadDiscreteInputsResponse_ReturnsData()
        {
            byte[] response = new byte[]
            {
                0x00, 0x01, // Transaction ID
                0x00, 0x00, // Protocol ID
                0x00, 0x04, // Length
                0x01,       // Unit ID
                0x02,       // Function code (Read Discrete Inputs)
                0x01,       // Byte count
                0xAA        // Data
            };

            ProtocolResponse decoded = _codec.Decode(response);

            Assert.True(decoded.IsSuccess);
            Assert.NotNull(decoded.Data);
        }

        [Fact]
        public void Decode_ReadInputRegistersResponse_ReturnsData()
        {
            byte[] response = new byte[]
            {
                0x00, 0x01, // Transaction ID
                0x00, 0x00, // Protocol ID
                0x00, 0x07, // Length
                0x01,       // Unit ID
                0x04,       // Function code (Read Input Registers)
                0x04,       // Byte count
                0x03, 0xE8, // Data (1000)
                0x07, 0xD0  // Data (2000)
            };

            ProtocolResponse decoded = _codec.Decode(response);

            Assert.True(decoded.IsSuccess);
            Assert.NotNull(decoded.Data);
        }
    }

    public class ModbusRtuMSpecCodec_TestDecodeTests
    {
        private readonly ModbusRtuMSpecCodec _codec = new();

        [Fact]
        public void Decode_ReadHoldingRegistersResponse_ValidCrc_ReturnsData()
        {
            byte[] pdu = new byte[]
            {
                0x01,       // Slave address
                0x03,       // Function code
                0x02,       // Byte count
                0x00, 0x64  // Data (100)
            };

            ushort crc = Transport.Crc16Helper.Calculate(pdu, 0, pdu.Length);
            byte[] response = new byte[pdu.Length + 2];
            Array.Copy(pdu, response, pdu.Length);
            response[pdu.Length] = (byte)(crc & 0xFF);
            response[pdu.Length + 1] = (byte)(crc >> 8);

            ProtocolResponse decoded = _codec.Decode(response);

            Assert.True(decoded.IsSuccess);
        }

        [Fact]
        public void Decode_InvalidCrc_ReturnsError()
        {
            byte[] response = new byte[]
            {
                0x01,       // Slave address
                0x03,       // Function code
                0x02,       // Byte count
                0x00, 0x64, // Data
                0xFF, 0xFF  // Invalid CRC
            };

            ProtocolResponse decoded = _codec.Decode(response);

            Assert.False(decoded.IsSuccess);
        }
    }

    public class ModbusAsciiMSpecCodec_TestDecodeTests
    {
        private readonly ModbusAsciiMSpecCodec _codec = new();

        [Fact]
        public void Decode_ReadHoldingRegistersResponse_ValidLrc_ReturnsData()
        {
            string asciiFrame = ":010302006496\r\n";
            byte[] response = System.Text.Encoding.ASCII.GetBytes(asciiFrame);

            ProtocolResponse decoded = _codec.Decode(response);

            Assert.True(decoded.IsSuccess);
        }

        [Fact]
        public void Decode_InvalidLrc_ReturnsError()
        {
            string asciiFrame = ":0103020064FF\r\n";
            byte[] response = System.Text.Encoding.ASCII.GetBytes(asciiFrame);

            ProtocolResponse decoded = _codec.Decode(response);

            Assert.False(decoded.IsSuccess);
        }

        [Fact]
        public void Decode_MissingStartColon_ReturnsError()
        {
            string asciiFrame = "010302006496\r\n";
            byte[] response = System.Text.Encoding.ASCII.GetBytes(asciiFrame);

            ProtocolResponse decoded = _codec.Decode(response);

            Assert.False(decoded.IsSuccess);
        }

        [Fact]
        public void Decode_MissingEndMarkers_ReturnsError()
        {
            string asciiFrame = ":010302006496";
            byte[] response = System.Text.Encoding.ASCII.GetBytes(asciiFrame);

            ProtocolResponse decoded = _codec.Decode(response);

            Assert.False(decoded.IsSuccess);
        }
    }
#pragma warning restore CS0612
}
