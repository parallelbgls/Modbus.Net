using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Transport.MSpec.Compiled;
using Transport.MSpec.Runtime;

namespace Transport.MSpec.Server
{
    /// <summary>一次服务端处理的结果（字段语义与手写 handler 的返回元组一一对应）。</summary>
    public sealed class MSpecServerResponse
    {
        /// <summary>
        ///     应答帧原始字节。
        ///     <para>
        ///         二进制封套：**成功路径**按声明面的应答模板（<c>replyTemplate</c> / <c>replyCase</c> /
        ///         <c>outputPath</c>）组值树后由语料编码得到真帧。**拒绝路径**仍为空数组 ——
        ///         错误码落点与错误应答模板属 S-E，绝不拿请求树镜像编一帧「看起来成功」的应答
        ///         （静默错帧比空帧更难查）。拒绝语义见 <see cref="RejectionReason"/> / <see cref="ResponseCode"/>。
        ///     </para>
        /// </summary>
        public byte[] Frame { get; set; } = [];

        /// <summary>请求命令码（应答帧里的命令码另算，见声明面）。</summary>
        public string CommandCode { get; set; } = "";

        /// <summary>请求里的设备标识。</summary>
        public string DeviceId { get; set; } = "";

        /// <summary>请求里的系统编码。</summary>
        public string SystemType { get; set; } = "";

        /// <summary>应答码是否等于声明面的成功码。</summary>
        public bool IsSuccess { get; set; }

        /// <summary>应答码（文本封套 = 声明面 <c>responseCodeKey</c> 对应的值；二进制封套 = <c>successCode</c> 或空）。</summary>
        public string ResponseCode { get; set; } = "";

        /// <summary>拒绝原因（空 = 未被拒绝）。二进制封套的拒绝在这里可读。</summary>
        public string RejectionReason { get; set; } = "";

        /// <summary>
        ///     二进制封套的请求解码树（文本封套为 <c>null</c>）。后续应答值树模板与区间原语
        ///     的输入，也是「命令身份 / 起始地址 / 数量取自哪」的可核读数。
        /// </summary>
        public IReadOnlyDictionary<string, object?>? RequestTree { get; set; }

        /// <summary>点路径 → 归一化文本（二进制封套摊平后的读数；文本封套为空）。</summary>
        public IReadOnlyDictionary<string, string> RouteValues { get; set; } =
            new Dictionary<string, string>(StringComparer.Ordinal);
    }

    /// <summary>
    ///     区间原语的**协议级**失败（数据源没有该空间 / 地址越界 / 返回值个数不符）。
    /// </summary>
    /// <remarks>
    ///     用异常传递而不是返回码：区间原语在 <c>_effects</c> 字典里执行，处理器签名是 <c>void</c>；
    ///     而「数据源侧的失败」必须在同一层被转换成一帧声明的拒绝应答。它**只**在
    ///     <see cref="MSpecServerRuntime.HandleBinary"/> 内部被捕获并转成拒绝应答 —— 绝不冒泡到
    ///     调用方（那会让服务端的连接线程直接断，客户端只看到 socket 关闭）。
    /// </remarks>
    public sealed class MSpecServerRangeViolationException : Exception
    {
        /// <summary>Initializes a new instance of <see cref="MSpecServerRangeViolationException"/>.</summary>
        /// <param name="message">可点名的违反原因。</param>
        /// <param name="errorKey">
        ///     错误表的语义键：数据源/几何类失败缺省 <c>range-unavailable</c>，
        ///     值区内容类失败由抛出点给 <c>bad-value</c>。
        /// </param>
        public MSpecServerRangeViolationException(string message, string errorKey = MSpecServerErrorKeys.RangeUnavailable)
            : base(message)
        {
            ErrorKey = errorKey;
        }

        /// <summary>错误表的语义键（拒绝帧按它查表）。</summary>
        public string ErrorKey { get; }
    }

    /// <summary>
    ///     通用服务端运行时 —— 语义全部来自 <see cref="MSpecServerDeclaration"/>；编解码走
    ///     **编译式通道优先、运行期引擎兜底**（见 <see cref="DecodeRootFrame"/> 一族）。
    ///     本类不含任何协议名/命令码字面量。
    ///     <para>
    ///         处理的四步（与手写 handler 的等价基线一致）：
    ///         <list type="number">
    ///             <item>按声明面的请求根类型解封套（CRC/长度/终止符由语料执法）；</item>
    ///             <item>取路由成员得到数据段文本，按声明面的文本段类型解成 pair 序列；</item>
    ///             <item>用命令码查声明面的命令表 → 凭据校验 → 执行语义原语；</item>
    ///             <item>按应答模板组帧并通过语料序列化（长度/校验和/终止符由语料产出）。</item>
    ///         </list>
    ///         分派走字典（命令码 → 声明，effect → 原语），**不是**按命令码的 <c>switch</c>。
    ///     </para>
    /// </summary>
    public sealed class MSpecServerRuntime
    {
        private readonly MSpecServerDeclaration _declaration;
        private readonly Func<string, object?[], object?>? _staticCallHandler;
        private readonly IMSpecServerDataSource _dataSource;

        /// <summary>
        ///     区间读写的数据源面（<see cref="IMSpecServerRangeDataSource"/>；数据源没实现它就是 <c>null</c>）。
        ///     声明面有区间命令而这里为 <c>null</c> ⇒ 构造期抛（不等到第一帧才发现装不下）。
        /// </summary>
        private readonly IMSpecServerRangeDataSource? _rangeSource;

        /// <summary><c>effect='custom'</c> 的封闭登记表（未登记的名字在构造期抛）。</summary>
        private readonly MSpecServerCustomEffects _customEffects;

        /// <summary>profile 级错误面（语料没声明就是 <c>null</c> ⇒ 拒绝路径保持空帧）。</summary>
        private readonly MSpecServerErrorPlan? _errorPlan;

        /// <summary>
        ///     profile 级应答**外壳**固定项（<c>replyEnvelopeFields</c>）：每帧应答先写它们，再写命令模板。
        ///     空表 ⇒ 行为与之前完全一致（既有声明逐字节不变）。
        /// </summary>
        private readonly IReadOnlyList<MSpecServerReplyAssignment> _replyEnvelope;
        private readonly string? _expectedPassword;
        private readonly string? _expectedSystemType;
        private readonly Action<string>? _log;
        private readonly Dictionary<string, MSpecServerOperation> _operations;

        /// <summary>命令表按 <c>serverOp</c> 名索引（命令映射表的取值面）。</summary>
        private readonly Dictionary<string, MSpecServerOperation> _operationsByName;

        /// <summary>命令映射表（判别值 → op 名；空 ⇒ 直接用判别值查命令码表）。</summary>
        private readonly Dictionary<string, string> _commandMap;

        /// <summary>二进制封套（原语输出走 <c>$data</c>，文本封套走段落键值）。</summary>
        private readonly bool _binary;

        /// <summary>
        ///     可选的数量闭区间覆盖（按 <c>serverOp</c> 名）：<c>null</c>（缺省）⇒ 严格按声明面的
        ///     <c>minCount</c>/<c>maxCount</c>；返回非 <c>null</c> ⇒ 该命令改用返回的闭区间。
        ///     用于「协议库保持规范、个别协议侧复刻层需要放宽数量上限」的可选注入（默认行为零变化）。
        /// </summary>
        private readonly Func<string, (int Min, int Max)?>? _rangeCountOverride;

        /// <summary>
        ///     命令身份路径清单（仅二进制封套；由 <see cref="MSpecServerPath.ParseMany"/> 一次解析后缓存）。
        ///     1 条 = 单值身份（与引入复合键之前逐字节相同）；多条 = 复合判别键（前缀匹配，见 <see cref="TryMatchCommand"/>）。
        /// </summary>
        private readonly IReadOnlyList<MSpecServerPath>? _commandPaths;
        private readonly Dictionary<string, Action<RequestView, string>> _headSetters;
        private readonly Dictionary<MSpecServerEffect, Action<MSpecServerOperation, RequestView, ReplyDraft>> _effects;

        /// <summary>请求根的判别参数（声明面 <c>requestTypeParams</c>；空 ⇒ 无参数根）。</summary>
        private readonly Dictionary<string, object>? _requestParameters;

        /// <summary>响应根的判别参数（声明面 <c>responseTypeParams</c>）。</summary>
        private readonly Dictionary<string, object>? _responseParameters;

        /// <summary>
        ///     语料根的默认字节序（声明面 <c>rootByteOrder</c>）：<c>null</c> = 大端（既有家族零改动），
        ///     <see cref="ByteOrder.LittleEndian"/> = 小端根（封装头小端、语料不声明字段字节序）。
        /// </summary>
        private readonly ByteOrder? _rootByteOrder;

        private MSpecCompiledCodecDescriptor? _compiled;

        /// <summary>响应根的编译式描述符（响应根 ≠ 请求根时才可能与 <see cref="_compiled"/> 不同）。</summary>
        private MSpecCompiledCodecDescriptor? _responseCompiled;

        /// <summary><see cref="_responseCompiled"/> 的发布标志（先写值、后置位，语义见 <see cref="_compiledResolved"/>）。</summary>
        private volatile bool _responseCompiledResolved;

        /// <summary>
        ///     「已解析」发布标志 —— <c>volatile</c>，且**必须在值写入之后**才置位。
        /// </summary>
        /// <remarks>
        ///     🔴 顺序是安全契约：服务端一个实例会同时处理多个连接的帧（每连接一条执行栈），
        ///     首解析并发时旧写法（先置标志、后查表赋值）会让另一条栈读到「已解析 + 值为 null」，
        ///     把「还没取到」当成「未注册」而 fail-loud。与
        ///     <c>MSpecProtocolCodec._compiledCodecResolved</c> 同一份契约。
        /// </remarks>
        private volatile bool _compiledResolved;

