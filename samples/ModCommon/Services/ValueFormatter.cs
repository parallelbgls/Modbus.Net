using System.Buffers.Binary;
using System.Globalization;
using ModCommon.Models;

namespace ModCommon.Services
{
    /// <summary>
    ///     Formats raw register/coil values for display in every <see cref="DisplayFormat"/>,
    ///     and parses user-entered display text back to raw values for single-point writes.
    ///     Pure functions — fully unit-testable, no UI dependency.
    /// </summary>
    public static class ValueFormatter
    {
        /// <summary>Format one 16-bit register according to the display format.</summary>
        public static string FormatRegister(ushort value, DisplayFormat format) => format switch
        {
            DisplayFormat.Decimal => value.ToString("D", CultureInfo.InvariantCulture),
            DisplayFormat.Integer => FormatSignedRegister(value),
            DisplayFormat.Hex => value.ToString("X4", CultureInfo.InvariantCulture),
            DisplayFormat.Binary => Convert.ToString(value, 2).PadLeft(16, '0'),
            _ => value.ToString("D", CultureInfo.InvariantCulture),
        };

        /// <summary>Format a bit (coil / discrete input) as the classic 0/1 text.</summary>
        public static string FormatBit(bool value) => value ? "1" : "0";

        // ── Classic single-line data cells (ModScan.i / ModSim.f): "40001: <00000>" ──

        /// <summary>
        ///     Classic register cell: address, colon+space, then the value in angle
        ///     brackets zero-padded to 5 decimal digits — e.g. "40001: &lt;00000&gt;".
        /// </summary>
        public static string FormatClassicCell(string addressText, ushort value) =>
            string.Concat(addressText, ": <", value.ToString("D5", CultureInfo.InvariantCulture), ">");

        /// <summary>Classic bit cell — the 0/1 state padded to 5 digits: "00001: &lt;00001&gt;".</summary>
        public static string FormatClassicBitCell(string addressText, bool value) =>
            FormatClassicCell(addressText, value ? (ushort)1 : (ushort)0);

        /// <summary>
        ///     Classic cell for non-decimal display formats (Hex/Binary): the formatted
        ///     text is bracketed verbatim (no zero padding).
        /// </summary>
        public static string FormatClassicRawCell(string addressText, string formattedValue) =>
            string.Concat(addressText, ": <", formattedValue, ">");

        /// <summary>
        ///     Float / Double cell: address, colon+space, then the bare value. The
        ///     reference prints no angle brackets for these formats — measured
        ///     "40600:  1.2346" / "40600:    0.029321" (docs/modscansim-parity.md §7.1).
        /// </summary>
        public static string FormatClassicPlainCell(string addressText, string formattedValue) =>
            string.Concat(addressText, ": ", formattedValue);

        /// <summary>
        ///     Float text as the reference prints it: fixed 4 decimals, switching to the
        ///     scientific form below 0.001. Measured: 1.2345678 → "1.2346",
        ///     0.0056789 → "0.0057", 0.0009 → "9.00e-004", 0.0001234 → "1.23e-004".
        /// </summary>
        public static string FormatFloatText(float value) =>
            Math.Abs(value) < 0.001f
                ? value.ToString("0.00e-000", CultureInfo.InvariantCulture)
                : value.ToString("0.0000", CultureInfo.InvariantCulture);

        /// <summary>
        ///     Double text as the reference prints it: fixed 6 decimals, no small-value
        ///     switch. Measured: 1234.5678901234 → "1234.567890", 0.0293209888 →
        ///     "0.029321", 1.234e-7 → "0.000000".
        /// </summary>
        public static string FormatDoubleText(double value) =>
            value.ToString("0.000000", CultureInfo.InvariantCulture);

        // ── ModSim classic cells (docs/ui-standard-modscansim.md §4): the ORIGINAL ModSim32 renders "40001:<00000>" — colon with
        //    NO space (13 character cells, 144px entry pitch). The spaced variants
        //    above are ModScan semantics and must not change; ModSim views use these. ──

        /// <summary>
        ///     ModSim register cell: address, colon (no space), then the value in
        ///     angle brackets zero-padded to 5 decimal digits — e.g. "40001:&lt;00000&gt;".
        /// </summary>
        public static string FormatClassicSimCell(string addressText, ushort value) =>
            string.Concat(addressText, ":<", value.ToString("D5", CultureInfo.InvariantCulture), ">");

        /// <summary>ModSim bit cell — the 0/1 state padded to 5 digits: "00001:&lt;00001&gt;".</summary>
        public static string FormatClassicSimBitCell(string addressText, bool value) =>
            FormatClassicSimCell(addressText, value ? (ushort)1 : (ushort)0);

        /// <summary>
        ///     ModSim cell for non-decimal display formats (Hex/Binary/Float): the
        ///     formatted text is bracketed verbatim (no zero padding), colon without
        ///     a following space.
        /// </summary>
        public static string FormatClassicSimRawCell(string addressText, string formattedValue) =>
            string.Concat(addressText, ":<", formattedValue, ">");

        /// <summary>
        ///     Classic point-type-prefixed display address (Modbus 4-zone convention):
        ///     coils 0xxxx, discrete inputs 1xxxx, input registers 3xxxx, holding
        ///     registers 4xxxx. Protocol address 0 of a holding register → "40001".
        /// </summary>
        public static string FormatClassicAddress(int protocolAddress, PointType type)
        {
            int prefix = type switch
            {
                PointType.CoilStatus => 0,
                PointType.InputStatus => 1,
                PointType.InputRegister => 3,
                _ => 4, // HoldingRegister
            };
            return (prefix * 10000 + protocolAddress + 1).ToString("D5", CultureInfo.InvariantCulture);
        }

