using Microsoft.Extensions.Logging;
using Transport.Modbus.Codec;
using Transport.MSpec.Runtime;
using Transport.MSpec.Server;

namespace Transport.Modbus.Server
{
    /// <summary>
    ///     Modbus PDU 处理器（**声明面单轨**：19 条命令全部由 <c>transport/modbus-server.mspec</c> 分派）。
    ///     请求 PDU 由 <c>ModbusCompiledCodec</c>（<c>modbus.mspec</c> 的生成代码）按
    ///     <c>ModbusPDU(response=false)</c> 判别类型解码，响应 PDU（含异常应答）由同一通道按
    ///     <c>ModbusPDU(response=true)</c> 编码 —— 与客户端 codec 共用同一份生成代码与同一份
    ///     STATIC_CALL 处理器（<see cref="ModbusCompiledChannel"/>），消除手写解析与
    ///     mspec 的分叉。
    ///     <para>
    ///         🔴 本类**没有命令分派**：没有「case 名 switch」、也没有按命令码查表的
    ///         C# 字典。「哪条命令归谁处理」只由语料决定 ——
    ///         <see cref="ModbusDeclarationGateway"/> 按 <c>commandMap</c> 归一出 op 名、按 op 的
    ///         <c>effect</c> 执行原语（区间读写 / 登记的宿主扩展点）。
    ///         未声明的判别值不属于声明面：按 profile 错误表的 <c>unknown-command</c> 拒绝（= ILLEGAL_FUNCTION），
    ///         没有第二套手写分支可以回落。
    ///     </para>
    ///     <para>
    ///         🔴 本类**不含任何手写报文拼装**：连 2 字节异常应答（<c>fc|0x80</c> + code）也由生成代码
    ///         编码 <c>ModbusPDUError</c>；`EncodeErrorPdu` 只剩「解不出 / 未声明的 PDU」这类**声明面之外**
    ///         的框架兜底（它们的请求树根本不足以走应答模板）。剩下的 <c>new byte[n]</c> 只出现在值转换
    ///         （寄存器 ⇄ 大端字节串，已随复合命令迁到 <see cref="ModbusCompositeEffects"/>）与框架缓冲
    ///         （socket/串口读缓冲），由 <c>ServerPduByteAssemblyLockTests</c> 静态把关。
    ///     </para>
    /// </summary>
    public class ModbusPduHandler
    {
        private readonly ILogger? _logger;

        /// <summary>声明面网关（19 条命令；未声明的命令按错误表拒绝）。</summary>
        private readonly ModbusDeclarationGateway _declaration;

        /// <summary>可选复刻层兼容开关（null = 严格 Modbus 语义）。</summary>
        private readonly ModbusServerCompatibilityOptions? _compatibility;

        public ModbusPduHandler(
            IModbusDataStore dataStore,
            ILogger? logger = null,
            ModbusServerCompatibilityOptions? compatibility = null)
        {
            _logger = logger;
            _compatibility = compatibility;
            _declaration = new ModbusDeclarationGateway(dataStore, logger, compatibility);
        }

        /// <summary>
        ///     声明面网关（诊断/测试用）。<c>IsRuntimeCreated(driverType)</c> 为 <c>true</c> ⇒ 该驱动的应答
        ///     确实由 <see cref="MSpecServerRuntime"/> 按 <c>modbus-server.mspec</c> 跑过（建运行时的唯一路径）。
        /// </summary>
        internal ModbusDeclarationGateway Declaration => _declaration;

        /// <summary>
        ///     预热某个驱动的声明面运行时（服务端 Start 调用）。
        /// </summary>
        /// <param name="driverType">驱动判别值（TCP / RTU / ASCII）。</param>
        internal void WarmUpDeclaration(string driverType) => _declaration.Prime(driverType);

