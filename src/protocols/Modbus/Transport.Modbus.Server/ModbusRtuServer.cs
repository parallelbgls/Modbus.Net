using System.Diagnostics;
using System.IO.Ports;
using Microsoft.Extensions.Logging;
using Transport.MSpec.Runtime;

namespace Transport.Modbus.Server
{

    /// <summary>
    ///     Modbus RTU 从站服务器配置
    /// </summary>
    public class ModbusRtuServerOptions
    {
        /// <summary>
        ///     串口名称（如 COM1）
        /// </summary>
        public string PortName { get; set; } = "COM1";

        /// <summary>
        ///     波特率
        /// </summary>
        public int BaudRate { get; set; } = 9600;

        /// <summary>
        ///     数据位
        /// </summary>
        public int DataBits { get; set; } = 8;

        /// <summary>
        ///     停止位
        /// </summary>
        public StopBits StopBits { get; set; } = StopBits.One;

        /// <summary>
        ///     奇偶校验
        /// </summary>
        public Parity Parity { get; set; } = Parity.None;

        /// <summary>
        ///     从站 ID（必须设置，RTU 模式不支持广播响应）
        /// </summary>
        public byte UnitId { get; set; } = 1;

        /// <summary>
        ///     帧间超时（毫秒），用于检测帧边界
        /// </summary>
        public int FrameTimeoutMs { get; set; } = 50;

        /// <summary>
        ///     Optional replica-host compatibility switches (null = strict Modbus semantics).
        /// </summary>
        public ModbusServerCompatibilityOptions? Compatibility { get; set; }
    }

    /// <summary>
    ///     Modbus RTU 从站服务器
    /// </summary>
    public class ModbusRtuServer : IModbusServer
    {
        private readonly ModbusRtuServerOptions _options;
        private readonly ModbusPduHandler _pduHandler;
        private readonly ILogger<ModbusRtuServer>? _logger;
        private SerialPort? _serialPort;
        private CancellationTokenSource? _cts;
        private Task? _receiveTask;
        private bool _disposed;

        /// <summary>
        ///     初始化 Modbus RTU 服务器
        /// </summary>
        public ModbusRtuServer(IModbusDataStore dataStore, ModbusRtuServerOptions? options = null, ILogger<ModbusRtuServer>? logger = null)
        {
            DataStore = dataStore;
            _options = options ?? new ModbusRtuServerOptions();
            _pduHandler = new ModbusPduHandler(dataStore, logger, _options.Compatibility);
            _logger = logger;
        }

        /// <inheritdoc />
        public bool IsRunning => _serialPort?.IsOpen ?? false;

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
            _pduHandler.WarmUpDeclaration(ModbusDeclarationGateway.RtuDriver);

            _cts = CancellationTokenSource.CreateLinkedTokenSource(ct);

            _serialPort = new SerialPort
            {
                PortName = _options.PortName,
                BaudRate = _options.BaudRate,
                DataBits = _options.DataBits,
                StopBits = _options.StopBits,
                Parity = _options.Parity,
                ReadTimeout = _options.FrameTimeoutMs * 2,
                WriteTimeout = 1000
            };

            try
            {
                _serialPort.Open();
            }
            catch
            {
                _serialPort?.Dispose();
                _serialPort = null;
                _cts?.Dispose();
                _cts = null;
                throw;
            }
            _logger?.LogInformation("Modbus RTU server started on {Port} ({BaudRate}/{DataBits}/{Parity}/{StopBits})",
                _options.PortName, _options.BaudRate, _options.DataBits, _options.Parity, _options.StopBits);

            string clientId = _options.PortName;
            ClientConnected?.Invoke(this, new ClientConnectionEventArgs(clientId));

