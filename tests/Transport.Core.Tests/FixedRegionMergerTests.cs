namespace Transport.Tests
{

    public class FixedRegionMergerTests
    {
        private static readonly ReadRegion[] TestRegions =
        [
            new ReadRegion { Area = "4X", StartAddress = 40001, Quantity = 128 },
            new ReadRegion { Area = "4X", StartAddress = 40201, Quantity = 128 },
            new ReadRegion { Area = "4X", StartAddress = 40401, Quantity = 128 }
        ];

        [Fact]
        public void Merge_EmptyList_ReturnsEmpty()
        {
            FixedRegionMerger merger = new FixedRegionMerger { Regions = TestRegions };
            IReadOnlyList<ReadPlan> result = merger.Merge(Array.Empty<AddressDescriptor>());
            Assert.Empty(result);
        }

        [Fact]
        public void Merge_AddressesInSingleRegion_GroupsCorrectly()
        {
            FixedRegionMerger merger = new FixedRegionMerger { Regions = TestRegions };
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "a1", Area = "4X", Address = 40005, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a2", Area = "4X", Address = 40010, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "a3", Area = "4X", Address = 40020, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);

            Assert.Single(result); // 只命中一个 region
            Assert.Equal(40001, result[0].StartAddress);
            Assert.Equal(128, result[0].Quantity);
            Assert.Equal(3, result[0].Members.Count);
            Assert.Contains(result[0].Members, m => m.Id == "a1");
            Assert.Contains(result[0].Members, m => m.Id == "a2");
            Assert.Contains(result[0].Members, m => m.Id == "a3");
        }

        [Fact]
        public void Merge_AddressesInMultipleRegions_GroupsSeparately()
        {
            FixedRegionMerger merger = new FixedRegionMerger { Regions = TestRegions };
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "r1a", Area = "4X", Address = 40005, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "r1b", Area = "4X", Address = 40010, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "r2a", Area = "4X", Address = 40210, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "r2b", Area = "4X", Address = 40220, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "r3a", Area = "4X", Address = 40450, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);

            Assert.Equal(3, result.Count);
            Assert.Equal(40001, result[0].StartAddress);
            Assert.Equal(2, result[0].Members.Count);
            Assert.Equal(40201, result[1].StartAddress);
            Assert.Equal(2, result[1].Members.Count);
            Assert.Equal(40401, result[2].StartAddress);
            Assert.Single(result[2].Members);
        }

        [Fact]
        public void Merge_AddressOnRegionBoundary_IsIncluded()
        {
            FixedRegionMerger merger = new FixedRegionMerger { Regions = TestRegions };
            // 40001 是 region 的起始边界
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "boundary", Area = "4X", Address = 40001, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);

            Assert.Single(result);
            Assert.Equal(40001, result[0].StartAddress);
            Assert.Contains(result[0].Members, m => m.Id == "boundary");
        }

        [Fact]
        public void Merge_AddressOutsideAnyRegion_ThrowsException()
        {
            FixedRegionMerger merger = new FixedRegionMerger { Regions = TestRegions };
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "good", Area = "4X", Address = 40005, DataType = DataType.UInt16 },
                new AddressDescriptor { Id = "bad", Area = "4X", Address = 50000, DataType = DataType.UInt16 }
            };

            TransportException ex = Assert.Throws<TransportException>(() => merger.Merge(addresses));
            Assert.Equal(ErrorCode.InvalidParameter, ex.ErrorCode);
            Assert.Contains("50000", ex.Message);
            Assert.Contains("bad", ex.Message);
        }

        [Fact]
        public void Merge_NoRegionsConfigured_ThrowsException()
        {
            FixedRegionMerger merger = new FixedRegionMerger(); // Regions is empty
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "a1", Area = "4X", Address = 100, DataType = DataType.UInt16 }
            };

            TransportException ex = Assert.Throws<TransportException>(() => merger.Merge(addresses));
            Assert.Equal(ErrorCode.InvalidParameter, ex.ErrorCode);
            Assert.Contains("ReadRegion", ex.Message);
        }

        [Fact]
        public void Merge_EmptyRegionWithNoMatchingAddresses_IsSkipped()
        {
            FixedRegionMerger merger = new FixedRegionMerger { Regions = TestRegions };
            // 只有 region 1 有匹配的地址
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "r1", Area = "4X", Address = 40005, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);

            // region 2 和 region 3 无匹配地址，不生成 ReadPlan
            Assert.Single(result);
            Assert.Equal(40001, result[0].StartAddress);
        }

        [Fact]
        public void Merge_AddressMatchesFirstRegionOnly_NotDuplicated()
        {
            // 一个地址同时落在 region1(40001+128) 和 region2(40201+128)?
            // 不会 — region1 到 40128, region2 从 40201 开始，无重叠
            // 测试确保先匹配到的 region 生效
            ReadRegion[] regions = new[]
            {
                new ReadRegion { Area = "4X", StartAddress = 100, Quantity = 100 }, // 100~199
                new ReadRegion { Area = "4X", StartAddress = 150, Quantity = 100 }  // 150~249, 重叠
            };
            FixedRegionMerger merger = new FixedRegionMerger { Regions = regions };
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "overlap", Area = "4X", Address = 160, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);

            // 应该只匹配第一个 region
            Assert.Single(result);
            Assert.Equal(100, result[0].StartAddress);
        }

        [Fact]
        public void Merge_DifferentArea_StillWorksIfRegionMatches()
        {
            ReadRegion[] regions = new[]
            {
                new ReadRegion { Area = "3X", StartAddress = 0, Quantity = 50 }
            };
            FixedRegionMerger merger = new FixedRegionMerger { Regions = regions };
            AddressDescriptor[] addresses = new[]
            {
                new AddressDescriptor { Id = "ir", Area = "3X", Address = 10, DataType = DataType.UInt16 }
            };

            IReadOnlyList<ReadPlan> result = merger.Merge(addresses);

            Assert.Single(result);
            Assert.Equal("3X", result[0].Area);
        }
    }
}
