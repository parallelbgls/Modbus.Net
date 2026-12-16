using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using Transport.MSpec.Ast;
using Transport.MSpec.Parser;
using Transport.MSpec.Runtime;

namespace Transport.MSpec.Server
{
    /// <summary>
    ///     服务端声明校验失败（构建期 CodeGen 与启动期 <see cref="MSpecServerDeclaration.LoadEmbedded"/>
    ///     共用同一份抛出点）。携带**全部**错误项，不是只报第一条。
    /// </summary>
    public sealed class MSpecServerDeclarationException : Exception
    {
        /// <summary>Creates the exception from the collected validation errors.</summary>
        public MSpecServerDeclarationException(IReadOnlyList<string> errors)
            : base("MSpec 服务端声明校验失败（" + errors.Count.ToString(CultureInfo.InvariantCulture) + " 项）："
                  + Environment.NewLine + string.Join(Environment.NewLine, errors))
        {
            Errors = errors;
        }

        /// <summary>逐条校验错误（不含前缀）。</summary>
        public IReadOnlyList<string> Errors { get; }
    }

    /// <summary>
    ///     服务端原语词表（封闭集）。通用运行时只实现这八种，任何协议专属语义都必须先落到这里，
    ///     否则就是「手写服务语义」——那正是生成式判据要堵的东西。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         🔴 新增词必须同时给出**词表条目**与**运行时处理器**（<c>MSpecServerRuntime._effects</c>）；
    ///         缺任一条都是「声明面能写下、运行时不知道怎么办」的静默形态，所以词表与处理器表在同一份
    ///         构建期校验里对齐（<see cref="MSpecServerDeclaration.Build"/> 不接受词表外的 effect）。
    ///     </para>
    ///     <para>
    ///         <see cref="RangeRead"/> / <see cref="RangeWrite"/> 是「地址 + 数量」形状的唯一表达
    ///         ：<see cref="Lookup"/> 是「值即键」、<see cref="Put"/> 是「逐键写」，两者都装不下
    ///         <c>ushort[]</c> / <c>bool[]</c>，硬套会把寄存器值退化成十进制文本往返。
    ///     </para>
    ///     <para>
    ///         <see cref="Custom"/> 是**显式登记**的宿主扩展点，不是「任意 effect 名」的逃生门：
    ///         声明必须再点名一个已登记的 <c>customEffect</c>，未登记的名字在运行期构造期就抛
    ///         （<see cref="MSpecServerCustomEffects"/>，常量表登记，零反射）。
    ///     </para>
    /// </remarks>
    public enum MSpecServerEffect
    {
        /// <summary>校验通过即应答（RspCode 0 + replyInfo）。</summary>
        Ack,

        /// <summary>把请求参数区写入数据源（跳过 putSkipKeys），随后应答。</summary>
        Put,

        /// <summary>按 lookupKeyPrefix 命中的请求参数的值查数据源，命中项写进应答参数区。</summary>
        Lookup,

        /// <summary>有 lookupKeyPrefix 参数 ⇒ Lookup，否则 ⇒ Put（双向命令）。</summary>
        LookupOrPut,

        /// <summary>把数据源全量写进应答参数区。</summary>
        Dump,

        /// <summary>
        ///     区间读：请求给出「数据空间 + 起始地址 + 数量」，数据源返回该区间的值数组，
        ///     按 <c>elementPacking</c> 折成线上字节后落到应答模板的 <c>$data</c> 项。
        /// </summary>
        RangeRead,

        /// <summary>
        ///     区间写：请求给出「数据空间 + 起始地址 + 数量 + 值区」，值区按 <c>elementPacking</c>
        ///     还原成元素数组后写进数据源，应答仍是声明面的模板（通常是地址/数量回显）。
        /// </summary>
        RangeWrite,

        /// <summary>宿主扩展点（必须再点名一个已登记的 <c>customEffect</c>；登记表是封闭常量表）。</summary>
        Custom
    }

