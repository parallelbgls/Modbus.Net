namespace ModbusTool.Shared.Services
{

    public class MessageEventArgs : EventArgs
    {
        public byte[] RawBytes { get; }
        public DateTimeOffset Timestamp { get; }
        public MessageDirection Direction { get; }
        public string? Description { get; }

        public MessageEventArgs(byte[] rawBytes, MessageDirection direction, string? description = null)
        {
            RawBytes = rawBytes;
            Timestamp = DateTimeOffset.Now;
            Direction = direction;
            Description = description;
        }
    }

    public enum MessageDirection
    {
        Sent,
        Received
    }

}
