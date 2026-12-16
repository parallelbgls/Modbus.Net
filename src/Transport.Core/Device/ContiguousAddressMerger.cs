namespace Transport
{

    /// <summary>
    ///     连续地址合并策略（对标 Modbus.Net AddressCombinerContinus）。
    /// </summary>
    /// <remarks>
    ///     <para>算法：gap 式合并。</para>
    ///     <list type="number">
    ///         <item>按 Area 分组。</item>
    ///         <item>组内按 Address 排序。</item>
    ///         <item>相邻地址间如有 gap（下一地址的起始 &gt; 上一地址的末尾）则拆分。</item>
    ///         <item>合并后的组若超过 <see cref="MaxLength"/> 字节则进一步拆分。</item>
    ///     </list>
    /// </remarks>
    public class ContiguousAddressMerger : IAddressMerger
    {
        /// <summary>
        ///     单次读取的最大字节数（默认 250 = 125 寄存器 × 2 字节）。
        /// </summary>
        public int MaxLength { get; set; } = 250;

        /// <inheritdoc />
        public IReadOnlyList<ReadPlan> Merge(IReadOnlyList<AddressDescriptor> addresses)
        {
            if (addresses.Count == 0)
                return Array.Empty<ReadPlan>();

            Dictionary<string, List<AddressDescriptor>> areaGroups = GroupByArea(addresses);
            List<ReadPlan> plans = new List<ReadPlan>();

            foreach ((string? area, List<AddressDescriptor>? group) in areaGroups)
            {
                group.Sort((a, b) => a.Address.CompareTo(b.Address));
                List<ReadPlan> rawPlans = BuildContiguousPlans(area, group);
                plans.AddRange(SplitOversized(rawPlans));
            }

            return plans;
        }

        private static Dictionary<string, List<AddressDescriptor>> GroupByArea(IReadOnlyList<AddressDescriptor> addresses)
        {
            Dictionary<string, List<AddressDescriptor>> groups = new Dictionary<string, List<AddressDescriptor>>();
            foreach (AddressDescriptor addr in addresses)
            {
                string key = addr.Area.ToUpperInvariant();
                if (!groups.TryGetValue(key, out List<AddressDescriptor>? list))
                {
                    list = new List<AddressDescriptor>();
                    groups[key] = list;
                }
                list.Add(addr);
            }
            return groups;
        }

        /// <summary>
        ///     构建连续组（gap 式：任何间隙都拆分）。
        /// </summary>
        private static List<ReadPlan> BuildContiguousPlans(string area, List<AddressDescriptor> sorted)
        {
            List<ReadPlan> plans = new List<ReadPlan>();
            List<AddressDescriptor> current = new List<AddressDescriptor>();
            int firstAddress = -1;
            int preEnd = -1;

            foreach (AddressDescriptor addr in sorted)
            {
                int elementCount = AddressMergerHelper.GetElementCount(addr, area);
                int addrEnd = addr.Address + elementCount;

                if (firstAddress == -1)
                {
                    firstAddress = addr.Address;
                    current.Add(addr);
                    preEnd = addrEnd;
                    continue;
                }

                // 如果有间隙（任何 gap > 0）→ 拆分
                if (addr.Address > preEnd)
                {
                    plans.Add(new ReadPlan
                    {
                        Area = area,
                        StartAddress = firstAddress,
                        Quantity = preEnd - firstAddress,
                        Members = current.ToArray()
                    });
                    current = new List<AddressDescriptor>();
                    firstAddress = addr.Address;
                }

                preEnd = Math.Max(preEnd, addrEnd);
                current.Add(addr);
            }

            if (current.Count > 0)
            {
                plans.Add(new ReadPlan
                {
                    Area = area,
                    StartAddress = firstAddress,
                    Quantity = preEnd - firstAddress,
                    Members = current.ToArray()
                });
            }

            return plans;
        }

        /// <summary>
        ///     拆分超大组（超过 MaxLength 字节的部分拆为独立计划）。
        /// </summary>
        private List<ReadPlan> SplitOversized(List<ReadPlan> plans)
        {
            List<ReadPlan> result = new List<ReadPlan>();
            foreach (ReadPlan plan in plans)
            {
                // 按字节拆，每个 address 单元 = 2 字节（寄存器）或 1 bit（线圈简化处理）
                int unitBytes = plan.Area is "0X" or "1X" ? 1 : 2;
                int maxUnits = Math.Max(1, MaxLength / unitBytes);
                int remaining = plan.Quantity;

                if (remaining <= maxUnits)
                {
                    result.Add(plan);
                    continue;
                }

                // 超长 → 拆分
                int offset = 0;
                while (remaining > 0)
                {
                    int chunk = Math.Min(remaining, maxUnits);
                    AddressDescriptor[] chunkMembers = plan.Members
                        .Where(m => m.Address >= plan.StartAddress + offset
                                 && m.Address < plan.StartAddress + offset + chunk)
                        .ToArray();

                    result.Add(new ReadPlan
                    {
                        Area = plan.Area,
                        StartAddress = plan.StartAddress + offset,
                        Quantity = chunk,
                        Members = chunkMembers
                    });

                    offset += chunk;
                    remaining -= chunk;
                }
            }
            return result;
        }
    }
}
