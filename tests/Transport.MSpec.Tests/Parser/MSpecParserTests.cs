using Transport.MSpec.Ast;
using Transport.MSpec.Parser;

namespace Transport.MSpec.Tests.Parser
{

    public class MSpecParserTests
    {
        [Fact]
        public void Parse_EmptyInput_ReturnsEmptyFile()
        {
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse("");
            Assert.NotNull(file);
            Assert.Empty(file.Types);
        }

        [Fact]
        public void Parse_ConstantsDefinition_ParsesCorrectly()
        {
            string input = "[constants\n    [const uint 16 modbusTcpDefaultPort 502]\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            Assert.NotNull(file.Constants);
            Assert.Single(file.Constants.Constants);
            Assert.Equal("modbusTcpDefaultPort", file.Constants.Constants[0].Name);
        }

        [Fact]
        public void Parse_EnumDefinition_ParsesCorrectly()
        {
            string input = "[enum uint 8 ModbusErrorCode\n    ['1' ILLEGAL_FUNCTION]\n    ['2' ILLEGAL_DATA_ADDRESS]\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            Assert.Single(file.Types);
            EnumDefinition enumDef = Assert.IsType<EnumDefinition>(file.Types[0]);
            Assert.Equal("ModbusErrorCode", enumDef.Name);
            Assert.Equal(2, enumDef.Values.Count);
            Assert.Equal("ILLEGAL_FUNCTION", enumDef.Values[0].Name);
            Assert.Equal("ILLEGAL_DATA_ADDRESS", enumDef.Values[1].Name);
        }

        [Fact]
        public void Parse_TypeDefinition_ParsesCorrectly()
        {
            string input = "[type ModbusPDUReadFileRecordRequestItem\n    [simple uint 8 referenceType]\n    [simple uint 16 fileNumber]\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            Assert.Single(file.Types);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            Assert.Equal("ModbusPDUReadFileRecordRequestItem", typeDef.Name);
            Assert.Equal(2, typeDef.Fields.Count);
            SimpleField sf = Assert.IsType<SimpleField>(typeDef.Fields[0]);
            Assert.Equal("referenceType", sf.Name);
        }

        [Fact]
        public void Parse_TypeWithParameters_ParsesCorrectly()
        {
            string input = "[type MyType(uint 8 param1, bit param2)\n    [simple uint 8 field1]\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            Assert.Equal("MyType", typeDef.Name);
            Assert.Equal(2, typeDef.Parameters.Count);
            Assert.Equal("param1", typeDef.Parameters[0].Name);
            Assert.Equal("param2", typeDef.Parameters[1].Name);
        }

        [Fact]
        public void Parse_DiscriminatedType_ParsesCorrectly()
        {
            string input = "[discriminatedType ModbusPDU(bit response)\n    [discriminator bit errorFlag]\n    [typeSwitch errorFlag\n        ['true' ModbusPDUError\n            [simple uint 8 exceptionCode]\n        ]\n    ]\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            DiscriminatedTypeDefinition dtd = Assert.IsType<DiscriminatedTypeDefinition>(file.Types[0]);
            Assert.Equal("ModbusPDU", dtd.Name);
            Assert.Single(dtd.Parameters);
            Assert.Equal("response", dtd.Parameters[0].Name);
            Assert.Equal(2, dtd.Fields.Count);
            Assert.IsType<DiscriminatorField>(dtd.Fields[0]);
            Assert.IsType<TypeSwitchField>(dtd.Fields[1]);
        }

        [Fact]
        public void Parse_SimpleField_ParsesCorrectly()
        {
            string input = "[type T\n    [simple uint 16 myField]\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            SimpleField sf = Assert.IsType<SimpleField>(typeDef.Fields[0]);
            Assert.Equal("myField", sf.Name);
            Assert.Equal("uint", sf.Type.DataType!.Base);
            Assert.Equal(16, sf.Type.DataType.Size);
        }

        [Fact]
        public void Parse_ConstField_ParsesCorrectly()
        {
            string input = "[type T\n    [const uint 16 protocolIdentifier 0x0000]\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            ConstField cf = Assert.IsType<ConstField>(typeDef.Fields[0]);
            Assert.Equal("protocolIdentifier", cf.Name);
        }

        [Fact]
        public void Parse_ImplicitField_ParsesCorrectly()
        {
            string input = "[type T\n    [implicit uint 8 byteCount 'COUNT(value)']\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            ImplicitField imf = Assert.IsType<ImplicitField>(typeDef.Fields[0]);
            Assert.Equal("byteCount", imf.Name);
            Assert.IsType<FunctionCallExpression>(imf.SerializeExpression);
        }

        [Fact]
        public void Parse_ArrayField_ParsesCorrectly()
        {
            string input = "[type T\n    [array byte value count 'byteCount']\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            ArrayField af = Assert.IsType<ArrayField>(typeDef.Fields[0]);
            Assert.Equal("value", af.Name);
            Assert.Equal("count", af.LoopType);
        }

