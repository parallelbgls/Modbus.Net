using System;
using System.Collections.Generic;
using Microsoft.Extensions.Logging;
using Transport.Modbus.Codec;
using Transport.MSpec.Compiled;
using Transport.MSpec.Runtime;
using Transport.MSpec.Server;

namespace Transport.Modbus.Server
{
    /// <summary>
    ///     Modbus 服务端的**声明面网关**：19 条命令的语义全部来自
    ///     <c>transport/modbus-server.mspec</c>（三份 profile：TCP / RTU / ASCII），本类只做三件事：
    ///     <list type="number">
    ///         <item>按 driverType 取对应 profile 的 <see cref="MSpecServerRuntime"/>（每份 profile 一个）；</item>
    ///         <item>登记 13 个 <c>effect='custom'</c> 的宿主扩展点（FC05/06 写单 + 保留的 11 条复合命令，
    ///               见 <see cref="ModbusCompositeEffects"/>）；</item>
    ///         <item>把「这帧归不归声明面」判定出来：返回 <c>false</c> 时命令不在命令表内，由调用方按错误表拒绝
    ///               （C# 里**没有**第二套分派路径）。</item>
    ///     </list>
    ///     <para>
    ///         🔴 网关**不拼任何报文字节**：请求解码、应答编码、CRC/LRC、隐式长度与计数全部由
    ///         <see cref="MSpecCompiledCodecs"/> 里的编译式通道按语料产出。PDU 级入口
    ///         （<see cref="HandlePdu"/>）把「只有 PDU」的调用补成一条 TCP ADU 再走同一条路径 ——
    ///         补帧同样经编译式通道的请求编码器，不是手写字节。
    ///     </para>
    ///     <para>
    ///         声明（<see cref="MSpecServerDeclaration"/>）是**数据**，与数据存储无关 ⇒ 进程内按 profile 缓存一次；
    ///         运行时持有数据源 ⇒ 每个网关实例（= 每个 handler）各自一份。
    ///     </para>
    /// </summary>
    internal sealed class ModbusDeclarationGateway
    {
        /// <summary>声明语料文件名（<c>Transport.MSpec</c> 的嵌入资源）。</summary>
        internal const string DeclarationFile = "modbus-server.mspec";

        /// <summary>同族协议语料文件名（声明引用的类型定义在它里面）。</summary>
        internal const string HostCorpusFile = "modbus.mspec";

        /// <summary>TCP 驱动判别值（语料 <c>DriverType</c> 成员名）。</summary>
        internal const string TcpDriver = "MODBUS_TCP";

        /// <summary>RTU 驱动判别值。</summary>
        internal const string RtuDriver = "MODBUS_RTU";

        /// <summary>ASCII 驱动判别值。</summary>
        internal const string AsciiDriver = "MODBUS_ASCII";

        /// <summary>profile 名 ↔ 驱动判别值（声明面按 profile 名加载，运行时按 driverType 取）。</summary>
        private static readonly Dictionary<string, string> ProfileNames = new(StringComparer.Ordinal)
        {
            [TcpDriver] = "modbus-tcp",
            [RtuDriver] = "modbus-rtu",
            [AsciiDriver] = "modbus-ascii"
        };

        /// <summary>
        ///     进程内声明缓存（按 driverType）：<see cref="MSpecServerDeclaration.LoadEmbedded"/> 要解析整份
        ///     <c>modbus.mspec</c>，每构造一个 handler 都重解析会让测试套件慢一个量级。
        /// </summary>
        private static readonly Dictionary<string, Lazy<MSpecServerDeclaration>> Declarations = new(StringComparer.Ordinal);

        private static readonly object DeclarationGate = new();

        private readonly Dictionary<string, MSpecServerRuntime> _runtimes = new(StringComparer.Ordinal);

        /// <summary>可选复刻层兼容开关（null = 严格 Modbus 语义）。</summary>
        private readonly ModbusServerCompatibilityOptions? _compatibility;

        /// <summary>FC03 读保持寄存器的声明面 op 名（数量覆盖只作用于它）。</summary>
        private const string ReadHoldingRegistersOperation = "read-holding-registers";

        /// <summary>Initializes a new instance of <see cref="ModbusDeclarationGateway"/>.</summary>
        /// <param name="dataStore">Modbus 数据存储（区间面与 13 个宿主扩展点的落点）。</param>
        /// <param name="logger">可选日志。</param>
        /// <param name="compatibility">可选复刻层兼容开关（默认 null = 严格 Modbus 规范）。</param>
        internal ModbusDeclarationGateway(
            IModbusDataStore dataStore,
            ILogger? logger,
            ModbusServerCompatibilityOptions? compatibility = null)
        {
            if (dataStore is null)
            {
                throw new ArgumentNullException(nameof(dataStore));
            }

            DataStore = dataStore;
            Logger = logger;
            _compatibility = compatibility;
        }

