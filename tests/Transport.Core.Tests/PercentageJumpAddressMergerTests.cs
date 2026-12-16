namespace Transport.Tests
{

    public class PercentageJumpAddressMergerTests
    {
        [Fact]
        public void Merge_PercentageCalculatesJumpBudget()
        {
            // Total = 2 * UInt16 = 4 bytes. 200% = 8 bytes jump budget.
            // gap = 9 registers = 18 bytes > 8 → 不合并
            PercentageJumpAddressMerger merger = new PercentageJumpAddressMerger { Percentage = 200, MaxLength = 250 };
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "a1", Area = "4X", Address = 40001, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a2", Area = "4X", Address = 40010, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);
            Assert.Equal(2, result.Count);
        }

        [Fact]
        public void Merge_ZeroPercentage_NoJump()
        {
            PercentageJumpAddressMerger merger = new PercentageJumpAddressMerger { Percentage = 0, MaxLength = 250 };
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "a1", Area = "4X", Address = 100, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a2", Area = "4X", Address = 102, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);
            Assert.Equal(2, result.Count);
        }

        [Fact]
        public void Merge_LargePercentage_Merges()
        {
            // Total = 2 * UInt16 = 4 bytes. 1000% = 40 bytes jump budget.
            // gap = 9 registers = 18 bytes < 40 → 合并
            PercentageJumpAddressMerger merger = new PercentageJumpAddressMerger { Percentage = 1000, MaxLength = 250 };
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "a1", Area = "4X", Address = 40001, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a2", Area = "4X", Address = 40010, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);
            Assert.Single(result);
        }
    }
}
