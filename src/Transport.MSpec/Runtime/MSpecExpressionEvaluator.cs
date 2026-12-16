using Transport.MSpec.Ast;

namespace Transport.MSpec.Runtime
{

    /// <summary>
    /// MSpec 表达式求值器——把 <see cref="Expression"/> AST 在给定的变量上下文
    /// （已解码字段值字典）下求值为 .NET 值。用于 implicit/virtual/checksum/array-count
    /// 等字段的运行期计算。通过注入的回调解析外部依赖：STATIC_CALL 宿主实现、
    /// 类型长度（lengthInBytes）、类型/枚举成员解析。优先级与结合性严格复刻 Expression.g4。
    /// </summary>
    public class MSpecExpressionEvaluator
    {
        private readonly Dictionary<string, object> _variables;
        private readonly Func<string, object?[], object?>? _staticCallHandler;
        private readonly Func<string, Dictionary<string, object>, long>? _lengthInBytesProvider;
        private readonly Func<string, ComplexTypeDefinition?>? _typeResolver;
        private readonly Func<string, string, object?>? _enumTypeMemberResolver;
        private readonly Func<string, string, object?>? _enumValueMemberResolver;

        /// <summary>
        /// 构造求值器。
        /// </summary>
        /// <param name="variables">当前字段值上下文（求值时读取）。</param>
        /// <param name="staticCallHandler">STATIC_CALL 宿主实现（如 Modbus CRC/LRC）。</param>
        /// <param name="lengthInBytesProvider">复合类型 lengthInBytes 提供者。</param>
        /// <param name="typeResolver">按名解析复合类型定义。</param>
        /// <param name="enumTypeMemberResolver">按枚举类型名 + 成员名解析成员值。</param>
        /// <param name="enumValueMemberResolver">按枚举值反查成员。</param>
        public MSpecExpressionEvaluator(Dictionary<string, object> variables, Func<string, object?[], object?>? staticCallHandler = null, Func<string, Dictionary<string, object>, long>? lengthInBytesProvider = null, Func<string, ComplexTypeDefinition?>? typeResolver = null, Func<string, string, object?>? enumTypeMemberResolver = null, Func<string, string, object?>? enumValueMemberResolver = null)
        {
            _variables = variables;
            _staticCallHandler = staticCallHandler;
            _lengthInBytesProvider = lengthInBytesProvider;
            _typeResolver = typeResolver;
            _enumTypeMemberResolver = enumTypeMemberResolver;
            _enumValueMemberResolver = enumValueMemberResolver;
        }

        /// <summary>对表达式 AST 求值，返回 .NET 值（无法求值时抛 <see cref="MSpecValidationException"/> 或返回 null）。</summary>
        public object? Evaluate(Expression expr)
        {
            return expr switch
            {
                LiteralExpression lit => EvaluateLiteral(lit),
                IdentifierExpression id => EvaluateIdentifier(id),
                BinaryExpression bin => EvaluateBinary(bin),
                UnaryExpression un => EvaluateUnary(un),
                ConditionalExpression cond => EvaluateConditional(cond),
                FieldAccessExpression fa => EvaluateFieldAccess(fa),
                ArrayIndexExpression ai => EvaluateArrayIndex(ai),
                FunctionCallExpression fc => EvaluateFunctionCall(fc),
                CastExpression cast => EvaluateCastExpression(cast),
                GroupedExpression grp => Evaluate(grp.Inner),
                StringWrappedExpression sw => Evaluate(sw.Inner),
                ArrayLoopTypeExpression alt => EvaluateArrayLoopType(alt),
                WildcardExpression => "*",
                _ => throw new NotSupportedException($"Expression type {expr.GetType().Name} not supported")
            };
        }

        public long EvaluateAsLong(Expression expr)
        {
            object? result = Evaluate(expr);
            return ToLong(result);
        }

        public bool EvaluateAsBool(Expression expr)
        {
            object? result = Evaluate(expr);
            return ToBool(result);
        }

        public string EvaluateAsString(Expression expr)
        {
            object? result = Evaluate(expr);
            return result?.ToString() ?? "";
        }

        private static object? EvaluateLiteral(LiteralExpression lit)
        {
            return lit.Kind switch
            {
                LiteralKind.Integer => Convert.ToInt64(lit.Value),
                LiteralKind.Float => Convert.ToDouble(lit.Value),
                LiteralKind.Hex => Convert.ToInt64(lit.Value),
                LiteralKind.Boolean => (bool)lit.Value,
                LiteralKind.String => (string)lit.Value,
                _ => lit.Value
            };
        }

        private object? EvaluateIdentifier(IdentifierExpression id)
        {
            if (id.Name == "true")
            {
                return true;
            }

            if (id.Name == "false")
            {
                return false;
            }