    /// <summary>
    ///     区间原语的元素打包方式（封闭集，新增必须单独立项）。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         两个值恰好覆盖 Modbus 的两类数据空间：寄存器/字节空间按 <c>elementWidth</c> 逐元素展开
    ///         （<see cref="Byte"/>），位空间按 LSB-first 逐位打包（<see cref="BitLsb"/>）。
    ///     </para>
    ///     <para>
    ///         🔴 位序是 <b>LSB-first</b>（Modbus 应用协议 §6.1：「the LSB of the first data byte contains
    ///         the addressed coil」），与手写 handler 的 <c>CoilsToBytes</c> 同一口径。写成 MSB-first 的
    ///         实现能编译、能自洽，只是线上位序反了 —— 所以它必须是**声明面的显式取值**而不是运行时的默认。
    ///     </para>
    /// </remarks>
    public enum MSpecServerPacking
    {
        /// <summary>每个元素占 <c>elementWidth</c> 个字节（字节序由 <c>elementByteOrder</c> 给）。</summary>
        Byte,

        /// <summary>每个元素是一位，按 LSB-first 打包（8 位一字节，尾部按 <c>ceil(count/8)</c> 补齐）。</summary>
        BitLsb
    }

    /// <summary>
    ///     一条 <c>range-read</c> / <c>range-write</c> 命令的**区间计划**：构建期一次解析，
    ///     运行期只做「取值 → 调数据源 → 折/还原字节」，不再解析任何文本。
    /// </summary>
    /// <remarks>
    ///     这里的每个成员都对应声明面一个 <c>[const]</c> 字段；没有「隐含默认行为」——
    ///     缺项在 <see cref="MSpecServerDeclaration.Build"/> 就报错（不靠运行期兜底）。
    /// </remarks>
    public sealed class MSpecServerRangePlan
    {
        /// <summary>数据空间名（数据源侧映射键，例如 <c>holding-register</c>）。</summary>
        public string Space { get; set; } = "";

        /// <summary>起始地址路径（起点 = 请求根）。</summary>
        public MSpecServerPath? AddressPath { get; set; }

        /// <summary>数量路径（起点 = 请求根）。</summary>
        public MSpecServerPath? QuantityPath { get; set; }

        /// <summary>
        ///     值区路径（仅 <c>range-write</c>）：请求里承载线上值字节的数组字段。
        ///     <c>range-read</c> 声明的 <c>valuePath</c> 是错误（读没有输入值区）。
        /// </summary>
        public MSpecServerPath? ValuePath { get; set; }

        /// <summary>
        ///     值区的**值变换**（<c>valueCodec "hexASCII"</c>）：
        ///     线上载荷是文本形态（hexASCII），而打包/还原要的是**值字节**。
        /// </summary>
        /// <remarks>
        ///     方向固定为**反向**（文本 → 字节）：它所在的位置就是「消费线上值」。
        ///     与应答模板的 <c>hexASCII(&lt;base&gt;)</c>（前向）共用 <see cref="MSpecValueCodecs" /> 同一份实现。
        ///     严格解析：非法 hex 由运行期转成 <see cref="MSpecServerErrorKeys.BadValue" /> 拒绝，绝不静默跳过。
        /// </remarks>
        public MSpecValueCodec? ValueCodec { get; set; }

        /// <summary>元素打包方式。</summary>
        public MSpecServerPacking Packing { get; set; }

        /// <summary>
        ///     元素宽度（字节）。<see cref="MSpecServerPacking.Byte"/> 时既用于折/还原，也用于
        ///     <c>byteCount</c> 交叉校验；<see cref="MSpecServerPacking.BitLsb"/> 时必须为 1（一位）。
        /// </summary>
        public int ElementWidth { get; set; } = 1;

        /// <summary>多字节元素是否小端（缺省大端；仅 <see cref="MSpecServerPacking.Byte"/> 且宽度 &gt; 1 时有效）。</summary>
        public bool ElementLittleEndian { get; set; }

