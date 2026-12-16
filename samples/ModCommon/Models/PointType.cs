namespace ModCommon.Models
{
    /// <summary>
    ///     MODBUS Point Type — the four classic Modbus data areas as ModScan32 presents them.
    /// </summary>
    public enum PointType
    {
        /// <summary>Function code 01 — coils (read/write bits).</summary>
        CoilStatus = 0x01,

        /// <summary>Function code 02 — discrete inputs (read-only bits).</summary>
        InputStatus = 0x02,

        /// <summary>Function code 03 — holding registers (read/write 16-bit).</summary>
        HoldingRegister = 0x03,

        /// <summary>Function code 04 — input registers (read-only 16-bit).</summary>
        InputRegister = 0x04,
    }

    public static class PointTypeExtensions
    {
        /// <summary>Classic ModScan display label, e.g. "03: HOLDING REGISTER".</summary>
        public static string ToDisplayLabel(this PointType type) => type switch
        {
            PointType.CoilStatus => "01: COIL STATUS",
            PointType.InputStatus => "02: INPUT STATUS",
            PointType.HoldingRegister => "03: HOLDING REGISTER",
            PointType.InputRegister => "04: INPUT REGISTER",
            _ => string.Empty,
        };

        /// <summary>Whether this area is writable by the master (single-point write).</summary>
        public static bool IsWritable(this PointType type) =>
            type is PointType.CoilStatus or PointType.HoldingRegister;

        /// <summary>Whether this area carries bit values (coils / discrete) vs 16-bit registers.</summary>
        public static bool IsBitArea(this PointType type) =>
            type is PointType.CoilStatus or PointType.InputStatus;

        /// <summary>The Modbus function code used to read this area.</summary>
        public static byte ReadFunctionCode(this PointType type) => (byte)type;
    }
}