            _receiveTask = ReceiveLoopAsync(_cts.Token);
            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public async Task StopAsync(CancellationToken ct = default)
        {
            if (!IsRunning && _serialPort is null) return;

            _cts?.Cancel();

            if (_receiveTask is not null)
            {
                try
                {
                    await _receiveTask;
                }
                catch (OperationCanceledException)
                {
                }
            }

            if (_serialPort?.IsOpen == true)
            {
                try { _serialPort.Close(); } catch (Exception ex) { _logger?.LogWarning(ex, "Error closing serial port"); }
            }

            try { _serialPort?.Dispose(); } catch (Exception ex) { _logger?.LogWarning(ex, "Error disposing serial port"); }
            _serialPort = null;

            try { _cts?.Dispose(); } catch (Exception ex) { _logger?.LogWarning(ex, "Error disposing CTS"); }
            _cts = null;

            string clientId = _options.PortName;
            ClientDisconnected?.Invoke(this, new ClientConnectionEventArgs(clientId));

            _logger?.LogInformation("Modbus RTU server stopped");
        }

        /// <inheritdoc />
        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;

            await StopAsync();
            GC.SuppressFinalize(this);
        }

        private async Task ReceiveLoopAsync(CancellationToken ct)
        {
            // 非报文拼装：串口读缓冲（框架缓冲）。
            byte[] buffer = new byte[512];

            while (!ct.IsCancellationRequested && _serialPort?.IsOpen == true)
            {
                try
                {
                    int totalRead = 0;

                    while (totalRead == 0 && !ct.IsCancellationRequested)
                    {
                        try
                        {
                            totalRead = await ReadFrameAsync(buffer, ct);
                        }
                        catch (TimeoutException)
                        {
                            continue;
                        }
                    }

                    if (totalRead == 0) break;

                    // 非报文拼装：只把本次读到的 N 字节从复用缓冲里截出来（框架缓冲）。
                    byte[] frame = buffer.AsSpan(0, totalRead).ToArray();

                    // Engine-driven ADU handling: the CRC is validated by the mspec
                    // checksum field inside ProcessRequestAdu (MSpecChecksumException).
                    ModbusPduHandler.AduProcessingResult processed;
                    try
                    {
                        processed = _pduHandler.ProcessRequestAdu("MODBUS_RTU", frame);
                    }
                    catch (MSpecChecksumException)
                    {
                        _logger?.LogWarning("CRC validation failed for frame from {Port}", _options.PortName);
                        continue;
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogWarning(ex, "Invalid RTU frame on {Port}", _options.PortName);
                        continue;
                    }

                    byte unitId = processed.UnitId;
                    if (_options.Compatibility?.RequestGate is null && unitId != _options.UnitId && unitId != 0)
                    {
                        continue;
                    }

                    RequestReceived?.Invoke(this, new ModbusRequestEventArgs(frame, unitId, processed.FunctionCode, processed.StartAddress, processed.Quantity, _options.PortName));
                    ResponseSent?.Invoke(this, new ModbusResponseEventArgs(processed.ResponseFrame, unitId, processed.FunctionCode, processed.IsErrorResponse, processed.ErrorCode, _options.PortName));

                    // Broadcast requests (unitId 0) are processed but never answered.
                    if (unitId != 0)
                    {
                        await _serialPort.BaseStream.WriteAsync(processed.ResponseFrame.AsMemory(0, processed.ResponseFrame.Length), ct);
                        await _serialPort.BaseStream.FlushAsync(ct);
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (IOException ex)
                {
                    _logger?.LogDebug(ex, "Serial port I/O error on {Port}", _options.PortName);
                    break;
                }
                catch (Exception ex)
                {
                    _logger?.LogError(ex, "Error in RTU receive loop on {Port}", _options.PortName);
                }
            }
        }

        private async Task<int> ReadFrameAsync(byte[] buffer, CancellationToken ct)
        {
            if (_serialPort is null) return 0;

            int totalRead = 0;
            Stopwatch stopwatch = Stopwatch.StartNew();

            while (true)
            {
                ct.ThrowIfCancellationRequested();

                if (_serialPort.BytesToRead > 0)
                {
                    int bytesRead = await _serialPort.BaseStream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), ct);
                    totalRead += bytesRead;
                    stopwatch.Restart();
                }
                else if (totalRead > 0)
                {
                    if (stopwatch.ElapsedMilliseconds >= _options.FrameTimeoutMs)
                    {
                        return totalRead;
                    }

                    await Task.Delay(1, ct);
                }
                else
                {
                    await Task.Delay(1, ct);
                }
            }
        }
    }
}
