using System.Globalization;
using ModCommon.Models;

namespace ModCommon.Services
{
    /// <summary>
    ///     Converts between the Modbus zero-based wire address and the displayed/entered
    ///     address under the selected <see cref="AddressBase"/>. The protocol always speaks
    ///     zero-based addresses; only the human-facing text changes.
    /// </summary>
    public static class AddressConverter
    {
        /// <summary>Convert a user-entered address to the zero-based protocol address.</summary>
        public static int ToProtocolAddress(int entered, AddressBase basis) =>
            basis == AddressBase.OneBased ? entered - 1 : entered;

        /// <summary>Convert a zero-based protocol address to the display/entry value.</summary>
        public static int ToDisplayAddress(int protocol, AddressBase basis) =>
            basis == AddressBase.OneBased ? protocol + 1 : protocol;

        /// <summary>
        ///     Parse user-entered address text ("0001", "1", "0x10") to a zero-based protocol
        ///     address, honouring the address base. Returns false on invalid/empty text.
        /// </summary>
        public static bool TryParse(string text, AddressBase basis, out int protocolAddress) =>
            TryParse(text, basis, false, out protocolAddress);

        /// <summary>
        ///     Parse the ModScan main-window Address text. When <paramref name="hexDigits"/>
        ///     is on (Setup ▸ Display Options ▸ Hex Addresses) the digits are hexadecimal and
        ///     the value is still one-based — measured: "0258" polls wire 599, "0600" polls
        ///     wire 1535 (docs/modscansim-parity.md §7.1).
        /// </summary>
        public static bool TryParse(string text, AddressBase basis, bool hexDigits, out int protocolAddress)
        {
            protocolAddress = 0;
            string trimmed = (text ?? string.Empty).Trim();
            if (trimmed.Length == 0) return false;

            int entered;
            if (hexDigits)
            {
                if (!int.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out entered))
                    return false;
            }
            else if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("0X", StringComparison.OrdinalIgnoreCase))
            {
                if (!int.TryParse(trimmed[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out entered))
                    return false;
            }
            else if (!int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out entered))
            {
                return false;
            }

            int protocol = ToProtocolAddress(entered, basis);
            if (protocol < 0 || protocol > 0xFFFF) return false;

            protocolAddress = protocol;
            return true;
        }

        /// <summary>Format a zero-based protocol address for display under the given base.</summary>
        public static string Format(int protocolAddress, AddressBase basis) =>
            ToDisplayAddress(protocolAddress, basis).ToString("D", CultureInfo.InvariantCulture);
    }
}
