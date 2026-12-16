namespace Transport
{

    /// <summary>
    ///     百分比跳跃合并策略（对标 Modbus.Net AddressCombinerPercentageJump）。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         在 <see cref="ContiguousAddressMerger"/> 的基础上，
    ///         允许合并相邻的连续组，跳跃预算 = 总字节数 × <see cref="Percentage"/> / 100。
    ///     </para>
    /// </remarks>
    public class PercentageJumpAddressMerger : IAddressMerger
    {
        /// <summary>
        ///     单次读取的最大字节数。
        /// </summary>
        public int MaxLength { get; set; } = 250;

        /// <summary>
        ///     允许跳过的字节百分比（0-100）。
        ///     跳跃预算 = 所有地址的总字节数 × Percentage / 100。
        /// </summary>
        public double Percentage { get; set; }

        /// <inheritdoc />
        public IReadOnlyList<ReadPlan> Merge(IReadOnlyList<AddressDescriptor> addresses)
        {
            if (addresses.Count == 0)
                return Array.Empty<ReadPlan>();

            int totalBytes = 0;
            foreach (AddressDescriptor addr in addresses)
            {
                int elementCount = AddressMergerHelper.GetElementCount(addr, addr.Area.ToUpperInvariant());
                int unitBytes = addr.Area.ToUpperInvariant() is "0X" or "1X" ? 1 : 2;
                totalBytes += elementCount * unitBytes;
            }

            int jumpBytes = (int)(totalBytes * Percentage / 100.0);

            NumericJumpAddressMerger merger = new NumericJumpAddressMerger
            {
                MaxLength = MaxLength,
                JumpBytes = jumpBytes
            };

            return merger.Merge(addresses);
        }
    }
}
