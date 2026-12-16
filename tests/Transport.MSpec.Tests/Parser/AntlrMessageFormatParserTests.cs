using Transport.MSpec.Ast;
using Transport.MSpec.Parser;

namespace Transport.MSpec.Tests.Parser
{
    /// <summary>
    /// port of the upstream PLC4X MessageFormatParserTest
    /// (code-generation/protocol-base-mspec, MessageFormatParserTest.java,
    /// 4 tests + 149 assertions). Fixtures: UpstreamFixtures/mspec.example{,2,3},
    /// byte-identical copies of the upstream test resources.
    ///
    /// Transport deviations from the upstream assertions (documented — Transport
    /// deliberately implements no TypeContext/consumer semantics):
    ///  - upstream resolves variable literals against the type context
    ///    (DefaultVariableLiteral carries a TypeReference like "a -> A"); the
    ///    Transport AST keeps expression chains as FieldAccessExpression links
    ///    without resolved types, so those sub-assertions become name-chain checks.
    ///  - upstream defaults an enum without a base type to uint 32; the Transport
    ///    EnumDefinition keeps BaseType = null (the engine requires an explicit base
    ///    type for wire reads — the fixture enum D is never decoded).
    ///  - upstream "no unresolved type references" is vacuous here: references stay
    ///    as names and resolve lazily at decode time.
    /// </summary>
    public class AntlrMessageFormatParserTests
    {
        private static MSpecParser NewParser()
        {
            return new MSpecParser();
        }

