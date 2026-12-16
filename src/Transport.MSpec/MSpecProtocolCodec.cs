using System.Buffers;
using System.Collections.Concurrent;
using System.Reflection;
using Transport.MSpec.Ast;
using Transport.MSpec.Compiled;
using Transport.MSpec.Parser;
using Transport.MSpec.Runtime;

namespace Transport.MSpec
{
    /// <summary>
    ///     语料驱动的 codec 基类：按 MSpec 语料与 rootType 编解码（编译式通道）。
    /// </summary>
    public class MSpecProtocolCodec : IProtocolCodec
    {
        private static readonly ConcurrentDictionary<string, MSpecFile> _mspecCache = new();

        private readonly MSpecFile _mspecFile;
        private readonly string _rootTypeName;
        private readonly Func<string, object?[], object?>? _staticCallHandler;
        private readonly Func<string, object?[], bool?>? _staticPredicateHandler;

        /// <summary>
        ///     构造公共参数（根类型名 / 协议名 / 静态回调对）—— 在构造与工厂方法间作为一个整体传递。
        /// </summary>
        private readonly record struct CodecArgs(
            string RootTypeName,
            string ProtocolName,
            Func<string, object?[], object?>? StaticCallHandler,
            Func<string, object?[], bool?>? StaticPredicateHandler);

        /// <summary>
        ///     编译式成帧探针—— 生成代码自注册、按语料类型名取一次并缓存。
        /// </summary>
        private MSpecCompiledFrameProbe? _compiledFrameProbe;

        /// <summary>
        ///     「已解析」发布标志 —— <c>volatile</c>，且**必须在值写入之后**才置位
        ///     （先写值、后置标志：读线程看见标志即一定看见值）。
        /// </summary>
        private volatile bool _compiledFrameProbeResolved;

        /// <summary>
        ///     编译式 codec—— 与 <see cref="MSpecCompiledCodecs" /> 注册表对应，
        ///     首次编解码时取一次。
        /// </summary>
        private MSpecCompiledCodecDescriptor? _compiledCodec;

        /// <summary>「已解析」发布标志（同 <see cref="_compiledFrameProbeResolved" /> 的安全契约）。</summary>
        private volatile bool _compiledCodecResolved;

        /// <summary>Minimum frame size in bytes. Subclasses can override for protocol-specific checks.</summary>
        protected virtual int MinFrameSize => 2;

        /// <summary>
        ///     语料帧长探针类型名 —— 「成帧规则入语料」的唯一 C# 入口。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         设值后 <see cref="GetFrameLength" /> 改走**语料**：解该类型 → 取
        ///         <see cref="CorpusFrameLengthFieldName" /> → 三态映射。协议工程里不再有
        ///         逐协议帧长算术，只剩这一条通道。
        ///     </para>
        ///     <para>
        ///         <c>null</c>（默认）= 本 codec 不走语料通道，继续用声明式钩子
        ///         （<c>FrameLengthOffset</c> 一族，尚未迁移的家族）。
        ///     </para>
        /// </remarks>
        protected virtual string? FrameLengthTypeName => null;

        /// <summary>
        ///     语料帧长探针的**判别参数** —— 长度取决于请求帧时的唯一通道。
        /// </summary>
        /// <remarks>
        ///     编译式通道把参数字典按名注入求值上下文（生成代码的 <c>parameters</c> 形参），
        ///     <c>[virtual]</c> 表达式与 <c>STATIC_CALL</c> 实参都能按名字引用。
        /// </remarks>
        protected virtual Dictionary<string, object>? FrameLengthParameters => null;

        /// <summary>
        ///     语料帧长字段名 —— 语料契约：帧长探针类型一律用 <c>[virtual]</c> 输出本名字段。
        /// </summary>
        public const string CorpusFrameLengthFieldName = "totalFrameLength";

        /// <summary>Offset where frame length field starts (2 bytes big-endian). -1 to disable.</summary>
        protected virtual int FrameLengthOffset => -1;

        /// <summary>
        ///     帧级长度字段的**宽度**（字节）：1 = uint8、2 = uint16（默认）、4 = uint32。
        ///     钩子：此前基类硬编码读 2 字节，uint8 与 uint32 形态的长度字段都只能
        ///     手写 <c>GetFrameLength</c>；宽度钩子让它们回到声明式路径，自动继承全部
        ///     基类保护（门槛/上下界/无符号读/
        ///     「声明长度 &gt; availableBytes 时仍返回声明长度」契约）。
        ///     宽度 4 时读取按 **long** 累加再判上界、最后收窄——先收窄就会决定错误
        ///     （上游教训："Decide in long arithmetic and only then narrow. Casting first
        ///     turned a length near the top of the field into a small or negative int."）。
        /// </summary>
        protected virtual int FrameLengthFieldWidth => 2;

        /// <summary>Adjustment added to declared length (e.g., header size not counted in length field).</summary>
        protected virtual int FrameLengthAdjustment => 0;

