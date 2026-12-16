using Transport.MSpec.Parser;
using Transport.MSpec.Runtime;
using Transport.MSpec.TestHelpers;

namespace Transport.MSpec.Tests.Runtime
{
    /// <summary>
    /// Engine support for singular [manual] fields (ManualField) — the decode/encode
    /// branches the runtime previously lacked (only the ComputeLengthInBits length
    /// branch existed; decode/encode silently skipped manual fields). Mirrors the
    /// Mirrors the manualArray injection contract: the live ParseContext is injected as
    /// `readBuffer` during decode; the live SerializeContext as `writeBuffer` plus
    /// the field value as `_value` during encode. Semantics modeled on the in-repo
    /// upstream test.mspec FieldTypeTest manualField
    /// (readAManualField/writeAManualField) shape.
    /// </summary>
    public class ManualFieldEngineTests
    {
        // A type whose middle field is manual: a handler reads/writes one raw byte.
        // Field order matters — the manual field sits between two simple fields so
        // the test also proves the buffer position stays synchronized across it.
        private const string ManualMspec = """
            [type T
                [simple uint 8 before]
                [manual uint 8 manualField 'STATIC_CALL("readOneByte", readBuffer)' 'STATIC_CALL("writeOneByte", writeBuffer, manualField)' '8']
                [simple uint 8 after]
            ]
            """;

        /// <summary>Handler mirroring the contract: readBuffer=ParseContext, writeBuffer=SerializeContext.</summary>
        private static Func<string, object?[], object?> OneByteHandler()
        {
            return (name, args) => name switch
            {
                "readOneByte" => ReadOneByte(args),
                "writeOneByte" => WriteOneByte(args),
                _ => throw new NotSupportedException($"STATIC_CALL '{name}' not supported")
            };
        }

        private static object? ReadOneByte(object?[] args)
        {
            ParseContext context = (ParseContext)args[0]!;
            return (long)context.ReadByte();
        }

        private static object? WriteOneByte(object?[] args)
        {
            SerializeContext context = (SerializeContext)args[0]!;
            context.WriteByte(Convert.ToByte(args[1]));
            return null;
        }

        /// <summary>行内语料 + STATIC_CALL 处理器 → 编译式门面（引擎删除后测试侧的等价入口）。</summary>
        private static CompiledCorpus CreateEngine(string mspec, Func<string, object?[], object?>? handler) =>
            InlineCorpusHarness.ForAllTypes(mspec, handler);

        [Fact]
        public void Decode_WithHandler_ReadsManualFieldAndKeepsBufferInSync()
        {
            CompiledCorpus corpus = CreateEngine(ManualMspec, OneByteHandler());

            Dictionary<string, object?> result = corpus.Decode("T", [0x11, 0x22, 0x33]);

            Assert.Equal(0x11L, Convert.ToInt64(result["before"]));
            Assert.Equal(0x22L, Convert.ToInt64(result["manualField"]));
            Assert.Equal(0x33L, Convert.ToInt64(result["after"]));
        }

        [Fact]
        public void Encode_WithHandler_WritesManualFieldAndKeepsLayoutInSync()
        {
            CompiledCorpus corpus = CreateEngine(ManualMspec, OneByteHandler());

            byte[] encoded = corpus.Encode("T", new Dictionary<string, object>
            {
                ["before"] = 0x11L,
                ["manualField"] = 0x22L,
                ["after"] = 0x33L
            });

            Assert.Equal(new byte[] { 0x11, 0x22, 0x33 }, encoded);
        }

        [Fact]
        public void RoundTrip_WithHandler_IsByteIdentical()
        {
            CompiledCorpus corpus = CreateEngine(ManualMspec, OneByteHandler());
            byte[] frame = [0xAA, 0xBB, 0xCC];

            Dictionary<string, object?> decoded = corpus.Decode("T", frame);
            byte[] encoded = corpus.Encode("T", decoded.ToDictionary(k => k.Key, k => k.Value!));

            Assert.Equal(frame, encoded);
        }

        [Fact]
        public void Decode_ManualFieldValueVisibleToLaterExpressions()
        {
            // manual field feeds a trailing virtual expression — proves the value
            // enters the variable context like every other field kind.
            string mspec = """
                [type T
                    [manual uint 8 manualField 'STATIC_CALL("readOneByte", readBuffer)' 'STATIC_CALL("writeOneByte", writeBuffer, manualField)' '8']
                    [virtual uint 8 doubled 'manualField * 2']
                ]
                """;
            CompiledCorpus corpus = CreateEngine(mspec, OneByteHandler());

            Dictionary<string, object?> result = corpus.Decode("T", [0x21]);

            Assert.Equal(0x21L, Convert.ToInt64(result["manualField"]));
            Assert.Equal(0x42L, Convert.ToInt64(result["doubled"]));
        }

        [Fact]
        public void Decode_WithoutHandler_ThrowsNotSupported()
        {
            // Previously decode silently skipped the manual field (and desynchronized
            // the buffer for all following fields). The engine now surfaces the gap.
            CompiledCorpus corpus = CreateEngine(ManualMspec, null);

            NotSupportedException ex = Assert.Throws<NotSupportedException>(() => corpus.Decode("T", [0x11, 0x22, 0x33]));
            Assert.Contains("manualField", ex.Message);
        }

        [Fact]
        public void Encode_WithoutHandler_ThrowsNotSupported()
        {
            CompiledCorpus corpus = CreateEngine(ManualMspec, null);

            NotSupportedException ex = Assert.Throws<NotSupportedException>(() => corpus.Encode("T", new Dictionary<string, object>
            {
                ["before"] = 0x11L,
                ["manualField"] = 0x22L,
                ["after"] = 0x33L
            }));
            Assert.Contains("manualField", ex.Message);
        }

        [Fact]
        public void LengthComputation_ManualFieldAlreadySupported()
        {
            // The pre-existing length branch (ComputeLengthInBits) reports the length
            // expression; lock it alongside the new decode/encode branches.
            CompiledCorpus corpus = CreateEngine(ManualMspec, OneByteHandler());

            int length = corpus.ComputeLengthInBytes("T", new Dictionary<string, object>
            {
                ["before"] = 0x11L,
                ["manualField"] = 0x22L,
                ["after"] = 0x33L
            });

            Assert.Equal(3, length);
        }
    }
}
