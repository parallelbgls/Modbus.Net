using Transport.Modbus.Codec;
using Transport.MSpec;
using Transport.MSpec.Ast;
using Transport.MSpec.TestHelpers;

namespace Transport.Modbus.Tests.Codec
{
    /// <summary>
    /// Stage 2+.1 — verifies the Modbus TCP/RTU/ASCII codecs are driven by the MSpec
    /// runtime engine against the ModbusADU discriminated type (rootType = "ModbusADU"),
    /// rather than by hand-written ADU framing. These tests pin the engine-driven path:
    /// implicit MBAP length, mspec checksum-field CRC/LRC validation, and flattened
    /// typeSwitch case types exposed by the engine.
    /// </summary>
    public class ModbusEngineDrivenCodecTests
    {
        [Fact]
        public void AllCodecs_EngineResolvesModbusAduTypes()
        {
            foreach (MSpecProtocolCodec codec in new MSpecProtocolCodec[]
            {
                new ModbusTcpMSpecCodec(),
                new ModbusRtuMSpecCodec(),
                new ModbusAsciiMSpecCodec()
            })
            {
                CompiledCorpus engine = CompiledCorpus.FromCodec(codec);
                MSpecFile file = codec.GetMSpecFile();
                // The mspec exposes the ModbusADU discriminated root type that the codec is driven by.
                Assert.Contains(file.Types, t => t.Name == "ModbusADU");
                // 改判（引擎删除，编译式通道终态）：`ModbusRtuADU` 是 discriminatedType 的 **case**，
                // 生成代码不为 case 名单独发 ComputeLength 入口（可达类型才发）；长度仍按根通道验：
                // address(1)+pdu(5)+crc(2)=8。
                byte[] length = engine.Encode("ModbusADU",
                    new Dictionary<string, object>
                    {
                        ["_type"] = "ModbusRtuADU",
                        ["address"] = 1L,
                        ["pdu"] = new Dictionary<string, object>
                        {
                            ["errorFlag"] = false,
                            ["functionFlag"] = 6L,
                            ["_type"] = "ModbusPDUWriteSingleRegisterRequest",
                            ["address"] = 0L,
                            ["value"] = 1L
                        }
                    },
                    new Dictionary<string, object> { ["driverType"] = "MODBUS_RTU", ["response"] = false });
                Assert.Equal(8, length.Length);
            }
        }

        [Fact]
        public void Engine_ResolvesFlattenedModbusCaseTypes()
        {
            ModbusRtuMSpecCodec codec = new ModbusRtuMSpecCodec();
            CompiledCorpus engine = CompiledCorpus.FromCodec(codec);

            // PLC4X parity: each typeSwitch case is addressable as a standalone type.
            // Encoding the flattened RtuADU case with a request PDU yields address+pdu+crc.
            Dictionary<string, object> pduValues = new Dictionary<string, object>
            {
                ["errorFlag"] = false,
                ["functionFlag"] = 3L,
                ["_type"] = "ModbusPDUReadHoldingRegistersRequest",
                ["startingAddress"] = 0x006BL,
                ["quantity"] = 3L
            };
            Dictionary<string, object> values = new Dictionary<string, object>
            {
                ["_type"] = "ModbusRtuADU",
                ["address"] = 0x11L,
                ["pdu"] = pduValues
            };

            byte[] encoded = engine.Encode("ModbusADU", values,
                new Dictionary<string, object> { ["driverType"] = "MODBUS_RTU", ["response"] = false });

            // address(1) + fc(1) + startAddr(2) + quantity(2) + crc(2) = 8
            Assert.Equal(8, encoded.Length);
            Assert.Equal(0x11, encoded[0]);
            Assert.Equal(0x03, encoded[1]);

            // CRC over address+pdu, low byte first on the wire
            ushort expectedCrc = Transport.Crc16Helper.Calculate(encoded, 0, encoded.Length - 2);
            Assert.Equal((byte)(expectedCrc & 0xFF), encoded[encoded.Length - 2]);
            Assert.Equal((byte)(expectedCrc >> 8), encoded[encoded.Length - 1]);
        }

        [Fact]
        public void TcpCodec_ImplicitLengthField_ComputedByEngine()
        {
            ModbusTcpMSpecCodec codec = new ModbusTcpMSpecCodec();
            ProtocolRequest request = new Transport.ProtocolRequest { FunctionCode = 0x03, SlaveAddress = 1, StartAddress = 100, Quantity = 10 };
            byte[] frame = codec.Encode(request);

            // MBAP: txId(2) + protoId(2) + length(2) + unitId(1) + pdu(5) = 12
            Assert.Equal(12, frame.Length);
            // implicit length = unitIdentifier(1) + pdu(5) = 6, big-endian
            int declaredLength = (frame[4] << 8) | frame[5];
            Assert.Equal(6, declaredLength);
            // protocolIdentifier const = 0
            Assert.Equal(0, frame[2]);
            Assert.Equal(0, frame[3]);
        }

        [Fact]
        public void RtuCodec_ChecksumMismatch_RejectedByEngine()
        {
            ModbusRtuMSpecCodec codec = new ModbusRtuMSpecCodec();
            // Valid-looking read response with corrupted CRC
            byte[] frame = new byte[] { 0x01, 0x03, 0x02, 0x00, 0x64, 0xDE, 0xAD };
            ProtocolResponse decoded = codec.Decode(frame);
            Assert.False(decoded.IsSuccess);
            Assert.Equal(2, decoded.ErrorCode);
        }

        [Fact]
        public void RtuCodec_ValidResponse_ChecksumValidatedByEngine()
        {
            ModbusRtuMSpecCodec codec = new ModbusRtuMSpecCodec();
            byte[] pdu = new byte[] { 0x01, 0x03, 0x02, 0x00, 0x64 };
            ushort crc = Transport.Crc16Helper.Calculate(pdu, 0, pdu.Length);
            byte[] frame = new byte[pdu.Length + 2];
            Array.Copy(pdu, frame, pdu.Length);
            frame[pdu.Length] = (byte)(crc & 0xFF);
            frame[pdu.Length + 1] = (byte)(crc >> 8);

            ProtocolResponse decoded = codec.Decode(frame);
            Assert.True(decoded.IsSuccess);
        }

        [Fact]
        public void AsciiCodec_LrcValidatedByEngine()
        {
            ModbusAsciiMSpecCodec codec = new ModbusAsciiMSpecCodec();
            // Valid read response : 01 03 02 00 64 LRC FB
            string asciiFrame = ":010302006496\r\n";
            ProtocolResponse decoded = codec.Decode(System.Text.Encoding.ASCII.GetBytes(asciiFrame));
            Assert.True(decoded.IsSuccess);

            // Corrupt the LRC
            string badFrame = ":0103020064FF\r\n";
            ProtocolResponse badDecoded = codec.Decode(System.Text.Encoding.ASCII.GetBytes(badFrame));
            Assert.False(badDecoded.IsSuccess);
            Assert.Equal(2, badDecoded.ErrorCode);
        }
    }
}
