namespace Transport.Modbus.Server
{
    /// <summary>
    ///     Opt-in slave behaviour switches for replica hosts (e.g. the ModSim32 parity sample).
    ///     Default (all members unset) keeps the strict Modbus Application Protocol V1.1b3 semantics;
    ///     only a host that explicitly supplies this object changes the wire behaviour.
    /// </summary>
    public sealed class ModbusServerCompatibilityOptions
    {
        /// <summary>
        ///     FC03 (read holding registers) skips the protocol's 1..125 quantity cap and accepts
        ///     quantity 0 as a normal empty response (<c>03 00</c>). Address/range policy still applies.
        /// </summary>
        public bool UnboundedHoldingRegisterQuantity { get; set; }

        /// <summary>
        ///     Optional per-request gate: <c>(unitId, functionCode, startAddress, quantity) =&gt; served</c>.
        ///     When it returns <c>false</c> the request is answered with ILLEGAL_DATA_ADDRESS (0x02)
        ///     using the profile's declared error frame instead of being silently ignored.
        /// </summary>
        public Func<byte, byte, int, int, bool>? RequestGate { get; set; }
    }
}
