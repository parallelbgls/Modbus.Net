namespace Transport.Modbus.Server
{

    /// <summary>
    ///     Modbus 从站服务器接口
    /// </summary>
    public interface IModbusServer : IAsyncDisposable
    {
        /// <summary>
        ///     服务器是否运行中
        /// </summary>
        bool IsRunning { get; }

        /// <summary>
        ///     寄存器数据存储
        /// </summary>
        IModbusDataStore DataStore { get; }

        /// <summary>
        ///     启动服务器
        /// </summary>
        Task StartAsync(CancellationToken ct = default);

        /// <summary>
        ///     停止服务器
        /// </summary>
        Task StopAsync(CancellationToken ct = default);

        /// <summary>
        ///     请求接收事件
        /// </summary>
        event EventHandler<ModbusRequestEventArgs>? RequestReceived;

        /// <summary>
        ///     响应发送事件
        /// </summary>
        event EventHandler<ModbusResponseEventArgs>? ResponseSent;

        /// <summary>
        ///     客户端连接事件
        /// </summary>
        event EventHandler<ClientConnectionEventArgs>? ClientConnected;

        /// <summary>
        ///     客户端断开事件
        /// </summary>
        event EventHandler<ClientConnectionEventArgs>? ClientDisconnected;
    }
}
