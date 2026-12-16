namespace Transport.Tests
{

    public class NumericJumpAddressMergerTests
    {
        [Fact]
        public void Merge_SmallGapWithinJumpBudget_Merges()
        {
            // 40001 和 40010 之间 gap=9 registers = 18 bytes, jumpBudget=20 → 合并
            NumericJumpAddressMerger merger = new NumericJumpAddressMerger { JumpBytes = 20, MaxLength = 250 };
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "a1", Area = "4X", Address = 40001, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a2", Area = "4X", Address = 40010, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);

            Assert.Single(result);
            Assert.Equal(40001, result[0].StartAddress);
            Assert.Equal(10, result[0].Quantity); // covers 40001-40010
        }

        [Fact]
        public void Merge_GapExceedsJumpBudget_Splits()
        {
            // gap=9 registers = 18 bytes, jumpBudget=10 → 不合并
            NumericJumpAddressMerger merger = new NumericJumpAddressMerger { JumpBytes = 10, MaxLength = 250 };
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "a1", Area = "4X", Address = 40001, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a2", Area = "4X", Address = 40010, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);

            Assert.Equal(2, result.Count);
        }

        [Fact]
        public void Merge_MergedGroupExceedsMaxLength_Skips()
        {
            // 两个大组合并后超过 MaxLength → 跳过该合并
            NumericJumpAddressMerger merger = new NumericJumpAddressMerger { JumpBytes = 200, MaxLength = 10 };
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "a1", Area = "4X", Address = 100, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a2", Area = "4X", Address = 101, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a3", Area = "4X", Address = 102, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a4", Area = "4X", Address = 103, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a5", Area = "4X", Address = 110, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a6", Area = "4X", Address = 111, DataType = DataType.UInt16 },
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);

            // 前半段 4 个寄存器 = 8 bytes, 后半段 2 个寄存器 = 4 bytes
            // gap = 7 registers = 14 bytes
            // merged size = 11 registers = 22 bytes > MaxLength=10 bytes (5 regs)
            // → 不应该合并
            Assert.True(result.Count >= 2);
        }

        [Fact]
        public void Merge_ZeroJumpBudget_BehavesLikeContiguous()
        {
            NumericJumpAddressMerger merger = new NumericJumpAddressMerger { JumpBytes = 0, MaxLength = 250 };
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "a1", Area = "4X", Address = 100, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a2", Area = "4X", Address = 102, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);

            // gap=1 register → 0 budget → 不合并
            Assert.Equal(2, result.Count);
        }
    }
}
