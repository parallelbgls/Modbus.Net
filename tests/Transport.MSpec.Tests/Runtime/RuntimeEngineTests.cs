using Transport.MSpec.Runtime;
using Transport.MSpec.TestHelpers;

namespace Transport.MSpec.Tests.Runtime
{

    public class RuntimeEngineTests
    {
        [Fact]
        public void Decode_SimpleUint8_ReturnsValue()
        {
            string mspec = "[type T\n    [simple uint 8 myField]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> result = corpus.Decode("T", [0x42]);
            Assert.Equal((byte)0x42, Convert.ToByte(result["myField"]));
        }

        [Fact]
        public void Decode_SimpleUint16_BigEndian_ReturnsValue()
        {
            string mspec = "[type T byteOrder='BIG_ENDIAN'\n    [simple uint 16 myField]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> result = corpus.Decode("T", [0x01, 0x02]);
            Assert.Equal((ushort)0x0102, Convert.ToUInt16(result["myField"]));
        }

        [Fact]
        public void Decode_SimpleUint16_LittleEndian_ReturnsValue()
        {
            string mspec = "[type T byteOrder='\"LITTLE_ENDIAN\"'\n    [simple uint 16 myField]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> result = corpus.Decode("T", [0x02, 0x01]);
            Assert.Equal((ushort)0x0102, Convert.ToUInt16(result["myField"]));
        }

        [Fact]
        public void Decode_SimpleUint32_BigEndian_ReturnsValue()
        {
            string mspec = "[type T byteOrder='BIG_ENDIAN'\n    [simple uint 32 myField]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> result = corpus.Decode("T", [0x00, 0x01, 0x00, 0x02]);
            Assert.Equal(0x00010002u, Convert.ToUInt32(result["myField"]));
        }

        [Fact]
        public void Decode_SimpleInt16_BigEndian_ReturnsValue()
        {
            string mspec = "[type T byteOrder='BIG_ENDIAN'\n    [simple int 16 myField]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> result = corpus.Decode("T", [0xFF, 0xFE]);
            Assert.Equal((short)-2, Convert.ToInt16(result["myField"]));
        }

        [Fact]
        public void Decode_MultipleFields_ReturnsAllValues()
        {
            string mspec = "[type T byteOrder='BIG_ENDIAN'\n    [simple uint 8 field1]\n    [simple uint 16 field2]\n    [simple uint 8 field3]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> result = corpus.Decode("T", [0x01, 0x00, 0x02, 0x03]);
            Assert.Equal((byte)0x01, Convert.ToByte(result["field1"]));
            Assert.Equal((ushort)0x0002, Convert.ToUInt16(result["field2"]));
            Assert.Equal((byte)0x03, Convert.ToByte(result["field3"]));
        }

        [Fact]
        public void Decode_ConstField_ReadsAndSkips()
        {
            string mspec = "[type T byteOrder='BIG_ENDIAN'\n    [const uint 16 protocolId 0x0000]\n    [simple uint 8 myField]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> result = corpus.Decode("T", [0x00, 0x00, 0x42]);
            Assert.Equal((byte)0x42, Convert.ToByte(result["myField"]));
        }

        [Fact]
        public void Decode_ImplicitField_ReadsFromBuffer()
        {
            string mspec = "[type T byteOrder='BIG_ENDIAN'\n    [implicit uint 8 byteCount '5']\n    [simple uint 8 myField]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> result = corpus.Decode("T", [0x05, 0x42]);
            Assert.Equal(5L, Convert.ToInt64(result["byteCount"]));
            Assert.Equal((byte)0x42, Convert.ToByte(result["myField"]));
        }

        [Fact]
        public void Decode_ArrayField_Count_ReturnsArray()
        {
            string mspec = "[type T byteOrder='BIG_ENDIAN'\n    [simple uint 8 count]\n    [array byte values count 'count']\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> result = corpus.Decode("T", [0x03, 0x0A, 0x0B, 0x0C]);
            Assert.Equal((byte)0x03, Convert.ToByte(result["count"]));
            List<object?> values = Assert.IsType<List<object?>>(result["values"]);
            Assert.Equal(3, values.Count);
            Assert.Equal((byte)0x0A, Convert.ToByte(values[0]));
            Assert.Equal((byte)0x0B, Convert.ToByte(values[1]));
            Assert.Equal((byte)0x0C, Convert.ToByte(values[2]));
        }

