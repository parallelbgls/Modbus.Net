namespace ModCommon.Models
{
    /// <summary>
    ///     ModSim32's own display-format list (Display menu, verbatim order). It
    ///     differs from ModScan's: "Decimal" here is the SIGNED 16-bit rendering, and
    ///     the multi-register entries carry the register order in the label itself
    ///     ("Long (Swapped)", "Float (Swapped)", "64-Bit Swapped") instead of a
    ///     cascade. Verified against the running reference program.
    /// </summary>
    public enum SimDisplayFormat
    {
        /// <summary>Signed 16-bit decimal.</summary>
        Decimal,

        /// <summary>Hexadecimal (0000–ffff).</summary>
        Hex,

        /// <summary>16 discrete bits.</summary>
        Binary,

        /// <summary>32-bit integer, most significant register first.</summary>
        LongInteger,

        /// <summary>32-bit integer, least significant register first.</summary>
        LongSwapped,

        /// <summary>IEEE-754 single, most significant register first.</summary>
        Float,

        /// <summary>IEEE-754 single, least significant register first.</summary>
        FloatSwapped,

        /// <summary>IEEE-754 double (4 registers), most significant register first.</summary>
        Double,

        /// <summary>IEEE-754 double (4 registers), least significant register first.</summary>
        DoubleSwapped,
    }

    public static class SimDisplayFormatExtensions
    {
        /// <summary>Per-register format used for the actual rendering.</summary>
        public static DisplayFormat ToDisplayFormat(this SimDisplayFormat format) => format switch
        {
            SimDisplayFormat.Decimal => DisplayFormat.Integer,
            SimDisplayFormat.Hex => DisplayFormat.Hex,
            SimDisplayFormat.Binary => DisplayFormat.Binary,
            SimDisplayFormat.LongInteger or SimDisplayFormat.LongSwapped => DisplayFormat.LongInteger,
            SimDisplayFormat.Float or SimDisplayFormat.FloatSwapped => DisplayFormat.Float,
            _ => DisplayFormat.DoubleFloat,
        };

        /// <summary>Register order implied by the label (Swapped = least significant first).</summary>
        public static ByteOrder ToByteOrder(this SimDisplayFormat format) => format switch
        {
            SimDisplayFormat.LongSwapped or SimDisplayFormat.FloatSwapped or SimDisplayFormat.DoubleSwapped
                => ByteOrder.LittleEndian,
            _ => ByteOrder.BigEndian,
        };
    }
}
