namespace Transport.MSpec.Runtime
{
    /// <summary>
    /// Thrown when a decoded checksum field does not match the expected value
    /// computed from the frame contents (PLC4X parity: FieldReaderChecksum
    /// throws a BufferException in this situation).
    /// </summary>
    public class MSpecChecksumException : InvalidOperationException
    {
        public MSpecChecksumException(string message)
            : base(message)
        {
        }
    }
}
