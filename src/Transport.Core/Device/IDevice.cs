namespace Transport
{

    /// <summary>
    ///     设备抽象，面向业务层的统一接口
    /// </summary>
    public interface IDevice : IAsyncDisposable
    {
        /// <summary>
        ///     设备唯一标识
        /// </summary>
        string DeviceId { get; }

        /// <summary>
        ///     设备名称
        /// </summary>
        string Name { get; }

        /// <summary>
        ///     协议名称
        /// </summary>
        string ProtocolName { get; }

        /// <summary>
        ///     是否已连接
        /// </summary>
        bool IsConnected { get; }

        /// <summary>
        ///     读取数据
        /// </summary>
        Task<ReadResult> ReadAsync(IEnumerable<AddressDescriptor> addresses, CancellationToken ct = default);

        /// <summary>
        ///     写入数据
        /// </summary>
        Task<WriteResult> WriteAsync(IEnumerable<WriteRequest> writes, CancellationToken ct = default);

        /// <summary>
        ///     连接设备
        /// </summary>
        Task ConnectAsync(CancellationToken ct = default);

        /// <summary>
        ///     断开设备
        /// </summary>
        Task DisconnectAsync(CancellationToken ct = default);
    }
}