        /// <summary>请求里声明字节数的字段路径（可选；给了就做 <c>byteCount</c> 交叉校验）。</summary>
        public MSpecServerPath? ByteCountPath { get; set; }

        /// <summary>数量下界（闭区间）。</summary>
        public int MinCount { get; set; }

        /// <summary>数量上界（闭区间）。</summary>
        public int MaxCount { get; set; }

    }

    /// <summary>
    ///     一条命令的**区间约束**读法（四个约束原语）。
    /// </summary>
    /// <remarks>
    ///     四个原语就是声明面的四个字段，缺一个都表达不了手写 handler 里对应的校验分支：
    ///     <list type="bullet">
    ///         <item><c>minCount</c> / <c>maxCount</c>：数量闭区间（Modbus FC01/02 ≤2000、FC03/04 ≤125、
    ///         FC15 ≤1968、FC16 ≤123）；</item>
    ///         <item><c>elementWidth</c>：<c>byteCount</c> 与「数量 × 元素宽度」的交叉校验
    ///         （手写实现的 <c>declaredByteCount != quantity * 2</c> 那一支）；</item>
    ///         <item><c>requireEnum</c>：某个字段的取值必须落在枚举集里（FC05 的 <c>0xFF00|0x0000</c>）。</item>
    ///     </list>
    ///     约束违反**不是**异常，而是走声明面的拒绝应答（<c>rejectCase</c>/<c>rejectTemplate</c>）。
    /// </remarks>
    public static class MSpecServerRangeConstraints
    {
        /// <summary>数量下界字段名。</summary>
        public const string MinCountField = "minCount";

        /// <summary>数量上界字段名。</summary>
        public const string MaxCountField = "maxCount";

        /// <summary>元素宽度字段名。</summary>
        public const string ElementWidthField = "elementWidth";

        /// <summary>枚举约束字段名。</summary>
        public const string RequireEnumField = "requireEnum";
    }

    /// <summary>
    ///     服务端封套模型（profile 上的 <c>envelope</c> 字段）。缺省 <see cref="Text"/>，文本封套的
    ///     既有语义因此一字不变（不声明 <c>envelope</c> 的声明仍走文本路径）。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         两种模型：<see cref="Text"/> 与 <see cref="Binary"/>。它们的必填集互斥 ——
    ///         <see cref="Text"/> 要求文本段路由的那批字段（段头键 / pair 数组 / 长度与数据段成员），
    ///         <see cref="Binary"/> 要求判别参数与命令判别来源。两套字段同时出现即报错（不许双模式）。
    ///     </para>
    ///     <para>
    ///         值域**二值封闭**：会话不是封套属性 —— 运行时无请求级状态，
    ///         一连接一实例化即得会话隔离，状态字段走 <c>custom</c> 输出 + <c>$data.&lt;成员路径&gt;</c> 回填。
    ///         任何表外值一律构建期报错，不静默回落 <see cref="Text"/>。
    ///     </para>
    /// </remarks>
    public enum MSpecServerEnvelope
    {
        /// <summary>文本封套：数据段是 key=value 文本，路由与应答模板由 pair 数组表达。</summary>
        Text,

        /// <summary>二进制封套：数据段是协议自身的二进制结构，命令身份由字段路径 / case 名表达。</summary>
        Binary
    }

    /// <summary>一条服务端命令声明（语料里一个带 <c>serverOp</c> 属性的类型）。</summary>
    public sealed class MSpecServerOperation
    {
        /// <summary>动作名（<c>serverOp</c> 属性值，仅用于诊断）。</summary>
        public string Name { get; set; } = "";

        /// <summary>请求命令码（<c>requestCn</c> 字段值）。</summary>
        public string CommandCode { get; set; } = "";

        /// <summary>语义原语。</summary>
        public MSpecServerEffect Effect { get; set; }

        /// <summary>成功应答的 RspInfo 文案。</summary>
        public string ReplyInfo { get; set; } = "";

