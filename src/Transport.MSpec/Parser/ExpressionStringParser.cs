using System.Globalization;
using Antlr4.Runtime;
using Transport.MSpec.Ast;
using Transport.MSpec.Generated;

namespace Transport.MSpec.Parser
{
    /// <summary>
    /// ANTLR-driven mspec expression parser (upstream
    /// <c>ExpressionStringParser</c> parity, Transport flavor). Parses a bare
    /// expression string (outer ticks already stripped by the caller — upstream's
    /// <c>getExprString</c> does the same) through the Expression.g4 grammar and
    /// maps the parse tree onto Transport's existing <see cref="Expression"/> AST
    /// (the evaluator and every engine call site stay untouched;
    /// only the string-to-AST layer changes).
    ///
    /// Mapping decisions documented per method; shapes replicate the hand-written
    /// parser exactly so the differential pass can compare node-for-node.
    /// </summary>
    public class ExpressionStringParser
    {
        /// <summary>
        /// Parse <paramref name="source"/> into the Transport expression AST.
        /// </summary>
        /// <exception cref="MSpecParseException">Any lexer or parser syntax error.</exception>
        public Expression Parse(string source)
        {
            ExpressionLexer lexer = new ExpressionLexer(CharStreams.fromString(source));
            lexer.RemoveErrorListeners();
            lexer.AddErrorListener(ThrowingLexerErrorListener.Instance);

            CommonTokenStream tokens = new CommonTokenStream(lexer);

            ExpressionParser parser = new ExpressionParser(tokens);
            parser.RemoveErrorListeners();
            parser.AddErrorListener(ThrowingParserErrorListener.Instance);

            ExpressionParser.ExpressionStringContext tree = parser.expressionString();
            return new ExpressionAstVisitor().Visit(tree);
        }

        private sealed class ExpressionAstVisitor : ExpressionBaseVisitor<Expression>
        {
            public override Expression VisitExpressionString(ExpressionParser.ExpressionStringContext context)
            {
                return Visit(context.expression());
            }

            public override Expression VisitNumberExpression(ExpressionParser.NumberExpressionContext context)
            {
                string text = context.Number().GetText();
                if (text.Contains('.'))
                {
                    return new LiteralExpression
                    {
                        Value = double.Parse(text, CultureInfo.InvariantCulture),
                        Kind = LiteralKind.Float
                    };
                }

                return new LiteralExpression
                {
                    Value = long.Parse(text, CultureInfo.InvariantCulture),
                    Kind = LiteralKind.Integer
                };
            }

            public override Expression VisitHexExpression(ExpressionParser.HexExpressionContext context)
            {
                string text = context.HexExpression().GetText();
                return new LiteralExpression
                {
                    Value = Convert.ToInt64(text[2..], 16),
                    Kind = LiteralKind.Hex
                };
            }

            public override Expression VisitBoolExpression(ExpressionParser.BoolExpressionContext context)
            {
                return new LiteralExpression
                {
                    Value = context.Bool().GetText() == "true",
                    Kind = LiteralKind.Boolean
                };
            }

            public override Expression VisitNullExpression(ExpressionParser.NullExpressionContext context)
            {
                // Hand-written parity: "null" lexes as an identifier there and the
                // evaluator special-cases IdentifierExpression "null" — keep the shape.
                return new IdentifierExpression { Name = "null" };
            }

            public override Expression VisitStringExpression(ExpressionParser.StringExpressionContext context)
            {
                string text = context.String().GetText();
                // Hand-written parity: quotes stripped, content kept raw (no unescaping).
                string content = text.Length >= 2 ? text[1..^1] : text;
                Expression node = new LiteralExpression { Value = content, Kind = LiteralKind.String };
                if (context.indexes() is not null)
                {
                    node = FoldIndexes(node, context.indexes());
                }

                return node;
            }

            public override Expression VisitExpressionExpression(ExpressionParser.ExpressionExpressionContext context)
            {
                Expression node = new GroupedExpression { Inner = Visit(context.expression()) };
                if (context.indexes() is not null)
                {
                    node = FoldIndexes(node, context.indexes());
                }

                return node;
            }

