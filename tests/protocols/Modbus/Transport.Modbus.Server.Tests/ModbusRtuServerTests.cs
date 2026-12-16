using Transport.Modbus.Codec;
using Transport.Modbus.Server;
using Transport.MSpec.Runtime;
using Xunit;

namespace Transport.Modbus.Server.Tests
{
    /// <summary>
    ///     Modbus RTU 从站：CRC 与整帧一律走引擎（<see cref="ModbusPduHandler.ProcessRequestAdu" />）。
    ///     <para>
    ///         历史包袱已删除：<c>ModbusRtuServer.ValidateCrc/BuildRtuResponse/CreateErrorResponse</c>
    ///         三个手写字节拼装助手不再存在（整帧 CRC 手算属出界形态）。
    ///         本文件里的测试因此改为：请求帧由**客户端 codec**（引擎）产出 → 服务端引擎处理 →
    ///         响应帧用 <see cref="Crc16Helper" /> 只做**校验**（不是拼装）、并回喂客户端 codec 解码。
    ///     </para>
    /// </summary>
    public class ModbusRtuServerTests
    {
        private const byte UnitId = 0x01;

        [Fact]
        public void CalculateCrc16_RoundTrip_MatchesHelperOnFrameTail()
        {
            byte[] frame = RtuFrame(UnitId, [0x03, 0x00, 0x00, 0x00, 0x01]);

            ushort expected = Crc16Helper.Calculate(frame, 0, frame.Length - 2);
            ushort carried = (ushort)(frame[^2] | (frame[^1] << 8));

            Assert.Equal(expected, carried);
        }

        [Fact]
        public void CalculateCrc16_AllZeros_ReturnsNonZeroCrc()
        {
            byte[] data = [0x00, 0x00, 0x00, 0x00];

            ushort crc = Crc16Helper.Calculate(data, 0, data.Length);

            Assert.NotEqual((ushort)0, crc);
        }

        [Fact]
        public void CalculateCrc16_SingleByte_ReturnsCorrectCrc()
        {
            byte[] data = [0x01];

            ushort crc = Crc16Helper.Calculate(data, 0, data.Length);

            Assert.Equal((ushort)0x807E, crc);
        }

        [Fact]
        public void CalculateCrc16_EmptyData_ReturnsInitialValue()
        {
            byte[] data = [];

            ushort crc = Crc16Helper.Calculate(data, 0, data.Length);

            Assert.Equal((ushort)0xFFFF, crc);
        }

        [Fact]
        public void SameGenerateCrc16_Idempotent()
        {
            byte[] data = [0x01, 0x06, 0x00, 0x01, 0x00, 0x03];

            ushort crc1 = Crc16Helper.Calculate(data, 0, data.Length);
            ushort crc2 = Crc16Helper.Calculate(data, 0, data.Length);

            Assert.Equal(crc1, crc2);
        }

        [Fact]
        public void EnginePath_ReadHoldingRegisters_ResponseFrameHasValidCrc()
        {
            DataStore dataStore = new DataStore();
            dataStore.WriteHoldingRegisters(10, [0x1122, 0x3344]);
            ModbusPduHandler handler = new ModbusPduHandler(dataStore);

            byte[] request = new ModbusRtuMSpecCodec().Encode(new ProtocolRequest
            {
                FunctionCode = 0x03,
                SlaveAddress = UnitId,
                StartAddress = 10,
                Quantity = 2
            });

            ModbusPduHandler.AduProcessingResult result = handler.ProcessRequestAdu("MODBUS_RTU", request);

            Assert.Equal(UnitId, result.UnitId);
            Assert.Equal(0x03, result.FunctionCode);
            Assert.False(result.IsErrorResponse);
            Assert.Equal(UnitId, result.ResponseFrame[0]);
            Assert.Equal(0x03, result.ResponseFrame[1]);
            Assert.Equal(4, result.ResponseFrame[2]); // byteCount = 2 registers
            Assert.Equal(0x11, result.ResponseFrame[3]);
            Assert.Equal(0x22, result.ResponseFrame[4]);
            Assert.Equal(0x33, result.ResponseFrame[5]);
            Assert.Equal(0x44, result.ResponseFrame[6]);

            ushort expectedCrc = Crc16Helper.Calculate(result.ResponseFrame, 0, result.ResponseFrame.Length - 2);
            ushort carriedCrc = (ushort)(result.ResponseFrame[^2] | (result.ResponseFrame[^1] << 8));
            Assert.Equal(expectedCrc, carriedCrc);
        }

