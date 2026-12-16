namespace ModCommon.Models
{
    /// <summary>
    ///     Immutable poll definition, mirroring the ModScan1 child-window fields.
    /// </summary>
    public sealed record PollDefinition
    {
        /// <summary>Zero-based start address.</summary>
        public required int StartAddress { get; init; }

        /// <summary>Number of points to poll (bits for 01/02, registers for 03/04).</summary>
        public required int Length { get; init; }

        /// <summary>Slave / device id (1..247).</summary>
        public byte DeviceId { get; init; } = 1;

        /// <summary>MODBUS Point Type (function code).</summary>
        public PointType PointType { get; init; } = PointType.HoldingRegister;

        /// <summary>Poll interval in milliseconds; clamped to [50, 60000].</summary>
        public int IntervalMs { get; init; } = 1000;

        /// <summary>
        ///     `Delay Between Polls`（毫秒，Protocol Selections，parity §4.6b）。
        /// </summary>
        /// <remarks>
        ///     🔴 真机取证：Remote modbusTCP Server + 单报文扫描下，
        ///     轮询周期恒等于 <see cref="IntervalMs" />，与该项**无关**（scan1000 配 delay 0/500/2000 →
        ///     1000.1/999.6/1000.1 ms；scan200 配 0/150/1000 → 200.5/201.1/202.2 ms）；串口 RTU 则是
        ///     **周期下限**，实测周期 = max(Scan Rate, Delay)（S0=1000.0 / S500=1000.0 / S1000=1008.8 /
        ///     S2000=2006.3 ms …）。故本字段只承载「文档/连接参数里的值」，两条路径的合成都在
        ///     ViewModel 组装时按路径折进 <see cref="IntervalMs" />，轮询循环不再据它延时。
        /// </remarks>
        public int DelayBetweenPollsMs { get; init; }
    }
}