        /// <summary>
        ///     最小**整帧**总长（含帧头）。声明长度算出的总长小于此值 → 失步。
        ///     对标上游「4 字节定长头 + 3 = 7」的下限，其注释给出理由：
        ///     *"Anything less names no packet, and since reading it would consume nothing,
        ///     framing on it would repeat for as long as the peer left it there."*
        ///     （声明长度小于头本身 → 消费零字节 → **活锁**：这样的声明长度不可信）
        ///     默认 0 = 不校验。
        /// </summary>
        protected virtual int MinTotalFrameLength => 0;

        /// <summary>
        ///     最大**整帧**总长（含帧头）。超出 → 失步（对齐上游
        ///     <c>ModbusPlcDiscoverer.MODBUS_TCP_MAX_ADU_SIZE = 260</c>：
        ///     *"A declared length past this is not a Modbus response, whatever else it may be."*）。
        ///     注意这是**协议规范上界**，与 <c>ITransport.ReceiveCapacity</c>（传输缓冲容量上界）
        ///     是两道独立防护：前者挡"根本不是本协议的帧"，后者挡"我方缓冲永远装不下"。
        ///     默认 0 = 不校验。
        /// </summary>
        protected virtual int MaxTotalFrameLength => 0;

        /// <summary>
        /// Default wire byte order for this protocol's frames. The engine reads
        /// multi-byte integers in this order unless the mspec declares a
        /// type-level or field-level byteOrder attribute (field-level wins).
        /// null = engine default (big-endian). The value is also part of the engine
        /// cache key: two codecs over the same mspec with different root byte orders
        /// must not share one engine instance — whoever got there first would hand
        /// the other an engine that reads multi-byte integers in the wrong order.
        /// </summary>
        protected virtual ByteOrder? RootByteOrder => null;

        public string ProtocolName { get; }

        public MSpecProtocolCodec(MSpecFile mspecFile, string rootTypeName, string protocolName, Func<string, object?[], object?>? staticCallHandler = null, Func<string, object?[], bool?>? staticPredicateHandler = null)
            : this(mspecFile, new CodecArgs(rootTypeName, protocolName, staticCallHandler, staticPredicateHandler))
        {
        }

        private MSpecProtocolCodec(MSpecFile mspecFile, CodecArgs args)
        {
            _mspecFile = mspecFile;
            _rootTypeName = args.RootTypeName;
            ProtocolName = args.ProtocolName;
            _staticCallHandler = args.StaticCallHandler;
            _staticPredicateHandler = args.StaticPredicateHandler;

            // fail-fast: static AST validation at codec
            // construction — duplicates, missing root, and dangling refs
            // reachable from the root are rejected here instead of surfacing
            // mid-decode via the lazy runtime resolver.
            List<string> validationErrors = MSpecValidator.Validate(mspecFile, args.RootTypeName);
            if (validationErrors.Count > 0)
                throw new MSpecValidationException(args.ProtocolName, args.RootTypeName, validationErrors);

            // 编解码通道只在生成代码里：本类不再持有任何运行期求值引擎。
            // 逐根描述符由 MSpecCompiledCodecs 注册（工程 csproj 的 MSpecCompiledCodec 决定），
            // 首次编解码时按根名取一次并缓存（见 ResolveCompiledCodec）。
        }

        public MSpecProtocolCodec(string mspecFilePath, string rootTypeName, string protocolName, Func<string, object?[], object?>? staticCallHandler = null, Func<string, object?[], bool?>? staticPredicateHandler = null)
            : this(ParseFile(mspecFilePath), new CodecArgs(rootTypeName, protocolName, staticCallHandler, staticPredicateHandler))
        {
        }

        public MSpecProtocolCodec(string mspecContent, string rootTypeName, string protocolName)
            : this(ParseContent(mspecContent), new CodecArgs(rootTypeName, protocolName, null, null))
        {
        }

        public static MSpecProtocolCodec FromEmbeddedResource(string resourceName, string rootTypeName, string protocolName, Assembly? assembly = null, Func<string, object?[], object?>? staticCallHandler = null)
        {
            assembly ??= typeof(MSpecProtocolCodec).Assembly;
            using Stream? stream = assembly.GetManifestResourceStream(resourceName);
            if (stream is null)
            {
                throw new FileNotFoundException($"Embedded resource '{resourceName}' not found in assembly '{assembly.FullName}'");
            }

            using StreamReader reader = new StreamReader(stream);
            string content = reader.ReadToEnd();
            MSpecFile mspecFile = ParseContent(content);
            return new MSpecProtocolCodec(mspecFile, new CodecArgs(rootTypeName, protocolName, staticCallHandler, null));
        }