        [Fact]
        public void EnginePath_ReadHoldingRegisters_ResponseDecodesThroughClientCodec()
        {
            DataStore dataStore = new DataStore();
            dataStore.WriteHoldingRegisters(0, [100, 200, 300]);
            ModbusPduHandler handler = new ModbusPduHandler(dataStore);
            ModbusRtuMSpecCodec codec = new ModbusRtuMSpecCodec();

            byte[] request = codec.Encode(new ProtocolRequest
            {
                FunctionCode = 0x03,
                SlaveAddress = UnitId,
                StartAddress = 0,
                Quantity = 3
            });

            ModbusPduHandler.AduProcessingResult result = handler.ProcessRequestAdu("MODBUS_RTU", request);
            ProtocolResponse response = codec.Decode(result.ResponseFrame);

            Assert.True(response.IsSuccess, $"client decode failed: ec={response.ErrorCode}");
            Assert.NotNull(response.Data);
            Assert.Equal(6, response.Data!.Value.Length);
        }

        [Fact]
        public void EnginePath_ReadCoils_ResponseFrameHasValidCrc()
        {
            DataStore dataStore = new DataStore();
            dataStore.WriteCoils(0, [true, false, true, false, true, false, true, false]);
            ModbusPduHandler handler = new ModbusPduHandler(dataStore);

            byte[] request = new ModbusRtuMSpecCodec().Encode(new ProtocolRequest
            {
                FunctionCode = 0x01,
                SlaveAddress = UnitId,
                StartAddress = 0,
                Quantity = 8
            });

            ModbusPduHandler.AduProcessingResult result = handler.ProcessRequestAdu("MODBUS_RTU", request);

            Assert.Equal(0x01, result.FunctionCode);
            Assert.Equal(1, result.ResponseFrame[2]);
            Assert.Equal(0x55, result.ResponseFrame[3]);

            ushort expectedCrc = Crc16Helper.Calculate(result.ResponseFrame, 0, result.ResponseFrame.Length - 2);
            ushort carriedCrc = (ushort)(result.ResponseFrame[^2] | (result.ResponseFrame[^1] << 8));
            Assert.Equal(expectedCrc, carriedCrc);
        }

        [Fact]
        public void EnginePath_WriteSingleRegister_EchoesRequestAndUpdatesStore()
        {
            DataStore dataStore = new DataStore();
            ModbusPduHandler handler = new ModbusPduHandler(dataStore);

            byte[] request = new ModbusRtuMSpecCodec().Encode(new ProtocolRequest
            {
                FunctionCode = 0x06,
                SlaveAddress = UnitId,
                StartAddress = 5,
                WriteData = [0x12, 0x34]
            });

            ModbusPduHandler.AduProcessingResult result = handler.ProcessRequestAdu("MODBUS_RTU", request);

            Assert.False(result.IsErrorResponse);
            Assert.Equal(0x06, result.FunctionCode);
            // 响应 = 请求回显（addr + fc + addr(2) + value(2) + crc(2)）
            Assert.Equal(request[..^2], result.ResponseFrame[..^2]);
            Assert.Equal((ushort)0x1234, dataStore.ReadHoldingRegisters(5, 1)[0]);
        }

