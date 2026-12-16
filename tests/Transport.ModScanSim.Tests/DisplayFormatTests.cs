using ModCommon.Models;
using ModCommon.Services;
using ModSimSharp.ViewModels;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     Display-format coverage for the P2 parity work: the classic ModScan /
    ///     ModSim renderings that the reference program offers, verified value by
    ///     value (docs/modscansim-parity.md §3).
    /// </summary>
    public class DisplayFormatTests
    {
        // ── single-register formats ─────────────────────────────────────

        [Theory]
        [InlineData((ushort)0x0000, "0")]
        [InlineData((ushort)65535, "65535")]
        public void Decimal_IsUnsigned(ushort raw, string expected) =>
            Assert.Equal(expected, ValueFormatter.FormatRegister(raw, DisplayFormat.Decimal));

        [Theory]
        [InlineData((ushort)0x0000, "0")]
        [InlineData((ushort)0xFFFF, "-1")]
        [InlineData((ushort)0x8000, "-32768")]
        [InlineData((ushort)0x7FFF, "32767")]
        public void Integer_IsSigned(ushort raw, string expected) =>
            Assert.Equal(expected, ValueFormatter.FormatRegister(raw, DisplayFormat.Integer));

        [Fact]
        public void HexAndBinary_AreFixedWidth()
        {
            Assert.Equal("1A2B", ValueFormatter.FormatRegister(0x1A2B, DisplayFormat.Hex));
            Assert.Equal("0000000000000101", ValueFormatter.FormatRegister(0x0005, DisplayFormat.Binary));
        }

        // ── multi-register formats ──────────────────────────────────────

        [Fact]
        public void LongInteger_HonoursMsrfAndLsrf()
        {
            // 0x0001_0002 = 65538
            Assert.Equal("65538", ValueFormatter.FormatLongInteger(0x0001, 0x0002, ByteOrder.BigEndian));
            Assert.Equal("131073", ValueFormatter.FormatLongInteger(0x0001, 0x0002, ByteOrder.LittleEndian));
            Assert.Equal("-1", ValueFormatter.FormatLongInteger(0xFFFF, 0xFFFF, ByteOrder.BigEndian));
        }

        [Fact]
        public void Float_HonoursMsrfAndLsrf()
        {
            // 1.0f = 0x3F80_0000; the reference prints a fixed 4-decimal form (§7.1).
            Assert.Equal("1.0000", ValueFormatter.FormatFloat(0x3F80, 0x0000, ByteOrder.BigEndian));
            // ... and the LSRF rendering of the same wire pair is a different number.
            Assert.NotEqual("1.0000", ValueFormatter.FormatFloat(0x3F80, 0x0000, ByteOrder.LittleEndian));
            Assert.Equal("1.0000", ValueFormatter.FormatFloat(0x0000, 0x3F80, ByteOrder.LittleEndian));
        }

        [Fact]
        public void DoubleFloat_HonoursMsrfAndLsrf()
        {
            // 1.0d = 0x3FF0_0000_0000_0000; the reference prints a fixed 6-decimal form.
            Assert.Equal("1.000000", ValueFormatter.FormatDoubleFloat(0x3FF0, 0x0000, 0x0000, 0x0000, ByteOrder.BigEndian));
            Assert.Equal("1.000000", ValueFormatter.FormatDoubleFloat(0x0000, 0x0000, 0x0000, 0x3FF0, ByteOrder.LittleEndian));
        }

        // Measured against the running reference (docs/modscansim-parity.md §7.1):
        // the register pair 0x3F9E/0x0652 holds float 1.2345678 and must render "1.2346".
        [Theory]
        [InlineData(1.2345678f, "1.2346")]
        [InlineData(3.14159f, "3.1416")]
        [InlineData(0.0056789f, "0.0057")]
        [InlineData(0.0009f, "9.00e-004")]
        [InlineData(0.0001234f, "1.23e-004")]
        public void FloatText_MatchesReferenceDecimalsAndSmallValueSwitch(float value, string expected) =>
            Assert.Equal(expected, ValueFormatter.FormatFloatText(value));

        [Theory]
        [InlineData(1234.5678901234d, "1234.567890")]
        [InlineData(0.029320988820714305d, "0.029321")]
        [InlineData(1.234e-7d, "0.000000")]
        public void DoubleText_MatchesReferenceSixDecimals(double value, string expected) =>
            Assert.Equal(expected, ValueFormatter.FormatDoubleText(value));

        [Fact]
        public void FloatCells_CarryNoAngleBrackets()
        {
            // Measured rendering: "40600:  1.2346" — the value is bare, unlike Decimal/Hex.
            Assert.Equal("40600: 1.2346", ValueFormatter.FormatClassicPlainCell("40600", "1.2346"));
            Assert.Equal("40600: <1.2346>", ValueFormatter.FormatClassicRawCell("40600", "1.2346"));
        }

        [Theory]
        [InlineData(DisplayFormat.Decimal, 1)]
        [InlineData(DisplayFormat.LongInteger, 2)]
        [InlineData(DisplayFormat.Float, 2)]
        [InlineData(DisplayFormat.DoubleFloat, 4)]
        public void RegisterWidth_MatchesFormat(DisplayFormat format, int width) =>
            Assert.Equal(width, ValueFormatter.RegisterWidth(format));

        [Fact]
        public void FormatRegisterRun_PutsValueInFirstCellAndBlanksContinuations()
        {
            ushort[] regs = [0x0001, 0x0002, 0x0003, 0x0004];

            string[] longs = ValueFormatter.FormatRegisterRun(regs, DisplayFormat.LongInteger, ByteOrder.BigEndian);
            Assert.Equal(["65538", "", "196612", ""], longs);

            string[] singles = ValueFormatter.FormatRegisterRun(regs, DisplayFormat.Decimal, ByteOrder.BigEndian);
            Assert.Equal(["1", "2", "3", "4"], singles);

            string[] doubles = ValueFormatter.FormatRegisterRun(regs, DisplayFormat.DoubleFloat, ByteOrder.BigEndian);
            Assert.Equal(4, doubles.Length);
            Assert.NotEqual(string.Empty, doubles[0]);
            Assert.Equal(["", "", ""], doubles[1..]);
        }

        // ── ModSim's own label set ──────────────────────────────────────

        [Theory]
        [InlineData(SimDisplayFormat.Decimal, DisplayFormat.Integer, ByteOrder.BigEndian)]
        [InlineData(SimDisplayFormat.Hex, DisplayFormat.Hex, ByteOrder.BigEndian)]
        [InlineData(SimDisplayFormat.LongSwapped, DisplayFormat.LongInteger, ByteOrder.LittleEndian)]
        [InlineData(SimDisplayFormat.Float, DisplayFormat.Float, ByteOrder.BigEndian)]
        [InlineData(SimDisplayFormat.FloatSwapped, DisplayFormat.Float, ByteOrder.LittleEndian)]
        [InlineData(SimDisplayFormat.Double, DisplayFormat.DoubleFloat, ByteOrder.BigEndian)]
        [InlineData(SimDisplayFormat.DoubleSwapped, DisplayFormat.DoubleFloat, ByteOrder.LittleEndian)]
        public void SimFormats_MapToCoreFormatAndOrder(
            SimDisplayFormat sim, DisplayFormat format, ByteOrder order)
        {
            Assert.Equal(format, sim.ToDisplayFormat());
            Assert.Equal(order, sim.ToByteOrder());
        }

        // ── ModSim document round-trip keeps the Swapped label semantics ──

        [Theory]
        [InlineData(SimDisplayFormat.Decimal)]
        [InlineData(SimDisplayFormat.Hex)]
        [InlineData(SimDisplayFormat.LongSwapped)]
        [InlineData(SimDisplayFormat.FloatSwapped)]
        [InlineData(SimDisplayFormat.DoubleSwapped)]
        public void ModSimDocument_RoundTrip_KeepsFormat(SimDisplayFormat format)
        {
            ModSimViewModel vm = new ModSimSharp.ViewModels.ModSimViewModel { DisplayFormat = format };

            ScanDocumentState state = vm.ToDocumentState();
            ModSimViewModel restored = new ModSimSharp.ViewModels.ModSimViewModel();
            restored.ApplyDocumentState(state);

            Assert.Equal(format, restored.DisplayFormat);
        }
    }
}
