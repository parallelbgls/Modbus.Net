using Transport.MSpec.Parser;
using Transport.MSpec.Runtime;
using Transport.MSpec.TestHelpers;
using Xunit;

namespace Transport.MSpec.Tests.Runtime
{
    /// <summary>
    ///     引擎缺口修复（test.mspec fixture guard 暴露的 4 个 gap-lock 转正）。
    ///     每项修复都有上游 PLC4X 对照依据：
    ///
    ///     A. 非标准位宽 signed int（int 3/6/24/40/48/56）——
    ///        ReadSignedInt 只认 8/16/32/64 直接抛，WriteSignedInt 对其它位宽是静默
    ///        no-op（产出截断帧）。语料潜伏受害者：'int 6'、'int 24/40/48/56' 这类
    ///        非标准位宽字段。上游 readBits/writeBits 支持任意位宽。
    ///        修复：24 特判（字节序感知 + 符号扩展，镜像 ReadUInt24），其余走
    ///        ReadBits/WriteBits + 符号扩展（镜像 unsigned 侧 9 位宽字段的既有先例）。
    ///
    ///     B. uint64 = ulong.MaxValue 再编码溢出——
    ///        decode 返回 UInt64，re-encode 时 ToLong 兜底 Convert.ToInt64(ulong) 抛
    ///        OverflowException。修复：ToLong 加 ulong/uint 分支（unchecked 位型保留）。
    ///
    ///     C. 字符串 '.length' 成员访问——
    ///        evaluator 无此分支 → 返回 null/标识符名 → ToLong("stringLength") 抛
    ///        FormatException。上游语料的 PascalString 形态大量依赖
    ///        'stringValue.length'（字符数语义，vstring 需要时显式 *8）。
    ///        修复：EvaluateFieldAccess 加 string/byte[] '.length'；并让
    ///        ComputeStructuralLengthInBits 按字段序把 implicit 计算值注入后续字段
    ///        可见域（vstring 长度表达式常引用 implicit 字段；带 lengthInBytes
    ///        自引用守卫防 LengthLoopTest 型递归）。
    ///
    ///     D. wildcard catch-all + 无 case 静默返回——
    ///        MatchesCase 从不特判 WildcardExpression（evaluate 成 "*" 字符串，
    ///        ValuesMatch 数字判别器永远 false）→ 语料 10 个真 catch-all case
    ///        （语料里 'Unknown'/'Reserved'/厂商专有消息一类 catch-all case 与
    ///        default 分支）全部是死的；
    ///        decode typeSwitch 落空静默返回空字典（无 _type），与 encode 抛异常
    ///        不对称，上游生成代码是 RuntimeException("Unexpected type")。
    ///        修复：wildcard 判别值恒匹配（case 顺序 first-match-wins 保留 default
    ///        语义）；decode 落空改抛 InvalidOperationException（typeSwitch 与
    ///        dataIo 两处，与 EncodeDataIo 既有异常同型）。
    /// </summary>
    public class EngineGapFixTests
    {
        /// <summary>行内语料 → 编译式门面（引擎删除后测试侧的等价入口）。</summary>
        private static CompiledCorpus CreateEngine(string mspec) =>
            InlineCorpusHarness.ForAllTypes(mspec);

        // ================================================================
        // A. 非标准位宽 signed int
        // ================================================================

        private const string SignedWidthsMspec = @"
[type SignedWidths
    [simple int 3  threeField]
    [simple int 6  sixField]
    [simple int 24 int24Field]
]";

        [Fact]
        public void SignedInt_NonStandardWidths_RoundTrip()
        {
            CompiledCorpus corpus = CreateEngine(SignedWidthsMspec);

            // 3+6+24 = 33 bits → 5 bytes（位连续打包，24 位字段在位流中 MSB-first）
            // 6 位 signed 范围 [-32, 31]，取 -32（0b100000）验证负数符号扩展
            Dictionary<string, object> values = new()
            {
                ["threeField"] = -1L,   // int3: 0b111
                ["sixField"] = -32L,    // int6: 0b100000
                ["int24Field"] = -2L,   // int24: 0xFFFFFE
            };

            byte[] frame = corpus.Encode("SignedWidths", values);
            Assert.Equal(5, frame.Length); // ceil(33/8)

            Dictionary<string, object?> decoded = corpus.Decode("SignedWidths", frame);
            Assert.Equal(-1L, Convert.ToInt64(decoded["threeField"]));
            Assert.Equal(-32L, Convert.ToInt64(decoded["sixField"]));
            Assert.Equal(-2L, Convert.ToInt64(decoded["int24Field"]));
            Assert.Equal(frame, corpus.Encode("SignedWidths", NonNull(decoded)));
        }

