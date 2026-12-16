using Transport.MSpec.Ast;
using Transport.MSpec.Parser;

namespace Transport.MSpec.Tests.Parser
{
    /// <summary>
    /// port of the upstream PLC4X ExpressionStringParserTest
    /// (code-generation/protocol-base-mspec, ExpressionStringParserTest.java).
    ///
    /// Upstream asserts a VariableLiteral(name, args, index, child) term tree; the
    /// Transport flavor asserts the equivalent Transport Expression AST shapes
    /// (ANTLR maps into the existing AST, evaluator untouched).
    /// Upstream constructs the SUT with a no-op type-reference consumer and a type
    /// name; Transport resolves references lazily at runtime, so the
    /// SUT takes no constructor arguments.
    /// </summary>
    public class AntlrExpressionParserTests
    {
        private static Expression Parse(string source)
        {
            return new ExpressionStringParser().Parse(source);
        }

        // Port of upstream parseSimple: "payload.lengthInBytes+4"
        [Fact]
        public void ParseSimple_BinaryOverFieldAccess()
        {
            Expression term = Parse("payload.lengthInBytes+4");

            BinaryExpression binary = Assert.IsType<BinaryExpression>(term);
            Assert.Equal("+", binary.Operator);

            FieldAccessExpression left = Assert.IsType<FieldAccessExpression>(binary.Left);
            Assert.Equal("lengthInBytes", left.Member);
            IdentifierExpression payload = Assert.IsType<IdentifierExpression>(left.Target);
            Assert.Equal("payload", payload.Name);

            LiteralExpression right = Assert.IsType<LiteralExpression>(binary.Right);
            Assert.Equal(LiteralKind.Integer, right.Kind);
            Assert.Equal(4L, right.Value);
        }

        // Port of upstream parseCast: "CAST(parameter,MyParameterUserData).items(hurz)[0]"
        [Fact]
        public void ParseCast_MemberCallAndIndex()
        {
            Expression term = Parse("CAST(parameter,MyParameterUserData).items(hurz)[0]");

            ArrayIndexExpression indexed = Assert.IsType<ArrayIndexExpression>(term);
            LiteralExpression index = Assert.IsType<LiteralExpression>(indexed.Index);
            Assert.Equal(0L, index.Value);

            MemberCallExpression call = Assert.IsType<MemberCallExpression>(indexed.Target);
            Assert.Equal("items", call.Member);
            IdentifierExpression arg = Assert.IsType<IdentifierExpression>(Assert.Single(call.Arguments));
            Assert.Equal("hurz", arg.Name);

            CastExpression cast = Assert.IsType<CastExpression>(call.Target);
            Assert.Equal("MyParameterUserData", cast.TypeName);
            IdentifierExpression parameter = Assert.IsType<IdentifierExpression>(cast.Target);
            Assert.Equal("parameter", parameter.Name);
        }

        // Port of upstream parseDoubleCast:
        // "CAST(CAST(parameter,MyParameterUserData).items(hurz)[0],MyParameterUserDataItemFunctions).cpuFunctionType"
        [Fact]
        public void ParseDoubleCast_NestedCastWithFieldAccess()
        {
            Expression term = Parse("CAST(CAST(parameter,MyParameterUserData).items(hurz)[0],MyParameterUserDataItemFunctions).cpuFunctionType");

            FieldAccessExpression access = Assert.IsType<FieldAccessExpression>(term);
            Assert.Equal("cpuFunctionType", access.Member);

            CastExpression outerCast = Assert.IsType<CastExpression>(access.Target);
            Assert.Equal("MyParameterUserDataItemFunctions", outerCast.TypeName);

            ArrayIndexExpression indexed = Assert.IsType<ArrayIndexExpression>(outerCast.Target);
            LiteralExpression index = Assert.IsType<LiteralExpression>(indexed.Index);
            Assert.Equal(0L, index.Value);

            MemberCallExpression call = Assert.IsType<MemberCallExpression>(indexed.Target);
            Assert.Equal("items", call.Member);
            IdentifierExpression hurz = Assert.IsType<IdentifierExpression>(Assert.Single(call.Arguments));
            Assert.Equal("hurz", hurz.Name);

            CastExpression innerCast = Assert.IsType<CastExpression>(call.Target);
            Assert.Equal("MyParameterUserData", innerCast.TypeName);
            IdentifierExpression parameter = Assert.IsType<IdentifierExpression>(innerCast.Target);
            Assert.Equal("parameter", parameter.Name);
        }

        // Transport-flavor additions: shapes the hand-written parser produces today,
        // which the ANTLR mapping must reproduce exactly (diff relies on it).

        [Fact]
        public void ParseNull_MapsToIdentifierNull()
        {
            // Hand-written parser: "null" lexes as an identifier; the evaluator
            // special-cases IdentifierExpression "null". Keep the same shape.
            Expression term = Parse("payload != null");

            BinaryExpression binary = Assert.IsType<BinaryExpression>(term);
            Assert.Equal("!=", binary.Operator);
            IdentifierExpression nullId = Assert.IsType<IdentifierExpression>(binary.Right);
            Assert.Equal("null", nullId.Name);
        }

