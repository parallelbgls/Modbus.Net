using System.Collections;
using Transport.MSpec.Parser;
using Transport.MSpec.Runtime;
using Transport.MSpec.TestHelpers;

namespace Transport.MSpec.Tests.Runtime
{
    /// <summary>
    ///     引擎字段级 <c>[validation ... shouldFail=false]</c> 在 [optional] 子树内的
    ///     ParseAssert 复位语义（通用引擎级锁定，本类即完整覆盖）。
    ///
    ///     上游铁证（当轮实测，release v1.0.0）：
    ///     <list type="bullet">
    ///         <item>plc4go spi/codegen/fields/FieldReaderOptional.go L44-71：
    ///             optional 解析遇 ParseAssertError（L56-59）→ SetPos 复位 + return nil；
    ///             EOF（L60-63）→ 复位 + nil；其他错误（L64-65）传播。</item>
    ///         <item>plc4go complex-type-template.go.ftlh L1349-1354：validation 编译为
    ///             if(!expr) return ParseAssertError（shouldFail=false）/ ParseValidationError
    ///             （缺省）；optional reader 只 catch 前者。</item>
    ///         <item>plc4j spi/fields/.../FieldReaderOptional.java L92-96：
    ///             catch ParseAssertException → setPositionInBits 复位 + return null。</item>
    ///         <item>plc4go 生成器的 character 校验：不在 0x67..0x7A → ParseAssertError。</item>
    ///     </list>
    ///
    ///     生成代码实现（optional / validation 字段分支）：
    ///     ① validation 仅在 optional 子树内求值（OptionalValidationDepth&gt;0）——非
    ///     optional 路径语义零变化；② 仅 shouldFail=false 参与求值——缺省 shouldFail 的
    ///     validation 保持修复前「不求值」行为（221 条语料普查，波及面收窄）；③ 失败 →
    ///     MSpecParseAssertException → optional 复位 + null；④ 🔴 既有「仅 underrun 复位、
    ///     其他错误传播」契约不放宽——const mismatch 等真错误在 optional 子树内仍传播。
    /// </summary>
    public class OptionalValidationEngineTests
    {
        /// <summary>行内语料 → 编译式门面（引擎删除后测试侧的等价入口）。</summary>
        private static CompiledCorpus CreateEngine(string mspec) =>
            InlineCorpusHarness.ForAllTypes(mspec);

        /// <summary>Alpha 同构内联 mspec（与上游 character 集校验形态逐字同构）。</summary>
        private const string AlphaLikeMspec = """
            [type AlphaLike
                [simple byte character]
                [validation '(character >= 0x67) && (character <= 0x7A)' "character not in alpha space" shouldFail=false]
            ]

            [type Holder
                [optional AlphaLike alpha]
                [simple uint 8 tail]
            ]
            """;

        [Fact]
        public void Optional_ValidationFails_ResetsAndYieldsNull()
        {
            // 0x0D 不在 0x67..0x7A → validation 失败 → ParseAssert → 复位 → alpha=null，
            // 0x0D 留给 tail（引擎级同构）。
            CompiledCorpus corpus = CreateEngine(AlphaLikeMspec);
            Dictionary<string, object?> result = corpus.Decode("Holder", [0x0D]);

            Assert.Null(result["alpha"]);
            Assert.Equal(0x0DL, Convert.ToInt64(result["tail"]!));
        }

        [Fact]
        public void Optional_ValidationPasses_KeepsValue()
        {
            // 0x67 ('g') 在 alpha 空间 → validation 通过 → alpha 保留（G1 防回归同构）。
            CompiledCorpus corpus = CreateEngine(AlphaLikeMspec);
            Dictionary<string, object?> result = corpus.Decode("Holder", [0x67, 0x0D]);

            IDictionary alpha = Assert.IsAssignableFrom<System.Collections.IDictionary>(result["alpha"]!);
            Assert.Equal(0x67L, Convert.ToInt64(alpha["character"]!));
            Assert.Equal(0x0DL, Convert.ToInt64(result["tail"]!));
        }

        [Fact]
        public void NonOptional_ValidationNotEvaluated_NoBehaviorChange()
        {
            // 🔴 非 optional 路径：validation 不求值（引擎修复前行为，全协议热路径防回归）。
            // 0x0D 不满足 validation 但 simple 字段照常解出——不得抛 MSpecParseAssertException。
            const string mspec = """
                [type T
                    [simple byte character]
                    [validation '(character >= 0x67) && (character <= 0x7A)' "character not in alpha space" shouldFail=false]
                ]
                """;
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> result = corpus.Decode("T", [0x0D]);
            Assert.Equal(0x0DL, Convert.ToInt64(result["character"]!));
        }

        [Fact]
        public void Optional_ShouldFailAbsent_ValidationNotEvaluated()
        {
            // 🔴 缺省 shouldFail（=true 语义，上游生成器编译为 ParseValidationError，
            // optional reader 不 catch）：引擎不求值——与修复前一致。语料 221 条缺省
            // validation（'1==2' 占位等）不得因本修复转复位。
            const string mspec = """
                [type Inner
                    [simple uint 8 v]
                    [validation 'v == 0x42' "must be 0x42"]
                ]

                [type T
                    [optional Inner inner]
                    [simple uint 8 tail]
                ]
                """;
            CompiledCorpus corpus = CreateEngine(mspec);
            // 0x01 不满足 'v == 0x42'，但缺省 shouldFail 的 validation 不求值 →
            // inner 照常解出（不得复位为 null）。
            Dictionary<string, object?> result = corpus.Decode("T", [0x01, 0x0D]);
            IDictionary inner = Assert.IsAssignableFrom<System.Collections.IDictionary>(result["inner"]!);
            Assert.Equal(0x01L, Convert.ToInt64(inner["v"]!));
            Assert.Equal(0x0DL, Convert.ToInt64(result["tail"]!));
        }

        [Fact]
        public void Optional_OtherErrors_StillPropagate()
        {
            // 🔴 L964-969 既有契约不放宽：optional 子树内的**非 underrun、非 ParseAssert**
            // 错误（const mismatch）仍传播——「任意错误都复位」会重引入 Stage 2+.1e
            // 修掉的静默 null 病。
            const string mspec = """
                [type Inner
                    [const uint 8 marker 0x42]
                    [simple uint 8 v]
                ]

                [type T
                    [optional Inner inner]
                ]
                """;
            CompiledCorpus corpus = CreateEngine(mspec);
            // 0x99 != 0x42 → const mismatch → InvalidOperationException 传播（非复位）。
            Assert.Throws<InvalidOperationException>(() => corpus.Decode("T", [0x99, 0x01]));
        }

        [Fact]
        public void Optional_Underrun_StillResetsAndYieldsNull()
        {
            // 既有第②类（EOF/underrun → 复位 + null）不被本修复破坏。
            const string mspec = """
                [type Inner
                    [simple uint 8 a]
                    [simple uint 8 b]
                ]

                [type T
                    [optional Inner inner]
                    [simple uint 8 tail]
                ]
                """;
            CompiledCorpus corpus = CreateEngine(mspec);
            // 只有 1 字节：inner 读到 a 后 b underrun → 复位 → inner=null → tail=0x05。
            Dictionary<string, object?> result = corpus.Decode("T", [0x05]);
            Assert.Null(result["inner"]);
            Assert.Equal(0x05L, Convert.ToInt64(result["tail"]!));
        }
    }
}