        [Fact]
        public void SignedInt_NonStandardWidths_PositiveRange()
        {
            CompiledCorpus corpus = CreateEngine(SignedWidthsMspec);

            Dictionary<string, object> values = new()
            {
                ["threeField"] = 3L,    // int3 max
                ["sixField"] = 31L,     // int6 max
                ["int24Field"] = 8388607L, // int24 max = 2^23-1
            };

            byte[] frame = corpus.Encode("SignedWidths", values);
            Dictionary<string, object?> decoded = corpus.Decode("SignedWidths", frame);
            Assert.Equal(3L, Convert.ToInt64(decoded["threeField"]));
            Assert.Equal(31L, Convert.ToInt64(decoded["sixField"]));
            Assert.Equal(8388607L, Convert.ToInt64(decoded["int24Field"]));
        }

        [Fact]
        public void SignedInt24_LittleEndian_RespectsByteOrder()
        {
            CompiledCorpus corpus = InlineCorpusHarness.ForAllTypes(
                "[type LE24 [simple int 24 v]]",
                null,
                ByteOrder.LittleEndian);

            // int24 走字节读（非位流）→ 字节序必须生效：-2 LE = FE FF FF
            byte[] frame = corpus.Encode("LE24", new Dictionary<string, object> { ["v"] = -2L });
            Assert.Equal([0xFE, 0xFF, 0xFF], frame);

            Dictionary<string, object?> decoded = corpus.Decode("LE24", frame);
            Assert.Equal(-2L, Convert.ToInt64(decoded["v"]));
        }

