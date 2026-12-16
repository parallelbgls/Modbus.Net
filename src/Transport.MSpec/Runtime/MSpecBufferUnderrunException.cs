namespace Transport.MSpec.Runtime
{
    /// <summary>
    /// Thrown when a read advances past the end of the frame buffer
    /// (PLC4X parity: the generated readers raise ArrayIndexOutOfBoundsException
    /// in exactly this situation, which FieldReaderOptional catches to yield null).
    /// Dedicated type so callers (e.g. optional-field decode) can discriminate a
    /// buffer underrun from other invalid-operation failures by exception type
    /// instead of message-string matching.
    /// </summary>
    public class MSpecBufferUnderrunException : InvalidOperationException
    {
        public MSpecBufferUnderrunException(int position)
            : base($"Read past end of buffer at position {position}")
        {
        }
    }
}