        /// <summary>
        /// 2+.2 ParseAndMerge — create a codec from multiple embedded resources
        /// merged via <see cref="MSpecParser.ParseAndMerge"/> into a single MSpecFile.
        /// A single-element array behaves exactly like <see cref="FromEmbeddedResource"/>.
        /// </summary>
        public static MSpecProtocolCodec FromEmbeddedResources(string[] resourceNames, string rootTypeName, string protocolName, Assembly? assembly = null, Func<string, object?[], object?>? staticCallHandler = null)
        {
            assembly ??= typeof(MSpecProtocolCodec).Assembly;
            MSpecParser parser = new MSpecParser();
            MSpecFile? merged = null;

            foreach (string resourceName in resourceNames)
            {
                Stream? stream = assembly.GetManifestResourceStream(resourceName);
                if (stream is null)
                {
                    throw new FileNotFoundException($"Embedded resource '{resourceName}' not found in assembly '{assembly.FullName}'");
                }

                using (StreamReader reader = new StreamReader(stream))
                {
                    string content = reader.ReadToEnd();
                    merged = parser.ParseAndMerge(content, merged);
                }
            }

            return new MSpecProtocolCodec(merged!, new CodecArgs(rootTypeName, protocolName, staticCallHandler, null));
        }

        // ============================================================
        // Encode / Decode (virtual hooks for protocol customization)
        // ============================================================

        public virtual byte[] Encode(ProtocolRequest request)
        {
            Dictionary<string, object> parameters = BuildEncodeParameters(request);
            PopulateEncodeParameters(request, parameters);
            Dictionary<string, object> values = BuildEncodeValues(request);
            PopulateEncodeValues(request, values);
            return EncodeCompiled(values, parameters);
        }

        public virtual ProtocolResponse Decode(byte[] data)
        {
            try
            {
                Dictionary<string, object> parameters = BuildDecodeParameters(data);
                Dictionary<string, object?> result = DecodeCompiled(data, parameters);
                return BuildResponse(result, data);
            }
            catch (Exception ex)
            {
                return new ProtocolResponse
                {
                    IsSuccess = false,
                    ErrorCode = 1,
                    Extensions = new Dictionary<string, object>
                    {
                        ["error"] = ex.Message
                    }
                };
            }
        }

        /// <summary>
        ///     Memory 解码入口。物化策略见
        ///     <see cref="CodecMemoryHelper.ToArray" />（整体包裹零拷贝、切片精确复制）。
        ///     生成代码以 <c>byte[]</c> 建 <see cref="ParseContext" />，故物化发生在解码边界；解码全程只读，
        ///     零拷贝路径与既有 <see cref="Decode(byte[])" /> 行为完全一致。
        /// </summary>
        public virtual ProtocolResponse Decode(ReadOnlyMemory<byte> data) =>
            Decode(CodecMemoryHelper.ToArray(data));

        /// <inheritdoc />
        /// <remarks>
        ///     保守默认：沿用 <c>MinFrameSize</c>（最小**完整**帧）。声明式长度字段协议下
        ///     "判定帧长所需字节"通常等于它（长度字段一般不超过 MinFrameSize）；
        ///     需要更小的判定门槛的子类可显式覆写本属性。
        /// </remarks>
        public virtual int MinimumHeaderSize => MinFrameSize;

        // 不覆写 ResyncMagicBytes：本仓声明式协议的帧头没有 magic，重同步一律走
        // IProtocolCodec 的接口默认（null → FrameReader 逐字节丢弃一个后重试）。

        /// <inheritdoc />
        /// <remarks>
        ///     派生规则：声明了语料帧长探针（<see cref="FrameLengthTypeName" />）或声明式长度字段
        ///     （<c>FrameLengthOffset &gt;= 0</c>）→ 有真实定帧能力；两者皆无 → false
        ///     （<c>DeclarativeGetFrameLength</c> 返回 availableBytes 兜底）。
        /// </remarks>
        public virtual bool SupportsLengthDrivenFraming =>
            FrameLengthTypeName is { Length: > 0 } || FrameLengthOffset >= 0;

        /// <inheritdoc />
        /// <remarks>
        ///     语料通道优先（<see cref="FrameLengthTypeName" />）：帧长算术在语料里，C# 侧只有
        ///     三态映射；未声明探针的家族继续走声明式钩子（尚未迁移）。
        /// </remarks>
        public virtual int GetFrameLength(ReadOnlySpan<byte> buffer, int availableBytes) =>
            FrameLengthTypeName is { Length: > 0 } corpusType
                ? CorpusGetFrameLength(corpusType, buffer, availableBytes)
                : DeclarativeGetFrameLength(buffer, availableBytes);