        /// <summary>数据存储（区间数据源与宿主扩展点的落点）。</summary>
        private IModbusDataStore DataStore { get; }

        /// <summary>可选日志。</summary>
        private ILogger? Logger { get; }

        /// <summary>纯 PDU 入口的处理结果。</summary>
        internal enum PduHandleStatus
        {
            /// <summary>命令属于声明面，<c>responsePdu</c> 是成功应答 PDU。</summary>
            Handled,

            /// <summary>
            ///     PDU 解得出来，但命令不在命令表内（表外判别值 / 错误方向的 PDU）。
            ///     <c>responsePdu</c> 是错误表的拒绝 PDU（空 ⇒ 调用方按固定异常码兜底）。
            /// </summary>
            Undeclared,

            /// <summary>PDU 解不出（结构残缺 / 与语料的 <c>[const]</c> 不符）：调用方按 SLAVE_DEVICE_FAILURE 兜底。</summary>
            Undecodable
        }

        /// <summary>
        ///     声明面处理一帧**已解码**的请求（根 = 请求根类型）。
        /// </summary>
        /// <param name="driverType">驱动判别值（<see cref="TcpDriver"/> / <see cref="RtuDriver"/> / <see cref="AsciiDriver"/>）。</param>
        /// <param name="decodedAdu">已解码的请求 ADU 树（调用方已做过一次解码：这里不再解第二遍）。</param>
        /// <param name="response">处理结果（返回 <c>false</c> 时是声明面的拒绝应答，仅供诊断）。</param>
        /// <returns>命令属于声明面 ⇔ <c>true</c>；<c>false</c> ⇒ 命令不在命令表内（调用方按错误表拒绝）。</returns>
        internal bool TryHandleDecoded(string driverType, Dictionary<string, object?> decodedAdu, out MSpecServerResponse response)
        {
            MSpecServerRuntime runtime = RequireRuntime(driverType);
            return runtime.TryHandleDecoded(decodedAdu, out response);
        }

        /// <summary>
        ///     声明面为一帧**已解码**的请求产出拒绝应答（错误帧来自 profile 错误表；供宿主侧请求闸门复用）。
        /// </summary>
        /// <param name="driverType">驱动判别值。</param>
        /// <param name="decodedAdu">已解码的请求 ADU 树。</param>
        /// <param name="errorKey">错误表语义键（如 <c>range-unavailable</c>）。</param>
        /// <param name="reason">可点名的拒绝原因。</param>
        /// <returns>拒绝应答（帧由声明面编码）。</returns>
        internal MSpecServerResponse RejectDecoded(
            string driverType,
            Dictionary<string, object?> decodedAdu,
            string errorKey,
            string reason) =>
            RequireRuntime(driverType).RejectDecoded(decodedAdu, errorKey, reason);

        /// <summary>
        ///     声明面处理一帧**原始请求帧**（自己解码一次再交给 <see cref="TryHandleDecoded"/>）。
        /// </summary>
        /// <param name="driverType">驱动判别值。</param>
        /// <param name="frame">完整请求帧字节（TCP=MBAP+PDU / RTU-ASCII=二进制 ADU）。</param>
        /// <param name="response">处理结果（返回 <c>false</c> 时仅供诊断）。</param>
        /// <returns>命令属于声明面 ⇔ <c>true</c>。</returns>
        /// <exception cref="MSpecChecksumException">校验和不匹配（RTU CRC / ASCII LRC）。</exception>
        internal bool TryHandleFrame(string driverType, byte[] frame, out MSpecServerResponse response) =>
            TryHandleDecoded(driverType, ModbusCompiledChannel.DecodeAdu(frame, driverType), out response);

