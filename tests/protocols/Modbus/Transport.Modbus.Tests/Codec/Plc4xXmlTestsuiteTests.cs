using System.Collections.Generic;
using System.Linq;
using Transport.Modbus.Codec;
using Transport.MSpec.Compiled;
using Transport.MSpec.TestHelpers.Plc4x;
using Xunit;

namespace Transport.Modbus.Tests.Codec
{
    /// <summary>
    ///     plc4x 官方 parser/serializer 测试套件（modbus TCP，8 例）—— 编译式通道的独立参照。
    /// </summary>
    /// <remarks>
    ///     decode 方向：<c>raw</c> → 编译式 <c>ModbusADU</c> → 与套件期望树逐字段（含位宽）比对；
    ///     encode 方向：期望树 → 编译式 <c>Encode</c> → 与 <c>raw</c> 逐字节比对。
    ///     套件 XML 原样取自 <c>plc4go/assets/testing/protocols/modbus/tcp/ParserSerializerTestsuite.xml</c>。
    /// </remarks>
    public class Plc4xXmlTestsuiteTests
    {
        private const string SuitePath = "modbus/tcp/ParserSerializerTestsuite.xml";

        private static readonly Plc4xTestsuite Suite = Plc4xTestsuiteRepository.Load(SuitePath);

        /// <summary>套件里的 8 个 testcase（覆盖 ModbusADU 判别、ModbusPDU typeSwitch、文件记录数组、字节数组；2026-12-16 同步新增 Error Response 与双项 Write File Record Response 两例）。</summary>
        public static IEnumerable<object[]> Testcases => Suite.Testcases.Select(testcase => new object[] { testcase });

        [Fact]
        public void Suite_IsParserSerializerKindWithEightCases()
        {
            Assert.Equal(Plc4xTestsuiteKind.ParserSerializer, Suite.Kind);
            Assert.Equal("modbus", Suite.ProtocolName);
            Assert.Equal(8, Suite.Testcases.Count);
            Assert.All(Suite.Testcases, testcase => Assert.Equal("ModbusADU", testcase.RootType));
        }

        [Theory]
        [MemberData(nameof(Testcases))]
        public void Decode_MatchesPlc4xExpectedTree(Plc4xTestcase testcase)
        {
            MSpecCompiledCodecDescriptor codec = ModbusCompiledChannel.Codec;
            Dictionary<string, object?>? decoded = codec.Decode(
                testcase.Raw!,
                testcase.ToEngineParameters(),
                ModbusCompiledChannel.StaticCallHandler,
                Plc4xByteOrders.ToEngine(Suite.ByteOrder));

            Plc4xTestsuiteComparer.AssertDecode(testcase, Plc4xValueTree.FromTestcase(testcase), decoded);
        }

        [Theory]
        [MemberData(nameof(Testcases))]
        public void Encode_MatchesPlc4xRawBytes(Plc4xTestcase testcase)
        {
            MSpecCompiledCodecDescriptor codec = ModbusCompiledChannel.Codec;
            Dictionary<string, object> values = Plc4xTestsuiteComparer.ToValues(Plc4xValueTree.FromTestcase(testcase));
            byte[]? encoded = codec.Encode(
                values,
                testcase.ToEngineParameters(),
                ModbusCompiledChannel.StaticCallHandler,
                Plc4xByteOrders.ToEngine(Suite.ByteOrder));

            Plc4xTestsuiteComparer.AssertEncode(testcase, encoded);
        }
    }
}
