namespace ModCommon.Models
{
    /// <summary>传输模式（`Modbus Protocol Selections` ▸ Transmission Mode，实测）。</summary>
    public enum ModbusTransmissionMode
    {
        /// <summary>`RTU`（参考件默认选中）。</summary>
        Rtu = 0,

        /// <summary>`ASCII`（LRC 成帧）。</summary>
        Ascii = 1,
    }

    /// <summary>
    ///     传输模式所属方言组（参考件同一对 ASCII/RTU 单选出现两次：STANDARD 与 DANIEL/ENRON/OMNI）。
    /// </summary>
    public enum ModbusProtocolDialect
    {
        /// <summary>`STANDARD` 组（默认）。</summary>
        Standard = 0,

        /// <summary>`DANIEL/ENRON/OMNI` 组。</summary>
        DanielEnronOmni = 1,
    }

    /// <summary>
    ///     `Connection Details ▸ Protocol Selections...` 的二级对话框内容
    ///     （docs/modscansim-parity.md §4.6b，一手取证）。
    /// </summary>
    /// <remarks>
    ///     两个数值字段的默认值直接取参考件实测：`Slave Response Timeout` = 2000 ms、
    ///     `Delay Between Polls` = 250 ms（照参考件做默认，UI 里仍可改）。
    /// </remarks>
    public sealed class ProtocolSelections
    {
        /// <summary>`Slave Response Timeout` 的参考件默认值（毫秒，实测 2000）。</summary>
        public const int DefaultResponseTimeoutMs = 2000;

        /// <summary>`Delay Between Polls` 的参考件默认值（毫秒，实测 250）。</summary>
        public const int DefaultDelayBetweenPollsMs = 250;

        /// <summary>`Transmission Mode` 的方言组（STANDARD / DANIEL·ENRON·OMNI）。</summary>
        public ModbusProtocolDialect Dialect { get; set; } = ModbusProtocolDialect.Standard;

        /// <summary>`Transmission Mode` 的成帧（RTU / ASCII，参考件默认 RTU）。</summary>
        public ModbusTransmissionMode Mode { get; set; } = ModbusTransmissionMode.Rtu;

        /// <summary>`Slave Response Timeout`（毫秒，参考件默认 2000）。</summary>
        public int ResponseTimeoutMs { get; set; } = DefaultResponseTimeoutMs;

        /// <summary>`Delay Between Polls`（毫秒，参考件默认 250）。</summary>
        public int DelayBetweenPollsMs { get; set; } = DefaultDelayBetweenPollsMs;

        /// <summary>
        ///     `Force modbus command 15 and 16 for single-point writes.`
        ///     （对不支持 FC05/FC06 的从站，单点写改走 FC15/FC16；参考件默认不勾。）
        /// </summary>
        public bool ForceMultipleWrite { get; set; }

        /// <summary>Value-for-value copy (settings / Auto-Start configs must not share instances).</summary>
        public ProtocolSelections Clone() => new()
        {
            Dialect = Dialect,
            Mode = Mode,
            ResponseTimeoutMs = ResponseTimeoutMs,
            DelayBetweenPollsMs = DelayBetweenPollsMs,
            ForceMultipleWrite = ForceMultipleWrite,
        };
    }
}