        /// <summary>凭据校验失败应答的 RspInfo 文案。</summary>
        public string RejectInfo { get; set; } = "";

        /// <summary><see cref="MSpecServerEffect.Lookup"/> 系的请求键前缀（例如单字母参数键 <c>P</c>）。</summary>
        public string LookupKeyPrefix { get; set; } = "";

        /// <summary>写数据源时跳过的键（例如 <c>RspCode</c> / <c>RspInfo</c> / <c>DataTime</c>）。</summary>
        public List<string> PutSkipKeys { get; set; } = [];

        /// <summary>数据应答包的命令码（空 ⇒ 与请求命令码相同）。</summary>
        public string DataReplyCommandCode { get; set; } = "";

        /// <summary>数据应答包的 RspInfo 文案。</summary>
        public string DataReplyInfo { get; set; } = "Success";

        /// <summary>
        ///     应答计划（仅二进制封套）。<c>null</c> ⇒ 该命令没有应答模板 —— 文本封套恒为 <c>null</c>
        ///     （文本应答由 <c>dataReplyCn</c> + 段模板表达，属另一套模型）。
        /// </summary>
        public MSpecServerReplyPlan? Reply { get; set; }

        /// <summary>
        ///     拒绝应答计划（仅二进制封套）：约束违反时用它产帧。<c>null</c> ⇒ 拒绝路径不产帧。
        /// </summary>
        public MSpecServerReplyPlan? Reject { get; set; }

        /// <summary>
        ///     区间计划（<see cref="MSpecServerEffect.RangeRead"/> / <see cref="MSpecServerEffect.RangeWrite"/>；
        ///     其它 effect 恒为 <c>null</c>）。
        /// </summary>
        public MSpecServerRangePlan? Range { get; set; }

        /// <summary>
        ///     已登记的宿主扩展点名字（仅 <see cref="MSpecServerEffect.Custom"/>；其它 effect 恒为空串）。
        /// </summary>
        public string CustomEffect { get; set; } = "";

        /// <summary>
        ///     <c>lookup</c> 的取键路径（<c>lookupKeyPath</c>；给了即「地址即键」，与
        ///     <see cref="LookupKeyPrefix"/> 互斥）。
        /// </summary>
        public MSpecServerPath? LookupKeyPath { get; set; }

        /// <summary>
        ///     枚举约束的取值路径（<c>requireEnum "path=v1|v2"</c> 的左半边；可出现在任意二进制命令上）。
        /// </summary>
        public MSpecServerPath? ConstraintPath { get; set; }

        /// <summary>枚举约束的允许值（已按数值归一）。</summary>
        public IReadOnlyList<string> ConstraintValues { get; set; } = [];

        /// <summary>枚举约束原文（诊断用）。</summary>
        public string ConstraintText { get; set; } = "";

        /// <summary>约束违反时落进拒绝应答的值（通常是异常码/错误码的枚举成员名）。</summary>
        public string ViolationCode { get; set; } = "";
    }

    /// <summary>
    ///     错误面的**封闭语义键词表**：声明面的 <c>errorTable</c> 只能用这些键，
    ///     运行时的每个拒绝点也只按这些键查表。新增键必须同时给出词表条目与运行时的触达点。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         键是**失败语义**，不是协议码：同一个键在不同协议上落到不同码值（Modbus 的
    ///         <c>unknown-command</c> = <c>ILLEGAL_FUNCTION</c>、文本封套的 = <c>1</c>）。用键而不是
    ///         直接用码，是为了让「拒绝原因」与「线上码值」分开 —— 前者是运行时可判定的，
    ///         后者是协议方言。
    ///     </para>
    ///     <para>
    ///         🔴 <c>bad-credential</c> / <c>bad-system</c> 只在文本封套上触达（二进制封套没有凭据
    ///         来源，构造期就拒绝期望凭据）；<c>decode-error</c> 在文本封套上可产帧（QN 用当前时刻
    ///         补戳），二进制封套上通常不可产帧（没有请求身份可回显，见 <see cref="MSpecServerRuntime"/>）。
    ///     </para>
    /// </remarks>
    public static class MSpecServerErrorKeys
    {
        /// <summary>命令身份取不到 / 不在命令表内。</summary>
        public const string UnknownCommand = "unknown-command";