        [Fact]
        public void Decode_ArrayField_Length_ReturnsArray()
        {
            string mspec = "[type T byteOrder='BIG_ENDIAN'\n    [simple uint 8 byteCount]\n    [array byte values length 'byteCount']\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> result = corpus.Decode("T", [0x02, 0x0A, 0x0B]);
            List<object?> values = Assert.IsType<List<object?>>(result["values"]);
            Assert.Equal(2, values.Count);
        }

        [Fact]
        public void Decode_NestedType_ParsesCorrectly()
        {
            string mspec = "[type Inner byteOrder='BIG_ENDIAN'\n    [simple uint 16 value]\n]\n[type Outer byteOrder='BIG_ENDIAN'\n    [simple uint 8 header]\n    [simple Inner inner]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> result = corpus.Decode("Outer", [0x01, 0x00, 0x42]);
            Assert.Equal((byte)0x01, Convert.ToByte(result["header"]));
            Dictionary<string, object?> inner = Assert.IsType<Dictionary<string, object?>>(result["inner"]);
            Assert.Equal((ushort)0x0042, Convert.ToUInt16(inner["value"]));
        }

        [Fact]
        public void Decode_DiscriminatedType_SelectsCorrectCase()
        {
            // NOTE: the parameter is named msgType, not type — 'type' is an
            // MSpec keyword (ANTLR grammar parity; the hand-written parser
            // accepted it only because its lexer was keyword-agnostic).
            string mspec = "[discriminatedType Msg(byte msgType)\n    [discriminator uint 8 msgType]\n    [typeSwitch msgType\n        ['1' TypeA\n            [simple uint 16 valueA]\n        ]\n        ['2' TypeB\n            [simple uint 8 valueB]\n        ]\n    ]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object> parameters = new Dictionary<string, object> { ["msgType"] = 1L };
            Dictionary<string, object?> result = corpus.Decode("Msg", [0x01, 0x00, 0x42], parameters);
            Assert.Equal("TypeA", result["_type"]);
            Assert.Equal((ushort)0x0042, Convert.ToUInt16(result["valueA"]));
        }

        [Fact]
        public void Decode_DiscriminatedType_SelectsSecondCase()
        {
            string mspec = "[discriminatedType Msg(byte msgType)\n    [discriminator uint 8 msgType]\n    [typeSwitch msgType\n        ['1' TypeA\n            [simple uint 16 valueA]\n        ]\n        ['2' TypeB\n            [simple uint 8 valueB]\n        ]\n    ]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object> parameters = new Dictionary<string, object> { ["msgType"] = 2L };
            Dictionary<string, object?> result = corpus.Decode("Msg", [0x02, 0x42], parameters);
            Assert.Equal("TypeB", result["_type"]);
            Assert.Equal((byte)0x42, Convert.ToByte(result["valueB"]));
        }

        [Fact]
        public void Decode_String_ReturnsStringValue()
        {
            string mspec = "[type T\n    [simple string 40 myString]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            byte[] data = new byte[5];
            data[0] = (byte)'H';
            data[1] = (byte)'e';
            data[2] = (byte)'l';
            data[3] = (byte)'l';
            data[4] = (byte)'o';
            Dictionary<string, object?> result = corpus.Decode("T", data);
            Assert.Equal("Hello", result["myString"]?.ToString());
        }

        [Fact]
        public void Encode_SimpleUint8_WritesCorrectBytes()
        {
            string mspec = "[type T byteOrder='BIG_ENDIAN'\n    [simple uint 8 myField]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object> values = new Dictionary<string, object> { ["myField"] = (byte)0x42 };
            byte[] result = corpus.Encode("T", values);
            Assert.Equal([0x42], result);
        }

        [Fact]
        public void Encode_SimpleUint16_BigEndian_WritesCorrectBytes()
        {
            string mspec = "[type T byteOrder='BIG_ENDIAN'\n    [simple uint 16 myField]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object> values = new Dictionary<string, object> { ["myField"] = (ushort)0x0102 };
            byte[] result = corpus.Encode("T", values);
            Assert.Equal([0x01, 0x02], result);
        }

