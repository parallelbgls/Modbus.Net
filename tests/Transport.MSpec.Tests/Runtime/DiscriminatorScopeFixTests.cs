using Transport.MSpec.Parser;
using Transport.MSpec.Runtime;
using Transport.MSpec.TestHelpers;
using Xunit;

namespace Transport.MSpec.Tests.Runtime
{
    /// <summary>
    ///     嵌套判别形状：引擎判别符/表达式作用域修复。
    ///
    ///     主阻断：discriminatedType 的 case 体内再套一层 typeSwitch，且内层
    ///     判别符是**同一个 case 体里先解出来的字段**（[simple]/[virtual]，非类型参数）。
    ///     旧引擎 <c>DecodeTypeSwitch</c> 的判别符解析走 static
    ///     <c>ResolveDiscriminator(VariableLiteral, ParseContext)</c>——只查 context 变量，
    ///     看不到 case 体 result 字典（逐字段求值器用的 merged 视图却能看到）→
    ///     匹配 0 个 case、case 字段从未读、body 断流。编码侧
    ///     <c>ResolveDiscriminatorFromValues</c> 本来就读 values 字典——作用域不对称。
    ///     影响上游 ExtensionObject.bodyKind / Variant 值体那一类语料帧。
    ///
    ///     case 体内 <c>[optional]</c> 字段判空后以 null 落 result，
    ///     <c>MergeVariablesWithResult</c> 跳过 null 值 → 后续
    ///     <c>[array] count 'arrayLength == null ? 1 : arrayLength'</c> 查不到
    ///     <c>arrayLength</c> → 标识符兜底返回**变量名字符串** →
    ///     <c>ToLong("arrayLength")</c> 抛 FormatException。影响同类语料帧。
    ///     修复语义 = PLC4X 局部变量语义：声明了但为 null 的字段，在 array 循环计数
    ///     求值作用域内可见为 null（不静默返回名字）。
    ///
    ///     复现锚点（合成语料形状）：
    ///     · G-A simple 判别（本文件 NestedSimpleDiscrim）
    ///     · G-B virtual 判别（上游 ExtensionObject bodyKind 形状，NestedVirtualDiscrim）
    ///     · G-C 类型参数形判别符（对照，修复前即可达，NestedParamDiscrim）
    ///     · 帧 #10 最小形状 = Variant 的 arrayLengthSpecified/arrayLength 结构（OptionalNullArrayCount）
    /// </summary>
    public class DiscriminatorScopeFixTests
    {
        /// <summary>行内语料 → 编译式门面；<paramref name="byteOrder" /> 是 codec 级默认序。</summary>
        private static CompiledCorpus CreateEngine(string mspec, ByteOrder byteOrder = ByteOrder.LittleEndian) =>
            InlineCorpusHarness.ForAllTypes(mspec, null, byteOrder);

        private static Dictionary<string, object> NonNull(Dictionary<string, object?> source)
        {
            Dictionary<string, object> copy = new Dictionary<string, object>();
            foreach (KeyValuePair<string, object?> kvp in source)
            {
                if (kvp.Value is not null)
                {
                    copy[kvp.Key] = kvp.Value;
                }
            }

            return copy;
        }

        // ================================================================
        // G-A：case 体内嵌套 switch，判别符 = 同体内先解的 [simple] 字段
        // ================================================================

        private const string NestedSimpleDiscrim = @"
[discriminatedType Root(bit outer)
    [typeSwitch outer
        ['true' Inner
            [simple uint 8 kind]
            [typeSwitch kind
                ['1' CaseOne
                    [simple uint 16 pOne]
                ]
                ['2' CaseTwo
                    [simple uint 16 pTwo]
                ]
            ]
        ]
    ]
]
";

        // 锚点帧 010134120000（outer/ext 走参数非线上字段）：
        // byte0=kind=0x01 → pOne = byte1-2 LE = 0x3401；byte3-5 = 未消费的尾部。
        private static readonly byte[] GASimpleFrame = Convert.FromHexString("010134120000");