        /// <summary>凭据（密码）不符。</summary>
        public const string BadCredential = "bad-credential";

        /// <summary>系统编码不符。</summary>
        public const string BadSystem = "bad-system";

        /// <summary>请求解不出（封套/校验和/结构残缺）。</summary>
        public const string DecodeError = "decode-error";

        /// <summary>起始地址取不到或为负。</summary>
        public const string BadAddress = "bad-address";

        /// <summary>数量取不到或越出闭区间。</summary>
        public const string BadQuantity = "bad-quantity";

        /// <summary>请求声明的字节数与「数量 × 元素宽度」不符。</summary>
        public const string BadByteCount = "bad-byte-count";

        /// <summary>字段值不在允许集里 / 值区字节不够。</summary>
        public const string BadValue = "bad-value";

        /// <summary>数据源没有该区间 / 返回元素个数不符。</summary>
        public const string RangeUnavailable = "range-unavailable";
    }

    /// <summary>
    ///     profile 级的**错误应答计划**：语义键查表 → 码值落到声明面给出的 N 个落点，
    ///     其余固定字段（case / 常量 / 请求回显）来自 <c>errorReplyFields</c>。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         与 <see cref="MSpecServerReplyPlan"/> 的关系：两者共用同一份 <c>path=expr</c> 文法与同一套
    ///         AST 校验器，但**作用域不同** —— 应答计划属于一条命令（有原语输出 <c>$data</c>），
    ///         错误计划属于整个 profile（没有原语，码值来自表）。错误计划因此没有 <c>$data</c>：
    ///         出现即报错，而不是静默忽略。
    ///     </para>
    ///     <para>
    ///         文本封套没有值树：此时 <see cref="TextSlots"/> 是应答数据段的键名，<see cref="Plan"/> 为
    ///         <c>null</c>，每个键的 N 个值按落点顺序写进数据段。
    ///     </para>
    /// </remarks>
    public sealed class MSpecServerErrorPlan
    {
        /// <summary>错误应答根类型名（== <c>errorReplyRoot</c>，缺省 = replyRootType）。</summary>
        public string RootType { get; set; } = "";

        /// <summary>文本封套的应答段键名（按声明顺序；二进制封套为空）。</summary>
        public IReadOnlyList<string> TextSlots { get; set; } = [];

        /// <summary>二进制封套的码值落点路径（按声明顺序；文本封套为空）。</summary>
        public IReadOnlyList<MSpecServerPath> CodePaths { get; set; } = [];

        /// <summary>
        ///     与 <see cref="CodePaths" /> **逐项对齐**的落点形状：<c>true</c> = 文本落点
        ///     （<see cref="MSpecServerPathTarget.IsTextual" />），码值按表里的**原文**写进去；
        ///     <c>false</c> = 数值落点，码值先按十进制 / <c>0x</c> / 布尔归一。
        /// </summary>
        /// <remarks>
        ///     形状在构建期定好（运行期不猜）：这是「同一个码值 <c>"03"</c> 落进
        ///     <c>[simple string 16]</c> 要写 <c>'0' '3'</c>、落进 <c>uint 8</c> 要写 <c>0x03</c>」的唯一判据。
        /// </remarks>
        public IReadOnlyList<bool> CodeTargetIsText { get; set; } = [];

        /// <summary>二进制封套的固定项计划（case 名 + 其余值树项）；文本封套为 <c>null</c>。</summary>
        public MSpecServerReplyPlan? Plan { get; set; }