        /// <summary>Initializes a new instance of <see cref="MSpecServerRuntime"/>.</summary>
        /// <param name="declaration">校验通过的服务端声明。</param>
        /// <param name="dataSource">数据源实现（协议侧唯一可自定义的部分）。</param>
        /// <param name="expectedPassword">逐帧校验的访问密码（null ⇒ 不校验）。</param>
        /// <param name="expectedSystemType">逐帧校验的系统编码（null ⇒ 不校验）。</param>
        /// <param name="log">可选日志回调。</param>
        /// <param name="staticCallHandler">
        ///     语料 <c>STATIC_CALL</c> 处理器（校验和 / 终止谓词）—— 编译式通道需要它与家族 codec
        ///     **同一份实现**，否则两侧校验和与文本段边界会分叉。
        /// </param>
        /// <param name="rangeCountOverride">
        ///     可选的数量闭区间覆盖（按命令名）；默认 <c>null</c> = 严格使用声明面的
        ///     <c>minCount</c>/<c>maxCount</c>（既有行为零变化）。
        /// </param>
        public MSpecServerRuntime(
            MSpecServerDeclaration declaration,
            IMSpecServerDataSource dataSource,
            string? expectedPassword = null,
            string? expectedSystemType = null,
            Action<string>? log = null,
            Func<string, object?[], object?>? staticCallHandler = null,
            MSpecServerCustomEffects? customEffects = null,
            Func<string, (int Min, int Max)?>? rangeCountOverride = null)
        {
            _declaration = declaration ?? throw new ArgumentNullException(nameof(declaration));
            _rangeCountOverride = rangeCountOverride;

            // 启动期闸：命令表必须与声明面自己声明的期望一致。
            // 不一致即抛 —— 没有「少一条命令照样跑」的静默降级分支。
            _declaration.VerifyOperationTable();

            _staticCallHandler = staticCallHandler;
            _dataSource = dataSource ?? throw new ArgumentNullException(nameof(dataSource));
            _rangeSource = dataSource as IMSpecServerRangeDataSource;
            _customEffects = customEffects ?? MSpecServerCustomEffects.Empty;
            _errorPlan = declaration.ErrorPlan;
            _replyEnvelope = declaration.ReplyEnvelope;
            _expectedPassword = expectedPassword;
            _expectedSystemType = expectedSystemType;
            _log = log;

            // 判别类型的根离开类型参数就解不出（探针实测 parameters=null ⇒ Decode 返回 null），
            // 所以参数在这一层拷成字典并逐帧带上（不让调用方共享声明里的那个只读字典）。
            _requestParameters = CopyParameters(declaration.RequestTypeParams);
            _responseParameters = CopyParameters(declaration.ResponseTypeParams);
            _rootByteOrder = declaration.RootLittleEndian ? ByteOrder.LittleEndian : null;

            // 码归一：命令表按**归一后**的命令码索引，`requestCn "0x03"` 与线上 `3` 命中同一条。
            _operations = new Dictionary<string, MSpecServerOperation>(StringComparer.Ordinal);
            foreach (MSpecServerOperation operation in declaration.Operations)
            {
                _operations[MSpecServerDeclaration.NormalizeCommandCode(operation.CommandCode)] = operation;
            }

            _operationsByName = new Dictionary<string, MSpecServerOperation>(StringComparer.Ordinal);
            foreach (MSpecServerOperation operation in declaration.Operations)
            {
                if (!_operationsByName.ContainsKey(operation.Name))
                {
                    _operationsByName[operation.Name] = operation;
                }
            }

            _commandMap = new Dictionary<string, string>(declaration.CommandMap, StringComparer.Ordinal);
            _binary = declaration.Envelope == MSpecServerEnvelope.Binary;

            if (declaration.Envelope == MSpecServerEnvelope.Binary)
            {
                // 🔴 二进制封套**没有凭据来源**（const:/env:/di: 未落地）。传了期望凭据就等于
                //    每帧都拿空值去比 ⇒ 静默全拒；这种「看起来配好了其实全拒」的形态在构造期就拦。
                if (expectedPassword is not null || expectedSystemType is not null)
                {
                    throw new ArgumentException(
                        "声明面封套 'binary' 没有凭据来源（凭据面属 E-7）：传 expectedPassword / expectedSystemType "
                        + "只会让每一帧都按凭据不符被拒。请改为文本封套或等 E-7 落地。",
                        nameof(expectedPassword));
                }

                string identityPath = declaration.CommandIdentityIsCaseName
                    ? declaration.CommandCasePath
                    : declaration.CommandPath;
                if (identityPath.Length == 0)
                {
                    throw new InvalidOperationException(
                        "声明面封套 'binary' 缺命令身份路径（'" + MSpecServerDeclaration.CommandPathField + "' / '"
                        + MSpecServerDeclaration.CommandCasePathField + "'）—— 构建期校验应已拦下。");
                }

                _commandPaths = MSpecServerPath.ParseMany(identityPath);
            }

            _headSetters = new Dictionary<string, Action<RequestView, string>>(StringComparer.Ordinal);
            RegisterHeadSetter(declaration.RouteQueryKey, (view, value) => view.Query = value);
            RegisterHeadSetter(declaration.RouteSystemKey, (view, value) => view.SystemType = value);
            RegisterHeadSetter(declaration.RouteCommandKey, (view, value) => view.CommandCode = value);
            RegisterHeadSetter(declaration.RoutePasswordKey, (view, value) => view.Password = value);
            RegisterHeadSetter(declaration.RouteDeviceKey, (view, value) => view.DeviceId = value);
            RegisterHeadSetter(declaration.RouteFlagKey, (view, value) => view.Flag = value);

            _effects = new Dictionary<MSpecServerEffect, Action<MSpecServerOperation, RequestView, ReplyDraft>>
            {
                [MSpecServerEffect.Ack] = ApplyAck,
                [MSpecServerEffect.Put] = ApplyPut,
                [MSpecServerEffect.Lookup] = ApplyLookup,
                [MSpecServerEffect.LookupOrPut] = ApplyLookupOrPut,
                [MSpecServerEffect.Dump] = ApplyDump,
                [MSpecServerEffect.RangeRead] = ApplyRangeRead,
                [MSpecServerEffect.RangeWrite] = ApplyRangeWrite,
                [MSpecServerEffect.Custom] = ApplyCustom
            };

            ValidateEffectCapabilities(declaration);
        }

        /// <summary>
        ///     能力闸：声明里出现的每个原语都必须有**可用的实现**（区间面要有能装下值数组的数据源，
        ///     custom 面要有已登记的处理器）。缺一即在构造期抛，并把缺的东西点名。
        /// </summary>
        /// <remarks>
        ///     🔴 放在构造期而不是「第一帧」：服务端启动即校验，避免「配置起来了、跑到某条命令才炸」。
        /// </remarks>
        private void ValidateEffectCapabilities(MSpecServerDeclaration declaration)
        {
            List<string> rangeOperations = [];
            List<string> unregisteredCustom = [];
            foreach (MSpecServerOperation operation in declaration.Operations)
            {
                if (operation.Effect == MSpecServerEffect.RangeRead || operation.Effect == MSpecServerEffect.RangeWrite)
                {
                    rangeOperations.Add("'" + operation.Name + "'");
                    continue;
                }

                if (operation.Effect == MSpecServerEffect.Custom
                    && !_customEffects.TryGetHandler(operation.CustomEffect, out MSpecServerCustomEffectHandler? _))
                {
                    unregisteredCustom.Add("'" + operation.Name + "' → '" + operation.CustomEffect + "'");
                }
            }

            if (rangeOperations.Count > 0 && _rangeSource is null)
            {
                throw new ArgumentException(
                    "声明面有区间原语命令（" + string.Join(", ", rangeOperations) + "），但数据源实现 '"
                    + _dataSource.GetType().Name + "' 没有实现 " + nameof(IMSpecServerRangeDataSource)
                    + " —— 寄存器/位数组装不进 string → string 的键值契约（E-4）。",
                    "dataSource");
            }

            if (unregisteredCustom.Count > 0)
            {
                throw new InvalidOperationException(
                    "声明面的 custom effect 未登记：" + string.Join("；", unregisteredCustom)
                    + "。已登记：" + (_customEffects.RegisteredNames.Count == 0
                        ? "（无）"
                        : string.Join(", ", _customEffects.RegisteredNames))
                    + "。登记是显式常量表（MSpecServerCustomEffects.Add），不按名字反射查找。");
            }
        }

        /// <summary>声明面（供诊断/测试读取；运行时不再改它）。</summary>
        public MSpecServerDeclaration Declaration => _declaration;

        /// <summary>
        ///     处理一帧请求并产出应答帧。协议级失败（解不出、命令表外、凭据不符）**不抛异常**，
        ///     而是按声明面的拒绝码产出一帧应答 —— 与手写 handler 的兜底行为一致。
        /// </summary>
        /// <param name="frame">收到的请求帧原始字节。</param>
        /// <returns>应答结果。</returns>
        public MSpecServerResponse Handle(byte[] frame)
        {
            if (frame is null)
            {
                throw new ArgumentNullException(nameof(frame));
            }

            // 封套分派：binary 走「解码树 + 字段路径」路由；其余只有 text。
            // 值域二值封闭，走到非 Text 说明声明对象不是经 Build 产出的 —— 显式抛，绝不按文本段解析。
            if (_declaration.Envelope == MSpecServerEnvelope.Binary)
            {
                return HandleBinary(frame);
            }

            if (_declaration.Envelope != MSpecServerEnvelope.Text)
            {
                throw new InvalidOperationException(
                    "服务端封套 '" + _declaration.Envelope + "' 没有运行时路由：文本段解析只服务 'Text' 封套，"
                    + "不接受静默降级。");
            }

            RequestView? request = null;
            try
            {
                Dictionary<string, object?> decoded = DecodeRootFrame(frame);
                string segment = ReadMemberText(decoded, _declaration.RequestRouteMember);
                request = ParseRequest(segment);

                if (!_operations.TryGetValue(
                        MSpecServerDeclaration.NormalizeCommandCode(request.CommandCode),
                        out MSpecServerOperation? operation))
                {
                    // 拒绝码来自错误表：语义键 unknown-command ⇒ 表值 ⇒ 应答段。
                    _log?.Invoke("命令码 '" + request.CommandCode + "' 不在声明面的命令表内，按错误表 '"
                        + MSpecServerErrorKeys.UnknownCommand + "' 应答。");
                    return RejectText(request, MSpecServerErrorKeys.UnknownCommand, null);
                }

                string? rejectKey = ValidateCredentials(request);
                if (rejectKey is not null)
                {
                    _log?.Invoke("命令码 '" + request.CommandCode + "' 凭据校验失败，按错误表 '" + rejectKey + "' 应答。");
                    return RejectText(request, rejectKey, operation);
                }

                ReplyDraft draft = new();
                _effects[operation.Effect](operation, request, draft);
                return Reply(request, draft.CommandCode, _declaration.SuccessResponseCode, draft.Info, draft.Data);
            }
            catch (Exception exception)
            {
                _log?.Invoke("请求处理失败（" + exception.GetType().Name + "）：" + exception.Message);
                RequestView fallback = new()
                {
                    CommandCode = request?.CommandCode ?? "",
                    DeviceId = request?.DeviceId ?? "",
                    SystemType = request?.SystemType ?? ""
                };

                // 兜底应答用**当前时刻**补戳（请求里的 QN 可能根本没解出来）。
                fallback.Query = DateTime.Now.ToString(_declaration.QueryStampFormat, CultureInfo.InvariantCulture);
                return RejectText(fallback, MSpecServerErrorKeys.DecodeError, null);
            }
        }

        /// <summary>
        ///     二进制封套的处理（路由）：解请求树 → 按路径取命令身份 → 命令映射表 → 原语。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         三类拒绝**不抛异常**（与文本封套的兜底同口径）：解码失败、身份取不到/为空、表外命令。
        ///         拒绝应答带 <see cref="MSpecServerResponse.RejectionReason"/>，帧为空 —— 错误面（错误码落点 +
        ///         错误应答模板）属 S-E。
        ///     </para>
        ///     <para>
        ///         声明了 <c>commandMap</c> 就**只走映射表**：未命中的判别值不会被拿去再查一次命令码表
        ///         （那等于把「命令是谁」埋回字节值上，且会让未声明的能力静默生效）。
        ///     </para>
        /// </remarks>
        private MSpecServerResponse HandleBinary(byte[] frame)
        {
            Dictionary<string, object?> decoded;
            try
            {
                decoded = DecodeRootFrame(frame);
            }
            catch (Exception exception)
            {
                _log?.Invoke("请求解码失败（" + exception.GetType().Name + "）：" + exception.Message);
                return BinaryReject(
                    MSpecServerErrorKeys.DecodeError,
                    "decode-failed: " + exception.GetType().Name + ": " + exception.Message,
                    string.Empty,
                    new Dictionary<string, string>(StringComparer.Ordinal),
                    null);
            }

            // 命令身份不在声明面时，TryHandleDecoded 仍产出拒绝应答 —— Handle 的对外行为逐字节一致。
            TryHandleDecoded(decoded, out MSpecServerResponse response);
            return response;
        }

