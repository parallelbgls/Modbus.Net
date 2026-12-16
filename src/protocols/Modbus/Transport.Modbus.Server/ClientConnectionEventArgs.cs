namespace Transport.Modbus.Server
{

    /// <summary>
    ///     客户端连接事件参数
    /// </summary>
    public class ClientConnectionEventArgs : EventArgs
    {
        /// <summary>
        ///     客户端标识（IP:Port 或 COM port）
        /// </summary>
        public string ClientId { get; }

        /// <summary>
        ///     连接时间
        /// </summary>
        public DateTimeOffset Timestamp { get; }

        public ClientConnectionEventArgs(string clientId)
        {
            ClientId = clientId;
            Timestamp = DateTimeOffset.Now;
        }
    }
}