        /// <summary>
        ///     语料帧长通道 —— **唯一允许的 C# 逻辑只有这张三态映射表**。
        /// </summary>
        /// <remarks>
        ///     <para>映射：</para>
        ///     <list type="bullet">
        ///         <item>解出 <c>totalFrameLength &gt; 0</c> → 返回该值（**可以大于 availableBytes**，
        ///             声明长度契约，见 <see cref="FrameFraming" />）。</item>
        ///         <item><see cref="MSpecBufferUnderrunException" /> → <see cref="FrameFraming.NeedMoreData" />
        ///             （判定所需字节还没到齐）。</item>
        ///         <item>**键缺失** → <see cref="FrameFraming.Desynchronized" />。🔴 这一条不能省：
        ///             <c>typeSwitch</c> 无匹配 case 时生成代码**静默跳过、不抛异常**，返回字典里根本没有
        ///             帧长键；拿 0 当帧长会静默切错帧，比抛异常更危险。</item>
        ///         <item>语料判为「不是本协议的帧」（表达式产出 0 —— <c>uint 16</c> 没有负值，
        ///             0 是语料侧唯一可表达的失步哨兵）→ <see cref="FrameFraming.Desynchronized" />。</item>
        ///         <item>其它解析异常（<c>const</c> 不符 / 校验和 / 断言 / 未覆盖类型）→
        ///             <see cref="FrameFraming.Desynchronized" />。</item>
        ///     </list>
        ///     <para>
        ///         缓冲：成帧钩子只有 <see cref="ReadOnlySpan{T}" />（池化缓冲切片，尾巴是脏字节）。
        ///         **快路径**（生成代码的 <c>Probe_</c> 方法）直接在这个 span 上按
        ///         <paramref name="availableBytes" /> 判定 —— 判定范围严格等于有效窗口，
        ///         且这条通道**不产出结果字典、不物化数组**。
        ///     </para>
        ///     <para>
        ///         <b>回落</b>：发射器没给该类型发 <c>Probe_</c> 方法时（未支持的形状）走
        ///         <see cref="CorpusGetFrameLengthFullDecode" /> 的**完整解码**通道，语义与快路径同源。
        ///     </para>
        /// </remarks>
        protected int CorpusGetFrameLength(string typeName, ReadOnlySpan<byte> buffer, int availableBytes)
        {
            // 契约容错：availableBytes 声明的有效字节不得多于缓冲实长。
            if (availableBytes > buffer.Length)
            {
                availableBytes = buffer.Length;
            }

            if (availableBytes <= 0)
            {
                return FrameFraming.NeedMoreData;
            }

            // 编译式探针优先：生成代码返回的已经是三态终值
            // （正值 / NeedMoreData / Desynchronized），故不再经过 ClampCorpusFrameLength
            // —— 那个函数的「非正数一律失步」会把 NeedMoreData 的 -1 吞掉。
            if (ResolveCompiledFrameProbe(typeName) is { } compiledProbe)
            {
                return compiledProbe(buffer, availableBytes, CompiledTerminator, FrameLengthParameters, CompiledProbeStaticCall, RootByteOrder, CompiledTerminatorByte, CompiledTerminatorByteLookahead);
            }

            return CorpusGetFrameLengthFullDecode(typeName, buffer, availableBytes);
        }

        /// <summary>语料帧长的取值契约（两条通道共用）：正值且在 <see cref="int" /> 内才算判出，否则失步。</summary>
        private static int ClampCorpusFrameLength(long length) =>
            length > 0 && length <= int.MaxValue
                ? (int)length
                : FrameFraming.Desynchronized;

        /// <summary>
        ///     语料帧长的**完整解码**通道 —— 探针支持档之外的形状走这里。
        /// </summary>
        /// <remarks>
        ///     走生成代码按语料类型名解码（<see cref="MSpecCompiledCodecDescriptor.DecodeType" />）；
        ///     三态映射与取值契约与快路径同源（<see cref="ClampCorpusFrameLength" />）。
        /// </remarks>
        private int CorpusGetFrameLengthFullDecode(string typeName, ReadOnlySpan<byte> buffer, int availableBytes)
        {
            byte[] scratch = ArrayPool<byte>.Shared.Rent(availableBytes);
            try
            {
                buffer.Slice(0, availableBytes).CopyTo(scratch);

                Dictionary<string, object?>? result;
                try
                {
                    result = RequireCompiledCodec().DecodeType(
                        typeName,
                        new ReadOnlyMemory<byte>(scratch, 0, availableBytes),
                        FrameLengthParameters,
                        _staticCallHandler);
                }
                catch (MSpecBufferUnderrunException)
                {
                    // 必须先于 InvalidOperationException 捕获：Underrun 是它的派生类。
                    return FrameFraming.NeedMoreData;
                }
                catch (InvalidOperationException)
                {
                    // const 不符 / 校验和失配 / 断言失败 / 引擎拒绝解析 —— 都不是本协议的帧。
                    return FrameFraming.Desynchronized;
                }
                catch (NotSupportedException)
                {
                    return FrameFraming.Desynchronized;
                }
                catch (FormatException)
                {
                    return FrameFraming.Desynchronized;
                }

                if (result is null)
                {
                    throw new InvalidOperationException(
                        $"protocol '{ProtocolName}': the compiled channel does not cover framing type '{typeName}'.");
                }

                if (!result.TryGetValue(CorpusFrameLengthFieldName, out object? value) || value is null)
                {
                    return FrameFraming.Desynchronized;
                }

                return ClampCorpusFrameLength(MSpecExpressionEvaluator.ToLong(value));
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(scratch);
            }
        }

