namespace Transport
{

    /// <summary>
    ///     连接池，管理传输层连接的复用和回收
    /// </summary>
    public interface IConnectionPool : IAsyncDisposable
    {
        /// <summary>
        ///     获取一个连接租约
        /// </summary>
        Task<IConnectionLease> AcquireAsync(string connectionKey, CancellationToken ct = default);

        /// <summary>
        ///     获取连接池状态
        /// </summary>
        ConnectionPoolStatus GetStatus();
    }

    /// <summary>
    ///     连接租约，使用完毕后 Dispose 归还连接
    /// </summary>
    public interface IConnectionLease : IAsyncDisposable
    {
        /// <summary>
        ///     底层传输实例
        /// </summary>
        ITransport Transport { get; }

        /// <summary>
        ///     连接是否健康（如检测到异常可标记为不健康，归还时自动销毁）
        /// </summary>
        bool IsHealthy { get; set; }
    }

    /// <summary>
    ///     连接池状态
    /// </summary>
    public record ConnectionPoolStatus(
        int ActiveConnections,
        int IdleConnections,
        int TotalCreated,
        int TotalDestroyed
    );
}
