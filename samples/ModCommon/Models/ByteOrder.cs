namespace ModCommon.Models
{
    /// <summary>
    ///     Register order for multi-word value formats (Long Integer / Floating
    ///     Point / Double Float). The original ModScan32 offers exactly two
    ///     choices, taken verbatim from Setup ▸ Display Options:
    ///     "Most Significant Register First" and "Least Significant Register First".
    /// </summary>
    public enum ByteOrder
    {
        /// <summary>Most Significant Register First — the high-order word comes first (Modbus default).</summary>
        BigEndian,

        /// <summary>Least Significant Register First — the low-order word comes first.</summary>
        LittleEndian,
    }
}
