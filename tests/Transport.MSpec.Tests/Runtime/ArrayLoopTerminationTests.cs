using Transport.MSpec;
using Transport.MSpec.Parser;
using Transport.MSpec.Runtime;
using Transport.MSpec.TestHelpers;

namespace Transport.MSpec.Tests.Runtime
{
    /// <summary>
    ///     The two array-loop gaps, locked at engine level. Both were exposed by corpora
    ///     that no longer ship here, so the locks below are synthetic:
    ///
    ///  1. plain <c>[array … terminated]</c> had NO branch in
    ///     <c>DecodeArrayField</c>: the loop expression was coerced through
    ///     <c>EvaluateAsLong</c>, which for a <c>STATIC_CALL</c> yields 0, and the
    ///     resulting count matched neither the count nor the length branch — so the
    ///     array decoded to a SILENT EMPTY list and every following field read from a
    ///     desynchronized offset (probe: decoding two frames of the audited array
    ///     returned <c>count = 0</c> with no error). Fix = the handler-driven
    ///     loop of <c>DecodeManualArrayField</c>, aligned with upstream
    ///     <c>FieldReaderArray.readArrayFieldTerminated</c>
    ///     (<c>while (!termination.get()) result.add(read.get())</c> — termination is
    ///     checked BEFORE each element, so a closing tag is never consumed as data).
    ///
    ///  2. <c>manualArray</c> accepted only <c>terminated</c>; <c>count</c> and
    ///     <c>length</c> threw <c>NotSupportedException</c> ("Only the 'terminated'
    ///     loop type exists upstream") although the grammar
    ///     (<c>MSpec.g4</c> ARRAY_LOOP_TYPE = count | length | terminated) accepts all
    ///     three and plain arrays already implement count — a cross-layer
    ///     inconsistency. Fix = count/length loops mirroring the plain-array bounds
    ///     (declared element count / byte budget, and negative count = the wire's
    ///     NULL-array marker) on the manualArray element contract.
    ///
    /// No-handler semantic (measured adjudication; matching
    /// manualArray's existing behaviour is the first preference): FAIL-FAST
    /// <c>NotSupportedException</c>. Rationale: (a) the singular <c>[manual]</c>
    /// field already fail-fasts for exactly this reason and the reason is documented
    /// there — "the engine surfaces the gap explicitly instead of silently skipping
    /// the field (which left the buffer position desynchronized for all following
    /// fields)" — the identical failure mode; (b) silent empty IS the data-loss
    ///     bug this test exists to remove, so preserving it for the handler-less case
    ///     would leave the audited reachable face (the terminated-array sites whose
    ///     codecs register no handler) lossy after the fix; (c) production runtime
    ///     behaviour is unchanged either way because no shipped consumer reads through
    ///     the engine's terminated arrays (some hand-build their frames, others only
    ///     encode — exposure analysis).
    /// manualArray-terminated therefore moves from silent-empty to the same fail-fast:
    /// uniform across both array kinds. No in-repo manualArray consumer registers a
    /// terminated handler any more, so no existing test asserted the old
    /// silent-empty path (verified before writing these).
    ///
    /// Real-corpus coverage lived with the families whose corpora were pruned with the
    /// non-Modbus plane (a root-member array, plus 34 closing-tag-terminated tag
    /// lists). Synthetic probes cover the loop kinds that no shipped corpus file
    /// declares yet (manualArray count/length) and the desync class itself
    /// (a field AFTER the array).
    /// </summary>
    public class ArrayLoopTerminationTests
    {

        // 真实语料用例（terminated 数组的两族消费者及其 helper：引擎装配、终止符
        // handler、枚举表与 STATIC_CALL handler、构造帧的辅助类型）已随非 Modbus 语料
        // 剔除 —— 开源仓只嵌 modbus.mspec。
        // 终止符数组语义由保留的 8 个合成用例锁定: PlainTerminatedArray 系(停在分隔符前、
        // 无 handler 快速失败) + ManualArray 系(count/length/terminated/负数/非数字)。
        // -----------------------------------------------------------------
        // synthetic plain array + a field AFTER it: locks the actual
        // desynchronization class, which no shipped corpus site exposes (the audited
        // array was its owner type's only field).
        // -----------------------------------------------------------------

        // A peek-only terminator is a MARKER, not data: the upstream terminated loop
        // leaves it on the buffer, and the field after the array reads it (the corpus
        // spelled exactly that: a terminator-predicate array followed by a closing-tag
        // field). Declaring both followers here
        // locks the whole desynchronization class at byte granularity.
        private const string PlainTerminatedArrayWithTrailerMspec = """
            [type PA_TerminatedWithTrailer
                [array   uint 8 bytes terminated 'STATIC_CALL("isTerminator", readBuffer)']
                [simple  uint 8 marker]
                [simple  uint 8 trailer]
            ]
            """;

