namespace Transport
{

    /// <summary>
    ///     一次合并读取计划。
    /// </summary>
    /// <remarks>
    ///     对标 PLC4X ModbusReadOptimizer.OptimizedRead：
    ///     合并后的 mergedTag → StartAddress + Quantity，
    ///     原始 tags → Members 列表。
    /// </remarks>
    public class ReadPlan
    {
        /// <summary>
        ///     区域（如 "4X", "0X", "DB1"）
        /// </summary>
        public string Area { get; init; } = string.Empty;

        /// <summary>
        ///     合并后的起始地址
        /// </summary>
        public int StartAddress { get; init; }

        /// <summary>
        ///     合并后要读取的寄存器/线圈总数
        /// </summary>
        public int Quantity { get; init; }

        /// <summary>
        ///     该块涵盖的原始地址描述符（保持原始 DataType / Scale / DecimalPlaces 等）
        /// </summary>
        public IReadOnlyList<AddressDescriptor> Members { get; init; } = Array.Empty<AddressDescriptor>();
    }
}
