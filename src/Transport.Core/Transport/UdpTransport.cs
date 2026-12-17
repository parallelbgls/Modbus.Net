using System.Buffers;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace Transport
{

    /// <summary>
    ///     UDP 传输配置
    /// </summary>
    public class UdpTransportOptions
    {
        /// <summary>
        ///     远程主机地址
        /// </summary>
        public string Host { get; set; } = "127.0.0.1";

        /// <summary>
        ///     远程端口号
        /// </summary>
        public int Port { get; set; } = 502;

        /// <summary>
        ///     本地端口号（0 表示由系统分配）
        /// </summary>
        public int LocalPort { get; set; } = 0;

        /// <summary>
        ///     读取超时时间（毫秒）
        /// </summary>
        public int ReadTimeoutMs { get; set; } = 3000;

        /// <summary>
        ///     写入超时时间（毫秒）
        /// </summary>
        public int WriteTimeoutMs { get; set; } = 3000;

        /// <summary>
        ///     接收缓冲容量（字节）—— 即 <see cref="ITransport.ReceiveCapacity" />。
        ///     <c>&lt;= 0</c> 表示用 <see cref="TransportDefaults.UdpReceiveCapacity" />（65507，
        ///     对齐上游 <c>UdpTransportConfiguration.maxPacketSize</c>）。
        /// </summary>
        /// <remarks>
        ///     UDP 数据报是原子的（一次接收必然得到完整一帧），故此处的语义是**单帧上界声明**
        ///     而非累积缓冲容量。上游 L85-86 取 <c>max(receiveBufferSize, maxPacketSize)</c>，
        ///     默认值下同样是 65507。
        /// </remarks>
        public int ReceiveBufferSize { get; set; }
    }

    /// <summary>
    ///     UDP 传输层实现
    /// </summary>
    public class UdpTransport : ITransport
    {
        private readonly UdpTransportOptions _options;
        private readonly ILogger<UdpTransport> _logger;
        private readonly SemaphoreSlim _sendLock = new(1, 1);
        private readonly SemaphoreSlim _receiveLock = new(1, 1);
        private UdpClient? _client;
        private bool _disposed;
        private bool _connected;

        /// <summary>
        ///     初始化 UDP 传输层
        /// </summary>
        public UdpTransport(UdpTransportOptions options, ILogger<UdpTransport> logger)
        {
            _options = options;
            _logger = logger;
        }

        /// <inheritdoc />
        public string ConnectionToken => $"{_options.Host}:{_options.Port}";

        /// <inheritdoc />
        public int ReceiveCapacity =>
            TransportDefaults.NormalizeReceiveBufferSize(
                _options.ReceiveBufferSize, TransportDefaults.UdpReceiveCapacity);

        /// <inheritdoc />
        /// <remarks>UDP 数据报原子：一次接收 = 一条完整消息，<see cref="FrameReader" /> 须整报读入再切帧。</remarks>
        public bool IsMessageOriented => true;

        /// <inheritdoc />
        public bool IsConnected => _connected && _client != null;

        /// <inheritdoc />
        public Task ConnectAsync(CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            try
            {
                _client = new UdpClient(_options.LocalPort);
                _client.Connect(_options.Host, _options.Port);
                // Socket 级超时约束 Span 同步发送路径（与 TcpTransport 同构）。
                // 只落正值：Linux 上设负值（Timeout.Infinite = -1）会得 EINVAL，而新 socket 默认就是无限等待。
                if (_options.WriteTimeoutMs > 0)
                {
                    _client.Client.SendTimeout = _options.WriteTimeoutMs;
                }

                if (_options.ReadTimeoutMs > 0)
                {
                    _client.Client.ReceiveTimeout = _options.ReadTimeoutMs;
                }
                _connected = true;
                _logger.LogDebug("UDP client bound to local port, connected to {Host}:{Port}", _options.Host, _options.Port);
                return Task.CompletedTask;
            }
            catch (Exception ex)
            {
                _client?.Dispose();
                _client = null;
                throw new TransportException(ErrorCode.ConnectionFailed, $"Failed to setup UDP client for {ConnectionToken}", ex);
            }
        }

        /// <inheritdoc />
        public Task DisconnectAsync(CancellationToken ct = default)
        {
            _client?.Dispose();
            _client = null;
            _connected = false;

            _logger.LogDebug("UDP client disconnected from {Host}:{Port}", _options.Host, _options.Port);
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public async Task SendAsync(byte[] data, CancellationToken ct = default)
        {
            EnsureConnected();

            await _sendLock.WaitAsync(ct);
            try
            {
                using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(_options.WriteTimeoutMs);

                try
                {
                    await _client!.SendAsync(data, timeoutCts.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new TransportException(ErrorCode.Timeout, $"Send on {ConnectionToken} timed out");
                }
            }
            finally
            {
                _sendLock.Release();
            }
        }

        /// <inheritdoc />
        /// <remarks>
        ///     UDP 与流式传输的**根本差异**：数据报是原子的，一次接收必然得到完整一帧，
        ///     因此"读满 count 字节"**不能**靠循环拼接多个数据报（那会把两条独立消息粘成一条），
        ///     也不能"等余下部分"（同一数据报内不会再来更多字节）。
        ///     <para>
        ///         故本实现只接收**一个**数据报，要求它**恰好至少** <c>count</c> 字节：
        ///         <list type="bullet">
        ///             <item>0 字节 → <see cref="ErrorCode.ConnectionLost" /></item>
        ///             <item>不足 count → <see cref="ErrorCode.InvalidFrame" />（数据报比声明的帧短，
        ///                 是协议错误而非"再等等"——同一数据报内不会再来更多字节）</item>
        ///             <item>多于 count → <see cref="ErrorCode.InvalidFrame" />。两个平台表现不同：
        ///                 Windows 抛 <see cref="SocketError.MessageSize" /> 并丢弃该数据报；Linux 静默截断
        ///                 到缓冲长度。本实现固定给 socket 至少 <c>count + 1</c> 字节的接收窗口，
        ///                 于是截断后返回 <c>received &gt; count</c> 同样能判定"数据报更长"。
        ///                 多出的字节不可恢复，故帧已无法还原。</item>
        ///         </list>
        ///         推论：UDP 上调用方必须按 <see cref="ITransport.ReceiveCapacity" />（默认 65507，
        ///         IPv4 UDP 载荷上限）分配缓冲，才能容纳任意合法数据报。
        ///     </para>
        ///     <para>
        ///         这也是**不复用 DIM 默认实现**的原因：默认实现循环调用
        ///         <see cref="ReceiveAsync(Memory{byte}, CancellationToken)" />，在 UDP 上会跨数据报拼接。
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

            await _receiveLock.WaitAsync(ct);
            try
            {
                using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(_options.ReadTimeoutMs);

                // 窗口至少 count + 1 字节：Windows 在缓冲小于数据报时抛 MessageSize；
                // Linux 静默截断到窗口长度，此时返回 count + 1 > count 同样判"数据报更长"。
                byte[]? scratch = null;
                try
                {
                    Memory<byte> receiveBuffer = buffer;
                    if (buffer.Length <= count)
                    {
                        scratch = ArrayPool<byte>.Shared.Rent(count + 1);
                        receiveBuffer = scratch.AsMemory(0, count + 1);
                    }

                    int received;
                    try
                    {
                        received = await _client!.Client.ReceiveAsync(receiveBuffer, SocketFlags.None, timeoutCts.Token);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        throw new TransportException(ErrorCode.Timeout,
                            $"Receive of {count} bytes on {ConnectionToken} timed out ({_options.ReadTimeoutMs}ms)");
                    }
                    catch (SocketException ex) when (ex.SocketErrorCode == SocketError.MessageSize)
                    {
                        // Windows：缓冲小于数据报时抛 MessageSize，该数据报被丢弃、多出的字节不可恢复。
                        // 数据报原子 → 比声明帧长就是协议错误，与"短于帧长"同等对待。
                        throw new TransportException(ErrorCode.InvalidFrame,
                            $"UDP datagram on {ConnectionToken} is larger than the {count} bytes requested; " +
                            $"datagrams are atomic and the excess bytes are discarded by the socket, " +
                            $"so the frame cannot be recovered", ex);
                    }
                    catch (SocketException ex)
                    {
                        throw new TransportException(ErrorCode.ConnectionLost, $"UDP error on {ConnectionToken}", ex);
                    }

                    if (received == 0)
                    {
                        throw new TransportException(ErrorCode.ConnectionLost,
                            $"No datagram received on {ConnectionToken}");
                    }

                    if (received < count)
                    {
                        // 数据报原子：短于声明帧长就是协议错误，不是"再等等"
                        throw new TransportException(ErrorCode.InvalidFrame,
                            $"UDP datagram on {ConnectionToken} carried {received} bytes, " +
                            $"fewer than the {count} requested; datagrams are atomic so the remainder " +
                            $"will never arrive");
                    }

                    if (received > count)
                    {
                        // Linux：接收窗口只有 count + 1，截断后的返回值超过 count 即数据报更长
                        throw new TransportException(ErrorCode.InvalidFrame,
                            $"UDP datagram on {ConnectionToken} is larger than the {count} bytes requested; " +
                            "datagrams are atomic and the excess bytes are discarded by the socket, " +
                            "so the frame cannot be recovered");
                    }

                    if (scratch is not null)
                    {
                        receiveBuffer.Span[..count].CopyTo(buffer.Span[..count]);
                    }

                    return count;
                }
                finally
                {
                    if (scratch is not null)
                    {
                        ArrayPool<byte>.Shared.Return(scratch);
                    }
                }
            }
            finally
            {
                _receiveLock.Release();
            }
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            if (_disposed) return ValueTask.CompletedTask;
            _disposed = true;

            _client?.Dispose();
            _client = null;
            _connected = false;

            _sendLock.Dispose();
            _receiveLock.Dispose();

            return ValueTask.CompletedTask;
        }

        // =================================================================
        // 原生 Span/Memory 路径（非 DIM 桥接，与 TcpTransport 同构）
        // =================================================================

        /// <inheritdoc />
        /// <remarks>
        ///     原生实现：<see cref="UdpClient.Send(ReadOnlySpan{byte})" /> 零拷贝直发。
        ///     Span 不能跨 await → 同步发送；连接期设置的 Socket SendTimeout 兜底。
        /// </remarks>
        public ValueTask SendAsync(ReadOnlySpan<byte> data, CancellationToken ct = default)
        {
            EnsureConnected();
            ct.ThrowIfCancellationRequested();

            _sendLock.Wait(ct);
            try
            {
                try
                {
                    _client!.Send(data);
                }
                catch (SocketException ex)
                {
                    throw new TransportException(ErrorCode.ConnectionLost, $"Send on {ConnectionToken} failed: {ex.Message}", ex);
                }
                return ValueTask.CompletedTask;
            }
            finally
            {
                _sendLock.Release();
            }
        }

        /// <inheritdoc />
        /// <remarks>
        ///     原生实现：<see cref="UdpClient.ReceiveFromAsync(Memory{byte}, SocketFlags, IPEndPoint?, CancellationToken)" />
        ///     把数据报直填调用方缓冲（UDP 无聚帧问题——一个数据报一条消息，
        ///     超出缓冲的部分按协议栈语义截断，返回实际写入数）。
        /// </remarks>
        public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            EnsureConnected();

            await _receiveLock.WaitAsync(ct);
            try
            {
                using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(_options.ReadTimeoutMs);

                try
                {
                    // 已 Connect 的 socket 用 ReceiveAsync(Memory) 直填缓冲（连接版，
                    // 无 endpoint 参数；ReceiveFromAsync 要求非空 endpoint）。
                    // Memory 版重载在 Socket 上（UdpClient 无此形态）。
                    return await _client!.Client.ReceiveAsync(buffer, SocketFlags.None, timeoutCts.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new TransportException(ErrorCode.Timeout, $"Receive on {ConnectionToken} timed out");
                }
                catch (SocketException ex)
                {
                    throw new TransportException(ErrorCode.ConnectionLost, $"UDP error on {ConnectionToken}", ex);
                }
            }
            finally
            {
                _receiveLock.Release();
            }
        }

        /// <inheritdoc />
        /// <remarks>原生实现：发送 <see cref="UdpClient.SendAsync(ReadOnlyMemory{byte}, CancellationToken)" /> 零拷贝，接收直填缓冲。</remarks>
        public async ValueTask<int> SendReceiveAsync(ReadOnlyMemory<byte> data, Memory<byte> responseBuffer, CancellationToken ct = default)
        {
            EnsureConnected();

            await _sendLock.WaitAsync(ct);
            try
            {
                using CancellationTokenSource writeTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                writeTimeoutCts.CancelAfter(_options.WriteTimeoutMs);

                try
                {
                    await _client!.SendAsync(data, writeTimeoutCts.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new TransportException(ErrorCode.Timeout, $"Write on {ConnectionToken} timed out");
                }
                catch (SocketException ex)
                {
                    throw new TransportException(ErrorCode.ConnectionLost, $"UDP error on {ConnectionToken}", ex);
                }

                using CancellationTokenSource readTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                readTimeoutCts.CancelAfter(_options.ReadTimeoutMs);

                try
                {
                    return await _client.Client.ReceiveAsync(responseBuffer, SocketFlags.None, readTimeoutCts.Token);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    throw new TransportException(ErrorCode.Timeout, $"Read on {ConnectionToken} timed out");
                }
                catch (SocketException ex)
                {
                    throw new TransportException(ErrorCode.ConnectionLost, $"UDP error on {ConnectionToken}", ex);
                }
            }
            finally
            {
                _sendLock.Release();
            }
        }

        private void EnsureConnected()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!IsConnected)
            {
                throw new TransportException(ErrorCode.ConnectionFailed, $"UDP client not setup for {ConnectionToken}");
            }
        }
    }
}
