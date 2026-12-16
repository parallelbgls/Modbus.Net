namespace ModCommon.Models
{
    /// <summary>
    ///     Display format for register values, mirroring ModScan32's Display Options.
    ///     The multi-word formats (Integer / Long Integer / Double Float) currently
    ///     render each register as decimal — byte-order-aware multi-word rendering
    ///     is not wired yet; the enum members exist so the Setup menu can be a
    ///     verbatim copy of the original.
    /// </summary>
    public enum DisplayFormat
    {
        /// <summary>Unsigned Decimal (ModScan default for registers; menu label "Unsigned Decimal").</summary>
        Decimal,

        /// <summary>Hexadecimal.</summary>
        Hex,

        /// <summary>IEEE-754 single precision float across two consecutive registers (menu label "Floating Point").</summary>
        Float,

        /// <summary>Binary (16 bits).</summary>
        Binary,

        /// <summary>16-bit signed integer (renders decimal until multi-word rendering lands).</summary>
        Integer,

        /// <summary>32-bit integer across two registers (renders per-register decimal for now).</summary>
        LongInteger,

        /// <summary>IEEE-754 double across four registers (renders per-register decimal for now).</summary>
        DoubleFloat,
    }
}