        /// <summary>
        ///     按**已解码的请求树**处理一帧（二进制封套）；返回 <c>false</c> ⇔ 这帧的命令身份不在声明面。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         「不在声明面」的判定点只有三个：身份路径取不到值、身份为空、判别值/命令码不在命令表内。
        ///         调用方（多权重服务端）据此**回落到自己的既有路径** —— 那是 「复合命令保留手写」形态：
        ///         声明面只承接它声明过的命令，未声明的命令不是错误，而是「不归我管」。
        ///     </para>
        ///     <para>
        ///         <paramref name="response"/> 恒为 <see cref="Handle"/> 会给出的结果：返回 <c>false</c> 时它是一帧
        ///         声明面的拒绝应答（诊断可读；调用方应改用自己那条路径的应答，别把它发出去）。
        ///     </para>
        ///     <para>
        ///         🔴 解码失败**不在**这里判定：调用方已经解过一帧。解不出帧不构成「命令不在声明面」，
        ///         必须由调用方按自己的既有语义处理（否则畸形帧会被静默换成一帧声明面的拒绝应答）。
        ///     </para>
        /// </remarks>
        /// <param name="decoded">已解码的请求树（根 = 请求根类型）。</param>
        /// <param name="response">处理结果（返回 <c>false</c> 时为拒绝应答）。</param>
        /// <returns>命令属于声明面 ⇔ <c>true</c>。</returns>
        public bool TryHandleDecoded(Dictionary<string, object?> decoded, out MSpecServerResponse response)
        {
            if (decoded is null)
            {
                throw new ArgumentNullException(nameof(decoded));
            }

            Dictionary<string, string> routeValues = MSpecServerPath.Flatten(decoded);

            // 复合判别键（X1）：按声明面的路径清单逐段取值（解码树优先、根类型判别参数兜底），
            // 取到的各段再按「最长前缀优先」查命令映射表。单路径时这就是原来那一次取值 + 一次查表。
            if (!MSpecServerPath.TryResolveSegments(
                    decoded,
                    _commandPaths!,
                    _requestParameters,
                    out string[] identitySegments,
                    out bool identityEmpty,
                    out string? identityError))
            {
                _log?.Invoke("命令身份取不到：" + identityError);
                response = BinaryReject(
                    MSpecServerErrorKeys.UnknownCommand,
                    (identityEmpty ? "command-identity-empty: " : "command-identity-missing: ") + identityError,
                    string.Empty,
                    routeValues,
                    decoded);
                return false;
            }

            string identity = MSpecServerPath.BuildKey(identitySegments, identitySegments.Length);
            MSpecServerOperation? operation = null;
            string commandCode = identity;
            if (_commandMap.Count > 0)
            {
                if (!TryMatchCommand(identitySegments, out string matchedKey, out string mappedName))
                {
                    string reason = "unknown-command: 判别值 '" + identity + "' 不在 '"
                        + MSpecServerDeclaration.CommandMapField + "' 内（声明了映射表即无回落；已声明键："
                        + DescribeCommandMapKeys() + "）。";
                    _log?.Invoke(reason);
                    response = BinaryReject(MSpecServerErrorKeys.UnknownCommand, reason, identity, routeValues, decoded);
                    return false;
                }

                commandCode = mappedName;
                if (!_operationsByName.TryGetValue(mappedName, out operation))
                {
                    // 构建期已校验「映射表的值必须是已声明 op 名」：走到这里是接线漂移，不猜、不降级。
                    throw new InvalidOperationException(
                        "声明面 '" + MSpecServerDeclaration.CommandMapField + "' 的 op 名 '" + mappedName
                        + "' 不在命令表内（构建期校验应已拦下）。");
                }
            }
            else if (!_operations.TryGetValue(identity, out operation))
            {
                string reason = "unknown-command: 命令码 '" + identity + "' 不在声明面的命令表内。";
                _log?.Invoke(reason);
                response = BinaryReject(MSpecServerErrorKeys.UnknownCommand, reason, identity, routeValues, decoded);
                return false;
            }

            RequestView request = new()
            {
                CommandCode = commandCode,
                Tree = decoded
            };

            // 二进制封套没有段头键：原语（put/lookup/dump）的键值面来自解码树的摊平路径。
            foreach (KeyValuePair<string, string> pair in routeValues)
            {
                AddOrReplace(request.Pairs, pair.Key, pair.Value);
            }

            // 约束原语：数量闭区间 / byteCount 交叉校验 / 枚举约束。
            // 违反 ⇒ 走声明面的拒绝应答（异常码落点由 rejectTemplate 的 `$data` 决定），不是异常、不是截断。
            string? violation = EvaluateConstraints(operation, decoded, out string violationKey);
            if (violation is not null)
            {
                _log?.Invoke("约束违反（命令 '" + operation.Name + "'，语义键 '" + violationKey + "'）：" + violation);
                response = ViolationReply(operation, request, decoded, routeValues, violationKey, violation);
                return true;
            }

            ReplyDraft draft = new();
            try
            {
                _effects[operation.Effect](operation, request, draft);
            }
            catch (MSpecServerRangeViolationException rangeViolation)
            {
                // 数据源侧失败（空间不存在 / 地址越界 / 返回值个数不符）同样是「协议级拒绝」：
                // 回一帧声明的错误应答，绝不把异常抛给调用方（那会让服务端连接线程直接断）。
                _log?.Invoke("区间操作失败（命令 '" + operation.Name + "'，语义键 '" + rangeViolation.ErrorKey
                    + "'）：" + rangeViolation.Message);
                response = ViolationReply(
                    operation, request, decoded, routeValues, rangeViolation.ErrorKey, rangeViolation.Message,
                    preferErrorTable: true);
                return true;
            }

            // 应答值树模板：组值树 → 语料编码。组帧失败**不抛出去**（协议级失败一律走显式拒绝），
            // 因为一个畸形帧比一帧明确的拒绝更难排查。
            byte[] replyFrame;
            try
            {
                replyFrame = BuildBinaryFrame(operation, decoded, draft.Output);
            }
            catch (Exception exception)
            {
                _log?.Invoke("应答帧组装失败（" + exception.GetType().Name + "）：" + exception.Message);
                response = BinaryReject(
                    null,
                    "reply-frame-failed: " + exception.GetType().Name + ": " + exception.Message,
                    commandCode,
                    routeValues,
                    decoded);
                return true;
            }

            response = BinaryReply(request, _declaration.SuccessResponseCode, string.Empty, routeValues, decoded, replyFrame);
            return true;
        }

        /// <summary>
        ///     按**最长前缀优先**在命令映射表里找命中项。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         判别段有 N 段时，声明面上的键允许只有前 M 段（M ≤ N）：语料 <c>typeSwitch</c> 的 case 就是这么写的
        ///         —— 三元判别里多数 case 只给 <c>command,response</c>，长度 0 的特例才给第三段
        ///         （<c>['0x0004','true','0' NullListServicesResponse]</c>）。所以匹配从**全长键**开始、逐段缩短，
        ///         第一次命中即采用：段数最多者赢，特例键（更长）压过通用键。
        ///     </para>
        ///     <para>
        ///         🔴 两种错法都不能有：① 只查全长键 ⇒ 声明面上本来就更短的键永远命中不到（那类声明的全族被拒）；
        ///         ② 从最短往上查（或按声明顺序先命中即用）⇒ 通用键压过特例键，行为随声明顺序漂移。
        ///     </para>
        /// </remarks>
        /// <param name="segments">已归一的各段判别值（顺序 = 声明面的路径顺序）。</param>
        /// <param name="matchedKey">命中的映射表键（诊断用）。</param>
        /// <param name="operationName">键对应的 <c>serverOp</c> 名。</param>
        /// <returns>是否命中。</returns>
        private bool TryMatchCommand(string[] segments, out string matchedKey, out string operationName)
        {
            for (int length = segments.Length; length >= 1; length--)
            {
                string key = MSpecServerPath.BuildKey(segments, length);
                if (_commandMap.TryGetValue(key, out string? mapped))
                {
                    matchedKey = key;
                    operationName = mapped;
                    return true;
                }
            }

            matchedKey = string.Empty;
            operationName = string.Empty;
            return false;
        }

        /// <summary>映射表键清单（拒绝原因里点名用；按序数排序，读数与声明顺序无关）。</summary>
        private string DescribeCommandMapKeys()
        {
            List<string> keys = [.. _commandMap.Keys];
            keys.Sort(StringComparer.Ordinal);
            return keys.Count == 0 ? "（无）" : string.Join("; ", keys);
        }

        /// <summary>
        ///     按应答计划组一帧：写 case 名 → 逐项求值写树 → 用 <c>replyRootType</c> 编码。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         <c>$data</c> 的落点规则：原语输出为 <c>null</c> ⇒ **不写这个键**（语料的隐式长度/计数
        ///         字段随之算成 0，例如 Modbus 的 <c>byteCount = COUNT(value) = 0</c>）；输出非空才落。
        ///         反过来「原语产出了值但模板里没有 <c>$data</c> 项」是失败：静默丢值比错帧更难查。
        ///     </para>
        ///     <para>
        ///         <c>@path</c> 取不到值（请求树里没有该成员 / optional 缺失）同样是失败：回显字段缺一个，
        ///         编出来的帧长度与语义都变了，不能拿「缺省 0」糊过去。
        ///     </para>
        /// </remarks>
        private byte[] BuildBinaryFrame(
            MSpecServerOperation operation,
            Dictionary<string, object?> requestTree,
            object? effectData)
        {
            MSpecServerReplyPlan plan = operation.Reply
                ?? throw new InvalidOperationException(
                    "声明面没有给命令 '" + operation.Name + "' 应答计划（构建期校验应已拦下）。");

            return BuildPlanFrame(operation.Name, plan, requestTree, effectData);
        }

        /// <summary>
        ///     拒绝应答：用命令的 <c>rejectCase</c>/<c>rejectTemplate</c> 组帧，
        ///     <c>$data</c> = 声明的 <c>violationCode</c>（例如 Modbus 的 <c>ILLEGAL_DATA_VALUE</c>）。
        /// </summary>
        /// <remarks>
        ///     与成功应答共用 <see cref="BuildPlanFrame"/>：两条路径的取值/落点/编码规则必须同一份，
        ///     否则「错误帧能编、成功帧编不出」这类分叉会藏在两条几乎相同的代码里。
        /// </remarks>
        private byte[] BuildRejectFrame(
            MSpecServerOperation operation,
            Dictionary<string, object?> requestTree,
            string? violationCode)
        {
            MSpecServerReplyPlan plan = operation.Reject
                ?? throw new InvalidOperationException(
                    "命令 '" + operation.Name + "' 没有拒绝应答计划（构建期校验应已拦下）。");

            return BuildPlanFrame(operation.Name, plan, requestTree, violationCode);
        }

        /// <summary>按一份计划组值树并编码（成功应答与拒绝应答的唯一实现）。</summary>
        private byte[] BuildPlanFrame(
            string operationName,
            MSpecServerReplyPlan plan,
            Dictionary<string, object?> requestTree,
            object? effectData)
        {
            Dictionary<string, object> tree = BuildPlanTree(operationName, plan, requestTree, effectData);
            return EncodeRootFrame(plan.RootType, tree);
        }

        /// <summary>
        ///     应答项的应用顺序：**外壳固定项（profile）→ 命令模板**。后者覆盖同名落点 ——
        ///     外壳承载「随传输变」的 ADU 回显，命令模板承载 PDU 形状，两者正交（多 profile 共用一张命令表）。
        /// </summary>
        private IEnumerable<MSpecServerReplyAssignment> EnumerateAssignments(MSpecServerReplyPlan plan)
        {
            foreach (MSpecServerReplyAssignment assignment in _replyEnvelope)
            {
                yield return assignment;
            }

            foreach (MSpecServerReplyAssignment assignment in plan.Assignments)
            {
                yield return assignment;
            }
        }
        /// <summary>按一份计划组出**值树**（不编码）—— 错误帧要在编码前再写码值。</summary>
        private Dictionary<string, object> BuildPlanTree(
            string operationName,
            MSpecServerReplyPlan plan,
            Dictionary<string, object?> requestTree,
            object? effectData)
        {
            Dictionary<string, object> tree = new(StringComparer.Ordinal);

            if (plan.CaseNamePath is not null)
            {
                string replyCase = plan.CaseFromRequest
                    ? ResolveReplyCaseFromRequest(plan, requestTree)
                    : plan.CaseName ?? string.Empty;
                if (replyCase.Length == 0)
                {
                    throw new InvalidOperationException("应答 case 为空（声明面 '" + MSpecServerDeclaration.ReplyCaseField + "'）。");
                }

                AssignReplyValue(tree, plan.CaseNamePath, replyCase);
            }

            bool landed = false;
            foreach (MSpecServerReplyAssignment assignment in EnumerateAssignments(plan))
            {
                // 🔴 这里不用 switch：服务端面有一条静态闸禁止 switch（分派必须来自语料命令表，
                //    `GenericServerCriteriaLockTests.Criterion2`）。前三态 + 第四态（值变换）的语义见
                //    `MSpecServerReplyExpression` 与 `MSpecValueCodecs` 的封闭集说明。
                object? value;
                if (assignment.Expression == MSpecServerReplyExpression.Literal)
                {
                    value = assignment.Literal;
                }
                else if (assignment.Expression == MSpecServerReplyExpression.RequestValue)
                {
                    MSpecServerPath requestPath = assignment.RequestPath!;
                    if (!MSpecServerPath.TryResolveValue(requestTree, requestPath, out object? echoed, out string? echoError))
                    {
                        throw new InvalidOperationException("回显路径 '" + requestPath.Text + "' 取不到值：" + echoError);
                    }

                    if (echoed is null)
                    {
                        throw new InvalidOperationException(
                            "回显路径 '" + requestPath.Text + "' 解出 null（请求里没有该字段），不能按缺省值编应答。");
                    }

                    value = echoed;
                }
                else
                {
                    // EffectData：裸 `$data` 落整份原语输出；`$data.<成员>` 落同一份输出里的一个成员。
                    landed = true;
                    if (effectData is null || IsEmptyOutput(effectData))
                    {
                        // 输出为空 ⇒ 不写这个键（隐式计数随之算成 0），不是错误。
                        continue;
                    }

                    value = assignment.EffectDataPath is null
                        ? effectData
                        : ResolveEffectDataMember(operationName, assignment.EffectDataPath, effectData);
                }

                // 第四态：取值之后套一层**封闭枚举**里的值变换（应答模板 = 写方向 ⇒ 前向）。
                if (assignment.Codec is MSpecValueCodec codec)
                {
                    value = ApplyReplyCodec(operationName, codec, assignment.CodecOutput, value);
                }

                AssignReplyValue(tree, assignment.Path, value);
            }

