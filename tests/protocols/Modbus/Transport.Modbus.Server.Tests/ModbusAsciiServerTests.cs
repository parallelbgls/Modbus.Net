using System.Reflection;
using System.Text;
using Transport.Modbus.Codec;
using Transport.Modbus.Server;
using Transport.MSpec.Runtime;
using Xunit;

namespace Transport.Modbus.Server.Tests
{
    /// <summary>
    ///     Modbus ASCII 从站：文本外壳（<c>':'</c> + hex + <c>CR LF</c>）的唯一实现在
    ///     <c>Transport.Modbus.Codec.ModbusAsciiHexFraming</c>（与客户端 codec 同一份）；
    ///     ADU 内所有字段（含 LRC）由 <c>modbus.mspec</c> + 引擎产出与校验。
    ///     <para>
    ///         已删除的手写件：<c>CalculateLrc</c> / <c>BuildAsciiBinaryResponse</c> /
    ///         <c>ValidateLrc</c> / <c>HexToNibble</c>（要么手拼整帧、要么重复 hex 折叠）。
    ///         现在的测试只走两条真实路径：HexFraming（外壳）与 ProcessRequestAdu（引擎）。
    ///     </para>
    /// </summary>
    public class ModbusAsciiServerTests
    {
        private const byte UnitId = 0x01;

        // ──────────────────────────────────────────────
        //  文本外壳（唯一实现 = ModbusAsciiHexFraming）
        // ──────────────────────────────────────────────

        [Fact]
        public void EncodeAsciiResponse_ProducesCorrectFrame()
        {
            byte[] binaryFrame = [0x01, 0x03, 0x00, 0x00, 0x00, 0x01, 0xFC];

            byte[] result = ModbusAsciiServer.EncodeAsciiResponse(binaryFrame);

            byte[] expected = Encoding.ASCII.GetBytes(":010300000001FC\r\n");
            Assert.Equal(expected, result);
        }

        [Fact]
        public void EncodeAsciiResponse_UsesUpperCaseHex()
        {
            byte[] result = ModbusAsciiServer.EncodeAsciiResponse([0xAB, 0xCD, 0xEF]);

            Assert.Equal(Encoding.ASCII.GetBytes(":ABCDEF\r\n"), result);
        }

        [Fact]
        public void EncodeAsciiResponse_RoundTripsThroughDecodeAsciiFrame()
        {
            byte[] binaryFrame = [0x01, 0x03, 0x02, 0x00, 0x64, 0x96];

            byte[] asciiFrame = ModbusAsciiServer.EncodeAsciiResponse(binaryFrame);
            byte[]? decoded = CallDecodeAsciiFrame(asciiFrame, asciiFrame.Length);

            Assert.Equal(binaryFrame, decoded);
        }

        [Fact]
        public void DecodeAsciiFrame_ValidFrame_DecodesCorrectly()
        {
            byte[] raw = Encoding.ASCII.GetBytes(":0103020064FA\r\n");

            byte[]? result = CallDecodeAsciiFrame(raw, raw.Length);

            Assert.NotNull(result);
            Assert.Equal(new byte[] { 0x01, 0x03, 0x02, 0x00, 0x64, 0xFA }, result);
        }

        [Fact]
        public void DecodeAsciiFrame_AcceptsLowerCaseHex()
        {
            byte[] raw = Encoding.ASCII.GetBytes(":01aB\r\n");

            byte[]? result = CallDecodeAsciiFrame(raw, raw.Length);

            Assert.Equal(new byte[] { 0x01, 0xAB }, result);
        }

        [Fact]
        public void DecodeAsciiFrame_OddHexLength_ReturnsNull()
        {
            byte[] raw = Encoding.ASCII.GetBytes(":010\r\n");

            byte[]? result = CallDecodeAsciiFrame(raw, raw.Length);

            Assert.Null(result);
        }

        [Fact]
        public void DecodeAsciiFrame_InvalidHexChar_ReturnsNull()
        {
            byte[] raw = Encoding.ASCII.GetBytes(":01G3\r\n");

            byte[]? result = CallDecodeAsciiFrame(raw, raw.Length);

            Assert.Null(result);
        }

        [Fact]
        public void DecodeAsciiFrame_TooShort_ReturnsNull()
        {
            byte[] raw = Encoding.ASCII.GetBytes(":01\r\n");

            byte[]? result = CallDecodeAsciiFrame(raw, raw.Length);

            Assert.Null(result);
        }

