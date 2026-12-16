using System.Collections.Generic;
using System.Linq;
using Transport.Modbus.Codec;
using Transport.Modbus.Server;
using Transport.MSpec.Runtime;
using Transport.MSpec.Server;
using Xunit;

namespace Transport.Modbus.Server.Tests
{
    /// <summary>
    ///     出处锁：服务端的应答帧必须**由 <see cref="MSpecServerDeclaration"/> 产出**，不是 C# 里另写的字节路径。
    ///     <para>
    ///         判据有三条，缺一条都不足以证明「声明面真的在跑」：
    ///         <list type="number">
    ///             <item>处理器为该驱动**建过声明面运行时**（<see cref="ModbusDeclarationGateway.IsRuntimeCreated"/>：
    ///                  建运行时的唯一路径是「读 <c>modbus-server.mspec</c> + 校验 + 注册扩展点」）；</item>
    ///             <item>拿**同一份声明文件**独立构造一个 <see cref="MSpecServerRuntime"/>，重放同一帧请求 ⇒
    ///                  应答帧与处理器输出**逐字节相同**（处理器没有第二条可以分叉的实现路径）；</item>
    ///             <item>声明里确实有该命令的应答计划（case 名 + 效果原语）—— 帧形状的出处写在语料里。</item>
    ///         </list>
    ///     </para>
    ///     <para>
    ///         三条覆盖 TCP / RTU / ASCII 三份 profile：三者的差别（外壳字段、CRC/LRC）也全部来自声明，
    ///         所以同一帧在两条路径上必须逐字节相同。
    ///     </para>
    /// </summary>
    public class ServerDeclarationProvenanceTests
    {
        private const byte UnitId = 0x01;

        [Theory]
        [InlineData("MODBUS_TCP", "modbus-tcp", "ModbusTcpMSpecCodec")]
        [InlineData("MODBUS_RTU", "modbus-rtu", "ModbusRtuMSpecCodec")]
        [InlineData("MODBUS_ASCII", "modbus-ascii", "ModbusAsciiMSpecCodec")]
        public void ResponseFrame_IsProducedByTheDeclarationRuntime(string driverType, string profileName, string codecName)
        {
            DataStore store = new();
            store.WriteHoldingRegisters(10, [0x1234, 0x5678]);

            ModbusPduHandler handler = new(store);
            byte[] requestFrame = BuildReadHoldingRegistersRequest(codecName, 10, 2);

            ModbusPduHandler.AduProcessingResult result = handler.ProcessRequestAdu(driverType, requestFrame);

            // ① 声明面运行时确实被建起来了（唯一路径 = 读 modbus-server.mspec 并校验）。
            Assert.True(
                handler.Declaration.IsRuntimeCreated(driverType),
                $"{driverType}: 处理器没有为该驱动建声明面运行时。");

            // ② 同一份声明文件 + 同一份数据源，独立构造运行时重放同一帧 ⇒ 应答逐字节相同。
            MSpecServerDeclaration declaration = MSpecServerDeclaration.LoadEmbedded(
                ModbusDeclarationGateway.DeclarationFile,
                ModbusDeclarationGateway.HostCorpusFile,
                profileName);

            MSpecServerRuntime replay = new(
                declaration,
                new ModbusRangeDataSource(store),
                staticCallHandler: ModbusCompiledChannel.StaticCallHandler,
                customEffects: ModbusCompositeEffects.Build(store));

            MSpecServerResponse replayed = replay.Handle(requestFrame);

            Assert.Equal(result.ResponseFrame, replayed.Frame);
            Assert.True(result.ResponseFrame.Length > 0, $"{driverType}: 应答帧为空。");

            // ③ 帧形状的出处写在语料里：读保持寄存器 = range-read + 读保持寄存器应答 case。
            MSpecServerOperation operation = declaration.Operations.Single(item => item.Name == "read-holding-registers");
            Assert.Equal(MSpecServerEffect.RangeRead, operation.Effect);
            Assert.NotNull(operation.Reply);
            Assert.Equal("ModbusPDUReadHoldingRegistersResponse", operation.Reply!.CaseName);
        }

        /// <summary>
        ///     反证：声明面之外的判别值（不在 <c>commandMap</c> 的 19 条里）一律按错误表的
        ///     <c>unknown-command</c>（= ILLEGAL_FUNCTION）拒绝 —— 拒绝帧同样出自声明面，没有手写回落分支。
        /// </summary>
        [Fact]
        public void UndeclaredCommand_IsRejectedByTheDeclarationErrorTable()
        {
            DataStore store = new();
            ModbusPduHandler handler = new(store);

            // 0x42 不在 commandMap 里；请求帧由客户端 codec 产出（外壳合规，只有命令码是表外的）。
            ProtocolRequest request = new()
            {
                FunctionCode = 0x42,
                SlaveAddress = UnitId,
                StartAddress = 0,
                Quantity = 1
            };
            byte[] requestFrame = new ModbusTcpMSpecCodec().Encode(request);

            ModbusPduHandler.AduProcessingResult result = handler.ProcessRequestAdu("MODBUS_TCP", requestFrame);

            Assert.True(result.IsErrorResponse);
            Assert.Equal(0x01, result.ErrorCode);
            Assert.Equal(0xC2, result.ResponseFrame[7]);

            MSpecServerDeclaration declaration = MSpecServerDeclaration.LoadEmbedded(
                ModbusDeclarationGateway.DeclarationFile,
                ModbusDeclarationGateway.HostCorpusFile,
                "modbus-tcp");
            Assert.False(declaration.CommandMap.ContainsKey("66"), "0x42 不应出现在声明面的命令表里。");
        }

        private static byte[] BuildReadHoldingRegistersRequest(string codecName, int startAddress, int quantity)
        {
            ProtocolRequest request = new()
            {
                FunctionCode = 0x03,
                SlaveAddress = UnitId,
                StartAddress = startAddress,
                Quantity = quantity
            };

            switch (codecName)
            {
                case "ModbusTcpMSpecCodec":
                    return new ModbusTcpMSpecCodec().Encode(request);

                case "ModbusRtuMSpecCodec":
                    return new ModbusRtuMSpecCodec().Encode(request);

                case "ModbusAsciiMSpecCodec":
                    // ASCII 声明面的请求根是**折叠后的二进制 ADU**（address + PDU + LRC）：
                    // 文本外壳只到 server/codec 这一层，与服务端 ReceiveLoop 的折叠口径一致。
                    byte[] asciiText = new ModbusAsciiMSpecCodec().Encode(request);
                    return ModbusAsciiHexFraming.TryDecode(asciiText, out byte[]? binaryAdu)
                        ? binaryAdu!
                        : throw new InvalidOperationException("ASCII 请求帧折叠失败。");

                default:
                    throw new ArgumentOutOfRangeException(nameof(codecName), codecName, "未知的客户端 codec。");
            }
        }
    }
}