            public override Expression VisitUnaryMinusExpression(ExpressionParser.UnaryMinusExpressionContext context)
            {
                return new UnaryExpression { Operator = "-", Operand = Visit(context.expression()) };
            }

            public override Expression VisitNotExpression(ExpressionParser.NotExpressionContext context)
            {
                return new UnaryExpression { Operator = "!", Operand = Visit(context.expression()) };
            }

            public override Expression VisitPowerExpression(ExpressionParser.PowerExpressionContext context)
            {
                // Right-associativity comes from the grammar (<assoc=right>); the tree
                // is already right-leaning, so a plain reflection preserves it.
                return MakeBinary(context.expression(0), "^", context.expression(1));
            }

            public override Expression VisitMultExpression(ExpressionParser.MultExpressionContext context)
            {
                return MakeBinary(context.expression(0), context.op.Text, context.expression(1));
            }

            public override Expression VisitAddExpression(ExpressionParser.AddExpressionContext context)
            {
                return MakeBinary(context.expression(0), context.op.Text, context.expression(1));
            }

            public override Expression VisitBitShiftExpression(ExpressionParser.BitShiftExpressionContext context)
            {
                return MakeBinary(context.expression(0), context.op.Text, context.expression(1));
            }

            public override Expression VisitCompExpression(ExpressionParser.CompExpressionContext context)
            {
                return MakeBinary(context.expression(0), context.op.Text, context.expression(1));
            }

            public override Expression VisitEqExpression(ExpressionParser.EqExpressionContext context)
            {
                return MakeBinary(context.expression(0), context.op.Text, context.expression(1));
            }

            public override Expression VisitAndExpression(ExpressionParser.AndExpressionContext context)
            {
                return MakeBinary(context.expression(0), "&&", context.expression(1));
            }

            public override Expression VisitBitAndExpression(ExpressionParser.BitAndExpressionContext context)
            {
                return MakeBinary(context.expression(0), "&", context.expression(1));
            }

            public override Expression VisitOrExpression(ExpressionParser.OrExpressionContext context)
            {
                return MakeBinary(context.expression(0), "||", context.expression(1));
            }

            public override Expression VisitBitOrExpression(ExpressionParser.BitOrExpressionContext context)
            {
                return MakeBinary(context.expression(0), "|", context.expression(1));
            }

            public override Expression VisitIfExpression(ExpressionParser.IfExpressionContext context)
            {
                return new ConditionalExpression
                {
                    Condition = Visit(context.expression(0)),
                    TrueExpression = Visit(context.expression(1)),
                    FalseExpression = Visit(context.expression(2))
                };
            }

            public override Expression VisitIdentifierExpression(ExpressionParser.IdentifierExpressionContext context)
            {
                return Visit(context.identifierSegment());
            }

            public override Expression VisitIdentifierSegment(ExpressionParser.IdentifierSegmentContext context)
            {
                Expression node = BuildSegmentOwn(context);
                if (context.rest is not null)
                {
                    node = AppendChain(node, context.rest.identifierSegment());
                }

                return node;
            }

            private Expression MakeBinary(ExpressionParser.ExpressionContext left, string op, ExpressionParser.ExpressionContext right)
            {
                return new BinaryExpression
                {
                    Left = Visit(left),
                    Operator = op,
                    Right = Visit(right)
                };
            }

            /// <summary>
            /// The segment's own node: base identifier + call arguments + indexes.
            /// </summary>
            private Expression BuildSegmentOwn(ExpressionParser.IdentifierSegmentContext segment)
            {
                string name = segment.name.Text;

                // MSpec.g4 parity: count/length/terminated are expression keywords
                // (ARRAY_LOOP_TYPE); the standalone Expression.g4 lexes them as plain
                // identifiers. Restore the keyword shape for a bare segment
                // (corpus form: count 'length').
                if (segment.args is null && segment.index is null && segment.rest is null &&
                    name is "count" or "length" or "terminated")
                {
                    return new ArrayLoopTypeExpression { Value = name };
                }

                Expression node = new IdentifierExpression { Name = name };

                if (segment.args is not null)
                {
                    List<Expression> arguments = segment.args.arguments().expression()
                        .Select(argument => Visit(argument))
                        .ToList();

                    // Hand-written parity: CAST(target, TypeName) is a cast, not a call.
                    // Both type-name forms are accepted — the corpus form (quoted string,
                    // present throughout the corpus) and the upstream-test form (bare identifier).
                    if (arguments.Count == 2 && string.Equals(name, "CAST", StringComparison.OrdinalIgnoreCase))
                    {
                        node = new CastExpression
                        {
                            Target = arguments[0],
                            TypeName = ExtractCastTypeName(arguments[1])
                        };
                    }
                    else
                    {
                        node = new FunctionCallExpression { Name = name, Arguments = arguments };
                    }
                }

                if (segment.index is not null)
                {
                    node = FoldIndexes(node, segment.index.indexes());
                }

                return node;
            }

