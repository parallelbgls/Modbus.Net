namespace Transport
{

    /// <summary>
    ///     CRC-16/MODBUS checksum utility.
    ///     Polynomial: 0x8005 (reflected = 0xA001), initial value: 0xFFFF, no final XOR.
    /// </summary>
    public static class Crc16Helper
    {
        /// <summary>
        ///     Computes the CRC-16/MODBUS checksum for a segment of data.
        /// </summary>
        /// <param name="data">The byte array containing data.</param>
        /// <param name="offset">Start offset in the array.</param>
        /// <param name="length">Number of bytes to process.</param>
        /// <returns>The 16-bit CRC checksum.</returns>
        public static ushort Calculate(byte[] data, int offset, int length)
        {
            ArgumentNullException.ThrowIfNull(data);
            ArgumentOutOfRangeException.ThrowIfNegative(offset);
            ArgumentOutOfRangeException.ThrowIfNegative(length);
            if (offset + length > data.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(length), "Offset and length exceed array bounds");
            }

            ushort crc = 0xFFFF;

            for (int i = offset; i < offset + length; i++)
            {
                crc ^= data[i];

                for (int j = 0; j < 8; j++)
                {
                    if ((crc & 0x0001) != 0)
                    {
                        crc >>= 1;
                        crc ^= 0xA001;
                    }
                    else
                    {
                        crc >>= 1;
                    }
                }
            }

            return crc;
        }
    }
}
