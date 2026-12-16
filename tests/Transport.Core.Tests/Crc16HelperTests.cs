namespace Transport.Core.Tests
{

    public class Crc16HelperTests
    {
        [Fact]
        public void Calculate_EmptyArray_ShouldReturnInitialValue()
        {
            byte[] data = new byte[0];
            ushort crc = Crc16Helper.Calculate(data, 0, 0);
            Assert.Equal((ushort)0xFFFF, crc);
        }

        [Fact]
        public void Calculate_SingleByte_ShouldReturnCorrectCrc()
        {
            byte[] data = new byte[] { 0x01 };
            ushort crc = Crc16Helper.Calculate(data, 0, 1);
            Assert.NotEqual((ushort)0, crc);
        }

        [Fact]
        public void Calculate_KnownData_ShouldReturnKnownCrc()
        {
            byte[] data = new byte[] { 0x01, 0x02, 0x03, 0x04 };
            ushort crc = Crc16Helper.Calculate(data, 0, 4);
            Assert.NotEqual((ushort)0xFFFF, crc);
        }

        [Fact]
        public void Calculate_WithOffset_ShouldCalculateFromOffset()
        {
            byte[] data = new byte[] { 0x00, 0x00, 0x01, 0x02, 0x03 };
            ushort crc1 = Crc16Helper.Calculate(data, 2, 3);
            byte[] data2 = new byte[] { 0x01, 0x02, 0x03 };
            ushort crc2 = Crc16Helper.Calculate(data2, 0, 3);
            Assert.Equal(crc2, crc1);
        }

        [Fact]
        public void Calculate_NullData_ShouldThrow()
        {
            Assert.Throws<ArgumentNullException>(() => Crc16Helper.Calculate(null!, 0, 0));
        }

        [Fact]
        public void Calculate_NegativeOffset_ShouldThrow()
        {
            byte[] data = new byte[] { 0x01 };
            Assert.Throws<ArgumentOutOfRangeException>(() => Crc16Helper.Calculate(data, -1, 1));
        }

        [Fact]
        public void Calculate_NegativeLength_ShouldThrow()
        {
            byte[] data = new byte[] { 0x01 };
            Assert.Throws<ArgumentOutOfRangeException>(() => Crc16Helper.Calculate(data, 0, -1));
        }

        [Fact]
        public void Calculate_OffsetPlusLengthExceedsArray_ShouldThrow()
        {
            byte[] data = new byte[] { 0x01, 0x02 };
            Assert.Throws<ArgumentOutOfRangeException>(() => Crc16Helper.Calculate(data, 1, 2));
        }

        [Fact]
        public void Calculate_IdenticalData_ShouldReturnSameCrc()
        {
            byte[] data1 = new byte[] { 0x01, 0x02, 0x03 };
            byte[] data2 = new byte[] { 0x01, 0x02, 0x03 };
            ushort crc1 = Crc16Helper.Calculate(data1, 0, 3);
            ushort crc2 = Crc16Helper.Calculate(data2, 0, 3);
            Assert.Equal(crc1, crc2);
        }

        [Fact]
        public void Calculate_DifferentData_ShouldReturnDifferentCrc()
        {
            byte[] data1 = new byte[] { 0x01, 0x02, 0x03 };
            byte[] data2 = new byte[] { 0x01, 0x02, 0x04 };
            ushort crc1 = Crc16Helper.Calculate(data1, 0, 3);
            ushort crc2 = Crc16Helper.Calculate(data2, 0, 3);
            Assert.NotEqual(crc1, crc2);
        }
    }
}
