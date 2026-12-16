namespace Transport.Tests
{

    public class AutoAddressMergerTests
    {
        private readonly AutoAddressMerger _merger = new();

        [Fact]
        public void Merge_EmptyList_ReturnsEmpty()
        {
            IReadOnlyList<ReadPlan> result = _merger.Merge(Array.Empty<AddressDescriptor>());
            Assert.Empty(result);
        }

        [Fact]
        public void Merge_SingleAddress_ReturnsSinglePlan()
        {
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "a1", Area = "4X", Address = 100, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = _merger.Merge(addresses);

            Assert.Single(result);
            Assert.Equal("4X", result[0].Area);
            Assert.Equal(100, result[0].StartAddress);
            Assert.Equal(1, result[0].Quantity);
            Assert.Single(result[0].Members);
            Assert.Equal("a1", result[0].Members[0].Id);
        }

        [Fact]
        public void Merge_AdjacentAddresses_MergesIntoOnePlan()
        {
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "a1", Area = "4X", Address = 100, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a2", Area = "4X", Address = 101, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a3", Area = "4X", Address = 102, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = _merger.Merge(addresses);

            Assert.Single(result);
            Assert.Equal(100, result[0].StartAddress);
            Assert.Equal(3, result[0].Quantity);
            Assert.Equal(3, result[0].Members.Count);
        }

        [Fact]
        public void Merge_AddressesWithGapWithinWindow_MergesIntoOnePlan()
        {
            // PLC4X 窗口式：gap 在窗口内 → 合并
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "a1", Area = "4X", Address = 100, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a2", Area = "4X", Address = 200, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = _merger.Merge(addresses);

            Assert.Single(result);
            Assert.Equal(100, result[0].StartAddress);
            Assert.Equal(101, result[0].Quantity);
        }

        [Fact]
        public void Merge_AddressesBeyondWindow_SplitsIntoMultiplePlans()
        {
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "a1", Area = "4X", Address = 100, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a2", Area = "4X", Address = 300, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = _merger.Merge(addresses);

            Assert.Equal(2, result.Count);
            Assert.Equal(100, result[0].StartAddress);
            Assert.Equal(1, result[0].Quantity);
            Assert.Equal(300, result[1].StartAddress);
        }

        [Fact]
        public void Merge_DifferentAreas_SeparatePlans()
        {
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "hr1", Area = "4X", Address = 100, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "ir1", Area = "3X", Address = 100, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = _merger.Merge(addresses);

            Assert.Equal(2, result.Count);
            Assert.Contains(result, p => p.Area == "4X");
            Assert.Contains(result, p => p.Area == "3X");
        }

        [Fact]
        public void Merge_Float32_CountsAsTwoRegisters()
        {
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "f1", Area = "4X", Address = 100, DataType = DataType.Float32 },
                new AddressDescriptor { Id = "u1", Area = "4X", Address = 102, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = _merger.Merge(addresses);

            Assert.Single(result);
            Assert.Equal(100, result[0].StartAddress);
            Assert.Equal(3, result[0].Quantity);
        }

        [Fact]
        public void Merge_MultiElementArray_CountsCorrectly()
        {
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "arr", Area = "4X", Address = 100, DataType = DataType.UInt16, Count = 5 },
                new AddressDescriptor { Id = "next", Area = "4X", Address = 105, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = _merger.Merge(addresses);

            Assert.Single(result);
            Assert.Equal(100, result[0].StartAddress);
            Assert.Equal(6, result[0].Quantity);
        }

        [Fact]
        public void Merge_CustomMaxAddressSpan_RespectsSetting()
        {
            AutoAddressMerger merger = new AutoAddressMerger { MaxAddressSpan = 50 };
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "a1", Area = "4X", Address = 100, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a2", Area = "4X", Address = 160, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);
            Assert.Equal(2, result.Count);
        }

        [Fact]
        public void Merge_PreservesMemberOrder()
        {
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "first", Area = "4X", Address = 100, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "second", Area = "4X", Address = 101, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "third", Area = "4X", Address = 102, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = _merger.Merge(addresses);

            Assert.Single(result);
            Assert.Equal("first", result[0].Members[0].Id);
            Assert.Equal("second", result[0].Members[1].Id);
            Assert.Equal("third", result[0].Members[2].Id);
        }

        [Fact]
        public void Merge_Default_IsSingleton()
        {
            Assert.Same(AutoAddressMerger.Default, AutoAddressMerger.Default);
        }
    }
}
