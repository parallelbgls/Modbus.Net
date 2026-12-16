using System.Reflection;
using Transport.MSpec.Ast;
using Transport.MSpec.Parser;
using Transport.MSpec.Runtime;

namespace Transport.MSpec.TestHelpers.TestGeneration
{

    public class MSpecTestVectorGenerator
    {
        private readonly Dictionary<string, ComplexTypeDefinition> _typeMap;

        private static readonly byte[] FunctionCodes =
        [
            0x01, 0x02, 0x03, 0x04, 0x05, 0x06, 0x07, 0x08,
            0x0B, 0x0C, 0x0F, 0x10, 0x11, 0x14, 0x15, 0x16, 0x17, 0x18, 0x2B
        ];

        public MSpecTestVectorGenerator(MSpecFile spec)
        {
            _typeMap = new Dictionary<string, ComplexTypeDefinition>();
            foreach (ComplexTypeDefinition type in spec.Types)
            {
                _typeMap[type.Name] = type;
            }
        }

        public List<TestVector> GenerateAll()
        {
            List<TestVector> vectors = new List<TestVector>();
            vectors.AddRange(GenerateModbusPduVectors());
            return vectors;
        }

        private List<TestVector> GenerateModbusPduVectors()
        {
            List<TestVector> vectors = new List<TestVector>();

            if (!_typeMap.TryGetValue("ModbusPDU", out ComplexTypeDefinition? pduDef) || pduDef is not DiscriminatedTypeDefinition dtd)
            {
                return vectors;
            }

            TypeSwitchField? typeSwitch = null;
            foreach (FieldDefinition field in dtd.Fields)
            {
                if (field is TypeSwitchField ts)
                {
                    typeSwitch = ts;
                    break;
                }
            }

            if (typeSwitch is null)
            {
                return vectors;
            }

            foreach (bool responseFlag in new[] { false, true })
            {
                foreach (byte fc in FunctionCodes)
                {
                    foreach (bool errorFlag in new[] { false, true })
                    {
                        TypeSwitchCase? matchCase = FindMatchingCase(typeSwitch, errorFlag, fc, responseFlag);
                        if (matchCase is null)
                        {
                            continue;
                        }

                        List<TestVector> vectorSets = GenerateCaseVectorSets(matchCase, fc, errorFlag, responseFlag);
                        foreach (TestVector vectorSet in vectorSets)
                        {
                            vectors.Add(vectorSet);
                        }
                    }
                }
            }

            return vectors;
        }

        private TypeSwitchCase? FindMatchingCase(TypeSwitchField typeSwitch, bool errorFlag, byte fc, bool response)
        {
            foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
            {
                if (caseStmt.HasWildcard)
                {
                    continue;
                }

                if (caseStmt.DiscriminatorValues.Count < 3)
                {
                    continue;
                }

                object? expectedError = ResolveStringOrBool(caseStmt.DiscriminatorValues[0]);
                object? expectedFc = ResolveDiscriminatorValue(caseStmt.DiscriminatorValues[1]);
                object? expectedResponse = ResolveStringOrBool(caseStmt.DiscriminatorValues[2]);

                bool errorMatch = expectedError is bool b ? b == errorFlag : expectedError?.ToString() == errorFlag.ToString().ToLowerInvariant();
                bool fcMatch = expectedFc is long l ? l == fc : false;
                bool responseMatch = expectedResponse is bool rb ? rb == response : expectedResponse?.ToString() == response.ToString().ToLowerInvariant();

                if (errorMatch && fcMatch && responseMatch)
                {
                    return caseStmt;
                }
            }

            if (errorFlag)
            {
                foreach (TypeSwitchCase caseStmt in typeSwitch.Cases)
                {
                    if (caseStmt.Name == "ModbusPDUError")
                    {
                        return caseStmt;
                    }
                }
            }

            return null;
        }

        private object? ResolveStringOrBool(Expression expr)
        {
            if (expr is LiteralExpression lit)
            {
                return lit.Kind switch
                {
                    LiteralKind.Boolean => (bool)lit.Value,
                    LiteralKind.String => (string)lit.Value,
                    _ => lit.Value
                };
            }

            if (expr is IdentifierExpression id)
            {
                return id.Name.ToLowerInvariant() switch
                {
                    "true" => true,
                    "false" => false,
                    _ => id.Name
                };
            }

            if (expr is StringWrappedExpression sw)
            {
                return ResolveStringOrBool(sw.Inner);
            }

            return null;
        }

        private object? ResolveDiscriminatorValue(Expression expr)
        {
            if (expr is LiteralExpression lit)
            {
                return lit.Kind switch
                {
                    LiteralKind.Integer => (long)lit.Value,
                    LiteralKind.Hex => (long)lit.Value,
                    LiteralKind.String => ParseStringAsNumber((string)lit.Value),
                    _ => lit.Value
                };
            }

            if (expr is StringWrappedExpression sw)
            {
                return ResolveDiscriminatorValue(sw.Inner);
            }

            return null;
        }

        private static long? ParseStringAsNumber(string s)
        {
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                if (long.TryParse(s.AsSpan(2), System.Globalization.NumberStyles.HexNumber, null, out long hexVal))
                {
                    return hexVal;
                }
            }

            if (long.TryParse(s, out long decVal))
            {
                return decVal;
            }

            return null;
        }