        /// <summary>
        ///     Format two consecutive registers (high, low — big-endian wire order) as one
        ///     IEEE-754 single-precision float. Returns null when fewer than 2 registers.
        /// </summary>
        public static string? FormatFloat(ushort high, ushort low)
        {
            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteUInt16BigEndian(bytes, high);
            BinaryPrimitives.WriteUInt16BigEndian(bytes[2..], low);
            float f = BinaryPrimitives.ReadSingleBigEndian(bytes);
            return FormatFloatText(f);
        }

        /// <summary>
        ///     Format two consecutive registers as one 32-bit signed integer.
        ///     MSRF = the first register holds the high word, LSRF = the second does.
        /// </summary>
        public static string FormatLongInteger(ushort first, ushort second, ByteOrder order)
        {
            uint raw = order == ByteOrder.BigEndian
                ? ((uint)first << 16) | second
                : ((uint)second << 16) | first;
            return ((int)raw).ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>
        ///     Format two consecutive registers as one IEEE-754 single-precision float,
        ///     honouring the classic MSRF / LSRF register order.
        /// </summary>
        public static string FormatFloat(ushort first, ushort second, ByteOrder order)
        {
            Span<byte> bytes = stackalloc byte[4];
            ushort high = order == ByteOrder.BigEndian ? first : second;
            ushort low = order == ByteOrder.BigEndian ? second : first;
            BinaryPrimitives.WriteUInt16BigEndian(bytes, high);
            BinaryPrimitives.WriteUInt16BigEndian(bytes[2..], low);
            return FormatFloatText(BinaryPrimitives.ReadSingleBigEndian(bytes));
        }

        /// <summary>
        ///     Format four consecutive registers as one IEEE-754 double, honouring the
        ///     classic MSRF (first register = most significant word) / LSRF order.
        /// </summary>
        public static string FormatDoubleFloat(ushort w0, ushort w1, ushort w2, ushort w3, ByteOrder order)
        {
            Span<ushort> words = [w0, w1, w2, w3];
            if (order == ByteOrder.LittleEndian)
                words.Reverse();

            Span<byte> bytes = stackalloc byte[8];
            for (int i = 0; i < 4; i++)
                BinaryPrimitives.WriteUInt16BigEndian(bytes[(i * 2)..], words[i]);

            return FormatDoubleText(BinaryPrimitives.ReadDoubleBigEndian(bytes));
        }

        /// <summary>Number of 16-bit registers one value of this format occupies.</summary>
        public static int RegisterWidth(DisplayFormat format) => format switch
        {
            DisplayFormat.LongInteger => 2,
            DisplayFormat.Float => 2,
            DisplayFormat.DoubleFloat => 4,
            _ => 1,
        };

        /// <summary>
        ///     Format a whole register run for the given display format, returning one
        ///     display value per visible cell. Multi-register formats put the value in
        ///     the FIRST cell of their span and leave the continuation cells empty (the
        ///     reference help documents only the first-address rendering).
        /// </summary>
        public static string[] FormatRegisterRun(ReadOnlySpan<ushort> registers, DisplayFormat format, ByteOrder order)
        {
            string[] result = new string[registers.Length];
            int width = RegisterWidth(format);
            for (int i = 0; i < registers.Length; i++)
            {
                if (i % width != 0)
                {
                    result[i] = string.Empty;
                    continue;
                }

                result[i] = width switch
                {
                    2 when i + 1 < registers.Length => format == DisplayFormat.Float
                        ? FormatFloat(registers[i], registers[i + 1], order)
                        : FormatLongInteger(registers[i], registers[i + 1], order),
                    4 when i + 3 < registers.Length => FormatDoubleFloat(
                        registers[i], registers[i + 1], registers[i + 2], registers[i + 3], order),
                    _ => FormatRegister(registers[i], format),
                };
            }

            return result;
        }

        /// <summary>Signed 16-bit rendering used by the "Integer" format.</summary>
        public static string FormatSignedRegister(ushort value) => ((short)value).ToString(CultureInfo.InvariantCulture);

        /// <summary>Parse display text back into a 16-bit register value.</summary>
        ///     Hex accepts optional "0x" prefix. Returns false on failure (no throw).
        /// </summary>
        public static bool TryParseRegister(string text, DisplayFormat format, out ushort value)
        {
            value = 0;
            string trimmed = (text ?? string.Empty).Trim();
            if (trimmed.Length == 0) return false;

            return format switch
            {
                DisplayFormat.Hex => ushort.TryParse(
                    trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ||
                    trimmed.StartsWith("0X", StringComparison.OrdinalIgnoreCase)
                        ? trimmed[2..] : trimmed,
                    NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value),

                DisplayFormat.Binary => ParseBinary(trimmed, out value),

                // Decimal and Float single-point writes land as an integer register value.
                _ => ushort.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out value),
            };
        }

        /// <summary>Parse a float string into two consecutive registers (high, low).</summary>
        public static bool TryParseFloat(string text, out ushort high, out ushort low)
        {
            high = low = 0;
            if (!float.TryParse((text ?? string.Empty).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float f))
                return false;

            Span<byte> bytes = stackalloc byte[4];
            BinaryPrimitives.WriteSingleBigEndian(bytes, f);
            high = BinaryPrimitives.ReadUInt16BigEndian(bytes);
            low = BinaryPrimitives.ReadUInt16BigEndian(bytes[2..]);
            return true;
        }

        private static bool ParseBinary(string text, out ushort value)
        {
            value = 0;
            string bits = text.Trim();
            if (bits.Length == 0 || bits.Length > 16) return false;
            foreach (char c in bits)
            {
                if (c is not ('0' or '1')) return false;
                value = (ushort)((value << 1) | (c == '1' ? 1 : 0));
            }
            return true;
        }
    }
}