        [Fact]
        public void Parse_OptionalField_ParsesCorrectly()
        {
            string input = "[type T\n    [optional uint 8 myField 'condition']\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            OptionalField of = Assert.IsType<OptionalField>(typeDef.Fields[0]);
            Assert.Equal("myField", of.Name);
            Assert.NotNull(of.Condition);
        }

        [Fact]
        public void Parse_TypeSwitch_MultipleDiscriminators()
        {
            string input = "[discriminatedType T(bit a, bit b)\n    [discriminator bit a]\n    [discriminator bit b]\n    [typeSwitch a,b\n        ['true','false' CaseA\n            [simple uint 8 val]\n        ]\n    ]\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            DiscriminatedTypeDefinition dtd = Assert.IsType<DiscriminatedTypeDefinition>(file.Types[0]);
            TypeSwitchField ts = dtd.Fields.OfType<TypeSwitchField>().First();
            Assert.Equal(2, ts.Discriminators.Count);
            Assert.Single(ts.Cases);
            Assert.Equal(2, ts.Cases[0].DiscriminatorValues.Count);
        }

        [Fact]
        public void Parse_ComplexTypeReference_ParsesCorrectly()
        {
            string input = "[type T\n    [simple ModbusPDU('response') pdu]\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            SimpleField sf = Assert.IsType<SimpleField>(typeDef.Fields[0]);
            Assert.True(sf.Type.IsComplex);
            Assert.Equal("ModbusPDU", sf.Type.ComplexTypeName);
            Assert.Single(sf.Type.Parameters);
        }

        [Fact]
        public void Parse_Attributes_ParsesCorrectly()
        {
            string input = "[discriminatedType ModbusADU(DriverType driverType, bit response) byteOrder='BIG_ENDIAN'\n    [simple uint 8 field]\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            DiscriminatedTypeDefinition dtd = Assert.IsType<DiscriminatedTypeDefinition>(file.Types[0]);
            Assert.Single(dtd.Attributes);
            Assert.Equal("byteOrder", dtd.Attributes[0].Name);
        }

        [Fact]
        public void Parse_ReservedField_ParsesCorrectly()
        {
            string input = "[type T\n    [reserved uint 15 '0x0000']\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            ReservedField rf = Assert.IsType<ReservedField>(typeDef.Fields[0]);
            Assert.Equal("uint", rf.Type.Base);
            Assert.Equal(15, rf.Type.Size);
        }

        [Fact]
        public void Parse_ChecksumField_ParsesCorrectly()
        {
            string input = "[type T\n    [checksum uint 16 crc 'STATIC_CALL(\"rtuCrcCheck\", address, pdu)']\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            ChecksumField chf = Assert.IsType<ChecksumField>(typeDef.Fields[0]);
            Assert.Equal("crc", chf.Name);
        }

        [Fact]
        public void Parse_VirtualField_ParsesCorrectly()
        {
            string input = "[type T\n    [virtual uint 8 myVirtual 'someExpression']\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            VirtualField vf = Assert.IsType<VirtualField>(typeDef.Fields[0]);
            Assert.Equal("myVirtual", vf.Name);
        }

        [Fact]
        public void Parse_DataIoDefinition_ParsesCorrectly()
        {
            string input = "[dataIo DataItem(ModbusDataType dataType, uint 16 numberOfValues, bit bigEndian)\n    [typeSwitch dataType,numberOfValues,bigEndian\n        ['BOOL','1','true' BOOL\n            [simple bit value]\n        ]\n    ]\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            DataIoDefinition dio = Assert.IsType<DataIoDefinition>(file.Types[0]);
            Assert.Equal("DataItem", dio.Name);
            Assert.Equal(3, dio.Parameters.Count);
            Assert.NotNull(dio.TypeSwitch);
        }

        [Fact]
        public void Parse_ModbusMspec_ParsesWithoutError()
        {
            string content = MspecResourceProvider.ReadModbusMspec();
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(content);
            Assert.NotNull(file);
            Assert.NotNull(file.Constants);
            Assert.True(file.Types.Count > 5);
        }

        [Fact]
        public void Parse_ExpressionPrecedence_ParsesCorrectly()
        {
            string input = "[type T\n    [implicit uint 8 val '1 + 2 * 3']\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            ImplicitField imf = Assert.IsType<ImplicitField>(typeDef.Fields[0]);
            BinaryExpression binExpr = Assert.IsType<BinaryExpression>(imf.SerializeExpression);
            Assert.Equal("+", binExpr.Operator);
        }

        [Fact]
        public void Parse_ConditionalExpression_ParsesCorrectly()
        {
            string input = "[type T\n    [implicit uint 8 val 'a ? b : c']\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            ImplicitField imf = Assert.IsType<ImplicitField>(typeDef.Fields[0]);
            Assert.IsType<ConditionalExpression>(imf.SerializeExpression);
        }

