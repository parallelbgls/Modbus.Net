using Transport.Modbus.Codec;
using Transport.Modbus.Server;
using Xunit;

namespace Transport.Modbus.Server.Tests
{
    /// <summary>
    ///     异常应答 PDU（<c>fc|0x80</c> + 异常码）由**引擎**编码 <c>ModbusPDUError</c>：
    ///     这是 Server 侧最后一处手写字节拼装（<c>new byte[] { fc|0x80, code }</c>）的替代物。
    ///     <para>
    ///         下面用规格公式 <c>{fc|0x80, code}</c> 只做**校验**：期望值在测试侧给出，
    ///         实际字节由 <c>modbus.mspec</c> 的 <c>ModbusPDUError</c> case 产出。
    ///         语料里 enum 的 10 个成员逐一覆盖，任何一个成员名/宽度漂移都会在这里变红。
    ///     </para>
    /// </summary>
    public class EngineEncodedExceptionPduTests
    {
        [Theory]
        [InlineData(0x03, ModbusErrorCode.IllegalFunction, 0x01)]
        [InlineData(0x03, ModbusErrorCode.IllegalDataAddress, 0x02)]
        [InlineData(0x03, ModbusErrorCode.IllegalDataValue, 0x03)]
        [InlineData(0x10, ModbusErrorCode.SlaveDeviceFailure, 0x04)]
        [InlineData(0x01, ModbusErrorCode.Acknowledge, 0x05)]
        [InlineData(0x02, ModbusErrorCode.SlaveDeviceBusy, 0x06)]
        [InlineData(0x04, ModbusErrorCode.NegativeAcknowledge, 0x07)]
        [InlineData(0x05, ModbusErrorCode.MemoryParityError, 0x08)]
        [InlineData(0x16, ModbusErrorCode.GatewayPathUnavailable, 0x0A)]
        [InlineData(0x17, ModbusErrorCode.GatewayTargetDeviceFailedToRespond, 0x0B)]
        public void ExceptionPdu_IsEngineEncoded_ForEverySpecErrorCode(byte functionCode, ModbusErrorCode errorCode, byte expectedCode)
        {
            ModbusPduHandler handler = new ModbusPduHandler(new DataStore());

            byte[] pdu = handler.EncodeErrorPdu(functionCode, errorCode);

            Assert.Equal(2, pdu.Length);
            Assert.Equal((byte)(functionCode | 0x80), pdu[0]);
            Assert.Equal(expectedCode, pdu[1]);
        }

        [Fact]
        public void ExceptionPdu_SurvivesClientDecode()
        {
            ModbusPduHandler handler = new ModbusPduHandler(new DataStore());
            byte[] pdu = handler.EncodeErrorPdu(0x03, ModbusErrorCode.IllegalDataValue);

            // 客户端 codec 侧：把异常 PDU 装进 TCP ADU 后解码，确认异常码可读回。
            ModbusTcpMSpecCodec codec = new ModbusTcpMSpecCodec();
            ProtocolRequest request = new ProtocolRequest { FunctionCode = 0x03, SlaveAddress = 1, StartAddress = 0, Quantity = 1 };
            byte[] adu = codec.Encode(request);
            Array.Copy(pdu, 0, adu, 7, 2); // MBAP(7) 之后的 PDU 换成异常应答

            ProtocolResponse response = codec.Decode(adu);

            Assert.False(response.IsSuccess);
            Assert.Equal(3, response.ErrorCode);
        }

        [Fact]
        public void ExceptionPdu_EmptyRequestPath_StillTwoBytes()
        {
            ModbusPduHandler handler = new ModbusPduHandler(new DataStore());

            byte[] response = handler.HandlePdu([]);

            Assert.Equal(2, response.Length);
            Assert.Equal(0x80, response[0]);
            Assert.Equal(0x01, response[1]);
        }
    }
}
