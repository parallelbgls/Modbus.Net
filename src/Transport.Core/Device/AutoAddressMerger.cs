namespace Transport
{

    /// <summary>
    ///     自动合并策略（对标 PLC4X ModbusReadOptimizer 的窗口式合并）。
    /// </summary>
    /// <remarks>
    ///     <para>算法：贪心滑动窗口。</para>
    ///     <list type="number">
    ///         <item>按 Area 分组（不同功能码不能合并）。</item>
    ///         <item>组内按 Address 排序。</item>
    ///         <item>
    ///             以第一个地址为窗口起点，窗口右边界 = 起点 + <see cref="MaxAddressSpan"/>。
    ///             后续地址只要 <c>endAddress ≤ 窗口右边界</c> 就合并，超出则关闭当前组、开新组。
    ///         </item>
    ///     </list>
    ///     <para>
    ///         注意：这不是 gap 阈值合并。即使窗口内存在大量未请求的地址，
    ///         只要在窗口范围内都会被合并为一次大块读取（与 PLC4X 行为一致）。
    ///     </para>
    /// </remarks>
    public class AutoAddressMerger : IAddressMerger
    {
        /// <summary>
        ///     默认实例（MaxAddressSpan = 125，对应 Modbus 单次最大寄存器数）。
        /// </summary>
        public static readonly AutoAddressMerger Default = new();

        /// <summary>
        ///     合并窗口大小（默认 125，对应 Modbus 单次最大寄存器数）。
        /// </summary>
        public int MaxAddressSpan { get; set; } = 125;

        /// <inheritdoc />
        public IReadOnlyList<ReadPlan> Merge(IReadOnlyList<AddressDescriptor> addresses)
        {
            if (addresses.Count == 0)
                return Array.Empty<ReadPlan>();

            Dictionary<string, List<AddressDescriptor>> areaGroups = new Dictionary<string, List<AddressDescriptor>>();
            foreach (AddressDescriptor addr in addresses)
            {
                string key = addr.Area.ToUpperInvariant();
                if (!areaGroups.TryGetValue(key, out List<AddressDescriptor>? list))
                {
                    list = new List<AddressDescriptor>();
                    areaGroups[key] = list;
                }
                list.Add(addr);
            }

            List<ReadPlan> plans = new List<ReadPlan>();
            foreach ((string? area, List<AddressDescriptor>? group) in areaGroups)
            {
                group.Sort((a, b) => a.Address.CompareTo(b.Address));

                int firstAddress = -1;
                int lastAddress = -1;
                int maxAddress = -1;
                List<AddressDescriptor> currentGroup = new List<AddressDescriptor>();

                foreach (AddressDescriptor addr in group)
                {
                    int elementCount = AddressMergerHelper.GetElementCount(addr, area);
                    int addrEnd = addr.Address + elementCount;

                    if (firstAddress == -1)
                    {
                        firstAddress = addr.Address;
                        lastAddress = addrEnd;
                        maxAddress = addr.Address + MaxAddressSpan;
                        currentGroup.Add(addr);
                        continue;
                    }

                    if (addrEnd > maxAddress)
                    {
                        plans.Add(new ReadPlan
                        {
                            Area = area,
                            StartAddress = firstAddress,
                            Quantity = lastAddress - firstAddress,
                            Members = currentGroup.ToArray()
                        });

                        currentGroup = new List<AddressDescriptor>();
                        firstAddress = addr.Address;
                        lastAddress = addrEnd;
                        maxAddress = addr.Address + MaxAddressSpan;
                    }
                    else
                    {
                        lastAddress = Math.Max(lastAddress, addrEnd);
                    }
                    currentGroup.Add(addr);
                }

                if (currentGroup.Count > 0)
                {
                    plans.Add(new ReadPlan
                    {
                        Area = area,
                        StartAddress = firstAddress,
                        Quantity = lastAddress - firstAddress,
                        Members = currentGroup.ToArray()
                    });
                }
            }

            return plans;
        }
    }
}