        /// <summary>
        ///     声明面处理一段**只有 PDU** 的请求（<c>ModbusPduHandler.HandlePdu</c> 的入口）。
        /// </summary>
        /// <param name="pdu">请求 PDU 字节（首字节为功能码）。</param>
        /// <param name="responsePdu">响应 PDU 字节（<see cref="PduHandleStatus.Handled"/> 与
        /// <see cref="PduHandleStatus.Undeclared"/> 时可能非空；解不出时恒为空）。</param>
        /// <returns>处理结果状态。</returns>
        /// <remarks>
        ///     PDU 级入口没有外壳，而声明面的应答模板要回显外壳字段（事务号/站号）—— 所以这里把 PDU
        ///     包成一条**TCP 请求 ADU**（事务号 0 / 站号 1，与 <c>HandlePdu</c> 的「纯 PDU」语义一致），
        ///     走完整声明路径后再把应答 ADU 拆回 PDU。外壳字节由编译式通道的请求编码器产出，本类不拼字节。
        ///     <para>
        ///         🔴 每帧成本：请求侧一次 PDU 解码 + 一次 ADU 编码 + 一次 ADU 解码（后者用来拿到与
        ///         <c>ProcessRequestAdu</c> **完全同形**的请求树，`@` 回显才有同一个取值面）；应答侧一次
        ///         ADU 解码 + 一次 PDU 编码。这条路径只服务「只有 PDU、没有外壳」的调用方
        ///         （<c>ModbusPduHandler.HandlePdu</c> / Benchmark），正常收发走 <c>ProcessRequestAdu</c>，没有这两处。
        ///     </para>
        /// </remarks>
        internal PduHandleStatus HandlePdu(byte[] pdu, out byte[] responsePdu)
        {
            responsePdu = [];

            Dictionary<string, object?> pduTree;
            try
            {
                pduTree = ModbusCompiledChannel.DecodePdu(pdu);
            }
            catch (Exception exception)
            {
                Logger?.LogDebug(exception, "PDU 解不出（不归声明面）：{Pdu}", Convert.ToHexString(pdu));
                return PduHandleStatus.Undecodable;
            }

            // typeSwitch 没有匹配 case（未知功能码）时解码树里没有 `_type` —— 那不是声明面的命令。
            if (!pduTree.TryGetValue("_type", out object? caseName) || caseName is not string declaredCase || declaredCase.Length == 0)
            {
                return PduHandleStatus.Undeclared;
            }

            // 请求方向的 PDU 不该带 errorFlag=true（那是 `ModbusPDUError`）。手写时代这种帧落到
            // `Dispatch` 的 `_ => null` 分支 = ILLEGAL_FUNCTION；这里判成「不在命令表内」以保持同一字节。
            if (pduTree.TryGetValue("errorFlag", out object? errorFlag) && errorFlag is true)
            {
                return PduHandleStatus.Undeclared;
            }

            Dictionary<string, object> requestAdu = new(StringComparer.Ordinal)
            {
                ["_type"] = ModbusCompiledChannel.TcpAduCaseName,
                ["transactionIdentifier"] = 0,
                ["unitIdentifier"] = 1,
                ["pdu"] = pduTree
            };

            Dictionary<string, object?> decodedAdu;
            try
            {
                byte[] frame = ModbusCompiledChannel.EncodeRequestAdu(requestAdu, TcpDriver);
                // 用真实解码树（与 ProcessRequestAdu 拿到的是同一形状）：`_type` / 外壳字段由语料解出。
                decodedAdu = ModbusCompiledChannel.DecodeAdu(frame, TcpDriver);
            }
            catch (Exception exception)
            {
                Logger?.LogDebug(exception, "PDU 包成 TCP ADU 往返失败（不归声明面）：{Pdu}", Convert.ToHexString(pdu));
                return PduHandleStatus.Undeclared;
            }

            if (!TryHandleDecoded(TcpDriver, decodedAdu, out MSpecServerResponse response))
            {
                // 命令不在命令表内：错误表若产出了拒绝帧，就把它拆成 PDU 交回去（与 ADU 路径同一份字节）。
                responsePdu = ExtractResponsePdu(response.Frame) ?? [];
                return PduHandleStatus.Undeclared;
            }

            if (response.Frame.Length == 0)
            {
                // 声明面认领了这条命令但产不出帧（组帧失败）：不是「不归我管」，故抛出 —— 调用方按内部错误处理，
                // 绝不会把空帧当成应答发出去。
                throw new InvalidOperationException(
                    "声明面认领了 PDU 0x" + pdu[0].ToString("X2", System.Globalization.CultureInfo.InvariantCulture)
                    + " 但产不出应答帧：" + response.RejectionReason);
            }

            responsePdu = ExtractResponsePdu(response.Frame)
                ?? throw new InvalidOperationException("声明面的应答 ADU 里没有 pdu 节点（语料与 Gateway 不一致）。");
            return PduHandleStatus.Handled;
        }

        /// <summary>应答 ADU → 应答 PDU（没有 pdu 节点 ⇒ <c>null</c>；空帧 ⇒ <c>null</c>）。</summary>
        private static byte[]? ExtractResponsePdu(byte[] responseFrame)
        {
            if (responseFrame.Length == 0)
            {
                return null;
            }

            Dictionary<string, object?> responseAdu = ModbusCompiledChannel.DecodeResponseAdu(responseFrame, TcpDriver);
            if (responseAdu.GetValueOrDefault("pdu") is not Dictionary<string, object?> responsePduTree)
            {
                return null;
            }

            return ModbusCompiledChannel.EncodePdu(ToEncodeTree(responsePduTree));
        }

