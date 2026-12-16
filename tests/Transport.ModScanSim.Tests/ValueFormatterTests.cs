using ModCommon.Models;
using ModCommon.Services;

namespace Transport.ModScanSim.Tests
{
    public class ValueFormatterTests
    {
        [Theory]
        [InlineData((ushort)0, DisplayFormat.Decimal, "0")]
        [InlineData((ushort)42, DisplayFormat.Decimal, "42")]
        [InlineData((ushort)65535, DisplayFormat.Decimal, "65535")]
        [InlineData((ushort)0, DisplayFormat.Hex, "0000")]
        [InlineData((ushort)0x1A2B, DisplayFormat.Hex, "1A2B")]
        [InlineData((ushort)5, DisplayFormat.Binary, "0000000000000101")]
        public void FormatRegister_AllFormats(ushort value, DisplayFormat format, string expected)
        {
            Assert.Equal(expected, ValueFormatter.FormatRegister(value, format));
        }

        [Fact]
        public void FormatBit_ReturnsClassicOneZero()
        {
            Assert.Equal("1", ValueFormatter.FormatBit(true));
            Assert.Equal("0", ValueFormatter.FormatBit(false));
        }

        [Fact]
        public void FormatFloat_BigEndianTwoRegisters_ProducesIEEE754()
        {
            // 1.0f == 0x3F800000 → high=0x3F80, low=0x0000 (big-endian wire order).
            // The reference prints four fixed decimals (docs/modscansim-parity.md §7.1).
            Assert.Equal("1.0000", ValueFormatter.FormatFloat(0x3F80, 0x0000));
            // -2.0f == 0xC0000000
            Assert.Equal("-2.0000", ValueFormatter.FormatFloat(0xC000, 0x0000));
        }

        [Theory]
        [InlineData("42", DisplayFormat.Decimal, (ushort)42)]
        [InlineData("65535", DisplayFormat.Decimal, (ushort)65535)]
        [InlineData("1A2B", DisplayFormat.Hex, (ushort)0x1A2B)]
        [InlineData("0x1A2B", DisplayFormat.Hex, (ushort)0x1A2B)]
        [InlineData("0000000000000101", DisplayFormat.Binary, (ushort)5)]
        [InlineData("101", DisplayFormat.Binary, (ushort)5)]
        public void TryParseRegister_RoundTrips(
            string text, DisplayFormat format, ushort expected)
        {
            Assert.True(ValueFormatter.TryParseRegister(text, format, out ushort value));
            Assert.Equal(expected, value);
        }

        [Theory]
        [InlineData("", DisplayFormat.Decimal)]
        [InlineData("abc", DisplayFormat.Decimal)]
        [InlineData("99999", DisplayFormat.Decimal)]
        [InlineData("0xGG", DisplayFormat.Hex)]
        [InlineData("0102", DisplayFormat.Binary)] // '2' is not a bit
        [InlineData("11111111111111111", DisplayFormat.Binary)] // 17 bits > 16
        public void TryParseRegister_RejectsBadInput(string text, DisplayFormat format)
        {
            Assert.False(ValueFormatter.TryParseRegister(text, format, out _));
        }

        [Fact]
        public void TryParseFloat_RoundTripsThroughFormat()
        {
            Assert.True(ValueFormatter.TryParseFloat("1.5", out ushort high, out ushort low));
            Assert.Equal("1.5000", ValueFormatter.FormatFloat(high, low));
        }
    }

    /// <summary>
    ///     A5/B5: classic single-line data cells — "address: &lt;value&gt;" with a
    ///     colon+space separator and a 5-digit zero-padded decimal value inside the
    ///     angle brackets (verbatim from ModScan.i / ModSim.f screenshots).
    /// </summary>
    public class ClassicCellFormatTests
    {
        [Theory]
        [InlineData("40001", (ushort)0, "40001: <00000>")]
        [InlineData("40001", (ushort)15, "40001: <00015>")]
        [InlineData("40100", (ushort)65535, "40100: <65535>")]
        [InlineData("00001", (ushort)42, "00001: <00042>")]
        public void FormatClassicCell_FiveDigitZeroPaddedBrackets(string address, ushort value, string expected)
        {
            Assert.Equal(expected, ValueFormatter.FormatClassicCell(address, value));
        }