        // expand 期桥接方法 CheckFrameToLength / BridgedGetFrameLength 已删除
        // 档1-3 把全部 24 个协议迁到真三态 GetFrameLength 后，
        // 二者在全仓（src/tests/samples）**零调用者** —— RTU 改功能码表、ASCII 改分隔符、
        // 其余形态各改各自定长判定，均不再回调 CheckFrame。删除是纯死代码清理，零行为变更。
        //
        // ⚠️ 保留 FrameLengthToResult（下方）：它**不是**死代码 —— 本类 CheckFrame 委托它
        // （避免同一套映射存在多份实现而漂移），且 ModbusTcpMSpecCodec 显式调用它以断开
        // 继承链递归（ModbusTcp : ModbusRtu : MSpecProtocolCodec，C# 无法跳过一级基类）。
        // 它随删 CheckFrame 时一并处理。

        /// <summary>
        ///     声明式钩子（<c>FrameLengthOffset</c> / <c>FrameLengthFieldWidth</c> /
        ///     <c>FrameLengthAdjustment</c> / <c>Min|MaxTotalFrameLength</c>）驱动的三态成帧。
        /// </summary>
        /// <remarks>
        ///     独立成 <c>protected</c> 方法而非只放在虚方法体里，是因为 C# 无法跳过一级基类：
        ///     <c>ModbusTcpMSpecCodec : ModbusRtuMSpecCodec : MSpecProtocolCodec</c>，
        ///     RTU 一旦覆写 <see cref="GetFrameLength" />（按功能码定长），TCP 就必须能
        ///     直接取回声明式实现，否则会继承到 RTU 的错误逻辑。
        /// </remarks>
        protected int DeclarativeGetFrameLength(ReadOnlySpan<byte> buffer, int availableBytes)
        {
            // 门槛用 MinimumHeaderSize（判定帧长所需字节），**不是** MinFrameSize（最小完整帧）。
            // 二者语义不同：Modbus TCP 读 6 字节 MBAP 头即可定长，但最小完整帧是 7。
            if (availableBytes < MinimumHeaderSize)
                return FrameFraming.NeedMoreData;

            int lenOffset = FrameLengthOffset;
            if (lenOffset < 0)
            {
                // 无长度字段：无法自行定长，把当前可用整体当一帧
                // （与既有 CheckFrame 返回 Complete 的行为一致）。
                return availableBytes;
            }

            // 长度字段宽度可声明（1/2/4 字节），默认 2 = 既有行为。
            int width = FrameLengthFieldWidth;

            // 长度字段本身还没到齐 → 算不出长度
            if (lenOffset + width > availableBytes)
                return FrameFraming.NeedMoreData;

            // long 无符号累加：byte → long 提升后移位，天然无符号；width=4 时
            // int 累加会溢出成负数（上游 long 运算后收窄的教训：
            // "Decide in long arithmetic and only then narrow."）。
            // width=2 时与原实现逐位等价：(b[o]<<8)|b[o+1]。
            // 上游曾因按 signed short 读而栽过：ModbusPlcDiscoverer.aduLength L67-70 注释
            // "a declared length near the top of the field came out negative - and the next
            //  thing done with it was to allocate an array that long."
            long declaredLen = 0;
            for (int i = 0; i < width; i++)
            {
                declaredLen = (declaredLen << 8) | buffer[lenOffset + i];
            }

            long totalLong = (long)FrameLengthAdjustment + declaredLen;

            // 下界：声明长度小于头本身 → 消费零字节 → 活锁（上游定长头下限的理由）
            if (MinTotalFrameLength > 0 && totalLong < MinTotalFrameLength)
                return FrameFraming.Desynchronized;

            // 上界：超出协议规范上界 → 根本不是本协议的帧（上游 MODBUS_TCP_MAX_ADU_SIZE 的理由）
            if (MaxTotalFrameLength > 0 && totalLong > MaxTotalFrameLength)
                return FrameFraming.Desynchronized;

            // width=4 且上界未声明（或极大）时总长可能超出 int 可表示范围 → 判失步。
            // 「声明长度 > availableBytes 仍返回声明长度」契约的前提是值可表示；
            // 超过 int.MaxValue 的长度必然远超任何 ReceiveCapacity，FrameReader 只会
            // 拒收，Desynchronized 是唯一可表达的判定（uint16 路径结构性到不了这里）。
            if (totalLong > int.MaxValue)
                return FrameFraming.Desynchronized;

            int totalLen = (int)totalLong;

            // 注意：**不**在此处与 availableBytes 比较。够不够由接收循环判断，
            // 因为只有拿到声明长度才能做 ReceiveCapacity 上界校验（见 FrameFraming 注释）。
            return totalLen;
        }

        /// <summary>
        ///     把三态帧长映射为布尔 <see cref="FrameCheckResult" />。
        ///     供本类 <see cref="CheckFrame" /> 与需要绕开中间基类覆写的子类共用，
        ///     避免同一套映射存在多份实现而漂移。
        /// </summary>
        protected FrameCheckResult FrameLengthToResult(ReadOnlySpan<byte> buffer, int availableBytes)
        {
            int frameLength = GetFrameLength(buffer, availableBytes);

            return frameLength switch
            {
                FrameFraming.NeedMoreData => FrameCheckResult.Incomplete,
                FrameFraming.Desynchronized => FrameCheckResult.Invalid,
                _ => frameLength <= availableBytes ? FrameCheckResult.Complete : FrameCheckResult.Incomplete
            };
        }

