namespace Transport.Configuration
{

    /// <summary>
    ///     传输层工厂，根据配置创建传输实例
    /// </summary>
    public interface ITransportFactory
    {
        /// <summary>
        ///     根据连接标识创建传输实例（用于连接池）
        /// </summary>
        ITransport Create(string connectionKey);

        /// <summary>
        ///     创建 TCP 传输实例
        /// </summary>
        ITransport CreateTcpTransport(TcpTransportOptions options);

        /// <summary>
        ///     创建 UDP 传输实例
        /// </summary>
        ITransport CreateUdpTransport(UdpTransportOptions options);

        /// <summary>
        ///     创建串口传输实例
        /// </summary>
        ITransport CreateComTransport(ComTransportOptions options);
    }
}