        [Fact]
        public void E1_Decode_NestedSwitchInCaseBody_ReadsSimpleDiscriminatorFromCaseResult()
        {
            // 🔴 RED（修复前）：kind=1 已解出、_type=Inner，但内层 switch 匹配 0 case
            // → 无 _type.kind、无 pOne（body 断流）。修复后内层 CaseOne 命中。
            CompiledCorpus corpus = CreateEngine(NestedSimpleDiscrim);
            Dictionary<string, object> parameters = new Dictionary<string, object> { ["outer"] = true };

            Dictionary<string, object?> result = corpus.Decode("Root", GASimpleFrame, parameters);

            Assert.Equal("Inner", result["_type"]);
            Assert.Equal(1L, Convert.ToInt64(result["kind"]));
            Assert.Equal("CaseOne", result["_type.kind"]);
            Assert.Equal(0x3401L, Convert.ToInt64(result["pOne"]));
            Assert.False(result.ContainsKey("pTwo"));
        }

        [Fact]
        public void E1_Encode_RoundTrip_DecodedNestedCaseDictionary_ReproducesInnerBody()
        {
            // 读→写闭环：解码字典（含分层键 _type.kind）回喂 Encode 必须写出内层
            // case body（编码侧 SelectTypeSwitchCase 本就有分层键 + 值匹配三档；
            // 此前失绿全因解码侧根本没解出内层 body）。
            CompiledCorpus corpus = CreateEngine(NestedSimpleDiscrim);
            Dictionary<string, object> parameters = new Dictionary<string, object> { ["outer"] = true };

            Dictionary<string, object?> decoded = corpus.Decode("Root", GASimpleFrame, parameters);
            byte[] encoded = corpus.Encode("Root", NonNull(decoded), parameters);

            // 声明字段 = kind(1B) + pOne(2B)：帧尾 3B 未消费填充不属于声明面。
            Assert.Equal(Convert.FromHexString("010134"), encoded);
        }

        // ================================================================
        // G-B：判别符 = [virtual] 字段（语料 bodyKind 形状）
        // ================================================================

        private const string NestedVirtualDiscrim = @"
[discriminatedType Root(bit outer)
    [typeSwitch outer
        ['true' Inner
            [simple uint 8 flagA]
            [virtual uint 8 kind 'flagA']
            [typeSwitch kind
                ['1' CaseOne
                    [simple uint 16 pOne]
                ]
            ]
        ]
    ]
]
";

        [Fact]
        public void E1_Decode_NestedSwitchDiscriminator_VirtualFieldInCaseBody()
        {
            // 上游 ExtensionObject 的 bodyKind 是 [virtual]：同样只在 case 体
            // result 字典里，旧引擎内层 switch 匹配 0 case。
            CompiledCorpus corpus = CreateEngine(NestedVirtualDiscrim);
            Dictionary<string, object> parameters = new Dictionary<string, object> { ["outer"] = true };

            Dictionary<string, object?> result = corpus.Decode("Root", GASimpleFrame, parameters);

            Assert.Equal("Inner", result["_type"]);
            Assert.Equal(1L, Convert.ToInt64(result["flagA"]));
            Assert.Equal(1L, Convert.ToInt64(result["kind"]));
            Assert.Equal("CaseOne", result["_type.kind"]);
            Assert.Equal(0x3401L, Convert.ToInt64(result["pOne"]));
        }

        // ================================================================
        // G-C 对照组：判别符 = case 头绑定的类型参数（修复前即可达，不得变化）
        // ================================================================

        private const string NestedParamDiscrim = @"
[discriminatedType Root(bit outer, uint 8 ext)
    [typeSwitch outer
        ['true' Inner(uint 8 ext)
            [typeSwitch ext
                ['1' CaseOne
                    [simple uint 16 pOne]
                ]
            ]
        ]
    ]
]
";