        // ===== 2+.0 parser hardening regression tests (PLC4X parity) =====

        [Fact]
        public void Parse_HyphenSubtractionInExpression_ParsesAsBinaryMinus()
        {
            // Cluster 1: 'apduLength-2' must parse as BinaryExpression(-), not a glued identifier.
            string input = "[type T\n    [implicit uint 8 val 'apduLength-2']\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            ImplicitField imf = Assert.IsType<ImplicitField>(typeDef.Fields[0]);
            BinaryExpression binExpr = Assert.IsType<BinaryExpression>(imf.SerializeExpression);
            Assert.Equal("-", binExpr.Operator);
            Assert.Equal("apduLength", Assert.IsType<IdentifierExpression>(binExpr.Left).Name);
            Assert.Equal(2L, Assert.IsType<LiteralExpression>(binExpr.Right).Value);
        }

        [Fact]
        public void Parse_HyphenSubtractionInArrayCount_ParsesNestedTernaryShape()
        {
            // Cluster 1 hard-fail shape: an array count mixing '-' with a nested ternary:
            // '(commandTypeContainer.numBytes-((x)?(3):(2)))'
            string input = "[type T\n    [array uint 8 items count '(container.numBytes-((flag)?(3):(2)))']\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            ArrayField arr = Assert.IsType<ArrayField>(typeDef.Fields[0]);
            GroupedExpression grp = Assert.IsType<GroupedExpression>(arr.LoopExpression);
            Assert.IsType<BinaryExpression>(grp.Inner);
        }

        [Fact]
        public void Parse_EnumFieldInsideTypeBody_ParsesAsField()
        {
            // Cluster 3 (test.mspec:46): [enum ...] inside a [type] body is an enumField,
            // not a nested type definition.
            string input = "[type FieldTypeTest\n    [enum EnumTypeParameters enumField intType]\n    [simple uint 8 x]\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            Assert.Single(file.Types);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            Assert.Equal(2, typeDef.Fields.Count);
            EnumField enumField = Assert.IsType<EnumField>(typeDef.Fields[0]);
            Assert.Equal("enumField", enumField.Name);
        }

        [Fact]
        public void Parse_TrailingGarbage_ThrowsParseException()
        {
            // Cluster 5: parity with upstream 'file : ... EOF' — trailing tokens are an error.
            string input = "[type T\n    [simple uint 8 x]\n]\ngarbage";
            MSpecParser parser = new MSpecParser();
            Assert.Throws<MSpecParseException>(() => parser.Parse(input));
        }

        [Theory]
        [InlineData("'a || b && c'", "||", "&&")]   // && binds tighter than ||
        [InlineData("'a && b & c'", "&", "&&")]     // && binds tighter than &
        [InlineData("'a & b || c'", "||", "&")]     // & binds tighter than ||
        [InlineData("'a | b || c'", "|", "||")]     // | is loosest; || tighter than |
        [InlineData("'2 * 3 ^ 4'", "*", "^")]       // ^ (power) binds tighter than *
        public void Parse_OperatorPrecedence_MatchesPlc4xExpressionGrammar(string expr, string rootOp, string nestedOp)
        {
            // Cluster 6: exact upstream Expression.g4 ladder (loosest→tightest):
            // ?: | || & && ==/!= comparisons shifts +/- */// ^ (right-assoc) unary
            string input = $"[type T\n    [implicit uint 8 val {expr}]\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            ImplicitField imf = Assert.IsType<ImplicitField>(typeDef.Fields[0]);
            BinaryExpression root = Assert.IsType<BinaryExpression>(imf.SerializeExpression);
            Assert.Equal(rootOp, root.Operator);
            BinaryExpression? nested = root.Operator == rootOp
                ? (root.Left is BinaryExpression lb && lb.Operator == nestedOp ? lb
                    : root.Right is BinaryExpression rb && rb.Operator == nestedOp ? rb
                    : null)
                : null;
            Assert.NotNull(nested);
        }

        [Fact]
        public void Parse_PowerOperator_RightAssociative()
        {
            // Upstream: <assoc=right> expression '^' expression
            string input = "[type T\n    [implicit uint 8 val '2 ^ 3 ^ 2']\n]";
            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(input);
            TypeDefinition typeDef = Assert.IsType<TypeDefinition>(file.Types[0]);
            ImplicitField imf = Assert.IsType<ImplicitField>(typeDef.Fields[0]);
            BinaryExpression root = Assert.IsType<BinaryExpression>(imf.SerializeExpression);
            Assert.Equal("^", root.Operator);
            BinaryExpression right = Assert.IsType<BinaryExpression>(root.Right);
            Assert.Equal("^", right.Operator);
        }
    }
}