        /// <summary>
        ///     错误 case 的**选择器**路径（<c>errorReplyCasePath</c>；静态 <c>errorReplyCase</c> 时为 <c>null</c>）。
        /// </summary>
        /// <remarks>
        ///     与 <see cref="CaseSelectorMap"/> 成对出现。<see cref="Plan"/> 里的 <c>CaseName</c> /
        ///     <c>CaseNamePath</c> 此时为空 —— 选中的 case 由运行期按请求值决定
        ///     （每个映射目标都带自己的 case 名落点，见 <see cref="MSpecServerReplyCaseChoice"/>）。
        /// </remarks>
        public MSpecServerPath? CaseSelectorPath { get; set; }

        /// <summary>
        ///     选择器取值（已按 <see cref="MSpecServerDeclaration.NormalizeCommandCode"/> 归一）→ 错误 case。
        /// </summary>
        public IReadOnlyDictionary<string, MSpecServerReplyCaseChoice> CaseSelectorMap { get; set; } =
            new Dictionary<string, MSpecServerReplyCaseChoice>(StringComparer.Ordinal);

        /// <summary>语义键 → 码值序列（按落点顺序；空序列 = 换帧型错误，只换 case 不写码）。</summary>
        public IReadOnlyDictionary<string, IReadOnlyList<string>> Table { get; set; } =
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        /// <summary>本计划是否属于文本封套。</summary>
        public bool IsText { get; set; }
    }

    /// <summary>
    ///     应答模板一项的右值种类（**封闭集**，新增种类必须单独立项）。
    /// </summary>
    /// <remarks>
    ///     只允许「字面量 / <c>@请求路径</c> / <c>$data</c>」三种；
    ///     <c>$data</c> 另有 <c>$data.&lt;成员路径&gt;</c> 形态（见 <see cref="MSpecServerReplyAssignment.EffectDataPath"/>）：
    ///     来源仍是原语输出，只是把落点细化到一个成员 —— 多字段应答（如「状态 + 事件计数」都来自数据源）需要它。
    ///     放开成通用表达式就等于在声明面里长出第二套 DSL —— 那必然与语料的位宽/字节序/implicit 规则分叉
        /// </remarks>
        public enum MSpecServerReplyExpression
    {
        /// <summary>字面量（数值含 <c>0x</c> / <c>true</c>|<c>false</c> / <c>"文本"</c>）。</summary>
        Literal,

        /// <summary>从**请求解码树**回显（<c>@&lt;requestPath&gt;</c>，路径文法与命令身份同一份）。</summary>
        RequestValue,

        /// <summary>原语（effect）的输出值，落点 = <c>outputPath</c>。</summary>
        EffectData
    }

    /// <summary>应答模板的一项：<c>path=expr</c>。</summary>
    public sealed class MSpecServerReplyAssignment
    {
        /// <summary>落点路径（已在构建期走完 <c>replyRootType</c> 的 AST）。</summary>
        public MSpecServerPath Path { get; set; } = null!;

        /// <summary>右值种类。</summary>
        public MSpecServerReplyExpression Expression { get; set; }

        /// <summary>字面量值（<see cref="MSpecServerReplyExpression.Literal"/> 时非 null）。</summary>
        public object? Literal { get; set; }

        /// <summary>回显路径（<see cref="MSpecServerReplyExpression.RequestValue"/> 时非 null）。</summary>
        public MSpecServerPath? RequestPath { get; set; }

        /// <summary>
        ///     <c>$data.&lt;memberPath&gt;</c> 的成员路径（<see cref="MSpecServerReplyExpression.EffectData"/>
        ///     且右值带成员后缀时非 null；裸 <c>$data</c> 为 <c>null</c>）。
        /// </summary>
        /// <remarks>
        ///     一条命令的原语可能产出**多个应答字段**（例如「状态 + 事件计数」两个标量都来自数据源）。
        ///     裸 <c>$data</c> 只能落一个落点，于是右值多出这一种「在同一份原语输出里点成员」的形态 ——
        ///     它仍然是**原语输出**这一个来源（不是新的一类右值），只是把落点细化到成员。
        ///     成员路径**不**走 <c>replyRootType</c> 的 AST 校验（原语输出面由宿主处理器决定，语料看不到它的形状），
        ///     所以运行期取不到成员即 fail-loud（拒绝 + 点名），不做缺省值兜底。
        /// </remarks>
        public MSpecServerPath? EffectDataPath { get; set; }