        /// <summary>
        ///     处理 PDU 请求并返回响应 PDU 字节。
        /// </summary>
        /// <remarks>
        ///     纯 PDU 入口把帧补成一条 TCP ADU 再走与 <see cref="ProcessRequestAdu"/> 同一条声明路径
        ///     （外壳字节由编译式通道产出），应答 ADU 再拆回 PDU。
        /// </remarks>
        public byte[] HandlePdu(byte[] pdu)
        {
            if (pdu.Length < 1)
            {
                return EncodeErrorPdu(0, ModbusErrorCode.IllegalFunction);
            }

            byte functionCode = pdu[0];

            try
            {
                switch (_declaration.HandlePdu(pdu, out byte[] declaredPdu))
                {
                    case ModbusDeclarationGateway.PduHandleStatus.Handled:
                    case ModbusDeclarationGateway.PduHandleStatus.Undeclared:
                        // 未声明的命令也由声明面按错误表产帧（unknown-command = ILLEGAL_FUNCTION），
                        // 帧编不出来时才退回下面那条固定异常码。
                        return declaredPdu.Length > 0
                            ? declaredPdu
                            : EncodeErrorPdu(functionCode, ModbusErrorCode.IllegalFunction);
                    default:
                        // 解不出（例如 meiType 与语料的 [const] 不符）：与迁移前同口径 —— SLAVE_DEVICE_FAILURE。
                        return EncodeErrorPdu(functionCode, ModbusErrorCode.SlaveDeviceFailure);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error handling function code 0x{FunctionCode:X2}", functionCode);
                return EncodeErrorPdu(functionCode, ModbusErrorCode.SlaveDeviceFailure);
            }
        }

        /// <summary>
        ///     将响应 values dict 编码为响应 PDU 字节（诊断/测试用：声明面的应答帧已由网关产出）。
        /// </summary>
        internal byte[] EncodeResponsePdu(Dictionary<string, object> values)
        {
            try
            {
                return ModbusCompiledChannel.EncodePdu(values);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error encoding response PDU for type {Type}", values.GetValueOrDefault("_type"));
                long fc = MSpecExpressionEvaluator.ToLong(values.GetValueOrDefault("functionFlag"));
                return EncodeErrorPdu((byte)fc, ModbusErrorCode.SlaveDeviceFailure);
            }
        }

        /// <summary>
        ///     异常应答 PDU（<c>fc|0x80</c> + 异常码）同样由生成代码编码 <c>ModbusPDUError</c> 产出 ——
        ///     全仓 Server 侧不再存在手拼报文。
        /// </summary>
        /// <remarks>
        ///     只剩三条**声明面之外**的兜底路径用它：空 PDU（无功能码可用）、未声明/错误方向的 PDU
        ///     （错误表帧编不出来时）、声明面认领了命令但产不出帧。语料损坏时编译式通道会抛出（fail-fast），
        ///     服务端捕获后不回包，不允许静默降级成手写字节。
        /// </remarks>
        internal byte[] EncodeErrorPdu(byte functionCode, ModbusErrorCode errorCode)
        {
            return ModbusCompiledChannel.EncodePdu(ErrorValues(functionCode, errorCode));
        }

        /// <summary>异常应答 values（<c>ModbusPDUError</c> 是 mspec 里 errorFlag=true 的唯一 case）。</summary>
        private static Dictionary<string, object> ErrorValues(byte functionCode, ModbusErrorCode errorCode)
        {
            return new Dictionary<string, object>
            {
                ["_type"] = "ModbusPDUError",
                ["errorFlag"] = true,
                ["functionFlag"] = (int)(functionCode & 0x7F),
                ["exceptionCode"] = ErrorCodeName(errorCode)
            };
        }

        /// <summary>
        ///     C# 异常码枚举 → 语料枚举（<c>ModbusErrorCode</c>）的**成员名**。
        /// </summary>
        /// <remarks>
        ///     🔴 这是**值映射**（同一批码值的两种写法），不是命令语义：语料的 <c>errorTable</c> 是
        ///     「语义键 → 成员名」，而这里要的是「C# 枚举 → 成员名」，两张表的键不同，迁不进同一张表。
        ///     只剩声明面之外的兜底帧与事件面诊断值用它（见 <see cref="EncodeErrorPdu"/> /
        ///     <see cref="ResolveExceptionCode"/>）。与 <see cref="ResolveErrorCodeName"/> 共用**同一份**
        ///     双向表，避免两处各写一遍 10 项映射。
        /// </remarks>
        private static string ErrorCodeName(ModbusErrorCode code) =>
            ErrorCodeNames.TryGetValue(code, out string? name) ? name : "ILLEGAL_FUNCTION";

        /// <summary>C# 异常码枚举 ⇄ 语料成员名的**唯一**映射表（两个方向都从这里派生）。</summary>
        private static readonly Dictionary<ModbusErrorCode, string> ErrorCodeNames = new()
        {
            [ModbusErrorCode.IllegalFunction] = "ILLEGAL_FUNCTION",
            [ModbusErrorCode.IllegalDataAddress] = "ILLEGAL_DATA_ADDRESS",
            [ModbusErrorCode.IllegalDataValue] = "ILLEGAL_DATA_VALUE",
            [ModbusErrorCode.SlaveDeviceFailure] = "SLAVE_DEVICE_FAILURE",
            [ModbusErrorCode.Acknowledge] = "ACKNOWLEDGE",
            [ModbusErrorCode.SlaveDeviceBusy] = "SLAVE_DEVICE_BUSY",
            [ModbusErrorCode.NegativeAcknowledge] = "NEGATIVE_ACKNOWLEDGE",
            [ModbusErrorCode.MemoryParityError] = "MEMORY_PARITY_ERROR",
            [ModbusErrorCode.GatewayPathUnavailable] = "GATEWAY_PATH_UNAVAILABLE",
            [ModbusErrorCode.GatewayTargetDeviceFailedToRespond] = "GATEWAY_TARGET_DEVICE_FAILED_TO_RESPOND"
        };

        /// <summary>解码值访问辅助：按名字取整数（缺字段按 0）。</summary>
        private static long L(Dictionary<string, object?> dict, string key)
        {
            return dict.TryGetValue(key, out object? v) ? MSpecExpressionEvaluator.ToLong(v) : 0;
        }

        /// <summary>
        ///     读出标准读写 PDU 的「起始地址 + 数量」窗口。地址布局是协议固定的：
        ///     FC01–04 / 0F / 10 → 地址在 [1..3)、数量在 [3..5)；FC05 / 06 → 地址在 [1..3)、数量恒 1。
        ///     其它功能码返回 <c>false</c>（不裁剪）。
        /// </summary>
        internal static (int startAddress, int quantity) ExtractRequestInfo(Dictionary<string, object?> pdu)
        {
            if (pdu is null || pdu.Count == 0) return (0, 0);

            string typeName = pdu.GetValueOrDefault("_type") as string ?? "";
            if (typeName.Length == 0 || !typeName.EndsWith("Request")) return (0, 0);

            // 🔴 这不是分派：只是事件面的**诊断读数**（TCP/RTU/ASCII server 的 RequestReceived 参数）。
            //    FC05/06 的请求没有数量字段，语义上就是 1 个元素 —— 那条 case 名判据只影响这个读数。
            int startAddress = (int)(
                pdu.TryGetValue("startingAddress", out object? sa) ? MSpecExpressionEvaluator.ToLong(sa) :
                pdu.TryGetValue("readStartingAddress", out object? rsa) ? MSpecExpressionEvaluator.ToLong(rsa) :
                pdu.TryGetValue("address", out object? a) ? MSpecExpressionEvaluator.ToLong(a) :
                pdu.TryGetValue("referenceAddress", out object? ra) ? MSpecExpressionEvaluator.ToLong(ra) :
                pdu.TryGetValue("fifoPointerAddress", out object? fa) ? MSpecExpressionEvaluator.ToLong(fa) : 0);

            int quantity = (int)(
                pdu.TryGetValue("quantity", out object? q) ? MSpecExpressionEvaluator.ToLong(q) :
                pdu.TryGetValue("readQuantity", out object? rq) ? MSpecExpressionEvaluator.ToLong(rq) :
                typeName is "ModbusPDUWriteSingleCoilRequest"
                    or "ModbusPDUWriteSingleRegisterRequest"
                    or "ModbusPDUMaskWriteHoldingRegisterRequest" ? 1 : 0);

            return (startAddress, quantity);
        }

        // ──────────────────────────────────────────────
        //  ADU 层：完整帧引擎解码 → 声明面 → 引擎编码响应帧
        // ──────────────────────────────────────────────

        /// <summary>
        ///     ADU 处理结果（供 TCP/RTU/ASCII server 触发事件与发送）。
        /// </summary>
        internal sealed class AduProcessingResult
        {
            public required byte UnitId { get; init; }
            public required byte FunctionCode { get; init; }
            public required int StartAddress { get; init; }
            public required int Quantity { get; init; }
            public required byte[] ResponseFrame { get; init; }
            public required bool IsErrorResponse { get; init; }
            public required byte ErrorCode { get; init; }
        }

        /// <summary>
        ///     编译式通道处理一条完整请求 ADU 帧（TCP=MBAP+PDU；RTU/ASCII=解码后的二进制
        ///     address+PDU+checksum）。解码经 <c>ModbusADU</c> 判别类型（含
        ///     protocolIdentifier const、CRC/LRC checksum 字段校验），响应帧由同一条通道编码 ——
        ///     与客户端 codec 完全同路径。
        ///     <para>
        ///         🔴 分派：**只有声明面**（语料 <c>transport/modbus-server.mspec</c> 的 19 条命令）。
        ///         未声明的判别值按错误表拒绝（<c>unknown-command</c> ⇒ ILLEGAL_FUNCTION），
        ///         C# 里没有第二条分派路径。
        ///     </para>
        /// </summary>
        /// <param name="driverType">MODBUS_TCP / MODBUS_RTU / MODBUS_ASCII</param>
        /// <param name="frame">完整请求帧字节</param>
        /// <exception cref="MSpecChecksumException">校验和不匹配（RTU CRC / ASCII LRC）</exception>
        internal AduProcessingResult ProcessRequestAdu(string driverType, byte[] frame)
        {
            Dictionary<string, object?> adu = ModbusCompiledChannel.DecodeAdu(frame, driverType);

            bool isTcp = string.Equals(driverType, ModbusDeclarationGateway.TcpDriver, StringComparison.Ordinal);
            string? aduCaseName = adu.GetValueOrDefault("_type") as string;
            if (string.IsNullOrEmpty(aduCaseName))
            {
                // 语料与服务器分叉（typeSwitch 解不出 case 名）⇒ fail-fast，不允许猜一个 case 名去编码。
                throw new InvalidOperationException("ModbusADU decode produced no _type case name; modbus.mspec 与 Server 不一致。");
            }

            byte unitId = (byte)L(adu, isTcp ? "unitIdentifier" : "address");
            Dictionary<string, object?> pduDict = adu["pdu"] as Dictionary<string, object?> ?? new Dictionary<string, object?>();
            byte functionCode = (byte)(L(pduDict, "functionFlag") & 0x7F);
            if (pduDict.TryGetValue("errorFlag", out object? ef) && ef is bool errFlag && errFlag)
            {
                functionCode |= 0x80;
            }

            (int startAddress, int quantity) = ExtractRequestInfo(pduDict);

            // 可选复刻层请求闸门（默认不设 ⇒ 零变化）：不服务的请求按错误表的 range-unavailable
            // 回异常 02（帧由声明面编码，含正确的传输外壳与回调的 unit/function 回显）。
            if (_compatibility?.RequestGate is { } gate
                && !gate(unitId, functionCode, startAddress, quantity))
            {
                string gateReason = "请求闸门拒绝：unit " + unitId
                    + " FC" + functionCode.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)
                    + " 起址 " + startAddress + " 数量 " + quantity + "。";
                _logger?.LogDebug("{Reason}", gateReason);
                MSpecServerResponse rejected = _declaration.RejectDecoded(
                    driverType, adu, MSpecServerErrorKeys.RangeUnavailable, gateReason);
                byte[] rejectedFrame = rejected.Frame.Length > 0
                    ? rejected.Frame
                    : EncodeErrorPdu((byte)(functionCode & 0x7F), ModbusErrorCode.IllegalDataAddress);
                return BuildResult(
                    unitId,
                    functionCode,
                    startAddress,
                    quantity,
                    rejectedFrame,
                    isError: true,
                    (byte)ModbusErrorCode.IllegalDataAddress);
            }

            // 声明面：区间读写原语 / 约束 / 应答模板 / 拒绝与错误帧全部来自语料。
            if (_declaration.TryHandleDecoded(driverType, adu, out MSpecServerResponse declared))
            {
                if (declared.Frame.Length == 0)
                {
                    // 声明面认领了命令但产不出帧（语料/接线漂移）：回 SLAVE_DEVICE_FAILURE，绝不发空帧。
                    _logger?.LogError(
                        "声明面处理命令 0x{FunctionCode:X2} 未产出应答帧：{Reason}",
                        functionCode,
                        declared.RejectionReason);
                    return BuildResult(
                        unitId,
                        functionCode,
                        startAddress,
                        quantity,
                        EncodeErrorPdu((byte)(functionCode & 0x7F), ModbusErrorCode.SlaveDeviceFailure),
                        isError: true,
                        (byte)ModbusErrorCode.SlaveDeviceFailure);
                }

                bool isError = !declared.IsSuccess;
                byte errorCode = isError ? ResolveExceptionCode(driverType, declared.Frame) : (byte)0;
                return BuildResult(unitId, functionCode, startAddress, quantity, declared.Frame, isError, errorCode);
            }

            // 未声明（表外判别值 / 请求方向的 errorFlag）：错误表的拒绝帧；没有错误面时退回固定异常码。
            if (declared.Frame.Length == 0)
            {
                _logger?.LogInformation(
                    "命令 0x{FunctionCode:X2} 不在声明面内，且错误面产不出帧：按 ILLEGAL_FUNCTION 应答。",
                    functionCode);
                return BuildResult(
                    unitId,
                    functionCode,
                    startAddress,
                    quantity,
                    EncodeErrorPdu((byte)(functionCode & 0x7F), ModbusErrorCode.IllegalFunction),
                    isError: true,
                    (byte)ModbusErrorCode.IllegalFunction);
            }

            _logger?.LogInformation(
                "命令 0x{FunctionCode:X2} 不在声明面内：按错误表拒绝（{Reason}）。",
                functionCode,
                declared.RejectionReason);
            return BuildResult(
                unitId,
                functionCode,
                startAddress,
                quantity,
                declared.Frame,
                isError: true,
                ResolveExceptionCode(driverType, declared.Frame));
        }