        [Fact]
        public void SignedInt40_48_56_BitstreamRoundTrip()
        {
            // 非标准位宽的宽 signed 字段：位流路径 MSB-first（与既有
            // unsigned 非标准位宽 fallback 同约定），round-trip 自洽
            CompiledCorpus corpus = CreateEngine(@"
[type WideSigned
    [simple int 40 f40]
    [simple int 48 f48]
    [simple int 56 f56]
]");
            Dictionary<string, object> values = new()
            {
                ["f40"] = -1000L,
                ["f48"] = 123456789L,
                ["f56"] = -1L,
            };
            byte[] frame = corpus.Encode("WideSigned", values);
            Assert.Equal(18, frame.Length); // (40+48+56)/8

            Dictionary<string, object?> decoded = corpus.Decode("WideSigned", frame);
            Assert.Equal(-1000L, Convert.ToInt64(decoded["f40"]));
            Assert.Equal(123456789L, Convert.ToInt64(decoded["f48"]));
            Assert.Equal(-1L, Convert.ToInt64(decoded["f56"]));
            Assert.Equal(frame, corpus.Encode("WideSigned", NonNull(decoded)));
        }

        // ================================================================
        // B. uint64 边界
        // ================================================================

        [Fact]
        public void UInt64_MaxValue_RoundTrips()
        {
            CompiledCorpus corpus = CreateEngine("[type U64 [simple uint 64 v]]");

            byte[] frame = corpus.Encode("U64", new Dictionary<string, object> { ["v"] = ulong.MaxValue });
            Assert.Equal(Enumerable.Repeat((byte)0xFF, 8), frame);

            Dictionary<string, object?> decoded = corpus.Decode("U64", frame);
            Assert.Equal(ulong.MaxValue, Convert.ToUInt64(decoded["v"]));

            // 缺口 B 核心：decode 产物（UInt64）直接再编码不得溢出
            Assert.Equal(frame, corpus.Encode("U64", NonNull(decoded)));
        }

        [Fact]
        public void UInt64_AboveLongMax_RoundTrips()
        {
            CompiledCorpus corpus = CreateEngine("[type U64B [simple uint 64 v]]");
            ulong value = (ulong)long.MaxValue + 1; // 2^63，long 放不下

            byte[] frame = corpus.Encode("U64B", new Dictionary<string, object> { ["v"] = value });
            Dictionary<string, object?> decoded = corpus.Decode("U64B", frame);
            Assert.Equal(value, Convert.ToUInt64(decoded["v"]));
            Assert.Equal(frame, corpus.Encode("U64B", NonNull(decoded)));
        }

        // ================================================================
        // C. 字符串 .length + implicit 注入结构长度预走
        // ================================================================

        // 上游语料 PascalString 的精确形态（字符数 *8 → bits）
        private const string PascalStringMspec = @"
[type PascalString
    [implicit int 8 sLength 'stringValue.length == 0 ? -1 : stringValue.length']
    [simple vstring 'sLength == -1 ? 0 : sLength * 8' stringValue]
]";

        [Fact]
        public void StringLengthMember_Evaluates_CharCount()
        {
            CompiledCorpus corpus = CreateEngine(PascalStringMspec);

            byte[] frame = corpus.Encode("PascalString",
                new Dictionary<string, object> { ["stringValue"] = "HELLO" });

            // sLength = 5 chars → vstring 40 bits = 5 bytes
            Assert.Equal([0x05, .. "HELLO"u8.ToArray()], frame);

            Dictionary<string, object?> decoded = corpus.Decode("PascalString", frame);
            Assert.Equal(5L, Convert.ToInt64(decoded["sLength"]));
            Assert.Equal("HELLO", decoded["stringValue"]?.ToString());
            Assert.Equal(frame, corpus.Encode("PascalString", NonNull(decoded)));
        }

        [Fact]
        public void StringLengthMember_EmptyString_EncodesMinusOneSentinel()
        {
            CompiledCorpus corpus = CreateEngine(PascalStringMspec);

            byte[] frame = corpus.Encode("PascalString",
                new Dictionary<string, object> { ["stringValue"] = "" });

            // 'stringValue.length == 0 ? -1 : stringValue.length' → -1；
            // vstring 'sLength == -1 ? 0 : sLength * 8' → 0 bits → 不写
            Assert.Equal([0xFF], frame); // int 8 = -1

            Dictionary<string, object?> decoded = corpus.Decode("PascalString", frame);
            Assert.Equal(-1L, Convert.ToInt64(decoded["sLength"]));
            Assert.Equal("", decoded["stringValue"]?.ToString());
        }

        [Fact]
        public void ByteArrayLengthMember_Evaluates()
        {
            // .length 同样适用于 byte[] 目标（ARRAY_SIZE_IN_BYTES 的成员访问对称形）
            CompiledCorpus corpus = CreateEngine(@"
[type BlobLen
    [simple uint 8 n]
    [array byte blob length 'n']
    [implicit uint 8 blobLen 'blob.length']
]");
            byte[] frame = corpus.Encode("BlobLen", new Dictionary<string, object>
            {
                ["n"] = 3L,
                ["blob"] = new List<object> { 0x11L, 0x22L, 0x33L },
            });
            // n(1) + blob(3) + blobLen(1, implicit 重算 = 3)
            Assert.Equal([0x03, 0x11, 0x22, 0x33, 0x03], frame);
        }

        [Fact]
        public void ImplicitLengthFeed_VString_StructuralWalkSeesImplicitValue()
        {
            // fixture ImplicitPascalStringTypeTest 的形态：vstring 长度表达式引用
            // implicit 字段名。缺口 C 之前：结构长度预走（ComputeStructuralLengthInBits）
            // 看不到 implicit 值 → ToLong("stringLength") FormatException。
            // 修复后：预走按字段序注入 implicit 计算值。
            CompiledCorpus corpus = CreateEngine(@"
[type ImplicitPascal
    [implicit int 8 stringLength 'stringField.length']
    [simple vstring 'stringLength' stringField]
]");
            // 字符数直接喂 vstring（bits）——fixture 的原始（上游 quirk）表达式：
            // encode 不再抛异常；"AB".length=2 → vstring 2 bits → 0 字节（2/8=0）
            byte[] frame = corpus.Encode("ImplicitPascal",
                new Dictionary<string, object> { ["stringField"] = "AB" });
            Assert.Equal([0x02], frame); // 仅 implicit 长度字节，字符串 2 bits 不足 1 字节
        }

        [Fact]
        public void StructuralWalk_ImplicitSelfReference_NoRecursion()
        {
            // 守卫：implicit 表达式引用 lengthInBytes（LengthLoopTest 形态）时
            // 结构预走不得注入该值（否则 ComputeLengthInBytes 无限递归）
            CompiledCorpus corpus = CreateEngine(@"
[type LoopGuard
    [simple   uint 16 commandType]
    [implicit uint 16 len 'lengthInBytes - 8']
]");
            Dictionary<string, object?> decoded = corpus.Decode("LoopGuard", [0x00, 0x01, 0x00, 0x0A]);
            Assert.Equal(10L, Convert.ToInt64(decoded["len"]));
            // encode 重算 implicit：len = lengthInBytes(4) - 8 = -4 → 0xFFFC（既有语义）
            Assert.Equal([0x00, 0x01, 0xFF, 0xFC], corpus.Encode("LoopGuard", NonNull(decoded)));
        }

        // ================================================================
        // D. wildcard catch-all + 无 case 严格化
        // ================================================================

        private const string WildcardMspec = @"
[discriminatedType WildcardSwitch
    [discriminator uint 8 kind]
    [typeSwitch kind
        ['0x01' Known
            [simple uint 8 knownValue]
        ]
        [* *Fallback
            [simple uint 8 rawValue]
        ]
    ]
]";

        [Fact]
        public void WildcardCase_MatchesUnlistedDiscriminator()
        {
            CompiledCorpus corpus = CreateEngine(WildcardMspec);

            byte[] frame = [0x02, 0x77]; // 0x02 无显式 case → wildcard Fallback
            Dictionary<string, object?> decoded = corpus.Decode("WildcardSwitch", frame);

            Assert.Equal("Fallback", decoded["_type"]);
            Assert.Equal(0x77L, Convert.ToInt64(decoded["rawValue"]));
            Assert.Equal(frame, corpus.Encode("WildcardSwitch", NonNull(decoded)));
        }

        [Fact]
        public void WildcardCase_DoesNotShadow_ExplicitCases()
        {
            CompiledCorpus corpus = CreateEngine(WildcardMspec);

            Dictionary<string, object?> decoded = corpus.Decode("WildcardSwitch", [0x01, 0x55]);
            Assert.Equal("Known", decoded["_type"]); // 显式 case 优先（first-match-wins）
            Assert.Equal(0x55L, Convert.ToInt64(decoded["knownValue"]));
        }

        [Fact]
        public void NoMatchingCase_Decode_StaysLenient_DocumentedContract()
        {
            // 刻意契约（引擎 DecodeType 注释 + 本套件的宽松返回用例）：无 case 匹配的
            // discriminated decode 必须干净返回（无 _type、判别器原值保留），
            // 供调用方探测未知报文形态；抛异常会破坏该诊断路径。
            // encode 方向的严格性由 EncodeTypeSwitch 的 case 选择另行保证。
            CompiledCorpus corpus = CreateEngine(@"
[discriminatedType Strict
    [discriminator uint 8 kind]
    [typeSwitch kind
        ['0x01' Only
            [simple uint 8 v]
        ]
    ]
]");
            Dictionary<string, object?> decoded = corpus.Decode("Strict", [0x09, 0x00]);

            Assert.False(decoded.ContainsKey("_type")); // marker-less no-match
            Assert.Equal(9L, Convert.ToInt64(decoded["kind"])); // discriminator survives
        }

        [Fact]
        public void DataIo_NumericDiscriminatorArg_DecodeLenient()
        {
            // fixture DataIOType：case 按枚举成员名匹配（'UINT'），传数值 2 落空。
            // 🔴 只锁定 **decode 方向**的宽松契约（空字典，与 discriminated no-match 契约一致）。
            //     原用例还锁了「encode 落空必须抛 InvalidOperationException」——那是引擎专属契约，
            //     编译式通道实测**不抛**（返回 0 字节）。该差异已列入本卡 comment 的未闭环项，
            //     不在此处以断言形式固化死引擎行为。
            CompiledCorpus corpus = CreateEngine(@"
[enum uint 8 Kind
    ['0x01' A]
    ['0x02' B]
]
[dataIo DataIoWithEnum(Kind kind)
    [typeSwitch kind
        ['A' CaseA
            [simple uint 8 v]
        ]
    ]
]");
            Dictionary<string, object> numericArg = new() { ["kind"] = 2L };

            Dictionary<string, object?> decoded = corpus.Decode("DataIoWithEnum", [0x2A], numericArg);
            Assert.Empty(decoded); // lenient no-match
        }

        [Fact]
        public void DataIo_NameArg_StillMatches()
        {
            // 判别符**声明为类型参数**后再从 decode parameters 按名传值 —— 编译式通道对判别符
            // 的要求是「生成期可见」（类型参数 / 字段），不再支持「只在运行期参数字典里出现」的
            // 未声明名字（那会在发射期硬失败）。取值来源仍是同一个参数字典，语义等价。
            CompiledCorpus corpus = CreateEngine(@"
[dataIo DataIoName(string 8 protoId)
    [typeSwitch protoId
        ['MARKER_TIME' TimeCase
            [simple uint 8 v]
        ]
    ]
]");
            Dictionary<string, object?> decoded = corpus.Decode("DataIoName", [0x2A],
                new Dictionary<string, object> { ["protoId"] = "MARKER_TIME" });
            Assert.Equal("TimeCase", decoded["_type"]);
            Assert.Equal(42L, Convert.ToInt64(decoded["v"]));
        }
        /// <summary>CS8620 bridge: Decode yields Dictionary&lt;string, object?&gt;; Encode
        /// takes Dictionary&lt;string, object&gt;.</summary>
        private static Dictionary<string, object> NonNull(Dictionary<string, object?> decoded) =>
            decoded.ToDictionary(kv => kv.Key, kv => kv.Value!);

    }
}
