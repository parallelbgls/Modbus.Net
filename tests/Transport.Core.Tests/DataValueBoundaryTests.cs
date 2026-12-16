namespace Transport.Core.Tests
{

    public class DataValueBoundaryTests
    {
        [Fact]
        public void Create_WithNullRawValue_ShouldHandleGracefully()
        {
            AddressDescriptor descriptor = new AddressDescriptor { Id = "test" };
            DataValue value = DataValue.Create(null, descriptor);
            Assert.Null(value.RawValue);
        }

        [Fact]
        public void Create_WithByteArray_ShouldStoreCorrectly()
        {
            byte[] bytes = new byte[] { 0x01, 0x02, 0x03 };
            DataValue value = DataValue.Create(bytes);
            Assert.Equal(bytes, value.RawValue);
        }

        [Fact]
        public void Create_WithString_ShouldThrow()
        {
            TransportException ex = Assert.Throws<TransportException>(() => DataValue.Create("test string"));
            Assert.Equal(ErrorCode.DataConversionFailed, ex.ErrorCode);
        }

        [Fact]
        public void Create_WithInt64_ShouldConvertToDouble()
        {
            AddressDescriptor descriptor = new AddressDescriptor { Scale = 0.5 };
            DataValue value = DataValue.Create(100L, descriptor);
            Assert.Equal(100L, value.RawValue);
            Assert.Equal(50.0, value.ScaledValue);
        }

        [Fact]
        public void Create_WithUInt64_ShouldConvertToDouble()
        {
            DataValue value = DataValue.Create(100UL);
            Assert.Equal(100UL, value.RawValue);
            Assert.Equal(100.0, value.ScaledValue);
        }

        [Fact]
        public void Create_WithDouble_ShouldConvertToDouble()
        {
            DataValue value = DataValue.Create(3.14159);
            Assert.Equal(3.14159, value.RawValue);
            Assert.Equal(3.14159, value.ScaledValue);
        }

        [Fact]
        public void Create_WithDecimal_ShouldConvertToDouble()
        {
            DataValue value = DataValue.Create(123.45m);
            Assert.Equal(123.45m, value.RawValue);
            Assert.Equal(123.45, value.ScaledValue);
        }

        [Fact]
        public void Create_WithNegativeScale_ShouldScaleCorrectly()
        {
            AddressDescriptor descriptor = new AddressDescriptor { Scale = -2.0 };
            DataValue value = DataValue.Create(10, descriptor);
            Assert.Equal(10, value.RawValue);
            Assert.Equal(-20.0, value.ScaledValue);
        }

        [Fact]
        public void Create_WithZeroScale_ShouldReturnZero()
        {
            AddressDescriptor descriptor = new AddressDescriptor { Scale = 0.0 };
            DataValue value = DataValue.Create(100, descriptor);
            Assert.Equal(100, value.RawValue);
            Assert.Equal(0.0, value.ScaledValue);
        }

        [Fact]
        public void Create_WithLargeScale_ShouldScaleCorrectly()
        {
            AddressDescriptor descriptor = new AddressDescriptor { Scale = 1000000.0 };
            DataValue value = DataValue.Create(0.001, descriptor);
            Assert.Equal(0.001, value.RawValue);
            Assert.Equal(1000.0, value.ScaledValue);
        }

        [Fact]
        public void Create_WithSmallScale_ShouldScaleCorrectly()
        {
            AddressDescriptor descriptor = new AddressDescriptor { Scale = 0.000001 };
            DataValue value = DataValue.Create(1000000, descriptor);
            Assert.Equal(1000000, value.RawValue);
            Assert.Equal(1.0, value.ScaledValue);
        }

        [Fact]
        public void Create_WithNegativeDecimalPlaces_ShouldNotRound()
        {
            AddressDescriptor descriptor = new AddressDescriptor { DecimalPlaces = -2 };
            DataValue value = DataValue.Create(1234.5678, descriptor);
            Assert.Equal(1234.5678, value.RawValue);
            Assert.Equal(1234.5678, value.ScaledValue);
        }

        [Fact]
        public void Create_WithZeroDecimalPlaces_ShouldNotRound()
        {
            AddressDescriptor descriptor = new AddressDescriptor { DecimalPlaces = 0 };
            DataValue value = DataValue.Create(1234.5678, descriptor);
            Assert.Equal(1234.5678, value.RawValue);
            Assert.Equal(1234.5678, value.ScaledValue);
        }

        [Fact]
        public void Create_WithLargeDecimalPlaces_ShouldRoundCorrectly()
        {
            AddressDescriptor descriptor = new AddressDescriptor { DecimalPlaces = 10 };
            DataValue value = DataValue.Create(3.14159265358979, descriptor);
            Assert.Equal(3.14159265358979, value.RawValue);
            Assert.Equal(3.1415926536, value.ScaledValue);
        }

        [Fact]
        public void Create_WithSByte_ShouldConvertToDouble()
        {
            DataValue value = DataValue.Create((sbyte)-50);
            Assert.Equal((sbyte)-50, value.RawValue);
            Assert.Equal(-50.0, value.ScaledValue);
        }

        [Fact]
        public void Create_WithByte_ShouldConvertToDouble()
        {
            DataValue value = DataValue.Create((byte)200);
            Assert.Equal((byte)200, value.RawValue);
            Assert.Equal(200.0, value.ScaledValue);
        }

        [Fact]
        public void Create_WithShort_ShouldConvertToDouble()
        {
            DataValue value = DataValue.Create((short)-1000);
            Assert.Equal((short)-1000, value.RawValue);
            Assert.Equal(-1000.0, value.ScaledValue);
        }

        [Fact]
        public void Create_WithUShort_ShouldConvertToDouble()
        {
            DataValue value = DataValue.Create((ushort)50000);
            Assert.Equal((ushort)50000, value.RawValue);
            Assert.Equal(50000.0, value.ScaledValue);
        }

        [Fact]
        public void Create_WithInt_ShouldConvertToDouble()
        {
            DataValue value = DataValue.Create(-100000);
            Assert.Equal(-100000, value.RawValue);
            Assert.Equal(-100000.0, value.ScaledValue);
        }

        [Fact]
        public void Create_WithUInt_ShouldConvertToDouble()
        {
            DataValue value = DataValue.Create(3000000000U);
            Assert.Equal(3000000000U, value.RawValue);
            Assert.Equal(3000000000.0, value.ScaledValue);
        }

        [Fact]
        public void Create_WithFloat_ShouldConvertToDouble()
        {
            DataValue value = DataValue.Create(3.14f);
            Assert.Equal(3.14f, value.RawValue);
            Assert.Equal((double)3.14f, value.ScaledValue);
        }

        [Fact]
        public void Create_WithArray_ShouldConvertToDouble()
        {
            int[] array = new int[] { 1, 2, 3 };
            DataValue value = DataValue.Create(array);
            Assert.Equal(array, value.RawValue);
        }

        [Fact]
        public void Create_WithEmptyArray_ShouldHandleGracefully()
        {
            int[] array = new int[0];
            DataValue value = DataValue.Create(array);
            Assert.Equal(array, value.RawValue);
        }
    }
}