        /// <summary>
        ///     **第四态**的值变换。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         语义只在 <see cref="MSpecValueCodecs" /> 实现一次（语料只写名字），且名单是**封闭枚举**：
        ///         表外名字在构建期报错，不允许语料自己发明变换。
        ///     </para>
        ///     <para>
        ///         右值的**来源**仍是前三态之一（<see cref="Expression" /> 记的是 base 的种类）——
        ///         变换只是一层包装，不是第五种来源。
        ///     </para>
        /// </remarks>
        public MSpecValueCodec? Codec { get; set; }

        /// <summary>
        ///     值变换的**产出形状**：构建期按落点字段的声明形状定好（文本字段 ⇒ <see cref="MSpecValueCodecOutputKind.Text" />，
        ///     <c>[array byte]</c> ⇒ <see cref="MSpecValueCodecOutputKind.TextBytes" />），运行期不再猜。
        /// </summary>
        public MSpecValueCodecOutputKind CodecOutput { get; set; }

        /// <summary>原文（诊断用：<c>path=expr</c>）。</summary>
        public string Text { get; set; } = "";
    }

    /// <summary>
    ///     错误 case 选择映射的一个目标：case 名 + 该 case 名在应答根上的落点。
    /// </summary>
    /// <remarks>
    ///     落点**逐 case** 记（不在 <see cref="MSpecServerReplyPlan"/> 上共用一个）：嵌套
    ///     <c>typeSwitch</c> 的 case 名落点是分层键，不同 case 的落点可以不同。
    /// </remarks>
    public sealed class MSpecServerReplyCaseChoice
    {
        /// <summary>case 名（语料 <c>typeSwitch</c> 的分支名）。</summary>
        public string CaseName { get; set; } = string.Empty;

        /// <summary>case 名的落点路径（容器路径 + <c>_type</c>）。</summary>
        public MSpecServerPath Path { get; set; } = null!;
    }

    /// <summary>
    ///     一条命令的**应答计划**：根类型 + 应答 case + 模板赋值清单 + <c>$data</c> 落点。
    ///     构建期一次算完，运行期只做「取值 + 写树 + 编码」，不再解析任何文本。
    /// </summary>
    public sealed class MSpecServerReplyPlan
    {
        /// <summary>应答根类型名（缺省 = <c>responseRootType</c>）。</summary>
        public string RootType { get; set; } = "";

        /// <summary>应答 case 名的落点路径（容器路径 + <c>_type</c>；<c>null</c> ⇒ 不写 case 名）。</summary>
        public MSpecServerPath? CaseNamePath { get; set; }

        /// <summary>显式应答 case 名（<see cref="CaseFromRequest"/> 时为 <c>null</c>）。</summary>
        public string? CaseName { get; set; }

        /// <summary>应答 case 是否由请求 case 回显（<c>replyCase "=request"</c>）。</summary>
        public bool CaseFromRequest { get; set; }

        /// <summary>
        ///     <c>=request</c> 的请求 case → 应答 case 配对表（构建期由语料判别值算出，见
        ///     <see cref="BuildCasePairing"/>）。显式 case 时为空。
        /// </summary>
        public IReadOnlyDictionary<string, string> RequestCaseMap { get; set; } =
            new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>原语输出的落点（<c>outputPath</c>，已走 AST）。</summary>
        public MSpecServerPath? OutputPath { get; set; }

        /// <summary>模板赋值清单（按声明顺序求值）。</summary>
        public IReadOnlyList<MSpecServerReplyAssignment> Assignments { get; set; } = [];
    }
}