        /// <summary>装配 ADU 处理结果（字段口径只有一处）。</summary>
        private static AduProcessingResult BuildResult(
            byte unitId,
            byte functionCode,
            int startAddress,
            int quantity,
            byte[] responseFrame,
            bool isError,
            byte errorCode) =>
            new()
            {
                UnitId = unitId,
                FunctionCode = functionCode,
                StartAddress = startAddress,
                Quantity = quantity,
                ResponseFrame = responseFrame,
                IsErrorResponse = isError,
                ErrorCode = errorCode
            };

        /// <summary>
        ///     从声明面组出的**异常应答帧**里读回异常码（事件面用）。
        /// </summary>
        /// <remarks>
        ///     不解字节偏移：应答帧由语料编码，异常码在帧里的位置随驱动变（TCP 7 字节外壳 / RTU-ASCII 1 字节地址），
        ///     手数字节偏移正是要堵的东西。这里用编译式通道的**响应方向**解码器读 `pdu.exceptionCode`。
        ///     读不回来时返回 0（事件面诊断值；应答帧本身已经发出去了，不能因此改变线上行为）。
        /// </remarks>
        private byte ResolveExceptionCode(string driverType, byte[] responseFrame)
        {
            try
            {
                Dictionary<string, object?> responseAdu = ModbusCompiledChannel.DecodeResponseAdu(responseFrame, driverType);
                if (responseAdu.GetValueOrDefault("pdu") is Dictionary<string, object?> responsePdu
                    && responsePdu.GetValueOrDefault("exceptionCode") is string name)
                {
                    return (byte)ResolveErrorCodeName(name);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "异常应答帧读不回异常码（驱动 {DriverType}）：事件面按 0 记录。", driverType);
            }

            return 0;
        }

        /// <summary>语料成员名 → C# 枚举（<see cref="ErrorCodeNames"/> 的反向查表，未命中按 ILLEGAL_FUNCTION）。</summary>
        private static ModbusErrorCode ResolveErrorCodeName(string name)
        {
            foreach (KeyValuePair<ModbusErrorCode, string> pair in ErrorCodeNames)
            {
                if (string.Equals(pair.Value, name, StringComparison.Ordinal))
                {
                    return pair.Key;
                }
            }

            return ModbusErrorCode.IllegalFunction;
        }

    }
}