        /// <inheritdoc />
        /// <remarks>
        ///     委托 <see cref="GetFrameLength" />，避免同一套成帧逻辑存在两份实现而漂移。
        ///     与重写前的行为逐分支等价（现有协议中 <c>MinFrameSize</c> 均 ≥
        ///     <c>FrameLengthOffset + 2</c>，故"长度字段未齐"这一分支不会被触发）。
        ///     本方法按契约收口删除。
        /// </remarks>
        public virtual FrameCheckResult CheckFrame(byte[] buffer, int offset, int length) =>
            FrameLengthToResult(
                buffer.AsSpan(offset, Math.Min(length, buffer.Length - offset)), length);

        public MSpecFile GetMSpecFile() => _mspecFile;

        /// <summary>
        ///     语料根类型名（构造期定型）—— protocol 工程之外的读取出口，
        ///     避免在别处再写一份类型名字面量（不制造第二个事实源）。
        /// </summary>
        public string CorpusRootTypeName => _rootTypeName;

        /// <summary>
        ///     编译式通道的 <c>[array … terminated]</c> 终止谓词处理器（span 版，零分配）。
        /// </summary>
        /// <remarks>
        ///     生成代码按 <c>(name, buffer, position, typeStart, args)</c> 调用本处理器。
        ///     <c>null</c>（默认）= 本 codec 的语料里没有 terminated 数组，或该家族尚未编译器化；
        ///     语料有 terminated 数组而本属性为 <c>null</c> 时，生成代码抛
        ///     <see cref="NotSupportedException" /> ⇒ 探针判失步（不静默把整句当数据）。
        /// </remarks>
        protected virtual MSpecCompiledTerminator? CompiledTerminator => null;

        /// <summary>
        ///     编译式通道「单字节终止谓词」的**快路径声明**：名字 → 终止字节（0..255），<c>-1</c> = 无单字节形态。
        /// </summary>
        /// <remarks>
        ///     🔴 声明即断言「谓词 == <c>position 在窗口内且 buffer[position] == 该字节</c>」的逐值等价。
        ///     <c>null</c>（默认）= 本家族不声明快路径，全部走委托通道（行为与无此属性时完全相同）。
        /// </remarks>
        protected virtual MSpecCompiledTerminatorByte? CompiledTerminatorByte => null;

        /// <summary>
        ///     编译式通道「带 1 字节前瞻的单字节终止谓词」的快路径声明：名字 → 终止字节，<c>-1</c> = 无此形态。
        /// </summary>
        /// <remarks>
        ///     给「终止字节落在窗口末字节时必须继续等」的谓词用。与 <see cref="CompiledTerminatorByte" />
        ///     的判据**不同**（那个没有前瞻要求），同一名字只许在其中一个通道里声明。
        /// </remarks>
        protected virtual MSpecCompiledTerminatorByteLookahead? CompiledTerminatorByteLookahead => null;

        /// <summary>
        ///     编译式通道的 <c>STATIC_CALL(…, readBuffer)</c> 处理器（span 版，零分配）——
        ///     供语料 <c>count</c> 表达式出现在**成帧类型**里的家族使用。
        /// </summary>
        /// <remarks>
        ///     🔴 实现必须与家族 <c>STATIC_CALL</c> handler 共用**同一份算术**（同一事实源）。
        ///     <c>null</c>（默认）= 本 codec 的成帧语料里没有 <c>count</c> 型 <c>STATIC_CALL</c>。
        /// </remarks>
        protected virtual MSpecCompiledProbeStaticCall? CompiledProbeStaticCall => null;

        /// <summary>
        ///     编译式 codec 的注册键（<c>null</c> = 用根类型名）。
        /// </summary>
        protected virtual string? CompiledCodecKey => null;

        /// <summary>
        ///     本 codec 根类型的编译式 codec 描述（未注册返回 <c>null</c>）。
        /// </summary>
        /// <remarks>
        ///     给「协议侧要按语料类型名编码子类型」的 <c>STATIC_CALL</c> 处理器用（例如 Modbus 的
        ///     CRC/LRC 需要先把 PDU 序列化成字节）。取一次即缓存。
        /// </remarks>
        protected internal MSpecCompiledCodecDescriptor? CompiledCodec => ResolveCompiledCodec();

        /// <summary>本 codec 的 <c>STATIC_CALL</c> 处理器（家族 codec 的编译式子类型通道共用同一份）。</summary>
        protected internal Func<string, object?[], object?>? StaticCallHandler => _staticCallHandler;

        /// <summary>本 codec 的 codec 级默认字节序（<see cref="RootByteOrder" /> 的读取出口）。</summary>
        protected internal ByteOrder? CompiledRootByteOrder => RootByteOrder;

