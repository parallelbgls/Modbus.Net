using System.Globalization;
using Transport.Configuration;

namespace ModCommon.Models
{
    /// <summary>
    ///     Every field of the classic Connection Details dialog that has to survive a
    ///     restart / an Auto-Start round-trip (docs/modscansim-parity.md §4.1).
    ///     Values are kept as the verbatim combo-box text the dialog shows, so a
    ///     persisted file stays readable and comparable with the reference UI.
    /// </summary>
    public sealed class ConnectionSettings
    {
        /// <summary>0 = Remote modbusTCP Server, 1 = Remote TELNET Server, 2..33 = COM1..COM32.</summary>
        public int ConnectUsingIndex { get; set; }

        public string Host { get; set; } = "127.0.0.1";

        public string PortText { get; set; } = "502";

        public string ComPort { get; set; } = "COM1";

        public string BaudRate { get; set; } = "9600";

        public string WordLength { get; set; } = "8";

        public string Parity { get; set; } = "NONE";

        public string StopBits { get; set; } = "1";

        public bool WaitForDsr { get; set; }

        public bool WaitForCts { get; set; }

        public string DtrControl { get; set; } = "Disable";

        public string RtsControl { get; set; } = "Disable";

        public string RtsBeforeDelayText { get; set; } = "0";

        public string RtsAfterDelayText { get; set; } = "0";

        /// <summary>
        ///     `Protocol Selections...` 二级对话框的五项（parity §4.6b）。老配置里没有这一段时
        ///     用参考件默认值（见 <see cref="ProtocolSelections" />）。
        /// </summary>
        public ProtocolSelections Protocol { get; set; } = new();

        /// <summary>
        ///     True when the dialog's <c>Connect Using:</c> selection is one of the
        ///     Direct-Connection (serial) entries — 0/1 are the two network transports.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsSerial => ConnectUsingIndex >= 2;

        /// <summary>The COM port implied by the cascade selection (COM1 for index 2).</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public string ComPortFromCascade => ConnectUsingIndex >= 2 ? "COM" + (ConnectUsingIndex - 1) : ComPort;
    }

    /// <summary>
    ///     Pure mapping between the dialog's verbatim text values and the transport
    ///     options that actually configure the serial port.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         <c>Any</c> / unknown text falls back to the documented dialog defaults
    ///         (9600-8-N-1, DTR/RTS Disable, 0 ms delays) instead of throwing: a hand-edited
    ///         settings file must not stop the window from opening.
    ///     </para>
    ///     <para>
    ///         🔴 <c>Wait for DSR / CTS</c> 与其它字段不同：它们不是文本，<see cref="System.IO.Ports.SerialPort" />
    ///         也没有对应开关，落地只能改 Win32 DCB 位（<c>fDsrSensitivity</c> / <c>fOutxCtsFlow</c>，
    ///         见 <see cref="System.IO.Ports.SerialPort.BaseStream" /> 所在句柄上的 GetCommState/SetCommState）。
    ///         传输层已接（`ComTransportOptions.WaitForDsr/WaitForCts`），**仅 Windows 生效**；
    ///         其余平台静默跳过并留日志。
    ///     </para>
    /// </remarks>
    public static class ConnectionSettingsMapper
    {
        public const int DefaultBaudRate = 9600;

        public static int ParseBaudRate(string? text) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value > 0
                ? value
                : DefaultBaudRate;

        public static int ParseDataBits(string? text) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                ? Math.Clamp(value, 5, 8)
                : 8;

        public static int ParseStopBits(string? text) =>
            string.Equals(text?.Trim(), "2", StringComparison.Ordinal) ? 2 : 1;

        public static System.IO.Ports.Parity ParseParity(string? text) =>
            text?.Trim().ToUpperInvariant() switch
            {
                "ODD" => System.IO.Ports.Parity.Odd,
                "EVEN" => System.IO.Ports.Parity.Even,
                _ => System.IO.Ports.Parity.None,
            };

        public static int ParseDelayMs(string? text) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value > 0
                ? value
                : 0;

        public static SerialDtrControl ParseDtrControl(string? text) =>
            text?.Trim() switch
            {
                "Disable" => SerialDtrControl.Disable,
                "Enable" => SerialDtrControl.Enable,
                "Handshake" => SerialDtrControl.Handshake,
                _ => SerialDtrControl.Unspecified,
            };

        public static SerialRtsControl ParseRtsControl(string? text) =>
            text?.Trim() switch
            {
                "Disable" => SerialRtsControl.Disable,
                "Enable" => SerialRtsControl.Enable,
                "Handshake" => SerialRtsControl.Handshake,
                "Toggle" => SerialRtsControl.Toggle,
                "Manual" => SerialRtsControl.Manual,
                _ => SerialRtsControl.Unspecified,
            };
    }
}