        [Fact]
        public void DecodeAsciiFrame_EmptyFrame_ReturnsNull()
        {
            byte[]? result = CallDecodeAsciiFrame([], 0);

            Assert.Null(result);
        }

        // ──────────────────────────────────────────────
        //  引擎路径（服务端流水线：ASCII → 二进制 ADU → 引擎 → 二进制响应 → ASCII）
        // ──────────────────────────────────────────────

        [Fact]
        public void EnginePath_ReadHoldingRegisters_AsciiRoundTripThroughServerPipeline()
        {
            DataStore dataStore = new DataStore();
            dataStore.WriteHoldingRegisters(0, [100, 200]);
            ModbusPduHandler.AduProcessingResult result = ProcessAscii(dataStore, 0x03, 0, 2);

            Assert.False(result.IsErrorResponse);
            Assert.Equal(0x03, result.FunctionCode);
            Assert.Equal(2, result.Quantity);

            byte[] responseAscii = ModbusAsciiServer.EncodeAsciiResponse(result.ResponseFrame);
            Assert.Equal((byte)':', responseAscii[0]);
            Assert.Equal((byte)'\r', responseAscii[^2]);
            Assert.Equal((byte)'\n', responseAscii[^1]);

            ProtocolResponse decoded = new ModbusAsciiMSpecCodec().Decode(responseAscii);
            Assert.True(decoded.IsSuccess, $"client decode failed: ec={decoded.ErrorCode}");
            Assert.Equal(4, decoded.Data!.Value.Length);
        }

        [Fact]
        public void EnginePath_ReadInputRegisters_AsciiRoundTrip()
        {
            DataStore dataStore = new DataStore();
            dataStore.SetInputRegisters(0, [1000, 2000, 3000]);
            ModbusPduHandler.AduProcessingResult result = ProcessAscii(dataStore, 0x04, 0, 3);

            Assert.Equal(0x04, result.FunctionCode);
            byte[] ascii = ModbusAsciiServer.EncodeAsciiResponse(result.ResponseFrame);
            ProtocolResponse decoded = new ModbusAsciiMSpecCodec().Decode(ascii);

            Assert.True(decoded.IsSuccess);
            Assert.Equal(6, decoded.Data!.Value.Length);
        }

        [Fact]
        public void EnginePath_ReadCoils_AsciiRoundTrip()
        {
            DataStore dataStore = new DataStore();
            dataStore.WriteCoils(0, [true, false, true, false, true, false, true, false]);
            ModbusPduHandler.AduProcessingResult result = ProcessAscii(dataStore, 0x01, 0, 8);

            byte[] ascii = ModbusAsciiServer.EncodeAsciiResponse(result.ResponseFrame);
            ProtocolResponse decoded = new ModbusAsciiMSpecCodec().Decode(ascii);

            Assert.True(decoded.IsSuccess);
            Assert.Equal(0x55, decoded.Data!.Value.Span[0]);
        }

        [Fact]
        public void EnginePath_ReadDiscreteInputs_AsciiRoundTrip()
        {
            DataStore dataStore = new DataStore();
            dataStore.SetDiscreteInputs(0, [true, true, false, false, true, true, false, false]);
            ModbusPduHandler.AduProcessingResult result = ProcessAscii(dataStore, 0x02, 0, 8);

            byte[] ascii = ModbusAsciiServer.EncodeAsciiResponse(result.ResponseFrame);
            ProtocolResponse decoded = new ModbusAsciiMSpecCodec().Decode(ascii);

            Assert.True(decoded.IsSuccess);
            Assert.Equal(0x33, decoded.Data!.Value.Span[0]);
        }

        [Fact]
        public void EnginePath_WriteSingleRegister_AsciiRoundTrip()
        {
            DataStore dataStore = new DataStore();
            ModbusPduHandler.AduProcessingResult result = ProcessAscii(dataStore, 0x06, 5, 1, [0x12, 0x34]);

            Assert.False(result.IsErrorResponse);
            Assert.Equal((ushort)0x1234, dataStore.ReadHoldingRegisters(5, 1)[0]);

            byte[] ascii = ModbusAsciiServer.EncodeAsciiResponse(result.ResponseFrame);
            ProtocolResponse decoded = new ModbusAsciiMSpecCodec().Decode(ascii);
            Assert.True(decoded.IsSuccess);
        }