            if (!landed && effectData is not null && !IsEmptyOutput(effectData))
            {
                throw new InvalidOperationException(
                    "命令 '" + operationName + "' 的原语产出了值，但模板里没有 '$data' 项 —— 值会静默丢掉（声明面 '"
                    + MSpecServerDeclaration.ReplyTemplateField + "）。");
            }

            return tree;
        }

        /// <summary>
        ///     应答模板里的值变换。
        /// </summary>
        /// <remarks>
        ///     失败**必须点名命令并抛出**：把非法的值编进应答等于给对端一个错值，比空帧更难查。
        ///     语义与严格性在 <see cref="MSpecValueCodecs" /> 一处，这里只做「转交 + 归因」。
        /// </remarks>
        private static object ApplyReplyCodec(
            string operationName,
            MSpecValueCodec codec,
            MSpecValueCodecOutputKind output,
            object? value)
        {
            try
            {
                return MSpecValueCodecs.Apply(codec, value, output);
            }
            catch (Exception exception) when (exception is MSpecValueCodecException)
            {
                throw new InvalidOperationException(
                    "命令 '" + operationName + "' 的应答模板用值变换 '" + MSpecValueCodecs.Name(codec)
                    + "' 失败：" + exception.Message, exception);
            }
        }

        /// <summary>
        ///     `$data.<成员路径>`：在同一份原语输出（<see cref="MSpecServerReplyExpression.EffectData"/>）里点成员。
        /// </summary>
        /// <remarks>
        ///     🔴 成员取不到 / 解出 null 一律 fail-loud：给二进制协议编一帧缺字段的应答比空帧更难查。
        ///     不做缺省值兜底（与 `@path` 回显同一口径）。
        /// </remarks>
        private static object? ResolveEffectDataMember(string operationName, MSpecServerPath memberPath, object effectData)
        {
            if (effectData is not IReadOnlyDictionary<string, object?> outputTree)
            {
                throw new InvalidOperationException(
                    "命令 '" + operationName + "' 的模板用了 '$data." + memberPath.Text + "'，但原语输出是 "
                    + effectData.GetType().Name + "（成员寻址要求输出是 IReadOnlyDictionary<string, object?> 形状的树）。");
            }

            if (!MSpecServerPath.TryResolveValue(outputTree, memberPath, out object? value, out string? error))
            {
                throw new InvalidOperationException(
                    "命令 '" + operationName + "' 的 '$data." + memberPath.Text + "' 取不到：" + error);
            }

            if (value is null)
            {
                throw new InvalidOperationException(
                    "命令 '" + operationName + "' 的 '$data." + memberPath.Text + "' 解出 null（不按缺省值编应答）。");
            }

            return value;
        }

        /// <summary>
        ///     错误 case 的**运行期选择**（<c>errorReplyCasePath</c> + <c>errorReplyCaseMap</c>）：
        ///     取请求值 ⇒ 归一到命令码口径 ⇒ 查映射 ⇒ 得到该 case 的名字与落点。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         选中之后返回的是一份**同形副本**：模板赋值清单 / 原语落点照搬，只有 case 名与 case 落点
        ///         来自映射目标（每个 case 的 case 名落点可以不同，嵌套判别层是分层键）。
        ///     </para>
        ///     <para>
        ///         🔴 取不到值 / 值不在映射里 ⇒ 抛错（调用方降级成「无帧 + 原因」）。映射没有缺省项：
        ///         这正是「表外命令码不回帧、表外器件码回 02」的表达方式 —— 选择器是命令码，映射只登记
        ///         三条能应答的命令码。
        ///     </para>
        /// </remarks>
        private static MSpecServerReplyPlan SelectErrorReplyPlan(
            MSpecServerErrorPlan plan,
            MSpecServerReplyPlan basePlan,
            Dictionary<string, object?> requestTree)
        {
            MSpecServerPath selectorPath = plan.CaseSelectorPath!;
            if (!MSpecServerPath.TryResolveValue(requestTree, selectorPath, out object? selector, out string? error))
            {
                throw new InvalidOperationException(
                    "错误 case 选择器 '" + selectorPath.Text + "' 取不到值（请求里没有该字段）：" + error);
            }

            if (selector is null)
            {
                throw new InvalidOperationException(
                    "错误 case 选择器 '" + selectorPath.Text + "' 解出 null（不按缺省值猜 case）。");
            }

            string key = MSpecServerDeclaration.NormalizeCommandCode(MSpecServerPath.NormalizeValue(selector));
            if (key.Length == 0)
            {
                throw new InvalidOperationException(
                    "错误 case 选择器 '" + selectorPath.Text + "' 解出空值（不按缺省值猜 case）。");
            }

            if (!plan.CaseSelectorMap.TryGetValue(key, out MSpecServerReplyCaseChoice? choice))
            {
                System.Text.StringBuilder available = new();
                foreach (string candidate in plan.CaseSelectorMap.Keys)
                {
                    if (available.Length > 0)
                    {
                        available.Append(", ");
                    }

                    available.Append(candidate);
                }

                throw new InvalidOperationException(
                    "错误 case 选择器 '" + selectorPath.Text + "' 的值 '" + key + "' 没有映射（已映射："
                    + (available.Length == 0 ? "（无）" : available.ToString()) + "）⇒ 不产帧。");
            }

            return new MSpecServerReplyPlan
            {
                RootType = basePlan.RootType,
                CaseName = choice.CaseName,
                CaseNamePath = choice.Path,
                OutputPath = basePlan.OutputPath,
                Assignments = basePlan.Assignments
            };
        }

        /// <summary>
        ///     按错误表组一帧错误应答：语义键 ⇒ 码值序列 ⇒ 逐个写进 <c>errorCodePaths</c> 的落点，
        ///     其余固定项（case / 常量 / 请求回显）来自 <c>errorReplyFields</c>。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     值序列为空 = 换帧型错误：只换 case，不写任何码。
        ///     </para>
        ///     <para>
        ///     🔴 回显项（<c>@path</c>）取不到值时**不猜缺省**：组帧抛错，由调用方降级成「无帧 + 原因」。
        ///     给二进制协议编一帧事务号不匹配的应答等于没应答，比空帧更难查。
        ///     </para>
        /// </remarks>
        private byte[] BuildErrorFrame(string key, MSpecServerOperation? operation, Dictionary<string, object?>? requestTree)
        {
            MSpecServerErrorPlan plan = _errorPlan ?? throw new InvalidOperationException(
                "声明面没有错误面（'" + MSpecServerDeclaration.ErrorTableField + "'）：拒绝路径无帧可产。");

            MSpecServerReplyPlan replyPlan = plan.Plan ?? throw new InvalidOperationException(
                "错误面缺 case/模板（构建期校验应已拦下）。");

            if (!plan.Table.TryGetValue(key, out IReadOnlyList<string>? found))
            {
                throw new InvalidOperationException(
                    "错误表没有语义键 '" + key + "'（构建期触达面校验应已拦下）。");
            }

            IReadOnlyList<string> values = found;

            Dictionary<string, object?> echoTree = requestTree ?? new Dictionary<string, object?>(StringComparer.Ordinal);

            // 错误 case 的来源二选一：静态 `errorReplyCase`（plan 里已钉住）或按请求值选
            // （`errorReplyCasePath` + `errorReplyCaseMap`，见 MSpecServerErrorPlan.CaseSelectorPath）。
            // 选不出 ⇒ 抛错，由 BinaryReject 降级成「无帧 + 原因」—— 这里绝不猜一个缺省 case。
            MSpecServerReplyPlan selected = plan.CaseSelectorPath is null
                ? replyPlan
                : SelectErrorReplyPlan(plan, replyPlan, echoTree);

            Dictionary<string, object> tree = BuildPlanTree("error:" + key, selected, echoTree, null);

            for (int i = 0; i < plan.CodePaths.Count; i++)
            {
                string value = i < values.Count ? ResolveErrorValue(values[i], operation) : string.Empty;
                if (value.Length == 0)
                {
                    continue;
                }

                bool textual = i < plan.CodeTargetIsText.Count && plan.CodeTargetIsText[i];
                AssignReplyValue(tree, plan.CodePaths[i], ParseErrorCode(value, textual));
            }

            return EncodeRootFrame(plan.RootType, tree);
        }

        /// <summary>
        ///     错误表里一个值的求值：<c>$rejectInfo</c> ⇒ 拒绝命令的 <c>rejectInfo</c>（无命令 ⇒ 空串），
        ///     其余按字面。
        /// </summary>
        private static string ResolveErrorValue(string token, MSpecServerOperation? operation)
        {
            if (string.Equals(token, "$rejectInfo", StringComparison.Ordinal))
            {
                return operation?.RejectInfo ?? string.Empty;
            }

            return token;
        }

        /// <summary>
        ///     错误码字面量 → 值树元素。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         口径按**落点字段的声明形状**分两档（<paramref name="textual"/> 来自构建期的
        ///         <see cref="MSpecServerErrorPlan.CodeTargetIsText"/>，运行期不重判）：
        ///     </para>
        ///     <para>
        ///         ① 文本落点（<c>string</c>/<c>vstring</c>、枚举成员名）⇒ **表里的原文**，逐字符写。
        ///         🔴 归一成整数会把 <c>"03"</c> 变成 <c>3</c>，编译式 writer 再写成 <c>"3"</c> + NUL 补齐
        ///         （<c>MSpecCompiledWriter.WriteString</c> ⇒ <c>0x33 0x00</c>）—— 线上不是协议要的 ASCII
        ///         <c>"03"</c>，是坏帧。
        ///     </para>
        ///     <para>
        ///         ② 数值落点 ⇒ 十进制 / <c>0x</c> / <c>true</c>|<c>false</c> 归一（既有语义不变）。
        ///         数字形态的文本码（<c>"0001"</c>）在这一档仍是数值：定宽 ASCII 十进制槽
        ///         （<c>encoding='ASCII'</c>）的标量基础词是数值，补零由 <c>WriteAsciiDecimal</c> 负责。
        ///     </para>
        /// </remarks>
        private static object ParseErrorCode(string text, bool textual)
        {
            string trimmed = text.Trim();
            if (textual)
            {
                return trimmed;
            }

            if (string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (string.Equals(trimmed, "false", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                && long.TryParse(trimmed[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out long hex))
            {
                return hex;
            }

            if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number))
            {
                return number;
            }

            return trimmed;
        }

        private static bool IsEmptyOutput(object value) =>
            value is System.Collections.ICollection collection && collection.Count == 0;

        private static void AssignReplyValue(Dictionary<string, object> tree, MSpecServerPath path, object? value)
        {
            if (!MSpecServerPath.TryAssign(tree, path, value, out string? error))
            {
                throw new InvalidOperationException(
                    error ?? ("应答落点 '" + path.Text + "' 写入失败。"));
            }
        }

        /// <summary>
        ///     <c>replyCase "=request"</c>：从请求树同一容器路径的 <c>_type</c> 读出请求 case 名，
        ///     再按构建期定好的配对表换成应答 case 名。
        /// </summary>
        private static string ResolveReplyCaseFromRequest(
            MSpecServerReplyPlan plan,
            Dictionary<string, object?> requestTree)
        {
            if (!MSpecServerPath.TryResolveValue(requestTree, plan.CaseNamePath!, out object? caseValue, out string? error))
            {
                throw new InvalidOperationException("'=request' 读不到请求 case 名：" + error);
            }

            string? requestCase = MSpecServerPath.NormalizeValue(caseValue);
            if (string.IsNullOrEmpty(requestCase))
            {
                throw new InvalidOperationException("'=request' 解出的请求 case 名为空。");
            }

            if (!plan.RequestCaseMap.TryGetValue(requestCase!, out string? replyCase))
            {
                System.Text.StringBuilder available = new();
                foreach (KeyValuePair<string, string> pair in plan.RequestCaseMap)
                {
                    if (available.Length > 0)
                    {
                        available.Append(", ");
                    }

                    available.Append(pair.Key);
                }

                throw new InvalidOperationException(
                    "'=request' 的请求 case '" + requestCase + "' 没有应答配对（已配对："
                    + (available.Length == 0 ? "（无）" : available.ToString()) + "）。");
            }

            return replyCase;
        }

