namespace Transport
{

    /// <summary>
    ///     数字跳跃合并策略（对标 Modbus.Net AddressCombinerNumericJump）。
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         在 <see cref="ContiguousAddressMerger"/> 的基础上，
    ///         允许合并相邻的连续组，只要它们之间的 gap 不超过跳跃预算。
    ///     </para>
    ///     <para>典型场景：地址分布在 40001-40010 和 40050-40060，
    ///     中间 40 个寄存器为空。如果 JumpBytes ≥ 80（40×2 字节），则合并为一次读取。</para>
    /// </remarks>
    public class NumericJumpAddressMerger : IAddressMerger
    {
        /// <summary>
        ///     单次读取的最大字节数。
        /// </summary>
        public int MaxLength { get; set; } = 250;

        /// <summary>
        ///     允许跳过的字节数预算。相邻组的 gap（字节）从预算中扣除，预算耗尽则停止合并。
        /// </summary>
        public int JumpBytes { get; set; }

        /// <inheritdoc />
        public IReadOnlyList<ReadPlan> Merge(IReadOnlyList<AddressDescriptor> addresses)
        {
            if (addresses.Count == 0)
                return Array.Empty<ReadPlan>();

            // Step 1: 先用 ContiguousAddressMerger 做基础 gap 拆分
            ContiguousAddressMerger baseMerger = new ContiguousAddressMerger { MaxLength = MaxLength };
            IReadOnlyList<ReadPlan> basePlans = baseMerger.Merge(addresses);

            if (basePlans.Count <= 1)
                return basePlans;

            // Step 2: 按 Area 分组现有的 plans
            Dictionary<string, List<ReadPlan>> areaPlans = new Dictionary<string, List<ReadPlan>>();
            foreach (ReadPlan plan in basePlans)
            {
                if (!areaPlans.TryGetValue(plan.Area, out List<ReadPlan>? list))
                {
                    list = new List<ReadPlan>();
                    areaPlans[plan.Area] = list;
                }
                list.Add(plan);
            }

            // Step 3: 对每组，从小到大尝试合并相邻 plans
            List<ReadPlan> result = new List<ReadPlan>();
            foreach ((string? area, List<ReadPlan>? plans) in areaPlans)
            {
                result.AddRange(MergeByJump(area, plans));
            }

            return result;
        }

        private List<ReadPlan> MergeByJump(string area, List<ReadPlan> plans)
        {
            if (plans.Count <= 1)
                return plans;

            // 按 StartAddress 排序
            plans.Sort((a, b) => a.StartAddress.CompareTo(b.StartAddress));

            // 计算每组之间的 gap（地址单元数），按 gap 从小到大尝试合并
            List<(int Index, int Gap, ReadPlan Prev, ReadPlan Next)> gaps = new List<(int Index, int Gap, ReadPlan Prev, ReadPlan Next)>();
            for (int i = 1; i < plans.Count; i++)
            {
                int prevEnd = plans[i - 1].StartAddress + plans[i - 1].Quantity;
                int gapUnits = plans[i].StartAddress - prevEnd;
                if (gapUnits > 0)
                {
                    gaps.Add((i - 1, gapUnits, plans[i - 1], plans[i]));
                }
            }

            // 按 gap 从小到大排序
            gaps.Sort((a, b) => a.Gap.CompareTo(b.Gap));

            int jumpBudget = JumpBytes;
            int unitBytes = area is "0X" or "1X" ? 1 : 2;
            HashSet<int> mergedSet = new HashSet<int>(); // 已合并的 plan 索引

            foreach ((int Index, int Gap, ReadPlan Prev, ReadPlan Next) gap in gaps)
            {
                if (mergedSet.Contains(gap.Index) || mergedSet.Contains(gap.Index + 1))
                    continue; // 已被合并

                int gapBytes = gap.Gap * unitBytes;
                int totalBytes = (gap.Prev.Quantity + gap.Next.Quantity) * unitBytes + gapBytes;

                if (totalBytes > MaxLength)
                    continue; // 合并后超长

                jumpBudget -= gapBytes;
                if (jumpBudget < 0)
                    break;

                // 合并
                mergedSet.Add(gap.Index);
                mergedSet.Add(gap.Index + 1);

                ReadPlan merged = new ReadPlan
                {
                    Area = area,
                    StartAddress = Math.Min(gap.Prev.StartAddress, gap.Next.StartAddress),
                    Quantity = gap.Next.StartAddress + gap.Next.Quantity - gap.Prev.StartAddress,
                    Members = gap.Prev.Members.Concat(gap.Next.Members).ToArray()
                };

                // 替换 plans 列表中的引用（用标记表示已合并）
                plans[gap.Index] = merged;
                plans[gap.Index + 1] = null!;
            }

            return plans.Where(p => p != null).ToList();
        }
    }
}
