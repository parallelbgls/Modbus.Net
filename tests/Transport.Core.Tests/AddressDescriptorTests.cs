namespace Transport.Tests
{

    public class AddressDescriptorTests
    {
        [Fact]
        public void DefaultValues_AreCorrect()
        {
            AddressDescriptor descriptor = new AddressDescriptor();

            Assert.Equal(string.Empty, descriptor.Id);
            Assert.Equal(string.Empty, descriptor.Name);
            Assert.Equal(string.Empty, descriptor.Area);
            Assert.Equal(0, descriptor.Address);
            Assert.Equal(0, descriptor.BitAddress);
            Assert.Equal(DataType.UInt16, descriptor.DataType);
            Assert.Equal(1, descriptor.Count);
            Assert.Equal(1.0, descriptor.Scale);
            Assert.Equal(0, descriptor.DecimalPlaces);
            Assert.Equal(string.Empty, descriptor.Unit);
            Assert.True(descriptor.Writable);
            Assert.Null(descriptor.CommunicationTag);
        }

        [Fact]
        public void CanSetAllProperties()
        {
            AddressDescriptor descriptor = new AddressDescriptor
            {
                Id = "temp-01",
                Name = "Temperature",
                Area = "4X",
                Address = 100,
                BitAddress = 0,
                DataType = DataType.Int16,
                Count = 1,
                Scale = 0.1,
                DecimalPlaces = 1,
                Unit = "°C",
                Writable = false,
                CommunicationTag = "TEMP_TAG"
            };

            Assert.Equal("temp-01", descriptor.Id);
            Assert.Equal("Temperature", descriptor.Name);
            Assert.Equal("4X", descriptor.Area);
            Assert.Equal(100, descriptor.Address);
            Assert.Equal(DataType.Int16, descriptor.DataType);
            Assert.Equal(0.1, descriptor.Scale);
            Assert.Equal(1, descriptor.DecimalPlaces);
            Assert.Equal("°C", descriptor.Unit);
            Assert.False(descriptor.Writable);
            Assert.Equal("TEMP_TAG", descriptor.CommunicationTag);
        }
    }
}
