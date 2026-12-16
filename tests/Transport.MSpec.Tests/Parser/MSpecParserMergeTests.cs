using Transport.MSpec.Ast;
using Transport.MSpec.Parser;

namespace Transport.MSpec.Tests.Parser
{
    /// <summary>
    /// 2+.2 ParseAndMerge: multi-file mspec merge parsing (PLC4X TypeContext parity,
    /// Transport flavor — the engine resolves type references lazily at decode time,
    /// so merging only needs AST-level union with duplicate detection, no deferred
    /// type consumers).
    ///
    /// Locked decisions:
    ///   incremental API — ParseAndMerge(source, existing?) -> MSpecFile
    ///   duplicate types — throw (silent clobbering is a bug)
    ///   constants/globals — constants duplicate throws; globals/context append
    /// </summary>
    public class MSpecParserMergeTests
    {
        private const string FileA = "[type TypeA\n    [simple uint 8 fieldA]\n]";
        private const string FileB = "[type TypeB\n    [simple uint 16 fieldB]\n]";
        private const string FileA2 = "[type TypeA\n    [simple uint 32 other]\n]";

        private static MSpecParser NewParser()
        {
            return new MSpecParser();
        }

        [Fact]
        public void ParseAndMerge_NoExisting_BehavesLikeParse()
        {
            MSpecParser parser = NewParser();
            MSpecFile file = parser.ParseAndMerge(FileA);

            ComplexTypeDefinition single = Assert.Single(file.Types);
            Assert.Equal("TypeA", single.Name);
        }

        [Fact]
        public void ParseAndMerge_TwoFiles_UnionsTypesInOrder()
        {
            MSpecParser parser = NewParser();
            MSpecFile first = parser.ParseAndMerge(FileA);
            MSpecFile merged = parser.ParseAndMerge(FileB, first);

            Assert.Equal(2, merged.Types.Count);
            Assert.Equal("TypeA", merged.Types[0].Name);
            Assert.Equal("TypeB", merged.Types[1].Name);
        }

        [Fact]
        public void ParseAndMerge_DuplicateTypeName_Throws()
        {
            MSpecParser parser = NewParser();
            MSpecFile first = parser.ParseAndMerge(FileA);

            MSpecParseException ex = Assert.Throws<MSpecParseException>(() => parser.ParseAndMerge(FileA2, first));
            Assert.Contains("TypeA", ex.Message);
        }

        [Fact]
        public void ParseAndMerge_Constants_AppendAndDuplicateThrows()
        {
            const string constsA = "[constants\n    [const uint 16 portA 502]\n]\n[type TypeA\n    [simple uint 8 x]\n]";
            const string constsB = "[constants\n    [const uint 16 portB 102]\n]\n[type TypeB\n    [simple uint 8 x]\n]";
            const string constsDup = "[constants\n    [const uint 16 portA 999]\n]";

            MSpecParser parser = NewParser();
            MSpecFile first = parser.ParseAndMerge(constsA);
            MSpecFile merged = parser.ParseAndMerge(constsB, first);

            Assert.NotNull(merged.Constants);
            Assert.Equal(2, merged.Constants!.Constants.Count);

            Assert.Throws<MSpecParseException>(() => parser.ParseAndMerge(constsDup, merged));
        }

        [Fact]
        public void ParseAndMerge_Globals_Append()
        {
            const string globalsA = "[globals\n    [virtual uint 8 stateA '1']\n]\n[type TypeA\n    [simple uint 8 x]\n]";
            const string globalsB = "[globals\n    [virtual uint 8 stateB '2']\n]\n[type TypeB\n    [simple uint 8 x]\n]";

            MSpecParser parser = NewParser();
            MSpecFile first = parser.ParseAndMerge(globalsA);
            MSpecFile merged = parser.ParseAndMerge(globalsB, first);

            Assert.Equal(2, merged.Globals.Count);
            // The merged file owns fresh lists; the inputs stay untouched.
            Assert.Single(first.Globals);
        }

        [Fact]
        public void ParseAndMerge_Context_Append()
        {
            const string contextA = "[context\n    [virtual uint 8 ctxA '1']\n]\n[type TypeA\n    [simple uint 8 x]\n]";
            const string contextB = "[context\n    [virtual uint 8 ctxB '2']\n]\n[type TypeB\n    [simple uint 8 x]\n]";

            MSpecParser parser = NewParser();
            MSpecFile first = parser.ParseAndMerge(contextA);
            MSpecFile merged = parser.ParseAndMerge(contextB, first);

            Assert.Equal(2, merged.Context.Count);
            Assert.Single(first.Context);
        }

        [Fact]
        public void ParseAll_MergesSourcesInOrder()
        {
            const string consts = "[constants\n    [const uint 16 portA 502]\n]";
            MSpecParser parser = NewParser();

            MSpecFile merged = parser.ParseAll(consts, FileA, FileB);

            Assert.Equal(2, merged.Types.Count);
            Assert.Equal("TypeA", merged.Types[0].Name);
            Assert.Equal("TypeB", merged.Types[1].Name);
            Assert.NotNull(merged.Constants);
            Assert.Single(merged.Constants!.Constants);
        }

        [Fact]
        public void ParseAll_EmptySources_Throws()
        {
            MSpecParser parser = NewParser();

            Assert.Throws<ArgumentException>(() => parser.ParseAll());
        }

        [Fact]
        public void ParseAndMerge_DoesNotMutateExisting()
        {
            MSpecParser parser = NewParser();
            MSpecFile first = parser.ParseAndMerge(FileA);
            int before = first.Types.Count;

            parser.ParseAndMerge(FileB, first);

            // Existing AST must stay untouched (merge returns a new file).
            Assert.Equal(before, first.Types.Count);
        }
    }
}