        /// <summary>本 codec 的终止谓词处理器（<see cref="CompiledTerminator" /> 的读取出口）。</summary>
        protected internal MSpecCompiledTerminator? CompiledTerminatorHandler => CompiledTerminator;

        /// <summary>本 codec 的单字节终止谓词快路径声明（<see cref="CompiledTerminatorByte" /> 的读取出口）。</summary>
        protected internal MSpecCompiledTerminatorByte? CompiledTerminatorByteHandler => CompiledTerminatorByte;

        /// <summary>本 codec 的带 1 字节前瞻终止谓词声明（<see cref="CompiledTerminatorByteLookahead" /> 的读取出口）。</summary>
        protected internal MSpecCompiledTerminatorByteLookahead? CompiledTerminatorByteLookaheadHandler => CompiledTerminatorByteLookahead;

        /// <summary>本 codec 的成帧 <c>STATIC_CALL</c> 处理器（<see cref="CompiledProbeStaticCall" /> 的读取出口）。</summary>
        protected internal MSpecCompiledProbeStaticCall? CompiledProbeStaticCallHandler => CompiledProbeStaticCall;

        /// <summary>
        ///     按语料类型名取编译式成帧探针（取一次即缓存；未注册返回 <c>null</c>）。
        /// </summary>
        private MSpecCompiledFrameProbe? ResolveCompiledFrameProbe(string corpusTypeName)
        {
            if (_compiledFrameProbeResolved)
            {
                return _compiledFrameProbe;
            }

            MSpecCompiledFrameProbe? resolved = null;
            if (MSpecCompiledCodecs.TryGetFrameProbe(corpusTypeName, out MSpecCompiledFrameProbe probe))
            {
                resolved = probe;
            }

            // 🔴 先写值、后发布标志：反序会让并发调用方在两步之间读到「已解析 + 值为 null」。
            _compiledFrameProbe = resolved;
            _compiledFrameProbeResolved = true;
            return resolved;
        }

        /// <summary>
        ///     取本 codec 根类型的编译式 codec（取一次即缓存；未注册返回 <c>null</c>）。
        /// </summary>
        private MSpecCompiledCodecDescriptor? ResolveCompiledCodec()
        {
            if (_compiledCodecResolved)
            {
                return _compiledCodec;
            }

            string key = CompiledCodecKey ?? _rootTypeName;
            MSpecCompiledCodecDescriptor? resolved = null;
            if (MSpecCompiledCodecs.TryGetCodec(key, out MSpecCompiledCodecDescriptor codec))
            {
                resolved = codec;
            }

            // 🔴 先写值、后发布标志（同 ResolveCompiledFrameProbe）：反序会让并发调用方读到「已解析 + 值为 null」。
            _compiledCodec = resolved;
            _compiledCodecResolved = true;
            return resolved;
        }

        /// <summary>
        ///     取本 codec 的编译式描述 —— 未注册直接抛（没有回落通道）。
        /// </summary>
        private MSpecCompiledCodecDescriptor RequireCompiledCodec() =>
            ResolveCompiledCodec() ?? throw new InvalidOperationException(
                $"protocol '{ProtocolName}': no compiled codec is registered for key '"
                + $"{CompiledCodecKey ?? _rootTypeName}' — the project must declare MSpecCompiledCodec in its csproj.");

        /// <summary>
        ///     编码入口 —— 编译式通道。
        /// </summary>
        /// <remarks>
        ///     🔴 没有回落：生成代码未注册（工程没接 <c>MSpecCompiledCodec</c>）或未覆盖该参数组合时直接抛。
        ///     静默降级到第二套语义会把两边的差异藏起来，比失败更难发现。
        /// </remarks>
        protected byte[] EncodeCompiled(Dictionary<string, object> values, Dictionary<string, object>? parameters = null)
        {
            MSpecCompiledCodecDescriptor codec = RequireCompiledCodec();
            return codec.Encode(values, parameters, _staticCallHandler, RootByteOrder)
                ?? throw new InvalidOperationException(
                    $"protocol '{ProtocolName}': the compiled channel does not cover the encode parameter combination "
                    + $"(root '{_rootTypeName}'): this is a corpus/root wiring drift, not something to guess around.");
        }

        /// <summary>
        ///     解码入口 —— 编译式通道；未覆盖即抛（规则同 <see cref="EncodeCompiled" />）。
        /// </summary>
        protected Dictionary<string, object?> DecodeCompiled(ReadOnlyMemory<byte> data, Dictionary<string, object>? parameters = null)
        {
            MSpecCompiledCodecDescriptor codec = RequireCompiledCodec();
            return codec.Decode(data, parameters, _staticCallHandler, RootByteOrder)
                ?? throw new InvalidOperationException(
                    $"protocol '{ProtocolName}': the compiled channel does not cover the decode parameter combination "
                    + $"(root '{_rootTypeName}'): this is a corpus/root wiring drift, not something to guess around.");
        }

