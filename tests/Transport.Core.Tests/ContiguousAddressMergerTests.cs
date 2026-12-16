namespace Transport.Tests
{

    public class ContiguousAddressMergerTests
    {
        [Fact]
        public void Merge_AdjacentAddresses_Merges()
        {
            ContiguousAddressMerger merger = new ContiguousAddressMerger();
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "a1", Area = "4X", Address = 100, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a2", Area = "4X", Address = 101, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);

            Assert.Single(result);
            Assert.Equal(100, result[0].StartAddress);
            Assert.Equal(2, result[0].Quantity);
        }

        [Fact]
        public void Merge_AnyGap_Splits()
        {
            ContiguousAddressMerger merger = new ContiguousAddressMerger();
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "a1", Area = "4X", Address = 100, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a2", Area = "4X", Address = 102, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);

            // gap: 101 未覆盖 → 拆分
            Assert.Equal(2, result.Count);
        }

        [Fact]
        public void Merge_OverlappingAddresses_Merges()
        {
            ContiguousAddressMerger merger = new ContiguousAddressMerger();
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "f1", Area = "4X", Address = 100, DataType = DataType.Float32 }, // 100-101
                new AddressDescriptor { Id = "u1", Area = "4X", Address = 101, DataType = DataType.UInt16 }   // 101
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);

            Assert.Single(result);
            Assert.Equal(100, result[0].StartAddress);
            Assert.Equal(2, result[0].Quantity);
        }

        [Fact]
        public void Merge_OversizedGroup_SplitsByMaxLength()
        {
            // 125 寄存器 = 250 bytes max default
            ContiguousAddressMerger merger = new ContiguousAddressMerger { MaxLength = 10 }; // 5 registers max
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "a1", Area = "4X", Address = 100, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a2", Area = "4X", Address = 101, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a3", Area = "4X", Address = 102, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a4", Area = "4X", Address = 103, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a5", Area = "4X", Address = 104, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a6", Area = "4X", Address = 105, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a7", Area = "4X", Address = 106, DataType = DataType.UInt16 },
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);

            // 7 registers = 14 bytes > 10 → 至少拆成 2 组
            Assert.True(result.Count >= 2);
        }
    }
}
