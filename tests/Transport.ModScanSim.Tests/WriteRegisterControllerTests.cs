using ModCommon.Models;
using ModCommon.Services;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     Dialog-logic tests for the classic Write Register dialog:
    ///     Node:/Address:/Value: parsing and FC05/FC06 request building.
    /// </summary>
    public class WriteRegisterControllerTests
    {
        // ── Node: field ─────────────────────────────────────────────────
        [Theory]
        [InlineData("1", 1)]
        [InlineData(" 247 ", 247)]
        [InlineData("0", 0)]
        [InlineData("255", 255)]
        public void TryParseNode_ValidValues(string text, int expected)
        {
            Assert.True(WriteRegisterController.TryParseNode(text, out int node));
            Assert.Equal(expected, node);
        }

        [Theory]
        [InlineData("")]
        [InlineData("abc")]
        [InlineData("256")]
        [InlineData("-1")]
        public void TryParseNode_InvalidValues(string text)
        {
            Assert.False(WriteRegisterController.TryParseNode(text, out _));
        }

        // ── Address: field (protocol address, 0–65535) ──────────────────
        [Theory]
        [InlineData("1", 1)]
        [InlineData("0", 0)]
        [InlineData("65535", 65535)]
        [InlineData(" 00042 ", 42)]
        public void TryParseAddress_ValidValues(string text, int expected)
        {
            Assert.True(WriteRegisterController.TryParseAddress(text, out int addr));
            Assert.Equal(expected, addr);
        }

        [Theory]
        [InlineData("")]
        [InlineData("-1")]
        [InlineData("65536")]
        [InlineData("x")]
        public void TryParseAddress_InvalidValues(string text)
        {
            Assert.False(WriteRegisterController.TryParseAddress(text, out _));
        }

        // ── Value: field ────────────────────────────────────────────────
        [Theory]
        [InlineData("0", 0x0000)]
        [InlineData("1", 0xFF00)]
        public void TryParseValue_CoilArea_MapsOnOffPattern(string text, ushort expected)
        {
            Assert.True(WriteRegisterController.TryParseValue(text, PointType.CoilStatus, DisplayFormat.Decimal, out ushort v));
            Assert.Equal(expected, v);
        }

        [Theory]
        [InlineData("2")]
        [InlineData("on")]
        [InlineData("")]
        public void TryParseValue_CoilArea_RejectsNonBinary(string text)
        {
            Assert.False(WriteRegisterController.TryParseValue(text, PointType.CoilStatus, DisplayFormat.Decimal, out _));
        }

        [Theory]
        [InlineData("15", DisplayFormat.Decimal, 15)]
        [InlineData("0x10", DisplayFormat.Hex, 16)]
        [InlineData("101", DisplayFormat.Binary, 5)]
        public void TryParseValue_RegisterArea_HonoursDisplayFormat(string text, DisplayFormat format, ushort expected)
        {
            Assert.True(WriteRegisterController.TryParseValue(text, PointType.HoldingRegister, format, out ushort v));
            Assert.Equal(expected, v);
        }

        // ── Full request (master write) ─────────────────────────────────
        [Fact]
        public void TryBuildRequest_HoldingRegister_SendsFC06()
        {
            Assert.True(WriteRegisterController.TryBuildRequest(
                "1", "1", "15", PointType.HoldingRegister, DisplayFormat.Decimal, out WriteRegisterRequest req));

            Assert.Equal(1, req.Node);
            Assert.Equal(1, req.Address);
            Assert.Equal(15, req.Value);
            Assert.Equal(0x06, req.FunctionCode);
            Assert.False(req.IsCoil);
        }

        [Fact]
        public void TryBuildRequest_Coil_SendsFC05_WithOnPattern()
        {
            Assert.True(WriteRegisterController.TryBuildRequest(
                "2", "5", "1", PointType.CoilStatus, DisplayFormat.Decimal, out WriteRegisterRequest req));

            Assert.Equal(2, req.Node);
            Assert.Equal(5, req.Address);
            Assert.Equal(0xFF00, req.Value);
            Assert.Equal(0x05, req.FunctionCode);
            Assert.True(req.IsCoil);
        }

        [Theory]
        [InlineData(PointType.InputStatus)]   // read-only bit area
        [InlineData(PointType.InputRegister)] // read-only register area
        public void TryBuildRequest_ReadOnlyAreas_Rejected(PointType pointType)
        {
            Assert.False(WriteRegisterController.TryBuildRequest(
                "1", "1", "1", pointType, DisplayFormat.Decimal, out _));
        }

        [Theory]
        [InlineData("", "1", "1")]   // bad node
        [InlineData("1", "", "1")]   // bad address
        [InlineData("1", "1", "")]   // bad value
        public void TryBuildRequest_InvalidField_Rejected(string node, string address, string value)
        {
            Assert.False(WriteRegisterController.TryBuildRequest(
                node, address, value, PointType.HoldingRegister, DisplayFormat.Decimal, out _));
        }

        // ── Local (ModSim) variant ──────────────────────────────────────
        [Fact]
        public void TryBuildLocalWrite_NoNodeField_WritesStraightToStore()
        {
            Assert.True(WriteRegisterController.TryBuildLocalWrite(
                "1", "15", PointType.HoldingRegister, DisplayFormat.Decimal, out WriteRegisterRequest req));

            Assert.Equal(0, req.Node); // absent Node: field
            Assert.Equal(1, req.Address);
            Assert.Equal(15, req.Value);
            Assert.Equal(0x06, req.FunctionCode);
        }

        [Fact]
        public void TryBuildLocalWrite_ReadOnlyAreasAllowedLocally()
        {
            // The simulator owns the DataStore: input registers are editable locally.
            Assert.True(WriteRegisterController.TryBuildLocalWrite(
                "7", "99", PointType.InputRegister, DisplayFormat.Decimal, out WriteRegisterRequest req));
            Assert.Equal(7, req.Address);
            Assert.Equal(99, req.Value);
        }

        [Fact]
        public void TryBuildLocalWrite_Coil_MapsOnOff()
        {
            Assert.True(WriteRegisterController.TryBuildLocalWrite(
                "3", "1", PointType.CoilStatus, DisplayFormat.Decimal, out WriteRegisterRequest req));
            Assert.Equal(0xFF00, req.Value);
            Assert.True(req.IsCoil);
        }
    }

    /// <summary>
    ///     Validation tests for the "Select Service Port" dialog input.
    /// </summary>
    public class ServicePortInputTests
    {
        [Theory]
        [InlineData("1", 1)]
        [InlineData("502", 502)]
        [InlineData("65535", 65535)]
        [InlineData(" 8080 ", 8080)]
        public void TryParse_ValidPorts(string text, int expected)
        {
            Assert.True(ServicePortInput.TryParse(text, out int port));
            Assert.Equal(expected, port);
        }

        [Theory]
        [InlineData("")]
        [InlineData("0")]
        [InlineData("-5")]
        [InlineData("65536")]
        [InlineData("abc")]
        public void TryParse_InvalidPorts(string text)
        {
            Assert.False(ServicePortInput.TryParse(text, out _));
        }
    }
}
