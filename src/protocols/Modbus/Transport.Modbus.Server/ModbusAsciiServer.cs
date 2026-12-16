using System.Diagnostics;
using System.IO.Ports;
using Microsoft.Extensions.Logging;
using Transport.Modbus.Codec;
using Transport.MSpec.Runtime;

namespace Transport.Modbus.Server
{
    /// <summary>
    ///     Modbus ASCII slave server configuration
    /// </summary>
    public class ModbusAsciiServerOptions
    {
        /// <summary>
        ///     Serial port name (e.g., COM1)
        /// </summary>
        public string PortName { get; set; } = "COM1";

        /// <summary>
        ///     Baud rate
        /// </summary>
        public int BaudRate { get; set; } = 9600;

        /// <summary>
        ///     Data bits (7 or 8, ASCII mode typically uses 7)
        /// </summary>
        public int DataBits { get; set; } = 7;

        /// <summary>
        ///     Stop bits
        /// </summary>
        public StopBits StopBits { get; set; } = StopBits.One;

        /// <summary>
        ///     Parity
        /// </summary>
        public Parity Parity { get; set; } = Parity.Even;

        /// <summary>
        ///     Slave unit ID
        /// </summary>
        public byte UnitId { get; set; } = 1;

        /// <summary>
        ///     Inter-frame timeout in milliseconds for detecting frame boundaries
        /// </summary>
        public int FrameTimeoutMs { get; set; } = 50;

        /// <summary>
        ///     Modbus 兼容开关（复刻宿主用）；缺省 null = 严格 Modbus。
        /// </summary>
        public ModbusServerCompatibilityOptions? Compatibility { get; set; }
    }

    /// <summary>
    ///     Modbus ASCII slave server
    ///     Listens on a serial port for Modbus ASCII frames and responds.
    ///     Frame format: : AA FC DATA LRC CRLF
    /// </summary>
    public class ModbusAsciiServer : IModbusServer
    {
        private readonly ModbusAsciiServerOptions _options;
        private readonly ModbusPduHandler _pduHandler;
        private readonly ILogger<ModbusAsciiServer>? _logger;
        private SerialPort? _serialPort;
        private CancellationTokenSource? _cts;
        private Task? _receiveTask;
        private bool _disposed;

        private const byte FrameStart = (byte)':';
        private const byte Cr = 0x0D;
        private const byte Lf = 0x0A;

        /// <summary>
        ///     Initialize Modbus ASCII server
        /// </summary>
        public ModbusAsciiServer(IModbusDataStore dataStore, ModbusAsciiServerOptions? options = null, ILogger<ModbusAsciiServer>? logger = null)
        {
            DataStore = dataStore;
            _options = options ?? new ModbusAsciiServerOptions();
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
            _pduHandler.WarmUpDeclaration(ModbusDeclarationGateway.AsciiDriver);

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
            _logger?.LogInformation("Modbus ASCII server started on {Port} ({BaudRate}/{DataBits}/{Parity}/{StopBits})",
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

            _logger?.LogInformation("Modbus ASCII server stopped");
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
            while (!ct.IsCancellationRequested && _serialPort?.IsOpen == true)
            {
                try
                {
                    byte[]? frame = await ReadAsciiFrameAsync(ct);
                    if (frame is null || frame.Length == 0)
                    {
                        continue;
                    }

                    // Engine-driven ADU handling: the LRC is validated by the mspec
                    // checksum field inside ProcessRequestAdu (MSpecChecksumException).
                    ModbusPduHandler.AduProcessingResult processed;
                    try
                    {
                        processed = _pduHandler.ProcessRequestAdu("MODBUS_ASCII", frame);
                    }
                    catch (MSpecChecksumException)
                    {
                        _logger?.LogWarning("LRC validation failed for ASCII frame on {Port}", _options.PortName);
                        continue;
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogWarning(ex, "Invalid ASCII frame on {Port}", _options.PortName);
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
                        byte[] asciiResponse = EncodeAsciiResponse(processed.ResponseFrame);
                        await _serialPort.BaseStream.WriteAsync(asciiResponse.AsMemory(0, asciiResponse.Length), ct);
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
                    _logger?.LogError(ex, "Error in ASCII receive loop on {Port}", _options.PortName);
                }
            }
        }

        private async Task<byte[]?> ReadAsciiFrameAsync(CancellationToken ct)
        {
            if (_serialPort is null) return null;

            // 非报文拼装：串口读缓冲（框架缓冲）。
            byte[] rawBuffer = new byte[1024];
            byte[] byteBuf = new byte[1];
            Stopwatch stopwatch = new Stopwatch();

            while (true)
            {
                ct.ThrowIfCancellationRequested();

                if (_serialPort.BytesToRead > 0)
                {
                    int read = await _serialPort.BaseStream.ReadAsync(byteBuf.AsMemory(0, 1), ct);
                    if (read == 0) break;
                    byte b = byteBuf[0];

                    if (b == FrameStart)
                    {
                        rawBuffer[0] = b;
                        int totalRead = 1;

                        stopwatch.Restart();

                        while (totalRead < rawBuffer.Length && !ct.IsCancellationRequested)
                        {
                            if (_serialPort.BytesToRead > 0)
                            {
                                read = await _serialPort.BaseStream.ReadAsync(byteBuf.AsMemory(0, 1), ct);
                                if (read == 0) break;
                                rawBuffer[totalRead++] = byteBuf[0];
                                stopwatch.Restart();

                                if (totalRead >= 5 && rawBuffer[totalRead - 2] == Cr && rawBuffer[totalRead - 1] == Lf)
                                {
                                    return DecodeAsciiFrame(rawBuffer, totalRead);
                                }
                            }
                            else
                            {
                                if (stopwatch.ElapsedMilliseconds >= _options.FrameTimeoutMs)
                                {
                                    _logger?.LogWarning("ASCII frame timeout (no CRLF received) on {Port}", _options.PortName);
                                    break;
                                }

                                await Task.Delay(1, ct);
                            }
                        }
                    }
                }
                else
                {
                    await Task.Delay(1, ct);
                }
            }

            return null;
        }

        /// <summary>
        ///     ASCII 文本帧 → 二进制 ADU（<c>address + PDU + LRC</c>）。
        ///     外壳折叠的唯一实现在 <see cref="ModbusAsciiHexFraming"/>（与客户端 codec 同一份）；
        ///     本方法只加服务端自己的最小长度判据，LRC 由 mspec 的 checksum 字段执法。
        /// </summary>
        private static byte[]? DecodeAsciiFrame(byte[] raw, int length)
        {
            int hexByteCount = length - 3;
            if (hexByteCount < 4 || hexByteCount % 2 != 0)
            {
                return null;
            }

            return ModbusAsciiHexFraming.TryDecode(raw.AsSpan(0, length), out byte[]? binaryAdu) ? binaryAdu : null;
        }

        /// <summary>
        ///     二进制 ADU → ASCII 文本帧（<c>':'</c> + 大写 hex + <c>CR LF</c>）。
        ///     委托 <see cref="ModbusAsciiHexFraming.Encode"/>：服务端不再自带 hex 折叠实现。
        /// </summary>
        internal static byte[] EncodeAsciiResponse(byte[] frame)
        {
            return ModbusAsciiHexFraming.Encode(frame);
        }
    }
}