        /// <summary>二进制封套的应答（<paramref name="frame"/> 为成功路径组出的帧；拒绝路径传空）。</summary>
        private MSpecServerResponse BinaryReply(
            RequestView request,
            string responseCode,
            string rejectionReason,
            Dictionary<string, string> routeValues,
            Dictionary<string, object?>? decoded,
            byte[] frame)
        {
            bool rejected = rejectionReason.Length > 0;
            return new MSpecServerResponse
            {
                // 拒绝路径的帧由 rejectTemplate 组出；没有拒绝计划的 profile 传空数组 ⇒ 仍是空帧。
                Frame = frame,
                CommandCode = request.CommandCode,
                DeviceId = request.DeviceId,
                SystemType = request.SystemType,
                IsSuccess = !rejected
                    && string.Equals(responseCode, _declaration.SuccessResponseCode, StringComparison.Ordinal),
                ResponseCode = rejected ? string.Empty : responseCode,
                RejectionReason = rejectionReason,
                RequestTree = decoded,
                RouteValues = routeValues
            };
        }

        /// <summary>
        ///     二进制封套的拒绝应答（显式拒绝：<c>IsSuccess=false</c> + 原因，绝不静默当成功）。
        /// </summary>
        /// <param name="errorKey">
        ///     错误表的语义键：给了就按错误表产帧；<c>null</c> ⇒ 这一类失败**产不出**帧
        ///     （例如应答本身都组不出来），只留原因。
        /// </param>
        /// <param name="reason">可点名的拒绝原因（诊断面）。</param>
        /// <param name="commandCode">命令身份（能取到就给）。</param>
        /// <param name="routeValues">解码树的摊平读数（诊断面）。</param>
        /// <param name="decoded">请求解码树（错误帧的 <c>@回显</c> 取值面；解码失败时为 <c>null</c>）。</param>
        private MSpecServerResponse BinaryReject(
            string? errorKey,
            string reason,
            string commandCode,
            Dictionary<string, string> routeValues,
            Dictionary<string, object?>? decoded)
        {
            RequestView request = new()
            {
                CommandCode = commandCode
            };

            byte[] frame = [];
            // 语义键进拒绝文本：`RejectionReason` 的第一段就是「哪个失败面」，排查不必回看来源代码。
            string rejection = errorKey is null ? reason : "[" + errorKey + "] " + reason;
            if (errorKey is not null && _errorPlan is not null)
            {
                try
                {
                    frame = BuildErrorFrame(errorKey, null, decoded);
                }
                catch (Exception exception)
                {
                    // 错误帧组不出来时**不吞**：原因追加进拒绝文本，帧留空（两个缺陷都看得见）。
                    _log?.Invoke("错误帧组装失败（" + exception.GetType().Name + "）：" + exception.Message);
                    rejection += "；错误帧组装失败（语义键 '" + errorKey + "'）：" + exception.GetType().Name
                        + ": " + exception.Message;
                }
            }

            return BinaryReply(request, string.Empty, rejection, routeValues, decoded, frame);
        }

        private void RegisterHeadSetter(string keyName, Action<RequestView, string> setter)
        {
            if (keyName.Length > 0)
            {
                _headSetters[keyName] = setter;
            }
        }

        private RequestView ParseRequest(string segment)
        {
            if (string.IsNullOrEmpty(segment))
            {
                throw new ArgumentException("数据段为空。", nameof(segment));
            }

            ParseContext context = new(Encoding.UTF8.GetBytes(segment));
            Dictionary<string, object?> decoded = DecodeRouteText(context);
            if (context.Position != context.Buffer.Length)
            {
                throw new FormatException(
                    "数据段在第 " + context.Position.ToString(CultureInfo.InvariantCulture) + " 字节处停止但段长为 "
                    + context.Buffer.Length.ToString(CultureInfo.InvariantCulture) + "：尾部残留或缺失闭合符。");
            }

            RequestView view = new();
            foreach (KeyValuePair<string, string> pair in EnumeratePairs(decoded, _declaration.RoutePairArray))
            {
                if (_headSetters.TryGetValue(pair.Key, out Action<RequestView, string>? setter))
                {
                    setter(view, pair.Value);
                }
                else if (pair.Value.Length > 0)
                {
                    // 段头里的其它键（例如 PNUM/PNO/RF）落进参数区 —— 与手写路径同口径（空值丢弃）。
                    AddOrReplace(view.Pairs, pair.Key, pair.Value);
                }
            }

            if (_declaration.RouteRegionMember.Length == 0
                || !decoded.TryGetValue(_declaration.RouteRegionMember, out object? region)
                || region is not Dictionary<string, object?> regionPairs)
            {
                return view;
            }

            foreach (KeyValuePair<string, string> pair in EnumeratePairs(regionPairs, _declaration.RouteRegionPairs))
            {
                ApplyRegionPair(view, pair);
            }

            foreach (KeyValuePair<string, string> pair in EnumeratePairs(regionPairs, _declaration.RouteRegionTail))
            {
                ApplyRegionPair(view, pair);
            }

            return view;
        }

        private void ApplyRegionPair(RequestView view, KeyValuePair<string, string> pair)
        {
            if (_declaration.RegionTimeKey.Length > 0
                && string.Equals(pair.Key, _declaration.RegionTimeKey, StringComparison.Ordinal))
            {
                view.RegionTime = pair.Value;
                return;
            }

            AddOrReplace(view.Pairs, pair.Key, pair.Value);
        }

        /// <summary>凭据校验：通过返回 <c>null</c>，否则返回错误表的语义键。</summary>
        private string? ValidateCredentials(RequestView request)
        {
            if (_expectedPassword is not null)
            {
                if (request.Password.Length == 0
                    || !string.Equals(request.Password, _expectedPassword, StringComparison.Ordinal))
                {
                    return MSpecServerErrorKeys.BadCredential;
                }
            }

            if (_expectedSystemType is not null
                && !string.Equals(request.SystemType, _expectedSystemType, StringComparison.Ordinal))
            {
                return MSpecServerErrorKeys.BadSystem;
            }

            return null;
        }

        private void ApplyAck(MSpecServerOperation operation, RequestView request, ReplyDraft draft)
        {
            draft.CommandCode = _declaration.AckResponseCommandCode;
            draft.Info = operation.ReplyInfo;
        }

        private void ApplyPut(MSpecServerOperation operation, RequestView request, ReplyDraft draft)
        {
            foreach (KeyValuePair<string, string> pair in request.Pairs)
            {
                if (!operation.PutSkipKeys.Contains(pair.Key, StringComparer.Ordinal))
                {
                    _dataSource.Set(pair.Key, pair.Value);
                }
            }

            ApplyAck(operation, request, draft);
        }

        private void ApplyLookup(MSpecServerOperation operation, RequestView request, ReplyDraft draft)
        {
            draft.CommandCode = operation.DataReplyCommandCode;
            draft.Info = operation.DataReplyInfo;

            // 「地址即键」（lookupKeyPath）与「值即键」（lookupKeyPrefix）是同一个原语的两种键源：
            // 前者按字段路径取值，后者扫请求参数区的前缀。
            if (operation.LookupKeyPath is not null)
            {
                ApplyLookupByPath(operation, request, draft);
                return;
            }

            List<object?>? output = _binary ? [] : null;
            foreach (KeyValuePair<string, string> pair in request.Pairs)
            {
                if (!pair.Key.StartsWith(operation.LookupKeyPrefix, StringComparison.Ordinal))
                {
                    continue;
                }

                // 查询语义：请求参数的**值**是数据键（键=值 形式的查询参数），命中项以数据键为应答键。
                string? value = _dataSource.Get(pair.Value);
                if (value is null)
                {
                    continue;
                }

                if (_binary)
                {
                    AppendBinaryOutput(output!, value);
                    continue;
                }

                AddOrReplace(draft.Data, pair.Value, value);
            }

            if (_binary && output!.Count > 0)
            {
                draft.Output = output;
            }
        }

        /// <summary>
        ///     文本数据源 → 二进制元素序列：按 <c>,</c> 切分（数据源是 <c>string → string</c>，
        ///     而二进制落点是「一组值」，元素个数必须能在语料里表达）。
        /// </summary>
        private static void AppendBinaryOutput(List<object?> output, string value)
        {
            foreach (string item in value.Split(','))
            {
                string trimmed = item.Trim();
                if (trimmed.Length > 0)
                {
                    output.Add(trimmed);
                }
            }
        }

        private void ApplyLookupOrPut(MSpecServerOperation operation, RequestView request, ReplyDraft draft)
        {
            bool isQuery = request.Pairs.Any(pair => pair.Key.StartsWith(operation.LookupKeyPrefix, StringComparison.Ordinal));
            if (isQuery)
            {
                ApplyLookup(operation, request, draft);
                return;
            }

            ApplyPut(operation, request, draft);
        }

        private void ApplyDump(MSpecServerOperation operation, RequestView request, ReplyDraft draft)
        {
            draft.CommandCode = operation.DataReplyCommandCode;
            draft.Info = operation.DataReplyInfo;
            List<object?>? output = _binary ? [] : null;
            List<string> keys = [];
            IReadOnlyDictionary<string, string> all = _dataSource.GetAll();
            foreach (string key in all.Keys)
            {
                keys.Add(key);
            }

            // 二进制落点是**有序**值序列：按数据键排序取，避免并发字典枚举顺序让同一请求产出两帧。
            keys.Sort(StringComparer.Ordinal);
            foreach (string key in keys)
            {
                string value = all[key];
                if (_binary)
                {
                    AppendBinaryOutput(output!, value);
                    continue;
                }

                AddOrReplace(draft.Data, key, value);
            }

            if (_binary && output!.Count > 0)
            {
                draft.Output = output;
            }
        }

        // ============================================================
        // 区间原语／约束原语／宿主扩展点
        // ============================================================

        /// <summary>
        ///     约束原语：通过返回 <c>null</c>，否则返回可点名的违反原因。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         四个原语：数量闭区间（<c>minCount</c>/<c>maxCount</c>）、<c>byteCount</c> 交叉校验
        ///         （<c>elementWidth</c>）、枚举约束（<c>requireEnum</c>）。它们都只**判定**，
        ///         不产帧 —— 产帧由 <see cref="ViolationReply"/> 走声明面的拒绝模板。
        ///     </para>
        ///     <para>
        ///         🔴 数量越界必须在这里拦：让它流到数据源会变成「读回一屏零」或「写穿一片寄存器」，
        ///         而线上看起来是成功应答（静默错值，比异常更难查）。
        ///     </para>
        /// </remarks>
        private string? EvaluateConstraints(
            MSpecServerOperation operation,
            Dictionary<string, object?> tree,
            out string errorKey)
        {
            errorKey = MSpecServerErrorKeys.BadValue;
            MSpecServerRangePlan? plan = operation.Range;
            if (plan is null)
            {
                // 区间几何不存在时，枚举约束仍可能独立存在（FC05 的 value ∈ {0xFF00, 0x0000}）。
                return EvaluateEnumConstraint(operation, tree);
            }

            if (!TryResolveLong(tree, plan.AddressPath!, out long address, out string? addressError))
            {
                errorKey = MSpecServerErrorKeys.BadAddress;
                return "起始地址取不到：" + addressError;
            }

            if (address < 0)
            {
                errorKey = MSpecServerErrorKeys.BadAddress;
                return "起始地址为负（" + address.ToString(CultureInfo.InvariantCulture) + "）。";
            }

            if (!TryResolveLong(tree, plan.QuantityPath!, out long count, out string? countError))
            {
                errorKey = MSpecServerErrorKeys.BadQuantity;
                return "数量取不到：" + countError;
            }

            (int minCount, int maxCount) = ResolveCountBounds(operation, plan);
            if (count < minCount || count > maxCount)
            {
                errorKey = MSpecServerErrorKeys.BadQuantity;
                return "数量 " + count.ToString(CultureInfo.InvariantCulture) + " 超出闭区间 ["
                    + minCount.ToString(CultureInfo.InvariantCulture) + ", "
                    + maxCount.ToString(CultureInfo.InvariantCulture) + "]（路径 '"
                    + plan.QuantityPath!.Text + "'）。";
            }

            if (plan.ByteCountPath is not null)
            {
                if (!TryResolveLong(tree, plan.ByteCountPath, out long declared, out string? byteCountError))
                {
                    errorKey = MSpecServerErrorKeys.BadByteCount;
                    return "字节数取不到：" + byteCountError;
                }

                long expected = plan.Packing == MSpecServerPacking.BitLsb
                    ? (count + 7) / 8
                    : count * plan.ElementWidth;
                if (declared != expected)
                {
                    errorKey = MSpecServerErrorKeys.BadByteCount;
                    return "byteCount " + declared.ToString(CultureInfo.InvariantCulture) + " 与数量 "
                        + count.ToString(CultureInfo.InvariantCulture) + " 推算的 "
                        + expected.ToString(CultureInfo.InvariantCulture) + " 不符（打包 '"
                        + (plan.Packing == MSpecServerPacking.BitLsb ? "bit-lsb" : "byte")
                        + "'、元素宽度 " + plan.ElementWidth.ToString(CultureInfo.InvariantCulture) + "）。";
                }
            }

            errorKey = MSpecServerErrorKeys.BadValue;
            return EvaluateEnumConstraint(operation, tree);
        }