        [Fact]
        public void ParseLoopTypeKeyword_MapsToArrayLoopTypeExpression()
        {
            // MSpec.g4 treats count/length/terminated as keywords inside expressions
            // (ARRAY_LOOP_TYPE alternative); the standalone Expression.g4 sees them as
            // identifiers. The mapping restores the keyword shape (the corpus uses
            // count 'length').
            Expression term = Parse("length");

            ArrayLoopTypeExpression loopType = Assert.IsType<ArrayLoopTypeExpression>(term);
            Assert.Equal("length", loopType.Value);
        }

        [Fact]
        public void ParseCast_QuotedTypeName_CorpusForm()
        {
            // Corpus form: CAST(parameter, "MyParameterReadVarResponse")
            Expression term = Parse("CAST(parameter, \"MyParameterReadVarResponse\")");

            CastExpression cast = Assert.IsType<CastExpression>(term);
            Assert.Equal("MyParameterReadVarResponse", cast.TypeName);
            IdentifierExpression parameter = Assert.IsType<IdentifierExpression>(cast.Target);
            Assert.Equal("parameter", parameter.Name);
        }

        [Fact]
        public void ParsePower_RightAssociative()
        {
            // Expression.g4: <assoc=right> '^' — 2^3^2 groups as 2^(3^2).
            Expression term = Parse("2^3^2");

            BinaryExpression outer = Assert.IsType<BinaryExpression>(term);
            Assert.Equal("^", outer.Operator);
            LiteralExpression two = Assert.IsType<LiteralExpression>(outer.Left);
            Assert.Equal(2L, two.Value);

            BinaryExpression inner = Assert.IsType<BinaryExpression>(outer.Right);
            Assert.Equal("^", inner.Operator);
            Assert.Equal(3L, Assert.IsType<LiteralExpression>(inner.Left).Value);
            Assert.Equal(2L, Assert.IsType<LiteralExpression>(inner.Right).Value);
        }

        [Fact]
        public void ParseOperatorPrecedence_UnusualUpstreamOrdering()
        {
            // Upstream ordering: && binds tighter than &, & tighter than ||, | loosest.
            // a || b && c | d  groups as  (a || (b && c)) | d.
            Expression term = Parse("a || b && c | d");

            BinaryExpression orBit = Assert.IsType<BinaryExpression>(term);
            Assert.Equal("|", orBit.Operator);

            BinaryExpression orOr = Assert.IsType<BinaryExpression>(orBit.Left);
            Assert.Equal("||", orOr.Operator);

            BinaryExpression andAnd = Assert.IsType<BinaryExpression>(orOr.Right);
            Assert.Equal("&&", andAnd.Operator);
        }

        [Fact]
        public void ParseStringLiteral_StripsQuotesKeepsRawContent()
        {
            Expression term = Parse("\"hello\"");

            LiteralExpression literal = Assert.IsType<LiteralExpression>(term);
            Assert.Equal(LiteralKind.String, literal.Kind);
            Assert.Equal("hello", literal.Value);
        }

        [Fact]
        public void ParseHexLiteral()
        {
            Expression term = Parse("0x0B");

            LiteralExpression literal = Assert.IsType<LiteralExpression>(term);
            Assert.Equal(LiteralKind.Hex, literal.Kind);
            Assert.Equal(0x0BL, literal.Value);
        }

        [Fact]
        public void ParseFloatLiteral()
        {
            Expression term = Parse("1.5");

            LiteralExpression literal = Assert.IsType<LiteralExpression>(term);
            Assert.Equal(LiteralKind.Float, literal.Kind);
            Assert.Equal(1.5, literal.Value);
        }

        [Fact]
        public void ParseUnaryOperators()
        {
            Expression negated = Parse("-payload");
            UnaryExpression minus = Assert.IsType<UnaryExpression>(negated);
            Assert.Equal("-", minus.Operator);

            Expression notted = Parse("!done");
            UnaryExpression not = Assert.IsType<UnaryExpression>(notted);
            Assert.Equal("!", not.Operator);
        }

        [Fact]
        public void ParseGrouped_WithIndex()
        {
            Expression term = Parse("(a + b)[0]");

            ArrayIndexExpression indexed = Assert.IsType<ArrayIndexExpression>(term);
            GroupedExpression grouped = Assert.IsType<GroupedExpression>(indexed.Target);
            Assert.IsType<BinaryExpression>(grouped.Inner);
        }

        [Fact]
        public void ParseFunctionCall_NonCast()
        {
            Expression term = Parse("STATIC_CALL(\"compute\", parameter)");

            FunctionCallExpression call = Assert.IsType<FunctionCallExpression>(term);
            Assert.Equal("STATIC_CALL", call.Name);
            Assert.Equal(2, call.Arguments.Count);
        }

        [Fact]
        public void ParseInvalid_ThrowsMSpecParseException()
        {
            Assert.Throws<MSpecParseException>(() => Parse("a +"));
        }
    }
}