            if (id.Name == "null")
            {
                return null;
            }

            if (_variables.TryGetValue(id.Name, out object? value))
            {
                return value;
            }

            if (id.Name == "curPos")
            {
                return 0L;
            }

            // Unknown identifiers resolve to their own name. Attribute values
            // (e.g. byteOrder='LITTLE_ENDIAN') and enum-type references in member
            // access (e.g. SomeEnum.MEMBER) rely on this. Field access on such
            // a name falls through to null, and ToLong(null) = 0 — so missing-field
            // ternaries like 'payload != null ? payload.lengthInBytes : 0' still
            // compute 0 as long as each type scope is properly isolated.
            return id.Name;
        }

        private object? EvaluateBinary(BinaryExpression bin)
        {
            object? left = Evaluate(bin.Left);
            object? right = Evaluate(bin.Right);

            // PLC4X parity: null comparisons (e.g. 'payload != null'). Equality operators
            // treat a missing/null operand as null; any other operator on a null operand
            // falls through to the numeric path (null coerces to 0, as EvaluationHelper does).
            if (bin.Operator is "==" or "!=" && (left is null || right is null))
            {
                bool equal = left is null && right is null;
                return bin.Operator == "==" ? equal : !equal;
            }

            if (bin.Operator == "&&")
            {
                return ToBool(left) && ToBool(right);
            }

            if (bin.Operator == "||")
            {
                return ToBool(left) || ToBool(right);
            }

            if (left is string leftStr && right is string rightStr)
            {
                return bin.Operator switch
                {
                    "==" => leftStr == rightStr,
                    "!=" => leftStr != rightStr,
                    _ => throw new NotSupportedException($"Operator '{bin.Operator}' not supported for strings")
                };
            }

            if (left is bool leftBool && right is bool rightBool)
            {
                return bin.Operator switch
                {
                    "==" => leftBool == rightBool,
                    "!=" => leftBool != rightBool,
                    "&" => leftBool & rightBool,
                    "|" => leftBool | rightBool,
                    _ => throw new NotSupportedException($"Operator '{bin.Operator}' not supported for booleans")
                };
            }

            double l = ToDouble(left);
            double r = ToDouble(right);

            return bin.Operator switch
            {
                "+" => l + r,
                "-" => l - r,
                "*" => l * r,
                "/" => r != 0 ? l / r : throw new DivideByZeroException(),
                "%" => r != 0 ? l % r : throw new DivideByZeroException(),
                "^" => Math.Pow(l, r),
                "==" => l == r,
                "!=" => l != r,
                ">" => l > r,
                "<" => l < r,
                ">=" => l >= r,
                "<=" => l <= r,
                "&" => (long)l & (long)r,
                "|" => (long)l | (long)r,
                ">>" => (long)l >> (int)r,
                "<<" => (long)l << (int)r,
                _ => throw new NotSupportedException($"Operator '{bin.Operator}' not supported")
            };
        }

        private object? EvaluateUnary(UnaryExpression un)
        {
            object? operand = Evaluate(un.Operand);
            return un.Operator switch
            {
                "!" => !ToBool(operand),
                "-" => -ToDouble(operand),
                _ => throw new NotSupportedException($"Unary operator '{un.Operator}' not supported")
            };
        }

        private object? EvaluateConditional(ConditionalExpression cond)
        {
            bool condition = ToBool(Evaluate(cond.Condition));
            return condition ? Evaluate(cond.TrueExpression) : Evaluate(cond.FalseExpression);
        }

        private object? EvaluateFieldAccess(FieldAccessExpression fa)
        {
            // Handle *.lengthInBytes via length provider
            if (fa.Member == "lengthInBytes")
            {
                // Check pre-computed value (e.g. "payload.lengthInBytes" in variables)
                if (fa.Target is IdentifierExpression idExpr)
                {
                    string varKey = $"{idExpr.Name}.lengthInBytes";
                    if (_variables.TryGetValue(varKey, out object? precomputed))
                        return precomputed;
                }

                if (_lengthInBytesProvider is not null)
                {
                    object? targetObj = Evaluate(fa.Target);
                    if (targetObj is Dictionary<string, object> targetDict)
                    {
                        // PLC4X parity: payload.getLengthInBytes() is a method on the
                        // payload object itself. The decoded/encoded dict carries its
                        // concrete case name in "_type" (the matched case type) — use it
                        // instead of the field name, which is not a type.
                        string typeName = targetDict.TryGetValue("_type", out object? t) && t is string tName && tName.Length > 0
                            ? tName
                            : (fa.Target is IdentifierExpression idx ? idx.Name : "Unknown");
                        return _lengthInBytesProvider(typeName, targetDict);
                    }
                }
                return 0L;
            }

            object? targetValue = Evaluate(fa.Target);

