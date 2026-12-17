using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace Transport
{

    /// <summary>
    ///     TCP 传输配置
    /// </summary>
    public class TcpTransportOptions
    {
        /// <summary>
        ///     主机地址
        /// </summary>
        public string Host { get; set; } = "127.0.0.1";

        /// <summary>
        ///     端口号
        /// </summary>
        public int Port { get; set; } = 502;

        /// <summary>
        ///     连接超时时间（毫秒）
        /// </summary>
        public int ConnectTimeoutMs { get; set; } = 5000;

        /// <summary>
        ///     读取超时时间（毫秒）
        /// </summary>
        public int ReadTimeoutMs { get; set; } = 3000;

        /// <summary>
        ///     写入超时时间（毫秒）
        /// </summary>
        public int WriteTimeoutMs { get; set; } = 3000;

        /// <summary>
        ///     是否启用 KeepAlive
        /// </summary>
        public bool KeepAlive { get; set; } = true;

        /// <summary>
        ///     接收缓冲容量（字节）—— 即 <see cref="ITransport.ReceiveCapacity" />。
        ///     <c>&lt;= 0</c> 表示用 <see cref="TransportDefaults.TcpReceiveCapacity" />（81920，
        ///     对齐上游 <c>TcpTransportInstance.DEFAULT_BUFFER_SIZE</c>）。
        /// </summary>
        /// <remarks>
        ///     这是**帧长上界**：codec 声明的帧长超过它时按
        ///     <see cref="FramingFailureMode" /> 处理（默认抛错），而不是无限等待。
        ///     上游的理由：*"A length larger than this can never be
        ///     satisfied ... so knowing the limit is what lets waiting be told apart from
        ///     waiting forever."*
        ///     <para>
        ///         <c>&lt;= 0</c> 的守卫按上游 **UDP** 的做法统一处理（L80-82 有守卫）；
        ///         上游 TCP 漏了这个守卫（L74 直接 <c>new RingBuffer(receiveBufferSize)</c>），
        ///         导致其文档承诺的 "0 uses system default" 在 TCP 上会抛
        ///         <c>IllegalArgumentException</c>。本实现不重复该缺陷。
        ///     </para>
        /// </remarks>
        public int ReceiveBufferSize { get; set; }
    }

    /// <summary>
    ///     TCP 传输层实现
    /// </summary>
    public class TcpTransport : ITransport
    {
        private readonly TcpTransportOptions _options;
        private readonly ILogger<TcpTransport> _logger;
        private readonly SemaphoreSlim _ioLock = new(1, 1);
        private TcpClient? _client;
        private NetworkStream? _stream;
        private bool _disposed;

        /// <summary>
        ///     初始化 TCP 传输层
        /// </summary>
        public TcpTransport(TcpTransportOptions options, ILogger<TcpTransport> logger)
        {
            _options = options;
            _logger = logger;
        }

        /// <inheritdoc />
        public string ConnectionToken => $"{_options.Host}:{_options.Port}";

        /// <inheritdoc />
        public bool IsConnected => _client?.Connected == true && _stream != null;

        /// <inheritdoc />
        public int ReceiveCapacity =>
            TransportDefaults.NormalizeReceiveBufferSize(
                _options.ReceiveBufferSize, TransportDefaults.TcpReceiveCapacity);

        /// <inheritdoc />
        public async Task ConnectAsync(CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            _client = new TcpClient();
            _client.NoDelay = true;

            using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(_options.ConnectTimeoutMs);

            try
            {
                await _client.ConnectAsync(_options.Host, _options.Port, timeoutCts.Token);

                // 应用 KeepAlive 选项
                if (_options.KeepAlive)
                {
                    _client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true);
                }

                // Socket-level timeouts only affect SYNCHRONOUS stream operations
                // (the async paths use their own linked CTS below). They exist so the
                // zero-copy Span send fast path — which must write synchronously
                // because a ref struct cannot cross an await — stays bounded instead
                // of blocking forever on a stalled peer.
                // 只落正值：Linux 上设负值（Timeout.Infinite = -1）会得 EINVAL，
                // 而新建 socket 的默认就是无限等待，跳过与 -1 语义等价。
                if (_options.WriteTimeoutMs > 0)
                {
                    _client.SendTimeout = _options.WriteTimeoutMs;
                }

                if (_options.ReadTimeoutMs > 0)
                {
                    _client.ReceiveTimeout = _options.ReadTimeoutMs;
                }

                _stream = _client.GetStream();
                _logger.LogDebug("Connected to {Host}:{Port}", _options.Host, _options.Port);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                _client.Dispose();
                _client = null;
                throw new TransportException(ErrorCode.Timeout, $"Connection to {ConnectionToken} timed out");
            }
            catch (Exception ex)
            {
                _client?.Dispose();
                _client = null;
                throw new TransportException(ErrorCode.ConnectionFailed, $"Failed to connect to {ConnectionToken}", ex);
            }
        }

        /// <inheritdoc />
        public async Task DisconnectAsync(CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_stream != null)
            {
                await _stream.DisposeAsync();
                _stream = null;
            }

            _client?.Dispose();
            _client = null;

            _logger.LogDebug("Disconnected from {Host}:{Port}", _options.Host, _options.Port);
        }

        /// <inheritdoc />
        public async Task SendAsync(byte[] data, CancellationToken ct = default)
        {
            EnsureConnected();

            await _ioLock.WaitAsync(ct);
            try
            {
                using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(_options.WriteTimeoutMs);

                try
                {
                    await _stream!.WriteAsync(data, timeoutCts.Token);
                    await _stream.FlushAsync(timeoutCts.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new TransportException(ErrorCode.Timeout, $"Send on {ConnectionToken} timed out");
                }
            }
            finally
            {
                _ioLock.Release();
            }
        }

        /// <inheritdoc />
        /// <remarks>
        ///     expand — 原生 Span 路径（非 DIM 桥接）：
        ///     <see cref="Stream.Write(ReadOnlySpan{byte})" /> 零拷贝直写，无 byte[] 分配。
        ///     Span 是 ref struct 不能跨 await，故写入为同步调用；超时由连接期设置的
        ///     Socket SendTimeout 兜底（对端停滞时抛 IOException → TransportException）。
        /// </remarks>
        public ValueTask SendAsync(ReadOnlySpan<byte> data, CancellationToken ct = default)
        {
            EnsureConnected();
            ct.ThrowIfCancellationRequested();

            // 与 byte[] 路径同一把 IO 锁，保证两种调用形态混用时帧完整性不变
            _ioLock.Wait(ct);
            try
            {
                try
                {
                    _stream!.Write(data);
                    _stream.Flush();
                }
                catch (IOException ex)
                {
                    // Socket SendTimeout 到期表现为 IOException；对端断链同样如此
                    throw new TransportException(ErrorCode.ConnectionLost, $"Send on {ConnectionToken} failed: {ex.Message}", ex);
                }
                return ValueTask.CompletedTask;
            }
            finally
            {
                _ioLock.Release();
            }
        }

        /// <inheritdoc />
        /// <remarks>
        ///     expand — 原生 Memory 路径：响应直填调用方缓冲，
        ///     消灭 byte[] 路径的 MemoryStream + 4096 读缓冲 + ToArray 三重分配。
        ///     与 byte[] 路径同语义：首段阻塞读（ReadTimeoutMs 内）必须收到数据，
        ///     后续以 50ms inter-byte 间隔尽力聚帧；缓冲写满即停（返回写入数）。
        /// </remarks>
        public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            EnsureConnected();

            await _ioLock.WaitAsync(ct);
            try
            {
                using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(_options.ReadTimeoutMs);

                try
                {
                    return await ReadIntoAsync(buffer, timeoutCts.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new TransportException(ErrorCode.Timeout, $"Receive on {ConnectionToken} timed out");
                }
            }
            finally
            {
                _ioLock.Release();
            }
        }

        /// <inheritdoc />
        /// <remarks>
        ///     expand — 原生 Span/Memory 组合路径：请求零拷贝直写，
        ///     响应直填调用方缓冲；全程持有 IO 锁与 byte[] 路径互斥。
        /// </remarks>
        public async ValueTask<int> SendReceiveAsync(ReadOnlyMemory<byte> data, Memory<byte> responseBuffer, CancellationToken ct = default)
        {
            EnsureConnected();

            await _ioLock.WaitAsync(ct);
            try
            {
                using CancellationTokenSource writeTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                writeTimeoutCts.CancelAfter(_options.WriteTimeoutMs);

                try
                {
                    await _stream!.WriteAsync(data, writeTimeoutCts.Token);
                    await _stream.FlushAsync(writeTimeoutCts.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new TransportException(ErrorCode.Timeout, $"Write on {ConnectionToken} timed out");
                }
                catch (IOException ex)
                {
                    throw new TransportException(ErrorCode.ConnectionLost, $"Connection lost on {ConnectionToken}", ex);
                }

                using CancellationTokenSource readTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                readTimeoutCts.CancelAfter(_options.ReadTimeoutMs);

                try
                {
                    return await ReadIntoAsync(responseBuffer, readTimeoutCts.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new TransportException(ErrorCode.Timeout, $"Read on {ConnectionToken} timed out");
                }
                catch (IOException ex)
                {
                    throw new TransportException(ErrorCode.ConnectionLost, $"Connection lost on {ConnectionToken}", ex);
                }
            }
            finally
            {
                _ioLock.Release();
            }
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;

            if (_stream != null)
            {
                await _stream.DisposeAsync();
                _stream = null;
            }

            _client?.Dispose();
            _client = null;

            _ioLock.Dispose();
        }

        private void EnsureConnected()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!IsConnected)
            {
                throw new TransportException(ErrorCode.ConnectionFailed, $"Not connected to {ConnectionToken}");
            }
        }

        /// <summary>
        ///     Memory 版聚帧读取（收口后为 TCP 唯一接收路径）：
        ///     首段读必须在 <paramref name="ct" /> 内返回至少 1 字节（否则视为连接关闭/超时）；
        ///     随后以 50ms inter-byte 超时尽力聚合后续分段；
        ///     调用方缓冲写满立即停止（截断语义，返回值=写入字节数）。
        /// </summary>
        private async ValueTask<int> ReadIntoAsync(Memory<byte> buffer, CancellationToken ct)
        {
            if (buffer.Length == 0)
            {
                return 0;
            }

            int total = 0;
            int bytesRead = await _stream!.ReadAsync(buffer, ct);
            if (bytesRead == 0)
            {
                throw new TransportException(ErrorCode.ConnectionLost, "Connection closed by remote");
            }
            total += bytesRead;

            if (total == buffer.Length)
            {
                return total;
            }

            using CancellationTokenSource interByteCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            interByteCts.CancelAfter(50);

            try
            {
                while (total < buffer.Length)
                {
                    bytesRead = await _stream.ReadAsync(buffer[total..], interByteCts.Token);
                    if (bytesRead == 0) break;
                    total += bytesRead;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // inter-byte 间隔到期 = 帧已收齐（与旧 byte[] 路径同语义）
            }

            return total;
        }

        /// <inheritdoc />
        /// <remarks>
        ///     原生实现：直接在 <see cref="NetworkStream" /> 上循环读满，
        ///     **不经** <see cref="ReadIntoAsync" /> 的 50ms inter-byte 启发式——
        ///     长度既已由 codec 精确算出，就不该再用定时猜帧边界。
        ///     <para>
        ///         超时语义：<c>ReadTimeoutMs</c> 覆盖"等满 count 字节"的**全程**
        ///         （而非逐字节），对齐上游 <c>TcpTransportInstance</c> 用
        ///         CompletableFuture 在协议层约束响应时间的做法。
        ///     </para>
        /// </remarks>
        public async ValueTask<int> ReadExactAsync(Memory<byte> buffer, int count, CancellationToken ct = default)
        {
            if (count == 0)
            {
                return 0;
            }

            if (buffer.Length < count)
            {
                throw new ArgumentOutOfRangeException(nameof(count),
                    $"count {count} exceeds buffer length {buffer.Length}");
            }

            EnsureConnected();

            await _ioLock.WaitAsync(ct);
            try
            {
                using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(_options.ReadTimeoutMs);

                int total = 0;
                try
                {
                    while (total < count)
                    {
                        int bytesRead = await _stream!.ReadAsync(buffer.Slice(total, count - total), timeoutCts.Token);
                        if (bytesRead == 0)
                        {
                            throw new TransportException(ErrorCode.ConnectionLost,
                                $"Connection closed after {total} of {count} requested bytes on {ConnectionToken}");
                        }

                        total += bytesRead;
                    }
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    // 等满 count 字节超时（区别于用户取消）
                    throw new TransportException(ErrorCode.Timeout,
                        $"Read of {count} bytes on {ConnectionToken} timed out after {total} bytes " +
                        $"({_options.ReadTimeoutMs}ms)");
                }

                return total;
            }
            finally
            {
                _ioLock.Release();
            }
        }
    }
}
