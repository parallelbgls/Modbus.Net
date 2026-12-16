using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using Microsoft.Extensions.Logging;

namespace Transport.Modbus.Server
{

    /// <summary>
    ///     Modbus TCP 从站服务器配置
    /// </summary>
    public class ModbusTcpServerOptions
    {
        /// <summary>
        ///     监听端口（默认 502）
        /// </summary>
        public int Port { get; set; } = 502;

        /// <summary>
        ///     监听地址（默认 Any）
        /// </summary>
        public IPAddress ListenAddress { get; set; } = IPAddress.Any;

        /// <summary>
        ///     最大并发连接数
        /// </summary>
        public int MaxConnections { get; set; } = 32;

        /// <summary>
        ///     从站 ID（0 表示响应所有 ID）
        /// </summary>
        public byte UnitId { get; set; } = 0;

        /// <summary>
        ///     Optional replica-host compatibility switches (null = strict Modbus semantics).
        /// </summary>
        public ModbusServerCompatibilityOptions? Compatibility { get; set; }
    }

    /// <summary>
    ///     Modbus TCP 从站服务器
    /// </summary>
    public class ModbusTcpServer : IModbusServer
    {
        private readonly ModbusTcpServerOptions _options;
        private readonly ILogger<ModbusTcpServer>? _logger;
        private readonly ModbusPduHandler _pduHandler;

        /// <summary>PDU 处理器（诊断/测试用：Start 之后声明面运行时应当已预热）。</summary>
        internal ModbusPduHandler PduHandler => _pduHandler;
        private TcpListener? _listener;
        private CancellationTokenSource? _cts;
        private Task? _acceptTask;
        private readonly ConcurrentDictionary<string, TcpClient> _clients = new();
        private readonly ConcurrentDictionary<string, Task> _clientTasks = new();
        private bool _disposed;

        /// <summary>
        ///     初始化 Modbus TCP 服务器
        /// </summary>
        public ModbusTcpServer(IModbusDataStore dataStore, ModbusTcpServerOptions? options = null, ILogger<ModbusTcpServer>? logger = null)
        {
            DataStore = dataStore;
            _options = options ?? new ModbusTcpServerOptions();
            _logger = logger;
            _pduHandler = new ModbusPduHandler(dataStore, logger, _options.Compatibility);
        }

        /// <inheritdoc />
        public bool IsRunning => _listener is not null;

        /// <inheritdoc />
        public IModbusDataStore DataStore { get; }

        /// <inheritdoc />
        public event EventHandler<ModbusRequestEventArgs>? RequestReceived;

        /// <inheritdoc />
        public event EventHandler<ModbusResponseEventArgs>? ResponseSent;

        /// <inheritdoc />
        public event EventHandler<ClientConnectionEventArgs>? ClientConnected;

        /// <inheritdoc />
        public event EventHandler<ClientConnectionEventArgs>? ClientDisconnected;

        /// <inheritdoc />
        public Task StartAsync(CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (IsRunning)
            {
                throw new InvalidOperationException("Server is already running");
            }

            // 声明面运行时的首次构建要解析并校验两份语料（冷启动实测 ~1.7 s）：留到第一帧做会吃掉客户端的 1000 ms 读超时，
            // 而帧超时后仍然被执行（看上去像写失败、数据已落地）。所以在监听/开串口之前就把它建好。
            _pduHandler.WarmUpDeclaration(ModbusDeclarationGateway.TcpDriver);

            _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            _listener = new TcpListener(_options.ListenAddress, _options.Port);
            _listener.Start();

            _logger?.LogInformation("Modbus TCP server started on {Address}:{Port}", _options.ListenAddress, _options.Port);

            _acceptTask = AcceptClientsAsync(_cts.Token);
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public async Task StopAsync(CancellationToken ct = default)
        {
            if (!IsRunning) return;

            _cts?.Cancel();

            _listener?.Stop();
            _listener?.Dispose();
            _listener = null;

            foreach (KeyValuePair<string, TcpClient> kvp in _clients)
            {
                try
                {
                    kvp.Value.Dispose();
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Error closing client {ClientId}", kvp.Key);
                }
            }

            _clients.Clear();

            Task[] pendingTasks = _clientTasks.Values.ToArray();
            if (pendingTasks.Length > 0)
            {
                try
                {
                    await Task.WhenAll(pendingTasks).WaitAsync(TimeSpan.FromSeconds(5));
                }
                catch (TimeoutException)
                {
                }
            }

            if (_acceptTask is not null)
            {
                try
                {
                    await _acceptTask;
                }
                catch (OperationCanceledException)
                {
                }
            }

            _cts?.Dispose();
            _cts = null;

            _logger?.LogInformation("Modbus TCP server stopped");
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;

            await StopAsync();
            GC.SuppressFinalize(this);
        }

        private async Task AcceptClientsAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && _listener is not null)
            {
                try
                {
                    TcpClient client = await _listener.AcceptTcpClientAsync(ct);
                    string clientId = client.Client.RemoteEndPoint?.ToString() ?? "unknown";

                    if (_clients.Count >= _options.MaxConnections)
                    {
                        _logger?.LogWarning("Max connections reached, rejecting {ClientId}", clientId);
                        client.Dispose();
                        continue;
                    }

                    _clients[clientId] = client;
                    _logger?.LogInformation("Client connected: {ClientId}", clientId);
                    ClientConnected?.Invoke(this, new ClientConnectionEventArgs(clientId));

                    Task handlerTask = HandleClientAsync(client, clientId, ct);
                    _clientTasks[clientId] = handlerTask;
                    _ = handlerTask.ContinueWith(t => { _clientTasks.TryRemove(clientId, out _); }, TaskScheduler.Default);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger?.LogError(ex, "Error accepting client");
                }
            }
        }