        private static string ReadFixture(string name)
        {
            return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "UpstreamFixtures", name));
        }

        // Port of upstream parseNull: parse(null) throws.
        [Fact]
        public void Parse_NullSource_Throws()
        {
            MSpecParser sut = NewParser();

            Assert.ThrowsAny<Exception>(() => sut.Parse(null!));
        }

        // Port of upstream parseSomething: mspec.example parses to a non-null context.
        [Fact]
        public void Parse_MspecExample_ProducesFile()
        {
            MSpecParser sut = NewParser();

            MSpecFile file = sut.Parse(ReadFixture("mspec.example"));

            Assert.NotNull(file);
            Assert.NotEmpty(file.Types);
        }

        // Port of upstream parseSomethingElse: mspec.example2 parses to a non-null context.
        [Fact]
        public void Parse_MspecExample2_ProducesFile()
        {
            MSpecParser sut = NewParser();

            MSpecFile file = sut.Parse(ReadFixture("mspec.example2"));

            Assert.NotNull(file);
            Assert.NotEmpty(file.Types);
        }

        // Port of upstream parseNothingElse: mspec.example3 structural assertions.
        [Fact]
        public void Parse_MspecExample3_StructuralParity()
        {
            MSpecParser sut = NewParser();

            MSpecFile file = sut.Parse(ReadFixture("mspec.example3"));

            // 6 definitions: Root, A, B, C, D (enum), E.
            Assert.Equal(6, file.Types.Count);

            // ---- type A: [simple B b]
            TypeDefinition typeA = RequireType(file, "A");
            SimpleField aField = Assert.IsType<SimpleField>(Assert.Single(typeA.Fields));
            Assert.Equal("b", aField.Name);
            Assert.Equal("B", aField.Type.ComplexTypeName);

            // ---- type B: [simple C c]
            TypeDefinition typeB = RequireType(file, "B");
            SimpleField bField = Assert.IsType<SimpleField>(Assert.Single(typeB.Fields));
            Assert.Equal("c", bField.Name);
            Assert.Equal("C", bField.Type.ComplexTypeName);

            // ---- type C: six fields, mixed simple/virtual, enum reference D
            TypeDefinition typeC = RequireType(file, "C");
            Assert.Equal(6, typeC.Fields.Count);

            SimpleField onlyOne = Assert.IsType<SimpleField>(typeC.Fields[0]);
            Assert.Equal("onlyOneField", onlyOne.Name);
            Assert.Equal("bit", onlyOne.Type.DataType!.Base);

            VirtualField second = Assert.IsType<VirtualField>(typeC.Fields[1]);
            Assert.Equal("secondField", second.Name);
            Assert.Equal("bit", second.Type.DataType!.Base);
            IdentifierExpression secondRef = Assert.IsType<IdentifierExpression>(second.ValueExpression);
            Assert.Equal("onlyOneField", secondRef.Name);

            SimpleField dField = Assert.IsType<SimpleField>(typeC.Fields[2]);
            Assert.Equal("d", dField.Name);
            Assert.Equal("D", dField.Type.ComplexTypeName);

            VirtualField third = Assert.IsType<VirtualField>(typeC.Fields[3]);
            Assert.Equal("thirdField", third.Name);
            Assert.Equal("D", third.Type.ComplexTypeName);
            IdentifierExpression thirdRef = Assert.IsType<IdentifierExpression>(third.ValueExpression);
            Assert.Equal("d", thirdRef.Name);

            SimpleField nothingElse = Assert.IsType<SimpleField>(typeC.Fields[4]);
            Assert.Equal("nothingElseMatters", nothingElse.Name);
            Assert.Equal("uint", nothingElse.Type.DataType!.Base);
            Assert.Equal(8, nothingElse.Type.DataType.Size);

            SimpleField eField = Assert.IsType<SimpleField>(typeC.Fields[5]);
            Assert.Equal("e", eField.Name);
            Assert.Equal("E", eField.Type.ComplexTypeName);
            // TypeReference parameters: 'true' -> boolean literal.
            LiteralExpression eParam = Assert.IsType<LiteralExpression>(Assert.Single(eField.Type.Parameters));
            Assert.Equal(LiteralKind.Boolean, eParam.Kind);
            Assert.Equal(true, eParam.Value);

            // ---- enum D: ['0x1' D], no base type in the fixture.
            EnumDefinition enumD = Assert.IsType<EnumDefinition>(RequireAny(file, "D"));
            Assert.Equal("D", enumD.Name);
            // Upstream defaults this to uint 32; Transport keeps it null (see class doc).
            Assert.Null(enumD.BaseType);
            EnumValue dValue = Assert.Single(enumD.Values);
            Assert.Equal("D", dValue.Name);
            LiteralExpression dExpr = Assert.IsType<LiteralExpression>(dValue.ValueExpression);
            Assert.Equal(LiteralKind.Hex, dExpr.Kind);
            Assert.Equal(0x1L, dExpr.Value);

            // ---- type E(bit aBit): one parser argument, one bit field.
            TypeDefinition typeE = RequireType(file, "E");
            Argument eArgument = Assert.Single(typeE.Parameters);
            Assert.Equal("aBit", eArgument.Name);
            Assert.Equal("bit", eArgument.Type.DataType!.Base);
            SimpleField eOnly = Assert.IsType<SimpleField>(Assert.Single(typeE.Fields));
            Assert.Equal("eField", eOnly.Name);

            // ---- type Root: simple A + four virtuals with dotted chains.
            TypeDefinition root = RequireType(file, "Root");
            Assert.Equal(5, root.Fields.Count);

            SimpleField rootA = Assert.IsType<SimpleField>(root.Fields[0]);
            Assert.Equal("a", rootA.Name);
            Assert.Equal("A", rootA.Type.ComplexTypeName);

            AssertVirtual(root.Fields[1], "doesIt", "uint", 8,
                ["a", "b", "c", "nothingElseMatters"]);
            AssertVirtual(root.Fields[2], "thisNow", "bit", null,
                ["a", "b", "c", "secondField"]);
            AssertVirtual(root.Fields[3], "thisNow2", "bit", null,
                ["a", "b", "c", "thirdField"]);
            AssertVirtual(root.Fields[4], "thisNow3", "bit", null,
                ["a", "b", "c", "e"]);
        }

        private static TypeDefinition RequireType(MSpecFile file, string name)
        {
            return Assert.IsType<TypeDefinition>(RequireAny(file, name));
        }

        private static ComplexTypeDefinition RequireAny(MSpecFile file, string name)
        {
            return Assert.Single(file.Types, t => t.Name == name);
        }

        /// <summary>
        /// Assert a virtual field with a simple data type and a dotted expression
        /// chain (Transport shape for upstream's resolved VariableLiteral chain).
        /// </summary>
        private static void AssertVirtual(FieldDefinition field, string name, string baseType, int? size, string[] dottedPath)
        {
            VirtualField virtualField = Assert.IsType<VirtualField>(field);
            Assert.Equal(name, virtualField.Name);
            Assert.Equal(baseType, virtualField.Type.DataType!.Base);
            if (size is not null)
            {
                Assert.Equal(size, virtualField.Type.DataType.Size);
            }

            Assert.Equal(dottedPath, FlattenChain(virtualField.ValueExpression));
        }

        private static string[] FlattenChain(Expression expression)
        {
            List<string> names = [];
            Expression? current = expression;
            while (current is not null)
            {
                if (current is FieldAccessExpression access)
                {
                    names.Insert(0, access.Member);
                    current = access.Target;
                }
                else if (current is IdentifierExpression identifier)
                {
                    names.Insert(0, identifier.Name);
                    current = null;
                }
                else
                {
                    throw new Xunit.Sdk.XunitException($"Unexpected node {current.GetType().Name} in dotted chain");
                }
            }

            return names.ToArray();
        }
    }
}