        [Fact]
        public void Encode_SimpleUint16_LittleEndian_WritesCorrectBytes()
        {
            string mspec = "[type T byteOrder='\"LITTLE_ENDIAN\"'\n    [simple uint 16 myField]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object> values = new Dictionary<string, object> { ["myField"] = (ushort)0x0102 };
            byte[] result = corpus.Encode("T", values);
            Assert.Equal([0x02, 0x01], result);
        }

        [Fact]
        public void Encode_MultipleFields_WritesCorrectBytes()
        {
            string mspec = "[type T byteOrder='BIG_ENDIAN'\n    [simple uint 8 field1]\n    [simple uint 16 field2]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object> values = new Dictionary<string, object>
            {
                ["field1"] = (byte)0x01,
                ["field2"] = (ushort)0x0002
            };
            byte[] result = corpus.Encode("T", values);
            Assert.Equal([0x01, 0x00, 0x02], result);
        }

        [Fact]
        public void Encode_ConstField_WritesFixedValue()
        {
            string mspec = "[type T byteOrder='BIG_ENDIAN'\n    [const uint 16 protocolId 0x0000]\n    [simple uint 8 myField]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object> values = new Dictionary<string, object> { ["myField"] = (byte)0x42 };
            byte[] result = corpus.Encode("T", values);
            Assert.Equal([0x00, 0x00, 0x42], result);
        }

        [Fact]
        public void Encode_ImplicitField_ComputesAndWrites()
        {
            string mspec = "[type T byteOrder='BIG_ENDIAN'\n    [implicit uint 8 byteCount '3']\n    [simple uint 8 myField]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object> values = new Dictionary<string, object> { ["myField"] = (byte)0x42 };
            byte[] result = corpus.Encode("T", values);
            Assert.Equal([0x03, 0x42], result);
        }

        [Fact]
        public void Decode_ReservedField_SkipsBytes()
        {
            string mspec = "[type T byteOrder='BIG_ENDIAN'\n    [reserved uint 16 '0x0000']\n    [simple uint 8 myField]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> result = corpus.Decode("T", [0x00, 0x00, 0x42]);
            Assert.Equal((byte)0x42, Convert.ToByte(result["myField"]));
        }

        [Fact]
        public void Decode_VirtualField_ComputesValue()
        {
            string mspec = "[type T byteOrder='BIG_ENDIAN'\n    [simple uint 8 rawValue]\n    [virtual uint 8 computed 'rawValue']\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> result = corpus.Decode("T", [0x42]);
            Assert.Equal((byte)0x42, Convert.ToByte(result["rawValue"]));
            Assert.Equal(0x42L, Convert.ToInt64(result["computed"]));
        }

        // ===== PLC4X parity: typeSwitch case flattening (Stage 2+.1) =====

        [Fact]
        public void Encode_FlattenedCaseType_MatchesParentWireFormat()
        {
            // A flattened case body must serialize with the parent's leading
            // (non-switch) fields included, matching PLC4X getLengthInBits() semantics.
            string mspec = "[discriminatedType Msg\n" +
                        "    [discriminator uint 8 kind]\n" +
                        "    [typeSwitch kind\n" +
                        "        ['1' TypeA\n" +
                        "            [simple uint 16 valueA]\n" +
                        "        ]\n" +
                        "    ]\n" +
                        "]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object> values = new Dictionary<string, object>
            {
                ["_type"] = "TypeA",
                ["kind"] = 1L,
                ["valueA"] = (ushort)0x0042
            };
            byte[] encoded = corpus.Encode("Msg", values);
            // discriminator(1) + valueA(2)
            Assert.Equal([0x01, 0x00, 0x42], encoded);
        }

        [Fact]
        public void ComputeLength_FlattenedCaseType_IncludesParentFields()
        {
            string mspec = "[discriminatedType Msg\n" +
                        "    [discriminator uint 8 kind]\n" +
                        "    [typeSwitch kind\n" +
                        "        ['1' TypeA\n" +
                        "            [simple uint 16 valueA]\n" +
                        "        ]\n" +
                        "    ]\n" +
                        "]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object> values = new Dictionary<string, object>
            {
                ["_type"] = "TypeA",
                ["kind"] = 1L,
                ["valueA"] = (ushort)0x0042
            };
            Assert.Equal(3, corpus.ComputeLengthInBytes("Msg", values));
        }