        /// <summary>Clear the cached corpus ASTs (useful for testing).</summary>
        public static void ClearCache()
        {
            _mspecCache.Clear();
        }

        // ============================================================
        // Virtual hooks — subclasses override to map ProtocolRequest → mspec
        // ============================================================

        /// <summary>
        /// Populate encoding parameters (discriminator values, context). Override to add protocol-specific params.
        /// </summary>
        protected virtual void PopulateEncodeParameters(ProtocolRequest request, Dictionary<string, object> parameters)
        {
        }

        /// <summary>
        /// Populate encoding values (field values, _type for typeSwitch). Override to map ProtocolRequest fields.
        /// </summary>
        protected virtual void PopulateEncodeValues(ProtocolRequest request, Dictionary<string, object> values)
        {
        }

        /// <summary>
        /// Build decode parameters. Override to set discriminator values needed for typeSwitch matching.
        /// </summary>
        /// <remarks>
        ///     通道语义（与 Encode 侧对称）：<see cref="BuildEncodeParameters"/> 固定
        ///     <c>["response"]=false</c>（请求方向），本钩子是**响应方向**判别参数的注入口 ——
        ///     mspec 判别式构造参数（如 <c>Message(bit response)</c> 的 <c>response</c>）
        ///     参与 typeSwitch 判别值匹配时，解码方向由覆写者按协议方向常量显式注入
        ///     （响应方向 <c>response=true</c>、请求方向 <c>false</c>——与上游生成代码
        ///     在 parse 入口按方向常量传参的同型做法）。
        ///     缺省空字典 = 不注入任何判别参数，既有 codec 行为不变。
        ///     <see cref="Decode(byte[])"/> 消费本钩子；<see cref="Decode(ReadOnlyMemory{byte})"/>
        ///     桥接到 byte[] 路径，同样覆盖。
        /// </remarks>
        protected virtual Dictionary<string, object> BuildDecodeParameters(byte[] data)
        {
            return new Dictionary<string, object>();
        }

        /// <summary>
        /// Build the ProtocolResponse from decoded mspec result. Override for custom data extraction.
        /// </summary>
        protected virtual ProtocolResponse BuildResponse(Dictionary<string, object?> result, byte[] rawData)
        {
            ProtocolResponse response = new ProtocolResponse
            {
                IsSuccess = true,
                Extensions = new Dictionary<string, object>()
            };

            foreach (KeyValuePair<string, object?> kvp in result)
            {
                if (kvp.Value is not null)
                {
                    response.Extensions[kvp.Key] = kvp.Value;
                }
            }

            if (result.TryGetValue("value", out object? dataValue))
            {
                response.Data = dataValue switch
                {
                    byte[] bytes => bytes,
                    List<object?> list => list.Select(item => (byte)MSpecExpressionEvaluator.ToLong(item)).ToArray(),
                    _ => null
                };
            }

            return response;
        }

        // ============================================================
        // Default encode/decode helpers (can be overridden)
        // ============================================================

        protected virtual Dictionary<string, object> BuildEncodeParameters(ProtocolRequest request)
        {
            Dictionary<string, object> parameters = new Dictionary<string, object>
            {
                ["response"] = false,
                ["slaveAddress"] = request.SlaveAddress,
                ["unitIdentifier"] = request.SlaveAddress,
                ["address"] = request.SlaveAddress
            };

            if (request.Extensions is not null)
            {
                foreach (KeyValuePair<string, object> kvp in request.Extensions)
                {
                    parameters[kvp.Key] = kvp.Value;
                }
            }

            return parameters;
        }

        protected virtual Dictionary<string, object> BuildEncodeValues(ProtocolRequest request)
        {
            Dictionary<string, object> values = new Dictionary<string, object>
            {
                ["functionCode"] = request.FunctionCode,
                ["functionFlag"] = request.FunctionCode,
                ["startingAddress"] = request.StartAddress,
                ["quantity"] = request.Quantity
            };

            if (request.WriteData is not null)
            {
                values["value"] = request.WriteData;
                values["recordData"] = request.WriteData;
            }

            if (request.Extensions is not null)
            {
                foreach (KeyValuePair<string, object> kvp in request.Extensions)
                {
                    values[kvp.Key] = kvp.Value;
                }
            }

            return values;
        }

        // ===== Protocol-specific factory methods =====
        //
        // 非本仓语料的 Create* 快捷方式已随语料精简移除：它们嵌入的 mspec 资源不随
        // 本仓发布，每个调用只会抛 FileNotFoundException。
        // Use MSpecProtocolRegistry.CreateCodec(name) for registered protocols,
        // or FromEmbeddedResource / FromFile for custom ones.

        // ============================================================
        // Internal helpers
        // ============================================================

        private static MSpecFile ParseFile(string filePath)
        {
            string content = File.ReadAllText(filePath);
            return ParseContent(content);
        }

        private static MSpecFile ParseContent(string content)
        {
            MSpecParser parser = new MSpecParser();
            return parser.Parse(content);
        }
    }
}
