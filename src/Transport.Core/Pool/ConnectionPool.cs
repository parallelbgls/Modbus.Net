using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Transport.Configuration;

namespace Transport
{

    /// <summary>
    ///     连接池选项
    /// </summary>
    public class ConnectionPoolOptions
    {
        /// <summary>
        ///     每个连接标识的最大连接数
        /// </summary>
        public int MaxConnectionsPerKey { get; set; } = 4;

        /// <summary>
        ///     空闲连接超时时间
        /// </summary>
        public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromMinutes(5);

        /// <summary>
        ///     连接健康检查间隔
        /// </summary>
        public TimeSpan HealthCheckInterval { get; set; } = TimeSpan.FromSeconds(30);
    }

    /// <summary>
    ///     连接池实现
    /// </summary>
    public class ConnectionPool : IConnectionPool
    {
        private readonly ConcurrentDictionary<string, ConcurrentQueue<PooledConnection>> _idleConnections = new();
        private readonly ConcurrentDictionary<string, int> _activeCount = new();
        private readonly ConcurrentDictionary<string, SemaphoreSlim> _keyLocks = new();
        private readonly ITransportFactory _transportFactory;
        private readonly ConnectionPoolOptions _options;
        private readonly ILogger<ConnectionPool> _logger;
        private int _totalCreated;
        private int _totalDestroyed;
        private bool _disposed;

        public ConnectionPool(
            ITransportFactory transportFactory,
            IOptions<ConnectionPoolOptions> options,
            ILogger<ConnectionPool> logger)
        {
            _transportFactory = transportFactory;
            _options = options.Value;
            _logger = logger;
        }

        public async Task<IConnectionLease> AcquireAsync(string connectionKey, CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            SemaphoreSlim keyLock = _keyLocks.GetOrAdd(connectionKey, _ => new SemaphoreSlim(1, 1));
            await keyLock.WaitAsync(ct);
            try
            {
                if (_idleConnections.TryGetValue(connectionKey, out ConcurrentQueue<PooledConnection>? queue) && queue.TryDequeue(out PooledConnection? pooled))
                {
                    if (pooled.IsHealthy && pooled.Transport.IsConnected)
                    {
                        _activeCount.AddOrUpdate(connectionKey, 1, (_, count) => count + 1);
                        _logger.LogDebug("Reusing pooled connection for {Key}", connectionKey);
                        return new ConnectionLease(this, connectionKey, pooled);
                    }

                    await pooled.Transport.DisposeAsync();
                    Interlocked.Increment(ref _totalDestroyed);
                }

                int active = _activeCount.GetOrAdd(connectionKey, 0);
                if (active >= _options.MaxConnectionsPerKey)
                {
                    throw new TransportException(ErrorCode.ConnectionPoolExhausted,
                        $"Connection pool exhausted for {connectionKey}. Max: {_options.MaxConnectionsPerKey}");
                }

                ITransport transport = _transportFactory.Create(connectionKey);
                try
                {
                    await transport.ConnectAsync(ct);
                }
                catch
                {
                    await transport.DisposeAsync();
                    throw;
                }

                _activeCount.AddOrUpdate(connectionKey, 1, (_, count) => count + 1);
                Interlocked.Increment(ref _totalCreated);

                _logger.LogDebug("Created new connection for {Key}", connectionKey);
                return new ConnectionLease(this, connectionKey, new PooledConnection(transport));
            }
            finally
            {
                keyLock.Release();
            }
        }

        public ConnectionPoolStatus GetStatus()
        {
            int idle = _idleConnections.Values.Sum(q => q.Count);
            int active = _activeCount.Values.Sum();
            return new ConnectionPoolStatus(active, idle, _totalCreated, _totalDestroyed);
        }

        private async Task ReturnAsync(string connectionKey, PooledConnection connection)
        {
            SemaphoreSlim keyLock = _keyLocks.GetOrAdd(connectionKey, _ => new SemaphoreSlim(1, 1));
            await keyLock.WaitAsync();
            try
            {
                _activeCount.AddOrUpdate(connectionKey, 0, (_, count) => Math.Max(0, count - 1));
            }
            finally
            {
                keyLock.Release();
            }

            if (!connection.IsHealthy || !connection.Transport.IsConnected)
            {
                await connection.Transport.DisposeAsync();
                Interlocked.Increment(ref _totalDestroyed);
                _logger.LogDebug("Discarded unhealthy connection for {Key}", connectionKey);
                return;
            }

            ConcurrentQueue<PooledConnection> queue = _idleConnections.GetOrAdd(connectionKey, _ => new ConcurrentQueue<PooledConnection>());
            queue.Enqueue(connection);
            _logger.LogDebug("Returned connection to pool for {Key}", connectionKey);
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;

            foreach (ConcurrentQueue<PooledConnection> queue in _idleConnections.Values)
            {
                while (queue.TryDequeue(out PooledConnection? pooled))
                {
                    await pooled.Transport.DisposeAsync();
                    Interlocked.Increment(ref _totalDestroyed);
                }
            }

            _idleConnections.Clear();
            _activeCount.Clear();

            foreach (SemaphoreSlim keyLock in _keyLocks.Values)
            {
                keyLock.Dispose();
            }
            _keyLocks.Clear();
        }

        private sealed class PooledConnection
        {
            public ITransport Transport { get; }
            public bool IsHealthy { get; set; } = true;

            public PooledConnection(ITransport transport)
            {
                Transport = transport;
            }
        }

        private sealed class ConnectionLease : IConnectionLease
        {
            private readonly ConnectionPool _pool;
            private readonly string _connectionKey;
            private readonly PooledConnection _pooled;
            private bool _disposed;

            public ConnectionLease(ConnectionPool pool, string connectionKey, PooledConnection pooled)
            {
                _pool = pool;
                _connectionKey = connectionKey;
                _pooled = pooled;
            }

            public ITransport Transport => _pooled.Transport;

            public bool IsHealthy
            {
                get => _pooled.IsHealthy;
                set => _pooled.IsHealthy = value;
            }

            public async ValueTask DisposeAsync()
            {
                if (_disposed) return;
                _disposed = true;
                await _pool.ReturnAsync(_connectionKey, _pooled);
            }
        }
    }
}