        [Fact]
        public void FormatClassicBitCell_PadsBitStateToFiveDigits()
        {
            Assert.Equal("00001: <00000>", ValueFormatter.FormatClassicBitCell("00001", false));
            Assert.Equal("00001: <00001>", ValueFormatter.FormatClassicBitCell("00001", true));
        }

        [Fact]
        public void FormatClassicRawCell_BracketsTextVerbatim()
        {
            Assert.Equal("40001: <1A2B>", ValueFormatter.FormatClassicRawCell("40001", "1A2B"));
            Assert.Equal("40001: <1.5>", ValueFormatter.FormatClassicRawCell("40001", "1.5"));
        }

        [Theory]
        [InlineData(0, PointType.HoldingRegister, "40001")]
        [InlineData(99, PointType.HoldingRegister, "40100")]
        [InlineData(0, PointType.CoilStatus, "00001")]
        [InlineData(7, PointType.CoilStatus, "00008")]
        [InlineData(0, PointType.InputStatus, "10001")]
        [InlineData(0, PointType.InputRegister, "30001")]
        public void FormatClassicAddress_FourZonePrefix(int protocolAddress, PointType type, string expected)
        {
            Assert.Equal(expected, ValueFormatter.FormatClassicAddress(protocolAddress, type));
        }
    }

    /// <summary>
    ///     §4 pixel verdict (docs/ui-standard-modscansim.md): the ORIGINAL
    ///     ModSim32 data cells render "40001:&lt;00000&gt;" — colon with NO space
    ///     (13 character cells, 144px entry pitch), while ModScan keeps the spaced
    ///     "40001: &lt;00000&gt;" variant locked above. The ModSim-specific formatter
    ///     family is pinned here so the two semantics can never silently merge.
    /// </summary>
    public class ClassicSimCellFormatTests
    {
        [Theory]
        [InlineData("40001", (ushort)0, "40001:<00000>")]
        [InlineData("40001", (ushort)15, "40001:<00015>")]
        [InlineData("40100", (ushort)65535, "40100:<65535>")]
        [InlineData("00001", (ushort)42, "00001:<00042>")]
        public void FormatClassicSimCell_FiveDigitZeroPaddedBrackets_NoSpaceAfterColon(
            string address, ushort value, string expected)
        {
            Assert.Equal(expected, ValueFormatter.FormatClassicSimCell(address, value));
        }

        [Fact]
        public void FormatClassicSimBitCell_PadsBitStateToFiveDigits_NoSpaceAfterColon()
        {
            Assert.Equal("00001:<00000>", ValueFormatter.FormatClassicSimBitCell("00001", false));
            Assert.Equal("00001:<00001>", ValueFormatter.FormatClassicSimBitCell("00001", true));
        }

        [Fact]
        public void FormatClassicSimRawCell_BracketsTextVerbatim_NoSpaceAfterColon()
        {
            Assert.Equal("40001:<1A2B>", ValueFormatter.FormatClassicSimRawCell("40001", "1A2B"));
            Assert.Equal("40001:<1.5>", ValueFormatter.FormatClassicSimRawCell("40001", "1.5"));
        }

        [Fact]
        public void SimCellFamily_DiffersFromScanFamily_OnlyByTheColonSpace()
        {
            // Guard the semantic boundary: same inputs, the ModSim variant is exactly
            // the ModScan variant minus the space after the colon (never identical).
            Assert.Equal(
                ValueFormatter.FormatClassicCell("40001", 7).Replace(": <", ":<"),
                ValueFormatter.FormatClassicSimCell("40001", 7));
            Assert.NotEqual(
                ValueFormatter.FormatClassicCell("40001", 7),
                ValueFormatter.FormatClassicSimCell("40001", 7));
        }
    }
}