        /// <summary>命令的数量闭区间：声明面的值，或有可选覆盖时取覆盖值（默认两者相同）。</summary>
        private (int Min, int Max) ResolveCountBounds(MSpecServerOperation operation, MSpecServerRangePlan plan) =>
            _rangeCountOverride is not null && _rangeCountOverride(operation.Name) is { } overridden
                ? overridden
                : (plan.MinCount, plan.MaxCount);

        /// <summary>
        ///     对一帧**已解码**的请求树产出声明的拒绝应答（错误码由 profile 错误表的语义键决定）。
        ///     宿主侧的可选请求闸门（例如从站按 unit id 拒答）用它复用同一条组帧路径。
        /// </summary>
        /// <param name="decoded">已解码的请求树。</param>
        /// <param name="errorKey">错误表语义键（如 <c>range-unavailable</c>）。</param>
        /// <param name="reason">可点名的拒绝原因（诊断面）。</param>
        /// <returns>拒绝应答（<c>IsSuccess=false</c>，帧来自错误表）。</returns>
        public MSpecServerResponse RejectDecoded(Dictionary<string, object?> decoded, string errorKey, string reason)
        {
            if (decoded is null)
            {
                throw new ArgumentNullException(nameof(decoded));
            }

            Dictionary<string, string> routeValues = MSpecServerPath.Flatten(decoded);
            return BinaryReject(errorKey, reason, string.Empty, routeValues, decoded);
        }

        /// <summary>枚举约束（<c>requireEnum</c>）：字段值必须落在声明面的允许集里（数值按同一份归一）。</summary>
        private static string? EvaluateEnumConstraint(MSpecServerOperation operation, Dictionary<string, object?> tree)
        {
            if (operation.ConstraintPath is null)
            {
                return null;
            }

            if (!MSpecServerPath.TryResolveValue(tree, operation.ConstraintPath, out object? value, out string? enumError))
            {
                return "枚举约束字段取不到：" + enumError;
            }

            string normalized = MSpecServerDeclaration.NormalizeCommandCode(MSpecServerPath.NormalizeValue(value));
            foreach (string candidate in operation.ConstraintValues)
            {
                if (string.Equals(candidate, normalized, StringComparison.Ordinal))
                {
                    return null;
                }
            }

            return "字段值 '" + normalized + "' 不在 '" + operation.ConstraintText + "' 的允许集里。";
        }

        /// <summary>按路径取整数（取不到 / 非数值都返回 <c>false</c> 并给可点名原因）。</summary>
        private static bool TryResolveLong(
            IReadOnlyDictionary<string, object?> tree,
            MSpecServerPath path,
            out long value,
            out string? error)
        {
            value = 0;
            if (!MSpecServerPath.TryResolveValue(tree, path, out object? raw, out error))
            {
                return false;
            }

            if (raw is null)
            {
                error = "路径 '" + path.Text + "' 解出 null（请求里没有该字段）。";
                return false;
            }

            try
            {
                value = MSpecExpressionEvaluator.ToLong(raw);
                return true;
            }
            catch (Exception exception)
            {
                error = "路径 '" + path.Text + "' 的值不是数值（" + exception.GetType().Name + "）。";
                return false;
            }
        }

        /// <summary>
        ///     约束违反 ⇒ 声明面的拒绝应答（<c>IsSuccess=false</c> + 原因 + 由模板组出的帧）。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         帧的来源按**作用域**二选一（判定表）：命令声明了自己的
        ///         <c>rejectCase</c>/<c>rejectTemplate</c> ⇒ 用它（逐命令覆盖，逐字节不变）；
        ///         否则落到 profile 错误表，按失败语义键取码（<c>bad-quantity</c> / <c>bad-byte-count</c> / …）。
        ///     </para>
        ///     <para>
        ///         两个来源都不存在 ⇒ 只留原因、帧为空。那种 profile 的拒绝路径本来就是「显式拒绝 + 空帧」。
        ///     </para>
        /// </remarks>
        private MSpecServerResponse ViolationReply(
            MSpecServerOperation operation,
            RequestView request,
            Dictionary<string, object?> decoded,
            Dictionary<string, string> routeValues,
            string errorKey,
            string reason,
            bool preferErrorTable = false)
        {
            // 语义键进拒绝文本：排查「哪条规则拒的」不必回看声明面。
            string rejection = "constraint-violated[" + errorKey + "]: " + reason;
            byte[] frame = [];
            try
            {
                // 码值来源（两层关系不变，只把「命令没钉住码值」这一格补齐）：
                //   ① 命令级 reject 计划 **且** 命令钉住了 violationCode ⇒ 逐命令覆盖（原有行为）；
                //   ② 否则码值来自 profile 错误表里**抛出点给的语义键** —— `custom` 原语唯一的
                //      「同一条命令的两类失败码不同」表达能力（例如文件记录：地址不存在 = ILLEGAL_DATA_ADDRESS，
                //      byteCount 不符 = ILLEGAL_DATA_VALUE）。没有它，这类命令的拒绝帧只能写 0 号码。
                //   ③ 两个来源都没有 ⇒ 仍用命令级 reject 计划（帧保留、码值缺省），与迁移前同一形状。
                // 数据源侧失败（抛点给了精确语义键）优先走错误表：逐命令的 violationCode
                // 是为「请求参数约束违反」准备的，拿它回数据源越界会把「地址超限」错报成
                // 「非法数据值」（Modbus: 03 而非规范的 02）。键查不到就回退逐命令码。
                bool keyResolvable = _errorPlan is not null && _errorPlan.Table.ContainsKey(errorKey);
                if (preferErrorTable && keyResolvable)
                {
                    frame = BuildErrorFrame(errorKey, operation, decoded);
                }
                else if (operation.Reject is not null && operation.ViolationCode.Length > 0)
                {
                    frame = BuildRejectFrame(operation, decoded, operation.ViolationCode);
                }
                else if (_errorPlan is not null)
                {
                    frame = BuildErrorFrame(errorKey, operation, decoded);
                }
                else if (operation.Reject is not null)
                {
                    frame = BuildRejectFrame(operation, decoded, operation.ViolationCode);
                }
            }
            catch (Exception exception)
            {
                // 拒绝帧编不出来时**不吞**：原因追加到拒绝文本里，帧留空（调用方看得见两个缺陷）。
                _log?.Invoke("拒绝应答组帧失败（" + exception.GetType().Name + "）：" + exception.Message);
                rejection += "；拒绝应答组帧失败：" + exception.GetType().Name + ": " + exception.Message;
            }

            return BinaryReply(request, string.Empty, rejection, routeValues, decoded, frame);
        }

        /// <summary>
        ///     区间读：地址 + 数量 → 数据源值数组 → 按打包方式折成线上字节 → 模板的 <c>$data</c>。
        /// </summary>
        private void ApplyRangeRead(MSpecServerOperation operation, RequestView request, ReplyDraft draft)
        {
            MSpecServerRangePlan plan = operation.Range
                ?? throw new InvalidOperationException(
                    "命令 '" + operation.Name + "' 声明为 range-read 却没有区间计划（构建期校验应已拦下）。");
            Dictionary<string, object?> tree = RequireTree(request, operation);
            int address = ToInt32(ResolveLong(tree, plan.AddressPath!), plan.AddressPath!);
            int count = ToInt32(ResolveLong(tree, plan.QuantityPath!), plan.QuantityPath!);

            // 声明面数量下界放宽到 0 时（可选覆盖），零数量是正常空数据：不碰数据源，
            // $data 落空 ⇒ 编码出 fc + 00（byte_count = 0）。
            if (count == 0)
            {
                draft.Output = new List<object?>();
                return;
            }

            IMSpecServerRangeDataSource source = RequireRangeSource(operation);
            if (!source.TryReadRange(plan.Space, address, count, out object[] values) || values is null)
            {
                throw new MSpecServerRangeViolationException(
                    "数据源在空间 '" + plan.Space + "' 的地址 " + address.ToString(CultureInfo.InvariantCulture)
                    + " 起没有 " + count.ToString(CultureInfo.InvariantCulture) + " 个元素。");
            }

            if (values.Length != count)
            {
                throw new MSpecServerRangeViolationException(
                    "数据源返回 " + values.Length.ToString(CultureInfo.InvariantCulture) + " 个元素，请求要 "
                    + count.ToString(CultureInfo.InvariantCulture) + " 个（不静默截断、也不静默补零）。");
            }

            draft.Output = PackRangeValues(plan, values);
        }

        /// <summary>
        ///     区间写：请求值区字节 → 按打包方式还原成元素数组 → 写进数据源。
        /// </summary>
        private void ApplyRangeWrite(MSpecServerOperation operation, RequestView request, ReplyDraft draft)
        {
            MSpecServerRangePlan plan = operation.Range
                ?? throw new InvalidOperationException(
                    "命令 '" + operation.Name + "' 声明为 range-write 却没有区间计划（构建期校验应已拦下）。");
            Dictionary<string, object?> tree = RequireTree(request, operation);
            int address = ToInt32(ResolveLong(tree, plan.AddressPath!), plan.AddressPath!);
            int count = ToInt32(ResolveLong(tree, plan.QuantityPath!), plan.QuantityPath!);

            List<object?> wire = ResolveWireValues(tree, plan);
            int expectedBytes = plan.Packing == MSpecServerPacking.BitLsb
                ? (count + 7) / 8
                : count * plan.ElementWidth;
            if (wire.Count < expectedBytes)
            {
                throw new MSpecServerRangeViolationException(
                    "值区只有 " + wire.Count.ToString(CultureInfo.InvariantCulture) + " 个字节，按数量 "
                    + count.ToString(CultureInfo.InvariantCulture) + " 需要 " + expectedBytes.ToString(CultureInfo.InvariantCulture)
                    + " 个。", MSpecServerErrorKeys.BadValue);
            }

            IMSpecServerRangeDataSource source = RequireRangeSource(operation);
            source.WriteRange(plan.Space, address, UnpackRangeValues(plan, wire, count));
            // 写命令没有数据输出：应答是模板里的地址/数量回显（draft.Output 保持 null）。
        }

        /// <summary>
        ///     宿主扩展点（<c>effect='custom'</c>）：登记表里按名字取处理器执行（零反射）。
        /// </summary>
        private void ApplyCustom(MSpecServerOperation operation, RequestView request, ReplyDraft draft)
        {
            if (!_customEffects.TryGetHandler(operation.CustomEffect, out MSpecServerCustomEffectHandler? handler)
                || handler is null)
            {
                // 构造期已拦过：走到这里是接线漂移（例如运行时被反射重建），不猜、不降级。
                throw new InvalidOperationException(
                    "命令 '" + operation.Name + "' 的 custom effect '" + operation.CustomEffect + "' 未登记。");
            }

            IReadOnlyDictionary<string, object?> tree = request.Tree
                ?? new Dictionary<string, object?>(StringComparer.Ordinal);
            draft.Output = handler(operation, tree);
        }

        /// <summary>
        ///     <c>lookup</c> 的「地址即键」形态（<c>lookupKeyPath</c>）：键取自该路径的值。
        /// </summary>
        private void ApplyLookupByPath(MSpecServerOperation operation, RequestView request, ReplyDraft draft)
        {
            draft.CommandCode = operation.DataReplyCommandCode;
            draft.Info = operation.DataReplyInfo;

            Dictionary<string, object?> tree = RequireTree(request, operation);
            if (!MSpecServerPath.TryResolveValue(tree, operation.LookupKeyPath!, out object? keyValue, out string? error))
            {
                throw new InvalidOperationException(
                    "lookupKeyPath '" + operation.LookupKeyPath!.Text + "' 取不到值：" + error);
            }

            string key = MSpecServerPath.NormalizeValue(keyValue) ?? string.Empty;
            if (key.Length == 0)
            {
                return;
            }

            string? value = _dataSource.Get(key);
            if (value is null)
            {
                return;
            }

            if (_binary)
            {
                List<object?> output = [];
                AppendBinaryOutput(output, value);
                if (output.Count > 0)
                {
                    draft.Output = output;
                }

                return;
            }

            AddOrReplace(draft.Data, key, value);
        }