        [Fact]
        public void EnginePath_WriteMultipleRegisters_WritesAndAcks()
        {
            DataStore dataStore = new DataStore();
            ModbusPduHandler handler = new ModbusPduHandler(dataStore);

            byte[] request = new ModbusRtuMSpecCodec().Encode(new ProtocolRequest
            {
                FunctionCode = 0x10,
                SlaveAddress = UnitId,
                StartAddress = 7,
                Quantity = 2,
                WriteData = [0x00, 0x64, 0x00, 0xC8]
            });

            ModbusPduHandler.AduProcessingResult result = handler.ProcessRequestAdu("MODBUS_RTU", request);

            Assert.False(result.IsErrorResponse);
            Assert.Equal(0x10, result.FunctionCode);
            Assert.Equal(7, result.StartAddress);
            Assert.Equal(2, result.Quantity);
            Assert.Equal((ushort)100, dataStore.ReadHoldingRegisters(7, 1)[0]);
            Assert.Equal((ushort)200, dataStore.ReadHoldingRegisters(8, 1)[0]);
        }

        [Fact]
        public void EnginePath_CorruptedCrc_ThrowsChecksumException()
        {
            ModbusPduHandler handler = new ModbusPduHandler(new DataStore());
            byte[] frame = RtuFrame(UnitId, [0x03, 0x00, 0x00, 0x00, 0x01]);
            frame[^1] ^= 0xFF; // 破坏 CRC 高字节

            Assert.Throws<MSpecChecksumException>(() => handler.ProcessRequestAdu("MODBUS_RTU", frame));
        }

        [Fact]
        public void EnginePath_TruncatedFrame_Throws()
        {
            ModbusPduHandler handler = new ModbusPduHandler(new DataStore());
            byte[] frame = RtuFrame(UnitId, [0x03, 0x00, 0x00, 0x00, 0x01]);

            Assert.ThrowsAny<Exception>(() => handler.ProcessRequestAdu("MODBUS_RTU", frame.AsSpan(0, 4).ToArray()));
        }

        [Fact]
        public void EnginePath_EmptyFrame_Throws()
        {
            ModbusPduHandler handler = new ModbusPduHandler(new DataStore());

            Assert.ThrowsAny<Exception>(() => handler.ProcessRequestAdu("MODBUS_RTU", []));
        }

        [Fact]
        public void EnginePath_ZeroQuantity_ReturnsEngineEncodedIllegalDataValue()
        {
            DataStore dataStore = new DataStore();
            ModbusPduHandler handler = new ModbusPduHandler(dataStore);
            byte[] frame = RtuFrame(UnitId, [0x03, 0x00, 0x0A, 0x00, 0x00]); // quantity = 0

            ModbusPduHandler.AduProcessingResult result = handler.ProcessRequestAdu("MODBUS_RTU", frame);

            Assert.True(result.IsErrorResponse);
            Assert.Equal((byte)ModbusErrorCode.IllegalDataValue, result.ErrorCode);
            Assert.Equal(0x83, result.ResponseFrame[1]);
            Assert.Equal(0x03, result.ResponseFrame[2]);

            ushort expectedCrc = Crc16Helper.Calculate(result.ResponseFrame, 0, result.ResponseFrame.Length - 2);
            ushort carriedCrc = (ushort)(result.ResponseFrame[^2] | (result.ResponseFrame[^1] << 8));
            Assert.Equal(expectedCrc, carriedCrc);
        }

        /// <summary>
        ///     测试侧构造 RTU 帧（addr + PDU + CRC）：只为造出「CRC 非法 / 截断 / 数量越界」这类
        ///     产品代码已无法产出的坏帧。产品侧不再存在这样的拼装路径。
        /// </summary>
        private static byte[] RtuFrame(byte unitId, byte[] pdu)
        {
            byte[] frame = new byte[1 + pdu.Length + 2];
            frame[0] = unitId;
            Array.Copy(pdu, 0, frame, 1, pdu.Length);
            ushort crc = Crc16Helper.Calculate(frame, 0, frame.Length - 2);
            frame[^2] = (byte)(crc & 0xFF);
            frame[^1] = (byte)((crc >> 8) & 0xFF);
            return frame;
        }
    }
}