        private List<TestVector> GenerateCaseVectorSets(TypeSwitchCase caseStmt, byte fc, bool isError, bool isResponse)
        {
            List<TestVector> vectors = new List<TestVector>();
            List<Dictionary<string, object>> fieldValues = GenerateFieldValues(caseStmt.Fields, fc, isError, isResponse);

            foreach (Dictionary<string, object> values in fieldValues)
            {
                values["errorFlag"] = isError;
                values["functionFlag"] = (long)fc;

                byte[] rawBytes;
                try
                {
                    // 编码通道是生成代码（运行期求值引擎已删除）：modbus.mspec 编译成以
                    // ModbusADU 为根的 codec，PDU 类型由它按类型名编码。
                    // 🔴 注册键 ModbusADU 必须已在进程内登记（调用方工程接 MSpecCompiledCodec，
                    //    或测试侧用 InlineCorpusHarness.RegisterForCodec 显式登记）。
                    CompiledCorpus corpus = CompiledCorpus.For("ModbusADU", CreateStaticCallHandler());
                    Dictionary<string, object> parameters = new Dictionary<string, object> { ["response"] = isResponse };
                    rawBytes = corpus.Encode("ModbusPDU", values, parameters);
                }
                catch
                {
                    continue;
                }

                Dictionary<string, object?> expectedValues = new Dictionary<string, object?>();
                foreach (KeyValuePair<string, object> kvp in values)
                {
                    expectedValues[kvp.Key] = kvp.Value;
                }

                vectors.Add(new TestVector
                {
                    CaseName = caseStmt.Name,
                    FunctionCode = fc,
                    IsResponse = isResponse,
                    IsError = isError,
                    ExpectedValues = expectedValues,
                    RawBytes = rawBytes,
                    Description = $"{caseStmt.Name} FC=0x{fc:X2} {(isResponse ? "response" : "request")}"
                });
            }

            return vectors;
        }

        private List<Dictionary<string, object>> GenerateFieldValues(List<FieldDefinition> fields, byte fc, bool isError, bool isResponse)
        {
            List<Dictionary<string, object>> result = new List<Dictionary<string, object>> { new() };

            foreach (FieldDefinition field in fields)
            {
                switch (field)
                {
                    case SimpleField sf:
                        AddSimpleFieldValues(result, sf);
                        break;
                    case ConstField:
                        break;
                    case ImplicitField:
                        break;
                    case ArrayField af:
                        AddArrayFieldValues(result, af);
                        break;
                    case VirtualField:
                    case ReservedField:
                    case DiscriminatorField:
                    case ChecksumField:
                    case EnumField:
                        break;
                }
            }

            return result;
        }

        private void AddSimpleFieldValues(List<Dictionary<string, object>> result, SimpleField sf)
        {
            if (sf.Type.IsComplex)
            {
                if (_typeMap.TryGetValue(sf.Type.ComplexTypeName!, out ComplexTypeDefinition? complexDef) && complexDef is EnumDefinition enumDef)
                {
                    if (enumDef.Values.Count > 0)
                    {
                        long enumValue = GetFirstEnumValue(enumDef);
                        foreach (Dictionary<string, object> dict in result)
                        {
                            dict[sf.Name] = enumValue;
                        }
                    }

                    return;
                }

                foreach (Dictionary<string, object> dict in result)
                {
                    dict[sf.Name] = new Dictionary<string, object>();
                }

                return;
            }

            if (sf.Type.DataType is null)
            {
                return;
            }

            object typicalValue = ValueGenerator.GenerateTypicalValue(sf.Type.DataType.Base, sf.Type.DataType.Size);
            foreach (Dictionary<string, object> dict in result)
            {
                dict[sf.Name] = typicalValue;
            }
        }

        private void AddArrayFieldValues(List<Dictionary<string, object>> result, ArrayField af)
        {
            List<object> arrayValues = new List<object>
            {
                (byte)0x01,
                (byte)0x23,
                (byte)0x45
            };

            if (af.Type.DataType is not null && af.Type.DataType.Base == "uint" && af.Type.DataType.Size == 16)
            {
                arrayValues = [(ushort)100, (ushort)200, (ushort)300];
            }

            foreach (Dictionary<string, object> dict in result)
            {
                dict[af.Name] = arrayValues;
            }
        }

        private long GetFirstEnumValue(EnumDefinition enumDef)
        {
            foreach (EnumValue v in enumDef.Values)
            {
                if (v.ValueExpression is LiteralExpression lit)
                {
                    return lit.Kind switch
                    {
                        LiteralKind.Integer => (long)lit.Value,
                        LiteralKind.Hex => (long)lit.Value,
                        _ => 0L
                    };
                }
            }

            return 0L;
        }

        private static Func<string, object?[], object?> CreateStaticCallHandler()
        {
            return (name, args) =>
            {
                return name.ToUpperInvariant() switch
                {
                    "RTUCRCCHECK" => (ushort)0,
                    "ASCIILRCCHECK" => (byte)0,
                    "CALCULATEMODBUSTCPCHECKSUM" => (ushort)0,
                    _ => null
                };
            };
        }

        public static MSpecFile ParseModbusMspec()
        {
            Assembly asm = typeof(Transport.MSpec.MSpecProtocolCodec).Assembly;
            using Stream? stream = asm.GetManifestResourceStream("Transport.MSpec.Protocols.plc4x.modbus.mspec");
            if (stream is null)
            {
                throw new FileNotFoundException("Cannot find embedded modbus.mspec resource");
            }

            using StreamReader reader = new StreamReader(stream);
            string content = reader.ReadToEnd();
            MSpecParser parser = new MSpecParser();
            return parser.Parse(content);
        }
    }
}
