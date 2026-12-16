using ModCommon.Models;

namespace ModCommon.Services
{
    /// <summary>
    ///     A validated Write Register dialog result (classic ModScan32/ModSim32
    ///     "Write Register" dialog): node + protocol address + raw wire value.
    ///     Coils carry the FC05 on/off pattern (0xFF00 / 0x0000); registers carry
    ///     the 16-bit value directly.
    /// </summary>
    public readonly record struct WriteRegisterRequest(int Node, int Address, ushort Value, byte FunctionCode)
    {
        /// <summary>FC05 — write single coil.</summary>
        public const byte FcWriteSingleCoil = 0x05;

        /// <summary>FC06 — write single holding register.</summary>
        public const byte FcWriteSingleRegister = 0x06;

        public bool IsCoil => FunctionCode == FcWriteSingleCoil;
    }

    /// <summary>
    ///     Dialog-logic half of the classic Write Register dialog: parses the
    ///     Node:/Address:/Value: fields exactly as the originals accept them and
    ///     maps them onto the engine write path (coil FC05 for bit areas, holding
    ///     register FC06 for registers). Pure and fully unit-testable — no UI.
    /// </summary>
    public static class WriteRegisterController
    {
        /// <summary>
        ///     Node: field — slave/device id, 0–255. Returns false on empty,
        ///     non-numeric or out-of-range text.
        /// </summary>
        public static bool TryParseNode(string text, out int node)
        {
            node = 0;
            return int.TryParse((text ?? string.Empty).Trim(), out node) && node is >= 0 and <= 255;
        }

        /// <summary>
        ///     Address: field — protocol address, 0–65535. The originals take the
        ///     protocol address directly (no point-type 4xxxx prefix), so no base
        ///     conversion happens here.
        /// </summary>
        public static bool TryParseAddress(string text, out int address)
        {
            address = 0;
            return int.TryParse((text ?? string.Empty).Trim(), out address) && address is >= 0 and <= 0xFFFF;
        }

        /// <summary>
        ///     Value: field under the current display format. For bit areas only
        ///     "0"/"1" is accepted (mapped to the FC05 off/on pattern).
        /// </summary>
        public static bool TryParseValue(string text, PointType pointType, DisplayFormat format, out ushort value)
        {
            value = 0;
            string trimmed = (text ?? string.Empty).Trim();
            if (trimmed.Length == 0) return false;

            if (pointType.IsBitArea())
            {
                switch (trimmed)
                {
                    case "0": value = 0x0000; return true;
                    case "1": value = 0xFF00; return true;
                    default: return false;
                }
            }

            return ValueFormatter.TryParseRegister(trimmed, format, out value);
        }

        /// <summary>
        ///     Build the write request for the engine. Read-only areas (input
        ///     status / input registers) cannot be written — returns false.
        /// </summary>
        public static bool TryBuildRequest(
            string nodeText, string addressText, string valueText,
            PointType pointType, DisplayFormat format,
            out WriteRegisterRequest request)
        {
            request = default;
            if (!pointType.IsWritable()) return false;
            if (!TryParseNode(nodeText, out int node)) return false;
            if (!TryParseAddress(addressText, out int address)) return false;
            if (!TryParseValue(valueText, pointType, format, out ushort value)) return false;

            request = new WriteRegisterRequest(
                node,
                address,
                value,
                pointType.IsBitArea()
                    ? WriteRegisterRequest.FcWriteSingleCoil
                    : WriteRegisterRequest.FcWriteSingleRegister);
            return true;
        }

        /// <summary>
        ///     Local (ModSim) variant: no Node: field, and every area is writable
        ///     because the simulator owns the DataStore — coils/discrete inputs
        ///     map to FC05 semantics, registers to FC06.
        /// </summary>
        public static bool TryBuildLocalWrite(
            string addressText, string valueText,
            PointType pointType, DisplayFormat format,
            out WriteRegisterRequest request)
        {
            request = default;
            if (!TryParseAddress(addressText, out int address)) return false;
            if (!TryParseValue(valueText, pointType, format, out ushort value)) return false;

            request = new WriteRegisterRequest(
                0,
                address,
                value,
                pointType.IsBitArea()
                    ? WriteRegisterRequest.FcWriteSingleCoil
                    : WriteRegisterRequest.FcWriteSingleRegister);
            return true;
        }
    }
}
