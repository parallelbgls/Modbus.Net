using Transport.Modbus.Codec;
using Transport.Modbus.Server;
using Xunit;

namespace Transport.Modbus.Server.Tests
{
    /// <summary>
    ///     同路径探针：客户端 codec（ModbusTcp/RtuMSpecCodec）构造请求帧 →
    ///     Server 声明面处理（ProcessRequestAdu → transport/modbus-server.mspec 的运行时）
    ///     → 客户端 codec 解码响应帧。
    ///     任何一侧与 modbus.mspec 分叉都会在这里字节级失败 —— 这正是
    ///     修正前手写 Server 解析路径的回归防线。
    /// </summary>
    public class ServerClientInteropTests
    {
        [Fact]
        public void Tcp_ClientCodecRequest_ServerEngineResponse_ClientDecodes()
        {
            ModbusPduHandler handler = new ModbusPduHandler(new DataStore());
            ModbusTcpMSpecCodec clientCodec = new ModbusTcpMSpecCodec();

            // Read 2 holding registers from address 10 (4X), unit 1
            ProtocolRequest request = new ProtocolRequest
            {
                FunctionCode = 0x03,
                SlaveAddress = 1,
                StartAddress = 10,
                Quantity = 2
            };
            byte[] requestFrame = clientCodec.Encode(request);

            ModbusPduHandler.AduProcessingResult result = handler.ProcessRequestAdu("MODBUS_TCP", requestFrame);

            Assert.Equal(1, result.UnitId);
            Assert.Equal(0x03, result.FunctionCode);
            Assert.Equal(10, result.StartAddress);
            Assert.Equal(2, result.Quantity);
            Assert.False(result.IsErrorResponse);

            // Client codec decodes the server's engine-encoded response frame
            ProtocolResponse response = clientCodec.Decode(result.ResponseFrame);
            Assert.True(response.IsSuccess, $"client decode failed: ec={response.ErrorCode}");
            Assert.NotNull(response.Data);
        }

        [Fact]
        public void Rtu_ClientCodecRequest_ServerEngineResponse_ClientDecodes()
        {
            DataStore dataStore = new DataStore();
            ModbusPduHandler handler = new ModbusPduHandler(dataStore);
            ModbusRtuMSpecCodec clientCodec = new ModbusRtuMSpecCodec();

            ProtocolRequest request = new ProtocolRequest
            {
                FunctionCode = 0x06,
                SlaveAddress = 1,
                StartAddress = 5,
                WriteData = [0x12, 0x34]
            };
            byte[] requestFrame = clientCodec.Encode(request);

            ModbusPduHandler.AduProcessingResult result = handler.ProcessRequestAdu("MODBUS_RTU", requestFrame);

            Assert.Equal(1, result.UnitId);
            Assert.Equal(0x06, result.FunctionCode);
            Assert.False(result.IsErrorResponse);

            // WriteSingleRegister echoes; verify data store received the value
            Assert.Equal(0x1234, dataStore.ReadHoldingRegisters(5, 1)[0]);

            ProtocolResponse response = clientCodec.Decode(result.ResponseFrame);
            Assert.True(response.IsSuccess, $"client decode failed: ec={response.ErrorCode}");
        }

        [Fact]
        public void Tcp_UnknownFunctionCode_ReturnsIllegalFunctionViaEngine()
        {
            ModbusPduHandler handler = new ModbusPduHandler(new DataStore());
            ModbusTcpMSpecCodec clientCodec = new ModbusTcpMSpecCodec();

            ProtocolRequest request = new ProtocolRequest
            {
                FunctionCode = 0x42, // not in the mspec typeSwitch → IllegalFunction
                SlaveAddress = 1,
                StartAddress = 0,
                Quantity = 1
            };
            byte[] requestFrame = clientCodec.Encode(request);

            ModbusPduHandler.AduProcessingResult result = handler.ProcessRequestAdu("MODBUS_TCP", requestFrame);

            Assert.True(result.IsErrorResponse);
            Assert.Equal(0x01, result.ErrorCode); // ILLEGAL_FUNCTION
            Assert.Equal(0xC2, result.ResponseFrame[7]); // FC | 0x80 at PDU start
        }
    }
}