        private static Dictionary<string, object?> RequireTree(RequestView request, MSpecServerOperation operation) =>
            request.Tree ?? throw new InvalidOperationException(
                "命令 '" + operation.Name + "' 需要请求解码树，但当前封套没有树（文本封套只有键值对）。");

        private IMSpecServerRangeDataSource RequireRangeSource(MSpecServerOperation operation) =>
            _rangeSource ?? throw new InvalidOperationException(
                "命令 '" + operation.Name + "' 需要 " + nameof(IMSpecServerRangeDataSource)
                + "，但数据源实现 '" + _dataSource.GetType().Name + "' 没有实现它（构造期闸应已拦下）。");

        private static long ResolveLong(Dictionary<string, object?> tree, MSpecServerPath path) =>
            TryResolveLong(tree, path, out long value, out string? error)
                ? value
                : throw new MSpecServerRangeViolationException("路径 '" + path.Text + "' 取不到数值：" + error);

        private static int ToInt32(long value, MSpecServerPath path)
        {
            if (value < 0 || value > int.MaxValue)
            {
                throw new MSpecServerRangeViolationException(
                    "路径 '" + path.Text + "' 的值 " + value.ToString(CultureInfo.InvariantCulture)
                    + " 超出可寻址范围 [0, " + int.MaxValue.ToString(CultureInfo.InvariantCulture) + "]。");
            }

            return (int)value;
        }

        /// <summary>
        ///     元素数组 → 线上字节（大端/小端由声明面给，LSB-first 位打包）。
        /// </summary>
        /// <remarks>
        ///     🔴 位打包是 <b>LSB-first</b>（Modbus §6.1：首个数据字节的 LSB 是起始线圈），与手写
        ///     handler 的 <c>CoilsToBytes</c> 逐字节一致 —— 这条一致性有独立字节锁（见本卡证据）。
        /// </remarks>
        private static List<object?> PackRangeValues(MSpecServerRangePlan plan, object[] values)
        {
            List<object?> packed = [];
            if (plan.Packing == MSpecServerPacking.BitLsb)
            {
                int byteCount = (values.Length + 7) / 8;
                byte[] bytes = new byte[byteCount];
                for (int i = 0; i < values.Length; i++)
                {
                    if (IsTruthy(values[i]))
                    {
                        bytes[i / 8] |= (byte)(1 << (i % 8));
                    }
                }

                for (int i = 0; i < byteCount; i++)
                {
                    packed.Add((int)bytes[i]);
                }

                return packed;
            }

            foreach (object? value in values)
            {
                long numeric = ToElementLong(value, plan);
                for (int k = 0; k < plan.ElementWidth; k++)
                {
                    int shift = plan.ElementLittleEndian ? 8 * k : 8 * (plan.ElementWidth - 1 - k);
                    packed.Add((int)((numeric >> shift) & 0xFF));
                }
            }

            return packed;
        }

        /// <summary>线上字节 → 元素数组（<see cref="PackRangeValues"/> 的逆运算）。</summary>
        private static object[] UnpackRangeValues(MSpecServerRangePlan plan, List<object?> wire, int count)
        {
            object[] elements = new object[count];
            if (plan.Packing == MSpecServerPacking.BitLsb)
            {
                for (int i = 0; i < count; i++)
                {
                    int value = WireByte(wire, i / 8);
                    elements[i] = (value & (1 << (i % 8))) != 0;
                }

                return elements;
            }

            for (int i = 0; i < count; i++)
            {
                long numeric = 0;
                for (int k = 0; k < plan.ElementWidth; k++)
                {
                    int shift = plan.ElementLittleEndian ? 8 * k : 8 * (plan.ElementWidth - 1 - k);
                    numeric |= (long)WireByte(wire, (i * plan.ElementWidth) + k) << shift;
                }

                elements[i] = numeric;
            }

            return elements;
        }

        private static int WireByte(List<object?> wire, int index)
        {
            if (index < 0 || index >= wire.Count)
            {
                throw new MSpecServerRangeViolationException(
                    "值区越界读第 " + index.ToString(CultureInfo.InvariantCulture) + " 个字节（共 "
                    + wire.Count.ToString(CultureInfo.InvariantCulture) + " 个）。", MSpecServerErrorKeys.BadValue);
            }

            long value = MSpecExpressionEvaluator.ToLong(wire[index]);
            if (value < 0 || value > 0xFF)
            {
                throw new MSpecServerRangeViolationException(
                    "值区第 " + index.ToString(CultureInfo.InvariantCulture) + " 个元素 " + value.ToString(CultureInfo.InvariantCulture)
                    + " 不是字节（值域 [0, 255]）。", MSpecServerErrorKeys.BadValue);
            }

            return (int)value;
        }

        private static long ToElementLong(object? value, MSpecServerRangePlan plan)
        {
            if (value is string)
            {
                throw new MSpecServerRangeViolationException(
                    "数据源在空间 '" + plan.Space + "' 返回了文本元素（元素必须是整数；文本空间请用 lookup/put）。",
                    MSpecServerErrorKeys.BadValue);
            }

            try
            {
                return MSpecExpressionEvaluator.ToLong(value);
            }
            catch (Exception exception)
            {
                throw new MSpecServerRangeViolationException(
                    "数据源在空间 '" + plan.Space + "' 返回的元素不是整数（" + exception.GetType().Name + "）。",
                    MSpecServerErrorKeys.BadValue);
            }
        }

        private static bool IsTruthy(object? value)
        {
            if (value is null)
            {
                return false;
            }

            if (value is bool flag)
            {
                return flag;
            }

            if (value is string)
            {
                throw new MSpecServerRangeViolationException(
                    "数据源返回了文本元素给位空间（元素必须是 bool）。", MSpecServerErrorKeys.BadValue);
            }

            return MSpecExpressionEvaluator.ToLong(value) != 0;
        }

        /// <summary>取请求里的值区字节（<c>[array byte]</c> 解码产物是元素列表，不是 <c>byte[]</c>）。</summary>
        /// <summary>
        ///     取请求里的值区字节（<c>[array byte]</c> 解码产物是元素列表，不是 <c>byte[]</c>）。
        /// </summary>
        /// <remarks>
        ///     声明了 <c>valueCodec</c> 时先做**反向**值变换（线上文本 → 值字节，§2 第四态）：
        ///     非法 hex 由 <see cref="MSpecValueCodecs" /> 抛错，这里转成
        ///     <see cref="MSpecServerErrorKeys.BadValue" /> 交给语料错误表（不静默跳过、不截断）。
        /// </remarks>
        private static List<object?> ResolveWireValues(Dictionary<string, object?> tree, MSpecServerRangePlan plan)
        {
            MSpecServerPath path = plan.ValuePath
                ?? throw new InvalidOperationException("range-write 没有值区路径（构建期校验应已拦下）。");
            if (!MSpecServerPath.TryResolveValue(tree, path, out object? raw, out string? error))
            {
                throw new MSpecServerRangeViolationException("值区路径 '" + path.Text + "' 取不到：" + error);
            }

            if (plan.ValueCodec is MSpecValueCodec codec)
            {
                try
                {
                    return MSpecValueCodecs.DecodeToValues(raw);
                }
                catch (Exception exception) when (exception is MSpecValueCodecException)
                {
                    throw new MSpecServerRangeViolationException(
                        "值区变换 '" + MSpecValueCodecs.Name(codec) + "' 失败：" + exception.Message,
                        MSpecServerErrorKeys.BadValue);
                }
            }

            if (raw is byte[] bytes)
            {
                List<object?> fromArray = [];
                foreach (byte item in bytes)
                {
                    fromArray.Add((int)item);
                }

                return fromArray;
            }

            if (raw is System.Collections.IEnumerable sequence && raw is not string)
            {
                List<object?> items = [];
                foreach (object? item in sequence)
                {
                    items.Add(item);
                }

                return items;
            }

            throw new MSpecServerRangeViolationException(
                "值区路径 '" + path.Text + "' 不是数组（实际 " + (raw is null ? "null" : raw.GetType().Name) + "）。",
                MSpecServerErrorKeys.BadValue);
        }

        /// <summary>
        ///     文本封套的成功应答：段头（QN/ST/CN/PW/MN/Flag）+ 段内 <c>RspCode</c>/<c>RspInfo</c> + 数据项。
        /// </summary>
        private MSpecServerResponse Reply(
            RequestView request,
            string responseCommandCode,
            string responseCode,
            string responseInfo,
            List<KeyValuePair<string, string>> data)
        {
            List<KeyValuePair<string, string>> region = [];
            AddOrReplace(region, _declaration.ResponseCodeKey, responseCode);
            AddOrReplace(region, _declaration.ResponseInfoKey, responseInfo);
            foreach (KeyValuePair<string, string> pair in data)
            {
                AddOrReplace(region, pair.Key, pair.Value);
            }

            return ReplyCore(request, responseCommandCode, region, responseCode);
        }

        /// <summary>
        ///     文本封套的**错误**应答：应答段的内容全部来自错误表 ——
        ///     落点键来自 <c>errorCodePaths</c>，按落点顺序取该语义键的值（<c>$rejectInfo</c> 取拒绝命令的
        ///     <c>rejectInfo</c>）。
        /// </summary>
        /// <remarks>
        ///     🔴 没有错误表就没有拒绝码来源（旧标量已删除）⇒ 这里 fail-loud，绝不「回一帧 RspCode 空白的
        ///     应答」—— 那会被对端当成成功（文本封套的成败位字段就是这么读的）。
        /// </remarks>
        private MSpecServerResponse RejectText(RequestView request, string key, MSpecServerOperation? operation)
        {
            MSpecServerErrorPlan plan = _errorPlan ?? throw new InvalidOperationException(
                "声明面 envelope 'text' 没有错误表（'" + MSpecServerDeclaration.ErrorTableField
                + "'）：拒绝路径无码可回。构建期校验应已拦下。");

            if (!plan.Table.TryGetValue(key, out IReadOnlyList<string>? found))
            {
                throw new InvalidOperationException(
                    "错误表没有语义键 '" + key + "'（构建期触达面校验应已拦下）。已声明："
                    + (plan.Table.Count == 0 ? "（无）" : string.Join(", ", plan.Table.Keys)) + "。");
            }

            IReadOnlyList<string> values = found;

            List<KeyValuePair<string, string>> region = [];
            string code = string.Empty;
            for (int i = 0; i < plan.TextSlots.Count; i++)
            {
                string value = i < values.Count ? ResolveErrorValue(values[i], operation) : string.Empty;
                if (i == 0)
                {
                    code = value;
                }

                AddOrReplace(region, plan.TextSlots[i], value);
            }

            return ReplyCore(request, _declaration.AckResponseCommandCode, region, code);
        }

        /// <summary>文本封套成帧的公共内核：段头 + 给定应答段 ⇒ 帧字节与结果字段。</summary>
        private MSpecServerResponse ReplyCore(
            RequestView request,
            string responseCommandCode,
            List<KeyValuePair<string, string>> region,
            string responseCode)
        {
            List<KeyValuePair<string, string>> head = [];
            string query = request.Query.Length > 0
                ? request.Query
                : DateTime.Now.ToString(_declaration.QueryStampFormat, CultureInfo.InvariantCulture);
            head.Add(new KeyValuePair<string, string>(_declaration.RouteQueryKey, query));
            AppendIfPresent(head, _declaration.RouteSystemKey, request.SystemType);
            AppendIfPresent(head, _declaration.RouteCommandKey, responseCommandCode);
            AppendIfPresent(head, _declaration.RoutePasswordKey, _declaration.ResponsePassword);
            AppendIfPresent(head, _declaration.RouteDeviceKey, request.DeviceId);
            AppendIfPresent(head, _declaration.RouteFlagKey, _declaration.ResponseFlag);

            byte[] frame = BuildTextFrame(head, region);
            return new MSpecServerResponse
            {
                Frame = frame,
                CommandCode = request.CommandCode,
                DeviceId = request.DeviceId,
                SystemType = request.SystemType,
                IsSuccess = string.Equals(responseCode, _declaration.SuccessResponseCode, StringComparison.Ordinal),
                ResponseCode = responseCode
            };
        }