            /// <summary>
            /// A dotted continuation (<c>.rest</c>): a plain member access, or — when
            /// the rest segment carries arguments — a <see cref="MemberCallExpression"/>
            /// (an upstream identifierSegment shape the hand-written parser cannot
            /// produce; no bundled mspec uses it, so the node exists for AST parity).
            /// </summary>
            private Expression AppendChain(Expression target, ExpressionParser.IdentifierSegmentContext restSegment)
            {
                Expression node;
                if (restSegment.args is not null)
                {
                    List<Expression> arguments = restSegment.args.arguments().expression()
                        .Select(argument => Visit(argument))
                        .ToList();
                    node = new MemberCallExpression
                    {
                        Target = target,
                        Member = restSegment.name.Text,
                        Arguments = arguments
                    };
                }
                else
                {
                    node = new FieldAccessExpression
                    {
                        Target = target,
                        Member = restSegment.name.Text
                    };
                }

                if (restSegment.index is not null)
                {
                    node = FoldIndexes(node, restSegment.index.indexes());
                }

                if (restSegment.rest is not null)
                {
                    node = AppendChain(node, restSegment.rest.identifierSegment());
                }

                return node;
            }

            /// <summary>
            /// Left-fold over <c>indexes</c> (<c>'[' expression ']'+</c>) into nested
            /// <see cref="ArrayIndexExpression"/> nodes — hand-written postfix shape.
            /// </summary>
            private Expression FoldIndexes(Expression node, ExpressionParser.IndexesContext indexes)
            {
                foreach (ExpressionParser.ExpressionContext indexExpression in indexes.expression())
                {
                    node = new ArrayIndexExpression { Target = node, Index = Visit(indexExpression) };
                }

                return node;
            }

            private static string ExtractCastTypeName(Expression typeArgument)
            {
                if (typeArgument is LiteralExpression { Kind: LiteralKind.String } literal)
                {
                    return (string)literal.Value;
                }

                if (typeArgument is IdentifierExpression identifier)
                {
                    return identifier.Name;
                }

                throw new MSpecParseException($"CAST expects a type name but got {typeArgument.GetType().Name}");
            }
        }

        /// <summary>
        /// Fail-fast on any syntax error (hand-written parity: MSpecParseException),
        /// instead of ANTLR's default error recovery which would silently produce a
        /// partial tree. The C# runtime types listeners by symbol: the lexer emits
        /// int (character) errors, the parser emits IToken errors.
        /// </summary>
        private sealed class ThrowingLexerErrorListener : IAntlrErrorListener<int>
        {
            public static readonly ThrowingLexerErrorListener Instance = new();

            public void SyntaxError(TextWriter output, IRecognizer recognizer, int offendingSymbol, int line, int charPositionInLine, string msg, RecognitionException e)
            {
                throw new MSpecParseException($"Expression lex error at {line}:{charPositionInLine} — {msg}");
            }
        }

        private sealed class ThrowingParserErrorListener : BaseErrorListener
        {
            public static readonly ThrowingParserErrorListener Instance = new();

            public override void SyntaxError(TextWriter output, IRecognizer recognizer, IToken offendingSymbol, int line, int charPositionInLine, string msg, RecognitionException e)
            {
                throw new MSpecParseException($"Expression parse error at {line}:{charPositionInLine} — {msg}");
            }
        }
    }
}
