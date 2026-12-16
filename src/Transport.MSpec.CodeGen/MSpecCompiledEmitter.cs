using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Transport.MSpec.Ast;
using MSpecAttribute = Transport.MSpec.Ast.Attribute;

namespace Transport.MSpec.CodeGen
{
    /// <summary>
    ///     MSpec → C# 编译期生成器（对标 plc4x <c>generate-sources</c>）。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         产出的是**行为**：每个语料类型一个 <c>Dec_</c> / <c>Enc_</c> / <c>Len_</c> 方法，
    ///         逐字段展开成 straight-line C#（读/写/移位/比较），运行期没有解释器、没有字段名查表、
    ///         没有表达式树。
    ///     </para>
    ///     <para>
    ///         **等价性纪律**：每个 FieldDefinition 分支都对应已删除的运行期求值引擎的一个 Decode*/Encode* 方法，
    ///         逐语义镜像（含「simple 字段缺失即不写」「typeSwitch 无匹配 case 静默跳过」「implicit 解码从线上读」
    ///         这类反直觉但已被现网锁定的行为）。遇到语料里出现本发射器不支持的原语 → **抛异常**让生成失败，
    ///         绝不静默降级成运行期解释（卡面明令）。
    ///     </para>
    /// </remarks>
    internal static partial class MSpecCompiledEmitter
    {
        public static MSpecCompiledEmission Emit(MSpecFile file, MSpecCompiledRequest request)
        {
            Emitter emitter = new Emitter(file, request);
            return emitter.Run();
        }

        // 小工具

        private enum Flavor
        {
            Numeric,
            Bool,
            String,
            List,
            Dict,
            Object
        }


        private sealed partial class Emitter
        {
            private const string FrameFramingNeedMoreData = "Transport.FrameFraming.NeedMoreData";
            private const string FrameFramingDesynchronized = "Transport.FrameFraming.Desynchronized";

            /// <summary>数组「末元素」标记名（语料表达式里的标识符，也是形参绑定名）。</summary>
            private const string LastItemName = "_lastItem";

            /// <summary>消费 <c>_lastItem</c> 的类型的生成形参名。</summary>
            private const string LastItemParamName = "p_lastItem";

            /// <summary>
            ///     类型名 → 该类型的表达式是否消费 <c>_lastItem</c>（见 <see cref="TypeNeedsLastItem" />）。
            ///     只给命中的类型加形参，其余类型的生成签名逐字不变。
            /// </summary>
            private readonly Dictionary<string, bool> _lastItemTypes = new(StringComparer.Ordinal);

            private readonly MSpecFile _file;
            private readonly MSpecCompiledRequest _request;
            private readonly Dictionary<string, ComplexTypeDefinition> _types = new(StringComparer.Ordinal);
            private readonly Dictionary<string, EnumDefinition> _enums = new(StringComparer.Ordinal);
            private readonly HashSet<string> _emittedTypes = new(StringComparer.Ordinal);
            private readonly HashSet<string> _emittedEnums = new(StringComparer.Ordinal);

            /// <summary>已登记的「成员名 → 线上常量」枚举方法（去重；见 <see cref="EnumWireLookupCall" />）。</summary>
            private readonly HashSet<string> _emittedEnumWires = new(StringComparer.Ordinal);

            /// <summary>
            ///     字符串基枚举（<c>[enum string N …]</c>）的**解码**方法（去重；见 <see cref="EnumLookupCall" />）。
            /// </summary>
            private readonly HashSet<string> _emittedStringEnums = new(StringComparer.Ordinal);

            /// <summary>
            ///     字符串基枚举的**编码**方法「成员名 → 线上文本」（去重；见 <see cref="EnumWireStrLookupCall" />）。
            /// </summary>
            private readonly HashSet<string> _emittedStringEnumWires = new(StringComparer.Ordinal);

            /// <summary>
            ///     正在求值 <c>STATIC_CALL</c> 实参 —— 与引擎 <c>MSpecExpressionEvaluator._staticCallArgMode</c>
            ///     同一语义：枚举字面量在这里必须保留声明表（<c>"Type.MEMBER"</c>），处理器靠它选表。
            /// </summary>
            private bool _staticCallArgMode;
            private readonly HashSet<string> _emittedArrayBytes = new(StringComparer.Ordinal);
            private readonly List<string> _notes = new();

            /// <summary>
            ///     编码体里**不被任何后随字段引用**的 <c>[virtual]</c> 名（每个编码体一层，见
            ///     <see cref="PushVirtualScope" />）。
            /// </summary>
            /// <remarks>
            ///     virtual 只报值、不占线：没有被后随表达式/判别变量/vstring 长度式消费时，落一个
            ///     <c>object? x = …;</c> 局部量就是死码 —— 初值是 <c>null</c> 字面量时甚至直接 CS0219。
            ///     这里改落 <c>_ = …;</c>：初值表达式照旧**语义求值**（副作用/校验都保留），只是不绑变量。
            /// </remarks>
            private readonly Stack<HashSet<string>> _virtualScopes = new();


            /// <summary>
            ///     当前发射目标。除「案例体先捕获、后回放」这一段（见 <see cref="CaptureCaseBody" />）
            ///     之外永远是 <see cref="Run" /> 建的那个缓冲。
            /// </summary>
            private StringBuilder _sb = new();
            private int _indent;
            private int _localId;
            private readonly List<Dictionary<string, FieldDefinition>> _fieldTypeFrames = new();
            private readonly List<string> _currentTypeFrames = new();

            /// <summary>
            ///     生成期的「当前类型字节序」栈 —— **只用于字段级覆盖判定**（见
            ///     <see cref="FieldByteOrderOverride" />）。栈顶为 <c>null</c> 表示**未知**：
            ///     该类型没有声明 <c>byteOrder</c>，运行期实际序由外层继承、最终由 codec 级默认序
            ///     （<c>MSpecProtocolCodec.RootByteOrder</c>）决定，生成期不可知 ⇒ 字段声明了序就必须
            ///     显式切（切到同序是幂等操作，宁可多切一次也不静默按错的序读）。
            /// </summary>
            private readonly List<string?> _currentByteOrderFrames = new();

            /// <summary>
            ///     编码方向 <c>InjectCaseDiscriminatorLocals</c> 为 <c>[implicit]</c> 判别字段建的那些
            ///     本地变量（按变量名）。它们在「<c>values</c> 缺该键」时初始化为 <c>0</c>/<c>false</c>/<c>""</c>
            ///     —— 那是给**命中 case 后写判别字段**用的，绝不能被 value 层的 case 条件读到：
            ///     否则「没给 packetLength」会被当成 0 ⇒ 误命中 <c>'0'</c>（Null 响应）分支，
            ///     而引擎 <c>SelectTypeSwitchCase → ResolveDiscriminatorFromValues</c> 对缺值返回 null、
            ///     <c>ValuesMatch('0', null)</c> 判不等（逐字节口径分叉）。
            /// </summary>
            private readonly HashSet<string> _injectedImplicitDiscriminatorLocals = new(StringComparer.Ordinal);
            private List<string> _reachable = new();

            /// <summary>
            ///     根类型名 → 生成方法后缀。单根时后缀为空（<c>DecodeRoot</c>/<c>EncodeRoot</c>，
            ///     既有家族零改动）；多根时每根一对 <c>DecodeRoot_&lt;根&gt;</c>/<c>EncodeRoot_&lt;根&gt;</c>。
            /// </summary>
            private readonly Dictionary<string, string> _rootSuffixes = new(StringComparer.Ordinal);

            /// <summary>
            ///     当前 <c>[manual]</c> / terminated 谓词求值用的处理器上下文本地名
            ///     （<c>readBuffer</c> / <c>writeBuffer</c> 标识符解析到它）。
            /// </summary>
            private string? _manualContextVar;

            /// <summary>当前 <c>[manual]</c> 编码方向的字段取值表达式（<c>_value</c> 标识符解析到它）。</summary>
            private string? _manualValueExpr;

            /// <summary>当前所处的 typeSwitch 案例名（<c>_type.encoding</c> 注入与 <c>{caseName}.encoding</c> 用）。</summary>
            private string? _currentCaseName;

            /// <summary>当前正在发射编码方法体（<c>w</c> 在作用域内 ⇒ <c>curPos</c> 可解析到写游标）。</summary>
            private bool _writerInScope;

            /// <summary>
            ///     当前正在发射**成帧探针**方法体：探针没有语料声明的形参，但它收
            ///     <c>FrameLengthParameters</c>（请求关联长度）。未解析标识符在探针里要落到
            ///     「参数字典取值，缺失退化成名字」（引擎 <c>MSpecFrameLengthProbe</c> 同口径），
            ///     绝不能落到解码侧的「名字字符串」分支 —— 请求帧派生的响应长度全靠这条
            ///     （首轮实测整族 42 条测试红）。
            /// </summary>
            private bool _probeMode;

            /// <summary>
            ///     探针通道的 <c>STATIC_CALL(…, readBuffer)</c> 是否放行：只在**计数数组的长度表达式**的
            ///     求值范围内为真。
            /// </summary>
            /// <remarks>
            ///     <para>
            ///         只放行这一处是刻意的：探针的处理器是 span 型（<see cref="Transport.MSpec.Compiled.MSpecCompiledProbeStaticCall" />），
            ///         家族只为「帧长取数」这条通道实现它；其余位置的 <c>STATIC_CALL</c>（校验和 / virtual 里
            ///         回调引擎）在探针里没有等价语义，必须显式判「探针不支持」而不是生成一条会调用错
            ///         处理器的语句。
            ///     </para>
            ///     <para>
            ///         范围外的 <c>STATIC_CALL</c> 一律走 <see cref="Unsupported" />（探针整体回滚 + MSPEC023 记录），
            ///         与改动前「计数数组里出现 STATIC_CALL 就跳过探针」的可见行为一致。
            ///     </para>
            /// </remarks>
            private bool _probeStaticCallScope;

            /// <summary>
            ///     当前探针字段是帧面填充段时：后随字段是否引用它的段字节（<c>&lt;字段名&gt;Bytes</c>）
            ///     或段值本身。探针不物化段字节 ⇒ 被引用即判「探针不支持」，绝不拿猜出来的值算帧长。
            /// </summary>
            private bool _probeSegmentValueReferenced;

            /// <summary>
            ///     当前正在求值一个 <c>[virtual]</c> 字段的表达式。引擎的标识符解析在「字段已声明但没值」时
            ///     退化成**名字字符串**（MergeVariablesWithResult 跳过 null ⇒ 求值器落到 identifier→name 分支），
            ///     例如 <c>[virtual Checksum chksumDecoded 'chksum']</c>（srchk=false 时 chksum 为 null）
            ///     就是这条。virtual 字段只报值、不参与分支，所以这里按引擎口径补名字回退；条件/长度/隐式
            ///     上下文仍按 null 语义 —— 两边各自的既有测试都锁着。
            /// </summary>
            private bool _virtualFieldEvaluation;

            /// <summary>
            ///     当前正在求值一个 <c>[checksum]</c> 字段的表达式时，语料标识符 <c>frame</c> 解析到的
            ///     C# 表达式（<c>null</c> = 不在校验和求值范围内 ⇒ 走既有的名字字符串回退）。
            /// </summary>
            /// <remarks>
            ///     引擎两个方向都给校验和表达式注入 <c>frame</c> / <c>wireBytes</c>
            ///     （引擎 `FramePlane.ApplyPendingChecksums` 编码方向
            ///     <c>LogicalSnapshot()</c>、<c>EvaluateChecksumExpression</c> 解码方向
            ///     「整帧副本、本字段自身占位清零」）。fuji-spb 的
            ///     <c>STATIC_CALL("fujiSpbLength", frame, 5)</c> 正靠这条：长度字段 =
            ///     <c>(整帧字节数 − 5) / 2</c>，语料表达的是帧布局事实，C# 只做算术。
            ///     没有这条注入时标识符会退化成字符串 <c>"frame"</c>（handler 立刻拒绝），
            ///     校验和整类语料在编译式通道上无法求值。
            /// </remarks>
            private string? _frameSnapshotCode;

            /// <summary>
            ///     编码方向 <c>[checksum]</c> 表达式里的 <c>curPos</c> 冻结值（局部变量名；<c>null</c> = 不冻结）。
            /// </summary>
            /// <remarks>
            ///     引擎在**登记**待回填校验和的那一刻快照求值变量表
            ///     （<c>SerializeContext.PendingChecksumWrite.Variables</c>），其中 <c>curPos</c> 是校验和字段
            ///     **自身**在类型内的偏移；回填阶段只覆盖 <c>frame</c> / <c>wireBytes</c>。
            ///     生成代码若让 <c>curPos</c> 解析成 <c>w.PositionInCurrentType</c> 且留在回填 lambda 里求值，
            ///     拿到的是**整帧末尾**（校验和之后的 <c>[const]</c> 帧尾此刻已写完）—— 覆盖区间被算长。
            ///     Cimon 把校验和放在末字段所以看不出来；ShineIn（<c>2A 2F</c> 尾）与
            ///     Vibration（<c>7F AA ED</c> 尾）会把帧尾字节一并异或进去（实测 +0x05 / +0x38）。
            ///     这里在字段位置把偏移冻成局部变量，回填时用它 —— 与引擎逐字节同口径。
            /// </remarks>
            private string? _frozenCurPosLocal;

            /// <summary>同 <see cref="_frameSnapshotCode" />，但对应 <c>wireBytes</c>（线上原样字节，不清零）。</summary>
            private string? _wireBytesCode;

            /// <summary>待发射的逐字段字节序助手（按发现顺序；键去重见 <see cref="ApplyReadByteOrder" />）。</summary>
            private readonly List<ByteOrderHelper> _pendingByteOrderHelpers = new();

            /// <summary>已登记的枚举成员属性方法（去重）。</summary>
            private readonly HashSet<string> _emittedEnumProperties = new(StringComparer.Ordinal);

            /// <summary>待发射的枚举成员属性方法。</summary>
            private readonly List<(string Method, EnumDefinition Enum, int Column)> _pendingEnumProperties = new();

            /// <summary>
            ///     已登记的**列感知**枚举解码方法（<c>EnumCol_&lt;枚举&gt;_&lt;列&gt;</c>，去重）——
            ///     见 <see cref="EnumLookupCall" /> 的 <c>column</c> 形参。
            /// </summary>
            private readonly HashSet<string> _emittedEnumColumnDecoders = new(StringComparer.Ordinal);

            /// <summary>待发射的列感知枚举解码方法（方法名 + 枚举 + 列下标）。</summary>
            private readonly List<(string Method, EnumDefinition Enum, int Column)> _pendingEnumColumnDecoders = new();

            /// <summary>已发射的判别值映射表（方法名去重）。</summary>
            private readonly HashSet<string> _emittedDiscriminators = new(StringComparer.Ordinal);

            /// <summary>待发射的判别值映射表（<c>Disc_&lt;类型&gt;_&lt;字段&gt;</c>）。</summary>
            private readonly List<(string Method, TypeSwitchField TypeSwitch, int Index)> _pendingDiscriminators = new();

            public Emitter(MSpecFile file, MSpecCompiledRequest request)
            {
                _file = file;
                _request = request;
                foreach (ComplexTypeDefinition def in file.Types)
                {
                    _types[def.Name] = def;
                    if (def is EnumDefinition enumDef)
                    {
                        _enums[enumDef.Name] = enumDef;
                    }
                }

                RegisterFlattenedCaseTypes(file);
            }

            /// <summary>
            ///     typeSwitch 案例体注册成**独立可编解码类型** —— 与已删除的运行期求值引擎构造期
            ///     的 case 扁平化逐语义同口径（引擎 L52-127 段）。
            /// </summary>
            /// <remarks>
            ///     <para>
            ///         上游生成器为每个 <c>typeSwitch</c> case 发射一个独立类，名字是
            ///         <c>父类型名 + case 名</c>（例如 <c>FooTag</c> + <c>BarValue</c> →
            ///         <c>FooTagBarValue</c>），语料里用这个**前缀拼写**引用 case 体
            ///         （形如 <c>[simple FooTagBarValue('0', …) x]</c>）。
            ///         运行期引擎把 case 体展平成 <see cref="TypeDefinition" /> 注册进类型表，编译式通道
            ///         缺这一步时会发射 <c>Dec_&lt;扁平名&gt;</c> 调用却无对应方法 ⇒ 全线 CS0103
            ///         （实测上万处，两万余条 CS0103）。
            ///     </para>
            ///     <para>
            ///         逐条照搬引擎的四个判定：① 只对 <see cref="DiscriminatedTypeDefinition" /> 与
            ///         带 <c>typeSwitch</c> 的 <see cref="DataIoDefinition" /> 展开；② 案例体 = 父类型
            ///         **非 typeSwitch 的前导字段**（判别器 + 前导 simple）＋ case 自身字段（上游生成子类的
            ///         <c>getLengthInBits() = super + body</c> 的线上形状）；③ 短名**首注册胜**
            ///         （同一个短名可同时出现在两个父类型下）；
            ///         ④ 前缀名永远指向**本父类型自己**的 case 体（前缀拼写就是消歧引用形）。
            ///     </para>
            ///     <para>
            ///         🔴 不注册成 <see cref="EnumDefinition" /> 之外的新种类：扁平体是普通
            ///         <see cref="TypeDefinition" />，因此走同一套 <c>Dec_/Enc_/Len_</c> 发射面与可达闭包。
            ///     </para>
            /// </remarks>
            /// <summary>
            ///     字段的线上名（<see cref="FieldDefinition" /> 基类不带名字，只有具体子类带）。
            ///     没有名字的构造（typeSwitch / validation / reserved …）返回 <c>null</c>。
            /// </summary>
            private static string? FieldName(FieldDefinition field) => field switch
            {
                SimpleField simple => simple.Name,
                ConstField constant => constant.Name,
                OptionalField optional => optional.Name,
                ArrayField array => array.Name,
                ImplicitField implicitField => implicitField.Name,
                VirtualField virtualField => virtualField.Name,
                ManualField manual => manual.Name,
                ManualArrayField manualArray => manualArray.Name,
                EnumField enumField => enumField.Name,
                DiscriminatorField discriminator => discriminator.Name,
                _ => null
            };

            private void RegisterFlattenedCaseTypes(MSpecFile file)
            {
                foreach (ComplexTypeDefinition type in file.Types)
                {
                    List<TypeSwitchField> switches = new();
                    List<FieldDefinition> typeFields;
                    if (type is DiscriminatedTypeDefinition discriminated)
                    {
                        typeFields = discriminated.Fields;
                        foreach (FieldDefinition field in discriminated.Fields)
                        {
                            if (field is TypeSwitchField typeSwitch)
                            {
                                switches.Add(typeSwitch);
                            }
                        }
                    }
                    else if (type is DataIoDefinition dataIo && dataIo.TypeSwitch is not null)
                    {
                        typeFields = new List<FieldDefinition>();
                        switches.Add(dataIo.TypeSwitch);
                    }
                    else
                    {
                        continue;
                    }

                    List<FieldDefinition> parentLeadingFields = typeFields
                        .Where(f => f is not TypeSwitchField)
                        .ToList();

                    foreach (TypeSwitchField typeSwitch in switches)
                    {
                        foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                        {
                            if (string.IsNullOrEmpty(caseStmt.Name))
                            {
                                continue;
                            }

                            List<FieldDefinition> fields = new List<FieldDefinition>(parentLeadingFields);
                            fields.AddRange(caseStmt.Fields);

                            // ⑤ 扁平体**可传参列表 = 父类型参数表**（+ 非影子、非重名的新 case 参数）。
                            //    上游生成子类的解析签名是
                            //    `staticParse(readBuffer, <前导字段值…>, <父类型参数…>)` —— 实测
                            //    SubTypeName.staticParseParentBuilder
                            //    (readBuffer, header, tagNumberArgument, dataType)；而**字段引用**只写父类型
                            //    那一串：`SubTypeName('0', 'EnumType.MEMBER')`
                            //    = (tagNumberArgument, dataType)。case 参数若只是「父类型前导字段」的同名影子
                            //    （如 `(TagHeader header)`），它就不是可传实参 —— 前导字段会把
                            //    同名变量覆盖掉（引擎里字段值覆盖参数），保留它只会让生成代码里参数局部量把
                            //    字段局部量顶成 CS0136（实测：同一语料的多个子类
                            //    的 case 参数与前导字段都叫 `header`）。
                            //    否则父类型的校验/表达式（`header.actualTagNumber == tagNumberArgument`）
                            //    看不到自己的参数 ⇒ 校验恒假 ⇒ 整个 case 体解不出来。
                            HashSet<string> leadingNames = new(StringComparer.Ordinal);
                            foreach (FieldDefinition leading in parentLeadingFields)
                            {
                                string? leadingName = FieldName(leading);
                                if (!string.IsNullOrEmpty(leadingName))
                                {
                                    leadingNames.Add(leadingName!);
                                }
                            }

                            List<Argument> caseParameters = new();
                            List<Argument>? parentParameters = type switch
                            {
                                DiscriminatedTypeDefinition flattenedParent => flattenedParent.Parameters,
                                DataIoDefinition flattenedDataIo => flattenedDataIo.Parameters,
                                _ => null
                            };
                            if (parentParameters is not null)
                            {
                                caseParameters.AddRange(parentParameters);
                            }

                            foreach (Argument caseParameter in caseStmt.Parameters ?? new List<Argument>())
                            {
                                if (leadingNames.Contains(caseParameter.Name)
                                    || caseParameters.Any(existing => existing.Name == caseParameter.Name))
                                {
                                    _notes.Add(
                                        $"flattened case type '{type.Name}{caseStmt.Name}': dropped case parameter "
                                        + $"'{caseParameter.Name}' (shadowed by a parent field/parameter; upstream "
                                        + "passes the parent's argument list)");
                                    continue;
                                }

                                caseParameters.Add(caseParameter);
                            }

                            TypeDefinition BuildFlattened(string name) => new TypeDefinition
                            {
                                Name = name,
                                Parameters = caseParameters,
                                Fields = fields
                            };

                            // ③ 短名首注册胜（引擎同一判据）。
                            if (!_types.ContainsKey(caseStmt.Name))
                            {
                                _types[caseStmt.Name] = BuildFlattened(caseStmt.Name);
                            }

                            // ④ 前缀名 = 父类型名 + case 名，指向本父类型自己的 case 体；
                            //    同名已存在时按引擎口径 first-wins（不覆盖）。
                            //    ⚠️ 两个别名各自持**独立的 TypeDefinition**、`Name` 分别是短名与前缀名：
                            //    发射器按 `def.Name` 给方法命名，共享一个对象会让 Dec_UnsignedInteger
                            //    同时来自「短名」与「前缀名」两个可达键 ⇒ CS0111 重复定义（实测 78 条）。
                            string prefixedName = type.Name + caseStmt.Name;
                            if (!_types.ContainsKey(prefixedName))
                            {
                                _types[prefixedName] = BuildFlattened(prefixedName);
                            }
                        }
                    }
                }
            }

            public MSpecCompiledEmission Run()
            {
                // ---- 根解析（一个工程可挂多份语料 ⇒ 多根）----
                List<string> rootNames = _request.RootTypeNames.Count > 0
                    ? _request.RootTypeNames
                    : new List<string> { _request.RootTypeName };

                List<ComplexTypeDefinition> roots = new();
                foreach (string rootName in rootNames)
                {
                    if (!_types.TryGetValue(rootName, out ComplexTypeDefinition? root))
                    {
                        throw new NotSupportedException(
                            $"compiled codec root type '{rootName}' is not defined in the corpus");
                    }

                    if (root is EnumDefinition)
                    {
                        throw new NotSupportedException(
                            $"compiled codec root '{rootName}' is an enum; a codec root must be a complex type");
                    }

                    roots.Add(root);
                    if (_request.RootTypeName.Length == 0)
                    {
                        _request.RootTypeName = rootName;
                    }
                }

                bool multipleRoots = roots.Count > 1;

                // 可达类型 = 各根可达类型的**并集**（按发现顺序去重）——
                // 一份 Dec_/Enc_/Len_ 集合服务全部根，其余根的类型子集因此不会缺失。
                //
                // 可达类型 = 各根可达类型的**并集**（按发现顺序去重）——
                // 一份 Dec_/Enc_/Len_ 集合服务全部根，其余根的类型子集因此不会缺失。
                List<string> reachable = new();
                HashSet<string> reachableSeen = new(StringComparer.Ordinal);
                foreach (ComplexTypeDefinition rootDef in roots)
                {
                    foreach (string typeName in ComputeReachable(rootDef.Name))
                    {
                        if (reachableSeen.Add(typeName))
                        {
                            reachable.Add(typeName);
                        }
                    }
                }

                _reachable = reachable;

                // 支撑类（枚举 / ARRAY_SIZE_IN_BYTES 求和器）按需生成 —— 先记需求再统一追加。
                List<string> supportMethods = new();

                Line("// <auto-generated/>");
                Line("// MSpec → C# 编译期生成。生成物不入库：改语料即重新生成。");
                Line("#nullable enable");
                Line("#pragma warning disable CS0618");
                Line("using System;");
                Line("using System.Collections.Generic;");
                Line("using Transport.MSpec.Compiled;");
                Line("using Transport.MSpec.Runtime;");

                Line(string.Empty);
                Line($"namespace {_request.Namespace}");
                Open();
                Line($"internal static class {_request.ClassName}");
                Open();

                foreach (ComplexTypeDefinition rootDef in roots)
                {
                    string suffix = multipleRoots ? "_" + Sanitize(rootDef.Name) : string.Empty;
                    _rootSuffixes[rootDef.Name] = suffix;
                    List<FieldDefinition> rootFields = FieldsOf(rootDef);
                    EmitRootDecode(rootDef, rootFields, suffix);
                    Line(string.Empty);
                    EmitRootEncode(rootDef, rootFields, suffix);
                    Line(string.Empty);
                }

                foreach (string typeName in reachable)
                {
                    ComplexTypeDefinition def = _types[typeName];
                    if (def is EnumDefinition)
                    {
                        continue;
                    }

                    EmitDecodeMethod(def);
                    Line(string.Empty);
                    EmitEncodeMethod(def);
                    Line(string.Empty);
                    EmitLenMethod(def);
                    Line(string.Empty);
                }

                foreach (string enumName in _enums.Keys.OrderBy(n => n, StringComparer.Ordinal))
                {
                    if (_emittedEnums.Contains(enumName))
                    {
                        EmitEnumMethod(_enums[enumName]);
                        Line(string.Empty);
                    }

                    if (_emittedStringEnums.Contains(enumName))
                    {
                        EmitEnumStrMethod(_enums[enumName]);
                        Line(string.Empty);
                    }
                }

                foreach (string arrayBytes in _emittedArrayBytes)
                {
                    EmitArrayBytesMethod(arrayBytes);
                    Line(string.Empty);
                }

                EmitProbeTable();
                Line(string.Empty);
                foreach ((string discMethod, TypeSwitchField discSwitch, int discIndex) in _pendingDiscriminators)
                {
                    EmitDiscriminatorTable(discMethod, discSwitch, discIndex);
                    Line(string.Empty);
                }

                foreach ((string method, EnumDefinition enumDef, int column) in _pendingEnumProperties)
                {
                    EmitEnumPropertyMethod(method, enumDef, column);
                    Line(string.Empty);
                }

                foreach ((string method, EnumDefinition enumDef, int column) in _pendingEnumColumnDecoders)
                {
                    EmitEnumColumnDecoderMethod(method, enumDef, column);
                    Line(string.Empty);
                }

                foreach (ByteOrderHelper helper in _pendingByteOrderHelpers)
                {
                    EmitByteOrderHelper(helper);
                    Line(string.Empty);
                }

                EmitTypeEncoder();
                Line(string.Empty);
                EmitTypeDecoder();
                Line(string.Empty);
                EmitEnumResolver();
                Line(string.Empty);

                // 「成员名 → 线上常量」枚举方法放到最后统一发射：调用点分布在类型方法/探针/判别表里，
                // 全部发射完才收得齐（内联三元已按 CS8078 上限改成逐枚举 switch 方法）。
                foreach (string enumName in _emittedEnumWires.OrderBy(n => n, StringComparer.Ordinal))
                {
                    EmitEnumWireMethod(_enums[enumName]);
                    Line(string.Empty);
                }

                foreach (string enumName in _emittedStringEnumWires.OrderBy(n => n, StringComparer.Ordinal))
                {
                    EmitEnumWireStrMethod(_enums[enumName]);
                    Line(string.Empty);
                }

                EmitDescriptor();

                Close();
                Close();

                return new MSpecCompiledEmission
                {
                    HintName = _request.ClassName + ".g.cs",
                    Code = _sb.ToString(),
                    Notes = _notes
                };
            }

            // 文本介质（jsonWire / htmlWire）整面剔除：本仓不投放这两种词面后端，
            // 也就没有「声明了文本介质的类型被二进制游标误读」这条判据要守。
            // 判据与后端一起删 —— 留一道永不触发的闸会让人误以为通道支持该介质。

            /// <summary>后随字段里是否存在对 <paramref name="name" /> 的引用（保守：认不出的节点 ⇒ 算引用）。</summary>
            private static bool AnyLaterFieldMentions(List<FieldDefinition> fields, int start, string name)
            {
                for (int i = start; i < fields.Count; i++)
                {
                    if (FieldMentionsName(fields[i], name))
                    {
                        return true;
                    }
                }

                return false;
            }

            /// <summary>
            ///     进入一个**编码体**的 virtual 作用域：记下本体内不被任何后随字段引用的
            ///     <c>[virtual]</c> 名，供 <see cref="EmitEncodeField" /> 决定「绑变量」还是「只求值」。
            /// </summary>
            /// <remarks>
            ///     与发射器早先那条 MSPEC023 提示（「死 virtual 的局部量是死码」）同一判据、同一保守口径
            ///     （<see cref="AnyLaterFieldMentions" />：认不出的节点算引用）。区别只在后果：
            ///     现在**不发**那个局部量，所以 CS0219 与死码都不会出现。
            /// </remarks>
            private void PushVirtualScope(List<FieldDefinition> bodyFields)
            {
                HashSet<string> unconsumed = new(StringComparer.Ordinal);
                for (int i = 0; i < bodyFields.Count; i++)
                {
                    if (bodyFields[i] is VirtualField virtualField
                        && !AnyLaterFieldMentions(bodyFields, i + 1, virtualField.Name))
                    {
                        unconsumed.Add(virtualField.Name);
                    }
                }

                _virtualScopes.Push(unconsumed);
            }

            private void PopVirtualScope() => _virtualScopes.Pop();

            /// <summary>该 <c>[virtual]</c> 在当前编码体里是否无人消费（⇒ 只求值、不绑变量）。</summary>
            private bool IsUnconsumedVirtual(string name) =>
                _virtualScopes.Count > 0 && _virtualScopes.Peek().Contains(name);


            /// <summary>
            ///     单个字段是否引用名字 <paramref name="name" />：表达式面 + <b>typeSwitch 判别变量名</b>。
            /// </summary>
            /// <remarks>
            ///     判别变量名不是表达式节点（<c>[typeSwitch bodyKind …]</c> 的 <c>bodyKind</c> 只是一个
            ///     <see cref="VariableLiteral" />），漏了它就会把「被 typeSwitch 判别消费的 virtual」
            ///     误判成死局部 —— <c>opc-manual.mspec</c> 的 <c>ExtensionObject.bodyKind</c> 正是这条。
            /// </remarks>
            private static bool FieldMentionsName(FieldDefinition field, string name)
            {
                if (field is TypeSwitchField typeSwitch)
                {
                    foreach (VariableLiteral literal in typeSwitch.Discriminators)
                    {
                        if (string.Equals(literal.Name, name, StringComparison.Ordinal))
                        {
                            return true;
                        }

                        foreach (string pathPart in literal.Path)
                        {
                            if (string.Equals(pathPart, name, StringComparison.Ordinal))
                            {
                                return true;
                            }
                        }
                    }
                }

                foreach (Expression expression in FieldExpressions(field))
                {
                    if (ProbeExpressionMentions(expression, name))
                    {
                        return true;
                    }
                }

                return false;
            }

            /// <summary>
            ///     字段里出现的**全部**表达式（属性值 / 类型实参 / typeSwitch 判别值与案例体）。
            /// </summary>
            /// <remarks>
            ///     🔴 与 <see cref="ProbeFieldExpressions" /> 的分工：那份服务探针判定（只列探针会读的节点）；
            ///     这份服务「字段被谁消费」的判定。少列一类表达式就是把「其实被引用」误判成「没人用」，
            ///     进而误杀在用家族 —— 因此宁可多列，新增字段种类先落 default 的「无表达式」也不会放松既有判据。
            /// </remarks>
            private static IEnumerable<Expression> FieldExpressions(FieldDefinition field)
            {
                foreach (MSpecAttribute attribute in field.Attributes)
                {
                    if (attribute.Value is not null)
                    {
                        yield return attribute.Value;
                    }
                }

                foreach (TypeReference reference in ReferencedTypes(field))
                {
                    foreach (Expression parameter in reference.Parameters)
                    {
                        yield return parameter;
                    }

                    // 声明宽度的**长度表达式**（`[optional vstring 'stringLength*8' value …]`）不是实参，
                    // 它挂在 <see cref="MSpecDataType.LengthExpression" /> 上 —— 漏了它就把「被 vstring
                    // 宽度消费的 virtual」误判成死局部（opc-manual.mspec 的 PascalString.stringLength）。
                    if (reference.DataType?.LengthExpression is Expression lengthExpression)
                    {
                        yield return lengthExpression;
                    }
                }

                switch (field)
                {
                    case ConstField cf:
                        yield return cf.Expected;
                        break;
                    case ReservedField rf:
                        yield return rf.Expected;
                        break;
                    case ImplicitField imf:
                        yield return imf.SerializeExpression;
                        break;
                    case OptionalField opt when opt.Condition is not null:
                        yield return opt.Condition;
                        break;
                    case ArrayField af:
                        yield return af.LoopExpression;
                        break;
                    case ChecksumField chk:
                        yield return chk.ChecksumExpression;
                        break;
                    case VirtualField vf when vf.ValueExpression is not null:
                        yield return vf.ValueExpression;
                        break;
                    case ValidationField val:
                        yield return val.ValidationExpression;
                        break;
                    case PaddingField pad:
                        yield return pad.PaddingValue;
                        yield return pad.TimesPadding;
                        break;
                    case PeekField peek when peek.Offset is not null:
                        yield return peek.Offset;
                        break;
                    case ManualField manual:
                        yield return manual.ParseExpression;
                        yield return manual.SerializeExpression;
                        yield return manual.LengthExpression;
                        break;
                    case ManualArrayField manualArray:
                        yield return manualArray.LoopExpression;
                        yield return manualArray.ParseExpression;
                        yield return manualArray.SerializeExpression;
                        yield return manualArray.LengthExpression;
                        break;
                    case AssertField assertion:
                        yield return assertion.Condition;
                        break;
                    case TypeSwitchField typeSwitch:
                        foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                        {
                            foreach (Expression discriminator in caseStmt.DiscriminatorValues)
                            {
                                yield return discriminator;
                            }

                            foreach (FieldDefinition caseField in caseStmt.Fields)
                            {
                                foreach (Expression nested in FieldExpressions(caseField))
                                {
                                    yield return nested;
                                }
                            }
                        }

                        break;
                }
            }

            /// <summary>
            ///     该类型的任何字段表达式是否引用 <c>_lastItem</c>（数组「末元素」标记）。
            /// </summary>
            /// <remarks>
            ///     <para>
            ///         上游把 <c>_lastItem</c> 塞在线程局部（<c>ThreadLocalHelper.lastItemThreadLocal</c>），
            ///         数组的「计数」循环在每个元素前置位；语料用它决定末元素是否补 padding
            ///         （例如 padding 字段：
            ///         <c>'(!_lastItem) ? (COUNT(data) % 2) : 0'</c>）。
            ///     </para>
            ///     <para>
            ///         🔴 它必须作为**显式形参**穿过 <c>Dec_/Enc_/Len_</c> 边界：这些方法各自有独立
            ///         <see cref="Scope" />，数组循环在**调用方**作用域里声明的 <c>_lastItem</c> 到不了
            ///         被调方法体内 —— 落不成局部时名字会退化成字符串字面量 <c>"_lastItem"</c>
            ///         （<see cref="ResolveName" /> 的引擎同口径回退），而
            ///         <c>ToBool("_lastItem")</c> 恒为 <c>true</c> ⇒ padding 恒 0 ⇒ 元素错位、
            ///         后续元素按垃圾 <c>transportSize</c> 读出天文数字的 data 长度（实测读穿窗口）。
            ///     </para>
            ///     <para>
            ///         只给**真正引用它**的类型加这个形参：其余类型的生成签名逐字不变（零回归面）。
            ///     </para>
            /// </remarks>
            private bool TypeNeedsLastItem(string? typeName)
            {
                if (typeName is null || !_types.TryGetValue(typeName, out ComplexTypeDefinition? def))
                {
                    return false;
                }

                if (_lastItemTypes.TryGetValue(typeName, out bool cached))
                {
                    return cached;
                }

                bool needs = false;
                foreach (FieldDefinition field in FieldsOf(def))
                {
                    foreach (Expression expression in FieldExpressions(field))
                    {
                        if (ExpressionMentionsName(expression, LastItemName))
                        {
                            needs = true;
                            break;
                        }
                    }

                    if (needs)
                    {
                        break;
                    }
                }

                _lastItemTypes[typeName] = needs;
                return needs;
            }

            /// <summary>表达式是否引用标识符 <paramref name="name" />（保守：认不出的节点按「没引用」）。</summary>
            private static bool ExpressionMentionsName(Expression expression, string name)
            {
                switch (expression)
                {
                    case IdentifierExpression id:
                        return string.Equals(id.Name, name, StringComparison.Ordinal);
                    case ArrayLoopTypeExpression loop:
                        return string.Equals(loop.Value, name, StringComparison.Ordinal);
                    case BinaryExpression bin:
                        return ExpressionMentionsName(bin.Left, name) || ExpressionMentionsName(bin.Right, name);
                    case UnaryExpression un:
                        return ExpressionMentionsName(un.Operand, name);
                    case ConditionalExpression cond:
                        return ExpressionMentionsName(cond.Condition, name)
                            || ExpressionMentionsName(cond.TrueExpression, name)
                            || ExpressionMentionsName(cond.FalseExpression, name);
                    case GroupedExpression grouped:
                        return ExpressionMentionsName(grouped.Inner, name);
                    case StringWrappedExpression wrapped:
                        return ExpressionMentionsName(wrapped.Inner, name);
                    case ArrayIndexExpression index:
                        return ExpressionMentionsName(index.Target, name) || ExpressionMentionsName(index.Index, name);
                    case FieldAccessExpression access:
                        return ExpressionMentionsName(access.Target, name);
                    case FunctionCallExpression call:
                        foreach (Expression argument in call.Arguments)
                        {
                            if (ExpressionMentionsName(argument, name))
                            {
                                return true;
                            }
                        }

                        return false;
                    default:
                        return false;
                }
            }

            /// <summary>
            ///     <c>_lastItem</c> 在**当前作用域**里的 C# 取值；
            ///     作用域里没有（根入口 / length 循环 / terminated 循环）就按上游缺省 <c>false</c>。
            /// </summary>
            private static string LastItemValue(Scope scope) =>
                scope.Lookup(LastItemName)?.Code ?? "false";

            /// <summary>
            ///     根入口与类型分派入口的 <c>_lastItem</c>：取自参数字典（引擎同口径 ——
            ///     <c>InjectLastItem</c> 就是把 <c>_lastItem</c> 塞进 parameters），缺省 <c>false</c>。
            /// </summary>
            private const string LastItemFromParameters =
                "MSpecCompiledOps.GetBool(parameters, \"" + LastItemName + "\")";

            /// <summary>类型引用是否指向语料枚举（<c>[enum …]</c>）；是则取出定义。</summary>
            private bool TryResolveEnum(TypeReference? reference, out EnumDefinition enumDefinition)
            {
                enumDefinition = null!;
                if (reference is null
                    || !reference.IsComplex
                    || reference.ComplexTypeName is not string typeName
                    || !_enums.TryGetValue(typeName, out EnumDefinition? resolved))
                {
                    return false;
                }

                enumDefinition = resolved;
                return true;
            }

            /// <summary>
            ///     数组元素**作为「子类型」**时的语料类型名（<see cref="Sym.TypeName" /> 的取值口径）。
            /// </summary>
            /// <remarks>
            ///     枚举元素恒为 <c>null</c>：元素是枚举**标量**（走 <c>Enum_</c> / <c>EnumWire_</c> 与基类型位宽），
            ///     没有任何 <c>Dec_/Enc_/Len_&lt;枚举&gt;</c> 方法。若把枚举名留在这个位置，
            ///     <c>ARRAY_SIZE_IN_BYTES</c> 会按「复杂元素」去调 <c>Len_&lt;枚举&gt;</c> ⇒ CS0103。
            /// </remarks>
            private string? ArrayElementTypeName(ArrayField af)
            {
                if (!af.Type.IsComplex || TryResolveEnum(af.Type, out _))
                {
                    return null;
                }

                return af.Type.ComplexTypeName;
            }

            // 根入口

            private void EmitRootDecode(ComplexTypeDefinition root, List<FieldDefinition> fields, string suffix)
            {
                List<Argument> parameters = ParametersOf(root);
                Line("/// <summary>根类型解码入口（生成代码）。参数组合不受覆盖时返回 <c>null</c> ⇒ 调用方回落引擎。</summary>");
                Line("/// <param name=\"rootByteOrder\">codec 级默认字节序（<c>MSpecProtocolCodec.RootByteOrder</c>）；语料根类型声明了 <c>byteOrder</c> 时以语料为准，与引擎构造器默认序的优先级一致。</param>");
                Line($"internal static Dictionary<string, object?>? DecodeRoot{suffix}(ReadOnlyMemory<byte> data, Dictionary<string, object>? parameters, Func<string, object?[], object?>? staticCall, Transport.MSpec.Runtime.ByteOrder? rootByteOrder)");
                Open();
                EmitParameterExtraction(parameters, "parameters");
                string guard = BuildSupportGuard(root, parameters);
                if (guard.Length > 0)
                {
                    Line($"if (!({guard}))");
                    Open();
                    Line("return null;");
                    Close();
                    Line(string.Empty);
                }

                Line("MSpecCompiledReader r = new(data);");
                EmitEntryByteOrder("r", root);
                string args = ArgList(parameters, forDecode: true, TypeNeedsLastItem(root.Name), LastItemFromParameters);
                Line($"Dictionary<string, object?> result = Dec_{root.Name}(ref r{args}, staticCall);");
                Line("return result;");
                Close();
            }

            private void EmitRootEncode(ComplexTypeDefinition root, List<FieldDefinition> fields, string suffix)
            {
                List<Argument> parameters = ParametersOf(root);
                Line("/// <summary>根类型编码入口（生成代码）。参数组合不受覆盖时返回 <c>null</c> ⇒ 调用方回落引擎。</summary>");
                Line("/// <param name=\"rootByteOrder\">codec 级默认字节序；语料根类型声明了 <c>byteOrder</c> 时以语料为准。</param>");
                Line($"internal static byte[]? EncodeRoot{suffix}(Dictionary<string, object> values, Dictionary<string, object>? parameters, Func<string, object?[], object?>? staticCall, Transport.MSpec.Runtime.ByteOrder? rootByteOrder)");
                Open();
                EmitParameterExtraction(parameters, "parameters");
                string guard = BuildSupportGuard(root, parameters);
                if (guard.Length > 0)
                {
                    Line($"if (!({guard}))");
                    Open();
                    Line("return null;");
                    Close();
                    Line(string.Empty);
                }

                Line("MSpecCompiledWriter w = new(64);");
                EmitEntryByteOrder("w", root);
                string args = ArgList(parameters, forDecode: false, TypeNeedsLastItem(root.Name), LastItemFromParameters);
                Line($"Enc_{root.Name}(w, values{args});");
                Line("w.ApplyPendingChecksums();");
                Line("return w.ToArray();");
                Close();
            }

            private void EmitParameterExtraction(List<Argument> parameters, string source)
            {
                foreach (Argument arg in parameters)
                {
                    string cs = ParameterCsType(arg.Type);
                    if (cs == "bool")
                    {
                        Line($"bool {ParamName(arg.Name)} = MSpecCompiledOps.GetBool({source}, \"{arg.Name}\");");
                    }
                    else if (cs == "string")
                    {
                        Line($"string {ParamName(arg.Name)} = MSpecCompiledOps.GetString({source}, \"{arg.Name}\");");
                    }
                    else if (cs == "Dictionary<string, object>?")
                    {
                        Line($"Dictionary<string, object>? {ParamName(arg.Name)} = MSpecCompiledOps.GetDict({source} ?? new Dictionary<string, object>(), \"{arg.Name}\");");
                    }
                    else
                    {
                        // 数值型实参：按**形参的 C# 类型**转换（EncodeType 分派通道里形参可能是
                        // byte/ushort/uint —— 直接给 long 会 CS1503）。
                        string raw = $"MSpecCompiledOps.Get({source} ?? new Dictionary<string, object>(), \"{arg.Name}\")";
                        Line($"{cs} {ParamName(arg.Name)} = {CastToParameter(new ExResult(raw, Flavor.Object), arg.Type)};");
                    }
                }

                if (parameters.Count > 0)
                {
                    Line(string.Empty);
                }
            }

            /// <summary>
            ///     覆盖范围守卫：根类型的 typeSwitch 判别器若是**字符串参数**（枚举型判别参数），
            ///     则只覆盖语料声明过的判别值 —— 其它值交给运行期引擎（试点按家族逐步放开）。
            /// </summary>
            private string BuildSupportGuard(ComplexTypeDefinition root, List<Argument> parameters)
            {
                List<string> conditions = new();
                foreach (FieldDefinition field in FieldsOf(root))
                {
                    if (field is not TypeSwitchField typeSwitch)
                    {
                        continue;
                    }

                    for (int i = 0; i < typeSwitch.Discriminators.Count; i++)
                    {
                        string name = typeSwitch.Discriminators[i].Name;
                        Argument? arg = parameters.FirstOrDefault(p => p.Name == name);
                        if (arg is null || ParameterCsType(arg.Type) != "string")
                        {
                            continue;
                        }

                        List<string> values = new();
                        foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                        {
                            if (i >= caseStmt.DiscriminatorValues.Count)
                            {
                                continue;
                            }

                            if (caseStmt.DiscriminatorValues[i] is WildcardExpression)
                            {
                                continue;
                            }

                            ExResult? expected = TryEvalConst(caseStmt.DiscriminatorValues[i]);
                            if (expected is not null && expected.Flavor == Flavor.String)
                            {
                                values.Add(expected.Code);
                            }
                        }

                        if (values.Count > 0)
                        {
                            string local = ParamName(name);
                            conditions.Add(values.Select(v => $"{local} == {v}").Aggregate((a, b) => a + " || " + b));
                        }
                    }
                }

                return conditions.Count == 0 ? string.Empty : conditions.Aggregate((a, b) => a + " || " + b);
            }


            private void EmitDecodeMethod(ComplexTypeDefinition def)
            {
                List<Argument> parameters = ParametersOf(def);
                bool needsLastItem = TypeNeedsLastItem(def.Name);
                string sig = ParameterSignature(parameters, forDecode: true, needsLastItem);
                Line($"private static Dictionary<string, object?> Dec_{def.Name}(ref MSpecCompiledReader r{sig}, Func<string, object?[], object?>? staticCall)");
                Open();
                // 嵌套深度守卫：语料允许类型自引用（类型可嵌套自身），
                // 畸形或异协议字节能让可选字段判定永远成立且零字节推进 ⇒ 生成代码无限自递归 ⇒ 栈溢出杀进程。
                // 上限处抛可捕获的 MSpecNestingLimitException，而不是让栈耗尽。Enter 必须在 try 之外：
                // 它自己抛时不计增量，于是同线程后续帧不被污染（详见 MSpecCompiledOps.EnterTypeDecode）。
                Line($"MSpecCompiledOps.EnterTypeDecode(\"{def.Name}\");");
                Line("try");
                Open();
                Scope scope = new Scope();
                DeclareParameters(scope, parameters, needsLastItem);
                // 解码方向也登记字段类型表：`transportSize.sizeInBits` 这类**枚举成员属性**要靠它把
                // 标识符解析成声明类型（否则退化成字典取成员 → 计数算错 → 数组多吃字节）。
                PushFieldTypes(FieldsOf(def));
                PushByteOrderFrame(def);
                Line("Dictionary<string, object?> d = new();");
                // 类型起点（引擎 PushTypeScope 同口径）：curPos 与 terminated 谓词的 typeStart 相对它。
                string savedStart = Local("ts", def.Name);
                Line($"int {savedStart} = r.CurrentTypeStart;");
                Line("r.SetTypeStart(r.Position);");
                // 类型级 byteOrder（引擎 ApplyByteOrder / getCuratedAttributes 下推的同一事实）：
                // 声明了就切、退出时复位。少了这一步，嵌套类型的 `byteOrder` 只在根那一层生效
                // （UMAS `UmasPDUItem` LITTLE_ENDIAN 被按根 BIG_ENDIAN 读 ⇒ 250 读成 64000 的静默错解）。
                string? typeOrder = EmitByteOrderEnter("r", def);
                EmitDecodeBody(def, scope, "d");
                EmitByteOrderExit("r", typeOrder);
                Line($"r.SetTypeStart({savedStart});");
                _currentByteOrderFrames.RemoveAt(_currentByteOrderFrames.Count - 1);
                _fieldTypeFrames.RemoveAt(_fieldTypeFrames.Count - 1);
                Line("return d;");
                Close();
                Line("finally");
                Open();
                Line("MSpecCompiledOps.ExitTypeDecode();");
                Close();
                Close();
            }

            private void EmitDecodeBody(ComplexTypeDefinition def, Scope scope, string dictVar)
            {
                switch (def)
                {
                    case TypeDefinition td:
                        foreach (FieldDefinition field in td.Fields)
                        {
                            EmitDecodeField(field, scope, dictVar, insideCase: false, capture: true);
                        }

                        // 与引擎 DecodeType 末段逐键一致：只有**没被 typeSwitch 写过**时才补类型名
                        // （案例名优先：`_type=ToServer`、`request._type=Empty` 这类写法都靠这条；
                        // 判别类型体则不补 —— 引擎对 DiscriminatedTypeDefinition 明确豁免）。
                        Line($"if (!{dictVar}.ContainsKey(\"_type\"))");
                        Open();
                        Line($"{dictVar}[\"_type\"] = \"{td.Name}\";");
                        Close();
                        return;

                    case DiscriminatedTypeDefinition dtd:
                        foreach (FieldDefinition field in dtd.Fields)
                        {
                            if (field is TypeSwitchField typeSwitch)
                            {
                                EmitDecodeTypeSwitch(typeSwitch, scope, dictVar, insideCase: false, capture: true);
                                continue;
                            }

                            EmitDecodeField(field, scope, dictVar, insideCase: false, capture: true);
                        }

                        return;

                    // dataIo：引擎 DecodeDataIo 的语义就是「体只有一个 typeSwitch，case 字段并入本字典」
                    // （纯 typeSwitch 体，判别值是**数据类型名**、不占线）。
                    // 分支缺失时根可达的 dataIo 类型会让整条编译式通道被 MSPEC021 拒掉。
                    case DataIoDefinition dataIo when dataIo.TypeSwitch is not null:
                        EmitDecodeTypeSwitch(dataIo.TypeSwitch, scope, dictVar, insideCase: false, capture: true);
                        return;

                    default:
                        throw Unsupported($"type '{def.Name}' of kind {def.GetType().Name} cannot be decoded by the compiled emitter");
                }
            }

            private void EmitDecodeField(
                FieldDefinition field,
                Scope scope,
                string dictVar,
                bool insideCase,
                bool capture,
                bool declareIntoScope = true)
            {
                switch (field)
                {
                    case SimpleField sf:
                        EmitDecodeSimpleField(sf, scope, dictVar, capture, declareIntoScope);
                        return;

                    case ConstField cf:
                    {
                        string value = EmitReadScalar(cf.Type, scope, cf.Attributes, "r");
                        string local = Local("c", cf.Name);
                        Line($"{CsTypeForRead(cf.Type)} {local} = {value};");
                        if (cf.Type.IsComplex)
                        {
                            if (capture)
                            {
                                Line($"{dictVar}[\"{cf.Name}\"] = {EnumLookupCall(cf.Type.ComplexTypeName!, local)};");
                            }

                            Declare(scope, cf, new Sym(EnumLookupCall(cf.Type.ComplexTypeName!, local), Flavor.Object), declareIntoScope);
                            return;
                        }

                        ExResult? expected = TryEvalConst(cf.Expected);
                        if (expected is null)
                        {
                            throw Unsupported($"const field '{cf.Name}' expected value is not a compile-time constant");
                        }

                        string compare = expected.Flavor == Flavor.Numeric
                            ? $"{AsLong(new ExResult(local, Flavor.Numeric))} == {expected.Code}"
                            : $"MSpecCompiledOps.ValuesMatch({expected.Code}, {local})";
                        Line($"if (!({compare}))");
                        Open();
                        if (capture)
                        {
                            Line($"throw new InvalidOperationException(\"Const field '{cf.Name}' mismatch: expected \" + (((object?)({expected.Code}))?.ToString() ?? \"null\") + \", got \" + (((object?)({local}))?.ToString() ?? \"null\"));");
                        }
                        else
                        {
                            // 探针模式：直接返回失步（异常只在真正失步的字节流上才走，别让重扫风暴把它变成热点）。
                            Line($"return {FrameFramingDesynchronized};");
                        }

                        Close();
                        if (capture)
                        {
                            Line($"{dictVar}[\"{cf.Name}\"] = {local};");
                        }

                        Declare(scope, cf, new Sym(local, FlavorOf(cf.Type), cf.Type.ComplexTypeName), declareIntoScope);
                        return;
                    }

                    case ImplicitField imf:
                    {
                        string value = EmitReadScalar(imf.Type, scope, imf.Attributes, "r");
                        string local = Local("i", imf.Name);
                        Line($"{CsTypeForRead(imf.Type)} {local} = {value};");
                        if (capture)
                        {
                            Line($"{dictVar}[\"{imf.Name}\"] = {local};");
                        }

                        Declare(scope, imf, new Sym(local, FlavorOf(imf.Type)), declareIntoScope);
                        return;
                    }

                    case DiscriminatorField df:
                    {
                        if (df.Type.IsComplex)
                        {
                            if (!_enums.TryGetValue(df.Type.ComplexTypeName!, out EnumDefinition? enumDef))
                            {
                                throw Unsupported($"discriminator '{df.Name}' references non-enum complex type '{df.Type.ComplexTypeName}'");
                            }

                            string rawLocal = Local("raw", df.Name);
                            Line($"object? {rawLocal} = {EmitReadScalarValue(enumDef.BaseType!, scope, df.Attributes, "r")};");
                            string local = Local("e", df.Name);
                            Line($"object? {local} = {EnumLookupCall(enumDef.Name, rawLocal)};");
                            if (capture)
                            {
                                Line($"{dictVar}[\"{df.Name}\"] = {local};");
                            }

                            Declare(scope, df, new Sym(local, Flavor.Object), declareIntoScope);
                            return;
                        }

                        string scalarValue = EmitReadScalar(df.Type, scope, df.Attributes, "r");
                        string scalarLocal = Local("e", df.Name);
                        Line($"{CsTypeForRead(df.Type)} {scalarLocal} = {scalarValue};");
                        if (capture)
                        {
                            Line($"{dictVar}[\"{df.Name}\"] = {scalarLocal};");
                        }

                        Declare(scope, df, new Sym(scalarLocal, FlavorOf(df.Type)), declareIntoScope);
                        return;
                    }

                    case VirtualField vf:
                    {
                        _virtualFieldEvaluation = capture;
                        ExResult value;
                        try
                        {
                            value = Eval(vf.ValueExpression, scope, "r");
                        }
                        finally
                        {
                            _virtualFieldEvaluation = false;
                        }

                        string local = Local("v", vf.Name);
                        if (capture)
                        {
                            Line($"object? {local} = {AsDeclaredBox(vf.Type, value)};");
                            Line($"{dictVar}[\"{vf.Name}\"] = {local};");
                            Declare(scope, vf, new Sym(local, Flavor.Object), declareIntoScope);
                            return;
                        }

                        // 探针模式：帧长值是数值，直接落 long（成帧面每帧 0 分配）。
                        Line($"long {local} = {AsLong(value)};");
                        Declare(scope, vf, new Sym(local, Flavor.Numeric), declareIntoScope);
                        return;
                    }

                    case ArrayField af:
                        EmitDecodeArrayField(af, scope, dictVar, capture, declareIntoScope);
                        return;

                    case ChecksumField chf:
                    {
                        // 帧面原语 verify='false'：**只读不验**（引擎 DecodeChecksumField 同口径 ——
                        // 上游实现本身不校验该字段时，语料不得把它发明成更严格的拒绝）。
                        // 表达式在这里连求值都不做：一次用不上的算术不仅浪费，还可能对「上游允许
                        // 的畸形值」抛异常，等于把拒绝又从别的门缝放进来。
                        if (!IsChecksumVerifiedAtGenerationTime(chf))
                        {
                            string uncheckedLocal = Local("ck", chf.Name);
                            Line($"object? {uncheckedLocal} = {EmitReadScalarValue(chf.Type, scope, chf.Attributes, "r")};");
                            if (capture)
                            {
                                Line($"{dictVar}[\"{chf.Name}\"] = {uncheckedLocal};");
                            }

                            Declare(scope, chf, new Sym(uncheckedLocal, Flavor.Object), declareIntoScope);
                            return;
                        }

                        // 校验和表达式里的 `frame`/`wireBytes`（引擎 EvaluateChecksumExpression 注入的
                        // 整帧视图）：本字段的字节起点与宽度就是清零窗口，先记下再读值。
                        int checksumWidth = DataTypeBytes(chf.Type);
                        string checksumOffset = Local("ckOff", chf.Name);
                        Line($"int {checksumOffset} = r.Position;");
                        // 解码方向的 `curPos` 同样**冻结在字段位置**：引擎每个字段新建求值器，
                        // `curPos = context.PositionInCurrentType` 取的是**该字段起点**；而这里
                        // 表达式在读完校验和之后才求值，不冻结就会拿到「字段尾」—— 校验和不在帧尾时
                        // 覆盖区间会多算本字段自身（Turck 的 CRC-16/X-25 实测：curPos 7 vs 5，
                        // 两个零字节进 CRC 就整帧验不过；ShineIn 的异或因「零字节不改变结果」才没暴露）。
                        string frozenCurPosLocal = Local("ckpos", chf.Name);
                        Line($"int {frozenCurPosLocal} = r.PositionInCurrentType;");
                        string value = EmitReadScalarValue(chf.Type, scope, chf.Attributes, "r");
                        string local = Local("ck", chf.Name);
                        Line($"object? {local} = {value};");
                        string? savedFrame = _frameSnapshotCode;
                        string? savedWire = _wireBytesCode;
                        string? savedCurPos = _frozenCurPosLocal;
                        _frozenCurPosLocal = frozenCurPosLocal;
                        _frameSnapshotCode = $"MSpecCompiledOps.ZeroedFrameSnapshot(r.Buffer, {checksumOffset}, {checksumWidth})";
                        _wireBytesCode = "MSpecCompiledOps.WireSnapshot(r.Buffer)";
                        ExResult expected;
                        try
                        {
                            expected = Eval(chf.ChecksumExpression, scope, "r");
                        }
                        finally
                        {
                            _frameSnapshotCode = savedFrame;
                            _wireBytesCode = savedWire;
                            _frozenCurPosLocal = savedCurPos;
                        }
                        Line($"if (!MSpecCompiledOps.ValuesMatch({AsObject(expected)}, {local}))");
                        Open();
                        Line($"throw new MSpecChecksumException(\"Checksum mismatch for field '{chf.Name}': expected \" + (({AsObject(expected)})?.ToString() ?? \"null\") + \", got \" + (({local})?.ToString() ?? \"null\"));");
                        Close();
                        if (capture)
                        {
                            Line($"{dictVar}[\"{chf.Name}\"] = {local};");
                        }

                        Declare(scope, chf, new Sym(local, Flavor.Object), declareIntoScope);
                        return;
                    }

                    case TypeSwitchField typeSwitch:
                        EmitDecodeTypeSwitch(typeSwitch, scope, dictVar, insideCase, capture);
                        return;

                    case EnumField ef:
                    {
                        if (ef.Type.IsComplex && ef.Type.ComplexTypeName is string enumName && _enums.TryGetValue(enumName, out EnumDefinition? enumDef))
                        {
                            string rawLocal = Local("raw", ef.Name);
                            Line($"object? {rawLocal} = {EmitReadScalarValue(enumDef.BaseType!, scope, ef.Attributes, "r")};");
                            string local = Local("e", ef.Name);
                            // `[enum TransportSize transportSize code]`：第三 token 是**值列名**，成员名按该列
                            // 匹配（上游生成器 firstEnumForField<Column>）；两 token 写法 FieldName 为空 ⇒ 逐值不变。
                            Line($"object? {local} = {EnumLookupCall(enumName, rawLocal, ef.FieldName)};");
                            if (capture)
                            {
                                Line($"{dictVar}[\"{ef.Name}\"] = {local};");
                                if (ef.FieldName.Length > 0)
                                {
                                    Line($"{dictVar}[\"{ef.FieldName}\"] = {rawLocal};");
                                }
                            }

                            Declare(scope, ef, new Sym(local, Flavor.Object), declareIntoScope);
                            return;
                        }

                        string scalar = EmitReadScalarValue(ef.Type, scope, ef.Attributes, "r");
                        string scalarLocal = Local("e", ef.Name);
                        Line($"object? {scalarLocal} = {scalar};");
                        if (capture)
                        {
                            Line($"{dictVar}[\"{ef.Name}\"] = {scalarLocal};");
                            if (ef.FieldName.Length > 0)
                            {
                                Line($"{dictVar}[\"{ef.FieldName}\"] = {scalarLocal};");
                            }
                        }

                        Declare(scope, ef, new Sym(scalarLocal, Flavor.Object), declareIntoScope);
                        return;
                    }

                    case PaddingField pf:
                    {
                        ExResult times = Eval(pf.TimesPadding, scope, "r");
                        string loopVar = Local("i", "pad");
                        Line($"for (long {loopVar} = 0; {loopVar} < {AsLong(times)}; {loopVar}++)");
                        Open();
                        Line($"_ = {ReadCall(pf.Type, scope, "r")};");
                        Close();
                        return;
                    }

                    case ValidationField valf:
                        EmitDecodeValidationField(valf, scope);
                        return;

                    case ReservedField rf:
                        Line($"_ = {ReadCall(rf.Type, scope, "r")};");
                        return;

                    case PeekField pkf:
                        EmitDecodePeekField(pkf, scope, dictVar, capture, declareIntoScope);
                        return;

                    case OptionalField of:
                        EmitDecodeOptionalField(of, scope, dictVar, capture, declareIntoScope);
                        return;

                    case ManualField mf:
                        EmitDecodeManualField(mf, scope, dictVar, capture, declareIntoScope);
                        return;

                    case ManualArrayField maf:
                        EmitDecodeManualArrayField(maf, scope, dictVar, capture, declareIntoScope);
                        return;

                    case UnknownField uf:
                        Line($"_ = {ReadCall(uf.Type, scope, "r")};");
                        return;

                    // [abstract] / [state]：引擎**两个方向都不处理**（DecodeField / EncodeField /
                    // FieldLengthInBits 都没有分支，落到 default 的 0 位 / 不写字节）。编译式必须同口径：
                    // 声明了也不占线上字节、不产结果键 —— 它们的名字由参数/作用域同名变量承担。
                    case AbstractField:
                    case StateField:
                        return;

                    default:
                        throw Unsupported($"field kind {field.GetType().Name} is not supported by the compiled emitter");
                }
            }

            // ============================================================
            // [optional] / [validation] / [peek] / [manual*]（解码方向）
            // ============================================================

            /// <summary>
            ///     <c>[optional]</c> 解码 —— 逐句镜像引擎 <c>DecodeOptionalField</c>：
            ///     条件不成立 ⇒ 结果置 <c>null</c> 且**不读字节**；成立 ⇒ 读值，两类失败
            ///     （<see cref="MSpecParseAssertException" /> / <see cref="MSpecBufferUnderrunException" />）
            ///     **复位游标并置 null**，其它异常照常上抛（引擎 Stage 2+.1e 的契约：静默 null 会掩盖偏移 bug）。
            /// </summary>
            private void EmitDecodeOptionalField(OptionalField of, Scope scope, string dictVar, bool capture, bool declareIntoScope)
            {
                string local = Local("opt", of.Name);
                bool isEnum = of.Type.IsComplex && of.Type.ComplexTypeName is string optEnumName && _enums.ContainsKey(optEnumName);
                string localType = of.Type.IsComplex && !isEnum ? "Dictionary<string, object?>?" : "object?";
                Line($"{localType} {local} = null;");

                string condition = of.Condition is null ? "true" : AsBool(Eval(of.Condition, scope, "r"));
                Line($"if ({condition})");
                Open();

                if (TryGetNullBytesHex(of.Attributes) is byte[] nullBytes)
                {
                    // nullBytesHex（Open Protocol 空格填充）：线上用标记字节表示「字段缺失」，
                    // 命中即消费标记并置 null（引擎 ConsumeIfNullMarker）。
                    string markerLocal = Local("mark", of.Name);
                    Line($"if (MSpecCompiledOps.MatchesNullMarker(ref r, new byte[] {{ {string.Join(", ", nullBytes.Select(b => "0x" + b.ToString("X2", CultureInfo.InvariantCulture)))} }}))");
                    Open();
                    Line($"{local} = null;");
                    Close();
                    Line("else");
                    Open();
                    EmitOptionalValueRead(of, scope, local);
                    Close();
                }
                else
                {
                    string mark = Local("mark", of.Name);
                    Line($"var {mark} = r.Mark();");
                    Line("MSpecCompiledOps.EnterOptionalSubtree();");
                    Line("try");
                    Open();
                    EmitOptionalValueRead(of, scope, local);
                    Close();
                    // E2：shouldFail=false 的断言失败在可选子树内 ⇒ 复位 + null（plc4go FieldReaderOptional 同口径）。
                    Line($"catch (Transport.MSpec.Runtime.MSpecParseAssertException)");
                    Open();
                    Line($"r.Rewind({mark});");
                    Line($"{local} = null;");
                    Close();
                    Line($"catch (Transport.MSpec.Runtime.MSpecBufferUnderrunException)");
                    Open();
                    Line($"r.Rewind({mark});");
                    Line($"{local} = null;");
                    Close();
                    Line("finally");
                    Open();
                    Line("MSpecCompiledOps.ExitOptionalSubtree();");
                    Close();
                }

                Close();

                if (capture)
                {
                    Line($"{dictVar}[\"{of.Name}\"] = {local};");
                }

                Declare(
                    scope,
                    of,
                    new Sym(
                        local,
                        of.Type.IsComplex && !isEnum ? Flavor.Dict : Flavor.Object,
                        of.Type.IsComplex && !isEnum ? of.Type.ComplexTypeName : null),
                    declareIntoScope);
            }

            /// <summary>读一个 optional 字段的值到既有局部（自动区分标量 / 枚举 / 复杂子类型）。</summary>
            private void EmitOptionalValueRead(OptionalField of, Scope scope, string local)
            {
                if (of.Type.IsComplex && of.Type.ComplexTypeName is string enumName && _enums.TryGetValue(enumName, out EnumDefinition? enumDef))
                {
                    string raw = Local("oraw", of.Name);
                    Line($"object? {raw} = {EmitReadScalarValue(enumDef.BaseType!, scope, of.Attributes, "r")};");
                    Line($"{local} = {EnumLookupCall(enumName, raw)};");
                    return;
                }

                if (of.Type.IsComplex)
                {
                    string nested = Local("on", of.Name);
                    string args = NestedArgs(of.Type, scope, "r", forDecode: true);
                    Line($"Dictionary<string, object?> {nested} = Dec_{of.Type.ComplexTypeName}(ref r{args});");
                    Line($"{local} = {nested};");
                    return;
                }

                Line($"{local} = {EmitReadScalarValue(of.Type, scope, of.Attributes, "r")};");
            }

            /// <summary>
            ///     <c>[validation]</c> 解码 —— 引擎 <c>DecodeValidationField</c> 的三条作用域守卫逐条照搬：
            ///     ① 只在 <c>[optional]</c> 子树内求值；② 只求 <c>shouldFail=false</c>；
            ///     ③ 「求值不了」按「断言不成立」处理（上游 StaticHelper 捕获 BufferException → false 同型），
            ///     但 <see cref="MSpecBufferUnderrunException" /> 保持自己的类型上抛（供 optional 分支区分诊断）。
            /// </summary>
            private void EmitDecodeValidationField(ValidationField valf, Scope scope)
            {
                if (valf.ShouldFail != false)
                {
                    return;
                }

                // 作用域守卫 ①：只在 [optional] 子树内求值（引擎 DecodeValidationField 的同一判据，
                // 运行期 depth —— optional 子树常常跨 Dec_ 方法，发射期看不见）。
                Line("if (MSpecCompiledOps.OptionalValidationActive)");
                Open();

                bool needsBuffer = ReferencesReadBuffer(valf.ValidationExpression);
                string? contextVar = null;
                if (needsBuffer)
                {
                    contextVar = Local("vctx", "validation");
                    Line($"Transport.MSpec.Runtime.ParseContext {contextVar} = MSpecCompiledOps.CreateParseContext(r.Memory, r.Position, r.BitPosition, r.ByteOrder);");
                }

                string? savedContext = _manualContextVar;
                _manualContextVar = contextVar;
                string condition = AsBool(Eval(valf.ValidationExpression, scope, "r"));
                _manualContextVar = savedContext;

                string okLocal = Local("vok", "validation");
                Line($"bool {okLocal};");
                Line("try");
                Open();
                Line($"{okLocal} = {condition};");
                Close();
                Line("catch (Transport.MSpec.Runtime.MSpecBufferUnderrunException)");
                Open();
                Line("throw;");
                Close();
                Line("catch (Exception ex) when (ex is NotSupportedException or FormatException or InvalidOperationException or NullReferenceException)");
                Open();
                Line($"{okLocal} = false;");
                Close();
                Line($"if (!{okLocal})");
                Open();
                Line($"throw new Transport.MSpec.Runtime.MSpecParseAssertException(\"{Escape(valf.Description ?? "Validation failed")}\");");
                Close();

                if (contextVar is not null)
                {
                    // 校验表达式可能推进/回退了处理器上下文：把位置同步回编译式游标（引擎用的是同一个活上下文）。
                    Line($"r.Seek({contextVar}.Position, {contextVar}.BitPosition);");
                }

                Close();
            }

            /// <summary>
            ///     <c>[peek]</c> 解码 —— 引擎 <c>DecodePeekField</c>：游标按**当前读位置 + offset** 前移
            ///     （在当前读位置读一遍、随后复位；既不锚定帧起点，
            ///     也不锚定类型起点 —— peek 常落在前导 opening tag **之后**），读值后**复位**
            ///     （位置 + 字节内位偏移一起复位）。
            /// </summary>
            private void EmitDecodePeekField(PeekField pkf, Scope scope, string dictVar, bool capture, bool declareIntoScope)
            {
                string offset = pkf.Offset is null ? "0" : AsLong(Eval(pkf.Offset, scope, "r"));
                string mark = Local("pmark", pkf.Name);
                Line($"var {mark} = r.Mark();");
                Line($"r.Seek({mark}.Position + (int)({offset}), {mark}.BitPosition);");

                bool isEnum = pkf.Type.IsComplex && pkf.Type.ComplexTypeName is string pkEnumName && _enums.ContainsKey(pkEnumName);
                string local = Local("peek", pkf.Name);
                if (isEnum)
                {
                    EnumDefinition enumDef = _enums[pkf.Type.ComplexTypeName!];
                    string raw = Local("praw", pkf.Name);
                    Line($"object? {raw} = {EmitReadScalarValue(enumDef.BaseType!, scope, pkf.Attributes, "r")};");
                    Line($"object? {local} = {EnumLookupCall(enumDef.Name, raw)};");
                }
                else if (pkf.Type.IsComplex)
                {
                    string args = NestedArgs(pkf.Type, scope, "r", forDecode: true);
                    Line($"Dictionary<string, object?> {local} = Dec_{pkf.Type.ComplexTypeName}(ref r{args});");
                }
                else
                {
                    Line($"{CsTypeForRead(pkf.Type)} {local} = {EmitReadScalarValue(pkf.Type, scope, pkf.Attributes, "r")};");
                }

                Line($"r.Rewind({mark});");

                if (capture)
                {
                    Line($"{dictVar}[\"{pkf.Name}\"] = {local};");
                }

                Declare(
                    scope,
                    pkf,
                    new Sym(
                        local,
                        isEnum ? Flavor.Object : FlavorOf(pkf.Type),
                        pkf.Type.IsComplex && !isEnum ? pkf.Type.ComplexTypeName : null),
                    declareIntoScope);
            }

            /// <summary>
            ///     <c>[manual]</c> 解码 —— 引擎 <c>DecodeManualField</c>：把 <c>readBuffer</c>
            ///     （活的读上下文）连同其余实参交给 <c>STATIC_CALL</c> 处理器，处理器自己推进位置，
            ///     读完后把位置回写给编译式游标。处理器签名收引擎的 <see cref="Transport.MSpec.Runtime.ParseContext" />
            ///     （类），所以在当前位置重建一个同窗口视图 —— 除本字段外没有任何字节经过引擎。
            /// </summary>
            private void EmitDecodeManualField(ManualField mf, Scope scope, string dictVar, bool capture, bool declareIntoScope)
            {
                string contextVar = Local("mctx", mf.Name);
                Line("if (r.Memory.IsEmpty)");
                Open();
                Line($"throw new NotSupportedException(\"manual field '{Escape(mf.Name)}' needs a memory-backed reader\");");
                Close();
                // 🔴 没有 STATIC_CALL 处理器时必须 fail-loud：否则处理器返回 null、位置不推进，
                //    后续字段全部从错位处读 —— 静默错帧比异常更难发现（引擎 DecodeManualField 同口径）。
                Line("if (staticCall is null)");
                Open();
                Line($"throw new NotSupportedException(\"manual field '{Escape(mf.Name)}' requires a STATIC_CALL handler\");");
                Close();
                Line($"Transport.MSpec.Runtime.ParseContext {contextVar} = MSpecCompiledOps.CreateParseContext(r.Memory, r.Position, r.BitPosition, r.ByteOrder);");

                string? savedContext = _manualContextVar;
                _manualContextVar = contextVar;
                ExResult value = Eval(mf.ParseExpression, scope, "r");
                _manualContextVar = savedContext;

                string local = Local("man", mf.Name);
                Line($"object? {local} = {AsObject(value)};");
                Line($"r.Seek({contextVar}.Position, {contextVar}.BitPosition);");
                if (capture)
                {
                    Line($"{dictVar}[\"{mf.Name}\"] = {local};");
                }

                bool isComplex = mf.Type.IsComplex && !_enums.ContainsKey(mf.Type.ComplexTypeName!);
                Declare(
                    scope,
                    mf,
                    new Sym(local, isComplex ? Flavor.Dict : Flavor.Object, isComplex ? mf.Type.ComplexTypeName : null),
                    declareIntoScope);
            }

            /// <summary>
            ///     <c>[manualArray]</c> 解码 —— 引擎 <c>DecodeManualArrayField</c>：三种循环各自定界，
            ///     元素逐个交给 <c>STATIC_CALL</c> 处理器（每个元素在当前位置重建处理器上下文）。
            /// </summary>
            private void EmitDecodeManualArrayField(ManualArrayField maf, Scope scope, string dictVar, bool capture, bool declareIntoScope)
            {
                string listLocal = Local("ma", maf.Name);
                Line($"List<object?> {listLocal} = new();");
                Line("if (r.Memory.IsEmpty)");
                Open();
                Line($"throw new NotSupportedException(\"manualArray '{Escape(maf.Name)}' needs a memory-backed reader\");");
                Close();

                bool terminatedLoop = maf.LoopType.Equals("terminated", StringComparison.OrdinalIgnoreCase);
                bool countLoop = maf.LoopType.Equals("count", StringComparison.OrdinalIgnoreCase);
                bool lengthLoop = maf.LoopType.Equals("length", StringComparison.OrdinalIgnoreCase);
                if (!terminatedLoop && !countLoop && !lengthLoop)
                {
                    throw Unsupported($"manualArray '{maf.Name}' loop type '{maf.LoopType}' is not supported (expected 'count', 'length' or 'terminated')");
                }

                string guardLocal = Local("guard", maf.Name);
                if (countLoop || lengthLoop)
                {
                    // 🔴 计数表达式必须在**外层作用域**里求值：早先这里传的是 new Scope()，于是
                    //    `count 'noOfBytes'` 这种「引用前面 [implicit] 字段」的形状看不到声明，
                    //    退化成字符串字面量 'noOfBytes' ⇒ ToLong 抛 FormatException（实测 Q3）。
                    //    同时补上 readBuffer 桥（与普通 count/length 分支同款）。
                    string? maCountContext = null;
                    string? savedMaContext = _manualContextVar;
                    if (_manualContextVar is null && ReferencesReadBuffer(maf.LoopExpression))
                    {
                        maCountContext = Local("mactx", maf.Name);
                        Line($"Transport.MSpec.Runtime.ParseContext {maCountContext} = MSpecCompiledOps.CreateParseContext(r.Memory, r.Position, r.BitPosition, r.ByteOrder);");
                        _manualContextVar = maCountContext;
                    }

                    ExResult maCountExpr;
                    try
                    {
                        maCountExpr = Eval(maf.LoopExpression, scope, "r");
                    }
                    finally
                    {
                        _manualContextVar = savedMaContext;
                    }

                    if (maCountContext is not null)
                    {
                        Line($"r.Seek({maCountContext}.Position, {maCountContext}.BitPosition);");
                    }

                    string countLocal = Local("mcount", maf.Name);
                    Line($"long {countLocal} = {AsLong(maCountExpr)};");
                    if (countLoop)
                    {
                        // 负 count = 线上的 NULL 数组标记（引擎 E-fix #6 同口径）。
                        Line($"if ({countLocal} < 0)");
                        Open();
                        if (capture)
                        {
                            Line($"{dictVar}[\"{maf.Name}\"] = null;");
                        }

                        Close();
                        Line("else");
                        Open();
                    }

                    if (lengthLoop)
                    {
                        string startLocal = Local("mstart", maf.Name);
                        Line($"int {startLocal} = r.Position;");
                        Line($"while (r.Position - {startLocal} < {countLocal})");
                    }
                    else
                    {
                        string indexLocal = Local("mi", maf.Name);
                        Line($"for (long {indexLocal} = 0; {indexLocal} < {countLocal}; {indexLocal}++)");
                    }

                    Open();
                    EmitDecodeManualArrayElement(maf, listLocal, scope);
                    Close();
                    if (countLoop)
                    {
                        if (capture)
                        {
                            Line($"{dictVar}[\"{maf.Name}\"] = {listLocal};");
                        }

                        Close();
                    }
                    else if (capture)
                    {
                        // 🔴 length 循环必须**同样发布**取值：早先只有 count 循环在分支内赋值，
                        //    长度循环解出的元素因此整段消失（字典里没有该键 —— 静默丢数据，
                        //    比抛异常更难发现）。两半在这里对齐。
                        Line($"{dictVar}[\"{maf.Name}\"] = {listLocal};");
                    }
                }
                else
                {
                    if (ReferencesReadBuffer(maf.LoopExpression))
                    {
                        // 谓词靠 STATIC_CALL 求值：没有处理器时**必须 fail-loud**（点名数组），
                        // 绝不能让「谓词恒 false」把循环跑到缓冲尽头 / 硬停上限（数据静默丢失）。
                        Line("if (staticCall is null)");
                        Open();
                        Line($"throw new NotSupportedException(\"terminated array '{Escape(maf.Name)}' requires a STATIC_CALL handler\");");
                        Close();
                    }

                    // 终止循环的保护计数只在 terminated 分支里用；count/length 循环由计数表达式定界
                    // ⇒ 声明必须留在本分支内，否则生成代码里留下一个未读局部（CS0219，门禁 0 警告）。
                    Line($"int {guardLocal} = 0;");
                    string contextVar = Local("tctx", maf.Name);
                    Line($"Transport.MSpec.Runtime.ParseContext {contextVar} = MSpecCompiledOps.CreateParseContext(r.Memory, r.Position, r.BitPosition, r.ByteOrder);");
                    Line("while (true)");
                    Open();
                    Line($"{contextVar}.Seek(r.Position, r.BitPosition);");
                    string? savedContext = _manualContextVar;
                    _manualContextVar = contextVar;
                    string signal = AsObject(Eval(maf.LoopExpression, scope, "r"));
                    _manualContextVar = savedContext;
                    Line($"if (MSpecCompiledOps.IsTerminationSignal({signal}))");
                    Open();
                    Line("break;");
                    Close();
                    Line($"r.Seek({contextVar}.Position, {contextVar}.BitPosition);");
                    Line($"if (++{guardLocal} > 100000)");
                    Open();
                    Line($"throw new InvalidOperationException(\"manualArray '{Escape(maf.Name)}' did not terminate after 100000 elements\");");
                    Close();
                    EmitDecodeManualArrayElement(maf, listLocal, scope);
                    Close();
                    if (capture)
                    {
                        Line($"{dictVar}[\"{maf.Name}\"] = {listLocal};");
                    }
                }

                Declare(scope, maf, new Sym(listLocal, Flavor.List, maf.Type.IsComplex ? maf.Type.ComplexTypeName : null), declareIntoScope);
            }

            /// <summary>一次 manualArray 元素解析（重建处理器上下文 → 求值解析表达式 → 位置回写）。</summary>
            private void EmitDecodeManualArrayElement(ManualArrayField maf, string listLocal, Scope scope)
            {
                string contextVar = Local("ectx", maf.Name);
                Line($"Transport.MSpec.Runtime.ParseContext {contextVar} = MSpecCompiledOps.CreateParseContext(r.Memory, r.Position, r.BitPosition, r.ByteOrder);");
                string? savedContext = _manualContextVar;
                _manualContextVar = contextVar;
                ExResult value = Eval(maf.ParseExpression, scope, "r");
                _manualContextVar = savedContext;
                Line($"{listLocal}.Add({AsObject(value)});");
                Line($"r.Seek({contextVar}.Position, {contextVar}.BitPosition);");
            }

            private void EmitDecodeSimpleField(SimpleField sf, Scope scope, string dictVar, bool capture, bool declareIntoScope)
            {
                if (sf.Type.IsComplex)
                {
                    if (_enums.TryGetValue(sf.Type.ComplexTypeName!, out EnumDefinition? enumDef))
                    {
                        string rawLocal = Local("raw", sf.Name);
                        Line($"object? {rawLocal} = {EmitReadScalarValue(enumDef.BaseType!, scope, sf.Attributes, "r")};");
                        string local = Local("e", sf.Name);
                        Line($"object? {local} = {EnumLookupCall(enumDef.Name, rawLocal)};");
                        if (capture)
                        {
                            Line($"{dictVar}[\"{sf.Name}\"] = {local};");
                        }

                        Declare(scope, sf, new Sym(local, Flavor.Object), declareIntoScope);
                        return;
                    }

                    // 帧面 escape/stuff 原语（`[simple T body stuff='0x10' stuffTerminator='"10 03"']`）
                    if (TryGetStuffedSegmentSpec(sf, out byte escape, out byte[] terminator))
                    {
                        EmitDecodeStuffedSegment(sf, escape, terminator, scope, dictVar, capture, declareIntoScope);
                        return;
                    }

                    if (_probeMode)
                    {
                        // 🔴 探针里**不得**把嵌套复杂类型当普通子类型直读：`Dec_` 的形参是
                        // `Func<string, object?[], object?>`，探针手上只有 span 版
                        // `MSpecCompiledProbeStaticCall` ⇒ 生成的代码根本编译不过（CS1503）。
                        // 这里显式回滚整个探针（MSPEC023 记录），绝不生成不可编译代码。
                        throw Unsupported(
                            $"type contains field '{sf.Name}' of complex type '{sf.Type.ComplexTypeName}'; the compiled frame probe "
                            + "cannot decode nested types (frame-plane `stuff` segments and scalar/array/terminated primitives are covered)");
                    }

                    string nested = Local("n", sf.Name);
                    string args = NestedArgs(sf.Type, scope, "r", forDecode: true);
                    string? dynamicOrder = DynamicByteOrder(sf.Attributes, scope, "r");
                    string? savedBO = dynamicOrder is null ? null : Local("bo", sf.Name);
                    if (savedBO is not null)
                    {
                        // 运行期序（语料 batchSet 条件式 / payload 字段）：嵌套子类型**沿用 reader 的当前序**
                        // （引擎 DecodeSubsegment 给子上下文套上引用类型自己的类型级 byteOrder），
                        // 所以在调用点切序、读完复位，子类型内部不必重复切。
                        Line($"Transport.MSpec.Runtime.ByteOrder {savedBO} = r.ByteOrder;");
                        Line($"r.ByteOrder = MSpecCompiledOps.ParseByteOrder({dynamicOrder});");
                    }

                    Line($"Dictionary<string, object?> {nested} = Dec_{sf.Type.ComplexTypeName}(ref r{args});");
                    if (savedBO is not null)
                    {
                        Line($"r.ByteOrder = {savedBO};");
                    }
                    if (capture)
                    {
                        Line($"{dictVar}[\"{sf.Name}\"] = {nested};");
                    }

                    Declare(scope, sf, new Sym(nested, Flavor.Dict, sf.Type.ComplexTypeName), declareIntoScope);
                    return;
                }

                string read = EmitReadScalarValue(sf.Type, scope, sf.Attributes, "r");
                string value = Local("f", sf.Name);
                Line($"{CsTypeForRead(sf.Type)} {value} = {read};");
                if (capture)
                {
                    Line($"{dictVar}[\"{sf.Name}\"] = {value};");
                }

                Declare(scope, sf, new Sym(value, FlavorOf(sf.Type)), declareIntoScope);
            }

            // 文本面定界符原语（delimiter / delimiterInclusive / delimiterPeek / subdecode）整面剔除：
            // 该面属引擎侧文本平面，本仓不投放；删掉后语料若声明这类属性会在解析期被拒，
            // 不会出现「生成器静默按声明宽度读一个以定界符结尾的字段」这种错语义。

            /// <summary>
            ///     填充段字段的规格（生成期读出 <c>stuff</c> / <c>stuffTerminator</c> 两个字面量）。
            ///     返回 false = 该字段不是填充段。
            /// </summary>
            /// <exception cref="NotSupportedException">属性形状不是字面量（引擎会在运行期拒绝，这里让构建就红）。</exception>
            private bool TryGetStuffedSegmentSpec(SimpleField sf, out byte escape, out byte[] terminator)
            {
                escape = 0;
                terminator = Array.Empty<byte>();
                Ast.Attribute? stuff = MSpecFramePlane.Find(sf.Attributes, MSpecFramePlane.StuffAttributeName);
                if (stuff is null)
                {
                    return false;
                }

                if (!MSpecFramePlane.TryGetEscapeByte(stuff.Value, out escape))
                {
                    throw Unsupported(
                        $"field '{sf.Name}': '{MSpecFramePlane.StuffAttributeName}' must be an integer/hex literal in 1..255 (e.g. stuff='0x10')");
                }

                Ast.Attribute? tail = MSpecFramePlane.Find(sf.Attributes, MSpecFramePlane.StuffTerminatorAttributeName);
                if (tail is null
                    || !MSpecFramePlane.TryGetStringLiteral(tail.Value, out string text)
                    || !MSpecFramePlane.TryParseHexBytes(text, out terminator))
                {
                    throw Unsupported(
                        $"field '{sf.Name}': a stuffed segment needs '{MSpecFramePlane.StuffTerminatorAttributeName}' as a hex byte "
                        + "string literal (e.g. stuffTerminator='\"10 03\"')");
                }

                if (!MSpecFramePlane.IsStuffedSegmentField(sf))
                {
                    throw Unsupported(
                        $"field '{sf.Name}': '{MSpecFramePlane.StuffAttributeName}' is only defined on a [simple] field of a complex type");
                }

                return true;
            }

            /// <summary>字节序列的 C# 字面量（<c>new byte[] { 0x10, 0x03 }</c>）。</summary>
            private static string ByteArrayLiteral(byte[] bytes)
            {
                StringBuilder sb = new("new byte[] { ");
                for (int i = 0; i < bytes.Length; i++)
                {
                    if (i > 0)
                    {
                        sb.Append(", ");
                    }

                    sb.Append("0x").Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture));
                }

                sb.Append(" }");
                return sb.ToString();
            }

            /// <summary>字节序列的大写十六进制文本（<c>Convert.ToHexString</c> 同口径；异常文案用）。</summary>
            private static string ToHex(byte[] bytes)
            {
                StringBuilder sb = new(bytes.Length * 2);
                for (int i = 0; i < bytes.Length; i++)
                {
                    sb.Append(bytes[i].ToString("X2", CultureInfo.InvariantCulture));
                }

                return sb.ToString();
            }

            /// <summary>
            ///     填充段解码 —— 逐句镜像引擎 <c>TryDecodeStuffedSegmentField</c>：
            ///     成对感知地扫终止符 → 去填充 → 段字节按引用类型**子缓冲**解码 →
            ///     位置停在终止符**之前**（终止符是后随 <c>[const]</c> 字段的正文）→
            ///     段字节以 <c>&lt;字段名&gt;Bytes</c> 同时进入结果字典与作用域。
            /// </summary>
            /// <remarks>
            ///     <para>
            ///         探针模式（<c>capture == false</c> 且 <see cref="_probeMode" />）只推进游标：
            ///         帧长判据不需要段内解码，而段内解码在探针里**做不到**（形参类型不符，见
            ///         <see cref="EmitDecodeSimpleField" /> 的嵌套分支）。段的逻辑字节在探针里也不物化
            ///         —— 若后随字段引用 <c>&lt;字段名&gt;Bytes</c>，生成期就判不支持（
            ///         <see cref="_probeSegmentValueReferenced" />），绝不拿猜出来的值算帧长。
            ///     </para>
            ///     <para>
            ///         段必须落在字节边界上（引擎 <c>BitPosition != 0</c> 直接抛）。
            ///     </para>
            /// </remarks>
            private void EmitDecodeStuffedSegment(SimpleField sf, byte escape, byte[] terminator, Scope scope,
                string dictVar, bool capture, bool declareIntoScope)
            {
                if (_probeMode && _probeSegmentValueReferenced)
                {
                    throw Unsupported(
                        $"field '{sf.Name}': a later field references its segment bytes; the compiled frame probe does not "
                        + "materialise stuffed segments (only the wire scan that bounds the frame)");
                }

                string startLocal = Local("segStart", sf.Name);
                string stopLocal = Local("segStop", sf.Name);
                Line("if (r.BitPosition != 0)");
                Open();
                Line($"throw new InvalidOperationException(\"stuffed segment '{Escape(sf.Name)}' must start on a byte boundary\");");
                Close();
                Line($"int {startLocal} = r.Position;");
                Line($"int {stopLocal} = MSpecCompiledOps.IndexOfEscapedTerminator(r.Buffer, {startLocal}, 0x{escape:X2}, {ByteArrayLiteral(terminator)});");
                Line($"if ({stopLocal} < 0)");
                Open();
                // 与引擎 TryDecodeStuffedSegmentField 同一句文案：这条异常是「帧不完整」（NeedMoreData），
                // 不是业务错；调用方（codec）按 HSL 的 catch 形态上浮，报文里仍能看到 "terminator"。
                Line($"throw new MSpecBufferUnderrunException(r.Buffer.Length, \"stuffed segment '{Escape(sf.Name)}' reached the end of the buffer without its terminator {ToHex(terminator)}: the frame is incomplete and more bytes are required.\");");
                Close();

                if (_probeMode)
                {
                    Line($"r.Seek({stopLocal});");
                    // 段的出现只影响游标位置；后续字段（帧尾 const / 校验和 / curPos）照常读。
                    return;
                }

                string logical = Local("segBytes", sf.Name);
                Line($"byte[] {logical} = MSpecCompiledOps.UnstuffSegment(r.Buffer.Slice({startLocal}, {stopLocal} - {startLocal}), 0x{escape:X2});");
                string inner = Local("segReader", sf.Name);
                string nested = Local("n", sf.Name);
                Line($"MSpecCompiledReader {inner} = new MSpecCompiledReader(new ReadOnlyMemory<byte>({logical}));");
                if (_types.TryGetValue(sf.Type.ComplexTypeName!, out ComplexTypeDefinition? segmentType))
                {
                    // 引擎 DecodeSubsegment 给子上下文套上引用类型自己的类型级 byteOrder。
                    EmitTypeByteOrder(inner, segmentType);
                }

                string args = NestedArgs(sf.Type, scope, "r", forDecode: true);
                Line($"Dictionary<string, object?> {nested} = Dec_{sf.Type.ComplexTypeName}(ref {inner}{args});");
                Line($"r.Seek({stopLocal});");
                if (capture)
                {
                    Line($"{dictVar}[\"{sf.Name}\"] = {nested};");
                    Line($"{dictVar}[\"{SegmentBytesSuffix(sf.Name)}\"] = {logical};");
                }

                Declare(scope, sf, new Sym(nested, Flavor.Dict, sf.Type.ComplexTypeName), declareIntoScope);
                if (declareIntoScope)
                {
                    scope.Declare(SegmentBytesSuffix(sf.Name), new Sym(logical, Flavor.Object));
                }
            }

            /// <summary>填充段逻辑字节的变量名后缀（与已删除的运行期求值引擎同口径）。</summary>
            private static string SegmentBytesSuffix(string fieldName) => fieldName + "Bytes";

            private void EmitDecodeArrayField(ArrayField af, Scope scope, string dictVar, bool capture, bool declareIntoScope)
            {
                string listLocal = Local("a", af.Name);
                string countLocal = Local("n", af.Name);

                if (af.LoopType.Equals("terminated", StringComparison.OrdinalIgnoreCase))
                {
                    EmitDecodeTerminatedArrayField(af, scope, dictVar, capture, declareIntoScope);
                    return;
                }

                if (!af.LoopType.Equals("count", StringComparison.OrdinalIgnoreCase)
                    && !af.LoopType.Equals("length", StringComparison.OrdinalIgnoreCase))
                {
                    throw Unsupported($"array '{af.Name}' loop type '{af.LoopType}' is not supported");
                }

                // 🔴 count/length 表达式里的 `STATIC_CALL(…, readBuffer …)` 需要**活的读上下文**：
                //    处理器拿到的实参必须是 ParseContext，否则谓词只能看到一个字面量字符串
                //    （实测某语料的 eventItemLength 因此抛「requires the readBuffer
                //    argument」）。与 terminated 分支、[validation] 分支同一做法：先建桥、求值、再把
                //    处理器可能推进过的游标同步回编译式 reader。
                string? countContextVar = null;
                string? savedCountContext = _manualContextVar;
                if (_manualContextVar is null && ReferencesReadBuffer(af.LoopExpression))
                {
                    countContextVar = Local("actx", af.Name);
                    Line($"Transport.MSpec.Runtime.ParseContext {countContextVar} = MSpecCompiledOps.CreateParseContext(r.Memory, r.Position, r.BitPosition, r.ByteOrder);");
                    _manualContextVar = countContextVar;
                }

                ExResult countExpr;
                try
                {
                    countExpr = Eval(af.LoopExpression, scope, "r");
                }
                finally
                {
                    _manualContextVar = savedCountContext;
                }

                if (countContextVar is not null)
                {
                    Line($"r.Seek({countContextVar}.Position, {countContextVar}.BitPosition);");
                }

                if (af.LoopType.Equals("count", StringComparison.OrdinalIgnoreCase))
                {
                    Line($"long {countLocal} = {AsLong(countExpr)};");
                    Line($"List<object?> {listLocal} = new();");
                    if (af.LoopType == "count")
                    {
                        // 引擎语义：负 count 是 NULL 数组标记，不是空数组。
                        Line($"if ({countLocal} < 0)");
                        Open();
                        if (capture)
                        {
                            Line($"{dictVar}[\"{af.Name}\"] = null;");
                        }

                        Close();
                        Line("else");
                        Open();
                    }

                    string indexLocal = Local("i", af.Name);
                    Line($"for (long {indexLocal} = 0; {indexLocal} < {countLocal}; {indexLocal}++)");
                    Open();
                    // 引擎 InjectLastItem：count 循环的**复杂元素**能看到 `_lastItem`（末元素为 true），
                    // padding 字段的 `(!_lastItem) ? …` 就靠它；length 循环引擎不注入，这里也不注。
                    bool complexElement = af.Type.IsComplex;
                    if (complexElement)
                    {
                        string lastItemLocal = Local("lastItem", af.Name);
                        Line($"bool {lastItemLocal} = {indexLocal} == {countLocal} - 1;");
                        scope.Push();
                        scope.Declare("_lastItem", new Sym(lastItemLocal, Flavor.Bool));
                    }

                    EmitDecodeArrayElement(af, listLocal, scope);
                    if (complexElement)
                    {
                        scope.Pop();
                    }

                    Close();
                    if (af.LoopType == "count")
                    {
                        if (capture)
                        {
                            Line($"{dictVar}[\"{af.Name}\"] = {listLocal};");
                        }

                        Close();
                        if (capture)
                        {
                            // 已在 else 分支写入，避免覆盖 null（负 count = NULL 数组）。
                        }

                        Declare(
                            scope,
                            af,
                            new Sym(
                                listLocal,
                                Flavor.List,
                                ArrayElementTypeName(af)),
                            declareIntoScope);
                        return;
                    }
                }
                else
                {
                    // length 循环：按**消耗的字节数**推进（与引擎 while (Position - startPos < length) 同）。
                    string startLocal = Local("start", af.Name);
                    Line($"int {startLocal} = r.Position;");
                    Line($"long {countLocal} = {AsLong(countExpr)};");
                    Line($"List<object?> {listLocal} = new();");
                    Line($"while (r.Position - {startLocal} < {countLocal})");
                    Open();
                    EmitDecodeArrayElement(af, listLocal, scope);
                    Close();
                }

                if (capture)
                {
                    Line($"{dictVar}[\"{af.Name}\"] = {listLocal};");
                }

                Declare(
                    scope,
                    af,
                    new Sym(
                        listLocal,
                        Flavor.List,
                        ArrayElementTypeName(af)),
                    declareIntoScope);
            }

            private void EmitDecodeArrayElement(ArrayField af, string listLocal, Scope scope)
            {
                // 枚举元素 = **枚举标量**（与普通枚举字段同一条通道：读基类型 → 线上值映射成员名）。
                // 不开新形态：`[array MessageSecurityMode …]` 的元素就是一个 `[simple MessageSecurityMode]`。
                if (af.Type.IsComplex
                    && TryResolveEnum(af.Type, out EnumDefinition elementEnum)
                    && elementEnum.BaseType is not null)
                {
                    Line($"{listLocal}.Add({EnumLookupCall(elementEnum.Name, EmitReadScalarValue(elementEnum.BaseType, scope, af.Attributes, "r"))});");
                    return;
                }

                if (af.Type.IsComplex)
                {
                    string nested = Local("el", af.Name);
                    string args = NestedArgs(af.Type, scope, "r", forDecode: true);
                    Line($"Dictionary<string, object?> {nested} = Dec_{af.Type.ComplexTypeName}(ref r{args});");
                    Line($"{listLocal}.Add({nested});");
                    return;
                }

                // 元素读取同样**不看 encoding**（引擎 DecodeArrayField 逐元素 `ReadDataType(type)`，
                // 与 EncodeArrayField 对称）。
                Line($"{listLocal}.Add({EmitReadScalarValue(af.Type, scope, af.Attributes, "r")});");
            }

            /// <summary>
            ///     <c>[array … terminated]</c> 解码 —— 引擎 <c>DecodeTerminatedArrayField</c>：
            ///     终止谓词**先于**每个元素求值（终止符是标记、不被当数据消费），谓词收活的读上下文
            ///     （<c>STATIC_CALL(name, readBuffer, …)</c>），元素读取与 count/length 分支同一口径
            ///     （复杂元素 → <c>Dec_</c>，标量 → 直读）。硬停条：元素上限 100000 + 零消耗检测。
            /// </summary>
            private void EmitDecodeTerminatedArrayField(ArrayField af, Scope scope, string dictVar, bool capture, bool declareIntoScope)
            {
                string listLocal = Local("ta", af.Name);
                Line($"List<object?> {listLocal} = new();");
                Line("if (r.Memory.IsEmpty)");
                Open();
                Line($"throw new NotSupportedException(\"terminated array '{Escape(af.Name)}' needs a memory-backed reader\");");
                Close();
                if (ReferencesReadBuffer(af.LoopExpression))
                {
                    // 谓词靠 STATIC_CALL 求值：没有处理器时必须 fail-loud（点名数组），
                    // 不能把「谓词恒 false」变成「跑到缓冲尽头 / 硬停上限」的数据静默丢失。
                    Line("if (staticCall is null)");
                    Open();
                    Line($"throw new NotSupportedException(\"terminated array '{Escape(af.Name)}' requires a STATIC_CALL handler\");");
                    Close();
                }

                string contextVar = Local("tctx", af.Name);
                Line($"Transport.MSpec.Runtime.ParseContext {contextVar} = MSpecCompiledOps.CreateParseContext(r.Memory, r.Position, r.BitPosition, r.ByteOrder);");
                string guardLocal = Local("guard", af.Name);
                Line($"int {guardLocal} = 0;");

                // 引擎在每次谓词求值前把 items 灌进变量表（谓词可以看见已scan到的元素）。
                scope.Push();
                scope.Declare("items", new Sym(listLocal, Flavor.List, ArrayElementTypeName(af)));

                Line("while (true)");
                Open();
                Line($"{contextVar}.Seek(r.Position, r.BitPosition);");
                Line($"{contextVar}.ByteOrder = r.ByteOrder;");
                string? savedContext = _manualContextVar;
                _manualContextVar = contextVar;
                string signal = AsObject(Eval(af.LoopExpression, scope, "r"));
                _manualContextVar = savedContext;
                Line($"if (MSpecCompiledOps.IsTerminationSignal({signal}))");
                Open();
                Line("break;");
                Close();
                Line($"r.Seek({contextVar}.Position, {contextVar}.BitPosition);");
                Line($"if (++{guardLocal} > 100000)");
                Open();
                Line($"throw new InvalidOperationException(\"terminated array '{Escape(af.Name)}' did not terminate after 100000 elements\");");
                Close();
                Line("int before = r.Position;");
                EmitDecodeArrayElement(af, listLocal, scope);
                Line("if (r.Position <= before)");
                Open();
                Line($"throw new InvalidOperationException(\"terminated array '{Escape(af.Name)}' element read consumed no bytes\");");
                Close();
                Close();

                scope.Pop();

                if (capture)
                {
                    Line($"{dictVar}[\"{af.Name}\"] = {listLocal};");
                }

                Declare(
                    scope,
                    af,
                    new Sym(listLocal, Flavor.List, ArrayElementTypeName(af)),
                    declareIntoScope);
            }

            private void EmitDecodeTypeSwitch(TypeSwitchField typeSwitch, Scope scope, string dictVar, bool insideCase, bool capture)
            {
                if (!capture)
                {
                    // 探针模式：switch 内不该出现（帧长类型只有标量字段），出现即说明语料形状超出试点面。
                    throw Unsupported("typeSwitch inside a frame-probe type is not supported by the compiled emitter");
                }

                // 嵌套分层键（引擎 ScopeCaseKey）：外层 switch 写裸 "_type"，
                // case 体内的内层 switch 写 "_type.<判别字段名>[.<…>]"，否则外层身份被顶掉。
                string key = insideCase
                    ? "_type." + string.Join(".", typeSwitch.Discriminators.Select(DiscriminatorKey))
                    : "_type";

                List<TypeSwitchCase> cases = new();
                List<string> conditions = new();
                foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                {
                    if (caseStmt.DiscriminatorValues.Count > typeSwitch.Discriminators.Count)
                    {
                        continue;
                    }

                    cases.Add(caseStmt);
                    conditions.Add(BuildCaseCondition(caseStmt, typeSwitch, scope, "r"));
                }

                int dispatchIndent = _indent;
                CaseBodyBatch batch = new();
                for (int i = 0; i < cases.Count; i++)
                {
                    batch.AddCondition(conditions[i], cases[i]);
                }

                batch.Capture(captured => CaptureCaseBody(dispatchIndent + 1, () =>
                {
                    scope.Push();
                    _localId++;
                    Line($"{dictVar}[\"{key}\"] = \"{captured.Name}\";");
                    string? savedCase = _currentCaseName;
                    _currentCaseName = captured.Name;
                    foreach (FieldDefinition field in captured.Fields)
                    {
                        EmitDecodeField(field, scope, dictVar, insideCase: true, capture: true);
                    }

                    _currentCaseName = savedCase;
                    scope.Pop();
                }));

                EmitTypeSwitchDispatch(batch, dispatchIndent, "ref MSpecCompiledReader r", "ref r");
            }


            private void EmitEncodeMethod(ComplexTypeDefinition def)
            {
                List<Argument> parameters = ParametersOf(def);
                bool needsLastItem = TypeNeedsLastItem(def.Name);
                string sig = ParameterSignature(parameters, forDecode: false, needsLastItem);
                Line($"private static void Enc_{def.Name}(MSpecCompiledWriter w, Dictionary<string, object>? values{sig}, Func<string, object?[], object?>? staticCall)");
                Open();
                Line("values ??= new Dictionary<string, object>();");
                Scope scope = new Scope();
                DeclareParameters(scope, parameters, needsLastItem);
                PushFieldTypes(FieldsOf(def));
                _currentTypeFrames.Add(def.Name);
                PushByteOrderFrame(def);
                // 类型起点（引擎 SerializeContext.CurrentTypeStart 同口径）：编码方向 curPos 相对它。
                string savedStart = Local("wts", def.Name);
                Line($"int {savedStart} = w.CurrentTypeStart;");
                Line("w.SetTypeStart(w.LengthInBytes);");
                _writerInScope = true;
                // 类型级 byteOrder：与解码方向同一条事实（声明了就切、退出时复位）。
                string? typeOrder = EmitByteOrderEnter("w", def);

                if (def is DiscriminatedTypeDefinition dtd)
                {
                    // 引擎 InjectCaseDiscriminatorValues：按 _type **名字**命中 case 后，把该 case 声明的
                    // 判别值注入有效值域（判别字段没有显式给值时用它上线）。这里落成本地变量。
                    InjectCaseDiscriminatorLocals(dtd, scope);
                    PushVirtualScope(dtd.Fields);
                    foreach (FieldDefinition field in dtd.Fields)
                    {
                        EmitEncodeField(field, scope);
                    }

                    PopVirtualScope();
                }
                else if (def is TypeDefinition td)
                {
                    PushVirtualScope(td.Fields);
                    foreach (FieldDefinition field in td.Fields)
                    {
                        EmitEncodeField(field, scope);
                    }

                    PopVirtualScope();
                }
                else if (def is DataIoDefinition dataIo && dataIo.TypeSwitch is not null)
                {
                    // dataIo：体只有一个 typeSwitch（判别值 = 数据类型名，不写线）——
                    // 与引擎 EncodeDataIo（SelectDataIoCase → 逐 case 字段 EncodeField）同源。
                    EmitEncodeField(dataIo.TypeSwitch, scope);
                }
                else
                {
                    throw Unsupported($"type '{def.Name}' of kind {def.GetType().Name} cannot be encoded by the compiled emitter");
                }

                EmitByteOrderExit("w", typeOrder);
                _currentTypeFrames.RemoveAt(_currentTypeFrames.Count - 1);
                _currentByteOrderFrames.RemoveAt(_currentByteOrderFrames.Count - 1);
                _fieldTypeFrames.RemoveAt(_fieldTypeFrames.Count - 1);
                _writerInScope = false;
                Line($"w.SetTypeStart({savedStart});");
                Close();
            }

            private void InjectCaseDiscriminatorLocals(DiscriminatedTypeDefinition def, Scope scope)
            {
                string typeName = Local("caseName", def.Name);
                Line($"string {typeName} = MSpecCompiledOps.GetString(values, \"_type\");");

                TypeSwitchField? typeSwitch = def.Fields.OfType<TypeSwitchField>().FirstOrDefault();
                if (typeSwitch is null)
                {
                    return;
                }

                // 判别值本地变量：先按「values 里有就用 values」初始化，再按命中的 case 补默认值
                // （引擎 InjectCaseDiscriminatorValues：只补 values 里没有的那些判别字段）。
                List<(string Name, string Cs, string Local, Flavor Flavor)> discs = new();
                for (int i = 0; i < typeSwitch.Discriminators.Count; i++)
                {
                    string name = typeSwitch.Discriminators[i].Name;
                    if (scope.Lookup(name) is not null)
                    {
                        continue;
                    }

                    Flavor flavor = Flavor.Numeric;
                    string cs = "long";
                    bool sawBool = false;
                    bool sawString = false;
                    foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                    {
                        if (i >= caseStmt.DiscriminatorValues.Count)
                        {
                            continue;
                        }

                        ExResult? expected = TryEvalConst(caseStmt.DiscriminatorValues[i]);
                        if (expected is null)
                        {
                            continue;
                        }

                        sawBool |= expected.Flavor == Flavor.Bool;
                        sawString |= expected.Flavor == Flavor.String;
                    }

                    if (sawBool && !sawString)
                    {
                        flavor = Flavor.Bool;
                        cs = "bool";
                    }
                    else if (sawString && !sawBool)
                    {
                        flavor = Flavor.String;
                        cs = "string";
                    }

                    string local = Local("inj", name);
                    string fromValues = flavor switch
                    {
                        Flavor.Bool => $"MSpecCompiledOps.ToBool(values[\"{name}\"])",
                        Flavor.String => $"MSpecCompiledOps.GetString(values, \"{name}\")",
                        _ => $"MSpecCompiledOps.ToLong(values[\"{name}\"])"
                    };
                    string fallback = flavor switch
                    {
                        Flavor.Bool => "false",
                        Flavor.String => "string.Empty",
                        _ => "0L"
                    };
                    Line($"{cs} {local} = values.ContainsKey(\"{name}\") ? {fromValues} : {fallback};");
                    discs.Add((name, cs, local, flavor));
                    scope.Declare(name, new Sym(local, flavor));
                    if (ResolveField(name) is ImplicitField)
                    {
                        // implicit 判别字段的这份本地变量只许给「命中 case 后写字段」用，
                        // value 层的 case 条件不得读它（缺值 ≠ 0，见字段声明处的说明）。
                        _injectedImplicitDiscriminatorLocals.Add(local);
                    }
                }

                if (discs.Count == 0)
                {
                    return;
                }

                List<TypeSwitchCase> discriminatorCases = new(typeSwitch.Cases.Count);
                List<string> discriminatorConditions = new(typeSwitch.Cases.Count);
                foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                {
                    discriminatorCases.Add(caseStmt);
                    discriminatorConditions.Add($"{typeName} == \"{caseStmt.Name}\"");
                }

                EmitCaseChain(discriminatorConditions, index =>
                {
                    TypeSwitchCase caseStmt = discriminatorCases[index];
                    for (int i = 0; i < typeSwitch.Discriminators.Count; i++)
                    {
                        string name = typeSwitch.Discriminators[i].Name;
                        (string Name, string Cs, string Local, Flavor Flavor)? disc = discs.Cast<(string, string, string, Flavor)?>().FirstOrDefault(d => d!.Value.Item1 == name);
                        if (disc is null)
                        {
                            continue;
                        }

                        if (i >= caseStmt.DiscriminatorValues.Count || caseStmt.DiscriminatorValues[i] is WildcardExpression)
                        {
                            continue;
                        }

                        ExResult? expected = TryEvalConst(caseStmt.DiscriminatorValues[i]);
                        if (expected is null)
                        {
                            throw Unsupported($"case '{caseStmt.Name}' discriminator '{name}' value is not a compile-time constant");
                        }

                        string literal = disc.Value.Flavor switch
                        {
                            Flavor.Bool => expected.Flavor == Flavor.Bool ? expected.Code : "MSpecExpressionEvaluator.ToBool(" + expected.Code + ")",
                            Flavor.String => expected.Flavor == Flavor.String ? expected.Code : "\"" + Escape(expected.Code.Trim('"')) + "\"",
                            _ => expected.Code
                        };
                        Line($"if (!values.ContainsKey(\"{name}\"))");
                        Open();
                        Line($"{disc.Value.Local} = {literal};");
                        Close();
                    }
                });
            }

            private void EmitEncodeField(FieldDefinition field, Scope scope)
            {
                switch (field)
                {
                    case SimpleField sf:
                        EmitEncodeSimpleField(sf, scope);
                        return;

                    case ConstField cf:
                    {
                        if (cf.Type.IsComplex)
                        {
                            return;
                        }

                        ExResult expected = TryEvalConst(cf.Expected)
                            ?? throw Unsupported($"const field '{cf.Name}' expected value is not a compile-time constant");
                        Line(WriteCall(cf.Type, expected.Code, cf.Attributes, scope: scope));
                        return;
                    }

                    case ImplicitField imf:
                    {
                        ExResult value = Eval(imf.SerializeExpression, scope, null);
                        string local = Local("imp", imf.Name);
                        Line($"long {local} = {AsLong(value)};");
                        scope.Declare(imf.Name, new Sym(local, Flavor.Numeric));
                        Line(WriteCall(imf.Type, local, imf.Attributes, scope: scope));
                        return;
                    }

                    case DiscriminatorField df:
                        EmitEncodeDiscriminatorField(df, scope);
                        return;

                    case VirtualField vf:
                    {
                        ExResult value = Eval(vf.ValueExpression, scope, null);
                        if (IsUnconsumedVirtual(vf.Name))
                        {
                            // 无人消费 ⇒ 不绑死局部量，但初值表达式照旧求值（副作用/校验保留）。
                            // 落 `_ = …` 而不是删掉：删了会改变 `STATIC_CALL` / 断言类初值的可观测行为。
                            Line($"_ = (object?)({AsObject(value)});");
                            return;
                        }

                        string local = Local("virt", vf.Name);
                        Line($"object? {local} = {AsObject(value)};");
                        scope.Declare(vf.Name, new Sym(local, Flavor.Object));
                        return;
                    }

                    case ArrayField af:
                        EmitEncodeArrayField(af, scope);
                        return;

                    case ChecksumField chf:
                    {
                        int width = DataTypeBytes(chf.Type);
                        // 编码方向的 `frame` 是「整帧已写字节」快照（引擎 ApplyPendingChecksums 的
                        // LogicalSnapshot）：回填 lambda 在整帧写完后才执行，w.ToArray() 正是那一刻的
                        // 帧视图（本字段此刻仍是占位零字节 ⇒ 与解码方向的自身清零对称）。
                        string? savedFrame = _frameSnapshotCode;
                        string? savedWire = _wireBytesCode;
                        string? savedCurPos = _frozenCurPosLocal;
                        _frameSnapshotCode = "w.ToArray()";
                        _wireBytesCode = "w.ToArray()";
                        // curPos 在**字段位置**冻结：回填 lambda 在整帧写完后才跑，届时写游标已是帧尾
                        // （引擎 ApplyPendingChecksums 也是先快照变量表、回填时只替换 frame/wireBytes）。
                        string frozenCurPos = Local("chkpos", chf.Name);
                        Line($"int {frozenCurPos} = w.PositionInCurrentType;");
                        _frozenCurPosLocal = frozenCurPos;
                        ExResult expected;
                        try
                        {
                            expected = Eval(chf.ChecksumExpression, scope, null);
                        }
                        finally
                        {
                            _frameSnapshotCode = savedFrame;
                            _wireBytesCode = savedWire;
                            _frozenCurPosLocal = savedCurPos;
                        }
                        if (chf.Type.Base == "string")
                        {
                            // 文本型校验和（例如 4 字符 hex CRC）：占位与回填都按**字符串**字节
                            // （引擎 WriteString 的 UTF8 + 零填充同口径），不能走 ToLong。
                            Line($"w.AddPendingChecksum({width}, () => MSpecCompiledOps.ToFixedStringBytes(MSpecCompiledOps.AsString({AsObject(expected)}), {width}));");
                            return;
                        }

                        // 字段级 byteOrder 覆盖同样适用于**校验和**字段：Turck 的 CRC-16/X-25
                        // 低字节在前（`byteOrder='"LITTLE_ENDIAN"'`），而帧其余部分大端 ——
                        // 回填时若一律用 `w.ByteOrder`（帧级大端），线上两字节会整体反向。
                        string? checksumOrder = FieldByteOrderOverride(chf.Attributes);
                        string orderExpr = checksumOrder is null
                            ? "w.ByteOrder"
                            : $"Transport.MSpec.Runtime.ByteOrder.{checksumOrder}";
                        Line($"w.AddPendingChecksum({width}, () => MSpecCompiledOps.ToFixedBytes(MSpecCompiledOps.ToLong({AsObject(expected)}), {width}, {orderExpr}));");
                        return;
                    }

                    case TypeSwitchField typeSwitch:
                        EmitEncodeTypeSwitch(typeSwitch, scope);
                        return;

                    case EnumField ef:
                    {
                        if (ef.Type.IsComplex && ef.Type.ComplexTypeName is string enumName && _enums.TryGetValue(enumName, out EnumDefinition? enumDef))
                        {
                            // `[enum TransportSize transportSize code]`：成员名 → 线上值要按**值列**（code）反查，
                            // 不是按成员枚举值（上游生成器 writeEnum(E::get<Column>)）。FieldName 为空的两 token
                            // 写法走原通道，逐字节不变。
                            string code = ResolveEncodeValue(ef.Name, ef.Type, scope, ef.Attributes, ef.FieldName);
                            Line(code);
                            return;
                        }

                        string raw = ResolveEncodeValue(ef.Name, ef.Type, scope, ef.Attributes, ef.FieldName);
                        Line(raw);
                        return;
                    }

                    case PaddingField pf:
                    {
                        ExResult times = Eval(pf.TimesPadding, scope, null);
                        ExResult padValue = pf.PaddingValue is null ? new ExResult("0", Flavor.Numeric) : Eval(pf.PaddingValue, scope, null);
                        string loopVar = Local("i", "pad");
                        Line($"for (long {loopVar} = 0; {loopVar} < {AsLong(times)}; {loopVar}++)");
                        Open();
                        // 引擎 EncodePaddingField：`WriteDataType(type, padValue)` —— **不看 encoding**。
                        Line(WriteCall(pf.Type, AsLong(padValue), pf.Attributes, scope: scope));
                        Close();
                        return;
                    }

                    case ReservedField rf:
                    {
                        // 引擎 EncodeReservedField：`WriteDataType(field.Type, expected)` —— **不看 encoding**
                        // （类型级 encoding='"ASCII"' 由 P0-1 下推到每个字段，但 reserved 是填充位，
                        // 线上永远是二进制位/字节；走 ascii 会把 7 位的 reserved 写成 0 个字符并让后续
                        // 位流整体错位 —— open-protocol MID 0002 Rev6 的 `reserved uint 7` 正是这一形态）。
                        ExResult reservedValue = Eval(rf.Expected, scope, null);
                        Line(WriteCall(rf.Type, AsLong(reservedValue), rf.Attributes, scope: scope));
                        return;
                    }

                    case PeekField:
                        // 引擎 EncodeField：peek 只读视图，线上不占字节。
                        return;

                    case OptionalField of:
                        EmitEncodeOptionalField(of, scope);
                        return;

                    case ManualField mf:
                        EmitEncodeManualField(mf, scope);
                        return;

                    case ManualArrayField maf:
                        EmitEncodeManualArrayField(maf, scope);
                        return;

                    case ValidationField:
                    case AbstractField:
                    case StateField:
                        // 引擎 EncodeField 无 validation / abstract / state 分支 → 落 default（不写字节）。
                        return;

                    default:
                        throw Unsupported($"field kind {field.GetType().Name} is not supported by the compiled emitter (encode)");
                }
            }

            /// <summary>
            ///     <c>[optional]</c> 编码 —— 引擎 <c>EncodeOptionalField</c>：值缺失/null ⇒ 只写
            ///     <c>nullBytesHex</c> 标记（若有）；条件不成立 ⇒ 同；成立 ⇒ 按标量 / 枚举 / 复杂子类型写。
            /// </summary>
            private void EmitEncodeOptionalField(OptionalField of, Scope scope)
            {
                string valueLocal = Local("oval", of.Name);
                Line($"values.TryGetValue(\"{of.Name}\", out object? {valueLocal});");
                Line($"if ({valueLocal} is null)");
                Open();
                EmitNullMarkerWrite(of.Attributes);
                Close();
                // 无条件的 [optional]：条件恒真 ⇒ 直接 `else`。写 `else if (true)` 会让紧随其后的
                // `else`（nullBytesHex 兜底）成为不可达代码（CS0162 是代码警告，全仓门禁要求 0）。
                // 语义不变：值非 null ⇒ 写值；值 null 走上面的 `if` 分支写标记（无标记则什么都不写）。
                bool unconditional = of.Condition is null;
                if (unconditional)
                {
                    Line("else");
                }
                else
                {
                    Line($"else if ({AsBool(Eval(of.Condition!, scope, null))})");
                }

                Open();
                if (of.Type.IsComplex && of.Type.ComplexTypeName is string enumName && _enums.TryGetValue(enumName, out EnumDefinition? enumDef))
                {
                    if (IsStringBaseEnum(enumDef))
                    {
                        // 字符串基枚举：成员名 → 线上定宽文本。引擎 EncodeOptionalField 的枚举分支同样先
                        // ResolveEnumWireValue（string 基 → 成员的文本），再走 WriteDataType 的 "string" 分支
                        // （UTF8 → 零填充/截断到 W/8 字节）；非字符串值先 ToLong 再落成十进制文本。
                        string swire = Local("oswire", of.Name);
                        Line($"string {swire} = {valueLocal} is string {swire}s ? {EnumWireStrLookupCall(enumDef.Name, $"{swire}s")} : MSpecExpressionEvaluator.ToLong({valueLocal}).ToString(System.Globalization.CultureInfo.InvariantCulture);");
                        Line(WriteCall(enumDef.BaseType!, swire, of.Attributes, scope: scope));
                    }
                    else
                    {
                        string raw = Local("oraw", of.Name);
                        Line($"long {raw} = {valueLocal} is string {raw}s ? {EnumWireLookupCall(enumDef.Name, $"{raw}s")} : MSpecExpressionEvaluator.ToLong({valueLocal});");
                        Line(WriteCall(enumDef.BaseType!, raw, of.Attributes, scope: scope));
                    }
                }
                else if (of.Type.IsComplex)
                {
                    Line($"if ({valueLocal} is Dictionary<string, object> {valueLocal}d)");
                    Open();
                    string args = NestedArgs(of.Type, scope, null, forDecode: false);
                    Line($"Enc_{of.Type.ComplexTypeName}(w, {valueLocal}d{args});");
                    Close();
                }
                else
                {
                    Line(WriteCall(of.Type, valueLocal, of.Attributes, valueIsObject: true, scope: scope));
                }

                Close();
                if (!unconditional)
                {
                    Line("else");
                    Open();
                    EmitNullMarkerWrite(of.Attributes);
                    Close();
                }
            }

            /// <summary><c>nullBytesHex</c> 标记写入（引擎 <c>GetNullBytesHex</c> + 条件分支同型）。</summary>
            private void EmitNullMarkerWrite(List<MSpecAttribute> attributes)
            {
                if (TryGetNullBytesHex(attributes) is not byte[] nullBytes)
                {
                    return;
                }

                Line($"w.WriteBytes(new byte[] {{ {string.Join(", ", nullBytes.Select(b => "0x" + b.ToString("X2", CultureInfo.InvariantCulture)))} }});");
            }

            /// <summary>
            ///     <c>[manual]</c> 编码 —— 引擎 <c>EncodeManualField</c>：处理器拿活的写上下文
            ///     （<c>writeBuffer</c>）、字段值（<c>_value</c>）与 <c>_type.encoding</c>，自己写字节；
            ///     写完后整段拷进生成代码的写缓冲。
            /// </summary>
            private void EmitEncodeManualField(ManualField mf, Scope scope)
            {
                // 🔴 没有 STATIC_CALL 处理器时必须 fail-loud（与解码方向同口径）：否则该字段
                //    一个字节都不写、帧长缩水，接收方按错位解析 —— 静默坏帧比异常更难发现。
                Line("if (staticCall is null)");
                Open();
                Line($"throw new NotSupportedException(\"manual field '{Escape(mf.Name)}' requires a STATIC_CALL handler\");");
                Close();
                string contextVar = Local("mwctx", mf.Name);
                Line($"Transport.MSpec.Runtime.SerializeContext {contextVar} = MSpecCompiledOps.CreateSerializeContext(w.ByteOrder);");

                // 写侧声明类型通道（与引擎 EncodeManualField 同义）：处理器只拿得到裸成员名，
                // 枚举类型名已被引擎的「成员名字符串」表示擦除 —— 声明类型名随**本字段的**写上下文
                // 交给处理器（宿主 codec 的枚举名→raw 反查据此选声明表）。上下文是本字段私有的，
                // 不存在跨字段泄漏，故无需引擎那样的存旧/复原。
                if (mf.Type.IsComplex)
                {
                    Line($"MSpecCompiledOps.SetVariable({contextVar}, MSpecCompiledKeys.DeclaredEnumTypeVariable, \"{Escape(mf.Type.ComplexTypeName!)}\");");
                }

                string valueExpr = $"MSpecCompiledOps.Get(values, \"{mf.Name}\")";
                string? savedContext = _manualContextVar;
                string? savedValue = _manualValueExpr;
                _manualContextVar = contextVar;
                _manualValueExpr = valueExpr;
                ExResult result = Eval(mf.SerializeExpression, scope, null);
                _manualContextVar = savedContext;
                _manualValueExpr = savedValue;
                Line($"{AsObject(result)};");
                Line($"MSpecCompiledOps.WriteSerializeContext(w, {contextVar});");
            }

            /// <summary>
            ///     <c>[manualArray]</c> 编码 —— 引擎 <c>EncodeManualArrayField</c>：值缺失/null ⇒ 不写；
            ///     否则逐个元素交给处理器（循环类型在编码方向不参与判据 —— 引擎 <c>EncodeArrayField</c> 同型）。
            /// </summary>
            private void EmitEncodeManualArrayField(ManualArrayField maf, Scope scope)
            {
                string arrayLocal = Local("marr", maf.Name);
                Line($"if (values.TryGetValue(\"{maf.Name}\", out object? {arrayLocal}Obj) && {arrayLocal}Obj is not null)");
                Open();
                string itemLocal = Local("mit", maf.Name);
                Line($"foreach (object? {itemLocal} in (System.Collections.IEnumerable){arrayLocal}Obj)");
                Open();
                string contextVar = Local("mwctx", maf.Name);
                Line($"Transport.MSpec.Runtime.SerializeContext {contextVar} = MSpecCompiledOps.CreateSerializeContext(w.ByteOrder);");
                string? savedContext = _manualContextVar;
                string? savedValue = _manualValueExpr;
                _manualContextVar = contextVar;
                _manualValueExpr = itemLocal;
                ExResult result = Eval(maf.SerializeExpression, scope, null);
                _manualContextVar = savedContext;
                _manualValueExpr = savedValue;
                Line($"{AsObject(result)};");
                Line($"MSpecCompiledOps.WriteSerializeContext(w, {contextVar});");
                Close();
                Close();
            }

            /// <summary>
            ///     判别字段的编码：**值缺失时从 <c>_type</c> 命中的 case 注入**。
            /// </summary>
            /// <remarks>
            ///     <para>
            ///         引擎 <c>InjectCaseDiscriminatorValues</c> 的口径：调用方只给
            ///         <c>_type=PpiShortFrame</c> 而不给 <c>frameType</c> 时，判别字节仍要按该 case
            ///         的线上值写出（PPI 短帧的 <c>0x10</c>）。少这条，整帧会短一个字节 —— 首轮实测
            ///         PPI 确认帧编出 5 字节（应为 6），28 条 PPI 测试红。
            ///     </para>
            ///     <para>
            ///         case 名 → 常量判别值映射发射成 <c>Disc_&lt;类型&gt;_&lt;字段&gt;(caseName)</c>，
            ///         通配 case 与「表外 case 名」一律返回 <c>null</c> ⇒ 不写（与引擎「没命中就不注入」同）。
            ///     </para>
            /// </remarks>
            private void EmitEncodeDiscriminatorField(DiscriminatorField df, Scope scope)
            {
                TypeSwitchField? typeSwitch = null;
                string typeName = _currentTypeFrames.Count > 0 ? _currentTypeFrames[^1] : string.Empty;
                if (typeName.Length > 0
                    && _types.TryGetValue(typeName, out ComplexTypeDefinition? enclosing)
                    && enclosing is DiscriminatedTypeDefinition)
                {
                    foreach (FieldDefinition field in FieldsOf(enclosing))
                    {
                        if (field is TypeSwitchField candidate)
                        {
                            typeSwitch = candidate;
                            break;
                        }
                    }
                }

                int index = typeSwitch is null ? -1 : typeSwitch.Discriminators.FindIndex(d => d.Name == df.Name);
                if (typeSwitch is null || index < 0)
                {
                    string plain = ResolveEncodeValue(df.Name, df.Type, scope, df.Attributes);
                    if (plain.Length > 0)
                    {
                        Line(plain);
                    }

                    return;
                }

                string method = "Disc_" + Sanitize(typeName) + "_" + Sanitize(df.Name);
                if (_emittedDiscriminators.Add(method))
                {
                    _pendingDiscriminators.Add((method, typeSwitch, index));
                }

                string any = Local("discany", df.Name);
                string raw = Local("discraw", df.Name);
                Line($"object? {any} = values.TryGetValue(\"{df.Name}\", out object? {raw}) ? {raw} : {method}(MSpecCompiledOps.GetString(values, \"_type\"));");
                bool enumDiscriminator = df.Type.IsComplex
                    && df.Type.ComplexTypeName is string enumName
                    && _enums.TryGetValue(enumName, out EnumDefinition? enumDef);
                if (enumDiscriminator)
                {
                    // 枚举型判别字段：**** 有值才写 ****（引擎 EncodeDiscriminatorField 的枚举分支同一判据：
                    // `if (values.TryGetValue(...))` 才 WriteDataType，缺席时**一个字节都不写**）。
                    Line($"if ({any} is not null)");
                    Open();
                    // 成员名 → 线上值（与 ResolveEncodeValue 的枚举分支同口径）。
                    EnumDefinition discEnumDef = _enums[df.Type.ComplexTypeName!];
                    if (IsStringBaseEnum(discEnumDef))
                    {
                        // 字符串基枚举判别字段：线上值是**文本**（引擎 EncodeDiscriminatorField 的枚举分支
                        // 同样走 ResolveEnumWireValue → WriteDataType 的 "string" 分支）。
                        string swire = Local("discswire", df.Name);
                        Line($"string {swire} = {any} is string {swire}s ? {EnumWireStrLookupCall(discEnumDef.Name, $"{swire}s")} : MSpecExpressionEvaluator.ToLong({any}).ToString(System.Globalization.CultureInfo.InvariantCulture);");
                        Line(WriteCall(discEnumDef.BaseType!, swire, df.Attributes, scope: scope));
                    }
                    else
                    {
                        string wire = Local("discwire", df.Name);
                        Line($"long {wire} = {any} is string {wire}s ? (long){EnumWireLookupCall(discEnumDef.Name, $"{wire}s")} : MSpecExpressionEvaluator.ToLong({any});");
                        Line(WriteCall(discEnumDef.BaseType!, wire, df.Attributes, scope: scope));
                    }
                    Close();
                }
                else
                {
                    // 🔴 **标量**判别字段必须**无条件**写：引擎 EncodeDiscriminatorField 的标量分支
                    // 明确 `else { WriteDataType(…, 0L); }`（「Default to 0/false if not provided」）。
                    // 缺席就跳过会让整帧后续字段前移一个字段宽 —— 实测某根类型的最小请求
                    // 编码出 `81 00 06`（3 字节）而不是 `81 00 00 04`，设备层 FrameReader 直接死等。
                    if (df.Type.DataType is MSpecDataType stringDiscriminator
                        && stringDiscriminator.Base is "string" or "vstring")
                    {
                        // 字符串型标量判别字段（`[discriminator string 24 messageType]`，opc-manual L49）：
                        // 线上是**文本**，引擎标量分支就是 `WriteDataType(type, value)` —— 解码出来的值
                        // 也是文本（"HEL"）。走 ToLong 会直接 FormatException（实测）。
                        string textLocal = Local("discstr", df.Name);
                        Line($"object? {textLocal} = {any} ?? (object?)0L;");
                        Line(WriteCall(stringDiscriminator, textLocal, df.Attributes, valueIsObject: true, scope: scope));
                    }
                    else
                    {
                        string valueLocal = Local("discval", df.Name);
                        Line($"long {valueLocal} = {any} is null ? 0L : MSpecExpressionEvaluator.ToLong({any});");
                        Line(WriteCall(df.Type.DataType!, valueLocal, df.Attributes, scope: scope));
                    }
                }

                // 作用域里给一个**有类型**的本地：后续 case 匹配是 `disc == 16L` 这种数值比较，
                // 给 object 会 CS0019（首轮实测）。枚举型判别值按成员名（字符串）承载，与解码侧同口径。
                string typed = Local("disc", df.Name);
                if (enumDiscriminator)
                {
                    Line($"string {typed} = MSpecCompiledOps.AsString({any});");
                    scope.Declare(df.Name, new Sym(typed, Flavor.String));
                }
                else
                {
                    string csType = CsTypeFor(df.Type).TrimEnd('?');
                    string conversion = csType switch
                    {
                        "bool" => $"MSpecExpressionEvaluator.ToBool({any})",
                        "string" => $"MSpecCompiledOps.AsString({any})",
                        _ => $"({csType})MSpecExpressionEvaluator.ToLong({any})"
                    };
                    Line($"{csType} {typed} = {conversion};");
                    scope.Declare(df.Name, new Sym(typed, FlavorOf(df.Type)));
                }
            }

            /// <summary>发射 <c>Disc_&lt;类型&gt;_&lt;字段&gt;(caseName)</c>：case 名 → 常量判别值。</summary>
            private void EmitDiscriminatorTable(string method, TypeSwitchField typeSwitch, int index)
            {
                Line($"private static object? {method}(string caseName)");
                Open();
                Line("switch (caseName)");
                Open();
                foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                {
                    if (index >= caseStmt.DiscriminatorValues.Count
                        || caseStmt.DiscriminatorValues[index] is WildcardExpression)
                    {
                        continue;
                    }

                    ExResult? value = TryEvalConst(caseStmt.DiscriminatorValues[index]);
                    if (value is null)
                    {
                        continue;
                    }

                    Line($"case \"{caseStmt.Name}\": return {AsObject(value)};");
                }

                Line("default: return null;");
                Close();
                Close();
            }

            private string ResolveEncodeValue(
                string name,
                TypeReference type,
                Scope scope,
                List<MSpecAttribute> attributes,
                string? column = null)
            {
                if (type.IsComplex)
                {
                    if (_enums.TryGetValue(type.ComplexTypeName!, out EnumDefinition? enumDef))
                    {
                        // 枚举：成员名 → 线上值；数字原样。缺失即不写（与引擎同）。
                        string raw = Local("raw", name);
                        if (IsStringBaseEnum(enumDef))
                        {
                            // 字符串基枚举：线上值是**文本**（引擎 ResolveEnumWireValue 的 string 分支）；
                            // 非字符串值先 ToLong、再由 WriteDataType 的 "string" 分支落成十进制文本。
                            string strBody = $"values.TryGetValue(\"{name}\", out object? {raw}) ? (object?)({raw} is string {raw}s ? {EnumWireStrLookupCall(enumDef.Name, $"{raw}s")} : MSpecExpressionEvaluator.ToLong({raw}).ToString(System.Globalization.CultureInfo.InvariantCulture)) : null";
                            string strLocal = Local("enums", name);
                            Line($"object? {strLocal} = {strBody};");
                            Line($"if ({strLocal} is not null)");
                            Open();
                            Line(WriteCall(enumDef.BaseType!, strLocal, attributes, valueIsObject: true, scope: scope));
                            Close();
                            return string.Empty;
                        }

                        // `[enum X name column]` 的成员名 → 线上字节必须过**值列**（上游生成器
                        // `writeEnum(E::get<Column>)`）：WORD 的枚举值 0x03、code 列 0x04 ⇒ 按值写会错一字节。
                        // EnumProp_ 未命中（成员无该列 / 成员不存在）时回落到按枚举值的 EnumWire_，
                        // 与引擎 `byField ?? ResolveEnumValueToRaw(…)` 同口径。
                        int columnIndex = string.IsNullOrEmpty(column) ? -1 : enumDef.Parameters.FindIndex(p => p.Name == column);
                        string wireExpr;
                        if (columnIndex >= 0)
                        {
                            string propertyMethod = EnsureEnumProperty(enumDef, column!)
                                ?? throw Unsupported($"enum '{enumDef.Name}' has no column '{column}'");
                            string byValue = EnumWireLookupCall(enumDef.Name, $"{raw}s");
                            wireExpr = $"MSpecCompiledOps.ToLong({propertyMethod}({raw}s) ?? (object?){byValue})";
                        }
                        else
                        {
                            wireExpr = $"(long){EnumWireLookupCall(enumDef.Name, $"{raw}s")}";
                        }
                        string body = $"values.TryGetValue(\"{name}\", out object? {raw}) ? (object?)({raw} is string {raw}s ? {wireExpr} : MSpecExpressionEvaluator.ToLong({raw})) : null";
                        string local = Local("enum", name);
                        Line($"object? {local} = {body};");
                        Line($"if ({local} is not null)");
                        Open();
                        Line(WriteCall(enumDef.BaseType!, local, attributes, valueIsObject: true, scope: scope));
                        Close();
                        return string.Empty;
                    }

                    // 复杂子类型：_type 驱动的递归编码。
                    string dictLocal = Local("sub", name);
                    Line($"if (values.TryGetValue(\"{name}\", out object? {dictLocal}Obj) && {dictLocal}Obj is Dictionary<string, object> {dictLocal})");
                    Open();
                    if (scope.Lookup(name) is not null)
                    {
                        throw Unsupported($"nested field '{name}' shadows a scope variable");
                    }

                    string args = NestedArgs(type, scope, null, forDecode: false);
                    string? dynamicOrder = DynamicByteOrder(attributes, scope, null);
                    if (dynamicOrder is not null)
                    {
                        // 运行期序：切序 → 子类型编码（沿用 writer 当前序）→ 复位。
                        string savedOrder = Local("bo", name);
                        Line($"Transport.MSpec.Runtime.ByteOrder {savedOrder} = w.ByteOrder;");
                        Line($"w.ByteOrder = MSpecCompiledOps.ParseByteOrder({dynamicOrder});");
                        Line($"Enc_{type.ComplexTypeName}(w, {dictLocal}{args});");
                        Line($"w.ByteOrder = {savedOrder};");
                    }
                    else
                    {
                        Line($"Enc_{type.ComplexTypeName}(w, {dictLocal}{args});");
                    }
                    Close();
                    return string.Empty;
                }

                // 标量：缺失即不写（引擎 EncodeSimpleField 的行为）。
                string scalarLocal = Local("val", name);
                Line($"if (values.TryGetValue(\"{name}\", out object? {scalarLocal}))");
                Open();
                Line(WriteCall(type.DataType!, scalarLocal, attributes, scope: scope));
                Close();
                return string.Empty;
            }

            private void EmitEncodeSimpleField(SimpleField sf, Scope scope)
            {
                if (sf.Type.IsComplex
                    && !(sf.Type.ComplexTypeName is string enumName && _enums.ContainsKey(enumName))
                    && MSpecFramePlane.HasAttribute(sf.Attributes, MSpecFramePlane.StuffAttributeName))
                {
                    if (!TryGetStuffedSegmentSpec(sf, out byte escape, out _))
                    {
                        return;
                    }

                    EmitEncodeStuffedSegment(sf, escape, scope);
                    return;
                }

                string code = ResolveEncodeValue(sf.Name, sf.Type, scope, sf.Attributes);
                if (code.Length > 0)
                {
                    Line(code);
                }
            }

            /// <summary>
            ///     填充段编码 —— 逐句镜像引擎 <c>EncodeStuffedSegmentField</c>：
            ///     段按引用类型序列化到**独立子缓冲**（保持父的字节序）→ 段内延迟校验和先回填 →
            ///     整段按「每遇 <paramref name="escape" /> 再补一个」上线 → 段字节发布到作用域
            ///     （<c>&lt;字段名&gt;Bytes</c>，后随 <c>[checksum]</c> 表达式要用）。
            /// </summary>
            /// <remarks>
            ///     值缺失时引擎「不写字节」也不发布变量 —— 语料里的 <c>&lt;字段名&gt;Bytes</c> 标识符于是退化成
            ///     它自己的名字字符串。这里用同样的初值（名字字符串）复刻那条口径：后随校验和表达式拿到的
            ///     仍是名字字符串，而不是一个凭空造出来的空段。
            /// </remarks>
            private void EmitEncodeStuffedSegment(SimpleField sf, byte escape, Scope scope)
            {
                string bytesLocal = Local("segBytes", sf.Name);
                string rawLocal = Local("segRaw", sf.Name);
                string dictLocal = Local("segDict", sf.Name);
                Line($"object? {bytesLocal} = \"{Escape(SegmentBytesSuffix(sf.Name))}\";");
                Line($"if (values.TryGetValue(\"{Escape(sf.Name)}\", out object? {rawLocal}) && {rawLocal} is Dictionary<string, object> {dictLocal})");
                Open();
                string childWriter = Local("segWriter", sf.Name);
                string logical = Local("segLogical", sf.Name);
                Line($"MSpecCompiledWriter {childWriter} = new(64);");
                Line($"{childWriter}.ByteOrder = w.ByteOrder;");
                string args = NestedArgs(sf.Type, scope, null, forDecode: false);
                Line($"Enc_{sf.Type.ComplexTypeName}({childWriter}, {dictLocal}{args});");
                Line($"{childWriter}.ApplyPendingChecksums();");
                Line($"byte[] {logical} = {childWriter}.ToArray();");
                Line($"MSpecCompiledOps.WriteEscapedSegment(w, {logical}, 0x{escape:X2});");
                Line($"{bytesLocal} = {logical};");
                Close();
                scope.Declare(SegmentBytesSuffix(sf.Name), new Sym(bytesLocal, Flavor.Object));
            }

            private void EmitEncodeArrayField(ArrayField af, Scope scope)
            {
                // terminated / count / length 在**编码方向同型**：引擎 EncodeArrayField 不区分循环类型，
                // 只按供给的值逐元素写出（终止符是解码侧的判据，不参与编码）。
                string arrayLocal = Local("arr", af.Name);
                Line($"if (values.TryGetValue(\"{af.Name}\", out object? {arrayLocal}Obj) && {arrayLocal}Obj is not null)");
                Open();
                // 枚举元素 = 枚举标量：成员名 → 线上值（数值 → 原样），再按基类型写一格。
                // 与同文件里普通 `[simple <枚举>]` 字段的编码通道同源（EnumWire_ / EnumWireStr_）。
                if (af.Type.IsComplex
                    && TryResolveEnum(af.Type, out EnumDefinition elementEnum)
                    && elementEnum.BaseType is not null)
                {
                    string enumItemLocal = Local("eit", af.Name);
                    string enumSeqLocal = Local("eseq", af.Name);
                    Line($"if ({arrayLocal}Obj is System.Collections.IEnumerable {enumSeqLocal})");
                    Open();
                    Line($"foreach (object? {enumItemLocal} in {enumSeqLocal})");
                    Open();
                    if (IsStringBaseEnum(elementEnum))
                    {
                        // 字符串基枚举：线上值是文本；非字符串值走引擎同款 ToLong → 十进制文本。
                        string enumTextLocal = Local("ewire", af.Name);
                        Line($"string {enumTextLocal} = {enumItemLocal} is string {enumTextLocal}s ? {EnumWireStrLookupCall(elementEnum.Name, $"{enumTextLocal}s")} : MSpecExpressionEvaluator.ToLong({enumItemLocal}).ToString(System.Globalization.CultureInfo.InvariantCulture);");
                        Line(WriteCall(elementEnum.BaseType, enumTextLocal, af.Attributes, scope: scope));
                    }
                    else
                    {
                        string enumRawLocal = Local("ewire", af.Name);
                        Line($"long {enumRawLocal} = {enumItemLocal} is string {enumRawLocal}s ? {EnumWireLookupCall(elementEnum.Name, $"{enumRawLocal}s")} : MSpecExpressionEvaluator.ToLong({enumItemLocal});");
                        Line(WriteCall(elementEnum.BaseType, enumRawLocal, af.Attributes, scope: scope));
                    }

                    Close();
                    Close();
                    Close();
                    return;
                }

                if (af.Type.IsComplex)
                {
                    // 引擎 InjectLastItem（编码方向同）：count 循环的复杂元素按「末元素」标记。
                    string itemLocal = Local("it", af.Name);
                    string indexLocal2 = Local("ei", af.Name);
                    string totalLocal = Local("ec", af.Name);
                    Line($"long {totalLocal} = MSpecCompiledOps.Count({arrayLocal}Obj);");
                    Line($"long {indexLocal2} = 0;");
                    Line($"foreach (object? {itemLocal} in (System.Collections.IEnumerable){arrayLocal}Obj)");
                    Open();
                    Line($"if ({itemLocal} is Dictionary<string, object> {itemLocal}d)");
                    Open();
                    string lastItemLocal = Local("lastItem", af.Name);
                    Line($"bool {lastItemLocal} = {indexLocal2} == {totalLocal} - 1;");
                    scope.Push();
                    scope.Declare("_lastItem", new Sym(lastItemLocal, Flavor.Bool));
                    string args = NestedArgs(af.Type, scope, null, forDecode: false);
                    scope.Pop();
                    Line($"Enc_{af.Type.ComplexTypeName}(w, {itemLocal}d{args});");
                    Close();
                    Line($"{indexLocal2}++;");
                    Close();
                    Close();
                    return;
                }

                string bytesLocal = Local("bytes", af.Name);
                string enumerableLocal = Local("seq", af.Name);
                string elementLocal = Local("b", af.Name);
                Line($"if ({arrayLocal}Obj is byte[] {bytesLocal})");
                Open();
                string indexLocal = Local("bi", af.Name);
                Line($"for (int {indexLocal} = 0; {indexLocal} < {bytesLocal}.Length; {indexLocal}++)");
                Open();
                Line(WriteCall(af.Type.DataType!, $"{bytesLocal}[{indexLocal}]", af.Attributes, scope: scope));
                Close();
                Close();
                Line($"else if ({arrayLocal}Obj is System.Collections.IEnumerable {enumerableLocal})");
                Open();
                Line($"foreach (object? {elementLocal} in {enumerableLocal})");
                Open();
                // 🔴 引擎 EncodeArrayField 逐元素 `WriteDataType(type, item)` —— **不看 encoding**
                // （类型级 encoding='"ASCII"' 也铺到数组字段上，但元素是二进制写；open-protocol
                //  MID 0011 的 `[array uint 24 parameters]` 正是这一形态）。
                Line(WriteCall(af.Type.DataType!, elementLocal ?? "null", af.Attributes, scope: scope));
                Close();
                Close();
                Close();
            }

            private void EmitEncodeTypeSwitch(TypeSwitchField typeSwitch, Scope scope)
            {
                string caseNameLocal = Local("ts", typeSwitch.Discriminators.Count.ToString(CultureInfo.InvariantCulture));
                Line($"string {caseNameLocal} = MSpecCompiledOps.GetString(values, \"_type\");");
                string scopedKey = "_type." + string.Join(".", typeSwitch.Discriminators.Select(DiscriminatorKey));
                string scopedLocal = Local("scoped", typeSwitch.Discriminators.Count.ToString(CultureInfo.InvariantCulture));
                Line($"string {scopedLocal} = MSpecCompiledOps.GetString(values, \"{scopedKey}\");");

                // 三层选择与引擎 SelectTypeSwitchCase 同序：① 裸 _type 名字 ② 分层键 ③ 判别值匹配。
                int dispatchIndent = _indent;
                CaseBodyBatch batch = new();
                foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                {
                    batch.AddCondition($"{caseNameLocal} == \"{caseStmt.Name}\"", caseStmt);
                }

                foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                {
                    batch.AddCondition($"{scopedLocal} == \"{caseStmt.Name}\"", caseStmt);
                }

                foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                {
                    batch.AddCondition(BuildCaseCondition(caseStmt, typeSwitch, scope, null), caseStmt);
                }

                batch.Capture(captured => CaptureCaseBody(dispatchIndent + 1, () =>
                {
                    scope.Push();
                    PushFieldTypes(captured.Fields);
                    // 案例体是父方法里的**内联块**：案例内的死 virtual 同样是死局部（G-C 同一条口径）。
                    PushVirtualScope(captured.Fields);
                    string? savedCase = _currentCaseName;
                    _currentCaseName = captured.Name;
                    foreach (FieldDefinition field in captured.Fields)
                    {
                        EmitEncodeField(field, scope);
                    }

                    PopVirtualScope();
                    _currentCaseName = savedCase;
                    _fieldTypeFrames.RemoveAt(_fieldTypeFrames.Count - 1);
                    scope.Pop();
                }));

                EmitTypeSwitchDispatch(batch, dispatchIndent, null, null);
            }

            // 结构长度（bits）

            private void EmitLenMethod(ComplexTypeDefinition def)
            {
                List<Argument> parameters = ParametersOf(def);
                bool needsLastItem = TypeNeedsLastItem(def.Name);
                string sig = ParameterSignature(parameters, forDecode: true, needsLastItem);
                // staticCall 必须进 Len_：结构长度里可以有 STATIC_CALL（某语料的
                // `ARRAY_SIZE_IN_BYTES`/`lengthInBytes` 走的就是这块），而长度求值本身也是
                // Enc_/Len_ 的调用面 —— 少了它，带 STATIC_CALL 的长度表达式生成期就 CS0103。
                Line($"private static long Len_{def.Name}(Dictionary<string, object>? values{sig}, Func<string, object?[], object?>? staticCall)");
                Open();

                // 长度走查这条路对**部分形状**无法建模（无长度表达式的 vstring、optional varLenUint32 等）：
                // 这些形状的解码 / 编码本身是可建模的（Decode/Encode 正常发射），只有「结构长度」没有定义。
                // 因此这里不再让整份语料发射失败 —— 生成本类型的 Len_ 为一个**运行时显式失败**的桩，
                // 消息与生成期拒绝完全一致。真正的长度调用方（外层 Len_ / 长度表达式）一撞就炸，
                // 不会静默错报宽度；不调长度的语料（文本介质 root、纯解码用例）则照常工作。
                int bodyMark = _sb.Length;
                int indentMark = _indent;
                int typeFrameMark = _currentTypeFrames.Count;
                int fieldTypeMark = _fieldTypeFrames.Count;
                try
                {
                    Line("values ??= new Dictionary<string, object>();");
                    Scope scope = new Scope();
                    DeclareParameters(scope, parameters, needsLastItem);
                    PushFieldTypes(FieldsOf(def));
                    _currentTypeFrames.Add(def.Name);
                    Line("long bits = 0;");

                    if (def is TypeDefinition td)
                    {
                        EmitLenFields(td.Fields, scope, injectImplicit: true);
                    }
                    else if (def is DiscriminatedTypeDefinition dtd)
                    {
                        foreach (FieldDefinition field in dtd.Fields)
                        {
                            if (field is TypeSwitchField typeSwitch)
                            {
                                EmitLenTypeSwitch(typeSwitch, scope, injectImplicit: true);
                                continue;
                            }

                            EmitLenField(field, scope, injectImplicit: true);
                        }
                    }
                    else if (def is DataIoDefinition dataIo && dataIo.TypeSwitch is not null)
                    {
                        // dataIo 的结构长度 = 选中 case 的字段宽度和（引擎 ComputeStructuralLengthInBits 的 dataIo 分支同口径；
                        // E1 契约：判别值走 MatchesCase，case 名不参与判定，声明的长度与实际字节不可能落到不同 case）。
                        EmitLenTypeSwitch(dataIo.TypeSwitch, scope, injectImplicit: true);
                    }
                    else
                    {
                        throw Unsupported($"type '{def.Name}' of kind {def.GetType().Name} cannot be measured by the compiled emitter");
                    }

                    Line("return bits;");
                }
                catch (NotSupportedException ex)
                {
                    // 半成品回滚（同 EmitProbeMethod 的处置）：只留桩，残缺方法体不能进生成文件。
                    _sb.Length = bodyMark;
                    _indent = indentMark;
                    if (_currentTypeFrames.Count > typeFrameMark)
                    {
                        _currentTypeFrames.RemoveRange(typeFrameMark, _currentTypeFrames.Count - typeFrameMark);
                    }

                    if (_fieldTypeFrames.Count > fieldTypeMark)
                    {
                        _fieldTypeFrames.RemoveRange(fieldTypeMark, _fieldTypeFrames.Count - fieldTypeMark);
                    }

                    _notes.Add($"structural length of '{def.Name}' is not modelled: {ex.Message}");
                    string lenMessage = $"type '{def.Name}': structural length is not modelled by the compiled emitter — {ex.Message}";
                    Line($"throw new NotSupportedException(\"{Escape(lenMessage)}\");");
                }

                if (_currentTypeFrames.Count > typeFrameMark)
                {
                    _currentTypeFrames.RemoveRange(typeFrameMark, _currentTypeFrames.Count - typeFrameMark);
                }

                if (_fieldTypeFrames.Count > fieldTypeMark)
                {
                    _fieldTypeFrames.RemoveRange(fieldTypeMark, _fieldTypeFrames.Count - fieldTypeMark);
                }

                Close();
            }

            private void EmitLenFields(List<FieldDefinition> fields, Scope scope, bool injectImplicit)
            {
                foreach (FieldDefinition field in fields)
                {
                    if (field is TypeSwitchField typeSwitch)
                    {
                        EmitLenTypeSwitch(typeSwitch, scope, injectImplicit);
                        continue;
                    }

                    EmitLenField(field, scope, injectImplicit);
                }
            }

            private void EmitLenTypeSwitch(TypeSwitchField typeSwitch, Scope scope, bool injectImplicit)
            {
                string caseNameLocal = Local("lts", typeSwitch.Discriminators.Count.ToString(CultureInfo.InvariantCulture));
                Line($"string {caseNameLocal} = MSpecCompiledOps.GetString(values, \"_type\");");
                string scopedKey = "_type." + string.Join(".", typeSwitch.Discriminators.Select(DiscriminatorKey));
                string scopedLocal = Local("lscoped", typeSwitch.Discriminators.Count.ToString(CultureInfo.InvariantCulture));
                Line($"string {scopedLocal} = MSpecCompiledOps.GetString(values, \"{scopedKey}\");");

                List<string> conditions = new();
                List<TypeSwitchCase> cases = new();
                foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                {
                    conditions.Add($"{caseNameLocal} == \"{caseStmt.Name}\"");
                    cases.Add(caseStmt);
                }

                foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                {
                    conditions.Add($"{scopedLocal} == \"{caseStmt.Name}\"");
                    cases.Add(caseStmt);
                }

                foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                {
                    conditions.Add(BuildCaseCondition(caseStmt, typeSwitch, scope, null));
                    cases.Add(caseStmt);
                }

                int dispatchIndent = _indent;
                CaseBodyBatch batch = new();
                for (int i = 0; i < cases.Count; i++)
                {
                    batch.AddCondition(conditions[i], cases[i]);
                }

                batch.Capture(captured => CaptureCaseBody(dispatchIndent + 1, () =>
                {
                    scope.Push();
                    PushFieldTypes(captured.Fields);
                    EmitLenFields(captured.Fields, scope, injectImplicit);
                    _fieldTypeFrames.RemoveAt(_fieldTypeFrames.Count - 1);
                    scope.Pop();
                }));

                EmitTypeSwitchDispatch(batch, dispatchIndent, null, null);
            }

            /// <summary>
            ///     把一个 typeSwitch 的**全部案例体**发成紧邻的局部函数，主方法只留判别式 + 分派。
            /// </summary>
            /// <remarks>
            ///     <para>
            ///         🔴 为什么不发成独立的 <c>private static</c> 方法：案例体引用的是**外层局部**
            ///         （<c>virt*</c> 派生值、前面字段解出来的字典/标量、<c>d</c>、<c>values</c>），
            ///         而 <see cref="Sym" /> 只记 C# 表达式文本、不记声明类型，逐个反推形参类型必错。
            ///         局部函数由编译器把被捕获的局部搬进一个 by-ref 显示类、函数体留在自己那一帧 ——
            ///         栈帧切开了，语义一字不改（含 <c>ref</c> 形参的读写回写）。
            ///     </para>
            ///     <para>
            ///         拆分开关按**整个 switch 的案例体总行数**判（<see cref="CaseBodySplitLineThreshold" />）：
            ///         小 switch 保持内联 ⇒ 生成物逐字不变；只有几百个案例体挤在一个方法里的巨型 switch
            ///         才拆。案例体顶层若含 <c>break/continue/return/goto/yield</c>（那种形态的语义依赖
            ///         外层控制流，搬进函数就不再等价）则整条 switch 保持内联。
            ///     </para>
            /// </remarks>
            /// <param name="batch">案例体（按**去重**后的案例存一份）与判别式分支（同一案例可以有多条判据）。</param>
            /// <param name="dispatchIndent">判别式写出的缩进层级。</param>
            /// <param name="refParameter">局部函数的 <c>ref</c> 形参声明（解码方向要带游标）；<c>null</c> = 无。</param>
            /// <param name="refArgument">调用处传 <c>ref</c> 的实参文本；<c>null</c> = 无。</param>
            private void EmitTypeSwitchDispatch(
                CaseBodyBatch batch,
                int dispatchIndent,
                string? refParameter,
                string? refArgument)
            {
                bool split = ShouldSplitCaseBodies(batch.Bodies, dispatchIndent);
                List<string> functions = new(batch.Cases.Count);
                for (int i = 0; i < batch.Cases.Count; i++)
                {
                    // 只在真的拆分时消耗 _localId：小 switch 的编号序列与拆分前逐字一致。
                    functions.Add(split
                        ? "Case" + (_localId++).ToString(CultureInfo.InvariantCulture) + "_" + Sanitize(batch.Cases[i].Name)
                        : string.Empty);
                }

                if (split)
                {
                    for (int i = 0; i < batch.Cases.Count; i++)
                    {
                        Line($"void {functions[i]}({refParameter})");
                        Open();
                        _sb.Append(batch.Bodies[i]);
                        Close();
                    }
                }

                // 判别链按 Chunk 分块嵌套（链长 ≤ 阈值时逐字节不变的直发）：语义论证见 EmitCaseChain。
                EmitCaseChain(batch.Conditions, index =>
                {
                    int bodyIndex = batch.BranchToCase[index];
                    if (split)
                    {
                        Line(refArgument is null ? $"{functions[bodyIndex]}();" : $"{functions[bodyIndex]}({refArgument});");
                    }
                    else
                    {
                        AppendReindented(batch.Bodies[bodyIndex], dispatchIndent + 1);
                    }
                });
            }

            /// <summary>分块长度：一条判别链每块最多这么多层 <c>if / else if</c>。</summary>
            /// <remarks>
            ///     取 32 的理由：分块后 Roslyn 的递归深度 = ⌈N/K⌉（块嵌套层数）+ K（块内链长），
            ///     在 K = √N 处取极小。现役最长链 1970 层 ⇒ 62 + 32 = 94 层（≈47 KB 栈）；
            ///     语料再涨到 6 万层 ⇒ 1875 + 32 ≈ 1907 层，与今天 1970 层的栈需求同量级
            ///     （不是线性涨 30 倍），仍在 64 MB 测试线程的 60× 余量之内。
            /// </remarks>
            private const int CaseChainChunkSize = 32;

            /// <summary>链长超过它就分块；不超的产物**逐字节不变**（阈值取卡面建议的 64）。</summary>
            private const int CaseChainChunkThreshold = 64;

            /// <summary>
            ///     发一条 <c>if / else if</c> 判别链，链长超过 <see cref="CaseChainChunkThreshold" /> 时
            ///     按 <see cref="CaseChainChunkSize" /> 分块嵌套 —— 块尾放进 <c>else</c> 承接下一块。
            /// </summary>
            /// <remarks>
            ///     <para>
            ///         🔴 为什么必须分块：Roslyn 对这类链的**绑定**（<c>BindIfStatement</c> →
            ///         <c>BindPossibleEmbeddedStatement</c>、<c>BindConditionalLogicalOperator</c>）与
            ///         **闭包转换**（<c>ClosureConversion.VisitStatementList</c> ↔
            ///         <c>BoundTreeRewriter.VisitSequencePointWithSpan</c>）都按链长递归 ⇒ 递归深度是语料
            ///         case 数的**线性函数**。现役最长链可达 1970 层
            ///         （次长链 1061 层），探针实测单线程编译要 &gt; 1 MB 栈；
            ///         分块后同样语料只要 94 层。
            ///     </para>
            ///     <para>
            ///         语义**逐值等价**：<c>else { if (c) { … } }</c> 与 <c>else if (c) { … }</c> 的判定顺序、
            ///         首匹配即停、无 fallthrough 完全一致 —— 命中体执行完都落到「整条链之后」的下一条语句。
            ///         多出来的一层 <c>{ }</c> 不改变 <c>break</c> / <c>continue</c> 的绑定（它们绑最近的循环 /
            ///         <c>switch</c>，与外层花括号无关），也不改变 <c>return</c> 退出的方法。
            ///     </para>
            ///     <para>
            ///         链长 ≤ 阈值时走**逐字直发**：小语料的生成物与分块前逐字节相同。
            ///     </para>
            /// </remarks>
            /// <param name="conditions">判别式文本，顺序即链序。</param>
            /// <param name="emitBody">第 i 条判别式命中后要写的分支体（写当前 <see cref="_sb" />，缩进 = 当前 <see cref="_indent" />）。</param>
            /// <param name="bareWildcard">
            ///     通配 case（条件文本恰为 <c>"true"</c>）是否落成裸 <c>else</c>：帧长探针需要
            ///     （<c>else if (true)</c> 会让紧随其后的分支不可达 ⇒ CS0162），且此后分支本就不该再发。
            /// </param>
            private void EmitCaseChain(IReadOnlyList<string> conditions, Action<int> emitBody, bool bareWildcard = false)
            {
                EmitCaseChainChunk(conditions, 0, emitBody, bareWildcard);
            }

            private void EmitCaseChainChunk(IReadOnlyList<string> conditions, int from, Action<int> emitBody, bool bareWildcard)
            {
                bool chunk = conditions.Count > CaseChainChunkThreshold;
                int end = chunk ? Math.Min(from + CaseChainChunkSize, conditions.Count) : conditions.Count;
                for (int i = from; i < end; i++)
                {
                    string condition = conditions[i];
                    bool alwaysMatches = bareWildcard && string.Equals(condition, "true", StringComparison.Ordinal);
                    Line(i == from ? $"if ({condition})" : alwaysMatches ? "else" : $"else if ({condition})");
                    Open();
                    emitBody(i);
                    Close();
                    if (alwaysMatches)
                    {
                        // 恒真分支之后的分支不可达 —— 语料里的通配 case 本就在末位，这里只是把
                        // 「不可达」变成「不发」，避免 CS0162。
                        return;
                    }
                }

                if (end < conditions.Count)
                {
                    Line("else");
                    Open();
                    EmitCaseChainChunk(conditions, end, emitBody, bareWildcard);
                    Close();
                }
            }


            /// <summary>
            ///     案例体拆分阈值：整个 typeSwitch 的案例体总行数超过它就拆成局部函数。
            /// </summary>
            /// <remarks>
            ///     Debug 构建**不复用局部槽**，一个方法的栈帧装的是它**全部**局部 ⇒ 巨型 switch 的病根是
            ///     「几百个案例体的局部挤在同一帧」，单条案例体再小也救不了；判据因此取总量而非单条大小。
            ///     200 行的位置：巨型语料里单个 <c>Enc_*</c> / <c>Len_*</c> 方法可达 2–3 万行（实测），都在阈值之上，
            ///     而绝大多数家族的小 switch 远在阈值之下（生成物逐字不变）。
            ///
            /// </remarks>
            private const int CaseBodySplitLineThreshold = 200;

            private static bool ShouldSplitCaseBodies(List<string> bodies, int dispatchIndent)
            {
                int lines = 0;
                foreach (string body in bodies)
                {
                    foreach (char c in body)
                    {
                        if (c == '\n')
                        {
                            lines++;
                        }
                    }

                    if (lines > CaseBodySplitLineThreshold)
                    {
                        return !BodyNeedsEnclosingControlFlow(bodies, dispatchIndent);
                    }
                }

                return false;
            }

            /// <summary>
            ///     案例体**顶层**是否出现依赖外层控制流的语句（<c>break</c> / <c>continue</c> /
            ///     <c>return</c> / <c>goto</c> / <c>yield</c>）——搬进局部函数会改变语义，这种 switch 不拆。
            /// </summary>
            /// <remarks>
            ///     只看与案例体同层的行：更深缩进里的 <c>break</c> 属于案例体自己的循环（<c>terminated</c>
            ///     数组的扫描循环就是这样），搬进函数后仍然闭合。
            /// </remarks>
            private static bool BodyNeedsEnclosingControlFlow(List<string> bodies, int dispatchIndent)
            {
                string prefix = new(' ', (dispatchIndent + 1) * 4);
                foreach (string body in bodies)
                {
                    foreach (string line in body.Split('\n'))
                    {
                        if (line.Length <= prefix.Length || !line.StartsWith(prefix, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        if (line.Length > prefix.Length && line[prefix.Length] == ' ')
                        {
                            continue;
                        }

                        string statement = line.Substring(prefix.Length);
                        if (statement == "break;" || statement == "continue;"
                            || statement.StartsWith("return", StringComparison.Ordinal)
                            || statement.StartsWith("goto", StringComparison.Ordinal)
                            || statement.Contains("yield ", StringComparison.Ordinal))
                        {
                            return true;
                        }
                    }
                }

                return false;
            }

            /// <summary>
            ///     把一段发射重定向到独立缓冲，返回该段文本（缩进由 <paramref name="indent" /> 决定）。
            /// </summary>
            /// <remarks>
            ///     案例体必须先捕获再决定「内联还是拆函数」（阈值按总量判，判完才能写判别式），
            ///     因此这里临时换掉 <see cref="_sb" />；<see cref="_localId" /> 与各类 frame 栈**不**
            ///     回滚 —— 它们在一次发射里只能单调前进，回滚会让后续局部重名。
            /// </remarks>
            private string CaptureCaseBody(int indent, Action emit)
            {
                StringBuilder savedBuffer = _sb;
                int savedIndent = _indent;
                StringBuilder buffer = new();
                _sb = buffer;
                _indent = indent;
                try
                {
                    emit();
                }
                finally
                {
                    _sb = savedBuffer;
                    _indent = savedIndent;
                }

                return buffer.ToString();
            }

            private void EmitLenField(FieldDefinition field, Scope scope, bool injectImplicit)
            {
                switch (field)
                {
                    case SimpleField sf:
                        if (sf.Type.IsComplex)
                        {
                            if (_enums.TryGetValue(sf.Type.ComplexTypeName!, out EnumDefinition? enumDef))
                            {
                                Line($"bits += {DataTypeBits(enumDef.BaseType!)};");
                                return;
                            }

                            string nested = Local("ln", sf.Name);
                            Line($"if (values.TryGetValue(\"{sf.Name}\", out object? {nested}Obj) && {nested}Obj is Dictionary<string, object> {nested})");
                            Open();
                            Line($"bits += Len_{sf.Type.ComplexTypeName}({nested}{NestedArgs(sf.Type, scope, null, forDecode: true, forLen: true)}, staticCall);");
                            Close();
                            return;
                        }

                        // 🔴 vstring 的宽度是**语料的长度表达式**（引擎 FieldLengthInBits 同口径：
                        // `DataTypeBits` 对 v-prefix 报 0，必须求值表达式）；少了这一支，任何
                        // `implicit lengthInBytes …` / `ARRAY_SIZE_IN_BYTES` 都会**少报**该字段的字节
                        // （UMAS 的 `hostname vstring 'hostnameLength*8'` ⇒ MBAP length 21 写成 17、
                        // 去回程逐字节不等）。
                        if (DataTypeBits(sf.Type.DataType!) == 0
                            && sf.Type.DataType!.Base == "vstring"
                            && sf.Type.DataType.LengthExpression is not null)
                        {
                            Line($"bits += {AsLong(Eval(sf.Type.DataType.LengthExpression, scope, null))};");
                            return;
                        }

                        Line($"bits += {DataTypeBits(sf.Type.DataType!)};");
                        return;

                    case ConstField cf:
                        Line($"bits += {(cf.Type.IsComplex ? 0 : DataTypeBits(cf.Type.DataType!))};");
                        return;

                    case ReservedField rf:
                        Line($"bits += {DataTypeBits(rf.Type)};");
                        return;

                    case ImplicitField imf:
                        Line($"bits += {DataTypeBits(imf.Type)};");
                        if (injectImplicit && !ReferencesLengthInBytes(imf.SerializeExpression))
                        {
                            ExResult value = Eval(imf.SerializeExpression, scope, null);
                            string local = Local("limp", imf.Name);
                            Line($"long {local} = {AsLong(value)};");
                            // 长度侧只需位宽，本本地值只在后续长度表达式引用该隐式字段名时才会被读。
                            // 显式丢弃一次读数 = 「未被引用」也不再触发 CS0219（赋值未使用），
                            // 同时保留 scope 声明，语义与不丢弃逐字一致。
                            Line($"_ = {local};");
                            scope.Declare(imf.Name, new Sym(local, Flavor.Numeric));
                        }

                        return;

                    case DiscriminatorField df:
                        if (df.Type.IsComplex && df.Type.ComplexTypeName is string discEnum && _enums.TryGetValue(discEnum, out EnumDefinition? discEnumDef))
                        {
                            Line($"bits += {DataTypeBits(discEnumDef.BaseType!)};");
                            return;
                        }

                        Line($"bits += {(df.Type.DataType is null ? 0 : DataTypeBits(df.Type.DataType))};");
                        return;

                    case ChecksumField chf:
                        Line($"bits += {DataTypeBits(chf.Type)};");
                        return;

                    case EnumField ef:
                        if (ef.Type.IsComplex && ef.Type.ComplexTypeName is string efEnum && _enums.TryGetValue(efEnum, out EnumDefinition? efEnumDef))
                        {
                            Line($"bits += {DataTypeBits(efEnumDef.BaseType!)};");
                            return;
                        }

                        Line($"bits += {(ef.Type.IsComplex ? 0 : DataTypeBits(ef.Type.DataType!))};");
                        return;

                    case VirtualField:
                    case PeekField:
                    // [validation] / [abstract] / [state]：引擎 FieldLengthInBits 无分支 → 落 default 的 0 位。
                    case ValidationField:
                    case AbstractField:
                    case StateField:
                    case UnknownField:
                        return;

                    case OptionalField of:
                    {
                        string valueLocal = Local("lopt", of.Name);
                        Line($"if (values.TryGetValue(\"{of.Name}\", out object? {valueLocal}) && {valueLocal} is not null)");
                        Open();
                        long scalarBits = of.Type.IsComplex ? 0 : DataTypeBits(of.Type.DataType!);
                        bool isStringEnum = of.Type.IsComplex
                            && of.Type.ComplexTypeName is string optEnum
                            && _enums.TryGetValue(optEnum, out EnumDefinition? optEnumDef)
                            && optEnumDef.BaseType is not null
                            && optEnumDef.BaseType.Base == "string";
                        if (isStringEnum)
                        {
                            Line($"bits += {DataTypeBits(_enums[of.Type.ComplexTypeName!].BaseType!)};");
                        }
                        else if (of.Type.IsComplex && !_enums.ContainsKey(of.Type.ComplexTypeName!))
                        {
                            string dictLocal = Local("loptd", of.Name);
                            Line($"if ({valueLocal} is Dictionary<string, object> {dictLocal})");
                            Open();
                            Line($"bits += Len_{of.Type.ComplexTypeName}({dictLocal}{NestedArgs(of.Type, scope, null, forDecode: true, forLen: true)}, staticCall);");
                            Close();
                        }
                        else if (of.Type.IsComplex)
                        {
                            // 数值型枚举的 optional：引擎 FieldLengthInBits 落在「非 string 枚举 ⇒
                            // 只有 Dictionary 才计量」的分支 ⇒ **贡献 0 位**（照搬，不自作聪明加宽度）。
                        }
                        else if (scalarBits == 0 && of.Type.DataType!.Base == "vstring" && of.Type.DataType.LengthExpression is not null)
                        {
                            // 变长 optional：宽度 = 语料的长度表达式（引擎 optional vstring 分支同型）。
                            Line($"bits += {AsLong(Eval(of.Type.DataType.LengthExpression, scope, null))};");
                        }
                        else
                        {
                            Line($"bits += {scalarBits};");
                        }

                        Close();
                        Line("else");
                        Open();
                        if (!of.Type.IsComplex && TryGetNullBytesHex(of.Attributes) is not null)
                        {
                            Line($"bits += {DataTypeBits(of.Type.DataType!)};");
                        }

                        Close();
                        return;
                    }

                    case ManualField mf:
                        // 引擎 FieldLengthInBits 同口径：manual 字段按**声明长度表达式**计量。
                        // `_value` 在长度语境里是**被计量的消息本身**（上游 getLengthInBits：
                        // plc4go `InlineIf(m.GetIsProprietary(), …)` ⇐ 语料 `_value.isProprietary`），
                        // 不是字段值（那只是序列化语境的绑定）——引擎 ManualField walk 同口径。
                        EmitManualLengthExpression(mf.LengthExpression, scope);
                        return;

                    case ManualArrayField maf:
                        // 引擎：manualArray 的长度表达式按**字节**返回，这里换位（× 8）。
                        EmitManualLengthExpression(maf.LengthExpression, scope, bytes: true);
                        return;

                    case ArrayField af:
                    {
                        string arrayLocal = Local("larr", af.Name);
                        Line($"if (values.TryGetValue(\"{af.Name}\", out object? {arrayLocal}) && {arrayLocal} is not null)");
                        Open();
                        if (af.Type.IsComplex
                            && TryResolveEnum(af.Type, out EnumDefinition lenElementEnum)
                            && lenElementEnum.BaseType is not null)
                        {
                            // 枚举元素 = 枚举标量：定宽，按元素个数 × 基类型位宽计（与 `[simple <枚举>]` 同）。
                            Line($"bits += MSpecCompiledOps.Count({arrayLocal}) * {DataTypeBits(lenElementEnum.BaseType)};");
                        }
                        else if (af.Type.IsComplex)
                        {
                            string itemLocal = Local("lel", af.Name);
                            string dictLocal = Local("lelD", af.Name);
                            // 引擎 ComputeStructuralLengthInBits 的 ArrayField 分支逐元素 InjectLastItem：
                            // 末元素的 padding 少一节，长度走查必须同口径，否则带 `[padding]` 的元素
                            // 长度多报（带 padding 的末元素正是靠它）。
                            bool lenNeedsLastItem = TypeNeedsLastItem(af.Type.ComplexTypeName);
                            string? lenIndex = null;
                            string? lenCount = null;
                            if (lenNeedsLastItem)
                            {
                                lenIndex = Local("lei", af.Name);
                                lenCount = Local("lec", af.Name);
                                Line($"long {lenCount} = MSpecCompiledOps.Count({arrayLocal});");
                                Line($"long {lenIndex} = 0;");
                            }

                            Line($"foreach (object? {itemLocal} in (System.Collections.IEnumerable){arrayLocal})");
                            Open();
                            Line($"if ({itemLocal} is Dictionary<string, object> {dictLocal})");
                            Open();
                            if (lenNeedsLastItem)
                            {
                                string lastItemLocal = Local("lastItem", af.Name);
                                Line($"bool {lastItemLocal} = {lenIndex} == {lenCount} - 1;");
                                scope.Push();
                                scope.Declare(LastItemName, new Sym(lastItemLocal, Flavor.Bool));
                            }

                            Line($"bits += Len_{af.Type.ComplexTypeName}({dictLocal}{NestedArgs(af.Type, scope, null, forDecode: true, forLen: true)}, staticCall);");
                            if (lenNeedsLastItem)
                            {
                                scope.Pop();
                            }

                            Close();
                            if (lenNeedsLastItem)
                            {
                                Line($"{lenIndex}++;");
                            }

                            Close();
                        }
                        else
                        {
                            Line($"bits += MSpecCompiledOps.Count({arrayLocal}) * {DataTypeBits(af.Type.DataType!)};");
                        }

                        Close();
                        return;
                    }

                    case TypeSwitchField typeSwitch:
                        EmitLenTypeSwitch(typeSwitch, scope, injectImplicit);
                        return;

                    case PaddingField pf:
                    {
                        ExResult times = Eval(pf.TimesPadding, scope, null);
                        Line($"bits += {AsLong(times)} * {DataTypeBits(pf.Type)};");
                        return;
                    }

                    default:
                        throw Unsupported($"field kind {field.GetType().Name} is not supported by the compiled length walk");
                }
            }

            /// <summary>
            ///     <c>[manual]</c> / <c>[manualArray]</c> 字段在**结构长度走查**里的计量：按语料声明的长度
            ///     表达式求值，且 <c>_value</c> 绑成**被计量的消息**（<c>values</c> 字典）。
            /// </summary>
            /// <param name="lengthExpression">语料声明的长度表达式。</param>
            /// <param name="scope">当前 <c>Len_</c> 作用域。</param>
            /// <param name="bytes">
            ///     <c>true</c> = manualArray 的长度表达式按**字节**返回（引擎 <c>FieldLengthInBits</c>
            ///     的 ManualArrayField 分支 × 8）。
            /// </param>
            /// <remarks>
            ///     🔴 长度语境的 <c>_value</c> ≠ 序列化语境的 <c>_value</c>：上游
            ///     <c>getLengthInBits</c> 把语料的 <c>_value.isProprietary</c> 生成为
            ///     <c>m.GetIsProprietary()</c>（被计量的那条消息的派生字段），而 <c>serialize</c> 里
            ///     <c>_value</c> 才是字段值。未绑定时成员访问退化成 <c>null</c>
            ///     （<c>ToBool(null)=false</c>），proprietary 分支会被量成非 proprietary 的宽度。
            /// </remarks>
            private void EmitManualLengthExpression(Expression lengthExpression, Scope scope, bool bytes = false)
            {
                string? savedValue = _manualValueExpr;
                _manualValueExpr = "values";
                ExResult value = Eval(lengthExpression, scope, null);
                _manualValueExpr = savedValue;

                Line(bytes
                    ? $"bits += {AsLong(value)} * 8;"
                    : $"bits += {AsLong(value)};");
            }

            /// <summary>
            ///     <c>ARRAY_SIZE_IN_BYTES(x)</c> 的运行期计量（与引擎
            ///     <c>MSpecExpressionEvaluator.EvaluateArraySizeInBytes</c> 逐形态一致：
            ///     byte[] 按字节数、复杂元素按 <c>Len_</c>、标量元素按 1 字节、string/其它按 0）。
            ///     <paramref name="elementType" /> 为空串 = 标量元素（没有可求的声明类型）。
            /// </summary>
            private string ArrayBytesCall(string elementType, string valueCode)
            {
                string key = elementType.Length == 0 ? "Scalar" : elementType;
                if (!_emittedArrayBytes.Contains(key))
                {
                    _emittedArrayBytes.Add(key);
                }

                return $"ArrayBytes_{key}({valueCode}, staticCall)";
            }

            private void EmitArrayBytesMethod(string key)
            {
                string elementType = key == "Scalar" ? string.Empty : key;
                Line($"private static long ArrayBytes_{key}(object? value, Func<string, object?[], object?>? staticCall)");
                Open();
                Line("if (value is null)");
                Open();
                Line("return 0L;");
                Close();
                Line(string.Empty);
                Line("if (value is byte[] bytes)");
                Open();
                Line("return bytes.Length;");
                Close();
                Line(string.Empty);
                Line("if (value is string)");
                Open();
                Line("return 0L;");
                Close();
                Line(string.Empty);
                Line("if (value is System.Collections.IEnumerable enumerable)");
                Open();
                Line("long total = 0;");
                Line("foreach (object? item in enumerable)");
                Open();
                Line("if (item is byte[] itemBytes)");
                Open();
                Line("total += itemBytes.Length;");
                Close();
                if (elementType.Length > 0)
                {
                    Line($"else if (item is Dictionary<string, object> itemDict)");
                    Open();
                    Line($"total += MSpecCompiledOps.ToBytes(Len_{elementType}(itemDict{LenArgsFor(elementType)}, staticCall));");
                    Close();
                }

                Line("else");
                Open();
                Line("total += 1L;");
                Close();
                Close();
                Line("return total;");
                Close();
                Line(string.Empty);
                Line("return 0L;");
                Close();
            }

            /// <summary>
            ///     枚举成员属性取值的生成方法（<c>transportSize.sizeInBits</c> 这类）：
            ///     枚举声明行的常量列与 <see cref="EnumDefinition.Parameters" /> 逐位对应
            ///     （引擎 <c>enumValueMemberResolver</c> 同口径）。首次请求时登记，由
            ///     <see cref="EmitEnumPropertyMethod" /> 统一发射；成员不是枚举参数列时返回 <c>null</c>。
            /// </summary>
            private string? EnsureEnumProperty(EnumDefinition enumDef, string member)
            {
                int column = enumDef.Parameters.FindIndex(p => p.Name == member);
                if (column < 0)
                {
                    return null;
                }

                string method = "EnumProp_" + enumDef.Name + "_" + Sanitize(member);
                if (_emittedEnumProperties.Add(method))
                {
                    _pendingEnumProperties.Add((method, enumDef, column));
                }

                return method;
            }

            /// <summary>发一个枚举成员属性方法：线上值 → 该成员的常量列取值（未命中返回 null）。</summary>
            private void EmitEnumPropertyMethod(string method, EnumDefinition enumDef, int column)
            {
                Line($"private static object? {method}(object? enumValue)");
                Open();
                // 🔴 目标是**解码后的枚举成员名**（引擎 enumValueMemberResolver(enumValueName, member)），
                //    不是线上数字 —— 按 ToLong 分派会在 "BYTE_WORD_DWORD" 上抛 FormatException
                //    （某语料的 sizeInBits 枚举字段首轮实测）。
                Line("switch (MSpecCompiledOps.AsString(enumValue))");
                Open();
                HashSet<string> emittedMembers = new(StringComparer.Ordinal);
                foreach (EnumValue value in enumDef.Values)
                {
                    if (value.ConstantValueExpressions.Count <= column || !emittedMembers.Add(value.Name))
                    {
                        continue;
                    }

                    ExResult? constant = TryEvalConst(value.ConstantValueExpressions[column]);
                    if (constant is null)
                    {
                        throw Unsupported($"enum '{enumDef.Name}' member '{value.Name}' column constant is not a compile-time constant");
                    }

                    Line($"case \"{value.Name}\": return {AsObject(constant)};");
                }

                Line("default: return null;");
                Close();
                Close();
            }

            /// <summary>
            ///     列感知枚举解码方法（<c>EnumCol_&lt;枚举&gt;_&lt;列&gt;</c>）的登记：首次请求时入待发射清单。
            /// </summary>
            /// <remarks>
            ///     语料三 token 写法 <c>[enum X name column]</c> 的第三 token 是**值列名**（上游生成器
            ///     <c>firstEnumForField&lt;Column&gt;</c>），wire 值必须与该**列常量**比对，而不是与枚举成员
            ///     自身的值比对 —— <c>TransportSize</c> 里 <c>WORD</c> 值 0x03 / <c>code</c> 0x04、<c>DWORD</c>
            ///     值 0x04 / <c>code</c> 0x06，按值匹配会把 0x04 解成 <c>DWORD</c>（引擎解出 <c>WORD</c>）。
            /// </remarks>
            private string EnsureEnumColumnDecoder(EnumDefinition enumDef, int column)
            {
                string method = "EnumCol_" + enumDef.Name + "_" + Sanitize(enumDef.Parameters[column].Name);
                if (_emittedEnumColumnDecoders.Add(method))
                {
                    _pendingEnumColumnDecoders.Add((method, enumDef, column));
                }

                return method;
            }

            /// <summary>
            ///     发射 <c>EnumCol_&lt;枚举&gt;_&lt;列&gt;(object? wire)</c>：线上值 → **该列**命中的成员名。
            /// </summary>
            /// <remarks>
            ///     ① 未命中（含该列在该成员上不存在）返回 <c>null</c>，调用方回落到按枚举值匹配的
            ///     <c>Enum_</c> —— 引擎 <c>DecodeEnumField</c> 正是 <c>memberName ??= ResolveEnumValue(…)</c>；
            ///     ② 同一列常量重复的成员只保留首个（引擎 <c>FirstOrDefault</c> 同序），否则 case 标签撞 CS0152；
            ///     ③ 列常量是**文本**时本就无法与数值 wire 比对（引擎会在 <c>ToDouble</c> 上抛），
            ///     生成期直接 fail-loud（MSPEC021 点名枚举/列/成员），绝不发出编译不过或静默错解的代码。
            /// </remarks>
            private void EmitEnumColumnDecoderMethod(string method, EnumDefinition enumDef, int column)
            {
                string columnName = enumDef.Parameters[column].Name;
                Line($"/// <summary>语料枚举 <c>{enumDef.Name}</c> 的 <c>{columnName}</c> 列：线上值 → 成员名（未命中 null）。</summary>");
                Line($"private static string? {method}(object? wire)");
                Open();
                Line("switch (MSpecExpressionEvaluator.ToLong(wire))");
                Open();
                HashSet<string> emittedColumnValues = new(StringComparer.Ordinal);
                foreach (EnumValue value in enumDef.Values)
                {
                    if (value.ConstantValueExpressions.Count <= column)
                    {
                        continue;
                    }

                    ExResult? constant = TryEvalConst(value.ConstantValueExpressions[column]);
                    if (constant is null)
                    {
                        throw Unsupported(
                            $"enum '{enumDef.Name}' member '{value.Name}' column '{columnName}' constant is not a compile-time constant");
                    }

                    if (constant.Flavor == Flavor.String)
                    {
                        throw Unsupported(
                            $"enum '{enumDef.Name}' column '{columnName}' (member '{value.Name}') is text; "
                            + "a column used as the wire value must be numeric");
                    }

                    string label = NumericEnumConst(constant);
                    if (!emittedColumnValues.Add(label))
                    {
                        continue;
                    }

                    Line($"case {label}: return \"{Escape(value.Name)}\";");
                }

                Line("default: return null;");
                Close();
                Close();
            }

            private void EmitEnumMethod(EnumDefinition def)
            {
                Line($"/// <summary>语料枚举 <c>{def.Name}</c> 的线上值 → 成员名（未命中返回原始值，与引擎同）。</summary>");
                Line($"private static object? Enum_{def.Name}(object? wire)");
                Open();
                Line("switch (MSpecExpressionEvaluator.ToLong(wire))");
                Open();
                // 枚举别名（两个成员同线上值）：只保留首个 case，否则生成的 switch 撞 case 标签（CS0152）。
                // 引擎 ResolveEnumValue 也是按声明顺序首个命中，语义一致。
                HashSet<string> emittedWireValues = new(StringComparer.Ordinal);
                foreach (EnumValue value in def.Values)
                {
                    ExResult? raw = value.ValueExpression is null ? null : TryEvalConst(value.ValueExpression);
                    if (raw is null)
                    {
                        throw Unsupported($"enum '{def.Name}' member '{value.Name}' value is not a compile-time constant");
                    }

                    if (!emittedWireValues.Add(NumericEnumConst(raw)))
                    {
                        continue;
                    }

                    Line($"case {NumericEnumConst(raw)}: return \"{value.Name}\";");
                }

                Line("default: return wire;");
                Close();
                Close();
            }

            private void EmitProbeTable()
            {
                if (!_request.EmitFrameProbes)
                {
                    Line("private static readonly Dictionary<string, MSpecCompiledFrameProbe> _probes = new(StringComparer.Ordinal);");
                    return;
                }

                List<string> probeNames = new();
                foreach (ComplexTypeDefinition def in _file.Types)
                {
                    if (def is EnumDefinition)
                    {
                        continue;
                    }

                    bool isProbe = HasFrameLengthField(FieldsOf(def));
                    if (!isProbe)
                    {
                        continue;
                    }

                    int mark = _sb.Length;
                    int indentMark = _indent;
                    bool previousProbeMode = _probeMode;
                    int byteOrderDepth = _currentByteOrderFrames.Count;
                    _probeMode = true;
                    try
                    {
                        EmitProbeMethod(def);
                        probeNames.Add(def.Name);
                    }
                    catch (NotSupportedException ex)
                    {
                        // 半成品必须回滚：否则被跳过的探针会以残缺方法体留在生成文件里（编译期炸）。
                        _sb.Length = mark;
                        _indent = indentMark;
                        _notes.Add($"frame probe '{def.Name}' skipped: {ex.Message}");
                    }
                    finally
                    {
                        _probeMode = previousProbeMode;
                        // 生成期字节序帧同样回滚（被跳过的探针不会走到自己的 pop）——
                        // 栈一旦攒歪，后续类型的字段级覆盖判定会按错的序比。
                        while (_currentByteOrderFrames.Count > byteOrderDepth)
                        {
                            _currentByteOrderFrames.RemoveAt(_currentByteOrderFrames.Count - 1);
                        }
                    }
                }

                Line("private static readonly Dictionary<string, MSpecCompiledFrameProbe> _probes = new(StringComparer.Ordinal)");
                Open();
                foreach (string name in probeNames)
                {
                    Line($"[\"{name}\"] = Probe_{name},");
                }

                Close(";");
            }

            /// <summary>
            ///     该类型是否带有 <c>[virtual] totalFrameLength</c> —— 顶层直接声明，或声明在
            ///     <c>typeSwitch</c> 的某个案例体里（判别值分派型成帧，例如 Modbus RTU 的功能码表）。
            /// </summary>
            private static bool HasFrameLengthField(List<FieldDefinition> fields)
            {
                foreach (FieldDefinition field in fields)
                {
                    if (field is VirtualField vf && vf.Name == "totalFrameLength")
                    {
                        return true;
                    }

                    if (field is TypeSwitchField typeSwitch)
                    {
                        foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                        {
                            if (HasFrameLengthField(caseStmt.Fields))
                            {
                                return true;
                            }
                        }
                    }
                }

                return false;
            }

            private void EmitProbeMethod(ComplexTypeDefinition def)
            {
                Line($"/// <summary>成帧探针：<c>{def.Name}</c> 的 <c>totalFrameLength</c>，三态直读（零分配）。</summary>");
                Line($"private static int Probe_{def.Name}(ReadOnlySpan<byte> buffer, int availableBytes, MSpecCompiledTerminator? terminator, Dictionary<string, object>? parameters, MSpecCompiledProbeStaticCall? staticCall, Transport.MSpec.Runtime.ByteOrder? rootByteOrder, MSpecCompiledTerminatorByte? terminatorByte, MSpecCompiledTerminatorByteLookahead? terminatorByteLookahead)");
                Open();
                Line("try");
                Open();
                // 判定窗口严格等于 availableBytes：池化缓冲的尾巴是脏字节，脏尾不进解析域
                // （引擎探针在自己的租借缓冲里也是「只拷 availableBytes」同一纪律）。
                Line("MSpecCompiledReader r = new(buffer.Slice(0, availableBytes));");
                EmitEntryByteOrder("r", def);
                // 类型起点 = 引擎侧 ParseContext.CurrentTypeStart（进类型时压栈的位置）。
                // 🔴 这是**类型**起点，不是 typeSwitch 案例体起点：语料里的 terminated 谓词
                //    （Modbus RTU FC2B 的 `typeStart + 8`）按「类型起点 + 头部宽」定位对象表，
                //    而 addr/fc 在案例体之外。用案例体起点会整体偏移 2 字节（首轮实测：0 对象帧
                //    判成 12 字节而不是 10）。
                Line("int typeStart = r.Position;");
                Line("r.SetTypeStart(typeStart);");
                Scope scope = new Scope();
                List<FieldDefinition> fields = FieldsOf(def);
                // 探针自己就是「类型入口」：不压生成期字节序帧，字段级覆盖判定会把所在类型当成
                // 「未知序」而给**每个**字段发一次切序助手（实测探针 4.8 → 7.5 ns，逼近
                // 7.549 ns 门限）。压一帧即与 Dec_/Enc_ 同口径。
                PushByteOrderFrame(def);

                // 请求关联参数（FrameLengthParameters）在探针里同样可见：请求帧派生的响应
                // 从请求帧的 [8]/[12]/[13] 算长度，缺了这条就只剩完整解码通道。
                EmitParameterExtraction(ParametersOf(def), "parameters");

                // 探针支持面：标量/常量/虚字段 + 顶层 typeSwitch（判别值分派型，
                // 例如 Modbus RTU 的功能码表）+ terminated 数组（终止符扫描型，例如 Modbus ASCII），
                // 并递归进 typeSwitch 案例体。其余原语一律上报跳过（MSPEC023），绝不静默降级。
                long neededBits = 0;
                // 已验字节水位（位）：连续标量字段合并成**一次**门槛检查后，后面的字段不再
                // 各自发一个 `availableBytes*8 < N`（12 字节信封从 7 次预检降到 2 次）。
                // 语义不变：被合并的字段本来就不产生提前 return（只有 const/校验/断言才提前失步），
                // 所以「先 NeedMoreData 还是先 Desynchronized」的判据顺序与逐字段预检逐值一致。
                long verifiedBits = 0;
                bool trackable = true;
                bool terminated = EmitProbeFields(fields, scope, ref neededBits, ref verifiedBits, ref trackable, "typeStart");

                if (!terminated)
                {
                    Sym? total = scope.Lookup("totalFrameLength");
                    if (total is null)
                    {
                        throw Unsupported("type declares no totalFrameLength virtual field");
                    }

                    Line($"long total = {AsLong(new ExResult(total.Code, total.Flavor, total.TypeName))};");
                    Line($"return total > 0 && total <= int.MaxValue ? (int)total : {FrameFramingDesynchronized};");
                }

                _currentByteOrderFrames.RemoveAt(_currentByteOrderFrames.Count - 1);
                Close();
                Line("catch (MSpecBufferUnderrunException)");
                Open();
                Line($"return {FrameFramingNeedMoreData};");
                Close();
                Line("catch (NotSupportedException)");
                Open();
                Line($"return {FrameFramingDesynchronized};");
                Close();
                Line("catch (FormatException)");
                Open();
                Line($"return {FrameFramingDesynchronized};");
                Close();
                Line("catch (InvalidOperationException)");
                Open();
                Line($"return {FrameFramingDesynchronized};");
                Close();
                Close();
            }

            /// <summary>
            ///     探针体：逐字段展开（可递归进 typeSwitch 案例体）。返回 <c>true</c> = 生成的代码路径
            ///     **必然 return**（typeSwitch 的每个分支都已 return 或抛出），调用方不得再补尾部 return。
            /// </summary>
            private bool EmitProbeFields(List<FieldDefinition> fields, Scope scope, ref long neededBits, ref long verifiedBits, ref bool trackable, string? typeStartVar)
            {
                bool terminated = false;
                for (int i = 0; i < fields.Count; i++)
                {
                    FieldDefinition field = fields[i];
                    // 前瞻：把「连续、定宽、且自身不会提前 return」的标量字段并成一段，
                    // 只为整段发一次门槛检查（见 EmitProbeField 里的 verifiedBits 水位）。
                    long hoistBits = trackable ? HoistableProbeBits(fields, i, neededBits) : 0;
                    // 连续整字节 [reserved] 段合并成**一次** Skip：改前每段一次 Skip(1)/Skip(2)
                    // （实测 3–4 次）。合并的前提是「整段都落在同一次门槛检查的覆盖内」
                    // 且首段的 hoist 上界已含整段 —— 否则留下的半段会让 Skip 自己抛 underrun，
                    // 把常态的「帧头还没到齐」从预检变成异常路径（正是慢路径的来源）。
                    if (trackable && field is ReservedField && hoistBits > 0)
                    {
                        int runLength = ReservedRunLength(fields, i, fields.Count);
                        long runBits = ReservedRunBits(fields, i, runLength);
                        if (runLength > 1 && hoistBits >= neededBits + runBits)
                        {
                            if (neededBits + runBits > verifiedBits)
                            {
                                Line($"if ((long)availableBytes * 8 < {hoistBits})");
                                Open();
                                Line($"return {FrameFramingNeedMoreData};");
                                Close();
                                verifiedBits = hoistBits;
                            }

                            Line($"r.Skip({runBits / 8});");
                            neededBits += runBits;
                            i += runLength - 1;
                            continue;
                        }
                    }

                    // 计数数组的值若不被**后续**字段的任何表达式引用，探针不必物化元素（跳过即可）——
                    // 直接省掉 List + 逐元素装箱；认不出的字段一律按「被引用」处理（见 RemainingFieldsMention）。
                    // 另有第三种形态：数组只作为 STATIC_CALL 的**直接实参**被引用（mqtt-311 的
                    // `remainingLength 'STATIC_CALL("mqttRemainingLengthFromBytes", lengthBytes)'`）——
                    // 元素就是窗口里紧邻的一段连续字节 ⇒ 同样不必物化，改记一段窗口（见 ByteWindow）。
                    bool keepByteWindow = field is ArrayField windowProbeArray
                        && CanUseProbeByteWindow(windowProbeArray, fields, i + 1);
                    bool arrayValueUnused = field is ArrayField unusedProbeArray
                        && (!RemainingFieldsMention(fields, i + 1, unusedProbeArray.Name) || keepByteWindow);
                    // 帧面填充段：探针只扫线上终止符、不物化逻辑段 ⇒ 后随字段若引用段字节/段值，
                    // 生成期就判不支持（见 EmitDecodeStuffedSegment），绝不静默给一个错的段值。
                    bool previousSegmentReferenced = _probeSegmentValueReferenced;
                    _probeSegmentValueReferenced = field is SimpleField segmentField
                        && MSpecFramePlane.HasAttribute(segmentField.Attributes, MSpecFramePlane.StuffAttributeName)
                        && (ProbeReferencesSegmentBytes(fields, i + 1, segmentField.Name)
                            || ProbeReferencesSegmentBytes(fields, i + 1, SegmentBytesSuffix(segmentField.Name)));
                    try
                    {
                        terminated |= EmitProbeField(field, scope, ref neededBits, ref verifiedBits, ref trackable, typeStartVar, hoistBits, arrayValueUnused, keepByteWindow);
                    }
                    finally
                    {
                        _probeSegmentValueReferenced = previousSegmentReferenced;
                    }
                }

                return terminated;
            }

            /// <summary>
            ///     从 <paramref name="start" /> 起，连续**定宽且不会提前 return** 的标量字段一共需要多少位
            ///     —— 用作一次门槛检查的上界。返回 <c>0</c> = 不合并（首字段本身不是这类字段）。
            /// </summary>
            /// <remarks>
            ///     只合并 <c>simple / reserved / discriminator / enum</c>：<c>const</c> / 校验 / 断言
            ///     会提前判失步，<c>typeSwitch</c> / 变长数组 / terminated 数组会改变读取路径，
            ///     二者都不能跨过。因此合并只减少「字节够不够」的重复判断，不改变判据先后。
            /// </remarks>
            private long HoistableProbeBits(List<FieldDefinition> fields, int start, long neededBefore)
            {
                if (!IsMergeableProbeField(fields[start]))
                {
                    return 0;
                }

                long acc = neededBefore;
                for (int i = start; i < fields.Count; i++)
                {
                    if (!IsMergeableProbeField(fields[i]))
                    {
                        break;
                    }

                    long bits = ProbeFieldBits(fields[i]);
                    if (bits <= 0)
                    {
                        break;
                    }

                    acc += bits;
                }

                return acc;
            }

            private bool IsMergeableProbeField(FieldDefinition field) => field switch
            {
                SimpleField => true,
                ReservedField => true,
                DiscriminatorField => true,
                EnumField => true,
                _ => false
            };

            /// <summary>
            ///     从 <paramref name="start" /> 起连续**整字节宽**的 <c>[reserved]</c> 字段个数（首字段不合规 ⇒ 0）。
            /// </summary>
            /// <remarks>
            ///     位域宽（非 8 的倍数）的 reserved 段不能并进来：它的读取走位流，
            ///     一次整字节 Skip 会把位游标落在错的地方。
            /// </remarks>
            private int ReservedRunLength(List<FieldDefinition> fields, int start, int limit)
            {
                int length = 0;
                for (int i = start; i < limit; i++)
                {
                    if (fields[i] is not ReservedField)
                    {
                        break;
                    }

                    long bits = ProbeFieldBits(fields[i]);
                    if (bits <= 0 || bits % 8 != 0)
                    {
                        break;
                    }

                    length++;
                }

                return length;
            }

            /// <summary>连续整字节 reserved 段的总位宽（<see cref="ReservedRunLength" /> 的配套求和）。</summary>
            private long ReservedRunBits(List<FieldDefinition> fields, int start, int length)
            {
                long bits = 0;
                for (int i = start; i < start + length; i++)
                {
                    bits += ProbeFieldBits(fields[i]);
                }

                return bits;
            }

            private bool EmitProbeField(FieldDefinition field, Scope scope, ref long neededBits, ref long verifiedBits, ref bool trackable, string? typeStartVar, long hoistBits, bool arrayValueUnused, bool keepByteWindow)
            {
                if (field is TypeSwitchField typeSwitch)
                {
                    return EmitProbeTypeSwitch(typeSwitch, scope, ref neededBits, ref verifiedBits, ref trackable, typeStartVar);
                }

                if (field is ManualArrayField manualArray)
                {
                    EmitProbeManualArrayTerminated(manualArray, scope, typeStartVar);
                    trackable = false;
                    return false;
                }

                if (field is ArrayField { LoopType: var loopType } terminatedArray
                    && loopType.Equals("terminated", StringComparison.OrdinalIgnoreCase))
                {
                    EmitProbeTerminatedArray(terminatedArray, scope, typeStartVar);
                    trackable = false;
                    return false;
                }

                // 计数/长度数组（A3C/A4C 成帧的 `[array byte headerRest count '…']`）：探针按
                // 同一套解码推进，元素进 List 以便后续表达式**按下标取值**
                // （`headerRest[10] == 0x51 && …` 的 QACK/QNAK 判据）。体量受语料上界约束
                // （成帧头 ≤ 20 元素），代价是探针里一次 List 分配 —— 比整句回落引擎便宜，
                // 且保持「家族内不拉引擎」的终态。动态长度 ⇒ 后续字段的字节门槛不再线性可算。
                if (field is ArrayField countedArray)
                {
                    // count 表达式里的 `STATIC_CALL(…, readBuffer …)` 走 span 通道（零分配）：
                    // 探针 的 `readBuffer` 没有 ParseContext，只能把窗口 + 游标 + 类型起点交给
                    // 家族的 `MSpecCompiledProbeStaticCall` 处理器（见 EmitProbeStaticCall）。
                    // 形状不合法（名字非字面量 / 非标量实参）时它抛 Unsupported ⇒ 探针整体回滚。
                    bool previousStaticCallScope = _probeStaticCallScope;
                    _probeStaticCallScope = true;
                    try
                    {
                        // 值不被后续表达式引用 + 元素字节对齐 + count 型（length 型按消耗字节数收口，
                        // 不能用 count × 宽度换算）⇒ 只推进游标（不建 List、不装箱）。
                        long elementWidth = TypeBits(countedArray.Type);
                        bool canSkip = arrayValueUnused
                            && countedArray.LoopType.Equals("count", StringComparison.OrdinalIgnoreCase)
                            && !countedArray.Type.IsComplex
                            && elementWidth > 0
                            && elementWidth % 8 == 0;
                        if (canSkip)
                        {
                            EmitProbeSkipCountedArray(countedArray, scope, (int)(elementWidth / 8), keepByteWindow);
                        }
                        else
                        {
                            EmitDecodeArrayField(countedArray, scope, "probeUnused", capture: false, declareIntoScope: true);
                        }
                    }
                    finally
                    {
                        _probeStaticCallScope = previousStaticCallScope;
                    }

                    trackable = false;
                    return false;
                }

                switch (field)
                {
                    case SimpleField:
                    case ConstField:
                    case ImplicitField:
                    case VirtualField:
                    case DiscriminatorField:
                    case ReservedField:
                    case EnumField:
                    case PaddingField:
                    case ChecksumField:
                    {
                        // 逐字段**预检**（而不是靠抛异常）：「帧头还没到齐」在轮询里是常态，
                        // 每次判定抛一个 MSpecBufferUnderrunException 会把 5 ns 的判定变成 µs 级。
                        // 门槛按引擎的读取顺序推进（先 TID 2 字节 → 再 const 2 字节 → 再长度 2 字节），
                        // 因此「字节不够」与「const 不符」的先后判据与引擎逐值一致。
                        long bits = ProbeFieldBits(field);
                        if (bits < 0)
                        {
                            trackable = false;
                        }

                        if (trackable && bits > 0)
                        {
                            neededBits += bits;
                            // 合并段只发一次门槛：水位 >= 本字段结束位就不再重复判断。
                            if (neededBits > verifiedBits)
                            {
                                long gate = hoistBits > neededBits ? hoistBits : neededBits;
                                Line($"if ((long)availableBytes * 8 < {gate})");
                                Open();
                                Line($"return {FrameFramingNeedMoreData};");
                                Close();
                                verifiedBits = gate;
                            }
                        }

                        // reserved 段在探针里只是「读后丢弃」：宽度整字节时用一次 Skip 推进游标
                        // （MC 3E 信封有 6 个 reserved 字段 ⇒ 省掉 6 次逐字节读判）。位域宽度
                        // （非 8 的倍数）仍走逐字段解码，语义与引擎一致。
                        if (field is ReservedField reservedField)
                        {
                            long reservedBits = ProbeFieldBits(reservedField);
                            if (reservedBits > 0 && reservedBits % 8 == 0)
                            {
                                Line($"r.Skip({reservedBits / 8});");
                                return false;
                            }
                        }

                        // [const string N "…"] 的零分配快路径：整字节宽度 + 纯 ASCII 字面量恰为该
                        // 字节数时，按 span 比字节（否则 ReadString 每帧分配一个字符串 —— FINS 的
                        // "FINS" magic 32 B，直接把直读通道的 0 B 门限顶穿）。作用域里仍声明同一个
                        // 常量值，后续表达式语义不变。
                        if (field is ConstField constField
                            && TryAsciiConstLiteral(constField, out string constLiteral, out int constBytes))
                        {
                            Line($"if (!MSpecCompiledOps.MatchesAsciiLiteral(r.ReadBytesSpan({constBytes}), {constLiteral}))");
                            Open();
                            Line($"return {FrameFramingDesynchronized};");
                            Close();
                            // 作用域里的符号直接指向字面量本身（后续表达式内联该常量）——
                            // 不发射局部变量，避免「变量已赋值但从未使用」的 CS0219。
                            Declare(scope, constField, new Sym(constLiteral, Flavor.String), true);
                            return false;
                        }

                        EmitDecodeField(field, scope, "probeUnused", insideCase: false, capture: false);

                        return false;
                    }

                    default:
                        throw Unsupported(
                            $"type contains a {field.GetType().Name} field; the compiled frame probe does not cover it");
                }
            }

            /// <summary>
            ///     探针里的 <c>typeSwitch</c>：判别值已在前面按字段读出，这里按引擎同款条件分派，
            ///     每个案例体各自把 <c>totalFrameLength</c> 判出来并 return。
            /// </summary>
            /// <remarks>
            ///     🔴 「没有匹配 case」必须判**失步**：引擎侧此时结果字典里根本没有帧长键
            ///     （typeSwitch 静默跳过），拿 0 当帧长会静默切错帧。
            /// </remarks>
            private bool EmitProbeTypeSwitch(TypeSwitchField typeSwitch, Scope scope, ref long neededBits, ref long verifiedBits, ref bool trackable, string? typeStartVar)
            {
                List<TypeSwitchCase> cases = new();
                List<string> conditions = new();
                bool anyWildcard = false;
                foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                {
                    if (caseStmt.DiscriminatorValues.Count > typeSwitch.Discriminators.Count)
                    {
                        continue;
                    }

                    string condition = BuildCaseCondition(caseStmt, typeSwitch, scope, "r");
                    cases.Add(caseStmt);
                    conditions.Add(condition);
                    anyWildcard |= condition == "true";
                }

                if (cases.Count == 0)
                {
                    throw Unsupported("typeSwitch has no usable case in the compiled frame probe");
                }

                // 通配 case 落成裸 `else`（bareWildcard）：既是语料意图（兜底），也避免
                // `else if (true)` 这种让编译器判定后文不可达的形状。
                // 🔴 ref 形参不能进 lambda（CS1628）：先落成本地值再捕获。
                long baseNeededBits = neededBits;
                long baseVerifiedBits = verifiedBits;
                bool baseTrackable = trackable;
                EmitCaseChain(conditions, index => EmitProbeCaseBody(cases[index], scope, baseNeededBits, baseVerifiedBits, baseTrackable, typeStartVar), bareWildcard: true);

                // 通配 case（条件恒 true，语料里的「未知功能码兜底」）在链里已经必然 return ——
                // 再补一个尾部 return 会被编译器判成不可达代码（CS0162，本仓 0 警告纪律）。
                if (!anyWildcard)
                {
                    Line($"return {FrameFramingDesynchronized};");
                }

                return true;
            }

            /// <summary>帧长探针里一个 <c>typeSwitch</c> 案例体的发射（判别链分块后仍按原序逐案例调用）。</summary>
            private void EmitProbeCaseBody(TypeSwitchCase caseStmt, Scope scope, long neededBits, long verifiedBits, bool trackable, string? typeStartVar)
            {
                scope.Push();
                // 案例体沿用**类型**起点（见 EmitProbeMethod 上的 🔴）：引擎的
                // CurrentTypeStart 不会被 typeSwitch 案例体重置。
                long caseBits = neededBits;
                long caseVerified = verifiedBits;
                bool caseTrackable = trackable;
                bool terminated = EmitProbeFields(caseStmt.Fields, scope, ref caseBits, ref caseVerified, ref caseTrackable, typeStartVar);
                if (!terminated)
                {
                    Sym? total = scope.Lookup("totalFrameLength");
                    if (total is null)
                    {
                        Line($"return {FrameFramingDesynchronized};");
                    }
                    else
                    {
                        Line($"long total = {AsLong(new ExResult(total.Code, total.Flavor, total.TypeName))};");
                        Line($"return total > 0 && total <= int.MaxValue ? (int)total : {FrameFramingDesynchronized};");
                    }
                }

                scope.Pop();
            }

            /// <summary>
            ///     探针里的 <c>[array … terminated 'STATIC_CALL(…, readBuffer)']</c>：终止符扫描。
            ///     谓词走 span 通道（<see cref="MSpecCompiledTerminator" />）—— 零分配，且不看池化缓冲的脏尾
            ///     （<c>r.Buffer</c> 的长度严格等于 <c>availableBytes</c>）。
            /// </summary>
            private void EmitProbeTerminatedArray(ArrayField arrayField, Scope scope, string? typeStartVar)
            {
                if (arrayField.Type.IsComplex)
                {
                    throw Unsupported(
                        $"array '{arrayField.Name}': terminated arrays of complex elements are not supported by the compiled frame probe");
                }

                (string predicate, List<string> arguments) = ResolveProbeTerminator(arrayField.LoopExpression, arrayField.Name, scope);
                string argsName = "termArgs_" + Sanitize(arrayField.Name);

                Line("if (terminator is null)");
                Open();
                Line($"throw new NotSupportedException(\"terminated array '{arrayField.Name}' requires a compiled terminator handler\");");
                Close();

                if (arguments.Count > 0)
                {
                    Line($"Span<long> {argsName} = stackalloc long[{arguments.Count}];");
                }

                // 单字节快路径：家族声明了「该谓词 == buffer[position] == 常量」时，逐元素按整数比较直判，
                // 不再每次走委托（调用 + 名字分派 + span 传递）。解析一次，循环内零委托。
                // 只有无标量实参的形状可以声明白名单字节 —— 带实参的谓词语义由实参参与，不可能退化成单字节。
                //
                // 两条声明通道合成**一条**判据（同一名字只许在一条通道里声明，故非负值唯一）：
                //   纯单字节     → aheadLimit = 0：position 在窗口内 && buffer[position] == 字节
                //   单字节 + 前瞻 → aheadLimit = 1：position + 1 在窗口内 && buffer[position] == 字节
                // 前瞻形态给「终止符后可能还挂着半截双字节终止符」的家族（如 CR [LF]）用：
                // CR 落在窗口末字节时必须继续等，否则会切出不含 LF 的短帧。
                // 合成后循环内仍只有一次整数比较（多一个寄存器加），不额外分支。
                string? termRuleName = null;
                if (arguments.Count == 0)
                {
                    termRuleName = "termRule_" + Sanitize(arrayField.Name);
                    string aheadName = "termAhead_" + Sanitize(arrayField.Name);
                    string lookaheadName = "termLookahead_" + Sanitize(arrayField.Name);
                    Line($"int {termRuleName} = terminatorByte is null ? -1 : terminatorByte(\"{Escape(predicate)}\");");
                    Line($"int {aheadName} = 0;");
                    Line("if (terminatorByteLookahead is not null)");
                    Open();
                    Line($"int {lookaheadName} = terminatorByteLookahead(\"{Escape(predicate)}\");");
                    Line($"if ({lookaheadName} >= 0)");
                    Open();
                    Line($"{termRuleName} = {lookaheadName};");
                    Line($"{aheadName} = 1;");
                    Close();
                    Close();
                }

                string typeStartExpr = typeStartVar ?? "0";
                string argsExpr = arguments.Count > 0 ? ", " + argsName : ", default";
                string countName = "termCount_" + Sanitize(arrayField.Name);
                Line($"long {countName} = 0;");
                Line("int guard = 0;");
                Line("while (true)");
                Open();
                for (int i = 0; i < arguments.Count; i++)
                {
                    Line($"{argsName}[{i}] = {arguments[i]};");
                }

                if (termRuleName is not null)
                {
                    string aheadName = "termAhead_" + Sanitize(arrayField.Name);
                    Line($"if ({termRuleName} >= 0)");
                    Open();
                    Line($"if ((uint)(r.Position + {aheadName}) < (uint)r.Buffer.Length && r.Buffer[r.Position] == (byte){termRuleName})");
                    Open();
                    Line("break;");
                    Close();
                    Close();
                    Line($"else if (terminator(\"{predicate}\", r.Buffer, r.Position, {typeStartExpr}{argsExpr}))");
                    Open();
                    Line("break;");
                    Close();
                }
                else
                {
                    Line($"if (terminator(\"{predicate}\", r.Buffer, r.Position, {typeStartExpr}{argsExpr}))");
                    Open();
                    Line("break;");
                    Close();
                }
                Line("if (++guard > 100000)");
                Open();
                Line($"throw new InvalidOperationException(\"terminated array '{arrayField.Name}' did not terminate after 100000 elements\");");
                Close();
                Line("int beforePos = r.Position;");
                Line($"{ReadCall(arrayField.Type.DataType!, scope, "r")};");
                Line("if (r.Position <= beforePos)");
                Open();
                Line($"throw new InvalidOperationException(\"terminated array '{arrayField.Name}' element read consumed no bytes\");");
                Close();
                Line($"{countName}++;");
                Close();

                // 语料里的 `COUNT(body)`（A3C/A4C 的 etxIndex）要拿到扫描到的元素个数；
                // 探针不物化元素，只登记一个**计数代理**（零装箱）。索引 `body[i]` 在探针里不可用
                // —— 没有哪个家族的成帧探针对 terminated 数组按下标取值（有则此处会显式抛错）。
                scope.Declare(arrayField.Name, new Sym($"MSpecCompiledOps.CountProxyOf({countName})", Flavor.Object));
            }

            /// <summary>
            ///     取出 terminated 谓词的函数名与**标量实参**（<c>readBuffer</c> 那一位由 span 通道提供，不占位）。
            /// </summary>
            private (string Predicate, List<string> Arguments) ResolveProbeTerminator(Expression loopExpression, string fieldName, Scope scope) =>
                ResolveProbeSpanCall(loopExpression, fieldName, "terminated 谓词", scope);

            /// <summary>
            ///     取出 <c>STATIC_CALL(name, readBuffer, …)</c> 的函数名与**标量实参**（<c>readBuffer</c> 由 span
            ///     通道提供，不占 <c>arguments</c> 位）。
            /// </summary>
            /// <remarks>
            ///     形状约束（terminated 谓词与 [manualArray] 元素读共用）：函数名必须是字符串字面量、
            ///     <c>readBuffer</c> 必须出现一次、其余实参必须能落到 <c>long</c>。超出的形状显式抛
            ///     <see cref="Unsupported" /> ⇒ 探针整体回滚 —— 探针从不猜自己不认识的东西。
            /// </remarks>
            private (string Name, List<string> Arguments) ResolveProbeSpanCall(Expression expression, string fieldName, string what, Scope scope)
            {
                if (expression is not FunctionCallExpression call
                    || !call.Name.Equals("STATIC_CALL", StringComparison.Ordinal)
                    || call.Arguments.Count < 2
                    || call.Arguments[1] is not IdentifierExpression { Name: "readBuffer" })
                {
                    throw Unsupported(
                        $"{what} of '{fieldName}' must be STATIC_CALL(name, readBuffer, …) for the compiled probe");
                }

                if (call.Arguments[0] is not LiteralExpression { Kind: LiteralKind.String, Value: string name })
                {
                    throw Unsupported($"{what} of '{fieldName}': function name must be a string literal");
                }

                List<string> arguments = new();
                for (int i = 2; i < call.Arguments.Count; i++)
                {
                    arguments.Add(AsLong(Eval(call.Arguments[i], scope, "r")));
                }

                return (name, arguments);
            }

            /// <summary>
            ///     探针里的 <c>[manualArray … terminated]</c> —— 逐元素走 span 通道，**终止符是 peek-only**
            ///     （与引擎 <c>DecodeManualArrayField</c> 的 terminated 分支逐步同序）。
            /// </summary>
            /// <remarks>
            ///     <para>
            ///         元素读走**家族已实现的 span 通道**（<c>MSpecCompiledProbeStaticCall</c>，返回值 = 消费后的
            ///         游标位置）。为什么必须有这条通道：<c>manualArray</c> 的元素读是 C# 原语
            ///         （Vigor 的 <c>vigorReadData</c> 会「遇填充对整对跳过再读一个字节」），探针自己按元素宽度
            ///         推断推进量会在 <c>10 10</c> 填充对上错位 —— 而填充对里的第二个 <c>10</c> 紧跟 <c>03</c>
            ///         时会被误判成终止符（静默切短帧）。所以推进量只能由语料指定的原语给出。
            ///     </para>
            ///     <para>
            ///         🔴 与 <see cref="EmitProbeTerminatedArray" /> 的差别只有一处：那个是 <c>[array byte …]</c>
            ///         （元素读由元素类型决定），这里是 <c>[manualArray]</c>（元素读由语料原语决定）。
            ///         两者共用同一套「栈上实参 + 计数代理 + 100000 次上限」的形状。
            ///     </para>
            /// </remarks>
            private void EmitProbeManualArrayTerminated(ManualArrayField manualArray, Scope scope, string? typeStartVar)
            {
                if (!manualArray.LoopType.Equals("terminated", StringComparison.OrdinalIgnoreCase))
                {
                    throw Unsupported(
                        $"manualArray '{manualArray.Name}' with loop '{manualArray.LoopType}' is not covered by the compiled frame probe "
                        + "(only 'terminated' has a span equivalent)");
                }

                (string predicate, List<string> predicateArgs) =
                    ResolveProbeSpanCall(manualArray.LoopExpression, manualArray.Name, "terminated 谓词", scope);
                (string elementRead, List<string> elementArgs) =
                    ResolveProbeSpanCall(manualArray.ParseExpression, manualArray.Name, "manualArray 元素读", scope);

                Line("if (terminator is null)");
                Open();
                Line($"throw new NotSupportedException(\"manualArray '{Escape(manualArray.Name)}' requires a compiled terminator handler\");");
                Close();
                Line("if (staticCall is null)");
                Open();
                Line($"throw new NotSupportedException(\"manualArray '{Escape(manualArray.Name)}' requires a compiled probe static-call handler for '{Escape(elementRead)}'\");");
                Close();

                string typeStartExpr = typeStartVar ?? "typeStart";
                string predicateArgsName = "maTermArgs_" + Sanitize(manualArray.Name);
                string elementArgsName = "maReadArgs_" + Sanitize(manualArray.Name);
                if (predicateArgs.Count > 0)
                {
                    Line($"Span<long> {predicateArgsName} = stackalloc long[{predicateArgs.Count}];");
                }

                if (elementArgs.Count > 0)
                {
                    Line($"Span<long> {elementArgsName} = stackalloc long[{elementArgs.Count}];");
                }

                string predicateArgsExpr = predicateArgs.Count > 0 ? ", " + predicateArgsName : ", default";
                string elementArgsExpr = elementArgs.Count > 0 ? ", " + elementArgsName : ", default";
                string countName = "maCount_" + Sanitize(manualArray.Name);
                string guardName = "maGuard_" + Sanitize(manualArray.Name);

                // 单字节快路径（与 EmitProbeTerminatedArray 同一份契约，含「单字节 + 1 字节前瞻」变体）：
                // 解析一次，循环内零委托。
                string? termRuleName = null;
                if (predicateArgs.Count == 0)
                {
                    termRuleName = "maTermRule_" + Sanitize(manualArray.Name);
                    string aheadName = "maTermAhead_" + Sanitize(manualArray.Name);
                    string lookaheadName = "maTermLookahead_" + Sanitize(manualArray.Name);
                    Line($"int {termRuleName} = terminatorByte is null ? -1 : terminatorByte(\"{Escape(predicate)}\");");
                    Line($"int {aheadName} = 0;");
                    Line("if (terminatorByteLookahead is not null)");
                    Open();
                    Line($"int {lookaheadName} = terminatorByteLookahead(\"{Escape(predicate)}\");");
                    Line($"if ({lookaheadName} >= 0)");
                    Open();
                    Line($"{termRuleName} = {lookaheadName};");
                    Line($"{aheadName} = 1;");
                    Close();
                    Close();
                }

                Line($"long {countName} = 0;");
                Line($"int {guardName} = 0;");
                Line("while (true)");
                Open();
                for (int i = 0; i < predicateArgs.Count; i++)
                {
                    Line($"{predicateArgsName}[{i}] = {predicateArgs[i]};");
                }

                if (termRuleName is not null)
                {
                    string aheadName = "maTermAhead_" + Sanitize(manualArray.Name);
                    Line($"if ({termRuleName} >= 0)");
                    Open();
                    Line($"if ((uint)(r.Position + {aheadName}) < (uint)r.Buffer.Length && r.Buffer[r.Position] == (byte){termRuleName})");
                    Open();
                    Line("break;");
                    Close();
                    Close();
                    Line($"else if (terminator(\"{Escape(predicate)}\", r.Buffer, r.Position, {typeStartExpr}{predicateArgsExpr}))");
                    Open();
                    Line("break;");
                    Close();
                }
                else
                {
                    Line($"if (terminator(\"{Escape(predicate)}\", r.Buffer, r.Position, {typeStartExpr}{predicateArgsExpr}))");
                    Open();
                    Line("break;");
                    Close();
                }
                for (int i = 0; i < elementArgs.Count; i++)
                {
                    Line($"{elementArgsName}[{i}] = {elementArgs[i]};");
                }

                Line($"long next = MSpecCompiledOps.ProbeStaticCall(staticCall, \"{Escape(elementRead)}\", r.Buffer, r.Position, {typeStartExpr}{elementArgsExpr});");
                Line("if (next <= r.Position)");
                Open();
                Line($"throw new InvalidOperationException(\"manualArray '{Escape(manualArray.Name)}' element read consumed no bytes\");");
                Close();
                Line("if (next > r.Buffer.Length)");
                Open();
                Line("throw new MSpecBufferUnderrunException(r.Buffer.Length);");
                Close();
                Line("r.Seek((int)next);");
                Line($"if (++{guardName} > 100000)");
                Open();
                Line($"throw new InvalidOperationException(\"manualArray '{Escape(manualArray.Name)}' did not terminate after 100000 elements\");");
                Close();
                Line($"{countName}++;");
                Close();

                // 语料里的 `COUNT(body)` 要拿到扫描到的元素个数；探针不物化元素，只登记计数代理（零装箱）。
                scope.Declare(manualArray.Name, new Sym($"MSpecCompiledOps.CountProxyOf({countName})", Flavor.Object));
            }

            /// <summary>
            ///     探针里的 <c>STATIC_CALL(name, readBuffer, …)</c>（计数数组的长度表达式）：走 span 通道
            ///     （<see cref="Transport.MSpec.Compiled.MSpecCompiledProbeStaticCall" />）—— 零分配、
            ///     只看 <c>availableBytes</c> 窗口（<c>r.Buffer</c>），并把游标与类型起点原样交给处理器。
            /// </summary>
            /// <remarks>
            ///     <para>
            ///         形状约束与 terminated 谓词同款：函数名必须是字符串字面量，<c>readBuffer</c> 必须出现
            ///         一次（它由 span 通道提供、不占 <c>arguments</c> 位），其余实参必须是标量表达式
            ///         （能落到 <c>long</c>）。超出的形状显式抛 <see cref="Unsupported" /> ⇒ 探针整体回滚，
            ///         保持「探针从不猜自己不认识的东西」这条纪律。
            ///     </para>
            ///     <para>
            ///         🔴 实参里没有 <c>readBuffer</c> 的 <c>STATIC_CALL(…)</c> 在探针里也没有等价语义
            ///         （它们拿的是字段值/引擎产物，不是字节窗口），同样按不支持回滚。
            ///     </para>
            /// </remarks>
            private ExResult EmitProbeStaticCall(FunctionCallExpression call, Scope scope, string? readerName)
            {
                if (call.Arguments[0] is not LiteralExpression { Kind: LiteralKind.String, Value: string name })
                {
                    throw Unsupported("probe STATIC_CALL name must be a string literal");
                }

                if (readerName is null)
                {
                    throw Unsupported($"probe STATIC_CALL '{name}' needs a read cursor");
                }

                // 形态 2：`STATIC_CALL("f", <计数数组字段>)` —— 实参是已读数组的**元素值**、没有 readBuffer。
                // 探针不物化该数组（见 RemainingFieldsOnlyAsByteWindowArgument）：元素就是窗口里紧邻的字节，
                // 直接填进 stackalloc long[]（零分配），处理器拿到的 arguments 即元素值 ⇒ 与引擎侧
                // 「吃已物化列表」的语义同源，不另写一份算术。
                if (call.Arguments.Count == 2
                    && call.Arguments[1] is IdentifierExpression windowId
                    && scope.Lookup(windowId.Name) is { Window: { } window })
                {
                    string windowCount = Local("wl", windowId.Name);
                    string windowSpan = Local("wd", windowId.Name);
                    string windowIndex = Local("wi", windowId.Name);
                    Line($"int {windowCount} = (int){window.CountCode};");
                    Line($"Span<long> {windowSpan} = stackalloc long[{windowCount}];");
                    Line($"for (int {windowIndex} = 0; {windowIndex} < {windowCount}; {windowIndex}++)");
                    Open();
                    Line($"{windowSpan}[{windowIndex}] = r.Buffer[{window.StartCode} + {windowIndex}];");
                    Close();
                    return new ExResult(
                        $"MSpecCompiledOps.ProbeStaticCall(staticCall, \"{name}\", r.Buffer, r.Position, typeStart, {windowSpan})",
                        Flavor.Numeric);
                }

                List<string> arguments = new();
                bool sawReadBuffer = false;
                for (int i = 1; i < call.Arguments.Count; i++)
                {
                    if (call.Arguments[i] is IdentifierExpression { Name: "readBuffer" })
                    {
                        if (sawReadBuffer)
                        {
                            throw Unsupported($"probe STATIC_CALL '{name}' passes 'readBuffer' more than once");
                        }

                        sawReadBuffer = true;
                        continue;
                    }

                    arguments.Add(AsLong(Eval(call.Arguments[i], scope, readerName)));
                }

                if (!sawReadBuffer)
                {
                    throw Unsupported(
                        $"probe STATIC_CALL '{name}' must take 'readBuffer' as one of its arguments " +
                        "(only the span-window form has a compiled probe equivalent)");
                }

                // 标量实参走 stackalloc（C# 8 嵌套 stackalloc）：每次判定 0 堆分配。
                string argsExpr = arguments.Count > 0
                    ? "stackalloc long[] { " + string.Join(", ", arguments) + " }"
                    : "default(ReadOnlySpan<long>)";

                return new ExResult(
                    $"MSpecCompiledOps.ProbeStaticCall(staticCall, \"{name}\", r.Buffer, r.Position, typeStart, {argsExpr})",
                    Flavor.Numeric);
            }

            /// <summary>
            ///     探针里的「值不被用到的计数数组」：只推进游标 + 越界判据，**不建 List、不逐元素装箱**。
            /// </summary>
            /// <remarks>
            ///     <para>
            ///         语义与逐元素解码逐字节等价：<c>count &gt; 剩余字节</c> ⇒
            ///         <see cref="MSpecBufferUnderrunException" />（探针壳映射 NeedMoreData）；
            ///         负 count 是引擎的「NULL 数组」标记 ⇒ 一个字节都不吃。
            ///     </para>
            ///     <para>
            ///         <see cref="MSpecCompiledReader.Skip" /> 非位对齐时逐字节走 <c>ReadByte</c>，
            ///         与逐元素读的位流推进完全相同，因此这条快路径不会漂移。
            ///     </para>
            ///     <para>
            ///         名字仍登记为**计数代理**（<c>CountProxyOf</c>）：后文若用 <c>COUNT(x)</c> 仍拿到
            ///         元素个数；按下标取值只有在「名字被引用」时才可能发生，而那时本路径不会被选中。
            ///     </para>
            /// </remarks>
            private void EmitProbeSkipCountedArray(ArrayField arrayField, Scope scope, int elementBytes, bool keepByteWindow)
            {
                ExResult countExpr = Eval(arrayField.LoopExpression, scope, "r");
                string countLocal = Local("n", arrayField.Name);
                Line($"long {countLocal} = {AsLong(countExpr)};");
                Line($"if ({countLocal} > r.Remaining)");
                Open();
                Line("throw new MSpecBufferUnderrunException(r.Position);");
                Close();
                // 元素的字节区间在跳过**之前**记下：就是窗口里紧邻的一段（不拷贝、不物化）。
                string? startLocal = null;
                if (keepByteWindow)
                {
                    startLocal = Local("w", arrayField.Name);
                    Line($"int {startLocal} = r.Position;");
                }

                Line($"if ({countLocal} > 0)");
                Open();
                Line($"r.Skip((int)({countLocal} * {elementBytes}));");
                Close();
                scope.Declare(
                    arrayField.Name,
                    new Sym(
                        $"MSpecCompiledOps.CountProxyOf({countLocal})",
                        Flavor.Object,
                        window: startLocal is null ? null : new ByteWindow(startLocal, countLocal)));
            }

            /// <summary>
            ///     <paramref name="start" /> 起的字段里是否还引用名字 <paramref name="name" />，
            ///     用于帧面填充段的「段字节会不会被求值」判据。
            /// </summary>
            /// <remarks>
            ///     与 <see cref="RemainingFieldsMention" /> 的差别只有一条：<c>[checksum] verify='false'</c> 的
            ///     字段在探针里**只读不验**（表达式从不求值），它对段字节的引用不影响帧长判据 ——
            ///     把它算成「引用」会让整族语料的探针无故回滚（Vigor 五个帧根的首轮实测）。
            ///     <c>verify='true'</c>（默认）的校验和会被求值，照常按引用处理：段字节错 ⇒ 判据错。
            /// </remarks>
            private bool ProbeReferencesSegmentBytes(List<FieldDefinition> fields, int start, string name)
            {
                for (int i = start; i < fields.Count; i++)
                {
                    if (fields[i] is ChecksumField checksum && !IsChecksumVerifiedAtGenerationTime(checksum))
                    {
                        continue;
                    }

                    if (ProbeFieldMentions(fields[i], name))
                    {
                        return true;
                    }
                }

                return false;
            }

            /// <summary>
            ///     <paramref name="start" /> 起的字段里是否还引用名字 <paramref name="name" />
            ///     （探针决定「计数数组要不要物化」用；认不出的字段一律按**被引用**处理）。
            /// </summary>
            private bool RemainingFieldsMention(List<FieldDefinition> fields, int start, string name)
            {
                for (int i = start; i < fields.Count; i++)
                {
                    if (ProbeFieldMentions(fields[i], name))
                    {
                        return true;
                    }
                }

                return false;
            }

            /// <summary>单个字段是否引用名字 <paramref name="name" />（保守：不确定 ⇒ <c>true</c>）。</summary>
            private bool ProbeFieldMentions(FieldDefinition field, string name) => field switch
            {
                SimpleField or ReservedField or DiscriminatorField or EnumField => false,
                ConstField cf => ProbeExpressionMentions(cf.Expected, name),
                ArrayField af => af.Type.IsComplex || ProbeExpressionMentions(af.LoopExpression, name),
                VirtualField vf => vf.ValueExpression is null || ProbeExpressionMentions(vf.ValueExpression, name),
                ImplicitField imf => ProbeExpressionMentions(imf.SerializeExpression, name),
                OptionalField opt => opt.Condition is null || ProbeExpressionMentions(opt.Condition, name),
                ChecksumField cf => ProbeExpressionMentions(cf.ChecksumExpression, name),
                ValidationField vf => ProbeExpressionMentions(vf.ValidationExpression, name),
                PaddingField pf => ProbeExpressionMentions(pf.PaddingValue, name)
                    || ProbeExpressionMentions(pf.TimesPadding, name),
                TypeSwitchField ts => ts.Cases.Exists(c => RemainingFieldsMention(c.Fields, 0, name)),
                _ => true
            };

            /// <summary>表达式是否引用名字 <paramref name="name" />（保守：认不出的节点 ⇒ <c>true</c>）。</summary>
            private static bool ProbeExpressionMentions(Expression expression, string name) => expression switch
            {
                IdentifierExpression id => id.Name == name,
                LiteralExpression => false,
                BinaryExpression bin => ProbeExpressionMentions(bin.Left, name) || ProbeExpressionMentions(bin.Right, name),
                UnaryExpression un => ProbeExpressionMentions(un.Operand, name),
                ConditionalExpression cond => ProbeExpressionMentions(cond.Condition, name)
                    || ProbeExpressionMentions(cond.TrueExpression, name)
                    || ProbeExpressionMentions(cond.FalseExpression, name),
                GroupedExpression grp => ProbeExpressionMentions(grp.Inner, name),
                StringWrappedExpression sw => ProbeExpressionMentions(sw.Inner, name),
                CastExpression cast => ProbeExpressionMentions(cast.Target, name),
                FieldAccessExpression fa => ProbeExpressionMentions(fa.Target, name),
                ArrayIndexExpression ai => ProbeExpressionMentions(ai.Target, name) || ProbeExpressionMentions(ai.Index, name),
                MemberCallExpression mc => ProbeExpressionMentions(mc.Target, name) || mc.Arguments.Exists(a => ProbeExpressionMentions(a, name)),
                FunctionCallExpression fc => fc.Arguments.Exists(a => ProbeExpressionMentions(a, name)),
                _ => true
            };

            /// <summary>
            ///     计数数组能否以「窗口字节切片」满足后随 <c>STATIC_CALL</c> 的实参
            ///     （元素必须单字节、<c>count</c> 型、且只作直接实参被引用）。
            /// </summary>
            private bool CanUseProbeByteWindow(ArrayField arrayField, List<FieldDefinition> fields, int start)
            {
                if (arrayField.Type.IsComplex
                    || !arrayField.LoopType.Equals("count", StringComparison.OrdinalIgnoreCase)
                    || TypeBits(arrayField.Type) != 8)
                {
                    return false;
                }

                return RemainingFieldsOnlyAsByteWindowArgument(fields, start, arrayField.Name);
            }

            /// <summary>
            ///     后随字段对 <paramref name="name" /> 的引用是否**只**出现在
            ///     <c>STATIC_CALL("…", …, name)</c> 的直接实参位置（且该调用不带 <c>readBuffer</c>）。
            /// </summary>
            /// <remarks>
            ///     <para>
            ///         这种引用由「窗口字节切片」满足（见 <see cref="ByteWindow" />）：数组元素就是
            ///         判定窗口里紧邻的一段连续字节，探针不必把元素物化成 List ⇒ 帧长判定保持零分配。
            ///     </para>
            ///     <para>
            ///         任何其他位置的引用（<c>name[0]</c>、<c>COUNT(name)</c>、算术、成员访问）都返回
            ///         <c>false</c> ⇒ 调用方退回「物化数组」的既有路径。认不出的节点按有非窗口引用处理
            ///         （保守），与 <see cref="ProbeExpressionMentions" /> 的口径一致。
            ///     </para>
            /// </remarks>
            private bool RemainingFieldsOnlyAsByteWindowArgument(List<FieldDefinition> fields, int start, string name)
            {
                bool mentioned = false;
                for (int i = start; i < fields.Count; i++)
                {
                    foreach (Expression expression in ProbeFieldExpressions(fields[i]))
                    {
                        if (!ProbeExpressionMentions(expression, name))
                        {
                            continue;
                        }

                        mentioned = true;
                        if (HasNonWindowMention(expression, name))
                        {
                            return false;
                        }
                    }
                }

                return mentioned;
            }

            /// <summary>字段里出现的全部表达式（与 <see cref="ProbeFieldMentions" /> 的分支一一对应）。</summary>
            private static IEnumerable<Expression> ProbeFieldExpressions(FieldDefinition field)
            {
                switch (field)
                {
                    case ConstField cf:
                        yield return cf.Expected;
                        break;

                    case ArrayField af:
                        yield return af.LoopExpression;
                        break;

                    case VirtualField vf when vf.ValueExpression is not null:
                        yield return vf.ValueExpression;
                        break;

                    case ImplicitField imf:
                        yield return imf.SerializeExpression;
                        break;

                    case OptionalField opt when opt.Condition is not null:
                        yield return opt.Condition;
                        break;

                    case ChecksumField chk:
                        yield return chk.ChecksumExpression;
                        break;

                    case ValidationField val:
                        yield return val.ValidationExpression;
                        break;

                    case PaddingField pad:
                        yield return pad.PaddingValue;
                        yield return pad.TimesPadding;
                        break;

                    case TypeSwitchField tsw:
                        foreach (TypeSwitchCase tswCase in tsw.Cases)
                        {
                            foreach (Expression nested in tswCase.Fields.SelectMany(ProbeFieldExpressions))
                            {
                                yield return nested;
                            }
                        }

                        break;

                    case OptionalField opt when opt.Condition is null:
                    case VirtualField vf when vf.ValueExpression is null:
                        // 这两个缺口在 ProbeFieldMentions 里是「保守 true」：没有表达式可枚举，交给调用方
                        // 用 ProbeFieldMentions 的结论兜住 —— 这里不产节点，避免把保守结论洗成 false。
                        yield break;

                    default:
                        yield break;
                }
            }

            /// <summary>
            ///     表达式里是否存在对 <paramref name="name" /> 的**非窗口形态**引用。
            /// </summary>
            /// <param name="expression">待检查的表达式。</param>
            /// <param name="name">数组字段名。</param>
            /// <param name="inWindowArgument">当前节点是否已处在合法窗口实参位置（递归用）。</param>
            private static bool HasNonWindowMention(Expression expression, string name, bool inWindowArgument = false)
            {
                switch (expression)
                {
                    case IdentifierExpression id:
                        return !inWindowArgument && string.Equals(id.Name, name, StringComparison.Ordinal);

                    case FunctionCallExpression call:
                    {
                        bool windowShape = string.Equals(call.Name, "STATIC_CALL", StringComparison.OrdinalIgnoreCase)
                            && call.Arguments.Count >= 2
                            && !call.Arguments.Exists(a => a is IdentifierExpression { Name: "readBuffer" });
                        for (int i = 0; i < call.Arguments.Count; i++)
                        {
                            bool direct = windowShape
                                && i >= 1
                                && call.Arguments[i] is IdentifierExpression argId
                                && string.Equals(argId.Name, name, StringComparison.Ordinal);
                            if (HasNonWindowMention(call.Arguments[i], name, direct))
                            {
                                return true;
                            }
                        }

                        return false;
                    }

                    case BinaryExpression binary:
                        return HasNonWindowMention(binary.Left, name)
                            || HasNonWindowMention(binary.Right, name);

                    case UnaryExpression unary:
                        return HasNonWindowMention(unary.Operand, name);

                    case ConditionalExpression conditional:
                        return HasNonWindowMention(conditional.Condition, name)
                            || HasNonWindowMention(conditional.TrueExpression, name)
                            || HasNonWindowMention(conditional.FalseExpression, name);

                    case GroupedExpression grouped:
                        return HasNonWindowMention(grouped.Inner, name, inWindowArgument);

                    case StringWrappedExpression wrapped:
                        return HasNonWindowMention(wrapped.Inner, name, inWindowArgument);

                    case CastExpression cast:
                        return HasNonWindowMention(cast.Target, name);

                    case FieldAccessExpression access:
                        return HasNonWindowMention(access.Target, name);

                    case ArrayIndexExpression indexed:
                        return HasNonWindowMention(indexed.Target, name)
                            || HasNonWindowMention(indexed.Index, name);

                    case MemberCallExpression memberCall:
                        return HasNonWindowMention(memberCall.Target, name)
                            || memberCall.Arguments.Exists(a => HasNonWindowMention(a, name));

                    case LiteralExpression:
                    case WildcardExpression:
                    case ArrayLoopTypeExpression:
                        return false;

                    default:
                        // 未知节点：保守当作「有非窗口引用」，宁可让探针物化数组，也不猜。
                        return true;
                }
            }

            /// <summary>
            ///     探针字段的固定位宽（用于生成「字节不够 ⇒ NeedMoreData」的预检）。
            ///     返回 <c>0</c> = 不占字节（virtual）；<c>-1</c> = 非定宽（其后不再生成预检，退回异常通道）。
            /// </summary>
            private long ProbeFieldBits(FieldDefinition field)
            {
                switch (field)
                {
                    case VirtualField:
                        return 0;

                    case SimpleField sf:
                        return TypeBits(sf.Type);
                    case ConstField cf:
                        return TypeBits(cf.Type);
                    case ImplicitField imf:
                        return DataTypeBits(imf.Type);
                    case ReservedField rf:
                        return DataTypeBits(rf.Type);
                    case DiscriminatorField df:
                        return TypeBits(df.Type);
                    case EnumField ef:
                        return TypeBits(ef.Type);
                    default:
                        return -1;
                }
            }

            /// <summary>
            ///     <c>[const string N "…"]</c> 是否可走「按字节比」的零分配快路径。
            /// </summary>
            /// <remarks>
            ///     只在生成期可证等价时才放行：整字节宽度（<c>N % 8 == 0</c>）、期望值是字符串字面量、
            ///     字面量非空且 UTF-8 字节数恰等于 <c>N/8</c>、全为 ASCII（&lt; 0x80，无 NUL）。
            ///     其余形状返回 false，调用方仍走 <c>ReadString</c> + 值比较（语义不变）。
            /// </remarks>
            private static bool TryAsciiConstLiteral(ConstField field, out string literal, out int bytes)
            {
                literal = string.Empty;
                bytes = 0;
                if (field.Type.IsComplex
                    || field.Type.DataType is not { } dataType
                    || dataType.Base != "string"
                    || dataType.Size is not int size
                    || size <= 0
                    || size % 8 != 0)
                {
                    return false;
                }

                if (field.Expected is not LiteralExpression { Kind: LiteralKind.String, Value: string text }
                    || text.Length == 0
                    || text.Length != size / 8)
                {
                    return false;
                }

                foreach (char ch in text)
                {
                    if (ch >= 0x80 || ch == '\0')
                    {
                        return false;
                    }
                }

                literal = "\"" + Escape(text) + "\"";
                bytes = size / 8;
                return true;
            }

            private long TypeBits(TypeReference type)
            {
                if (!type.IsComplex)
                {
                    return DataTypeBits(type.DataType!);
                }

                return _enums.TryGetValue(type.ComplexTypeName!, out EnumDefinition? enumDef)
                    ? DataTypeBits(enumDef.BaseType!)
                    : -1;
            }

            /// <summary>
            ///     按语料类型名编码子类型的通道（<see cref="MSpecCompiledTypeEncoder" />）。
            /// </summary>
            /// <remarks>
            ///     给 <c>STATIC_CALL("rtuCrcCheck", address, pdu)</c> 这类「处理器必须先把某个字段值
            ///     序列化成字节再算校验」的用法：生成代码本来就有逐类型的 <c>Enc_</c>，这里只做
            ///     名字分派，处理器于是不必再回调运行期引擎（4c 收口删引擎的前置）。
            ///     未覆盖的类型名返回 <c>null</c> —— 调用方必须据此显式失败，不得猜。
            /// </remarks>
            private void EmitTypeEncoder()
            {
                Line("/// <summary>按语料类型名编码一个值（<c>STATIC_CALL</c> 处理器序列化子类型用）；未覆盖返回 <c>null</c>。</summary>");
                Line("internal static byte[]? EncodeType(string typeName, Dictionary<string, object> values, Dictionary<string, object>? parameters, Func<string, object?[], object?>? staticCall)");
                Open();
                Line("switch (typeName)");
                Open();
                foreach (string typeName in _reachable)
                {
                    ComplexTypeDefinition def = _types[typeName];
                    if (def is EnumDefinition)
                    {
                        continue;
                    }

                    List<Argument> parameters = ParametersOf(def);
                    Line($"case \"{def.Name}\":");
                    Open();
                    Line("if (values is null)");
                    Open();
                    Line("return null;");
                    Close();
                    EmitParameterExtraction(parameters, "parameters");
                    if (parameters.Count > 0)
                    {
                        Line(string.Empty);
                    }

                    string guard = BuildSupportGuard(def, parameters);
                    if (guard.Length > 0)
                    {
                        Line($"if (!({guard}))");
                        Open();
                        Line("return null;");
                        Close();
                        Line(string.Empty);
                    }

                    Line("MSpecCompiledWriter w = new(64);");
                    EmitTypeByteOrder("w", def);
                    string args = ArgList(
                        parameters, forDecode: false, TypeNeedsLastItem(def.Name), LastItemFromParameters);
                    Line($"Enc_{def.Name}(w, values{args});");
                    Line("w.ApplyPendingChecksums();");
                    Line("return w.ToArray();");
                    Close();
                }

                Line("default: return null;");
                Close();
                Close();

                Line("/// <summary>");
                Line("///     按语料类型名把一个值序列化并**追加**到引擎序列化上下文 —— <c>[manualArray]</c>");
                Line("///     的元素写通道（语义 = 引擎 <c>EncodeTypeWithContext</c>：写进同一个上下文，");
                Line("///     写出的字节序即最终帧的字节序）。未覆盖返回 <c>null</c>。");
                Line("/// </summary>");
                Line("internal static byte[]? EncodeTypeAtContext(string typeName, Transport.MSpec.Runtime.SerializeContext context, Dictionary<string, object> values, Dictionary<string, object>? parameters, Func<string, object?[], object?>? staticCall)");
                Open();
                Line("byte[]? encoded = EncodeType(typeName, values, parameters, staticCall);");
                Line("if (encoded is null)");
                Open();
                Line("return null;");
                Close();
                Line("context.WriteBytes(encoded);");
                Line("return encoded;");
                Close();

                EmitTypeLength();
            }

            /// <summary>
            ///     按语料类型名计算线上字节长的通道（<see cref="MSpecCompiledTypeLength" />）。
            /// </summary>
            /// <remarks>
            ///     生成代码本来就有逐类型的 <c>Len_</c> 结构走查（回归：<c>[implicit]</c> 按声明宽度、
            ///     <c>[manual]</c> 按语料长度表达式），这里只做名字分派 + 位→字节换算
            ///     （<c>MSpecCompiledOps.ToBytes</c>，与引擎 <c>ComputeLengthInBytes</c> 的
            ///     <c>(bits + 7) / 8</c> 同一口径）。给 <c>STATIC_CALL</c> 处理器「先量长、再写长度字段」
            ///     用（子字段的 <c>lengthInBytes</c>）—— 迁移前它们回调运行期引擎的
            ///     <c>ComputeLengthInBytes</c>。
            /// </remarks>
            private void EmitTypeLength()
            {
                Line("/// <summary>按语料类型名计算线上字节长（结构走查，不写字节）；未覆盖返回 <c>null</c>。</summary>");
                Line("internal static int? ComputeLength(string typeName, Dictionary<string, object> values, Dictionary<string, object>? parameters, Func<string, object?[], object?>? staticCall)");
                Open();
                Line("switch (typeName)");
                Open();
                foreach (string typeName in _reachable)
                {
                    ComplexTypeDefinition def = _types[typeName];
                    if (def is EnumDefinition)
                    {
                        continue;
                    }

                    List<Argument> parameters = ParametersOf(def);
                    Line($"case \"{def.Name}\":");
                    Open();
                    Line("if (values is null)");
                    Open();
                    Line("return null;");
                    Close();
                    EmitParameterExtraction(parameters, "parameters");
                    if (parameters.Count > 0)
                    {
                        Line(string.Empty);
                    }

                    string guard = BuildSupportGuard(def, parameters);
                    if (guard.Length > 0)
                    {
                        Line($"if (!({guard}))");
                        Open();
                        Line("return null;");
                        Close();
                        Line(string.Empty);
                    }

                    string args = ArgList(
                        parameters, forDecode: true, TypeNeedsLastItem(def.Name), LastItemFromParameters);
                    Line($"return (int)MSpecCompiledOps.ToBytes(Len_{def.Name}(values{args}, staticCall));");
                    Close();
                }

                Line("default: return null;");
                Close();
                Close();
            }

            private void EmitTypeDecoder()
            {
                Line("/// <summary>按语料类型名解码子类型（读游标由调用方持有并推进）；未覆盖返回 <c>null</c>。</summary>");
                Line("internal static Dictionary<string, object?>? DecodeTypeAt(string typeName, ref MSpecCompiledReader r, Dictionary<string, object>? parameters, Func<string, object?[], object?>? staticCall)");
                Open();
                Line("switch (typeName)");
                Open();
                foreach (string typeName in _reachable)
                {
                    ComplexTypeDefinition def = _types[typeName];
                    if (def is EnumDefinition)
                    {
                        continue;
                    }

                    List<Argument> parameters = ParametersOf(def);
                    Line($"case \"{def.Name}\":");
                    Open();
                    EmitParameterExtraction(parameters, "parameters");
                    if (parameters.Count > 0)
                    {
                        Line(string.Empty);
                    }

                    string guard = BuildSupportGuard(def, parameters);
                    if (guard.Length > 0)
                    {
                        Line($"if (!({guard}))");
                        Open();
                        Line("return null;");
                        Close();
                        Line(string.Empty);
                    }

                    EmitTypeByteOrder("r", def);
                    string args = ArgList(
                        parameters, forDecode: true, TypeNeedsLastItem(def.Name), LastItemFromParameters);
                    Line($"return Dec_{def.Name}(ref r{args}, staticCall);");
                    Close();
                }

                Line("default: return null;");
                Close();
                Close();

                Line("/// <summary>按语料类型名解码一段字节（子报文 / 嵌入 PDU 用）；未覆盖返回 <c>null</c>。</summary>");
                Line("internal static Dictionary<string, object?>? DecodeType(string typeName, ReadOnlyMemory<byte> data, Dictionary<string, object>? parameters, Func<string, object?[], object?>? staticCall)");
                Open();
                Line("MSpecCompiledReader reader = new(data);");
                Line("return DecodeTypeAt(typeName, ref reader, parameters, staticCall);");
                Close();

                Line("/// <summary>");
                Line("///     按语料类型名在引擎解析上下文上解码一个子类型，并把推进后的游标写回上下文 ——");
                Line("///     <c>[manualArray]</c> 的元素读通道（语义 = 引擎 <c>DecodeTypeWithContext</c>：");
                Line("///     按语料**声明**宽度消费，不按线上长度字段跳过剩余字节）。");
                Line("/// </summary>");
                Line("internal static Dictionary<string, object?>? DecodeTypeAtContext(string typeName, Transport.MSpec.Runtime.ParseContext context, Dictionary<string, object>? parameters, Func<string, object?[], object?>? staticCall)");
                Open();
                Line("MSpecCompiledReader reader = new(context.Buffer);");
                Line("reader.Seek(context.Position, context.BitPosition);");
                Line("reader.ByteOrder = context.ByteOrder;");
                Line("try");
                Open();
                Line("return DecodeTypeAt(typeName, ref reader, parameters, staticCall);");
                Close();
                Line("finally");
                Open();
                Line("// 失败也要写回（引擎 DecodeTypeWithContext 的游标是被解码过程就地推进的：");
                Line("// 半途失败时停在哪里就是哪里 —— 这里保持同一语义，不留下一个「悄悄回滚」的分叉）。");
                Line("context.Seek(reader.Position, reader.BitPosition);");
                Close();
                Close();
            }

            /// <summary>
            ///     枚举成员名 → 线上值（<c>[enum]</c> 的 wire 常量）。
            /// </summary>
            /// <remarks>
            ///     宿主 codec 的「解码值 → 协议响应」映射需要它：枚举字段
            ///     解出来是成员名（如 <c>OK</c> / <c>ACCESS_DENIED</c>），
            ///     判定与上抛要用线上值。迁移前这步回调引擎的
            ///     <c>ResolveEnumMemberToRaw</c>，是最后一处运行期求值之一。
            /// </remarks>
            private void EmitEnumResolver()
            {
                Line("/// <summary>枚举成员名 → 线上值（未命中的成员 / 枚举名返回 <c>null</c>，调用方不得猜测）。</summary>");
                Line("internal static long? ResolveEnumMember(string enumName, string member)");
                Open();
                Line("switch (enumName)");
                Open();
                foreach (EnumDefinition enumDef in _enums.Values.OrderBy(e => e.Name, StringComparer.Ordinal))
                {
                    // 🔴 字符串基枚举（`[enum string N]`）没有**数值**线上值 —— 本解析器的返回类型是
                    //    `long?`，塞文本就是 CS0029。引擎同位置（ResolveEnumMemberToRaw → ToLong("F")）
                    //    会抛 FormatException；编译式这里选择「无值」：调用方拿到 null 必须显式失败
                    //    （本通道的解码/编码走 EnumStr_ / EnumWireStr_，不需要这条）。
                    if (IsStringBaseEnum(enumDef))
                    {
                        _notes.Add($"enum resolver skipped '{enumDef.Name}': string-based enum has no numeric wire value");
                        continue;
                    }

                    // 只覆盖**每个成员都有编译期常量线上值**的枚举：像 ControllerType 这类纯类型参数枚举
                    // （`[ANY]` … 纯类型参数枚举，成员没有线上值）这种根本没有「成员名 → 线上值」
                    // 的语义，硬发射只会得到一堆 `null`。跳过并留一条 note（调用方拿到 null 会显式失败）。
                    Dictionary<string, string> memberValues = new(StringComparer.Ordinal);
                    bool complete = true;
                    foreach (EnumValue value in enumDef.Values)
                    {
                        ExResult? raw = value.ValueExpression is null ? null : TryEvalConst(value.ValueExpression);
                        if (raw is null)
                        {
                            complete = false;
                            break;
                        }

                        memberValues[value.Name] = NumericEnumConst(raw);
                    }

                    if (!complete || memberValues.Count == 0)
                    {
                        _notes.Add($"enum resolver skipped '{enumDef.Name}': members have no compile-time wire values");
                        continue;
                    }

                    Line($"case \"{enumDef.Name}\":");
                    Open();
                    Line("switch (member)");
                    Open();
                    foreach (KeyValuePair<string, string> member in memberValues)
                    {
                        Line($"case \"{member.Key}\": return {member.Value};");
                    }

                    Line("default: return null;");
                    Close();
                    Close();
                }

                Line("default: return null;");
                Close();
                Close();
            }

            private void EmitDescriptor()
            {
                List<string> rootNames = _request.RootTypeNames.Count > 0
                    ? _request.RootTypeNames
                    : new List<string> { _request.RootTypeName };

                string KeyOf(string rootName) =>
                    _request.RootKeys.TryGetValue(rootName, out string? explicitKey) ? explicitKey : rootName;

                foreach (string keyedRoot in _request.RootKeys.Keys)
                {
                    if (!rootNames.Contains(keyedRoot))
                    {
                        throw Unsupported(
                            $"MSpecCompiledCodec key targets root '{keyedRoot}', which is not one of the declared roots "
                            + $"({string.Join(", ", rootNames)})");
                    }
                }

                string key = KeyOf(rootNames[0]);

                Line("/// <summary>本 codec 的注册描述（<c>MSpecCompiledCodecs</c> 按注册键索引）。</summary>");
                if (rootNames.Count == 1)
                {
                    Line($"internal static readonly MSpecCompiledCodecDescriptor Descriptor = new(\"{rootNames[0]}\", DecodeRoot{_rootSuffixes[rootNames[0]]}, EncodeRoot{_rootSuffixes[rootNames[0]]}, EncodeType, DecodeType, DecodeTypeAtContext, EncodeTypeAtContext, ComputeLength, ResolveEnumMember, _probes, \"{key}\");");
                    Line(string.Empty);
                    Line("/// <summary>模块初始化即注册（编译式通道自注册；没有注册 = 该协议仍走运行期引擎）。</summary>");
                    Line("[System.Runtime.CompilerServices.ModuleInitializer]");
                    Line("internal static void RegisterCompiledCodec() => MSpecCompiledCodecs.Register(Descriptor);");
                    return;
                }

                Line("internal static readonly MSpecCompiledCodecDescriptor[] Descriptors =");
                Open();
                for (int i = 0; i < rootNames.Count; i++)
                {
                    string rootName = rootNames[i];
                    string rootKey = KeyOf(rootName);
                    Line($"new MSpecCompiledCodecDescriptor(\"{rootName}\", DecodeRoot{_rootSuffixes[rootName]}, EncodeRoot{_rootSuffixes[rootName]}, EncodeType, DecodeType, DecodeTypeAtContext, EncodeTypeAtContext, ComputeLength, ResolveEnumMember, _probes, \"{rootKey}\"),");
                }

                Close(";");
                Line(string.Empty);
                Line("/// <summary>模块初始化即注册（多根：每个根一个描述符，共享类型级通道与成帧探针）。</summary>");
                Line("[System.Runtime.CompilerServices.ModuleInitializer]");
                Line("internal static void RegisterCompiledCodec()");
                Open();
                Line("foreach (MSpecCompiledCodecDescriptor descriptor in Descriptors)");
                Open();
                Line("MSpecCompiledCodecs.Register(descriptor);");
                Close();
                Close();
            }

            // 表达式编译

            private ExResult Eval(Expression expression, Scope scope, string? readerName)
            {
                switch (expression)
                {
                    case LiteralExpression lit:
                        return EvalLiteral(lit);

                    case ArrayIndexExpression index:
                    {
                        ExResult target = Eval(index.Target, scope, readerName);
                        ExResult position = Eval(index.Index, scope, readerName);
                        return new ExResult(
                            $"MSpecCompiledOps.Index({AsObject(target)}, {AsLong(position)})",
                            Flavor.Object);
                    }

                    case IdentifierExpression id:
                        return ResolveName(id.Name, scope, readerName);

                    case ArrayLoopTypeExpression alt:
                        // Expression.g4 把裸 `count` / `length` / `terminated` 词法成数组循环关键字
                        // （ArrayLoopTypeExpression），引擎求值时也**先查变量**再退化成名字字符串
                        // （EvaluateArrayLoopType）。语料里 `length` 既是帧长字段名也是循环关键字，
                        // 不把这条通道接上，`'(length + 6) >= 7 …'` 会把字段名当字符串算。
                        return ResolveName(alt.Value, scope, readerName);

                    case GroupedExpression grp:
                        return Eval(grp.Inner, scope, readerName);

                    case StringWrappedExpression sw:
                        return Eval(sw.Inner, scope, readerName);

                    case BinaryExpression bin:
                        return EvalBinary(bin, scope, readerName);

                    case UnaryExpression un:
                        return EvalUnary(un, scope, readerName);

                    case ConditionalExpression cond:
                    {
                        ExResult condition = Eval(cond.Condition, scope, readerName);
                        ExResult whenTrue = Eval(cond.TrueExpression, scope, readerName);
                        ExResult whenFalse = Eval(cond.FalseExpression, scope, readerName);
                        // 数值两支才落 double（引擎 EvaluateConditional 是 object 语义）；
                        // 枚举名/对象两支**不得**转数值 —— `?peekedByte:secondPeek` 的值是枚举成员名
                        // （'EMPTY'），硬转 ToDouble 会 FormatException（编码路径首轮实测）。
                        if (whenTrue.Flavor == Flavor.Numeric && whenFalse.Flavor == Flavor.Numeric)
                        {
                            string numericCode = $"({AsBool(condition)} ? {Numeric(whenTrue, true)} : {Numeric(whenFalse, true)})";
                            return new ExResult(numericCode, Flavor.Numeric, null, true);
                        }

                        Flavor flavor = whenTrue.Flavor == whenFalse.Flavor ? whenTrue.Flavor : Flavor.Object;
                        return new ExResult($"({AsBool(condition)} ? {AsObject(whenTrue)} : {AsObject(whenFalse)})", flavor);
                    }

                    case FieldAccessExpression fa:
                        return EvalFieldAccess(fa, scope, readerName);

                    case FunctionCallExpression fc:
                        return EvalFunctionCall(fc, scope, readerName);

                    case WildcardExpression:
                        return new ExResult("\"*\"", Flavor.String);

                    case CastExpression cast:
                    {
                        ExResult target = Eval(cast.Target, scope, readerName);
                        return cast.TypeName.ToUpperInvariant() switch
                        {
                            "UINT" or "INT" or "LONG" => new ExResult(AsLong(target), Flavor.Numeric),
                            "FLOAT" or "DOUBLE" => new ExResult($"MSpecExpressionEvaluator.ToDouble({AsObject(target)})", Flavor.Numeric, null, true),
                            "STRING" => new ExResult($"({AsObject(target)}?.ToString() ?? string.Empty)", Flavor.String),
                            "BOOL" => new ExResult(AsBool(target), Flavor.Bool),
                            _ => target
                        };
                    }

                    default:
                        throw Unsupported($"expression node {expression.GetType().Name} is not supported by the compiled emitter");
                }
            }

            /// <summary>
            ///     标识符解析（标识符与数组循环关键字共用）：本地变量 → 编码/长度面的 values 键 → 名字字符串
            ///     （引擎 <c>EvaluateIdentifier</c> 的三段口径）。
            /// </summary>
            private ExResult ResolveName(string name, Scope scope, string? readerName)
            {
                if (name == "true")
                {
                    return new ExResult("true", Flavor.Bool);
                }

                if (name == "false")
                {
                    return new ExResult("false", Flavor.Bool);
                }

                if (name == "null")
                {
                    return new ExResult("null", Flavor.Object);
                }

                if (name == "curPos")
                {
                    // 引擎两个方向都注入 curPos = PositionInCurrentType（相对**当前类型**起点）：
                    // 解码侧读游标、编码侧写缓冲各自维护类型起点（Dec_/Enc_ 入口记录）。
                    // 编码方向的 [checksum] 例外：表达式活在回填 lambda 里（整帧写完后才求值），
                    // 因此必须用字段位置冻结下来的那个偏移（见 _frozenCurPosLocal）。
                    if (_frozenCurPosLocal is string frozenPos)
                    {
                        return new ExResult($"(long){frozenPos}", Flavor.Numeric);
                    }

                    if (readerName is not null)
                    {
                        return new ExResult($"(long){readerName}.PositionInCurrentType", Flavor.Numeric);
                    }

                    if (_writerInScope)
                    {
                        return new ExResult("(long)w.PositionInCurrentType", Flavor.Numeric);
                    }

                    throw Unsupported("'curPos' is only resolvable on the decode/encode sides, not in a length walk");
                }

                // [manual] / terminated / validation 的处理器上下文：语料把 readBuffer（读侧）/
                // writeBuffer（写侧）作为 STATIC_CALL 实参传出去，处理器签名收的是引擎的
                // ParseContext / SerializeContext 类实例 —— 生成代码为这一次字段求值建了一个
                // 同窗口视图（见 EmitDecodeManualField / EmitTerminatedArrayField）。
                if ((name == "readBuffer" || name == "writeBuffer") && _manualContextVar is string bufferVar)
                {
                    return new ExResult(bufferVar, Flavor.Object);
                }

                // [manual] 编码方向：引擎把字段值以 `_value` 灌进求值变量表。
                if (name == "_value" && _manualValueExpr is string manualValue)
                {
                    return new ExResult(manualValue, Flavor.Object);
                }

                // 校验和表达式方向：引擎注入 frame / wireBytes（编码 = 已写整帧快照，
                // 解码 = 整帧副本且本字段自身占位清零 / 原样线上字节）。注入在引擎里
                // **晚于**字段变量合并、优先级最高（variables["frame"] = … 覆盖同名键），
                // 所以这里也放在 scope 查表之前。
                if (name == "frame" && _frameSnapshotCode is string frameCode)
                {
                    return new ExResult(frameCode, Flavor.Object);
                }

                if (name == "wireBytes" && _wireBytesCode is string wireCode)
                {
                    return new ExResult(wireCode, Flavor.Object);
                }

                if (name == "lengthInBytes" && _currentTypeFrames.Count > 0)
                {
                    string currentType = _currentTypeFrames[^1];
                    return new ExResult(
                        $"MSpecCompiledOps.ToBytes(Len_{currentType}(values{NestedArgsForTypeName(currentType, scope)}, staticCall))",
                        Flavor.Numeric);
                }

                Sym? sym = scope.Lookup(name);
                if (sym is not null)
                {
                    // [virtual] 字段求值：字段已声明但值为 null 时，引擎退化成「名字字符串」
                    // （MergeVariablesWithResult 跳过 null）—— 这里补同一回退，避免 virtual 复述字段值时
                    // 编译式给 null、引擎给字段名（srchk=false 的 virtual 字段首轮实测）。
                    string code = _virtualFieldEvaluation && !sym.IsParameter
                        && sym.Flavor is Flavor.Dict or Flavor.String or Flavor.Object
                        ? $"MSpecCompiledOps.NameFallback({sym.Code}, \"{name}\")"
                        : sym.Code;
                    return new ExResult(code, sym.Flavor, sym.TypeName);
                }

                // 探针方向：没有形参声明，取值来自 FrameLengthParameters（请求关联长度）。
                if (_probeMode)
                {
                    return new ExResult(
                        // 🔴 不要写 `parameters ?? new Dictionary<…>()`：探针每帧调用一次，
                        // 空参数时那个兜底字典就是每帧 240 B 的分配（Toledo 实测），
                        // 与「直读通道 0 B」的门限直接冲突。GetOrName 自身接受 null。
                        $"MSpecCompiledOps.GetOrName(parameters, \"{name}\")",
                        Flavor.Object);
                }

                // 🔴 `_lastItem` 落到这里 = 该类型没拿到形参（TypeNeedsLastItem 漏判）或走到了一条
                // 没有「末元素」语义的路径。绝不退化成名字字符串：`ToBool("_lastItem")` 恒 true ⇒
                // padding 恒 0 ⇒ 元素错位，而且线上表现是「静默切错帧」，不是异常。
                // 生成期就拒（MSPEC021），把发射器的检测缺口暴露在构建里。
                if (string.Equals(name, LastItemName, StringComparison.Ordinal))
                {
                    throw Unsupported(
                        $"'{LastItemName}' is referenced but not bound to a parameter: the emitter did not "
                        + "detect the consumer type (see TypeNeedsLastItem)");
                }

                // 🔴 解码方向没有 `values` 字典：引擎在解码时把「未解析标识符」退化成**名字字符串**
                // （MergeVariablesWithResult 只合并已解出的字段）。典型形状是自引用计数
                // `[array byte value count 'COUNT(value)']`（fetch-write 写请求）：解码时 `value`
                // 还没解出来 ⇒ 引擎得 `COUNT("value")`，string 是 IEnumerable ⇒ 元素数 5。
                // 这里必须同口径，否则会引用解码方法里不存在的 `values`（首轮 CS0103 实测）。
                if (readerName is not null)
                {
                    return new ExResult($"\"{name}\"", Flavor.String);
                }

                // 编码/长度遍历方向：名字不是本地变量，而是 values 字典里的键
                // （引擎 MergeVariablesSerializeWithValues 同口径）。
                if (ResolveField(name) is ArrayField or ManualArrayField)
                {
                    TypeReference? elementRef = ResolveFieldType(name);
                    string? elementType = elementRef is { IsComplex: true }
                        && elementRef.ComplexTypeName is string elementName
                        && !_enums.ContainsKey(elementName)
                            ? elementName
                            : null;
                    return new ExResult(
                        $"MSpecCompiledOps.Get(values, \"{name}\")",
                        Flavor.List,
                        elementType);
                }

                TypeReference? declared = ResolveFieldType(name);
                if (declared is not null)
                {
                    if (declared.IsComplex && !_enums.ContainsKey(declared.ComplexTypeName!))
                    {
                        return new ExResult(
                            $"MSpecCompiledOps.GetDict(values, \"{name}\")",
                            Flavor.Dict,
                            declared.ComplexTypeName);
                    }

                    // 🔴 取值口径必须逐字照搬引擎：`[virtual]` 复述字段值 ⇒ null 也回退成字段名
                    // （如 `chksumDecoded` 这类 virtual 字段）；编码/长度走查方向的「未提供」⇒ **键缺失**才回退成字段名
                    // （引擎 EvaluateIdentifier 三段口径的第三段）。
                    // 修复前这里一律用 `Get`（缺失 ⇒ null），于是一条
                    // `[implicit int 32 bodyLength 'body == null ? 0 : body.lengthInBytes']`
                    // 在缺派生值的输入上会把嵌套走查里的 `'stringLength*8'` 算成 `ToDouble(null)=0`
                    // ⇒ **静默写出与声明不自洽的长度字段**（实测 `0D`→`04` 等形），
                    // 而引擎在同一输入上 fail-loud（ToDouble(名字串) ⇒ FormatException）。
                    // 通道分歧只能靠「同一失败点」消掉，不能靠静默给 0。
                    string accessor = _virtualFieldEvaluation ? "MSpecCompiledOps.GetOrName" : "MSpecCompiledOps.GetOrNameWhenMissing";
                    return new ExResult($"{accessor}(values, \"{name}\")", Flavor.Object);
                }

                // 引擎口径：未解析标识符退化成它自己的名字字符串（判别值 'MODBUS_TCP' 就靠这条）。
                return new ExResult($"\"{name}\"", Flavor.String);
            }

            private ExResult EvalLiteral(LiteralExpression lit)
            {
                switch (lit.Kind)
                {
                    case LiteralKind.Integer:
                    case LiteralKind.Hex:
                        return new ExResult(Convert.ToInt64(lit.Value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture) + "L", Flavor.Numeric);
                    case LiteralKind.Float:
                        return new ExResult(Convert.ToDouble(lit.Value, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture) + "D", Flavor.Numeric, null, true);
                    case LiteralKind.Boolean:
                        return new ExResult((bool)lit.Value ? "true" : "false", Flavor.Bool);
                    case LiteralKind.String:
                        return new ExResult("\"" + Escape((string)lit.Value) + "\"", Flavor.String);
                    default:
                        throw Unsupported($"literal kind {lit.Kind} is not supported by the compiled emitter");
                }
            }

            private ExResult EvalBinary(BinaryExpression bin, Scope scope, string? readerName)
            {
                ExResult left = Eval(bin.Left, scope, readerName);
                ExResult right = Eval(bin.Right, scope, readerName);

                switch (bin.Operator)
                {
                    case "+":
                    case "-":
                    case "*":
                    case "/":
                    case "%":
                    {
                        // 引擎 EvaluateBinary 的算术一律 ToDouble 后再算（double 语义），
                        // 生成代码必须同口径，否则 '5 / 2' 这类表达式会在舍入边界上与引擎分叉。
                        string code = $"({Numeric(left, true)} {bin.Operator} {Numeric(right, true)})";
                        return new ExResult(code, Flavor.Numeric, null, true);
                    }

                    case "==":
                    case "!=":
                    case "<":
                    case "<=":
                    case ">":
                    case ">=":
                    {
                        // 等值比较统一走引擎同款比较器（字符串按 ordinal、bool 按值、其余按数值）：
                        // 枚举名/可选字段的静态 Flavor 是 Object，硬套 ToString 会退化成引用比较（CS0252）。
                        if (bin.Operator is "==" or "!="
                            && (left.Flavor is Flavor.String or Flavor.Object || right.Flavor is Flavor.String or Flavor.Object))
                        {
                            string eq = $"MSpecCompiledOps.EqualsValue({AsObject(left)}, {AsObject(right)})";
                            return new ExResult(bin.Operator == "==" ? eq : $"(!{eq})", Flavor.Bool);
                        }

                        if (left.Flavor == Flavor.String || right.Flavor == Flavor.String)
                        {
                            throw Unsupported($"relational comparison on strings ('{bin.Operator}') is not supported");
                        }

                        // `x != null` / `x == null`：语料里的可空字段判定（`parameter != null`）。
                        // 引擎在这条上是「变量有没有值」的引用判定，不能走数值转换（else 会 0 == 0 恒真）。
                        if (right.Code == "null" || left.Code == "null")
                        {
                            string subject = right.Code == "null" ? AsObject(left) : AsObject(right);
                            string nullTest = $"({subject} is not null)";
                            return new ExResult(bin.Operator == "!=" ? nullTest : $"(!{nullTest})", Flavor.Bool);
                        }

                        // 🔴 整数比较不落 double：两侧都是整数形态（`Flavor.Numeric` 且不带 double ——
                        // 浮点字面量与算术结果一律带 `IsDouble`）时，按 `long` 直接比。
                        // 旧形状 `(double)(x) op (double)(y)` 每次比较都带 2 次 `cvtsi2sd`，实测把
                        // Firmata `frameKind` 这条 10 项判别链从 1.7 ns 抬到 12.9–25.7 ns；
                        // 帧长探针每帧都跑判别链，属热路径。`&`/`|` 同处理。
                        // 语义：`|v| > 2^53` 时 double 比较本就丢精度，整数比较是**更正确**的；
                        // 语料侧受影响的表达式逐条登记在证据目录（同值域内前后逐字节相等）。
                        if (IsInteger(left) && IsInteger(right))
                        {
                            return new ExResult($"({IntegerOperand(left)} {bin.Operator} {IntegerOperand(right)})", Flavor.Bool);
                        }

                        string code = $"({Numeric(left, true)} {bin.Operator} {Numeric(right, true)})";
                        return new ExResult(code, Flavor.Bool);
                    }

                    case "&&":
                    case "and":
                        return new ExResult($"({AsBool(left)} && {AsBool(right)})", Flavor.Bool);

                    case "||":
                    case "or":
                        return new ExResult($"({AsBool(left)} || {AsBool(right)})", Flavor.Bool);

                    // 位运算：布尔两侧走非短路 bool 运算，数值两侧按 long 位运算
                    // （引擎 EvaluateBinary 同分支顺序：先 bool/bool，再 ToDouble → (long)）。
                    case "&":
                    case "|":
                        if (left.Flavor == Flavor.Bool && right.Flavor == Flavor.Bool)
                        {
                            return new ExResult($"({AsBool(left)} {bin.Operator} {AsBool(right)})", Flavor.Bool);
                        }

                        if (IsInteger(left) && IsInteger(right))
                        {
                            return new ExResult($"({IntegerOperand(left)} {bin.Operator} {IntegerOperand(right)})", Flavor.Numeric);
                        }

                        return new ExResult($"((long){Numeric(left, true)} {bin.Operator} (long){Numeric(right, true)})", Flavor.Numeric);

                    case "^":
                        // 🔴 引擎把 '^' 定义为**幂**（Math.Pow），不是异或 —— 照搬。
                        return new ExResult($"(Math.Pow({Numeric(left, true)}, {Numeric(right, true)}))", Flavor.Numeric, null, true);

                    case ">>":
                    case "<<":
                        return new ExResult($"((long){Numeric(left, true)} {bin.Operator} (int){Numeric(right, true)})", Flavor.Numeric);

                    default:
                        throw Unsupported($"binary operator '{bin.Operator}' is not supported by the compiled emitter");
                }
            }

            private ExResult EvalUnary(UnaryExpression un, Scope scope, string? readerName)
            {
                ExResult operand = Eval(un.Operand, scope, readerName);
                switch (un.Operator)
                {
                    case "!":
                    case "not":
                        return new ExResult($"(!{AsBool(operand)})", Flavor.Bool);
                    case "-":
                        // 引擎 EvaluateUnary 同样走 ToDouble。
                        return new ExResult($"(-{Numeric(operand, true)})", Flavor.Numeric, null, true);
                    case "+":
                        return new ExResult($"(+{Numeric(operand, true)})", Flavor.Numeric, null, true);
                    default:
                        throw Unsupported($"unary operator '{un.Operator}' is not supported by the compiled emitter");
                }
            }

            private ExResult EvalFieldAccess(FieldAccessExpression fa, Scope scope, string? readerName)
            {
                if (fa.Member != "lengthInBytes")
                {
                    // 枚举类型成员引用（<c>RequestType.EMPTY</c>）：引擎 ResolveEnumTypeMember 返回
                    // **成员名字符串**（与解码产物里存的枚举名同形，比较因此退化成字符串相等）。
                    //
                    // 🔴 STATIC_CALL 实参位置例外（引擎 MSpecExpressionEvaluator L256-285 的
                    // `_staticCallArgMode`）：那里必须保留**声明表**，处理器收到的字面量是
                    // `"Type.MEMBER"`。宿主 codec 的枚举读处理器就靠它
                    // 选表（按声明表拆哨兵），裸成员名会让
                    // 「同值多表」的哨兵无法消歧 ⇒ 依赖该哨兵的字段
                    // 直接抛异常（实测）。
                    if (fa.Target is IdentifierExpression enumTypeRef
                        && _enums.TryGetValue(enumTypeRef.Name, out EnumDefinition? referencedEnum)
                        && referencedEnum.Values.Any(v => v.Name == fa.Member))
                    {
                        string literal = _staticCallArgMode
                            ? enumTypeRef.Name + "." + fa.Member
                            : fa.Member;
                        return new ExResult($"\"{Escape(literal)}\"", Flavor.String);
                    }

                    // <c>_type.encoding</c> 一族：引擎在 manual 字段求值前把语料的 encoding 属性
                    // 以 `<主体>.<成员>` 键灌进变量表（InjectTypeEncodingAttribute），处理器那一侧
                    // 用 `_type.encoding` 取它。编译式通道用处理器上下文的同名变量还原这一取值面。
                    if (_manualContextVar is string contextVar
                        && fa.Target is IdentifierExpression { Name: "_type" } contextTarget)
                    {
                        return new ExResult(
                            $"MSpecCompiledOps.GetVariable({contextVar}, \"{Escape(contextTarget.Name)}.{Escape(fa.Member)}\")",
                            Flavor.Object);
                    }

                    // 枚举成员属性（`transportSize.sizeInBits`）：取值来自枚举成员声明行的常量列
                    // （引擎 EvaluateFieldAccess 的 enumValueMemberResolver 同口径）。
                    if (fa.Target is IdentifierExpression enumTarget
                        && ResolveFieldType(enumTarget.Name) is { IsComplex: true } enumRef
                        && _enums.TryGetValue(enumRef.ComplexTypeName!, out EnumDefinition? targetEnum))
                    {
                        string? propertyMethod = EnsureEnumProperty(enumDef: targetEnum, member: fa.Member);
                        if (propertyMethod is not null)
                        {
                            Sym? enumSym = scope.Lookup(enumTarget.Name);
                            string enumValue = enumSym?.Code ?? $"MSpecCompiledOps.Get(values, \"{enumTarget.Name}\")";
                            return new ExResult($"{propertyMethod}({AsObject(new ExResult(enumValue, Flavor.Object))})", Flavor.Object);
                        }
                    }

                    // 字典成员（`parameter.parameterType`）：引擎对 Dictionary 目标取同名键，缺失即 null。
                    // `.length` 另按字符串字符数 / 集合元素数计量（引擎同分支）。
                    ExResult target = Eval(fa.Target, scope, readerName);
                    if (fa.Member == "length")
                    {
                        return new ExResult($"MSpecCompiledOps.MemberLength({AsObject(target)})", Flavor.Numeric);
                    }

                    return new ExResult(
                        $"MSpecCompiledOps.Member({AsObject(target)}, \"{Escape(fa.Member)}\")",
                        Flavor.Object);
                }

                if (fa.Target is not IdentifierExpression id)
                {
                    throw Unsupported("'.lengthInBytes' on a non-identifier target is not supported");
                }

                Sym? sym = scope.Lookup(id.Name);
                if (sym is null)
                {
                    TypeReference? declared = ResolveFieldType(id.Name);
                    if (declared is not null && declared.IsComplex && !_enums.ContainsKey(declared.ComplexTypeName!))
                    {
                        // 🔴 值字典里**可能没有这个键**（编码方向的复杂字段缺席 ⇒ 主体一个字节都不写）。
                        // 引擎口径（MSpecExpressionEvaluator.EvaluateFieldAccess L227-253）：目标不在变量表 /
                        // 不是字典 ⇒ `lengthInBytes` 取 **0**。这里必须同样按「存在才计量」发射 ——
                        // 无条件 `ToBytes(Len_T(GetDict(...)))` 会给缺席的嵌套类型预计算一个结构长度
                        // （ADS 的 AmsPacket 固定头 159 bit ⇒ 20 字节），于是声明长度与实写主体自相矛盾
                        // （6 字节 AMS/TCP 帧声明 20 字节载荷 ⇒ FrameReader 死等，缺陷形态）。
                        // 也不能改成「写完全部主体再按 curPos 回填」：隐含长度是**表达式**（
                        // `'pdu.lengthInBytes + 1'` / `'lengthInBytes - 24'`），事后回填会把已经绿的
                        // 算术长度全部算错。
                        string absentLocal = Local("lbd", id.Name);
                        return new ExResult(
                            $"(MSpecCompiledOps.GetDict(values, \"{id.Name}\") is Dictionary<string, object> {absentLocal}"
                            + $" ? MSpecCompiledOps.ToBytes(Len_{declared.ComplexTypeName}({absentLocal}{NestedArgsForTypeName(declared.ComplexTypeName!, scope)}, staticCall))"
                            + " : 0L)",
                            Flavor.Numeric);
                    }
                }

                if (sym is null || sym.Flavor != Flavor.Dict || sym.TypeName is null)
                {
                    throw Unsupported($"'{id.Name}.lengthInBytes': '{id.Name}' is not a decoded/encoded complex field in scope");
                }

                // 解码方向的字典局部是 Dictionary<string, object?>（Dec_ 的返回类型），
                // Len_/Enc_ 的形参按编码方向声明为 Dictionary<string, object> —— 两者运行期同一类型，
                // 差别只在可空性注解。跨方向直接喂值会产出 CS8620（
                // `CEMI('totalLength - (6 + dataBlock.lengthInBytes)')` 解码方向即此形态），
                // 破「0 警告」门禁；这里经 MSpecCompiledOps.AsValues 显式过桥。
                string lenArgument = readerName is not null
                    ? $"MSpecCompiledOps.AsValues({sym.Code})"
                    : sym.Code;

                return new ExResult($"MSpecCompiledOps.ToBytes(Len_{sym.TypeName}({lenArgument}{NestedArgsForTypeName(sym.TypeName, scope)}, staticCall))", Flavor.Numeric);
            }

            private ExResult EvalFunctionCall(FunctionCallExpression fc, Scope scope, string? readerName)
            {
                switch (fc.Name.ToUpperInvariant())
                {
                    case "COUNT":
                    {
                        if (fc.Arguments.Count == 0)
                        {
                            return new ExResult("0L", Flavor.Numeric);
                        }

                        ExResult arg = Eval(fc.Arguments[0], scope, readerName);
                        return new ExResult($"MSpecCompiledOps.Count({AsObject(arg)})", Flavor.Numeric);
                    }

                    case "ARRAY_SIZE_IN_BYTES":
                    {
                        if (fc.Arguments.Count == 0 || fc.Arguments[0] is not IdentifierExpression id)
                        {
                            throw Unsupported("ARRAY_SIZE_IN_BYTES requires an array field identifier");
                        }

                        Sym? sym = scope.Lookup(id.Name);
                        FieldDefinition? declared = ResolveField(id.Name);

                        string valueCode;
                        string elementType = string.Empty;
                        if (sym is not null && sym.Flavor == Flavor.List)
                        {
                            valueCode = sym.Code;
                            elementType = sym.TypeName ?? string.Empty;
                        }
                        else if (declared is ArrayField declaredArray)
                        {
                            valueCode = $"MSpecCompiledOps.Get(values, \"{id.Name}\")";
                            if (declaredArray.Type.IsComplex
                                && declaredArray.Type.ComplexTypeName is string elementName
                                && !_enums.ContainsKey(elementName))
                            {
                                elementType = elementName;
                            }
                        }
                        else
                        {
                            throw Unsupported($"ARRAY_SIZE_IN_BYTES('{id.Name}'): not an array field in scope");
                        }

                        return new ExResult(ArrayBytesCall(elementType, valueCode), Flavor.Numeric);
                    }

                    case "STR_LEN":
                    {
                        ExResult arg = fc.Arguments.Count > 0 ? Eval(fc.Arguments[0], scope, readerName) : new ExResult("null", Flavor.Object);
                        return new ExResult($"MSpecCompiledOps.StrLen({AsObject(arg)})", Flavor.Numeric);
                    }

                    case "STATIC_CALL":
                    {
                        if (fc.Arguments.Count == 0)
                        {
                            throw Unsupported("STATIC_CALL requires a function name");
                        }

                        if (_probeMode)
                        {
                            // 探针是 span 世界：`readBuffer` 不能装箱进 object?[]，因此走独立的
                            // span 通道（MSpecCompiledProbeStaticCall）。放行的形态有两种：
                            //   ① 计数数组的长度表达式（`[array … count 'STATIC_CALL(…, readBuffer)']`）；
                            //   ② 实参是**已读计数数组的字节窗口**（mqtt-311 的
                            //      `remainingLength 'STATIC_CALL("mqttRemainingLengthFromBytes", lengthBytes)'`
                            //      —— 元素就是窗口里紧邻的字节，零分配切片，见 ByteWindow）。
                            // 其余位置（校验和 / 依赖引擎产物的 virtual）仍判「探针不支持」。
                            bool byteWindowShape = fc.Arguments.Count == 2
                                && fc.Arguments[1] is IdentifierExpression windowArgument
                                && scope.Lookup(windowArgument.Name) is { Window: not null };
                            if (!_probeStaticCallScope && !byteWindowShape)
                            {
                                throw Unsupported(
                                    $"STATIC_CALL '{fc.Name}' outside a counted-array length expression (or a byte-window argument) is not supported by the compiled frame probe");
                            }

                            return EmitProbeStaticCall(fc, scope, readerName);
                        }

                        ExResult name = Eval(fc.Arguments[0], scope, readerName);
                        List<string> args = new();
                        bool previousArgMode = _staticCallArgMode;
                        _staticCallArgMode = true;
                        try
                        {
                            for (int i = 1; i < fc.Arguments.Count; i++)
                            {
                                args.Add(AsObject(Eval(fc.Arguments[i], scope, readerName)));
                            }
                        }
                        finally
                        {
                            _staticCallArgMode = previousArgMode;
                        }

                        return new ExResult(
                            $"MSpecCompiledOps.StaticCall(staticCall, {AsString(name)}, new object?[] {{ {string.Join(", ", args)} }})",
                            Flavor.Object);
                    }

                    case "CEIL":
                        return new ExResult($"(long)Math.Ceiling(MSpecExpressionEvaluator.ToDouble({AsObject(Eval(fc.Arguments[0], scope, readerName))}))", Flavor.Numeric);

                    case "FLOOR":
                        return new ExResult($"(long)Math.Floor(MSpecExpressionEvaluator.ToDouble({AsObject(Eval(fc.Arguments[0], scope, readerName))}))", Flavor.Numeric);

                    case "ABS":
                        return new ExResult($"Math.Abs(MSpecExpressionEvaluator.ToLong({AsObject(Eval(fc.Arguments[0], scope, readerName))}))", Flavor.Numeric);

                    default:
                        throw Unsupported($"function '{fc.Name}' is not supported by the compiled emitter");
                }
            }

            /// <summary>
            ///     编译期常量求值：只接受字面量与一元负号/简单算术（枚举值、const 期望值、判别值都在这个面上）。
            /// </summary>
            private ExResult? TryEvalConst(Expression expression)
            {
                switch (expression)
                {
                    case LiteralExpression lit:
                        return EvalLiteral(lit);
                    case GroupedExpression grp:
                        return TryEvalConst(grp.Inner);
                    case StringWrappedExpression sw:
                        return TryEvalConst(sw.Inner);
                    case IdentifierExpression id when id.Name is "true" or "false":
                        return new ExResult(id.Name, Flavor.Bool);
                    case IdentifierExpression id:
                        return new ExResult($"\"{id.Name}\"", Flavor.String);
                    case UnaryExpression un when un.Operator == "-":
                    {
                        ExResult? operand = TryEvalConst(un.Operand);
                        return operand is null || operand.Flavor != Flavor.Numeric
                            ? null
                            : new ExResult($"(-{operand.Code})", Flavor.Numeric, null, operand.IsDouble);
                    }

                    case BinaryExpression bin when bin.Operator is "+" or "-" or "*" or "/":
                    {
                        ExResult? left = TryEvalConst(bin.Left);
                        ExResult? right = TryEvalConst(bin.Right);
                        if (left is null || right is null || left.Flavor != Flavor.Numeric || right.Flavor != Flavor.Numeric)
                        {
                            return null;
                        }

                        return new ExResult($"({left.Code} {bin.Operator} {right.Code})", Flavor.Numeric, null, left.IsDouble || right.IsDouble);
                    }

                    default:
                        return null;
                }
            }

            // 片段

            private string BuildCaseCondition(TypeSwitchCase caseStmt, TypeSwitchField typeSwitch, Scope scope, string? readerName)
            {
                List<string> parts = new();
                for (int i = 0; i < caseStmt.DiscriminatorValues.Count && i < typeSwitch.Discriminators.Count; i++)
                {
                    if (caseStmt.DiscriminatorValues[i] is WildcardExpression)
                    {
                        continue;
                    }

                    VariableLiteral discriminator = typeSwitch.Discriminators[i];
                    string discName = discriminator.Name;
                    // 编码/长度方向（readerName == null）不吃注入本地变量的 0 默认值（见
                    // `_injectedImplicitDiscriminatorLocals`）：缺值必须走 ValuesMatch 判不等。
                    Sym actual = ResolveDiscriminatorSym(discName, scope, ignoreInjectedImplicitLocal: readerName is null);
                    // 复合判别路径（`parameter.parameterType`）：引擎的 ResolveDiscriminator 会逐段取值，
                    // 这里把 Path 余段落成 Member(...) 链 —— 只取根名会把整张子字典当判别值比较
                    // （首轮实测：ValuesMatch(4, <parameter dict>) ⇒ InvalidCastException）。
                    if (discriminator.Path.Count > 0)
                    {
                        List<string> members = discriminator.Path[0] == discName
                            ? discriminator.Path.Skip(1).ToList()
                            : discriminator.Path.ToList();
                        foreach (string member in members)
                        {
                            actual = new Sym($"MSpecCompiledOps.Member({AsObject(new ExResult(actual.Code, actual.Flavor, actual.TypeName))}, \"{Escape(member)}\")", Flavor.Object);
                        }
                    }

                    ExResult? expected = TryEvalConst(caseStmt.DiscriminatorValues[i]);
                    if (expected is null)
                    {
                        throw Unsupported($"typeSwitch discriminator value for '{discName}' is not a compile-time constant");
                    }

                    parts.Add(BuildMatch(actual, expected));
                }

                return parts.Count == 0 ? "true" : parts.Aggregate((a, b) => a + " && " + b);
            }

            /// <summary>
            ///     判别值的作用域解析：解码方向是本地变量；编码/长度方向是 <c>values</c> 里的键
            ///     （常量已由 <see cref="InjectCaseDiscriminatorLocals" /> 补成局部变量）。
            /// </summary>
            private Sym ResolveDiscriminatorSym(string name, Scope scope, bool ignoreInjectedImplicitLocal = false)
            {
                Sym? scoped = scope.Lookup(name);
                if (scoped is not null
                    && !(ignoreInjectedImplicitLocal && _injectedImplicitDiscriminatorLocals.Contains(scoped.Code)))
                {
                    return scoped;
                }

                FieldDefinition? field = ResolveField(name);
                TypeReference? declared = field is null ? null : TypeOf(field);
                if (declared is not null)
                {
                    // `[implicit]` 字段的编码/长度方向没有任何值：引擎 EncodeImplicitField 是**按表达式自己算**
                    //（`lengthInBytes - 24`），typeSwitch 取值面仍只读 values/parameters
                    //（SelectTypeSwitchCase → ResolveDiscriminatorFromValues）。缺值 ⇒ null，
                    // 而 ValuesMatch(expected, null) == false ⇒ 该 case 不命中（与引擎逐值一致）。
                    // 🔴 不能退化成 ToLong(null)=0：那会把「没给 packetLength」错判成命中 `'0'` 分支。
                    if (field is ImplicitField)
                    {
                        return new Sym($"MSpecCompiledOps.Get(values, \"{name}\")", Flavor.Object);
                    }

                    if (declared.IsComplex)
                    {
                        return new Sym($"MSpecCompiledOps.Get(values, \"{name}\")", Flavor.Object);
                    }

                    // 🔴 编码/长度方向的判别值同样可能是**缺席**的（调用方没给这个键），
                    // 而引擎的 SelectTypeSwitchCase → ResolveDiscriminatorFromValues 在这种情况下
                    // 得到 null，`ValuesMatch(expected, null) == false` ⇒ case 不命中。
                    // 编译式若退化成 `ToLong(Get(values, …))`，缺席就成了 0（`ToBool` 则成 false），
                    // 会把「没给 bvlcFunction」错判成命中 `'0'` 分支：实测整帧声明长度
                    // 从 4 变 6（多算 Result case 的 16 bit），设备层读帧直接死等。
                    // 因此**标量判别值一律按 object 承载**，交给 null-safe 的 ValuesMatch
                    //（与隐式字段同一处理；值在场时逐值语义不变）。
                    return new Sym($"MSpecCompiledOps.Get(values, \"{name}\")", Flavor.Object);
                }

                throw Unsupported($"typeSwitch discriminator '{name}' is not resolvable at the switch site");
            }

            private string BuildMatch(Sym actual, ExResult expected)
            {
                if (actual.Flavor == Flavor.Bool && expected.Flavor == Flavor.String)
                {
                    if (string.Equals(expected.Code, "\"true\"", StringComparison.Ordinal))
                    {
                        return $"({actual.Code} == true)";
                    }

                    if (string.Equals(expected.Code, "\"false\"", StringComparison.Ordinal))
                    {
                        return $"({actual.Code} == false)";
                    }
                }

                if (actual.Flavor == Flavor.Bool && expected.Flavor == Flavor.Bool)
                {
                    return $"({actual.Code} == {expected.Code})";
                }

                if (actual.Flavor == Flavor.Numeric && expected.Flavor == Flavor.Numeric)
                {
                    return $"({AsLong(new ExResult(actual.Code, actual.Flavor, actual.TypeName))} == {expected.Code})";
                }

                if (actual.Flavor == Flavor.String && expected.Flavor == Flavor.String)
                {
                    return $"({actual.Code} == {expected.Code})";
                }

                // 混合形态（枚举名 ↔ 数字、bool ↔ 数字）：走引擎同款比较器。
                return $"MSpecCompiledOps.ValuesMatch({expected.Code}, {actual.Code})";
            }

            private string AsLong(ExResult value) => value.Flavor switch
            {
                Flavor.Numeric => value.IsDouble ? $"(long)({value.Code})" : value.Code,
                _ => $"MSpecExpressionEvaluator.ToLong({AsObject(value)})"
            };

            /// <summary>
            ///     整数形态：数值且**不带** double 语义。
            /// </summary>
            /// <remarks>
            ///     <para>
            ///         <see cref="ExResult.IsDouble" /> 是「这条表达式在引擎口径里按 double 算」的标记：
            ///         浮点字面量、`+ - * / %` 的算术结果、`^`（幂）、一元正负号都会置位。
            ///         因此<b>非</b> double 的数值结果必然是 `long` 口径的整数值 —— 逐条核对过全部
            ///         <c>new ExResult(…, Flavor.Numeric)</c> 产出点：整数字面量（`…L`）、
            ///         <c>(long)…</c> 转换、<c>MSpecCompiledOps.Count/StrLen/MemberLength/ToBytes</c>
            ///         （均返回 <c>long</c>）、<c>MSpecExpressionEvaluator.ToLong(…)</c>、
            ///         <c>[virtual]</c> 探针局部（<c>long {local} = …</c>）、判别器局部（<c>long</c>）。
            ///     </para>
            /// </remarks>
            private static bool IsInteger(ExResult value) => value.Flavor == Flavor.Numeric && !value.IsDouble;

            /// <summary>
            ///     整数操作数按 `long` 落成。
            /// </summary>
            /// <remarks>
            ///     显式 `(long)` 而非裸用 <see cref="ExResult.Code" />：操作数的 CLR 类型在发射器里
            ///     只记 Flavor 不记宽度（可能是 `byte`/`int`/`long` 局部），统一收成 `long` 才能保证
            ///     `long op long` 无歧义、也不会因 `uint`/`ulong` 混入产生重载解析失败。
            ///     对已经是 `long` 的操作数，转换在 JIT 后零指令。
            /// </remarks>
            private static string IntegerOperand(ExResult value) => $"(long)({value.Code})";

            private string Numeric(ExResult value, bool asDouble)
            {
                if (asDouble)
                {
                    if (value.Flavor == Flavor.Numeric)
                    {
                        // 数值本地变量直接 (double) 转换 —— 走 ToDouble(object) 会逐操作装箱，
                        // 成帧探针的「每帧 0 B」目标当场破功。
                        return value.IsDouble ? value.Code : $"(double)({value.Code})";
                    }

                    return $"MSpecExpressionEvaluator.ToDouble({AsObject(value)})";
                }

                return AsLong(value);
            }

            private string AsBool(ExResult value) => value.Flavor == Flavor.Bool ? value.Code : $"MSpecExpressionEvaluator.ToBool({AsObject(value)})";

            private string AsString(ExResult value) => value.Flavor == Flavor.String ? value.Code : $"({AsObject(value)}?.ToString() ?? string.Empty)";

            private string AsObject(ExResult value) => value.Flavor switch
            {
                Flavor.List or Flavor.Dict or Flavor.Object => value.Code,
                _ => $"((object?)({value.Code}))"
            };

            /// <summary>
            ///     <c>[virtual]</c> 解码捕获面的装箱表达式：按语料**声明位宽**收敛
            ///     （声明位宽是权威，不看表达式自身的 CLR 类型）。
            /// </summary>
            /// <remarks>
            ///     <para>
            ///         表达式仍在 <c>long</c>/<c>double</c> 口径里求值（<see cref="Numeric" /> 的现形状不动，
            ///         避免每个操作都做溢出判断），收敛点只有这一个 —— 发射到
            ///         <see cref="MSpecCompiledOps.DeclareInteger" /> /
            ///         <see cref="MSpecCompiledOps.DeclareFloat" />，运行期按<b>实际值</b>分派：
            ///         数值被压到声明宽度，名字字符串 / <see langword="null" /> 原样透传。
            ///     </para>
            ///     <para>
            ///         🔴 为什么用运行期分派而不是静态强转：同一个 <c>[virtual]</c> 声明的表达式可能是
            ///         「数值」也可能是「枚举成员名」（<c>?peekedByte:secondPeek</c> 这类两支都不是数值的三元），
            ///         发射期无法逐点证明可数值化。静态强转会在枚举名分支上把解码炸成
            ///         <see cref="System.FormatException" />，等于用一条新缺陷换一条旧差异。
            ///     </para>
            ///     <para>
            ///         无声明位宽（裸 <c>int</c> / <c>uint</c>）、复杂类型（枚举 / 嵌套类型）、
            ///         <c>bit</c> / <c>string</c> / <c>vstring</c> 一律原样装箱（<see cref="AsObject" />）。
            ///     </para>
            /// </remarks>
            private string AsDeclaredBox(TypeReference type, ExResult value)
            {
                MSpecDataType? dataType = type.IsComplex ? null : type.DataType;
                if (dataType?.Size is not int bits || bits <= 0)
                {
                    return AsObject(value);
                }

                return dataType.Base switch
                {
                    "int" => $"MSpecCompiledOps.DeclareInteger({AsObject(value)}, {bits}, false)",
                    "uint" => $"MSpecCompiledOps.DeclareInteger({AsObject(value)}, {bits}, true)",
                    "float" when bits <= 64 => $"MSpecCompiledOps.DeclareFloat({AsObject(value)}, {bits})",
                    _ => AsObject(value)
                };
            }

            /// <summary>
            ///     枚举线上值 → 成员名的调用（**解码**方向）。按基类型分派：数值枚举走 <c>Enum_</c>
            ///     （<c>ToLong</c> switch），字符串基枚举走 <c>EnumStr_</c>（文本 switch）。
            /// </summary>
            /// <param name="column">
            ///     语料三 token 写法 <c>[enum X name column]</c> 的**值列名**（plc4x <c>MSpec.g4:108-110</c>
            ///     <c>enumField : ENUM type name fieldName</c>、生成侧 <c>firstEnumForField&lt;Column&gt;</c>）。
            ///     非空且该枚举确有这一列时，先用 <c>EnumCol_</c> 按**列常量**匹配成员
            ///     （<c>WORD</c> 的枚举值是 0x03、<c>code</c> 列才是 0x04），未命中再回落到按枚举值匹配的
            ///     <c>Enum_</c> —— 与引擎 <c>DecodeEnumField</c> 的 <c>memberName ??= ResolveEnumValue(…)</c> 同口径。
            ///     <c>null</c> / 空串 ⇒ 逐值不变（绝大多数语料的两 token 写法）。
            /// </param>
            private string EnumLookupCall(string enumName, string rawExpr, string? column = null)
            {
                if (_enums.TryGetValue(enumName, out EnumDefinition? stringEnum) && IsStringBaseEnum(stringEnum))
                {
                    // 字符串基枚举的线上值是文本，列比对只对数值 wire 成立（引擎同一列路径会对文本做
                    // ToDouble ⇒ FormatException），因此这条分支不受 column 影响。
                    _emittedStringEnums.Add(enumName);
                    return $"EnumStr_{stringEnum.Name}({rawExpr})";
                }

                _emittedEnums.Add(enumName);
                if (!string.IsNullOrEmpty(column) && _enums.TryGetValue(enumName, out EnumDefinition? withColumns))
                {
                    int columnIndex = withColumns.Parameters.FindIndex(p => p.Name == column);
                    if (columnIndex >= 0)
                    {
                        string byColumn = EnsureEnumColumnDecoder(withColumns, columnIndex);
                        return $"({byColumn}({rawExpr}) ?? Enum_{enumName}({rawExpr}))";
                    }
                }

                return $"Enum_{enumName}({rawExpr})";
            }

            /// <summary>
            ///     枚举成员线上常量在**数值上下文**里的 C# 代码（<c>switch (ToLong(wire))</c> 的
            ///     case 标签、<c>long?</c> 返回值、<c>(long)(…)</c> 的三元臂）。
            /// </summary>
            /// <remarks>
            ///     <c>[enum bit]</c> 的成员常量是 <c>true</c>/<c>false</c>（语料 pnio.mspec
            ///     <c>[enum bit MultipleInterfaceModeNameOfDevice ['false' PORT_PROVIDED_BY_LLDP]
            ///     ['true' NAME_PROVIDED_BY_LLDP]]</c>）—— 这三个数值上下文都不接受 bool，
            ///     原样发射会得到不能编译的 <c>case false:</c> / <c>return false;</c> /
            ///     <c>(long)(… ? false : …)</c>。bit 的线上值本来就是 1/0，引擎的枚举比对走
            ///     <c>ToDouble(bool)</c>（同样 1/0），所以归一成 <c>1L</c>/<c>0L</c> 与引擎逐值一致。
            ///     非 bool 常量原样返回（数值/字符串枚举的发射结果零变化）。
            /// </remarks>
            private static string NumericEnumConst(ExResult raw) =>
                raw.Flavor == Flavor.Bool
                    ? (string.Equals(raw.Code, "true", StringComparison.Ordinal) ? "1L" : "0L")
                    : raw.Code;

            private string EnumWireLookupCall(string enumName, string memberExpr)
            {
                if (!_enums.TryGetValue(enumName, out EnumDefinition? def))
                {
                    throw Unsupported($"enum '{enumName}' is not defined in the corpus");
                }

                // 🔴 字符串基枚举的线上值是**文本**，返回值类型必须是 string 而不是 long ——
                //    混用就是 CS0029（G-A 的原始形态）。这里显式拒绝，任何漏了分派的调用点
                //    在生成期就炸，不会静默发出编译不过的代码。
                if (IsStringBaseEnum(def))
                {
                    throw Unsupported(
                        $"enum '{def.Name}' is string-based (wire text); use EnumWireStrLookupCall, not the numeric EnumWire_ channel");
                }

                // 🔴 不能内联成「成员名 == 常量」的嵌套三元：某些语料枚举有
                // **上千个成员**（单份语料 1693 行），生成出的单个表达式会撞
                // 编译器上限 CS8078「表达式太长或者过于复杂」（实测：生成文件第 2965 行）。
                // 改为逐枚举一个 switch 方法（成员名 → 线上常量），语义与原三元完全一致：
                // 未命中一律 0L。
                _emittedEnumWires.Add(enumName);
                return $"EnumWire_{def.Name}({memberExpr})";
            }

            /// <summary>
            ///     发射 <c>EnumWire_&lt;枚举&gt;(string? member)</c>：成员名 → 线上常量。
            /// </summary>
            /// <remarks>
            ///     与 <see cref="EnumWireLookupCall" /> 原内联三元的语义逐条一致：
            ///     ① 成员名常量取 <see cref="NumericEnumConst" />（<c>[enum bit]</c> 的 true/false 归一成 1L/0L）；
            ///     ② 未命中 / <c>null</c> → <c>0L</c>；③ 别名成员（同名重复）只保留首个 case，避免 CS0152。
            /// </remarks>
            private void EmitEnumWireMethod(EnumDefinition def)
            {
                Line($"/// <summary>语料枚举 <c>{def.Name}</c> 的成员名 → 线上常量（未命中 0，与编码侧的字符串回退同）。</summary>");
                Line($"private static long EnumWire_{def.Name}(string? member)");
                Open();
                Line("switch (member)");
                Open();
                HashSet<string> emittedMembers = new(StringComparer.Ordinal);
                foreach (EnumValue value in def.Values)
                {
                    ExResult? raw = value.ValueExpression is null ? null : TryEvalConst(value.ValueExpression);
                    if (raw is null)
                    {
                        throw Unsupported($"enum '{def.Name}' member '{value.Name}' value is not a compile-time constant");
                    }

                    if (!emittedMembers.Add(value.Name))
                    {
                        continue;
                    }

                    Line($"case \"{Escape(value.Name)}\": return {NumericEnumConst(raw)};");
                }

                Line("default: return 0L;");
                Close();
                Close();
            }

            /// <summary>
            ///     该枚举的线上值是否为**文本**（<c>[enum string N …]</c> / <c>[enum vstring …]</c>）。
            /// </summary>
            /// <remarks>
            ///     与已删除的运行期求值引擎 `IsStringBaseEnum` 同一判据。这类枚举的成员声明值是
            ///     线上文本（<c>ChunkType.FINAL</c> → <c>"F"</c>）而不是数字；数值枚举一点不受影响
            ///     （现役语料 631 个数值枚举仍走原来的 <c>Enum_</c> / <c>EnumWire_</c> 数值通道）。
            /// </remarks>
            private static bool IsStringBaseEnum(EnumDefinition def) =>
                def.BaseType is not null
                && (string.Equals(def.BaseType.Base, "string", StringComparison.Ordinal)
                    || string.Equals(def.BaseType.Base, "vstring", StringComparison.Ordinal));

            /// <summary>
            ///     发射 <c>EnumStr_&lt;枚举&gt;(object? wire)</c>：线上定长文本 → 成员名（解码方向的文本通道）。
            /// </summary>
            /// <remarks>
            ///     <para>
            ///         逐条镜像引擎 <c>ResolveEnumValue</c> + <c>EnumValueMatches</c> 的字符串分支：
            ///         成员声明值（<c>"C"</c>）与线上文本按**序数**比较，命中返回成员名，未命中返回原始值。
            ///         线上文本来自 <c>ReadString(W/8)</c>，它已在首个 NUL 处截断 —— 零填充的定宽文本因此
            ///         天然还原成成员的裸文本（引擎 <c>ReadString</c> 同一实现）。
            ///     </para>
            ///     <para>
            ///         🔴 引擎 <c>EnumValueMatches</c> 另有一条「单字符期望值 ↔ 数值 ASCII 码」回退，
            ///         其前提是 actual 为**数字**；<c>string</c> 基类型的读路径
            ///         （<c>ReadDataType</c> 的 <c>"string"</c> 分支 → <c>ReadString</c>）只会产出
            ///         <c>string</c>，该分支在这条通道上不可达，故不复制。
            ///     </para>
            /// </remarks>
            private void EmitEnumStrMethod(EnumDefinition def)
            {
                Line($"/// <summary>语料字符串基枚举 <c>{def.Name}</c> 的线上文本 → 成员名（未命中返回原始值，与引擎同）。</summary>");
                Line($"private static object? EnumStr_{def.Name}(object? wire)");
                Open();
                Line("string text = MSpecCompiledOps.AsString(wire);");
                Line("switch (text)");
                Open();
                // 别名（两个成员同线上文本）：只保留首个 case（CS0152）；引擎 ResolveEnumValue 亦按声明序首个命中。
                HashSet<string> emittedWireValues = new(StringComparer.Ordinal);
                foreach (EnumValue value in def.Values)
                {
                    ExResult? raw = value.ValueExpression is null ? null : TryEvalConst(value.ValueExpression);
                    if (raw is null || raw.Flavor != Flavor.String)
                    {
                        throw Unsupported(
                            $"string-base enum '{def.Name}' member '{value.Name}' does not declare a text wire value "
                            + "(only string literals can ride the fixed-width text channel)");
                    }

                    if (!emittedWireValues.Add(raw.Code))
                    {
                        continue;
                    }

                    Line($"case {raw.Code}: return \"{Escape(value.Name)}\";");
                }

                Line("default: return wire;");
                Close();
                Close();
            }

            /// <summary>
            ///     发射 <c>EnumWireStr_&lt;枚举&gt;(string? member)</c>：成员名 → 线上**文本**
            ///     （编码方向的文本通道，与引擎 <c>ResolveEnumWireValue</c> 的 string 分支同口径）。
            /// </summary>
            /// <remarks>
            ///     未命中 / <c>null</c> → <c>string.Empty</c>（引擎同一契约：写出去就是定宽 NUL 填充）；
            ///     别名成员只保留首个 case（CS0152）。
            /// </remarks>
            private void EmitEnumWireStrMethod(EnumDefinition def)
            {
                Line($"/// <summary>语料字符串基枚举 <c>{def.Name}</c> 的成员名 → 线上文本（未命中空串，与引擎同）。</summary>");
                Line($"private static string EnumWireStr_{def.Name}(string? member)");
                Open();
                Line("switch (member)");
                Open();
                HashSet<string> emittedMembers = new(StringComparer.Ordinal);
                foreach (EnumValue value in def.Values)
                {
                    ExResult? raw = value.ValueExpression is null ? null : TryEvalConst(value.ValueExpression);
                    if (raw is null || raw.Flavor != Flavor.String)
                    {
                        throw Unsupported(
                            $"string-base enum '{def.Name}' member '{value.Name}' does not declare a text wire value "
                            + "(only string literals can ride the fixed-width text channel)");
                    }

                    if (!emittedMembers.Add(value.Name))
                    {
                        continue;
                    }

                    Line($"case \"{Escape(value.Name)}\": return {raw.Code};");
                }

                Line("default: return string.Empty;");
                Close();
                Close();
            }

            /// <summary>字符串基枚举的「成员名 → 线上文本」调用（返回 <c>string</c>）。</summary>
            private string EnumWireStrLookupCall(string enumName, string memberExpr)
            {
                if (!_enums.TryGetValue(enumName, out EnumDefinition? def))
                {
                    throw Unsupported($"enum '{enumName}' is not defined in the corpus");
                }

                _emittedStringEnumWires.Add(enumName);
                return $"EnumWireStr_{def.Name}({memberExpr})";
            }

            private string EmitReadScalar(MSpecDataType type, Scope scope, List<MSpecAttribute> attributes, string readerName) =>
                ApplyReadByteOrder(attributes, ReadCall(type, scope, readerName), readerName, CsTypeScalar(type), scope);

            // encoding 分派（ascii 十进制数值 / varLenUint32 变长字节整数）整面剔除：
            // 这份词表与分派属非 Modbus 消费面（两份 Modbus 语料对 encoding 的命中为 0），
            // 剔除后同一字段只按声明宽度读写 —— 语料若声明这两个值，行为退回定宽语义。

            /// <summary>
            ///     读出的值要落进哪种 C# 局部类型（含结果字典的装箱类型）—— 与字段宽度的标量类型一致。
            /// </summary>
            private static string CsTypeForRead(MSpecDataType type) => CsTypeScalar(type);

            /// <summary>同上（TypeReference 版）：复杂类型仍按 <see cref="CsTypeFor(TypeReference)" /> 走。</summary>
            private string CsTypeForRead(TypeReference type) =>
                type.IsComplex ? CsTypeFor(type) : CsTypeForRead(type.DataType!);

            private string CsTypeFor(MSpecDataType type) => CsTypeScalar(type);

            private string EmitReadScalar(TypeReference type, Scope scope, List<MSpecAttribute> attributes, string readerName) =>
                type.IsComplex
                    ? throw Unsupported($"complex type '{type.ComplexTypeName}' cannot be read as a scalar")
                    : EmitReadScalar(type.DataType!, scope, attributes, readerName);

            private string EmitReadScalarValue(MSpecDataType type, Scope scope, List<MSpecAttribute> attributes, string readerName) =>
                EmitReadScalar(type, scope, attributes, readerName);

            private string EmitReadScalarValue(TypeReference type, Scope scope, List<MSpecAttribute> attributes, string readerName) =>
                type.IsComplex
                    ? throw Unsupported($"complex type '{type.ComplexTypeName}' cannot be read as a scalar")
                    : EmitReadScalarValue(type.DataType!, scope, attributes, readerName);

            private string ReadCall(MSpecDataType dataType, Scope scope, string readerName)
            {
                switch (dataType.Base)
                {
                    case "vstring":
                        // 变长字符串（如 `[simple vstring 'length * 8' segment]`）：宽度 = 语料的
                        // 长度表达式（bits），引擎 ResolveVStringBits 同口径。
                        // 🔴 无长度表达式 = 「读到本缓冲末尾」（引擎 ResolveVStringBits 的无表达式分支同口径）。
                        //    文本介质（jsonWire / htmlWire）与「最后一字段」形状都靠这条语义；不实现它就等于
                        //    整份语料发不出去，而解码本身毫无歧义。
                        if (dataType.LengthExpression is null)
                        {
                            return $"{readerName}.ReadString({readerName}.Remaining * 8)";
                        }

                        return $"{readerName}.ReadString((int)({AsLong(Eval(dataType.LengthExpression, scope, readerName))}))";
                    case "bit":
                        return $"{readerName}.ReadBit()";
                    case "byte":
                        return $"{readerName}.ReadByte()";
                    case "uint":
                        return dataType.Size is int unsignedBits
                            ? unsignedBits switch
                            {
                                8 => $"{readerName}.ReadByte()",
                                16 => $"(ushort){readerName}.ReadUnsigned(16)",
                                24 => $"(uint){readerName}.ReadUnsigned(24)",
                                32 => $"(uint){readerName}.ReadUnsigned(32)",
                                64 => $"(ulong){readerName}.ReadUnsigned(64)",
                                // 纯位流（非标位宽）：按**声明位宽的最小可容纳类型**收敛装箱
                                // （此前一律 long，声明位宽与装箱宽度脱钩）。
                                _ => $"({UnsignedScalar(unsignedBits)}){readerName}.ReadBits({unsignedBits})"
                            }
                            : $"{readerName}.ReadBits(0)";
                    case "int":
                        return dataType.Size is int signedBits
                            ? signedBits switch
                            {
                                8 => $"(sbyte){readerName}.ReadSigned(8)",
                                16 => $"(short){readerName}.ReadSigned(16)",
                                24 => $"(int){readerName}.ReadSigned(24)",
                                32 => $"(int){readerName}.ReadSigned(32)",
                                64 => $"{readerName}.ReadSigned(64)",
                                _ => $"({SignedScalar(signedBits)}){readerName}.ReadSigned({signedBits})"
                            }
                            : $"{readerName}.ReadSigned(0)";
                    case "float":
                        return dataType.Size == 32 ? $"{readerName}.ReadFloat32()" : $"{readerName}.ReadFloat64()";
                    case "string":
                        return $"{readerName}.ReadString({dataType.Size ?? 0})";
                    default:
                        throw Unsupported($"data type '{dataType.Base}' is not supported by the compiled emitter");
                }
            }

            private string WriteCall(TypeReference type, string valueExpr, List<MSpecAttribute> attributes, bool valueIsObject = false, Scope? scope = null)
            {
                MSpecDataType dataType = type.DataType
                    ?? throw Unsupported("complex types must be written through their nested encoder");
                return WriteCall(dataType, valueExpr, attributes, valueIsObject, scope);
            }

            private string WriteCall(MSpecDataType dataType, string valueExpr, List<MSpecAttribute> attributes, bool valueIsObject = false, Scope? scope = null)
            {
                string longExpr = valueIsObject || !IsNumericLiteral(valueExpr)
                    ? $"MSpecExpressionEvaluator.ToLong({valueExpr})"
                    : valueExpr;

                if (dataType.Base == "vstring")
                {
                    // 变长字符串：宽度 = 语料的长度表达式（bits），引擎 WriteDataType 的 vstring 分支同口径。
                    if (dataType.LengthExpression is null)
                    {
                        // 无长度表达式 = 按实收文本的 UTF-8 字节数写（不补零、不截断）——
                        // 与「读到末尾」的读向对称。
                        return $"w.WriteString(MSpecCompiledOps.AsString({valueExpr}), MSpecCompiledOps.UnboundedStringBits(MSpecCompiledOps.AsString({valueExpr})));";
                    }

                    if (scope is null)
                    {
                        throw Unsupported("vstring with a length expression needs a scope to evaluate it");
                    }

                    string bitsExpr = AsLong(Eval(dataType.LengthExpression, scope, null));
                    return $"w.WriteString(MSpecCompiledOps.AsString({valueExpr}), (int)({bitsExpr}));";
                }

                string? dynamicOrder = DynamicByteOrder(attributes, scope, null);
                if (dynamicOrder is not null)
                {
                    // 运行期序（语料 batchSet 条件式）：助手收 order 实参，体内切序写再复位。
                    string dynamicMethod = "WriteBODyn" + _pendingByteOrderHelpers.Count.ToString(CultureInfo.InvariantCulture);
                    _pendingByteOrderHelpers.Add(new ByteOrderHelper(dynamicMethod, string.Empty, null, dataType, dynamicOrder));
                    return $"{dynamicMethod}(w, {longExpr}, {dynamicOrder});";
                }

                string? order = FieldByteOrderOverride(attributes);
                if (order is string overrideOrder)
                {
                    // 逐字段字节序覆盖：值先落 long，助手体内切序写、再复位（引擎 ApplyFieldByteOrderSerialize 同语义）。
                    string method = "WriteBO" + _pendingByteOrderHelpers.Count.ToString(CultureInfo.InvariantCulture);
                    _pendingByteOrderHelpers.Add(new ByteOrderHelper(method, overrideOrder, null, dataType));
                    return $"{method}(w, {longExpr});";
                }

                return BuildWriteStatement(dataType, valueExpr, valueIsObject) + ";";
            }

            /// <summary>不含字节序处理的一条写语句（<c>w.WriteXxx(…)</c>；末尾不带分号）。</summary>
            private string BuildWriteStatement(MSpecDataType dataType, string valueExpr, bool valueIsObject)
            {
                string longExpr = valueIsObject || !IsNumericLiteral(valueExpr)
                    ? $"MSpecExpressionEvaluator.ToLong({valueExpr})"
                    : valueExpr;
                return dataType.Base switch
                {
                    "bit" => $"w.WriteBit(MSpecExpressionEvaluator.ToBool({valueExpr}))",
                    "byte" => $"w.WriteByte((byte){longExpr})",
                    "string" => $"w.WriteString(MSpecCompiledOps.AsString({valueExpr}), {dataType.Size ?? 0})",
                    "uint" => (dataType.Size ?? 0) < 8
                        ? $"w.WriteBits({longExpr}, {dataType.Size})"
                        : $"w.WriteUnsigned({longExpr}, {dataType.Size})",
                    "int" => $"w.WriteSigned({longExpr}, {dataType.Size})",
                    "float" => dataType.Size == 32
                        ? $"w.WriteFloat32((float)MSpecExpressionEvaluator.ToDouble({valueExpr}))"
                        : $"w.WriteFloat64(MSpecExpressionEvaluator.ToDouble({valueExpr}))",
                    _ => throw Unsupported($"data type '{dataType.Base}' cannot be written by the compiled emitter")
                };
            }

            private static bool IsNumericLiteral(string expr) =>
                expr.Length > 0 && (char.IsDigit(expr[0]) || expr[0] == '-') && expr.TrimEnd('L', 'l').All(c => char.IsDigit(c));

            /// <summary>
            ///     字段级 <c>byteOrder</c> 覆盖判定：解析器把类型级属性下推到每个字段
            ///     （<c>getCuratedAttributes</c> parity），所以字段上**几乎总有** byteOrder ——
            ///     与所在类型一致时是空操作；只有**不同于**所在类型级时才需要逐字段切序。
            /// </summary>
            /// <remarks>
            ///     🔴 所在类型的序**未知**时（类型没声明 <c>byteOrder</c>，运行期序由外层继承、
            ///     最终由 codec 级默认序决定）必须**保守发射**切序：切到同一序是幂等操作，
            ///     而漏切会让显式声明了序的字段被按错的序读（某语料的 sockaddr 字段
            ///     <c>byteOrder='"BIG_ENDIAN"'</c> 落在 LE 封装头里，正是这一形态）。
            ///     <para>
            ///         只认**字面量**序；表达式序走 <see cref="DynamicByteOrder" />。
            ///     </para>
            /// </remarks>
            private string? FieldByteOrderOverride(List<MSpecAttribute> attributes)
            {
                string? order = TryGetByteOrder(attributes);
                if (order is null)
                {
                    return null;
                }

                string? current = _currentByteOrderFrames.Count == 0 ? null : _currentByteOrderFrames[^1];
                if (current is not null && order == current)
                {
                    return null;
                }

                return order;
            }

            /// <summary>
            ///     字段级 <c>byteOrder</c> 的**运行期**序表达式（C# 代码）；<c>null</c> = 该字段没有
            ///     byteOrder，或它的值是字面量（走生成期的 <see cref="FieldByteOrderOverride" />）。
            /// </summary>
            /// <remarks>
            ///     <para>
            ///         引擎侧 <c>ApplyFieldByteOrder</c> / <c>ApplyFieldByteOrderSerialize</c> 用**当前求值器**
            ///     求这条属性表达式（<c>EvaluateAsString(attr.Value)</c>），因此序本身可以是运行期值。
            ///     语料把 <c>batchSet</c> 的条件式子下推到每个字段时就是这个形态
            ///     （dcerpc.mspec L48 <c>byteOrder='integerEncoding == IntegerEncoding.BIG_ENDIAN ?
            ///     "BIG_ENDIAN" : "LITTLE_ENDIAN"'</c>，以及 L80 的 payload 字段）。
            ///     </para>
            ///     <para>
            ///         🔴 不接这条通道的后果是**静默错帧**：表达式被 <see cref="TryGetByteOrder" /> 的文本匹配
            ///     当成「无声明」，字段沿用外层序 —— LE 帧的 <c>lengthOfBody</c>（<c>34 00</c>）被读成
            ///     0x3400，成帧判成 13392 字节（探针实测）。
            ///     </para>
            /// </remarks>
            private string? DynamicByteOrder(List<MSpecAttribute> attributes, Scope? scope, string? readerName)
            {
                foreach (MSpecAttribute attribute in attributes)
                {
                    if (attribute.Name != "byteOrder")
                    {
                        continue;
                    }

                    // 字面量序（'"BIG_ENDIAN"' / '"LITTLE_ENDIAN"'）：既有生成期路径负责。
                    if (TryEvalConst(attribute.Value) is { Flavor: Flavor.String })
                    {
                        return null;
                    }

                    if (scope is null)
                    {
                        // 没有作用域就求不出表达式 —— 宁可构建期炸，也不发射「按外层序读」的静默错帧。
                        throw Unsupported(
                            "byteOrder expression requires the field scope to be resolvable at this emit site "
                            + $"(attribute value: {attribute.Value})");
                    }

                    return AsString(Eval(attribute.Value, scope, readerName));
                }

                return null;
            }

            /// <summary>
            ///     逐字段字节序覆盖（解码方向）：生成一个只做「切序 → 读 → 复位」的小助手，
            ///     表达式位置保持不变 —— <see cref="MSpecCompiledReader" /> 是 <c>ref struct</c>，
            ///     关不进 lambda，所以只能落成具名方法。
            /// </summary>
            /// <remarks>
            ///     字面量序 → 生成期定死序的助手（<c>ReadBOn(ref r)</c>）；
            ///     表达式序 → 运行期收 <c>string order</c> 的助手（<c>ReadBODynN(ref r, order)</c>，
            ///     见 <see cref="DynamicByteOrder" />）。
            /// </remarks>
            private string ApplyReadByteOrder(List<MSpecAttribute> attributes, string readExpr, string readerName, string csType, Scope scope)
            {
                string? dynamicOrder = DynamicByteOrder(attributes, scope, readerName);
                if (dynamicOrder is not null)
                {
                    string dynamicMethod = "ReadBODyn" + _pendingByteOrderHelpers.Count.ToString(CultureInfo.InvariantCulture);
                    _pendingByteOrderHelpers.Add(new ByteOrderHelper(
                        dynamicMethod, string.Empty, new ByteOrderRead(csType, readExpr), null, dynamicOrder));
                    return $"{dynamicMethod}(ref {readerName}, {dynamicOrder})";
                }

                string? order = FieldByteOrderOverride(attributes);
                if (order is null)
                {
                    return readExpr;
                }

                string method = "ReadBO" + _pendingByteOrderHelpers.Count.ToString(CultureInfo.InvariantCulture);
                _pendingByteOrderHelpers.Add(new ByteOrderHelper(method, order, new ByteOrderRead(csType, readExpr), null));
                return $"{method}(ref {readerName})";
            }

            /// <summary>发一个字节序助手（解码 = 返回值；编码 = 写一次）。</summary>
            /// <remarks>
            ///     <see cref="ByteOrderHelper.OrderExpr" /> 非空时助手多收一个 <c>string order</c> 形参 ——
            ///     序是**运行期**值（语料的 byteOrder 表达式），实际序由
            ///     <c>MSpecCompiledOps.ParseByteOrder</c> 折算（引擎 <c>ApplyFieldByteOrder</c>
            ///     的 <c>Contains("LITTLE") ? LE : BE</c> 同口径）。
            /// </remarks>
            private void EmitByteOrderHelper(ByteOrderHelper helper)
            {
                string orderSource = helper.OrderExpr is null ? $"Transport.MSpec.Runtime.ByteOrder.{helper.Order}" : "MSpecCompiledOps.ParseByteOrder(order)";
                string extraParameter = helper.OrderExpr is null ? string.Empty : ", object? order";
                if (helper.Read is ByteOrderRead read)
                {
                    Line($"private static {read.CsType} {helper.MethodName}(ref MSpecCompiledReader r{extraParameter})");
                    Open();
                    Line("Transport.MSpec.Runtime.ByteOrder saved = r.ByteOrder;");
                    Line($"r.ByteOrder = {orderSource};");
                    Line($"{read.CsType} value = {read.ReadExpr};");
                    Line("r.ByteOrder = saved;");
                    Line("return value;");
                    Close();
                    return;
                }

                Line($"private static void {helper.MethodName}(MSpecCompiledWriter w, long value{extraParameter})");
                Open();
                Line("Transport.MSpec.Runtime.ByteOrder saved = w.ByteOrder;");
                Line($"w.ByteOrder = {orderSource};");
                Line(BuildWriteStatement(helper.WriteType!, "value", valueIsObject: false) + ";");
                Line("w.ByteOrder = saved;");
                Close();
            }

            private static string? TryGetByteOrder(List<MSpecAttribute> attributes)
            {
                foreach (MSpecAttribute attribute in attributes)
                {
                    if (attribute.Name != "byteOrder")
                    {
                        continue;
                    }

                    string text = attribute.Value is LiteralExpression lit && lit.Value is string s
                        ? s
                        : attribute.Value.ToString() ?? string.Empty;
                    if (text.Contains("LITTLE", StringComparison.OrdinalIgnoreCase))
                    {
                        return "LittleEndian";
                    }

                    if (text.Contains("BIG", StringComparison.OrdinalIgnoreCase))
                    {
                        return "BigEndian";
                    }
                }

                return null;
            }

            // 语料 encoding 属性的两个分派值（ascii 十进制数值 / varLenUint32 变长字节整数）
            // 随 MSpecEncoding 词表一起剔除：两份 Modbus 语料对该属性的命中为 0，
            // 保留词表就是保住一条没有消费者的读写通道。字段一律按声明宽度读写。

            /// <summary>
            ///     <c>nullBytesHex</c> 标记字节（引擎 <c>GetNullBytesHex</c> 的编译期同口径：
            ///     去空白 / 去 <c>0x</c> 前缀 / 奇数位左补 0 / 每两位一字节）。
            /// </summary>
            /// <remarks>
            ///     🔴 属性值是**按字面量种类**求值的，与引擎
            ///     <c>MSpecExpressionEvaluator.EvaluateLiteral → ToString()</c> 同一口径：
            ///     <c>nullBytesHex='202020'</c> 在本仓词法里是 <see cref="LiteralKind.Integer"/>
            ///     （值 <c>Int64 202020</c>），不是字符串 —— 只认 <c>lit.Value is string</c>
            ///     会让它退化成 <c>attribute.Value.ToString()</c>（= 类型全名
            ///     <c>Transport.MSpec.Ast.LiteralExpression</c>），随后 `Convert.ToByte(…, 16)`
            ///     直接 <see cref="FormatException"/>。整数字面量按十进制文本回写才能得到
            ///     引擎那串十六进制字符（202020 → 0x20 0x20 0x20）。
            /// </remarks>
            private static byte[]? TryGetNullBytesHex(List<MSpecAttribute> attributes)
            {
                foreach (MSpecAttribute attribute in attributes)
                {
                    if (attribute.Name != "nullBytesHex")
                    {
                        continue;
                    }

                    string text = LiteralToAttributeText(attribute.Value);
                    text = text.Trim();
                    if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    {
                        text = text.Substring(2);
                    }

                    if (text.Length % 2 != 0)
                    {
                        text = "0" + text;
                    }

                    byte[] bytes = new byte[text.Length / 2];
                    for (int i = 0; i < bytes.Length; i++)
                    {
                        bytes[i] = Convert.ToByte(text.Substring(i * 2, 2), 16);
                    }

                    return bytes;
                }

                return null;
            }

            /// <summary>
            ///     属性值 → 文本（引擎 <c>EvaluateAsString</c> 口径：先按字面量种类求值，再 <c>ToString()</c>）。
            /// </summary>
            /// <remarks>
            ///     语料属性值常常写成 <c>'202020'</c> 这类「看起来是字符串、词法上是整数字面量」的形态
            ///     （本仓 lexer 把纯数字无引号内容解析为 <see cref="LiteralKind.Integer"/>，Value 为 boxed
            ///     <see cref="long"/>）。这条转换是编译期与运行期同口径的唯一入口 —— 不要退回
            ///     <c>Expression.ToString()</c>（那是类型名，不是值）。
            /// </remarks>
            private static string LiteralToAttributeText(Expression expression)
            {
                if (expression is LiteralExpression lit)
                {
                    switch (lit.Kind)
                    {
                        case LiteralKind.Integer:
                        case LiteralKind.Hex:
                            return Convert.ToInt64(lit.Value, CultureInfo.InvariantCulture)
                                .ToString(CultureInfo.InvariantCulture);
                        case LiteralKind.Float:
                            return Convert.ToDouble(lit.Value, CultureInfo.InvariantCulture)
                                .ToString(CultureInfo.InvariantCulture);
                        case LiteralKind.Boolean:
                            return (bool)lit.Value ? "True" : "False";
                        case LiteralKind.String:
                            return lit.Value as string ?? string.Empty;
                        default:
                            return lit.Value?.ToString() ?? string.Empty;
                    }
                }

                return expression.ToString() ?? string.Empty;
            }

            /// <summary>表达式是否引用了处理器读上下文（<c>readBuffer</c>）—— 决定要不要建上下文桥。</summary>
            private static bool ReferencesReadBuffer(Expression expression)
            {
                switch (expression)
                {
                    case IdentifierExpression id:
                        return id.Name == "readBuffer";
                    case FieldAccessExpression fa:
                        return ReferencesReadBuffer(fa.Target);
                    case BinaryExpression bin:
                        return ReferencesReadBuffer(bin.Left) || ReferencesReadBuffer(bin.Right);
                    case UnaryExpression un:
                        return ReferencesReadBuffer(un.Operand);
                    case ConditionalExpression cond:
                        return ReferencesReadBuffer(cond.Condition)
                               || ReferencesReadBuffer(cond.TrueExpression)
                               || ReferencesReadBuffer(cond.FalseExpression);
                    case FunctionCallExpression fc:
                        return fc.Arguments.Any(ReferencesReadBuffer);
                    case GroupedExpression grp:
                        return ReferencesReadBuffer(grp.Inner);
                    case StringWrappedExpression sw:
                        return ReferencesReadBuffer(sw.Inner);
                    default:
                        return false;
                }
            }

            /// <summary>
            ///     强制设置某个类型声明的字节序（未声明则 BE）——
            ///     只给「子段解码器」这类**独立 reader**用：引擎 <c>DecodeSubsegment</c> 为子段新建
            ///     <see cref="Runtime.ParseContext" />（缺省 BE），不继承父序、也不吃 codec 级默认序。
            ///     类型进入/退出与生成入口请用 <see cref="EmitByteOrderEnter" /> / <see cref="EmitEntryByteOrder" />。
            /// </summary>
            private void EmitTypeByteOrder(string target, ComplexTypeDefinition def)
            {
                string? order = TryGetByteOrder(def.Attributes);
                Line($"{target}.ByteOrder = Transport.MSpec.Runtime.ByteOrder.{order ?? "BigEndian"};");
            }

            /// <summary>
            ///     进入类型时切序（解码方向 <c>r</c> / 编码方向 <c>w</c>）：**只在该类型声明了
            ///     <c>byteOrder</c> 时发射** —— 与引擎同口径（类型级属性覆盖上下文序；无属性则沿用外层）。
            /// </summary>
            /// <returns>保存原序的本地变量名（未切序时为 <c>null</c>），交给 <see cref="EmitByteOrderExit" />。</returns>
            /// <remarks>
            ///     🔴 缺了这一步，嵌套类型的 <c>byteOrder</c> 只在根那一层生效：
            ///     <c>_currentByteOrderFrames</c> 只在生成期判定字段级覆盖，运行期 reader/writer 的序
            ///     从未被切换 —— UMAS 的 <c>UmasPDUItem</c>（LITTLE_ENDIAN，根 BIG_ENDIAN）因此在编译式
            ///     通道上把 <c>maxFrameSize</c> 250 读成 64000（**静默错解**）。
            /// </remarks>
            private string? EmitByteOrderEnter(string target, ComplexTypeDefinition def)
            {
                string? order = TryGetByteOrder(def.Attributes);
                if (order is null)
                {
                    return null;
                }

                string saved = Local("bo", def.Name);
                Line($"Transport.MSpec.Runtime.ByteOrder {saved} = {target}.ByteOrder;");
                Line($"{target}.ByteOrder = Transport.MSpec.Runtime.ByteOrder.{order};");
                return saved;
            }

            /// <summary>退出类型时复位（<see cref="EmitByteOrderEnter" /> 的对称操作，栈同口径）。</summary>
            private void EmitByteOrderExit(string target, string? saved)
            {
                if (saved is not null)
                {
                    Line($"{target}.ByteOrder = {saved};");
                }
            }

            /// <summary>
            ///     类型级字节序帧入栈（**生成期模型**）：声明了 `byteOrder` 就记声明的序，否则**继承**外层；
            ///     根帧为 <c>null</c>（= 未知，运行期由语料声明或 codec 级默认序决定）。
            /// </summary>
            private void PushByteOrderFrame(ComplexTypeDefinition def)
            {
                string? parent = _currentByteOrderFrames.Count == 0 ? null : _currentByteOrderFrames[^1];
                _currentByteOrderFrames.Add(TryGetByteOrder(def.Attributes) ?? parent);
            }

            /// <summary>
            ///     生成入口（根 / 类型级通道 / 成帧探针）的字节序：**语料声明优先**（引擎 <c>Decode</c>
            ///     先铺构造器默认序、再由 <c>ApplyByteOrder(rootType)</c> 覆盖），未声明时用调用方给的
            ///     codec 级默认序（<c>MSpecProtocolCodec.RootByteOrder</c>），最后落到 BE。
            /// </summary>
            private void EmitEntryByteOrder(string target, ComplexTypeDefinition def)
            {
                string? order = TryGetByteOrder(def.Attributes);
                Line(order is null
                    ? $"{target}.ByteOrder = rootByteOrder ?? Transport.MSpec.Runtime.ByteOrder.BigEndian;"
                    : $"{target}.ByteOrder = Transport.MSpec.Runtime.ByteOrder.{order};");
            }

            private string NestedArgs(TypeReference reference, Scope scope, string? readerName, bool forDecode, bool forLen = false)
            {
                if (reference.ComplexTypeName is null || !_types.TryGetValue(reference.ComplexTypeName, out ComplexTypeDefinition? def))
                {
                    return forLen ? string.Empty : ", staticCall";
                }

                List<Argument> parameters = ParametersOf(def);
                List<string> args = new();
                for (int i = 0; i < parameters.Count; i++)
                {
                    string name = parameters[i].Name;
                    if (forLen)
                    {
                        // 长度遍历也吃**语料声明的类型实参**（引擎 ResolveTypeParametersForWalk 同口径：
                        // 上游 getLengthInBits 拿的就是构造参数 —— plc4go
                        // `GetLengthInBits` 里的 `actualLength` 来自
                        // `[simple X('1') field]` 的那个 `1`）。
                        // 只有语料没声明该位实参、或该实参在长度作用域里不可解时，才按名字回退
                        // （同名字段 / 外层形参透传 / 类型缺省值）。
                        if (i < reference.Parameters.Count && IsLengthScopeEvaluable(reference.Parameters[i], scope))
                        {
                            ExResult declaredArg = Eval(reference.Parameters[i], scope, null);
                            args.Add(CastToParameter(declaredArg, parameters[i].Type));
                            continue;
                        }

                        args.Add(LenArgumentFor(parameters[i], scope));
                        continue;
                    }

                    Expression? expr = i < reference.Parameters.Count ? reference.Parameters[i] : null;
                    if (expr is null)
                    {
                        args.Add(TypedDefault(parameters[i].Type));
                        continue;
                    }

                    ExResult value = Eval(expr, scope, readerName);
                    args.Add(CastToParameter(value, parameters[i].Type));
                }

                // `_lastItem` 是显式形参（见 TypeNeedsLastItem）：调用方作用域里有就用它，
                // 没有（根 / length 循环 / terminated 循环）按上游缺省 false。
                if (TypeNeedsLastItem(reference.ComplexTypeName))
                {
                    args.Add(LastItemValue(scope));
                }

                if (!forLen)
                {
                    args.Add("staticCall");
                }

                return args.Count == 0 ? string.Empty : ", " + string.Join(", ", args);
            }

            /// <summary>
            ///     该「类型实参表达式」能不能在**长度走查**作用域里安全求值：只有「字面量 + 已绑定在
            ///     <c>Len_</c> 作用域里的局部（形参 / 前面 inject 过的 implicit）」这一形状才求值。
            /// </summary>
            /// <remarks>
            ///     <para>
            ///         <c>Len_</c> 里既没有读游标（<c>curPos</c>）也没有 <c>values</c> 的跨字段求值契约：
            ///         <list type="bullet">
            ///             <item>如 <c>[array COTPParameter ('(headerLength + 1) - curPos') …]</c> ——
            ///             <c>curPos</c> 在长度面不可解，硬求值即生成期 <c>MSPEC021</c>
            ///             （实测：0 警告门禁第一个抓到的就是这个）；</item>
            ///             <item>如 <c>[simple Payload('binary', 'totalLength - openRequest.lengthInBytes - 16')]</c> ——
            ///             <c>totalLength</c> 是自引用 <c>[implicit]</c>，走查里**故意不 inject**
            ///             （见 <see cref="EmitLenField"/> 的 <c>ReferencesLengthInBytes</c> 判断），
            ///             硬求值会把它退化成名字串 ⇒ <c>ToDouble</c> 抛
            ///             <c>FormatException: The input string 'totalLength' …</c>
            ///             （实测：套件 32 例红）。</item>
            ///         </list>
            ///         这两种形状都必须回落到既有的按名回退 <see cref="LenArgumentFor"/>（= 改动前逐字行为）。
            ///     </para>
            ///     <para>
            ///         引擎侧同位置更宽（它把 <c>values</c> 也并进求值域，失败则 catch 成「参数不绑」），
            ///         所以本判断是**保守子集**：能求值的形状两通道一致，不能求值的形状发射器按老规矩 ⇒
            ///         只会更少改变既有读数，不会把不可解的表达式变成运行期异常。
            ///     </para>
            /// </remarks>
            private bool IsLengthScopeEvaluable(Expression expression, Scope scope) => expression switch
            {
                LiteralExpression => true,
                IdentifierExpression id => scope.Lookup(id.Name) is not null,
                ArrayLoopTypeExpression loop => scope.Lookup(loop.Value) is not null,
                BinaryExpression bin => IsLengthScopeEvaluable(bin.Left, scope)
                    && IsLengthScopeEvaluable(bin.Right, scope),
                UnaryExpression un => IsLengthScopeEvaluable(un.Operand, scope),
                ConditionalExpression cond => IsLengthScopeEvaluable(cond.Condition, scope)
                    && IsLengthScopeEvaluable(cond.TrueExpression, scope)
                    && IsLengthScopeEvaluable(cond.FalseExpression, scope),
                GroupedExpression grp => IsLengthScopeEvaluable(grp.Inner, scope),
                StringWrappedExpression wrapped => IsLengthScopeEvaluable(wrapped.Inner, scope),
                CastExpression cast => IsLengthScopeEvaluable(cast.Target, scope),
                _ => false
            };

            private string NestedArgsForTypeName(string typeName, Scope scope)
            {
                if (!_types.TryGetValue(typeName, out ComplexTypeDefinition? def))
                {
                    return string.Empty;
                }

                List<Argument> parameters = ParametersOf(def);
                bool needsLastItem = TypeNeedsLastItem(typeName);
                if (parameters.Count == 0 && !needsLastItem)
                {
                    return string.Empty;
                }

                List<string> args = new();
                foreach (Argument arg in parameters)
                {
                    args.Add(LenArgumentFor(arg, scope));
                }

                if (needsLastItem)
                {
                    args.Add(LastItemValue(scope));
                }

                return args.Count == 0 ? string.Empty : ", " + string.Join(", ", args);
            }

            /// <summary>
            ///     长度遍历面的一个类型实参：同名字段从 <c>values</c> 取、**外层方法形参就地透传**、
            ///     都没有才用类型缺省值（引擎 <c>ComputeStructuralLengthInBits</c> 把外层的
            ///     <c>parameters</c> 一路传下去，同一口径）。
            /// </summary>
            /// <remarks>
            ///     🔴 少了「形参就地透传」这一条，长度遍历会把嵌套类型的判别参数当成**类型缺省值**：
            ///     <c>EipPacket(bit response)</c> 这类根类型在 <c>Len_EipPacket(values, false, …)</c> 里
            ///     永远按 request 侧算 ⇒ <c>implicit packetLength</c>（= 结构长度 - 24）与实际选中的
            ///     case 不一致（Null 响应 24 字节被算成 28 字节）。
            /// </remarks>
            private string LenArgumentFor(Argument arg, Scope scope)
            {
                TypeReference? declared = ResolveFieldType(arg.Name);
                if (declared is null && scope.Lookup(arg.Name) is { IsParameter: true })
                {
                    // 外层方法形参：直接透传（形参类型已与语料声明一致）。
                    return ParamName(arg.Name);
                }

                if (declared is not null)
                {
                    bool complexDict = declared.IsComplex && !_enums.ContainsKey(declared.ComplexTypeName!);
                    string raw = complexDict
                        ? $"MSpecCompiledOps.GetDict(values, \"{arg.Name}\")"
                        : $"MSpecCompiledOps.Get(values, \"{arg.Name}\")";
                    return CastToParameter(new ExResult(raw, complexDict ? Flavor.Dict : Flavor.Object, declared.ComplexTypeName), arg.Type);
                }

                return TypedDefault(arg.Type);
            }

            /// <summary>类型实参的 C# 缺省值（带参数类型的强制转换，避免长整型字面量塞不进 uint/byte 形参）。</summary>
            private string TypedDefault(TypeReference type)
            {
                if (type.IsComplex)
                {
                    return _enums.ContainsKey(type.ComplexTypeName!) ? "string.Empty" : "null";
                }

                MSpecDataType dataType = type.DataType!;
                if (dataType.Base is "string" or "vstring")
                {
                    return "string.Empty";
                }

                if (dataType.Base == "bit")
                {
                    return "false";
                }

                string cs = CsTypeScalar(dataType);
                return cs switch
                {
                    "byte" => "(byte)0",
                    "ushort" => "(ushort)0",
                    "uint" => "(uint)0",
                    "ulong" => "(ulong)0",
                    "sbyte" => "(sbyte)0",
                    "short" => "(short)0",
                    "int" => "(int)0",
                    "float" => "0f",
                    "double" => "0d",
                    _ => "0L"
                };
            }

            private string LenArgsFor(string typeName)
            {
                if (!_types.TryGetValue(typeName, out ComplexTypeDefinition? def))
                {
                    return string.Empty;
                }

                List<Argument> parameters = ParametersOf(def);
                if (parameters.Count == 0)
                {
                    // 元素类型消费 `_lastItem` 时长度求和没有「末元素」上下文（引擎
                    // EvaluateArraySizeInBytes 同样逐元素按结构长度累加）⇒ 按上游缺省 false。
                    return TypeNeedsLastItem(typeName) ? ", false" : string.Empty;
                }

                throw Unsupported(
                    $"type '{typeName}' declares parameters and is used as an ARRAY_SIZE_IN_BYTES element; "
                    + "parameter threading through the length sum is not implemented (pilot surface)");
            }

            private string CastToParameter(ExResult value, TypeReference parameterType)
            {
                if (parameterType.IsComplex && _enums.ContainsKey(parameterType.ComplexTypeName!))
                {
                    return AsString(value);
                }

                if (parameterType.IsComplex)
                {
                    // 复杂类型参数：传字典本身（引擎同口径 —— ResolveTypeParameters 求值实参）。
                    return $"({AsObject(value)} as Dictionary<string, object>)";
                }

                if (parameterType.DataType is not null && parameterType.DataType.Base == "string")
                {
                    return AsString(value);
                }

                if (parameterType.DataType is not null && parameterType.DataType.Base == "bit")
                {
                    return AsBool(value);
                }

                string cs = ParameterCsType(parameterType);
                return cs switch
                {
                    "byte" => $"(byte){AsLong(value)}",
                    "ushort" => $"(ushort){AsLong(value)}",
                    "uint" => $"(uint){AsLong(value)}",
                    "ulong" => $"(ulong){AsLong(value)}",
                    "sbyte" => $"(sbyte){AsLong(value)}",
                    "short" => $"(short){AsLong(value)}",
                    "int" => $"(int){AsLong(value)}",
                    "float" => $"(float)MSpecExpressionEvaluator.ToDouble({AsObject(value)})",
                    "double" => $"MSpecExpressionEvaluator.ToDouble({AsObject(value)})",
                    _ => AsLong(value)
                };
            }

            /// <param name="parameters">子类型声明参数（语料括号里的形参）。</param>
            /// <param name="forDecode">解码方向（<c>forDecode</c> 只影响历史调用面的可读性，当前签名两支相同）。</param>
            /// <param name="needsLastItem">
            ///     尾随一个 <c>bool p_lastItem</c>（见 <see cref="TypeNeedsLastItem" />）：只有真正消费
            ///     <c>_lastItem</c> 的类型才加，其余类型签名逐字不变。
            /// </param>
            private string ParameterSignature(List<Argument> parameters, bool forDecode, bool needsLastItem = false)
            {
                List<string> parts = new();
                foreach (Argument arg in parameters)
                {
                    string cs = ParameterCsType(arg.Type);
                    string name = ParamName(arg.Name);
                    parts.Add($"{cs} {name}");
                }

                if (needsLastItem)
                {
                    parts.Add("bool " + LastItemParamName);
                }

                return parts.Count == 0 ? string.Empty : ", " + string.Join(", ", parts);
            }

            private static string DecStaticCallParameter(string signature) =>
                signature + ", Func<string, object?[], object?>? staticCall";

            /// <param name="parameters">子类型声明参数。</param>
            /// <param name="forDecode">解码方向（<c>forDecode: false</c> 追加 <c>staticCall</c> 实参）。</param>
            /// <param name="needsLastItem">尾随 <c>p_lastItem</c> 实参（与 <see cref="ParameterSignature" /> 同判据）。</param>
            /// <param name="lastItem">该实参的取值表达式。</param>
            private string ArgList(List<Argument> parameters, bool forDecode, bool needsLastItem = false, string lastItem = "false")
            {
                List<string> parts = new();
                foreach (Argument arg in parameters)
                {
                    parts.Add(ParamName(arg.Name));
                }

                if (needsLastItem)
                {
                    parts.Add(lastItem);
                }

                string args = parts.Count == 0 ? string.Empty : ", " + string.Join(", ", parts);
                return forDecode ? args : args + ", staticCall";
            }

            private void DeclareParameters(Scope scope, List<Argument> parameters, bool needsLastItem = false)
            {
                foreach (Argument arg in parameters)
                {
                    string cs = ParameterCsType(arg.Type);
                    Flavor flavor = cs switch
                    {
                        "bool" => Flavor.Bool,
                        "string" => Flavor.String,
                        "Dictionary<string, object>?" => Flavor.Dict,
                        _ => Flavor.Numeric
                    };
                    scope.Declare(arg.Name, new Sym(ParamName(arg.Name), flavor, arg.Type.IsComplex && flavor == Flavor.Dict ? arg.Type.ComplexTypeName : null, isParameter: true));
                }

                if (needsLastItem)
                {
                    // 语料表达式里的 `_lastItem` 直接绑到这个形参（不再退化成字符串字面量）。
                    scope.Declare(LastItemName, new Sym(LastItemParamName, Flavor.Bool, isParameter: true));
                }
            }

            private string ParameterCsType(TypeReference type)
            {
                if (type.IsComplex)
                {
                    if (_enums.ContainsKey(type.ComplexTypeName!))
                    {
                        // 枚举型判别参数：调用方传的是成员名（与引擎 values/parameters 口径一致）。
                        return "string";
                    }

                    // 复杂类型参数（例如某语料的复合类型参数）：引擎把解码后的
                    // 子字典整个传下去（ResolveTypeParameters 求值实参 → Dictionary），
                    // 生成代码用可空字典同口径承载（成员访问走字典取值）。
                    return "Dictionary<string, object>?";
                }

                MSpecDataType dataType = type.DataType!;
                return CsTypeScalar(dataType);
            }

            private string CsTypeFor(TypeReference type)
            {
                if (!type.IsComplex)
                {
                    return CsTypeScalar(type.DataType!);
                }

                return _enums.ContainsKey(type.ComplexTypeName!) ? "object?" : "Dictionary<string, object?>";
            }

            private string CsTypeScalar(TypeReference type) => CsTypeScalar(type.DataType!);

            private static string CsTypeScalar(MSpecDataType dataType) => dataType.Base switch
            {
                "bit" => "bool",
                "byte" => "byte",
                "uint" => dataType.Size is int unsignedBits ? UnsignedScalar(unsignedBits) : "long",
                "int" => dataType.Size is int signedBits ? SignedScalar(signedBits) : "long",
                "float" => dataType.Size == 32 ? "float" : "double",
                "string" => "string",
                "vstring" => "string",
                "uint8" => "byte",
                _ => throw new NotSupportedException($"data type '{dataType.Base}' has no C# scalar mapping")
            };

            /// <summary>
            ///     <c>uint N</c> 的声明位宽 → **最小可容纳**的无符号整数类型（声明位宽是权威）。
            /// </summary>
            /// <remarks>
            ///     8/16/24/32/64 之外的非标位宽（<c>uint 2</c> 的 CANopen 长度字段、<c>uint 7</c> 的服务码、
            ///     <c>uint 40/48/56</c> 的 bit-string 字段）以前一律回落 <see cref="long" /> —— 那让「声明了位宽」
            ///     与「装箱宽度」脱钩。按 N 取最小可容纳类型后，<c>uint 4</c> 的 0..15 给 <see cref="byte" />、
            ///     <c>uint 22</c> 给 <see cref="uint" />、<c>uint 40</c> 给 <see cref="ulong" />：
            ///     值域不会因此变窄（容器宽度 ≥ 声明宽度），只是不再虚胖。
            /// </remarks>
            private static string UnsignedScalar(int bits) => bits switch
            {
                <= 8 => "byte",
                <= 16 => "ushort",
                <= 32 => "uint",
                _ => "ulong"
            };

            /// <summary><c>int N</c> 的声明位宽 → 最小可容纳的有符号整数类型（与 <see cref="UnsignedScalar" /> 对称）。</summary>
            private static string SignedScalar(int bits) => bits switch
            {
                <= 8 => "sbyte",
                <= 16 => "short",
                <= 32 => "int",
                _ => "long"
            };

            private static Flavor FlavorOf(MSpecDataType type) => type.Base switch
            {
                "bit" => Flavor.Bool,
                "string" => Flavor.String,
                "vstring" => Flavor.String,
                _ => Flavor.Numeric
            };

            private static Flavor FlavorOf(TypeReference type)
            {
                if (type.IsComplex)
                {
                    return Flavor.Dict;
                }

                return type.DataType!.Base switch
                {
                    "bit" => Flavor.Bool,
                    "string" => Flavor.String,
                    _ => Flavor.Numeric
                };
            }

            private static long DataTypeBits(MSpecDataType dataType) => dataType.Base switch
            {
                "bit" => 1,
                "byte" => 8,
                "int" or "uint" or "float" or "string" => dataType.Size ?? 0,
                _ => 0
            };

            private static int DataTypeBytes(MSpecDataType dataType)
            {
                long bits = DataTypeBits(dataType);
                if (bits <= 0 || bits % 8 != 0)
                {
                    throw new NotSupportedException(
                        $"checksum field width {bits} bit(s) is not byte aligned; deferred backfill needs whole bytes");
                }

                return (int)(bits / 8);
            }

            private static bool ReferencesLengthInBytes(Expression expression)
            {
                switch (expression)
                {
                    case IdentifierExpression id:
                        return id.Name == "lengthInBytes";
                    case FieldAccessExpression fa:
                        return fa.Member == "lengthInBytes" || ReferencesLengthInBytes(fa.Target);
                    case BinaryExpression bin:
                        return ReferencesLengthInBytes(bin.Left) || ReferencesLengthInBytes(bin.Right);
                    case UnaryExpression un:
                        return ReferencesLengthInBytes(un.Operand);
                    case ConditionalExpression cond:
                        return ReferencesLengthInBytes(cond.Condition)
                               || ReferencesLengthInBytes(cond.TrueExpression)
                               || ReferencesLengthInBytes(cond.FalseExpression);
                    case FunctionCallExpression fc:
                        return fc.Arguments.Any(ReferencesLengthInBytes);
                    case GroupedExpression grp:
                        return ReferencesLengthInBytes(grp.Inner);
                    case StringWrappedExpression sw:
                        return ReferencesLengthInBytes(sw.Inner);
                    default:
                        return false;
                }
            }

            private static List<Argument> ParametersOf(ComplexTypeDefinition def) => def switch
            {
                TypeDefinition td => td.Parameters,
                DiscriminatedTypeDefinition dtd => dtd.Parameters,
                DataIoDefinition dio => dio.Parameters,
                _ => new List<Argument>()
            };

            private static List<FieldDefinition> FieldsOf(ComplexTypeDefinition def) => def switch
            {
                TypeDefinition td => td.Fields,
                DiscriminatedTypeDefinition dtd => dtd.Fields,
                _ => new List<FieldDefinition>()
            };

            private static string DiscriminatorKey(VariableLiteral literal) =>
                literal.Path.Count > 0 ? literal.Path[^1] : literal.Name;

            private List<string> ComputeReachable(string rootTypeName)
            {
                List<string> ordered = new();
                HashSet<string> seen = new(StringComparer.Ordinal);
                Queue<string> queue = new();
                queue.Enqueue(rootTypeName);
                seen.Add(rootTypeName);

                while (queue.Count > 0)
                {
                    string name = queue.Dequeue();
                    if (!_types.TryGetValue(name, out ComplexTypeDefinition? def))
                    {
                        throw Unsupported($"type reference '{name}' is not defined in the corpus");
                    }

                    ordered.Add(name);
                    foreach (FieldDefinition field in AllFields(def))
                    {
                        foreach (TypeReference reference in ReferencedTypes(field))
                        {
                            if (reference.ComplexTypeName is string complex
                                && !seen.Contains(complex)
                                && _types.ContainsKey(complex)
                                && !_enums.ContainsKey(complex))
                            {
                                seen.Add(complex);
                                queue.Enqueue(complex);
                            }
                        }
                    }
                }

                return ordered;
            }

            private static IEnumerable<FieldDefinition> AllFields(ComplexTypeDefinition def)
            {
                foreach (FieldDefinition field in FieldsOf(def))
                {
                    foreach (FieldDefinition nested in AllFieldsOf(field))
                    {
                        yield return nested;
                    }
                }
            }

            /// <summary>一个字段及其嵌套（typeSwitch 案例体可再含 typeSwitch —— 可嵌套两层）。</summary>
            private static IEnumerable<FieldDefinition> AllFieldsOf(FieldDefinition field)
            {
                yield return field;
                if (field is not TypeSwitchField typeSwitch)
                {
                    yield break;
                }

                foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                {
                    foreach (FieldDefinition caseField in caseStmt.Fields)
                    {
                        foreach (FieldDefinition nested in AllFieldsOf(caseField))
                        {
                            yield return nested;
                        }
                    }
                }
            }

            private static IEnumerable<TypeReference> ReferencedTypes(FieldDefinition field)
            {
                switch (field)
                {
                    case SimpleField sf:
                        yield return sf.Type;
                        break;
                    case ConstField cf:
                        yield return cf.Type;
                        break;
                    case OptionalField of:
                        yield return of.Type;
                        break;
                    case ArrayField af:
                        yield return af.Type;
                        break;
                    case DiscriminatorField df:
                        yield return df.Type;
                        break;
                    case EnumField ef:
                        yield return ef.Type;
                        break;
                    case VirtualField vf:
                        yield return vf.Type;
                        break;
                    case PeekField pf:
                        yield return pf.Type;
                        break;
                    case ManualField mf:
                        yield return mf.Type;
                        break;
                    case ManualArrayField maf:
                        yield return maf.Type;
                        break;
                    case AssertField assf:
                        yield return assf.Type;
                        break;
                    case AbstractField abs:
                        yield return abs.Type;
                        break;
                }
            }

            private void Declare(Scope scope, FieldDefinition field, Sym sym, bool enabled)
            {
                if (!enabled)
                {
                    return;
                }

                string name = FieldNameOf(field) ?? string.Empty;
                if (name.Length > 0)
                {
                    scope.Declare(name, sym);
                }
            }

            private static string Describe(FieldDefinition field) => field.GetType().Name;

            /// <summary>
            ///     编码/长度遍历面：字段名 → 声明类型。表达式里的标识符在编码方向不是本地变量，
            ///     而是 <c>values</c> 字典里的键（引擎 MergeVariablesSerializeWithValues 同口径）。
            /// </summary>
            private void PushFieldTypes(List<FieldDefinition> fields)
            {
                Dictionary<string, FieldDefinition> map = new(StringComparer.Ordinal);
                CollectFieldTypes(fields, map);
                _fieldTypeFrames.Add(map);
            }

            private void CollectFieldTypes(List<FieldDefinition> fields, Dictionary<string, FieldDefinition> map)
            {
                foreach (FieldDefinition field in fields)
                {
                    if (field is TypeSwitchField typeSwitch)
                    {
                        foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                        {
                            CollectFieldTypes(caseStmt.Fields, map);
                        }

                        continue;
                    }

                    string? name = FieldNameOf(field);
                    if (name is not null && !map.ContainsKey(name))
                    {
                        map[name] = field;
                    }
                }
            }

            private static string? FieldNameOf(FieldDefinition field) => field switch
            {
                SimpleField sf => sf.Name,
                ConstField cf => cf.Name,
                ImplicitField imf => imf.Name,
                DiscriminatorField df => df.Name,
                VirtualField vf => vf.Name,
                ArrayField af => af.Name,
                ChecksumField chf => chf.Name,
                EnumField ef => ef.Name,
                OptionalField of => of.Name,
                PeekField pf => pf.Name,
                ManualField mf => mf.Name,
                ManualArrayField maf => maf.Name,
                _ => null
            };

            private static TypeReference? TypeOf(FieldDefinition field) => field switch
            {
                SimpleField sf => sf.Type,
                ConstField cf => cf.Type,
                DiscriminatorField df => df.Type,
                // `[implicit]` 字段的声明类型：`[implicit uint 16 packetLength …]` 参与
                // typeSwitch 判别（`'0'` 分支 = Null 响应），少了这一支生成期就报
                // MSPEC021 "typeSwitch discriminator 'packetLength' is not resolvable at the switch site"
                // （解码方向不受影响 —— 隐式字段在 switch 之前已读进作用域；缺的是编码/长度方向的字段类型表）。
                ImplicitField imf => new TypeReference { DataType = imf.Type },
                VirtualField vf => vf.Type,
                ArrayField af => af.Type,
                EnumField ef => ef.Type,
                OptionalField of => of.Type,
                PeekField pf => pf.Type,
                ManualField mf => mf.Type,
                ManualArrayField maf => maf.Type,
                _ => null
            };

            private FieldDefinition? ResolveField(string name)
            {
                for (int i = _fieldTypeFrames.Count - 1; i >= 0; i--)
                {
                    if (_fieldTypeFrames[i].TryGetValue(name, out FieldDefinition? field))
                    {
                        return field;
                    }
                }

                return null;
            }

            private TypeReference? ResolveFieldType(string name) =>
                ResolveField(name) is FieldDefinition field ? TypeOf(field) : null;

            private static string Escape(string text) => text.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n");

            private static string ParamName(string name) => "p_" + Sanitize(name);

            /// <summary>
            ///     生成期判定 <c>[checksum] verify='false'</c>（引擎
            ///     运行期求值引擎 `IsChecksumVerified` 的编译期等价：缺省 true，非布尔字面量按 true）。
            /// </summary>
            /// <remarks>
            ///     词表与判据来自链进来的同一份 <see cref="MSpecFramePlane" /> —— 生成器与引擎对
            ///     「这个字段要不要验」必须只有一个答案，否则同一份语料在两条通道上判死判活不同。
            /// </remarks>
            private static bool IsChecksumVerifiedAtGenerationTime(ChecksumField field)
            {
                Ast.Attribute? verify = MSpecFramePlane.Find(field.Attributes, MSpecFramePlane.VerifyAttributeName);
                if (verify is null)
                {
                    return true;
                }

                return !MSpecFramePlane.TryGetBooleanLiteral(verify.Value, out bool value) || value;
            }

            private string Local(string prefix, string hint)
            {
                _localId++;
                return prefix + _localId.ToString(CultureInfo.InvariantCulture) + "_" + Sanitize(hint);
            }

            private static string Sanitize(string text)
            {
                StringBuilder sb = new(text.Length);
                foreach (char c in text)
                {
                    sb.Append(char.IsLetterOrDigit(c) || c == '_' ? c : '_');
                }

                string result = sb.ToString();
                return result.Length == 0 ? "v" : result;
            }

            private NotSupportedException Unsupported(string message) =>
                new($"{_request.ClassName} (root '{_request.RootTypeName}'): {message}");

            // ---- 代码书写 ----

            private void Line(string text)
            {
                if (text.Length == 0)
                {
                    _sb.Append('\n');
                    return;
                }

                _sb.Append(' ', _indent * 4);
                _sb.Append(text);
                _sb.Append('\n');
            }

            private void Open()
            {
                Line("{");
                _indent++;
            }

            /// <summary>
            ///     把一段**已按 <paramref name="renderedIndent" /> 缩进**渲染好的文本追加到当前缓冲，
            ///     必要时整体改缩进到当前 <see cref="_indent" />（判别链分块嵌套后分支体要下沉）。
            /// </summary>
            /// <remarks>
            ///     缩进相同时直接追加 ⇒ 未分块的产物逐字节不变。<see cref="Line" /> 保证每行都是
            ///     「<c>renderedIndent * 4</c> 个空格 + 正文」，空行只有 <c>\n</c>（不加空格，避免行尾空白）。
            /// </remarks>
            private void AppendReindented(string text, int renderedIndent)
            {
                if (renderedIndent == _indent || text.Length == 0)
                {
                    _sb.Append(text);
                    return;
                }

                int from = renderedIndent * 4;
                int to = _indent * 4;
                int start = 0;
                while (start < text.Length)
                {
                    int end = text.IndexOf('\n', start);
                    int length = (end < 0 ? text.Length : end) - start;
                    if (length > 0)
                    {
                        _sb.Append(' ', to);
                        string line = text.Substring(start, length);
                        _sb.Append(length > from ? line.Substring(from) : line.TrimStart(' '));
                        _sb.Append('\n');
                    }
                    else
                    {
                        _sb.Append('\n');
                    }

                    if (end < 0)
                    {
                        return;
                    }

                    start = end + 1;
                }
            }

            private void Close(string suffix = "")
            {
                _indent--;
                Line("}" + suffix);
            }
        }
    }

}