        /// <summary>
        ///     文本封套成帧（段文本 + <c>lengthFormat</c> 长度字段）—— **字节级与之前完全相同**。
        /// </summary>
        /// <remarks>
        ///     与 <see cref="BuildBinaryFrame"/> 分成两条互不引用的路径：文本封套的「长度 = 段字符数」是段协议的
        ///     几何，二进制封套的长度由语料 <c>[implicit]</c>/<c>[const]</c>/<c>[checksum]</c> 自己算
        ///     （明确不做二进制长度写回）。合在一条路径上就必然给二进制帧塞一个不属于它的长度字段。
        /// </remarks>
        private byte[] BuildTextFrame(List<KeyValuePair<string, string>> head, List<KeyValuePair<string, string>> region)
        {
            string segment = BuildSegment(head, region);
            Dictionary<string, object> envelope = new()
            {
                [_declaration.LengthMember] = segment.Length.ToString(_declaration.LengthFormat, CultureInfo.InvariantCulture),
                [_declaration.SegmentMember] = segment
            };
            return EncodeRootFrame(_declaration.ResponseRootType, envelope);
        }

        private string BuildSegment(List<KeyValuePair<string, string>> head, List<KeyValuePair<string, string>> region)
        {
            List<object> headPairs = [];
            foreach (KeyValuePair<string, string> pair in head)
            {
                headPairs.Add(PairValues(pair));
            }

            Dictionary<string, object> values = new()
            {
                [_declaration.RoutePairArray] = headPairs
            };

            if (_declaration.RouteRegionMember.Length > 0)
            {
                // 末对是「以闭合符为排他边界」的那一个；其余是普通对（语料的两个数组口径）。
                List<object> regionPairs = [];
                for (int i = 0; i < region.Count - 1; i++)
                {
                    regionPairs.Add(PairValues(region[i]));
                }

                List<object> regionTail = [];
                if (region.Count > 0)
                {
                    regionTail.Add(PairValues(region[region.Count - 1]));
                }

                values[_declaration.RouteRegionMember] = new Dictionary<string, object>
                {
                    [_declaration.RouteRegionPairs] = regionPairs,
                    [_declaration.RouteRegionTail] = regionTail
                };
            }

            return EncodeRouteText(values);
        }

        // ============================================================
        // 编解码通道：编译式优先、运行期引擎兜底
        // ============================================================

        /// <summary>
        ///     本声明面的编译式 codec（按**请求根类型**解析；未注册 ⇒ <c>null</c>）。
        /// </summary>
        /// <remarks>
        ///     只取一次即缓存。两类根（请求/响应）同属一份语料时必然同一个描述符 —— 描述符里的
        ///     类型级通道覆盖该语料的全部根可达类型；响应根不同语料的家族会在 <c>null</c> 上回落引擎。
        /// </remarks>
        private MSpecCompiledCodecDescriptor? CompiledCodec
        {
            get
            {
                if (_compiledResolved)
                {
                    return _compiled;
                }

                MSpecCompiledCodecDescriptor? resolved = null;
                if (MSpecCompiledCodecs.TryGetCodec(_declaration.RequestRootType, out MSpecCompiledCodecDescriptor descriptor))
                {
                    resolved = descriptor;
                }

                // 🔴 先写值、后发布标志（见 _compiledResolved 的注释）：反序会让并发首解析的
                //    另一条执行栈读到「已解析 + 值为 null」⇒ 误判「未注册」。
                _compiled = resolved;
                _compiledResolved = true;
                return resolved;
            }
        }

        /// <summary>
        ///     解请求/响应根帧 —— 编译式通道单轨；未注册/未覆盖即抛（没有回落通道）。
        /// </summary>
        private Dictionary<string, object?> DecodeRootFrame(byte[] frame)
        {
            return RequireCompiled().Decode(frame, _requestParameters, _staticCallHandler, _rootByteOrder)
                ?? throw CoverageGap("request root", _declaration.RequestRootType);
        }

        /// <summary>
        ///     按**响应根**组帧。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         🔴 <c>descriptor.Encode</c> **绑定在自己的根类型上**（生成代码是
        ///         <c>EncodeRoot{根名}</c>）：用请求根的描述符去编响应，只有当「请求根 == 响应根」时才碰巧正确。
        ///         两根不同时（例如请求 <c>TurckFrame</c> / 响应 <c>TurckReadResponse</c>）产出的是**请求根**
        ///         的帧型 —— 线上表现为「帧头/长度字段对，设备不认」。此前 <c>RequireCompiled()</c> 只按请求根
        ///         解析，就是这条缺陷。
        ///     </para>
        ///     <para>
        ///         三档：① 两根相同 ⇒ 沿用请求根描述符（既有文本家族逐字节不变）；
        ///         ② 两根不同且响应根自己注册过描述符 ⇒ 用响应根的描述符；
        ///         ③ 两根不同但响应根只是同语料里的另一个根（注册键 = 首个根）⇒ 走类型级通道按响应根类型名编码。
        ///         三者都拿不到 ⇒ <see cref="CoverageGap"/>（不猜、不回落）。
        ///     </para>
        /// </remarks>
        private byte[] EncodeRootFrame(string rootType, Dictionary<string, object> envelope)
        {
            if (string.Equals(rootType, _declaration.RequestRootType, StringComparison.Ordinal))
            {
                return RequireCompiled().Encode(envelope, _responseParameters, _staticCallHandler, _rootByteOrder)
                    ?? throw CoverageGap("response root", rootType);
            }

            if (string.Equals(rootType, _declaration.ResponseRootType, StringComparison.Ordinal))
            {
                MSpecCompiledCodecDescriptor? response = ResponseCompiled;
                if (response is not null)
                {
                    return response.Encode(envelope, _responseParameters, _staticCallHandler, _rootByteOrder)
                        ?? throw CoverageGap("response root", rootType);
                }
            }

            return RequireCompiled().EncodeType(rootType, envelope, _responseParameters, _staticCallHandler)
                ?? throw CoverageGap("response root", rootType);
        }

        /// <summary>响应根描述符（按**响应根类型名**解析一次；未注册 ⇒ <c>null</c>）。</summary>
        private MSpecCompiledCodecDescriptor? ResponseCompiled
        {
            get
            {
                if (_responseCompiledResolved)
                {
                    return _responseCompiled;
                }

                MSpecCompiledCodecDescriptor? resolved = null;
                if (MSpecCompiledCodecs.TryGetCodec(_declaration.ResponseRootType, out MSpecCompiledCodecDescriptor descriptor))
                {
                    resolved = descriptor;
                }

                // 先写值、后发布标志（与 _compiledResolved 同一份契约）。
                _responseCompiled = resolved;
                _responseCompiledResolved = true;
                return resolved;
            }
        }

        private static Dictionary<string, object>? CopyParameters(IReadOnlyDictionary<string, object> parameters) =>
            parameters.Count == 0 ? null : new Dictionary<string, object>(parameters, StringComparer.Ordinal);

        /// <summary>
        ///     解数据段文本（声明面的 <c>routeTextType</c>）：走生成代码，
        ///     游标推进量由 <see cref="ParseContext" /> 带回。
        /// </summary>
        private Dictionary<string, object?> DecodeRouteText(ParseContext context)
        {
            return RequireCompiled().DecodeTypeAtContext(_declaration.RouteTextType, context, null, _staticCallHandler)
                ?? throw CoverageGap("text type", _declaration.RouteTextType);
        }

        /// <summary>
        ///     序列化数据段文本（声明面的 <c>routeTextType</c>）：走生成代码；未覆盖即抛。
        /// </summary>
        private string EncodeRouteText(Dictionary<string, object> values)
        {
            byte[]? encoded = RequireCompiled().EncodeType(_declaration.RouteTextType, values, null, _staticCallHandler);
            return Encoding.UTF8.GetString(encoded ?? throw CoverageGap("text type", _declaration.RouteTextType));
        }

        /// <summary>编译式描述 —— 未注册就是接线漂移，直接抛。</summary>
        private MSpecCompiledCodecDescriptor RequireCompiled() =>
            CompiledCodec ?? throw new InvalidOperationException(
                "no compiled codec is registered for request root '" + _declaration.RequestRootType
                + "' (slot 3 terminal state: the runtime engine is gone — the server project must declare "
                + "MSpecCompiledCodec in its csproj).");

        private InvalidOperationException CoverageGap(string channel, string typeName) =>
            new("the compiled codec does not cover the " + channel + " '" + typeName
                + "': this is a corpus/root wiring drift, not something to guess around.");

        private Dictionary<string, object> PairValues(KeyValuePair<string, string> pair)
        {
            return new Dictionary<string, object>
            {
                [_declaration.RouteKeyMember] = pair.Key,
                [_declaration.RouteValueMember] = pair.Value
            };
        }

        private static void AppendIfPresent(List<KeyValuePair<string, string>> pairs, string key, string value)
        {
            if (key.Length > 0 && value.Length > 0)
            {
                pairs.Add(new KeyValuePair<string, string>(key, value));
            }
        }

        private static void AddOrReplace(List<KeyValuePair<string, string>> pairs, string key, string value)
        {
            for (int i = 0; i < pairs.Count; i++)
            {
                if (string.Equals(pairs[i].Key, key, StringComparison.Ordinal))
                {
                    pairs[i] = new KeyValuePair<string, string>(key, value);
                    return;
                }
            }

            pairs.Add(new KeyValuePair<string, string>(key, value));
        }

        private static string ReadMemberText(Dictionary<string, object?> decoded, string member)
        {
            return decoded.TryGetValue(member, out object? value) ? value?.ToString() ?? string.Empty : string.Empty;
        }

        private IEnumerable<KeyValuePair<string, string>> EnumeratePairs(Dictionary<string, object?> source, string member)
        {
            if (!source.TryGetValue(member, out object? raw) || raw is null)
            {
                yield break;
            }

            if (raw is not System.Collections.IEnumerable items || raw is string)
            {
                throw new InvalidOperationException(
                    "声明面的 '" + member + "' 没有解码成数组（实际 " + raw.GetType().Name + "）。");
            }

            foreach (object? item in items)
            {
                if (item is not Dictionary<string, object?> pair)
                {
                    continue;
                }

                string key = pair.TryGetValue(_declaration.RouteKeyMember, out object? k) ? k?.ToString() ?? string.Empty : string.Empty;
                string value = pair.TryGetValue(_declaration.RouteValueMember, out object? v) ? v?.ToString() ?? string.Empty : string.Empty;
                yield return new KeyValuePair<string, string>(key.Trim(), value.Trim());
            }
        }

        /// <summary>解析后的请求视图（内部状态，不外泄）。</summary>
        private sealed class RequestView
        {
            public string Query { get; set; } = "";

            public string SystemType { get; set; } = "";

            public string CommandCode { get; set; } = "";

            public string Password { get; set; } = "";

            public string DeviceId { get; set; } = "";

            /// <summary>请求 Flag（仅记录：应答 Flag 一律取声明面的 <c>responseFlag</c>）。</summary>
            public string Flag { get; set; } = "";

            public string RegionTime { get; set; } = "";

            public List<KeyValuePair<string, string>> Pairs { get; } = [];

            /// <summary>
            ///     请求解码树（二进制封套；文本框套为 <c>null</c>）。区间原语、约束原语与
            ///     <c>lookupKeyPath</c> 都从这里按路径取值 —— 摊平后的 <see cref="Pairs"/> 只有文本，
            ///     装不下值数组/数值宽度。
            /// </summary>
            public Dictionary<string, object?>? Tree { get; set; }
        }

        /// <summary>应答草稿（原语产出，Reply 负责组帧）。</summary>
        private sealed class ReplyDraft
        {
            public string CommandCode { get; set; } = "";

            public string Info { get; set; } = "";

            public List<KeyValuePair<string, string>> Data { get; } = [];

            /// <summary>
            ///     原语输出（仅二进制封套使用）：<c>$data</c> 的取值面。<c>null</c> = 本命令没有数据输出。
            ///     <para>
            ///         形状与落点由语料决定：落点 <c>outputPath</c> 是 <c>[array byte]</c> 这类数组字段时给
            ///         <c>List&lt;object?&gt;</c>（元素文本按十进制解析，<c>MSpecExpressionEvaluator.ToLong</c> 的口径）。
            ///     </para>
            /// </summary>
            public object? Output { get; set; }
        }
    }
}
