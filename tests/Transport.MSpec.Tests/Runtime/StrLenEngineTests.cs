using System.Reflection;
using Transport.MSpec.Ast;
using Transport.MSpec.Parser;
using Transport.MSpec.Runtime;
using Xunit;

namespace Transport.MSpec.Tests.Runtime
{
    /// <summary>
    /// engine capability: <c>STR_LEN(str)</c> expression function.
    /// Upstream reference: plc4x v1.0.0 spi/utils StaticHelper.java L103-112 —
    /// null → 0; PlcValue → getString().length(); else toString().length().
    /// Semantics locked here: character count (NOT UTF-8 byte count), per
    /// Java String.length().
    /// </summary>
    public class StrLenEngineTests
    {

        // 私有版 3 个变长字符串真实语料用例
        // (隐式 STR_LEN 编码 / 解码回填 vstring 宽度 / 往返一致)
        // 与语料级引擎装配 helper 已剔除 —— 开源仓不嵌该语料。
        // STR_LEN 求值语义(字符数/非字符串回退/+1 分隔符习惯)由保留的 7 个内联用例锁定。
        private static long EvalStrLen(string expression, Dictionary<string, object> vars)
        {
            Expression expr = new ExpressionStringParser().Parse(expression);
            MSpecExpressionEvaluator evaluator = new MSpecExpressionEvaluator(vars);
            return evaluator.EvaluateAsLong(expr);
        }

        [Fact]
        public void StrLen_NullLiteral_ReturnsZero()
        {
            Assert.Equal(0L, EvalStrLen("STR_LEN(null)", new Dictionary<string, object>()));
        }

        [Fact]
        public void StrLen_MissingVariable_ReturnsZero()
        {
            // Corpus shape: an optional string may be absent on
            // encode; upstream StaticHelper treats null as 0.
            Assert.Equal(0L, EvalStrLen("STR_LEN(comment)", new Dictionary<string, object> { ["comment"] = null! }));
        }

        [Fact]
        public void StrLen_EmptyString_ReturnsZero()
        {
            Assert.Equal(0L, EvalStrLen("STR_LEN(name)", new Dictionary<string, object> { ["name"] = "" }));
        }

        [Fact]
        public void StrLen_AsciiString_ReturnsCharCount()
        {
            Assert.Equal(5L, EvalStrLen("STR_LEN(name)", new Dictionary<string, object> { ["name"] = "Hello" }));
        }

        [Fact]
        public void StrLen_ChineseString_ReturnsCharCountNotByteCount()
        {
            // "中文测试" = 4 chars but 12 UTF-8 bytes; Java String.length() parity
            // counts chars (UTF-16 code units), not bytes.
            Assert.Equal(4L, EvalStrLen("STR_LEN(text)", new Dictionary<string, object> { ["text"] = "中文测试" }));
        }

        [Fact]
        public void StrLen_NonStringScalar_UsesToStringLength()
        {
            // Upstream parity: 12345.toString() = "12345" → 5.
            Assert.Equal(5L, EvalStrLen("STR_LEN(n)", new Dictionary<string, object> { ["n"] = 12345L }));
        }

        [Fact]
        public void StrLen_PlusOne_TerminatorSemantics()
        {
            // Counted-string wire idiom: 'STR_LEN(text) + 1' adds the NUL
            // terminator — the +1 is expression-side, the function counts chars only.
            Assert.Equal(6L, EvalStrLen("STR_LEN(text) + 1", new Dictionary<string, object> { ["text"] = "hello" }));
        }

    }
}
