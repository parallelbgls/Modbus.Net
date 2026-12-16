using Transport.MSpec.Ast;
using Transport.MSpec.Parser;

namespace Transport.MSpec.Tests.Protocols
{

    public class ModbusMSpecTests
    {
        [Fact]
        public void Parse_ModbusMspec_Succeeds()
        {
            string content = MspecResourceProvider.ReadModbusMspec();

            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(content);
            Assert.NotNull(file);
            Assert.NotNull(file.Constants);
            Assert.True(file.Types.Count > 5);
        }

        [Fact]
        public void ModbusMspec_HasExpectedTypes()
        {
            string content = MspecResourceProvider.ReadModbusMspec();

            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(content);
            List<string> typeNames = file.Types.Select(t => t.Name).ToList();
            Assert.Contains("ModbusADU", typeNames);
            Assert.Contains("ModbusPDU", typeNames);
            Assert.Contains("ModbusErrorCode", typeNames);
            Assert.Contains("ModbusDataType", typeNames);
        }

        [Fact]
        public void ModbusMspec_HasConstants()
        {
            string content = MspecResourceProvider.ReadModbusMspec();

            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(content);
            Assert.NotNull(file.Constants);
            Assert.True(file.Constants.Constants.Count > 0);
            Assert.True(file.Constants.Constants.Count >= 2);
            Assert.Contains(file.Constants.Constants, c => c.Name == "modbusTcpDefaultPort");
            Assert.Contains(file.Constants.Constants, c => c.Name == "modbusUdpDefaultPort");
        }

        [Fact]
        public void ModbusMspec_ModbusADU_IsDiscriminatedType()
        {
            string content = MspecResourceProvider.ReadModbusMspec();

            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(content);
            ComplexTypeDefinition adu = file.Types.First(t => t.Name == "ModbusADU");
            Assert.IsType<Ast.DiscriminatedTypeDefinition>(adu);
        }

        [Fact]
        public void ModbusMspec_ModbusPDU_IsDiscriminatedType()
        {
            string content = MspecResourceProvider.ReadModbusMspec();

            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(content);
            ComplexTypeDefinition pdu = file.Types.First(t => t.Name == "ModbusPDU");
            Assert.IsType<Ast.DiscriminatedTypeDefinition>(pdu);
        }

        [Fact]
        public void ModbusMspec_ModbusErrorCode_IsEnum()
        {
            string content = MspecResourceProvider.ReadModbusMspec();

            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(content);
            ComplexTypeDefinition errorCodes = file.Types.First(t => t.Name == "ModbusErrorCode");
            EnumDefinition enumDef = Assert.IsType<Ast.EnumDefinition>(errorCodes);
            Assert.True(enumDef.Values.Count > 5);
        }

        [Fact]
        public void ModbusMspec_DataItem_IsDataIo()
        {
            string content = MspecResourceProvider.ReadModbusMspec();

            MSpecParser parser = new MSpecParser();
            MSpecFile file = parser.Parse(content);
            ComplexTypeDefinition dataItem = file.Types.First(t => t.Name == "DataItem");
            Assert.IsType<Ast.DataIoDefinition>(dataItem);
        }

        [Fact]
        public void MSpecProtocolCodec_CreateFromContent_Succeeds()
        {
            string content = MspecResourceProvider.ReadModbusMspec();

            MSpecProtocolCodec codec = new MSpecProtocolCodec(content, "ModbusTcpADU", "ModbusTcp");
            Assert.Equal("ModbusTcp", codec.ProtocolName);
        }

        [Fact]
        public void MSpecProtocolCodec_GetMSpecFile_ReturnsParsedFile()
        {
            string content = MspecResourceProvider.ReadModbusMspec();

            MSpecProtocolCodec codec = new MSpecProtocolCodec(content, "ModbusTcpADU", "ModbusTcp");
            MSpecFile file = codec.GetMSpecFile();
            Assert.NotNull(file);
            Assert.True(file.Types.Count > 0);
        }

    }
}
