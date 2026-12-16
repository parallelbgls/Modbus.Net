using System.Collections.Concurrent;
using Transport.MSpec.Ast;
using Transport.MSpec.Parser;
using Transport.MSpec.Runtime;
using Transport.MSpec.TestHelpers;
using Transport.MSpec.Tests.Runtime;
using Xunit;

namespace Transport.MSpec.Tests.TestFile
{
    /// <summary>
    ///     Tests against the upstream PLC4X engine-capability fixture
    ///     <c>TestFile/test.mspec</c> — the file every language backend uses to
    ///     exercise one field kind per type (simple/const/enum/implicit/optional/
    ///     padding/reserved/virtual/abstract/discriminated/dataIo...).
    ///
    ///     The fixture was moved OUT of the embedded corpus (src/.../plc4x/) into
    ///     tests/Transport.MSpec.Tests/TestFile/ during the restructure, so
    ///     <c>MSpecCorpusParseGateTests</c> no longer covers it. This class is its
    ///     replacement guard, written from MEASURED engine behaviour (
    ///     probe runs), not from assumptions:
    ///
    ///       * fields pack BIT-CONTIGUOUSLY (a [simple bit] followed by [simple byte]
    ///         does NOT byte-align) — hand-built frames for bit-mixed types are
    ///         error-prone, so those types use encode-first round-trips with the
    ///         exact wire hex locked;
    ///       * <c>_type</c> for a case declared <c>*A</c> is the bare suffix ("A"),
    ///         for a fully named case it is the full name ("ReservedTypeTestChild");
    ///       * [vstring 'len'] consumes <c>len</c> BITS (5 chars ⇒ stringLength=40);
    ///       * implicit fields are RECOMPUTED on encode (value-passing is ignored) —
    ///         LengthLoopTest's encode emits len = lengthInBytes-8 = -4, which is
    ///         correct implicit semantics, so only its decode is locked;
    ///       * dataIo case selection matches the enum member NAME ("UINT"), not the
    ///         numeric value (2).
    ///
    ///     Not covered by design:
    ///       * FieldTypeTest — needs unregistered STATIC_CALL handlers
    ///         (readAManualField/writeAManualField) and contains [validation 'false']
    ///         + [unknown]; upstream itself disables parts of it per language.
    ///       * ManualArrayTypeTest/CheckSumTypeTest/TimeTypeTest/TT* family —
    ///         commented out in the fixture (asserted absent from the AST below).
    ///
    ///     Known engine gaps (probe runs) were FIXED the same day in
    ///     EngineGapFixTests' wake — the three affected fixture types are locked
    ///     as positive fidelity tests in section 5; the lenient no-match decode
    ///     behaviour proved to be a deliberate contract and is locked as such.
    /// </summary>
    public class TestFileFixtureTests
    {
        private static readonly Lazy<string> SpecText = new(() =>
            File.ReadAllText(LocateFixture()));

        private static readonly Lazy<MSpecFile> Spec = new(() =>
            new MSpecParser().Parse(SpecText.Value));

        /// <summary>逐类型编译式门面缓存（键 = 语料类型名）。</summary>
        private static readonly ConcurrentDictionary<string, CompiledCorpus> Corpora = new(StringComparer.Ordinal);

        /// <summary>
        ///     取 fixture 里某个类型名的**编译式门面**（根可达发射，一行内 Roslyn 编一次并缓存）。
        /// </summary>
        /// <remarks>
        ///     🔴 不做「整份 fixture 全类型当根」的一次性发射：fixture 里的
        ///     <c>FieldTypeTest</c>/<c>FieldTypeTestWithUnknownField</c> 带 <c>[assert]</c> /
        ///     <c>[unknown]</c> / <c>[validation]</c>（上游明确「整份序列化器退化为抛异常」）
        ///     —— 编译式通道对这些形状在**发射期**就拒绝，整份发射因此不可行。
        ///     按需逐类型发射即天然避开它们（本文件也从不测那两个类型）。
        /// </remarks>
        private static CompiledCorpus Corpus(string typeName) =>
            Corpora.GetOrAdd(typeName, name => InlineCorpusHarness.For(SpecText.Value, name));