            // PLC4X parity: enum member access. Two shapes:
            //  1. EnumType.MEMBER — target is an enum type name (e.g. SomeEnum.MEMBER):
            //     resolves to the member's numeric wire value (Java: EvaluationHelper.equals
            //     against the generated enum constant's code).
            //  2. enumField.property — target is a decoded enum value (its name string, e.g.
            //     transportSize.sizeInBits): resolves the property from the enum value's
            //     constant argument table.
            if (targetValue is string strTarget)
            {
                if (_variables.TryGetValue(strTarget, out object? resolved))
                {
                    targetValue = resolved;
                }
                else
                {
                    if (_enumTypeMemberResolver is not null)
                    {
                        object? member = _enumTypeMemberResolver(strTarget, fa.Member);
                        if (member is not null)
                        {
                            return member;
                        }
                    }

                    if (_enumValueMemberResolver is not null)
                    {
                        object? member = _enumValueMemberResolver(strTarget, fa.Member);
                        if (member is not null)
                        {
                            return member;
                        }
                    }
                }
            }

            if (targetValue is Dictionary<string, object> dict && dict.TryGetValue(fa.Member, out object? memberValue))
            {
                return memberValue;
            }

            // 缺口 C 修复：string/byte[] 的 '.length' 成员访问。
            // 上游语料的变长字符串形态依赖 'stringValue.length'
            // （Java String.length() 字符数语义；vstring 宽度需要时由表达式显式
            // *8 —— 见 'sLength == -1 ? 0 : sLength * 8'）。此前落空 → null/
            // 标识符名 → ToLong(string) FormatException。
            if (fa.Member == "length")
            {
                if (targetValue is string s) return (long)s.Length;
                if (targetValue is byte[] bytesMember) return (long)bytesMember.Length;
                // 解码产物中的数组字段是 List<object>（非 byte[]）——'blob.length'
                // 对元素数组同样按元素数计（implicit 长度表达式喂 vstring/array 时
                // 与上游 byte[].length 语义一致）。
                if (targetValue is System.Collections.ICollection collection) return collection.Count;
            }

            string key = $"{targetValue}.{fa.Member}";
            if (_variables.TryGetValue(key, out object? value))
            {
                return value;
            }

            return null;
        }

        private object? EvaluateArrayIndex(ArrayIndexExpression ai)
        {
            object? target = Evaluate(ai.Target);
            long index = ToLong(Evaluate(ai.Index));

            if (target is List<object> list && index >= 0 && index < list.Count)
            {
                return list[(int)index];
            }

            if (target is byte[] bytes && index >= 0 && index < bytes.Length)
            {
                return (long)bytes[(int)index];
            }

            return null;
        }

        private object? EvaluateFunctionCall(FunctionCallExpression fc)
        {
            object?[] args = fc.Arguments.Select(Evaluate).ToArray();

            return fc.Name.ToUpperInvariant() switch
            {
                "COUNT" => EvaluateCount(args),
                "CAST" => EvaluateCast(args),
                "STATIC_CALL" => EvaluateStaticCall(args),
                "ARRAY_SIZE_IN_BYTES" => EvaluateArraySizeInBytes(args),
                "CEIL" => EvaluateCeil(args),
                "FLOOR" => EvaluateFloor(args),
                "ABS" => EvaluateAbs(args),
                // STR_LEN 求值函数——mspec 用 'STR_LEN(field)' 表达变长域长度(如 DataIo 的 1+(8+STR_LEN)*8)。
                //       此前该函数无人识别, 只在解码出字符串后才可用; 注册后引擎可在读域前就求出长度。
                "STR_LEN" => EvaluateStrLen(args),
                _ when _staticCallHandler is not null => _staticCallHandler(fc.Name, args),
                _ => throw new NotSupportedException($"Function '{fc.Name}' not supported")
            };
        }

        /// <summary>
        /// PLC4X parity: STR_LEN(name) returns the character
        /// length of a previously-decoded string field so a following array/vstring domain can size
        /// itself from it (e.g. DataIo's <c>1 + (8 + STR_LEN) * 8</c>). Non-string values fall back to
        /// their <see cref="object.ToString"/> length; null/missing yields 0 (an unset field contributes
        /// no payload bytes).
        /// </summary>
        private static object EvaluateStrLen(object?[] args)
        {
            if (args.Length == 0 || args[0] is null)
            {
                return 0L;
            }

            return args[0] switch
            {
                string s => (long)s.Length,
                var other => (long)(other?.ToString()?.Length ?? 0)
            };
        }

        private static object EvaluateCeil(object?[] args)
        {
            if (args.Length == 0) return 0L;
            return (long)Math.Ceiling(ToDouble(args[0]));
        }