        [Fact]
        public void E1_NegativeControl_TypeParameterDiscriminator_BehaviorUnchanged()
        {
            // no-op 变异对照锚点：类型参数形判别符走 context，修复前后都必须绿，
            // 且键面维持 _type + _type.ext 分层键。
            CompiledCorpus corpus = CreateEngine(NestedParamDiscrim);
            Dictionary<string, object> parameters = new Dictionary<string, object> { ["outer"] = true, ["ext"] = (ulong)1 };

            Dictionary<string, object?> result = corpus.Decode("Root", Convert.FromHexString("341200"), parameters);

            Assert.Equal("Inner", result["_type"]);
            Assert.Equal("CaseOne", result["_type.ext"]);
            Assert.Equal(0x1234L, Convert.ToInt64(result["pOne"]));
        }

        [Fact]
        public void E1_NegativeControl_UndeclaredDiscriminator_RejectedAtEmitTime()
        {
            // 判别符既不是类型参数、也不在作用域内时：编译式通道在**发射期**硬失败
            // （NotSupportedException），不会产出「静默跳过 / 误配 case」的生成代码。
            // 🔴 原用例锁定的是引擎「安全空返回空字典」的行为，引擎删除后该形态无编译式等价；
            //    这里把同一份语料转成「生成期拒绝」的锁 —— 意图（不得静默错解）保留且更早暴露。
            Assert.Throws<NotSupportedException>(() => CreateEngine(@"
[discriminatedType Root(bit outer)
    [typeSwitch outer
        ['true' Inner
            [typeSwitch missingDiscrim
                ['1' CaseOne
                    [simple uint 16 pOne]
                ]
            ]
        ]
    ]
]
"));
        }

        // ================================================================
        // [optional] 恒 null 字段进 array count 作用域（帧 #10 最小形状）
        // ================================================================

        private const string OptionalNullArrayCount = @"
[discriminatedType OptArrRoot
    [simple bit arrayLengthSpecified]
    [reserved int 7 '0x00']
    [simple uint 8 variantType]
    [typeSwitch variantType,arrayLengthSpecified
        ['1' VariantBoolean
            [optional int 32 arrayLength 'arrayLengthSpecified']
            [array uint 8 value count 'arrayLength == null ? 1 : arrayLength']
        ]
    ]
]
";

        [Fact]
        public void E2_Decode_OptionalFieldDecodedNull_CountExpressionSeesNull()
        {
            // 修复前：arrayLength 不在 merged（null 被跳过）→ 标识符兜底返回名字
            // "arrayLength" → ToLong 抛 FormatException（同类语料帧症状）。
            // 修复后（PLC4X 局部变量语义）：声明了但为 null → 'arrayLength == null'
            // 成立 → count=1 → 读 1 个元素。
            CompiledCorpus corpus = CreateEngine(OptionalNullArrayCount);

            // byte0: bit7=0(specified=false), 7 reserved zeros; byte1: type=1; byte2: value
            Dictionary<string, object?> result = corpus.Decode("OptArrRoot", Convert.FromHexString("00012A"));

            Assert.Equal("VariantBoolean", result["_type"]);
            Assert.Null(result["arrayLength"]);
            List<object?> values = Assert.IsAssignableFrom<List<object?>>(result["value"]);
            Assert.Single(values);
            Assert.Equal(42L, Convert.ToInt64(values[0]));
        }

        [Fact]
        public void E2_NegativeControl_OptionalPresent_UsesDecodedLength()
        {
            // 对照组：specified=1 → arrayLength=2（LE int32）→ 读 2 个元素。
            // 修复前后都必须绿（merged 里本就有非 null arrayLength）。
            CompiledCorpus corpus = CreateEngine(OptionalNullArrayCount);

            Dictionary<string, object?> result = corpus.Decode("OptArrRoot", Convert.FromHexString("800102000000FFEE"));

            Assert.Equal("VariantBoolean", result["_type"]);
            Assert.Equal(2L, Convert.ToInt64(result["arrayLength"]));
            List<object?> values = Assert.IsAssignableFrom<List<object?>>(result["value"]);
            Assert.Equal(2, values.Count);
            Assert.Equal(255L, Convert.ToInt64(values[0]));
            Assert.Equal(238L, Convert.ToInt64(values[1]));
        }
    }
}