        /// <summary>
        /// Peek-only terminator (no consumption) — the upstream
        /// closing-tag shape: the terminating byte is
        /// left on the buffer for the following field.
        /// </summary>
        private static Func<string, object?[], object?> PeekTerminatorHandler()
        {
            return (name, args) => name switch
            {
                "isTerminator" => ((ParseContext)args[0]!).Remaining > 0
                                 && ((ParseContext)args[0]!).Buffer.Span[((ParseContext)args[0]!).Position] == 0xFF,
                _ => throw new NotSupportedException($"STATIC_CALL '{name}' not supported")
            };
        }

        [Fact]
        public void A1a_PlainTerminatedArray_StopsBeforeTerminator_NextFieldStaysSynchronized()
        {
            CompiledCorpus corpus = InlineCorpusHarness.ForAllTypes(PlainTerminatedArrayWithTrailerMspec, PeekTerminatorHandler());

            Dictionary<string, object?> result = corpus.Decode("PA_TerminatedWithTrailer", [0x0A, 0x0B, 0xFF, 0x2C]);

            // RED before the fix: bytes was EMPTY, marker read 0x0A and trailer read
            // 0x0B — the array consumed nothing at all and everything after it read
            // from a wrong offset.
            System.Collections.IList bytes = Assert.IsAssignableFrom<System.Collections.IList>(result["bytes"]);
            Assert.Equal([10L, 11L], ToLongs(bytes));
            Assert.Equal(0xFFL, Convert.ToInt64(result["marker"]));   // the peeked terminator, still unconsumed by the loop
            Assert.Equal(0x2CL, Convert.ToInt64(result["trailer"]));  // read in sync after it
        }

        [Fact]
        public void A1a_PlainTerminatedArray_NoHandler_FailsFast()
        {
            CompiledCorpus corpus = InlineCorpusHarness.ForAllTypes(PlainTerminatedArrayWithTrailerMspec, null);

            NotSupportedException ex = Assert.Throws<NotSupportedException>(
                () => corpus.Decode("PA_TerminatedWithTrailer", [0x0A, 0x0B, 0xFF, 0x2C]));
            Assert.Contains("bytes", ex.Message);
        }

        /// <summary>Element values normalised to <c>long</c> (uint 8 decodes to a boxed byte).</summary>
        private static long[] ToLongs(System.Collections.IList items)
        {
            return items.Cast<object>().Select(Convert.ToInt64).ToArray();
        }

        // -----------------------------------------------------------------
        // manualArray count/length parity with plain arrays.
        // No shipped corpus file declares these yet (the manualArray sites that were
        // terminated were pruned with the non-Modbus corpus) and the
        // grammar already accepts all three loop types, so the loop kinds are
        // locked with uniquely-named synthetic specs (engine-cache key trap:
        // each variant needs its own type name).
        // -----------------------------------------------------------------

        private const string ManualArrayCountMspec = """
            [type MA_CountProbe
                [manualArray uint 8 bytes count '2' 'STATIC_CALL("readOneByte", readBuffer)' 'STATIC_CALL("writeOneByte", writeBuffer, _value)' 'COUNT(bytes)']
            ]
            """;

        private const string ManualArrayNegativeCountMspec = """
            [type MA_NegativeCountProbe
                [implicit int 32 noOfBytes '-1']
                [manualArray uint 8 bytes count 'noOfBytes' 'STATIC_CALL("readOneByte", readBuffer)' 'STATIC_CALL("writeOneByte", writeBuffer, _value)' 'COUNT(bytes)']
            ]
            """;

        private const string ManualArrayLengthMspec = """
            [type MA_LengthProbe
                [manualArray uint 8 bytes length '4' 'STATIC_CALL("readOneByte", readBuffer)' 'STATIC_CALL("writeOneByte", writeBuffer, _value)' 'COUNT(bytes)']
            ]
            """;

        private const string ManualArrayTerminatedMspec = """
            [type MA_TerminatedProbe
                [manualArray uint 8 bytes terminated 'STATIC_CALL("isTerminator", readBuffer)' 'STATIC_CALL("readOneByte", readBuffer)' 'STATIC_CALL("writeOneByte", writeBuffer, _value)' 'COUNT(bytes)']
            ]
            """;

        private const string ManualArrayNonNumericCountMspec = """
            [type MA_NonNumericCountProbe
                [manualArray uint 8 bytes count 'banana' 'STATIC_CALL("readOneByte", readBuffer)' 'STATIC_CALL("writeOneByte", writeBuffer, _value)' 'COUNT(bytes)']
            ]
            """;

