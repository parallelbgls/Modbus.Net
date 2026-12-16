using Transport.MSpec.Ast;
using Transport.MSpec.Runtime;

namespace Transport.MSpec.Tests.Runtime
{

    public class ExpressionEvaluatorTests
    {
        [Fact]
        public void Evaluate_IntegerLiteral_ReturnsValue()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            LiteralExpression expr = new LiteralExpression { Value = 42L, Kind = LiteralKind.Integer };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(42L, result);
        }

        [Fact]
        public void Evaluate_FloatLiteral_ReturnsValue()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            LiteralExpression expr = new LiteralExpression { Value = 3.14, Kind = LiteralKind.Float };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(3.14, result);
        }

        [Fact]
        public void Evaluate_BooleanLiteral_ReturnsValue()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            LiteralExpression expr = new LiteralExpression { Value = true, Kind = LiteralKind.Boolean };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(true, result);
        }

        [Fact]
        public void Evaluate_StringLiteral_ReturnsValue()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            LiteralExpression expr = new LiteralExpression { Value = "hello", Kind = LiteralKind.String };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal("hello", result);
        }

        [Fact]
        public void Evaluate_Identifier_ReturnsVariableValue()
        {
            Dictionary<string, object> vars = new Dictionary<string, object> { ["x"] = 10L };
            MSpecExpressionEvaluator evaluator = new MSpecExpressionEvaluator(vars);
            IdentifierExpression expr = new IdentifierExpression { Name = "x" };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(10L, result);
        }

        [Fact]
        public void Evaluate_Addition_ReturnsSum()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            BinaryExpression expr = new BinaryExpression
            {
                Left = new LiteralExpression { Value = 3L, Kind = LiteralKind.Integer },
                Operator = "+",
                Right = new LiteralExpression { Value = 4L, Kind = LiteralKind.Integer }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(7.0, result);
        }

        [Fact]
        public void Evaluate_Subtraction_ReturnsDifference()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            BinaryExpression expr = new BinaryExpression
            {
                Left = new LiteralExpression { Value = 10L, Kind = LiteralKind.Integer },
                Operator = "-",
                Right = new LiteralExpression { Value = 3L, Kind = LiteralKind.Integer }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(7.0, result);
        }

        [Fact]
        public void Evaluate_Multiplication_ReturnsProduct()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            BinaryExpression expr = new BinaryExpression
            {
                Left = new LiteralExpression { Value = 3L, Kind = LiteralKind.Integer },
                Operator = "*",
                Right = new LiteralExpression { Value = 4L, Kind = LiteralKind.Integer }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(12.0, result);
        }

        [Fact]
        public void Evaluate_Division_ReturnsQuotient()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            BinaryExpression expr = new BinaryExpression
            {
                Left = new LiteralExpression { Value = 12L, Kind = LiteralKind.Integer },
                Operator = "/",
                Right = new LiteralExpression { Value = 4L, Kind = LiteralKind.Integer }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(3.0, result);
        }

        [Fact]
        public void Evaluate_Modulo_ReturnsRemainder()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            BinaryExpression expr = new BinaryExpression
            {
                Left = new LiteralExpression { Value = 10L, Kind = LiteralKind.Integer },
                Operator = "%",
                Right = new LiteralExpression { Value = 3L, Kind = LiteralKind.Integer }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(1.0, result);
        }

        [Fact]
        public void Evaluate_Power_ReturnsResult()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            BinaryExpression expr = new BinaryExpression
            {
                Left = new LiteralExpression { Value = 2L, Kind = LiteralKind.Integer },
                Operator = "^",
                Right = new LiteralExpression { Value = 3L, Kind = LiteralKind.Integer }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(8.0, result);
        }

        [Fact]
        public void Evaluate_EqualEqual_ReturnsBool()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            BinaryExpression expr = new BinaryExpression
            {
                Left = new LiteralExpression { Value = 5L, Kind = LiteralKind.Integer },
                Operator = "==",
                Right = new LiteralExpression { Value = 5L, Kind = LiteralKind.Integer }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(true, result);
        }

        [Fact]
        public void Evaluate_NotEqual_ReturnsBool()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            BinaryExpression expr = new BinaryExpression
            {
                Left = new LiteralExpression { Value = 5L, Kind = LiteralKind.Integer },
                Operator = "!=",
                Right = new LiteralExpression { Value = 3L, Kind = LiteralKind.Integer }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(true, result);
        }

        [Fact]
        public void Evaluate_LogicalAnd_ReturnsBool()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            BinaryExpression expr = new BinaryExpression
            {
                Left = new LiteralExpression { Value = true, Kind = LiteralKind.Boolean },
                Operator = "&&",
                Right = new LiteralExpression { Value = false, Kind = LiteralKind.Boolean }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(false, result);
        }

        [Fact]
        public void Evaluate_LogicalOr_ReturnsBool()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            BinaryExpression expr = new BinaryExpression
            {
                Left = new LiteralExpression { Value = true, Kind = LiteralKind.Boolean },
                Operator = "||",
                Right = new LiteralExpression { Value = false, Kind = LiteralKind.Boolean }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(true, result);
        }

        [Fact]
        public void Evaluate_BitwiseAnd_ReturnsResult()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            BinaryExpression expr = new BinaryExpression
            {
                Left = new LiteralExpression { Value = 0xFFL, Kind = LiteralKind.Integer },
                Operator = "&",
                Right = new LiteralExpression { Value = 0x0FL, Kind = LiteralKind.Integer }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(15.0, Convert.ToDouble(result));
        }

        [Fact]
        public void Evaluate_BitwiseOr_ReturnsResult()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            BinaryExpression expr = new BinaryExpression
            {
                Left = new LiteralExpression { Value = 0xF0L, Kind = LiteralKind.Integer },
                Operator = "|",
                Right = new LiteralExpression { Value = 0x0FL, Kind = LiteralKind.Integer }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(255.0, Convert.ToDouble(result));
        }

        [Fact]
        public void Evaluate_ShiftLeft_ReturnsResult()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            BinaryExpression expr = new BinaryExpression
            {
                Left = new LiteralExpression { Value = 1L, Kind = LiteralKind.Integer },
                Operator = "<<",
                Right = new LiteralExpression { Value = 4L, Kind = LiteralKind.Integer }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(16.0, Convert.ToDouble(result));
        }

        [Fact]
        public void Evaluate_ShiftRight_ReturnsResult()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            BinaryExpression expr = new BinaryExpression
            {
                Left = new LiteralExpression { Value = 16L, Kind = LiteralKind.Integer },
                Operator = ">>",
                Right = new LiteralExpression { Value = 2L, Kind = LiteralKind.Integer }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(4.0, Convert.ToDouble(result));
        }

        [Fact]
        public void Evaluate_Negation_ReturnsNegated()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            UnaryExpression expr = new UnaryExpression
            {
                Operator = "-",
                Operand = new LiteralExpression { Value = 5L, Kind = LiteralKind.Integer }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(-5.0, result);
        }

        [Fact]
        public void Evaluate_LogicalNot_ReturnsNegated()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            UnaryExpression expr = new UnaryExpression
            {
                Operator = "!",
                Operand = new LiteralExpression { Value = true, Kind = LiteralKind.Boolean }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(false, result);
        }

        [Fact]
        public void Evaluate_Conditional_TrueCondition_ReturnsTrueBranch()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            ConditionalExpression expr = new ConditionalExpression
            {
                Condition = new LiteralExpression { Value = true, Kind = LiteralKind.Boolean },
                TrueExpression = new LiteralExpression { Value = 1L, Kind = LiteralKind.Integer },
                FalseExpression = new LiteralExpression { Value = 2L, Kind = LiteralKind.Integer }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(1L, result);
        }

        [Fact]
        public void Evaluate_Conditional_FalseCondition_ReturnsFalseBranch()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            ConditionalExpression expr = new ConditionalExpression
            {
                Condition = new LiteralExpression { Value = false, Kind = LiteralKind.Boolean },
                TrueExpression = new LiteralExpression { Value = 1L, Kind = LiteralKind.Integer },
                FalseExpression = new LiteralExpression { Value = 2L, Kind = LiteralKind.Integer }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(2L, result);
        }

        [Fact]
        public void Evaluate_FunctionCall_COUNT_ReturnsListLength()
        {
            Dictionary<string, object> vars = new Dictionary<string, object>
            {
                ["value"] = new List<object> { 1, 2, 3 }
            };
            MSpecExpressionEvaluator evaluator = new MSpecExpressionEvaluator(vars);
            FunctionCallExpression expr = new FunctionCallExpression
            {
                Name = "COUNT",
                Arguments = [new IdentifierExpression { Name = "value" }]
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(3L, result);
        }

        [Fact]
        public void Evaluate_FunctionCall_COUNT_ByteArray()
        {
            Dictionary<string, object> vars = new Dictionary<string, object>
            {
                ["data"] = new byte[] { 1, 2, 3, 4, 5 }
            };
            MSpecExpressionEvaluator evaluator = new MSpecExpressionEvaluator(vars);
            FunctionCallExpression expr = new FunctionCallExpression
            {
                Name = "COUNT",
                Arguments = [new IdentifierExpression { Name = "data" }]
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(5L, result);
        }

        [Fact]
        public void Evaluate_GroupedExpression_EvaluatesInner()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            GroupedExpression expr = new GroupedExpression
            {
                Inner = new BinaryExpression
                {
                    Left = new LiteralExpression { Value = 2L, Kind = LiteralKind.Integer },
                    Operator = "+",
                    Right = new LiteralExpression { Value = 3L, Kind = LiteralKind.Integer }
                }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(5.0, result);
        }

        [Fact]
        public void EvaluateAsLong_ConvertsCorrectly()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            LiteralExpression expr = new LiteralExpression { Value = 42L, Kind = LiteralKind.Integer };
            long result = evaluator.EvaluateAsLong(expr);
            Assert.Equal(42L, result);
        }

        [Fact]
        public void EvaluateAsBool_ConvertsCorrectly()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            LiteralExpression expr = new LiteralExpression { Value = true, Kind = LiteralKind.Boolean };
            bool result = evaluator.EvaluateAsBool(expr);
            Assert.True(result);
        }

        [Fact]
        public void Evaluate_StringComparison_Works()
        {
            MSpecExpressionEvaluator evaluator = CreateEvaluator();
            BinaryExpression expr = new BinaryExpression
            {
                Left = new LiteralExpression { Value = "hello", Kind = LiteralKind.String },
                Operator = "==",
                Right = new LiteralExpression { Value = "hello", Kind = LiteralKind.String }
            };
            object? result = evaluator.Evaluate(expr);
            Assert.Equal(true, result);
        }

        [Fact]
        public void Evaluate_OperatorPrecedence_MultiplicationBeforeAddition()
        {
            Dictionary<string, object> vars = new Dictionary<string, object>();
            MSpecExpressionEvaluator evaluator = new MSpecExpressionEvaluator(vars);
            BinaryExpression expr = new BinaryExpression
            {
                Left = new LiteralExpression { Value = 2L, Kind = LiteralKind.Integer },
                Operator = "+",
                Right = new BinaryExpression
                {
                    Left = new LiteralExpression { Value = 3L, Kind = LiteralKind.Integer },
                    Operator = "*",
                    Right = new LiteralExpression { Value = 4L, Kind = LiteralKind.Integer }
                }
            };
            long result = evaluator.EvaluateAsLong(expr);
            Assert.Equal(14L, result);
        }

        private static MSpecExpressionEvaluator CreateEvaluator()
        {
            return new MSpecExpressionEvaluator(new Dictionary<string, object>());
        }
    }
}
