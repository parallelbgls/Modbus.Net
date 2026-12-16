using Transport.MSpec.Ast;
using Transport.MSpec.Parser;
using Transport.MSpec.Runtime;

namespace Transport.MSpec.Tests.Parser
{
    /// <summary>
    /// type-level attribute inheritance (upstream getCuratedAttributes parity).
    ///
    /// Upstream MessageFormatListener keeps a batchSetAttributes stack:
    ///  - enterComplexType pushes the TYPE's attributes (:195-205)
    ///  - enterBatchSetDefinition pushes (parent scope + batchSet's own) (:286-300)
    ///  - every field's curated attributes = stack top (inherited) overridden by
    ///    the field's own attributes (getCuratedAttributes :1014-1041)
    ///
    /// mspec 1.0 relies on this: a type may declare a shared attribute once on the
    /// header instead of on every field; the parser must propagate it onto each
    /// field's curated attribute list.
    ///
    /// Transport deviation overturned by this suite: the hand-written parser used to
    /// DROP batchSet attributes (documented in MSpecParser header :27-29); upstream
    /// merges them into the contained fields, and now so does the ANTLR mapper.
    /// </summary>
    public class AttributeInheritanceParserTests
    {
        private static string AttrValue(Ast.Attribute attr)
        {
            MSpecExpressionEvaluator evaluator = new MSpecExpressionEvaluator(new Dictionary<string, object>());
            return evaluator.EvaluateAsString(attr.Value);
        }

        private static Ast.Attribute? Find(IEnumerable<Ast.Attribute> attrs, string name)
        {
            return attrs.FirstOrDefault(a => a.Name == name);
        }

        [Fact]
        public void TypeLevelEncoding_InheritedByPlainFields()
        {
            // Type-header encoding shape: encoding moved to the type header (mspec 1.0).
            string input = """
                [discriminatedType Msg(uint 24 revision) encoding='"ASCII"'
                    [implicit uint 32 length 'lengthInBytes - 1']
                    [simple   uint 16 mid]
                ]
                """;
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);

            DiscriminatedTypeDefinition dtd = Assert.IsType<DiscriminatedTypeDefinition>(file.Types[0]);
            foreach (FieldDefinition field in dtd.Fields)
            {
                Ast.Attribute? encoding = Find(field.Attributes, "encoding");
                Assert.NotNull(encoding);
                Assert.Equal("ASCII", AttrValue(encoding!));
            }
        }

        [Fact]
        public void FieldAttribute_OverridesTypeLevel()
        {
            // Field-local encoding wins over the inherited one (upstream :1020-1030).
            string input = """
                [type Msg encoding='"ASCII"'
                    [simple uint 16 asciiField]
                    [simple uint 8  binField encoding='"unsigned-binary"']
                ]
                """;
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);