        /// <summary>该网关是否已经为某个 driverType 建过运行时（诊断用；不触发构建）。</summary>
        /// <param name="driverType">驱动判别值。</param>
        /// <returns>已构建 ⇔ <c>true</c>。</returns>
        internal bool IsRuntimeCreated(string driverType) => _runtimes.ContainsKey(driverType);

        /// <summary>
        ///     预热某个 driverType 的运行时（首次构建 = 解析 + 校验两份语料）。
        /// </summary>
        /// <remarks>
        ///     冷启动首次构建实测 ~1.7 s（热 ~0.5 s）：留到第一帧做会吃掉客户端的 1000 ms 读超时
        ///     （超时后帧仍然被执行 ⇒ 看上去像写失败但数据已落）。服务端在自己的 Start 里一次建好。
        /// </remarks>
        /// <param name="driverType">驱动判别值。</param>
        internal void Prime(string driverType) => _ = RequireRuntime(driverType);

        /// <summary>
        ///     取（或按需构建）某 driverType 的运行时。首次构建会：
        ///     <list type="bullet">
        ///         <item>解析并校验该 profile 的声明（构建期已过同一份校验，这里再跑一次 = 启动期 fail-fast）；</item>
        ///         <item>把 <see cref="DataStore"/> 包成 <see cref="ModbusRangeDataSource"/>（区间原语的能力闸）；</item>
        ///         <item>登记 13 个宿主扩展点（<see cref="ModbusCompositeEffects"/>）。</item>
        ///     </list>
        /// </summary>
        /// <param name="driverType">驱动判别值。</param>
        /// <returns>声明面运行时。</returns>
        private MSpecServerRuntime RequireRuntime(string driverType)
        {
            if (_runtimes.TryGetValue(driverType, out MSpecServerRuntime? existing))
            {
                return existing;
            }

            MSpecServerDeclaration declaration = RequireDeclaration(driverType);
            MSpecServerRuntime runtime = new(
                declaration,
                new ModbusRangeDataSource(DataStore),
                log: message => Logger?.LogDebug("{Message}", message),
                // 🔴 校验和处理器必须与家族 codec 同一份：RTU 的 CRC / ASCII 的 LRC 由语料
                //    `checksum` 字段的 STATIC_CALL 现算（重编码 PDU 再算），换一份实现就会与客户端分叉。
                staticCallHandler: ModbusCompiledChannel.StaticCallHandler,
                customEffects: ModbusCompositeEffects.Build(DataStore),
                rangeCountOverride: _compatibility?.UnboundedHoldingRegisterQuantity == true
                    ? name => string.Equals(name, ReadHoldingRegistersOperation, StringComparison.Ordinal)
                        ? (0, ushort.MaxValue)
                        : null
                    : null);

            _runtimes[driverType] = runtime;
            return runtime;
        }

        /// <summary>按 driverType 取（进程内缓存的）声明。</summary>
        /// <param name="driverType">驱动判别值。</param>
        /// <returns>已校验的声明。</returns>
        private static MSpecServerDeclaration RequireDeclaration(string driverType)
        {
            if (!ProfileNames.TryGetValue(driverType, out string? profileName))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(driverType), driverType, "未知的 Modbus 驱动判别值（声明面只认 TCP/RTU/ASCII 三份 profile）。");
            }

            Lazy<MSpecServerDeclaration>? lazy;
            lock (DeclarationGate)
            {
                if (!Declarations.TryGetValue(driverType, out lazy))
                {
                    // Lazy + ExecutionAndPublication：并发首次解析只跑一次，失败结果同样缓存
                    // （语料坏了应该每次都以同一条异常失败，而不是某次静默走另一条路径）。
                    lazy = new Lazy<MSpecServerDeclaration>(
                        () => MSpecServerDeclaration.LoadEmbedded(DeclarationFile, HostCorpusFile, profileName!));
                    Declarations[driverType] = lazy;
                }
            }

            return lazy.Value;
        }

        /// <summary>解码树（<c>object?</c>）→ 编码器要的 <c>object</c> 树（null 成员丢弃：编码缺省即不写该字段）。</summary>
        private static Dictionary<string, object> ToEncodeTree(IReadOnlyDictionary<string, object?> source)
        {
            Dictionary<string, object> tree = new(StringComparer.Ordinal);
            foreach (KeyValuePair<string, object?> pair in source)
            {
                if (pair.Value is not null)
                {
                    tree[pair.Key] = pair.Value;
                }
            }

            return tree;
        }
    }
}