        private static object EvaluateFloor(object?[] args)
        {
            if (args.Length == 0) return 0L;
            return (long)Math.Floor(ToDouble(args[0]));
        }

        private static object EvaluateAbs(object?[] args)
        {
            if (args.Length == 0) return 0L;
            return Math.Abs(ToLong(args[0]));
        }

        private object? EvaluateArrayLoopType(ArrayLoopTypeExpression alt)
        {
            if (_variables.TryGetValue(alt.Value, out object? value))
            {
                return value;
            }

            return alt.Value;
        }

        private object? EvaluateCastExpression(CastExpression cast)
        {
            object? value = Evaluate(cast.Target);

            // Resolve the type to validate it exists
            if (_typeResolver is not null)
            {
                ComplexTypeDefinition? typeDef = _typeResolver(cast.TypeName);
                if (typeDef is null)
                {
                    throw new InvalidOperationException(
                        $"CAST target type '{cast.TypeName}' not found in MSpec definition");
                }
            }

            // For complex types, return the value as-is — field access works on dicts.
            // For primitive types (fallback if someone uses CAST for conversion), delegate.
            return cast.TypeName.ToUpperInvariant() switch
            {
                "UINT" or "INT" or "LONG" => ToLong(value),
                "FLOAT" or "DOUBLE" => ToDouble(value),
                "STRING" => value?.ToString() ?? "",
                "BOOL" => ToBool(value),
                _ => value
            };
        }

        private static object EvaluateCount(object?[] args)
        {
            if (args.Length == 0)
            {
                return 0L;
            }

            object? arg = args[0];
            return arg switch
            {
                List<object> list => (long)list.Count,
                byte[] bytes => (long)bytes.Length,
                // PLC4X parity: COUNT counts elements of any array field value. The
                // server-side encode path supplies typed arrays (e.g. FC18 fifoValue
                // as ushort[]), not just byte[].
                System.Collections.ICollection collection => (long)collection.Count,
                System.Collections.IEnumerable enumerable => enumerable.Cast<object>().Count(),
                _ => 0L
            };
        }

        private static object? EvaluateCast(object?[] args)
        {
            if (args.Length < 2)
            {
                return args.Length > 0 ? args[0] : null;
            }

            object? value = args[0];
            string targetType = args[1]?.ToString() ?? "";

            return targetType.ToUpperInvariant() switch
            {
                "UINT" or "INT" or "LONG" => ToLong(value),
                "FLOAT" or "DOUBLE" => ToDouble(value),
                "STRING" => value?.ToString() ?? "",
                "BOOL" => ToBool(value),
                _ => value
            };
        }

        private object? EvaluateStaticCall(object?[] args)
        {
            if (args.Length == 0)
            {
                return null;
            }

            string functionName = args[0]?.ToString() ?? "";
            object?[] callArgs = args.Skip(1).ToArray();

            if (_staticCallHandler is not null)
            {
                return _staticCallHandler(functionName, callArgs);
            }

            return null;
        }

        private static object EvaluateArraySizeInBytes(object?[] args)
        {
            if (args.Length == 0)
            {
                return 0L;
            }

            object? arg = args[0];
            return arg switch
            {
                List<object> list => list.Sum(item => item switch
                {
                    byte[] b => b.Length,
                    _ => 1
                }),
                byte[] bytes => (long)bytes.Length,
                _ => 0L
            };
        }

        public static long ToLong(object? value)
        {
            return value switch
            {
                null => 0,
                long l => l,
                int i => i,
                short s => s,
                byte b => b,
                // 缺口 B 修复：uint 无损；ulong > long.MaxValue 时
                // unchecked 保留位模式（uint64 字段解码产物是 UInt64，再编码经
                // WriteUnsignedInt 的 (ulong)v cast 还原——此前兜底 Convert.ToInt64
                // 对 >2^63-1 抛 OverflowException）。
                uint ui => ui,
                ulong ul => unchecked((long)ul),
                double d => (long)d,
                float f => (long)f,
                bool bo => bo ? 1 : 0,
                string s when long.TryParse(s, out long parsed) => parsed,
                _ => Convert.ToInt64(value)
            };
        }

        public static double ToDouble(object? value)
        {
            return value switch
            {
                null => 0.0,
                double d => d,
                float f => f,
                long l => l,
                int i => i,
                short s => s,
                byte b => b,
                bool bo => bo ? 1.0 : 0.0,
                string s when double.TryParse(s, out double parsed) => parsed,
                _ => Convert.ToDouble(value)
            };
        }

        public static bool ToBool(object? value)
        {
            return value switch
            {
                null => false,
                bool b => b,
                long l => l != 0,
                int i => i != 0,
                double d => d != 0,
                string s => !string.IsNullOrEmpty(s) && s != "false" && s != "0",
                _ => true
            };
        }
    }
}