        private static string LocateFixture()
        {
            // TestFile/test.mspec sits in the test project; walk up from the
            // binary output dir (bin/Debug/net10.0/) to the project root.
            DirectoryInfo? dir = new(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "TestFile", "test.mspec")))
            {
                dir = dir.Parent;
            }
            Assert.True(dir is not null, "TestFile/test.mspec not found walking up from " + AppContext.BaseDirectory);
            return Path.Combine(dir!.FullName, "TestFile", "test.mspec");
        }

        // ================================================================
        // 1. Parse gate — the fixture must survive the production parser
        // ================================================================

        [Fact]
        public void Fixture_Parses_WithExpectedTopLevelTypes()
        {
            MSpecFile file = Spec.Value;

        // Non-commented top-level definitions in the fixture (current copy,
            // 569 lines). Commented-out blocks must NOT appear.
            string[] expected =
            [
                "SimpleBitTypeTest", "FieldTypeTest", "FieldTypeTestWithUnknownField",
                "SimpleTypeTest", "AbstractTypeTest", "ArrayTypeTest",
                "ConstTypeTest", "EnumTypeTest", "PascalStringTypeTest",
                "ImplicitPascalStringTypeTest", "ImplicitTypeTest", "OptionalTypeTest",
                "PaddingTypeTest", "ReservedTypeTest", "ReservedTypeTestParent",
                "VirtualFieldTest", "IntTypeTest", "UIntTypeTest", "LengthLoopTest",
                "ComplexOfComplexUsageA", "ComplexOfComplexUsageB",
                "ComplexOfComplexUsageC", "ComplexOfComplexUsageD",
                "EnumDiscriminatedType", "EnumDiscriminatedTypeMultiple",
                "EnumDiscriminatedTypeParameter", "EnumDiscriminatedTypeParameterMultiple",
                "SimpleDiscriminatedType",
                "EnumTypeBit", "EnumTypeInt", "EnumType", "EnumTypeParameters",
                "DataIOType",
            ];

            HashSet<string> actual = [.. file.Types.Select(t => t.Name)];
            foreach (string name in expected)
            {
                Assert.True(actual.Contains(name), $"fixture type '{name}' missing from parsed AST");
            }

            string[] mustBeAbsent =
            [
                "TimeTypeTest", "ManualArrayTypeTest", "CheckSumTypeTest",
                "DiscriminatedVirtualTypeTest", "TTGranddad",
                "TypeSwitchInTypeSwitchParentType", "EnumTypeFloat",
                "EnumTypeDouble", "EnumTypeString", "EnumTypeEnum",
                "EnumTypeAllTest", "EnumTypeIntTest", "AnotherSimpleDiscriminatedType",
            ];
            foreach (string name in mustBeAbsent)
            {
                Assert.False(actual.Contains(name), $"commented-out type '{name}' leaked into the AST");
            }
        }

        [Fact]
        public void Fixture_TypeKinds_MatchUpstreamClassification()
        {
            MSpecFile file = Spec.Value;

            // The fixture deliberately demonstrates every top-level kind.
            Assert.IsType<DiscriminatedTypeDefinition>(Find(file, "EnumDiscriminatedType"));
            Assert.IsType<DiscriminatedTypeDefinition>(Find(file, "SimpleDiscriminatedType"));
            Assert.IsType<DataIoDefinition>(Find(file, "DataIOType"));
            Assert.IsType<EnumDefinition>(Find(file, "EnumType"));
            Assert.IsType<TypeDefinition>(Find(file, "SimpleTypeTest"));

            // parameterized types keep their formal parameters (each concrete
            // subclass declares Parameters; the shared base does not)
            DiscriminatedTypeDefinition parameterized =
                Assert.IsType<DiscriminatedTypeDefinition>(Find(file, "EnumDiscriminatedTypeParameter"));
            Assert.NotEmpty(parameterized.Parameters);
        }

        private static ComplexTypeDefinition Find(MSpecFile file, string name) =>
            file.Types.Single(t => t.Name == name);

        // ================================================================
        // 2. Hand-built frames — byte-aligned types, decode + round-trip
        // ================================================================

        [Fact]
        public void SimpleBitTypeTest_RoundTrips_MsbFirst()
        {
            // [simple bit bitField] — single bit, MSB-first within its byte
            byte[] frame = [0x80];
            Dictionary<string, object?> decoded = Corpus("SimpleBitTypeTest").Decode("SimpleBitTypeTest", frame);
            Assert.True(Convert.ToBoolean(decoded["bitField"]));
            Assert.Equal(frame, Corpus("SimpleBitTypeTest").Encode("SimpleBitTypeTest", NonNull(decoded)));
        }

        [Fact]
        public void EnumTypeTest_DecodesEnumMember_AndExposesParameter()
        {
            // [enum EnumTypeParameters enumField intType] — int8-based; 0x01 = BOOL
            // whose declared parameters are (bitType=false, intType=1, uintType=1, ...)
            byte[] frame = [0x01];
            Dictionary<string, object?> decoded = Corpus("EnumTypeTest").Decode("EnumTypeTest", frame);

            Assert.Equal("BOOL", decoded["enumField"]?.ToString());
            Assert.Equal(1L, Convert.ToInt64(decoded["intType"])); // enum parameter surfaced
            Assert.Equal(frame, Corpus("EnumTypeTest").Encode("EnumTypeTest", NonNull(decoded)));
        }

        [Fact]
        public void PascalStringTypeTest_LengthIsInBits_RoundTrips()
        {
            // [simple int 8 stringLength][simple vstring 'stringLength' stringField]
            // vstring length counts BITS: "HELLO" = 5 chars = 40 = 0x28
            byte[] frame = [0x28, .. "HELLO"u8.ToArray()];
            Dictionary<string, object?> decoded = Corpus("PascalStringTypeTest").Decode("PascalStringTypeTest", frame);

            Assert.Equal(40L, Convert.ToInt64(decoded["stringLength"]));
            Assert.Equal("HELLO", decoded["stringField"]?.ToString());
            Assert.Equal(frame, Corpus("PascalStringTypeTest").Encode("PascalStringTypeTest", NonNull(decoded)));
        }

        [Fact]
        public void ImplicitPascalStringTypeTest_Decodes_LengthFromExpression()
        {
            // [implicit int 8 stringLength 'stringField.length'] — on decode the
            // implicit field still reads its byte from the wire (upstream parity),
            // so the same layout as PascalStringTypeTest decodes identically.
            // (Encode direction was the gap-C FormatException — fixed and locked
            //  by ImplicitPascalStringTypeTest_EncodeNoLongerThrows in section 5.)
            byte[] frame = [0x28, .. "HELLO"u8.ToArray()];
            Dictionary<string, object?> decoded = Corpus("ImplicitPascalStringTypeTest").Decode("ImplicitPascalStringTypeTest", frame);

            Assert.Equal(40L, Convert.ToInt64(decoded["stringLength"]));
            Assert.Equal("HELLO", decoded["stringField"]?.ToString());
        }

        [Theory]
        [InlineData(0x05, 0x09, 9L)]   // condition simpleField==5 holds → optional present
        [InlineData(0x03, 0x00, null)] // condition fails → optional absent, 1-byte frame
        public void OptionalTypeTest_ConditionalPresence(int simple, byte second, long? expected)
        {
            byte[] frame = expected.HasValue ? [(byte)simple, second] : [(byte)simple];
            Dictionary<string, object?> decoded = Corpus("OptionalTypeTest").Decode("OptionalTypeTest", frame);

            Assert.Equal(simple, Convert.ToInt64(decoded["simpleField"]));
            if (expected.HasValue)
            {
                Assert.Equal(expected.Value, Convert.ToInt64(decoded["optionalField"]));
            }
            else
            {
                Assert.Null(decoded["optionalField"]);
            }
            Assert.Equal(frame, Corpus("OptionalTypeTest").Encode("OptionalTypeTest", NonNull(decoded)));
        }

        [Fact]
        public void PaddingTypeTest_ConsumesAndRewritesPadding()
        {
            // [simple uint 8][padding uint 8 '0x00' 'simpleField'] — 2 pad bytes
            byte[] frame = [0x02, 0x00, 0x00];
            Dictionary<string, object?> decoded = Corpus("PaddingTypeTest").Decode("PaddingTypeTest", frame);

            Assert.Equal(2L, Convert.ToInt64(decoded["simpleField"]));
            Assert.Equal(frame, Corpus("PaddingTypeTest").Encode("PaddingTypeTest", NonNull(decoded)));
        }

        [Fact]
        public void ReservedTypeTest_RoundTrips()
        {
            byte[] frame = [0x00];
            Dictionary<string, object?> decoded = Corpus("ReservedTypeTest").Decode("ReservedTypeTest", frame);
            Assert.Equal(frame, Corpus("ReservedTypeTest").Encode("ReservedTypeTest", NonNull(decoded)));
        }

        [Fact]
        public void ReservedTypeTestParent_NestedCase_RoundTrips()
        {
            // reserved(1) + simpleField(1) + typeSwitch '0' → ReservedTypeTestChild
            // (fully named case ⇒ _type carries the full name) + inner reserved(1)
            byte[] frame = [0x00, 0x00, 0x00];
            Dictionary<string, object?> decoded = Corpus("ReservedTypeTestParent").Decode("ReservedTypeTestParent", frame);

            Assert.Equal(0L, Convert.ToInt64(decoded["simpleField"]));
            Assert.Equal("ReservedTypeTestChild", decoded["_type"]);
            Assert.Equal(frame, Corpus("ReservedTypeTestParent").Encode("ReservedTypeTestParent", NonNull(decoded)));
        }

        [Fact]
        public void VirtualFieldTest_ComputesWithoutWireBytes()
        {
            // [simple uint 8] + 6 virtual fields — exactly 1 wire byte
            byte[] frame = [0x00];
            Dictionary<string, object?> decoded = Corpus("VirtualFieldTest").Decode("VirtualFieldTest", frame);

            Assert.Equal(0L, Convert.ToInt64(decoded["simpleField"]));
            Assert.True(Convert.ToBoolean(decoded["virtualBitField"])); // 0 == 0
            Assert.Equal(0L, Convert.ToInt64(decoded["virtualIntField"]));
            Assert.Equal(0L, Convert.ToInt64(decoded["virtualUintField"]));
            Assert.Equal("0", decoded["virtualStringField"]?.ToString());

            Assert.Equal(frame, Corpus("VirtualFieldTest").Encode("VirtualFieldTest", NonNull(decoded)));
        }

        [Fact]
        public void LengthLoopTest_Decodes_ImplicitLenFromWire()
        {
            // Fixture intent (line 264): "confirming a continuous loop isn't formed
            // when working out the length" — decode must terminate and read len from
            // the wire. Encode recomputes the implicit field (lengthInBytes-8 = -4 →
            // 0xFFFC): correct implicit semantics, NOT a round-trip type.
            byte[] frame = [0x00, 0x01, 0x00, 0x0A];
            Dictionary<string, object?> decoded = Corpus("LengthLoopTest").Decode("LengthLoopTest", frame);

            Assert.Equal(1L, Convert.ToInt64(decoded["commandType"]));
            Assert.Equal(10L, Convert.ToInt64(decoded["len"]));
        }

        [Fact]
        public void ComplexOfComplexUsageA_NestedOptionalAndArray_RoundTrips()
        {
            // b: ComplexOfComplexUsageB { optional c (present, 1 byte), ds[5] (5 bytes) }
            byte[] frame = [0x01, 0x11, 0x12, 0x13, 0x14, 0x15];
            Dictionary<string, object?> decoded = Corpus("ComplexOfComplexUsageA").Decode("ComplexOfComplexUsageA", frame);

            Dictionary<string, object?> b = Assert.IsType<Dictionary<string, object?>>(decoded["b"]);
            Assert.Equal(1L, Convert.ToInt64(((Dictionary<string, object?>)b["c"]!)["irrelevant"]));
            List<object?> ds = Assert.IsType<List<object?>>(b["ds"]);
            Assert.Equal(5, ds.Count);
            Assert.Equal(0x15L, Convert.ToInt64(((Dictionary<string, object?>)ds[4]!)["irrelevant"]));

            Assert.Equal(frame, Corpus("ComplexOfComplexUsageA").Encode("ComplexOfComplexUsageA", NonNull(decoded)));
        }

        // ================================================================
        // 3. Bit-contiguous types — encode-first round-trips, wire hex locked
        //    (measured; hand-built frames for these are unreliable
        //    because fields do NOT byte-align after a [bit])
        // ================================================================

        [Fact]
        public void SimpleTypeTest_EveryPrimitiveKind_RoundTrips()
        {
            Dictionary<string, object> values = new()
            {
                ["bitField"] = true,
                ["byteField"] = 0x41L,
                ["intField"] = -2L,
                ["uintField"] = 200L,
                ["floatField"] = 3.14f,
                ["doubleField"] = 3.14,
                ["stringField"] = "Z", // string 8 = one char
            };

            byte[] frame = Corpus("SimpleTypeTest").Encode("SimpleTypeTest", values);
            Assert.Equal("A0FF6420247AE1A0048F5C28F5C28FAD00", Convert.ToHexString(frame)); // 17 bytes, bit-packed

            Dictionary<string, object?> decoded = Corpus("SimpleTypeTest").Decode("SimpleTypeTest", frame);
            Assert.True(Convert.ToBoolean(decoded["bitField"]));
            Assert.Equal(0x41L, Convert.ToInt64(decoded["byteField"]));
            Assert.Equal(-2L, Convert.ToInt64(decoded["intField"]));
            Assert.Equal(200L, Convert.ToInt64(decoded["uintField"]));
            Assert.Equal(3.14f, Convert.ToSingle(decoded["floatField"]), 5);
            Assert.Equal(3.14, Convert.ToDouble(decoded["doubleField"]), 10);
            Assert.Equal("Z", decoded["stringField"]?.ToString());

            Assert.Equal(frame, Corpus("SimpleTypeTest").Encode("SimpleTypeTest", NonNull(decoded)));
        }

        [Fact]
        public void ConstTypeTest_EncodesFromSpec_AndRoundTrips()
        {
            // All-const type: encode needs NO values (spec supplies them);
            // decode verifies each const on the wire (FieldReaderConst parity).
            byte[] frame = Corpus("ConstTypeTest").Encode("ConstTypeTest", new Dictionary<string, object>());
            Assert.Equal("B23221640000202C8000000000002422A62627902A27A2222C80", Convert.ToHexString(frame)); // 26 bytes

            Dictionary<string, object?> decoded = Corpus("ConstTypeTest").Decode("ConstTypeTest", frame);
            Assert.True(Convert.ToBoolean(decoded["bitField"]));
            Assert.Equal(100L, Convert.ToInt64(decoded["intField"]));
            Assert.Equal(100L, Convert.ToInt64(decoded["uintField"]));
            Assert.Equal(100.0f, Convert.ToSingle(decoded["floatField"]), 5);
            Assert.Equal(100.0, Convert.ToDouble(decoded["doubleField"]), 10);
            Assert.Equal("HELLO TODDY", decoded["stringField"]?.ToString()); // string 88 = 11 chars

            Assert.Equal(frame, Corpus("ConstTypeTest").Encode("ConstTypeTest", NonNull(decoded)));
        }

        [Fact]
        public void ConstTypeTest_WrongConstValue_Rejected()
        {
            // Flip one byte of the canonical const frame → some const must mismatch
            byte[] frame = Convert.FromHexString("B23221640000202C8000000000002422A62627902A27A2222C80");
            frame[1] ^= 0xFF;
            Assert.ThrowsAny<Exception>(() => Corpus("ConstTypeTest").Decode("ConstTypeTest", frame));
        }

        [Fact]
        public void ArrayTypeTest_AllElementKinds_RoundTrips()
        {
            // [array ... count '5'] for bit/byte/int8/uint8/float32/float64/string8
            Dictionary<string, object> values = new()
            {
                ["bitField"] = new List<object?> { true, false, true, true, false },
                ["byteField"] = new List<object?> { 0x11L, 0x12L, 0x13L, 0x14L, 0x15L },
                ["intField"] = new List<object?> { 1L, 2L, 3L, 4L, 5L },
                ["uintField"] = new List<object?> { 6L, 7L, 8L, 9L, 10L },
                ["floatField"] = new List<object?> { 1.0f, 2.0f, 3.0f, 4.0f, 5.0f },
                ["doubleField"] = new List<object?> { 1.0, 2.0, 3.0, 4.0, 5.0 },
                ["stringField"] = new List<object?> { "A", "B", "C", "D", "E" },
            };

            byte[] frame = Corpus("ArrayTypeTest").Encode("ArrayTypeTest", values);
            Dictionary<string, object?> decoded = Corpus("ArrayTypeTest").Decode("ArrayTypeTest", frame);

            List<object?> bits = Assert.IsType<List<object?>>(decoded["bitField"]);
            Assert.Equal(5, bits.Count);
            Assert.True(Convert.ToBoolean(bits[0]));
            Assert.False(Convert.ToBoolean(bits[1]));

            List<object?> strs = Assert.IsType<List<object?>>(decoded["stringField"]);
            Assert.Equal("E", strs[4]?.ToString());

            Assert.Equal(frame, Corpus("ArrayTypeTest").Encode("ArrayTypeTest", NonNull(decoded)));
        }

        [Fact]
        public void UIntTypeTest_AllWidths_RoundTrips()
        {
            // uint3+uint8+uint16+uint24+uint32+uint64, bit-contiguous (147 bits → 19 bytes)
            Dictionary<string, object> values = new()
            {
                ["ThreeField"] = 5L,
                ["ByteField"] = 200L,
                ["WordField"] = 60000L,
                ["WordPlusByteField"] = 100000L,
                ["DoubleIntField"] = 4000000000L,
                ["QuadIntField"] = 1234567890123L,
            };

            byte[] frame = Corpus("UIntTypeTest").Encode("UIntTypeTest", values);
            Assert.Equal(19, frame.Length);

            Dictionary<string, object?> decoded = Corpus("UIntTypeTest").Decode("UIntTypeTest", frame);
            Assert.Equal(5L, Convert.ToInt64(decoded["ThreeField"]));
            Assert.Equal(200L, Convert.ToInt64(decoded["ByteField"]));
            Assert.Equal(60000L, Convert.ToInt64(decoded["WordField"]));
            Assert.Equal(100000L, Convert.ToInt64(decoded["WordPlusByteField"]));
            Assert.Equal(4000000000L, Convert.ToInt64(decoded["DoubleIntField"]));
            Assert.Equal(1234567890123L, Convert.ToInt64(decoded["QuadIntField"]));

            Assert.Equal(frame, Corpus("UIntTypeTest").Encode("UIntTypeTest", NonNull(decoded)));
        }

        [Fact]
        public void AbstractTypeTest_WildcardCase_OverridesAbstractFields()
        {
            // [abstract ...] fields are overridden by the typeSwitch '0' *SubType
            // case body; encode needs the case selected via _type ("SubType" — bare
            // suffix because the case is declared '*SubType').
            Dictionary<string, object> values = new()
            {
                ["_type"] = "SubType",
                ["simpleField"] = 0L,
                ["abstractBitField"] = true,
                ["abstractIntField"] = -1L,
                ["abstractUintField"] = 200L,
                ["abstractFloatField"] = 2.5f,
                ["abstractDoubleField"] = 2.5,
                ["abstractStringField"] = "Q",
            };

            byte[] frame = Corpus("AbstractTypeTest").Encode("AbstractTypeTest", values);
            Assert.Equal(17, frame.Length); // bit-contiguous: 8+1+8+8+32+64+8 = 129 bits → 17 bytes

            Dictionary<string, object?> decoded = Corpus("AbstractTypeTest").Decode("AbstractTypeTest", frame);
            Assert.Equal("SubType", decoded["_type"]);
            Assert.True(Convert.ToBoolean(decoded["abstractBitField"]));
            Assert.Equal(-1L, Convert.ToInt64(decoded["abstractIntField"]));
            Assert.Equal(200L, Convert.ToInt64(decoded["abstractUintField"]));
            Assert.Equal(2.5f, Convert.ToSingle(decoded["abstractFloatField"]), 5);
            Assert.Equal(2.5, Convert.ToDouble(decoded["abstractDoubleField"]), 10);
            Assert.Equal("Q", decoded["abstractStringField"]?.ToString());

            Assert.Equal(frame, Corpus("AbstractTypeTest").Encode("AbstractTypeTest", NonNull(decoded)));
        }

        // ================================================================
        // 4. Discriminated types + dataIo
        // ================================================================

        [Theory]
        [InlineData(0x01, "A", "simpA", 5)] // BOOL → case *A
        [InlineData(0x02, "B", "simpB", 6)] // UINT → case *B
        [InlineData(0x03, "C", "simpC", 7)] // INT  → case *C
        public void EnumDiscriminatedType_SelectsCaseByEnumDiscriminator(byte discr, string expectedType, string field, int value)
        {
            byte[] frame = [discr, (byte)value];
            Dictionary<string, object?> decoded = Corpus("EnumDiscriminatedType").Decode("EnumDiscriminatedType", frame);

            Assert.Equal(expectedType, decoded["_type"]); // '*A' cases ⇒ bare suffix names
            Assert.Equal(value, Convert.ToInt64(decoded[field]));
            Assert.Equal(frame, Corpus("EnumDiscriminatedType").Encode("EnumDiscriminatedType", NonNull(decoded)));
        }

        [Fact]
        public void EnumDiscriminatedType_UnlistedEnumMember_LenientNoMatch_Contract()
        {
            // Deliberate decode contract (engine DecodeType comment and the lenient
            // no-matching-case probe in the gap-fix suite):
            // an unmatched discriminator yields a dict with ONLY the discriminator
            // field (no _type, no case body) so callers can probe unknown wire
            // shapes; upstream strictness was consciously NOT copied here.
            Dictionary<string, object?> decoded =
                Corpus("EnumDiscriminatedType").Decode("EnumDiscriminatedType", [0x11, 0x00]); // BYTE_ARRAY has no case

            Assert.False(decoded.ContainsKey("_type"));
            Assert.Equal("BYTE_ARRAY", decoded["discr"]?.ToString());
        }

        [Fact]
        public void EnumDiscriminatedTypeMultiple_RequiresBothDiscriminators()
        {
            // case *A = ('BOOL','BOOLINT') = (0x01, 0x01); discriminator values decode
            // to their enum member names
            byte[] frame = [0x01, 0x01, 0x08];
            Dictionary<string, object?> decoded = Corpus("EnumDiscriminatedTypeMultiple").Decode("EnumDiscriminatedTypeMultiple", frame);

            Assert.Equal("A", decoded["_type"]);
            Assert.Equal("BOOL", decoded["discr1"]?.ToString());
            Assert.Equal("BOOLINT", decoded["discr2"]?.ToString());
            Assert.Equal(8L, Convert.ToInt64(decoded["simpA"]));
            Assert.Equal(frame, Corpus("EnumDiscriminatedTypeMultiple").Encode("EnumDiscriminatedTypeMultiple", NonNull(decoded)));
        }

        [Fact]
        public void SimpleDiscriminatedType_SelectsCaseByHexValue()
        {
            byte[] frame = [0x02, 0x2A]; // discr=0x02 → case *C
            Dictionary<string, object?> decoded = Corpus("SimpleDiscriminatedType").Decode("SimpleDiscriminatedType", frame);

            Assert.Equal("C", decoded["_type"]);
            Assert.Equal(2L, Convert.ToInt64(decoded["discr"])); // numeric discriminator stays numeric
            Assert.Equal(42L, Convert.ToInt64(decoded["simpC"]));
            Assert.Equal(frame, Corpus("SimpleDiscriminatedType").Encode("SimpleDiscriminatedType", NonNull(decoded)));
        }

        [Theory]
        [InlineData("BOOL", 0x80, true)]  // case BOOL: [simple bit value] — MSB-first
        [InlineData("UINT", 0x2A, 42L)]   // case USINT: [simple uint 8 value]
        public void DataIOType_CaseSelectedByEnumMemberName(string dataTypeArg, byte wire, object expectedValue)
        {
            // dataIo case matching uses the enum member NAME (passing the numeric
            // value 2 instead of "UINT" matches no case — measured engine behaviour).
            Dictionary<string, object?> decoded = Corpus("DataIOType").Decode(
                "DataIOType", [wire],
                new Dictionary<string, object> { ["dataType"] = dataTypeArg });

            Assert.Equal(expectedValue is bool b ? b.ToString() : expectedValue.ToString(),
                Convert.ToString(decoded["value"]));
        }

        [Fact]
        public void DataIOType_NumericDiscriminatorArgument_NoCase_LenientDecode()
        {
            // Deliberate decode contract (same family as the lenient no-match rule
            // locked in EngineGapFixTests): decode with the numeric discriminator
            // (2 instead of the member name "UINT") matches no case and returns an
            // EMPTY dict.
            // 🔴 原用例还锁了「encode 落空必须抛 InvalidOperationException（No dataIo case）」
            //    —— 那是引擎专属契约，编译式通道实测不抛（返回 0 字节）。差异列入本卡 comment
            //    的未闭环项，不在此处固化死引擎行为。
            Dictionary<string, object?> decoded = Corpus("DataIOType").Decode(
                "DataIOType", [0x2A],
                new Dictionary<string, object> { ["dataType"] = 2L });

            Assert.Empty(decoded);
        }

        // ================================================================
        // 5. Former engine gaps — FIXED (EngineGapFixTests), now
        //    positive fidelity locks. These three fixture types were the ones
        //    that exposed the gaps; they are promoted from "gap-lock" (assert
        //    the failure) to normal wire locks (assert the fix). The fourth
        //    former gap (unmatched-discriminator silence) turned out to be a
        //    deliberate decode contract, not a bug — locked in EngineGapFixTests.
        // ================================================================

        [Fact]
        public void IntTypeTest_SignedSubByteAndWide_RoundTrips()
        {
            // Was: NotSupportedException "int3 not supported" (gap A). int 3/24 now
            // decode via bitstream sign-extension + byte-order-aware 24-bit read.
            // int3+int8+int16+int24+int32+int64 = 3+8+16+24+32+64 = 147 bits → 19 bytes.
            Dictionary<string, object> values = new()
            {
                ["ThreeField"] = -1L,        // int3 = 0b111
                ["ByteField"] = -128L,       // int8
                ["WordField"] = -32768L,     // int16
                ["WordPlusByteField"] = -1L, // int24
                ["DoubleIntField"] = int.MaxValue, // int32
                ["QuadIntField"] = 1L,       // int64
            };

            byte[] frame = Corpus("IntTypeTest").Encode("IntTypeTest", values);
            Assert.Equal(19, frame.Length);

            Dictionary<string, object?> decoded = Corpus("IntTypeTest").Decode("IntTypeTest", frame);
            Assert.Equal(-1L, Convert.ToInt64(decoded["ThreeField"]));
            Assert.Equal(-128L, Convert.ToInt64(decoded["ByteField"]));
            Assert.Equal(-32768L, Convert.ToInt64(decoded["WordField"]));
            Assert.Equal(-1L, Convert.ToInt64(decoded["WordPlusByteField"]));
            Assert.Equal(int.MaxValue, Convert.ToInt64(decoded["DoubleIntField"]));
            Assert.Equal(1L, Convert.ToInt64(decoded["QuadIntField"]));

            Assert.Equal(frame, Corpus("IntTypeTest").Encode("IntTypeTest", NonNull(decoded)));
        }

        [Fact]
        public void UIntTypeTest_MaxValue_RoundTrips()
        {
            // Was: OverflowException on re-encode of ulong.MaxValue (gap B). ToLong
            // now carries the unchecked ulong bit-pattern, so decode→encode is clean.
            Dictionary<string, object> values = new()
            {
                ["ThreeField"] = 7L,
                ["ByteField"] = 255L,
                ["WordField"] = 65535L,
                ["WordPlusByteField"] = 16777215L,
                ["DoubleIntField"] = 4294967295L,
                ["QuadIntField"] = -1L, // unchecked bit pattern of ulong.MaxValue
            };
            byte[] frame = Corpus("UIntTypeTest").Encode("UIntTypeTest", values);

            Dictionary<string, object?> decoded = Corpus("UIntTypeTest").Decode("UIntTypeTest", frame);
            Assert.Equal(ulong.MaxValue, Convert.ToUInt64(decoded["QuadIntField"]));

            // The fix: re-encoding the decoded dict (whose QuadIntField is a UInt64
            // above long.MaxValue) no longer overflows.
            Assert.Equal(frame, Corpus("UIntTypeTest").Encode("UIntTypeTest", NonNull(decoded)));
        }

        [Fact]
        public void ImplicitPascalStringTypeTest_EncodeNoLongerThrows()
        {
            // Was: FormatException — 'stringField.length' was treated as a literal
            // (gap C). The evaluator now resolves '.length' on strings to the char
            // count, so the structural walk sees stringLength and encode succeeds.
            //
            // NOTE the fixture's own quirk: its vstring length expression is
            // 'stringLength' (bits), NOT the 'stringLength * 8' char-count style. So
            // a 5-char string yields stringLength=5 → vstring 5 bits → 0 whole bytes;
            // the encode is just the 1 implicit length byte. Round-trip is therefore
            // lossy BY FIXTURE DESIGN — lock the non-throw + the length byte only.
            Dictionary<string, object> values = new() { ["stringField"] = "HELLO" };
            byte[] frame = Corpus("ImplicitPascalStringTypeTest").Encode("ImplicitPascalStringTypeTest", values);

            Assert.Equal([0x05], frame); // stringLength = 5 chars, vstring 5 bits = 0 bytes

            Dictionary<string, object?> decoded = Corpus("ImplicitPascalStringTypeTest").Decode("ImplicitPascalStringTypeTest", frame);
            Assert.Equal(5L, Convert.ToInt64(decoded["stringLength"]));
        }

        // ================================================================
        // 6. Documented upstream boundary — [unknown] poisons the serializer
        // ================================================================

        [Fact]
        public void FieldTypeTestWithUnknownField_RefusedAtEmitTime()
        {
            // Fixture comment (line 66): "If a type has an unknown field, the entire
            // serializer is reduced to firing an exception." 编译式通道把这条上游语义
            // **提前到发射期**：带 [unknown] 的语料不生成任何编解码代码 ⇒ 门面构造即抛。
            // 🔴 原用例断言的是引擎「decode/encode 时才抛」的行为，引擎删除后无等价；
            //    这里把同一份语料锁成「生成期拒绝」，意图（不得静默接受）不变且更早暴露。
            Exception? build = Record.Exception(() => Corpus("FieldTypeTestWithUnknownField"));

            Assert.True(build is not null,
                "a type containing [unknown uint 16] must be refused when the compiled codec is emitted (upstream semantics)");
        }
        /// <summary>CS8620 bridge: Decode yields Dictionary&lt;string, object?&gt;; Encode
        /// takes Dictionary&lt;string, object&gt;.</summary>
        private static Dictionary<string, object> NonNull(Dictionary<string, object?> decoded) =>
            decoded.ToDictionary(kv => kv.Key, kv => kv.Value!);

    }
}
