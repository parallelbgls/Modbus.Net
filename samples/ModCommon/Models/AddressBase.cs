namespace ModCommon.Models
{
    /// <summary>
    ///     Zero- or one-based addressing convention. Modbus protocol addresses on the wire
    ///     are always zero-based; the base only changes how addresses are displayed
    ///     and entered (classic ModScan lets you toggle 0/1-based addressing).
    /// </summary>
    public enum AddressBase
    {
        /// <summary>Addresses shown as entered: protocol address == displayed address.</summary>
        ZeroBased = 0,

        /// <summary>Addresses shown 1-based: displayed = protocol + 1.</summary>
        OneBased = 1,
    }
}