        [Fact]
        public void EnginePath_ResponseLrc_SumsToZero()
        {
            DataStore dataStore = new DataStore();
            dataStore.WriteHoldingRegisters(0, [0x0102]);
            ModbusPduHandler.AduProcessingResult result = ProcessAscii(dataStore, 0x03, 0, 1);

            byte sum = 0;
            foreach (byte b in result.ResponseFrame)
            {
                sum += b;
            }

            Assert.Equal(0, sum); // LRC = -(addr+PDU) 的二补数 ⇒ 整帧字节和 ≡ 0
        }

        [Fact]
        public void EnginePath_CorruptedLrc_ThrowsChecksumException()
        {
            DataStore dataStore = new DataStore();
            ModbusPduHandler handler = new ModbusPduHandler(dataStore);
            byte[] requestAscii = new ModbusAsciiMSpecCodec().Encode(new ProtocolRequest
            {
                FunctionCode = 0x03,
                SlaveAddress = UnitId,
                StartAddress = 0,
                Quantity = 1
            });
            byte[]? binary = CallDecodeAsciiFrame(requestAscii, requestAscii.Length);
            Assert.NotNull(binary);
            binary![^1] ^= 0xFF; // 破坏 LRC

            Assert.Throws<MSpecChecksumException>(() => handler.ProcessRequestAdu("MODBUS_ASCII", binary));
        }

        [Fact]
        public void EnginePath_TruncatedAdu_Throws()
        {
            ModbusPduHandler handler = new ModbusPduHandler(new DataStore());

            Assert.ThrowsAny<Exception>(() => handler.ProcessRequestAdu("MODBUS_ASCII", [0x01, 0x03, 0x00]));
        }

        [Fact]
        public void EnginePath_ZeroQuantity_ReturnsEngineEncodedIllegalDataValue()
        {
            DataStore dataStore = new DataStore();
            ModbusPduHandler handler = new ModbusPduHandler(dataStore);
            // quantity = 0（客户端 codec 的数量守卫会挡住，所以测试侧拼一帧坏请求）
            byte[] binaryAdu = BinaryAdu(UnitId, [0x03, 0x00, 0x0A, 0x00, 0x00]);

            ModbusPduHandler.AduProcessingResult result = handler.ProcessRequestAdu("MODBUS_ASCII", binaryAdu);

            Assert.True(result.IsErrorResponse);
            Assert.Equal((byte)ModbusErrorCode.IllegalDataValue, result.ErrorCode);
            Assert.Equal(0x83, result.ResponseFrame[1]);
            Assert.Equal(0x03, result.ResponseFrame[2]);
            Assert.Equal(0, LrcSum(result.ResponseFrame));
        }

        // ──────────────────────────────────────────────
        //  辅助
        // ──────────────────────────────────────────────

        private static ModbusPduHandler.AduProcessingResult ProcessAscii(
            DataStore dataStore, byte functionCode, int startAddress, int quantity, byte[]? writeData = null)
        {
            ModbusPduHandler handler = new ModbusPduHandler(dataStore);
            ProtocolRequest request = new()
            {
                FunctionCode = functionCode,
                SlaveAddress = UnitId,
                StartAddress = startAddress,
                Quantity = quantity,
                WriteData = writeData
            };
            byte[] requestAscii = new ModbusAsciiMSpecCodec().Encode(request);
            byte[]? binary = CallDecodeAsciiFrame(requestAscii, requestAscii.Length);
            Assert.NotNull(binary);
            return handler.ProcessRequestAdu("MODBUS_ASCII", binary!);
        }

        private static int LrcSum(byte[] frame)
        {
            int sum = 0;
            foreach (byte b in frame)
            {
                sum += b;
            }

            return sum % 256;
        }

        /// <summary>测试侧拼一帧 ASCII 二进制 ADU（addr + PDU + LRC），只为造坏请求。</summary>
        private static byte[] BinaryAdu(byte unitId, byte[] pdu)
        {
            byte[] frame = new byte[1 + pdu.Length + 1];
            frame[0] = unitId;
            Array.Copy(pdu, 0, frame, 1, pdu.Length);
            byte sum = 0;
            for (int i = 0; i < frame.Length - 1; i++)
            {
                sum += frame[i];
            }

            frame[^1] = (byte)(-(sbyte)sum);
            return frame;
        }

        private static byte[]? CallDecodeAsciiFrame(byte[] raw, int length)
        {
            MethodInfo? method = typeof(ModbusAsciiServer).GetMethod("DecodeAsciiFrame", BindingFlags.NonPublic | BindingFlags.Static);
            Assert.NotNull(method);
            return (byte[]?)method.Invoke(null, [raw, length]);
        }
    }
}