        [Fact]
        public void Decode_ConstField_Mismatch_Throws()
        {
            // PLC4X parity: FieldReaderConst rejects a frame whose const field
            // does not carry the expected value.
            string mspec = "[type T byteOrder='BIG_ENDIAN'\n    [const uint 16 magic 0x1234]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Assert.Throws<InvalidOperationException>(() => corpus.Decode("T", [0xFF, 0xFF]));
        }

        [Fact]
        public void Decode_ConstField_Match_ReturnsValue()
        {
            string mspec = "[type T byteOrder='BIG_ENDIAN'\n    [const uint 16 magic 0x1234]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> result = corpus.Decode("T", [0x12, 0x34]);
            Assert.Equal((ushort)0x1234, Convert.ToUInt16(result["magic"]));
        }

        [Fact]
        public void Decode_FieldLevelTypeArgument_ResolvesAgainstDecodedFields()
        {
            // T2 lock: nested-type shape [simple Payload('len') payload] — the nested type's
            // parameter is supplied by an expression referencing a previously decoded field.
            string mspec = "[type Payload(uint 8 len) byteOrder='BIG_ENDIAN'\n    [array byte data length 'len']\n]\n[type Outer byteOrder='BIG_ENDIAN'\n    [simple uint 8 len]\n    [simple Payload('len') payload]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> result = corpus.Decode("Outer", [0x02, 0xAA, 0xBB]);
            Assert.Equal((byte)0x02, Convert.ToByte(result["len"]));
            Dictionary<string, object?> payload = Assert.IsType<Dictionary<string, object?>>(result["payload"]);
            List<object?> data = Assert.IsType<List<object?>>(payload["data"]);
            Assert.Equal(2, data.Count);
            Assert.Equal((byte)0xAA, Convert.ToByte(data[0]));
            Assert.Equal((byte)0xBB, Convert.ToByte(data[1]));
        }

        [Fact]
        public void Decode_FieldLevelTypeArguments_MultipleParams_AllPassed()
        {
            // Nested type shape with two arguments: [simple Slice('count', 'tag') slice]
            string mspec = "[type Slice(uint 8 count, uint 8 tag) byteOrder='BIG_ENDIAN'\n    [array byte items length 'count']\n    [simple uint 8 tag]\n]\n[type Outer byteOrder='BIG_ENDIAN'\n    [simple uint 8 count]\n    [simple uint 8 tag]\n    [simple Slice('count', 'tag') slice]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> result = corpus.Decode("Outer", [0x02, 0x99, 0x11, 0x22, 0x99]);
            Dictionary<string, object?> slice = Assert.IsType<Dictionary<string, object?>>(result["slice"]);
            List<object?> items = Assert.IsType<List<object?>>(slice["items"]);
            Assert.Equal(2, items.Count);
            Assert.Equal((byte)0x11, Convert.ToByte(items[0]));
            Assert.Equal((byte)0x22, Convert.ToByte(items[1]));
            Assert.Equal((byte)0x99, Convert.ToByte(slice["tag"]));
        }

        [Fact]
        public void Encode_FieldLevelTypeArgument_RoundTrips()
        {
            string mspec = "[type Payload(uint 8 len) byteOrder='BIG_ENDIAN'\n    [array byte data length 'len']\n]\n[type Outer byteOrder='BIG_ENDIAN'\n    [simple uint 8 len]\n    [simple Payload('len') payload]\n]";
            CompiledCorpus corpus = CreateEngine(mspec);
            Dictionary<string, object?> decoded = corpus.Decode("Outer", [0x02, 0xAA, 0xBB]);
            byte[] encoded = corpus.EncodeToBytes("Outer", decoded.ToDictionary(kvp => kvp.Key, kvp => kvp.Value!));
            Assert.Equal([0x02, 0xAA, 0xBB], encoded);
        }

        /// <summary>行内语料 → 编译式门面（引擎删除后测试侧的等价入口）。</summary>
        private static CompiledCorpus CreateEngine(string mspec) =>
            InlineCorpusHarness.ForAllTypes(mspec);
    }
}
