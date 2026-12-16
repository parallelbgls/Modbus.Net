namespace Transport.Tests
{

    public class DataValueTests
    {
        [Fact]
        public void Create_WithInt16_ScalesCorrectly()
        {
            AddressDescriptor descriptor = new AddressDescriptor
            {
                Id = "temp-01",
                Scale = 0.1,
                DecimalPlaces = 1
            };

            DataValue value = DataValue.Create((short)250, descriptor);

            Assert.Equal((short)250, value.RawValue);
            Assert.Equal(25.0, value.ScaledValue);
            Assert.Equal(descriptor, value.Descriptor);
        }

        [Fact]
        public void Create_WithBool_ConvertsToDouble()
        {
            DataValue value = DataValue.Create(true);

            Assert.Equal(true, value.RawValue);
            Assert.Equal(1.0, value.ScaledValue);
        }

        [Fact]
        public void Create_WithFloat_ScalesCorrectly()
        {
            AddressDescriptor descriptor = new AddressDescriptor
            {
                Scale = 2.0,
                DecimalPlaces = 2
            };

            DataValue value = DataValue.Create(3.14f, descriptor);

            Assert.Equal(3.14f, value.RawValue);
            Assert.Equal(6.28, value.ScaledValue);
        }

        [Fact]
        public void Create_WithNoScale_ReturnsRawValue()
        {
            DataValue value = DataValue.Create(42);

            Assert.Equal(42, value.RawValue);
            Assert.Equal(42.0, value.ScaledValue);
        }
    }
}
