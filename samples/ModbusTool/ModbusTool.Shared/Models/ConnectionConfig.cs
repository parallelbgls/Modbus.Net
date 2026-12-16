namespace ModbusTool.Shared.Models
{

    public class ConnectionConfig
    {
        public CommunicationMode Mode { get; set; } = CommunicationMode.Tcp;
        public string Host { get; set; } = "127.0.0.1";
        public int Port { get; set; } = 502;
        public int ConnectTimeoutMs { get; set; } = 5000;
        public int ReadTimeoutMs { get; set; } = 3000;
        public int WriteTimeoutMs { get; set; } = 3000;
        public string ComPort { get; set; } = "COM1";
        public int BaudRate { get; set; } = 9600;
        public int DataBits { get; set; } = 8;
        public string Parity { get; set; } = "None";
        public int StopBits { get; set; } = 1;
        public byte SlaveId { get; set; } = 1;
        public int SlaveDelay { get; set; } = 1;
        public int PollIntervalMs { get; set; } = 2000;
    }
}