        /// <summary>
        ///     完整 ADU 的固定前导长度：事务 ID(2) + 协议 ID(2) + 长度字段(2)。
        ///     其后的「长度字段」字节 = 单元 ID(1) + PDU(≤253)，因此整帧 = 6 + Length。
        /// </summary>
        private const int MbapHeaderBytes = 6;

        /// <summary>MBAP 长度字段上限（Modbus 规范：单元 ID + PDU ≤ 254，PDU ≤ 253）。</summary>
        private const int MaxMbapLengthBytes = 253;

        private async Task HandleClientAsync(TcpClient client, string clientId, CancellationToken ct)
        {
            NetworkStream stream = client.GetStream();
            // 非报文拼装：socket 读缓冲（框架缓冲）。整条连接复用一个池化数组，
            // Rent 返回的长度 ≥ 请求值，所有切片都按实际帧长取。
            byte[] buffer = ArrayPool<byte>.Shared.Rent(MbapHeaderBytes + MaxMbapLengthBytes);

            try
            {
                while (!ct.IsCancellationRequested && client.Connected)
                {
                    // Audit P1-1: TCP may fragment the 6-byte MBAP header across
                    // segments — accumulate reads until the full header arrives
                    // instead of dropping the connection on a short first read.
                    int headerRead = 0;
                    while (headerRead < MbapHeaderBytes)
                    {
                        int read = await stream.ReadAsync(buffer.AsMemory(headerRead, MbapHeaderBytes - headerRead), ct);
                        if (read == 0)
                        {
                            if (headerRead == 0)
                            {
                                break; // clean close between frames
                            }
                            _logger?.LogWarning("Client {ClientId} closed mid-MBAP-header ({Bytes} of 6 bytes)", clientId, headerRead);
                            return;
                        }
                        headerRead += read;
                    }
                    if (headerRead < MbapHeaderBytes) break;

                    // 长度字段在前导内的偏移 4；其值 = 单元 ID + PDU 的字节数。
                    ushort length = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(4));
                    if (length < 1 || length > MaxMbapLengthBytes)
                    {
                        _logger?.LogWarning("Invalid MBAP length {Length} from {ClientId}", length, clientId);
                        break;
                    }

                    // 帧体直接读进池化缓冲前导之后的位置，省掉一条中间帧体缓冲。
                    int totalRead = 0;
                    while (totalRead < length)
                    {
                        int read = await stream.ReadAsync(buffer.AsMemory(MbapHeaderBytes + totalRead, length - totalRead), ct);
                        if (read == 0) break;
                        totalRead += read;
                    }

                    if (totalRead < length) break;

                    // 交给处理器与事件订阅者的请求帧是按实际帧长切出的精确副本：
                    // 池化缓冲在连接结束时归还，事件里的 RawBytes 必须不随复用而变。
                    byte[] fullFrame = buffer.AsSpan(0, MbapHeaderBytes + length).ToArray();

                    ModbusPduHandler.AduProcessingResult? processed = ProcessRequest(fullFrame, clientId);
                    if (processed is null) continue;

                    await stream.WriteAsync(processed.ResponseFrame.AsMemory(), ct);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (IOException ex)
            {
                _logger?.LogDebug(ex, "Client {ClientId} disconnected", clientId);
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error handling client {ClientId}", clientId);
            }
            finally
            {
                // 池化缓冲必须在连接结束时归还，否则池内只增不减。
                ArrayPool<byte>.Shared.Return(buffer);
                _clients.TryRemove(clientId, out _);
                client.Dispose();
                _logger?.LogInformation("Client disconnected: {ClientId}", clientId);
                ClientDisconnected?.Invoke(this, new ClientConnectionEventArgs(clientId));
            }
        }

        /// <summary>
        ///     引擎驱动处理一条完整 MBAP+PDU 请求帧。解码/校验和/编码全部经
        ///     <see cref="ModbusPduHandler.ProcessRequestAdu"/>（ModbusADU 引擎路径）。
        ///     帧无效（解析异常）或 unitId 不匹配时返回 null（连接保持，不回包）。
        /// </summary>
        private ModbusPduHandler.AduProcessingResult? ProcessRequest(byte[] frame, string clientId)
        {
            ModbusPduHandler.AduProcessingResult processed;
            try
            {
                processed = _pduHandler.ProcessRequestAdu("MODBUS_TCP", frame);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Invalid Modbus TCP frame from {ClientId}", clientId);
                return null;
            }

            if (_options.UnitId != 0 && _options.UnitId != processed.UnitId)
            {
                return null;
            }

            RequestReceived?.Invoke(this, new ModbusRequestEventArgs(frame, processed.UnitId, processed.FunctionCode, processed.StartAddress, processed.Quantity, clientId));
            ResponseSent?.Invoke(this, new ModbusResponseEventArgs(processed.ResponseFrame, processed.UnitId, processed.FunctionCode, processed.IsErrorResponse, processed.ErrorCode, clientId));

            return processed;
        }
    }
}
