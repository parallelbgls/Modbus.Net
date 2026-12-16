namespace Transport.Tests
{

    public class DataTypeTests
    {
        [Theory]
        [InlineData(DataType.Bool, 1)]
        [InlineData(DataType.Int8, 1)]
        [InlineData(DataType.UInt8, 1)]
        [InlineData(DataType.Int16, 2)]
        [InlineData(DataType.UInt16, 2)]
        [InlineData(DataType.Int32, 4)]
        [InlineData(DataType.UInt32, 4)]
        [InlineData(DataType.Int64, 8)]
        [InlineData(DataType.UInt64, 8)]
        [InlineData(DataType.Float32, 4)]
        [InlineData(DataType.Float64, 8)]
        public void GetByteSize_FixedSizeTypes_ReturnsCorrectSize(DataType dataType, int expectedSize)
        {
            Assert.Equal(expectedSize, dataType.GetByteSize());
        }

        [Theory]
        [InlineData(DataType.String)]
        [InlineData(DataType.Bytes)]
        public void GetByteSize_VariableSizeTypes_ThrowsNotSupported(DataType dataType)
        {
            Assert.Throws<NotSupportedException>(() => dataType.GetByteSize());
        }

        [Theory]
        [InlineData(DataType.Bool, true)]
        [InlineData(DataType.Int16, true)]
        [InlineData(DataType.Float32, true)]
        [InlineData(DataType.String, false)]
        [InlineData(DataType.Bytes, false)]
        public void IsFixedSize_ReturnsCorrectValue(DataType dataType, bool expected)
        {
            Assert.Equal(expected, dataType.IsFixedSize());
        }
    }
}
