using System.Globalization;

namespace ModCommon.Services
{
    /// <summary>
    ///     Validation for the classic ModSim "Select Service Port" dialog input:
    ///     a TCP service port number, default 502.
    /// </summary>
    public static class ServicePortInput
    {
        /// <summary>Parse the port field. Valid range 1–65535.</summary>
        public static bool TryParse(string text, out int port)
        {
            port = 0;
            return int.TryParse((text ?? string.Empty).Trim(), NumberStyles.Integer,
                       CultureInfo.InvariantCulture, out port)
                   && port is >= 1 and <= 65535;
        }
    }
}