            TypeDefinition td = Assert.IsType<TypeDefinition>(file.Types[0]);
            Assert.Equal("ASCII", AttrValue(Find(td.Fields[0].Attributes, "encoding")!));
            Assert.Equal("unsigned-binary", AttrValue(Find(td.Fields[1].Attributes, "encoding")!));
            // exactly one encoding attribute per field — override, not duplication
            Assert.Single(td.Fields[1].Attributes, a => a.Name == "encoding");
        }

        [Fact]
        public void TypeLevelAttributes_DoNotLeakAcrossTypes()
        {
            // Scope discipline: the second type has no attributes of its own.
            string input = """
                [type A encoding='"ASCII"'
                    [simple uint 8 x]
                ]
                [type B
                    [simple uint 8 y]
                ]
                """;
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);

            TypeDefinition a = Assert.IsType<TypeDefinition>(file.Types[0]);
            TypeDefinition b = Assert.IsType<TypeDefinition>(file.Types[1]);
            Assert.NotNull(Find(a.Fields[0].Attributes, "encoding"));
            Assert.Null(Find(b.Fields[0].Attributes, "encoding"));
            Assert.Empty(b.Fields[0].Attributes);
        }

        [Fact]
        public void CaseFields_InheritTypeAttributes()
        {
            // typeSwitch case bodies sit inside the type scope (upstream
            // enterCaseStatement pushes NO attribute scope — fields read the
            // enclosing type's stack top).
            string input = """
                [discriminatedType Msg encoding='"ASCII"'
                    [discriminator uint 8 kind]
                    [typeSwitch kind
                        ['1' *One
                            [simple uint 16 value]
                        ]
                    ]
                ]
                """;
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);

            DiscriminatedTypeDefinition dtd = Assert.IsType<DiscriminatedTypeDefinition>(file.Types[0]);
            TypeSwitchField ts = Assert.IsType<TypeSwitchField>(dtd.Fields[1]);
            FieldDefinition caseField = Assert.Single(ts.Cases[0].Fields);
            Assert.Equal("ASCII", AttrValue(Find(caseField.Attributes, "encoding")!));
        }

        [Fact]
        public void BatchSetAttributes_MergedIntoContainedFields()
        {
            // Upstream behaviour (deviation overturned): batchSet attributes are
            // merged into the contained fields, on top of the type-level scope.
            // Upstream corpus files use this shape in production.
            string input = """
                [type Msg byteOrder='"BIG_ENDIAN"'
                    [batchSet encoding='"ASCII"'
                        [simple uint 8 a]
                        [simple uint 8 b]
                    ]
                    [simple uint 8 c]
                ]
                """;
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);

            TypeDefinition td = Assert.IsType<TypeDefinition>(file.Types[0]);
            // batchSet body is inlined: a, b, c
            Assert.Equal(3, td.Fields.Count);

            // a/b: type-level byteOrder + batchSet encoding
            foreach (FieldDefinition inner in td.Fields.Take(2))
            {
                Assert.Equal("BIG_ENDIAN", AttrValue(Find(inner.Attributes, "byteOrder")!));
                Assert.Equal("ASCII", AttrValue(Find(inner.Attributes, "encoding")!));
            }
            // c: outside the batchSet — type-level only, no encoding
            Assert.Equal("BIG_ENDIAN", AttrValue(Find(td.Fields[2].Attributes, "byteOrder")!));
            Assert.Null(Find(td.Fields[2].Attributes, "encoding"));
        }

        [Fact]
        public void BatchSetInCase_MergesBothScopes()
        {
            // type-level + case-nested batchSet combined.
            string input = """
                [discriminatedType Msg encoding='"ASCII"'
                    [discriminator uint 8 kind]
                    [typeSwitch kind
                        ['1' *One
                            [batchSet byteOrder='"LITTLE_ENDIAN"'
                                [simple uint 16 v]
                            ]
                        ]
                    ]
                ]
                """;
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);

            DiscriminatedTypeDefinition dtd = Assert.IsType<DiscriminatedTypeDefinition>(file.Types[0]);
            TypeSwitchField ts = Assert.IsType<TypeSwitchField>(dtd.Fields[1]);
            FieldDefinition v = Assert.Single(ts.Cases[0].Fields);
            Assert.Equal("ASCII", AttrValue(Find(v.Attributes, "encoding")!));
            Assert.Equal("LITTLE_ENDIAN", AttrValue(Find(v.Attributes, "byteOrder")!));
        }

        [Fact]
        public void EnumDefinition_KeepsOwnAttributes_Unaffected()
        {
            // Regression: enum type-level attributes stay on the EnumDefinition;
            // enum values are not fields and gain nothing.
            string input = """
                [enum uint 32 Mid encoding='"ASCII"'
                    ['1' Start]
                    ['2' Stop]
                ]
                """;
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);

            EnumDefinition enumDef = Assert.IsType<EnumDefinition>(file.Types[0]);
            Assert.Equal("ASCII", AttrValue(Find(enumDef.Attributes, "encoding")!));
            Assert.Equal(2, enumDef.Values.Count);
        }
    }
}