        private static Func<string, object?[], object?> OneByteHandler()
        {
            return (name, args) => name switch
            {
                "readOneByte" => (long)((ParseContext)args[0]!).ReadByte(),
                "writeOneByte" => WriteOneByte(args),
                "isTerminator" => ((ParseContext)args[0]!).Remaining > 0
                                 && ((ParseContext)args[0]!).Buffer.Span[((ParseContext)args[0]!).Position] == 0xFF,
                _ => throw new NotSupportedException($"STATIC_CALL '{name}' not supported")
            };

            static object? WriteOneByte(object?[] args)
            {
                ((SerializeContext)args[0]!).WriteByte(Convert.ToByte(args[1]));
                return null;
            }
        }

        /// <summary>行内语料 + STATIC_CALL 处理器 → 编译式门面（引擎删除后测试侧的等价入口）。</summary>
        private static CompiledCorpus SyntheticEngine(string mspec, Func<string, object?[], object?>? handler) =>
            InlineCorpusHarness.ForAllTypes(mspec, handler);

        [Fact]
        public void Q3_ManualArray_CountLoop_DecodesTheDeclaredElementCount()
        {
            // RED before the fix: NotSupportedException("manualArray loop type
            // 'count' is not supported (only 'terminated')") even though the grammar
            // accepts it and plain arrays implement it.
            CompiledCorpus corpus = SyntheticEngine(ManualArrayCountMspec, OneByteHandler());

            Dictionary<string, object?> result = corpus.Decode("MA_CountProbe", [0x0A, 0x0B, 0x0C]);

            System.Collections.IList bytes = Assert.IsAssignableFrom<System.Collections.IList>(result["bytes"]);
            Assert.Equal(2, bytes.Count);
            Assert.Equal(10L, bytes[0]);
            Assert.Equal(11L, bytes[1]);
        }

        [Fact]
        public void Q3_ManualArray_NegativeCount_IsTheWireNullArrayMarkerLikePlainArrays()
        {
            // Plain-array parity: a negative declared count is the wire's
            // NULL-array marker → null value, NOT an empty list.
            CompiledCorpus corpus = SyntheticEngine(ManualArrayNegativeCountMspec, OneByteHandler());

            Dictionary<string, object?> result = corpus.Decode("MA_NegativeCountProbe", [0xFF, 0xFF, 0xFF, 0xFF]);

            Assert.Null(result["bytes"]);
        }

        [Fact]
        public void Q3_ManualArray_LengthLoop_DecodesUntilTheByteBudget()
        {
            CompiledCorpus corpus = SyntheticEngine(ManualArrayLengthMspec, OneByteHandler());

            Dictionary<string, object?> result = corpus.Decode("MA_LengthProbe", [0x01, 0x02, 0x03, 0x04, 0x05]);

            System.Collections.IList bytes = Assert.IsAssignableFrom<System.Collections.IList>(result["bytes"]);
            Assert.Equal(4, bytes.Count);
            Assert.Equal(1L, bytes[0]);
            Assert.Equal(4L, bytes[3]);
        }

        [Fact]
        public void Q3_ManualArray_Terminated_KeepsItsExistingLoopBehaviour()
        {
            // Regression lock: the terminated manualArray loop the pruned corpus consumers
            // depended on must not change while count/length are added beside
            // it — elements up to the peeked terminator, terminator left unconsumed.
            CompiledCorpus corpus = SyntheticEngine(ManualArrayTerminatedMspec, OneByteHandler());

            Dictionary<string, object?> result = corpus.Decode("MA_TerminatedProbe", [0x11, 0x22, 0xFF]);

            Assert.Equal(new List<object> { 0x11L, 0x22L }, Assert.IsAssignableFrom<List<object>>(result["bytes"]));
        }

        [Fact]
        public void Q3_ManualArray_Terminated_NoHandler_FailsFastUniformlyWithPlainArrays()
        {
            // The one deliberate behaviour change on the manual side: silent-empty
            // (current) → fail-fast, so both array kinds share one no-handler rule.
            CompiledCorpus corpus = SyntheticEngine(ManualArrayTerminatedMspec, null);

            NotSupportedException ex = Assert.Throws<NotSupportedException>(
                () => corpus.Decode("MA_TerminatedProbe", [0x11, 0x22, 0xFF]));
            Assert.Contains("bytes", ex.Message);
        }

        [Fact]
        public void Q3_ManualArray_NonNumericCountExpression_FailsLoudly()
        {
            // A count loop whose expression is not numeric must not silently decode
            // zero elements.
            CompiledCorpus corpus = SyntheticEngine(ManualArrayNonNumericCountMspec, OneByteHandler());

            Assert.ThrowsAny<Exception>(() => corpus.Decode("MA_NonNumericCountProbe", [0x01]));
        }
    }
}
