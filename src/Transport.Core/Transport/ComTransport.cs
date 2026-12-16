using System.Diagnostics;
using System.IO.Ports;
using Microsoft.Extensions.Logging;
using Transport.Configuration;

namespace Transport
{

    /// <summary>
    ///     串口传输层实现
    /// </summary>
    public class ComTransport : ITransport, IDisposable
    {
        private readonly ISerialPortContext _port;
        private readonly ILogger<ComTransport>? _logger;
        private readonly SemaphoreSlim _ioLock = new(1, 1);
        private bool _disposed;

        /// <summary>
        ///     接收缓冲容量。4 个构造函数都链到 internal 的
        ///     <c>ComTransport(ISerialPortContext, ILogger)</c>（无 options），故字段自带默认值；
        ///     只有 options 构造函数会从 <see cref="ComTransportOptions.ReceiveBufferSize" /> 覆盖它。
        /// </summary>
        private readonly int _receiveCapacity = TransportDefaults.ComReceiveCapacity;

        private readonly SerialDtrControl _dtrControl;
        private readonly SerialRtsControl _rtsControl;
        private readonly int _rtsDelayBeforeMs;
        private readonly int _rtsDelayAfterMs;
        private readonly bool _waitForDsr;
        private readonly bool _waitForCts;

        /// <summary>
        ///     初始化串口传输层（使用选项对象）
        /// </summary>
        public ComTransport(ComTransportOptions options, ILogger<ComTransport>? logger = null)
            : this(new SystemSerialPortContext(CreateSerialPort(options)), options, logger)
        {
        }

        /// <summary>
        ///     初始化串口传输层（选项 + 注入的串口上下文）——测试用它落地 DTR/RTS 时序断言。
        /// </summary>
        internal ComTransport(ISerialPortContext portContext, ComTransportOptions options, ILogger<ComTransport>? logger = null)
            : this(portContext, logger)
        {
            _receiveCapacity = TransportDefaults.NormalizeReceiveBufferSize(
                options.ReceiveBufferSize, TransportDefaults.ComReceiveCapacity);
            _dtrControl = options.DtrControl;
            _rtsControl = options.RtsControl;
            _rtsDelayBeforeMs = Math.Max(0, options.RtsDelayBeforeSendMs);
            _rtsDelayAfterMs = Math.Max(0, options.RtsDelayAfterSendMs);
            _waitForDsr = options.WaitForDsr;
            _waitForCts = options.WaitForCts;
        }

        /// <summary>
        ///     初始化串口传输层（使用参数）
        /// </summary>
        /// <param name="portName">串口名称（如 COM1, /dev/ttyUSB0）</param>
        /// <param name="baudRate">波特率（默认 9600）</param>
        /// <param name="dataBits">数据位（默认 8）</param>
        /// <param name="stopBits">停止位（默认 One）</param>
        /// <param name="parity">奇偶校验（默认 None）</param>
        /// <param name="readTimeoutMs">读取超时时间（毫秒，默认 3000）</param>
        /// <param name="writeTimeoutMs">写入超时时间（毫秒，默认 3000）</param>
        public ComTransport(
            string portName,
            int baudRate = 9600,
            int dataBits = 8,
            StopBits stopBits = StopBits.One,
            Parity parity = Parity.None,
            int readTimeoutMs = 3000,
            int writeTimeoutMs = 3000)
            : this(new SerialPort
            {
                PortName = portName,
                BaudRate = baudRate,
                DataBits = dataBits,
                StopBits = stopBits,
                Parity = parity,
                ReadTimeout = readTimeoutMs,
                WriteTimeout = writeTimeoutMs
            })
        {
        }

        /// <summary>
        ///     初始化串口传输层（使用 <see cref="System.IO.Ports.SerialPort"/> 实例）
        /// </summary>
        public ComTransport(SerialPort serialPort, ILogger<ComTransport>? logger = null)
            : this(new SystemSerialPortContext(serialPort), logger)
        {
        }

        /// <summary>
        ///     初始化串口传输层（使用抽象串口上下文，用于测试注入）
        /// </summary>
        internal ComTransport(ISerialPortContext portContext, ILogger<ComTransport>? logger = null)
        {
            _port = portContext ?? throw new ArgumentNullException(nameof(portContext));
            _logger = logger;
        }

        /// <inheritdoc />
        public string ConnectionToken => _port.PortName;

        /// <inheritdoc />
        public bool IsConnected => _port.IsOpen;

        /// <inheritdoc />
        public int ReceiveCapacity => _receiveCapacity;

        /// <inheritdoc />
        public Task ConnectAsync(CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!_port.IsOpen)
            {
                _port.Open();
            }

            ApplyFlowControl();
            return Task.CompletedTask;
        }

        /// <summary>
        ///     打开端口后落地 DTR/RTS/Handshake 三线配置，随后再落地 DSR/CTS 敏感性（DCB 两位）。
        ///     串口上下文不支持 <see cref="ISerialFlowControl" /> 时（测试替身、非 SerialPort 适配器）
        ///     静默跳过——与选项出现之前完全不触碰这些线的旧行为一致。
        /// </summary>
        /// <remarks>
        ///     🔴 顺序有讲究：<see cref="System.IO.Ports.SerialPort" /> 的 <c>DtrEnable</c> /
        ///     <c>RtsEnable</c> / <c>Handshake</c> setter 会用它自己缓存的 DCB 整体重写设备状态，
        ///     所以 DCB 的两位必须放在这些赋值**之后**，否则会被覆盖。
        /// </remarks>
        private void ApplyFlowControl()
        {
            if (_port is ISerialFlowControl flow)
            {
                switch (_dtrControl)
                {
                    case SerialDtrControl.Disable:
                        flow.DtrEnable = false;
                        break;
                    case SerialDtrControl.Enable:
                    case SerialDtrControl.Handshake:
                        flow.DtrEnable = true;
                        break;
                }

                // Handshake / Toggle 由驱动在发送期间控制 RTS；Manual 由本类逐次改线（见 WriteWithRts*）。
                switch (_rtsControl)
                {
                    case SerialRtsControl.Disable:
                        flow.Handshake = Handshake.None;
                        flow.RtsEnable = false;
                        break;
                    case SerialRtsControl.Enable:
                        flow.Handshake = Handshake.None;
                        flow.RtsEnable = true;
                        break;
                    case SerialRtsControl.Handshake:
                    case SerialRtsControl.Toggle:
                        flow.RtsEnable = true;
                        flow.Handshake = Handshake.RequestToSend;
                        break;
                    case SerialRtsControl.Manual:
                        flow.Handshake = Handshake.None;
                        flow.RtsEnable = true;
                        break;
                }
            }

            if (_port is ISerialCommStateSource commState)
            {
                SerialDcbConfigurator.Apply(commState, _waitForDsr, _waitForCts, _port.PortName, _logger);
            }
        }

        /// <inheritdoc />
        public Task DisconnectAsync(CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_port.IsOpen)
            {
                _port.Close();
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public async Task SendAsync(byte[] data, CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!_port.IsOpen)
            {
                throw new TransportException(ErrorCode.ConnectionFailed, "Serial port is not connected");
            }

            await _ioLock.WaitAsync(ct);
            try
            {
                await WriteWithRtsAsync(data, ct);
            }
            finally
            {
                _ioLock.Release();
            }
        }

        /// <inheritdoc />
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _port.Dispose();
            _ioLock.Dispose();
            GC.SuppressFinalize(this);
        }

        // =================================================================
        // 原生 Span/Memory 路径（非 DIM 桥接，与 TcpTransport 同构）
        // =================================================================

        /// <inheritdoc />
        /// <remarks>
        ///     原生实现：<see cref="Stream.Write(ReadOnlySpan{byte})" /> 零拷贝直写。
        ///     Span 不能跨 await → 同步写；SerialPort WriteTimeout 兜底。
        /// </remarks>
        public ValueTask SendAsync(ReadOnlySpan<byte> data, CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_port.IsOpen)
            {
                throw new TransportException(ErrorCode.ConnectionFailed, "Serial port is not connected");
            }
            ct.ThrowIfCancellationRequested();

            _ioLock.Wait(ct);
            try
            {
                try
                {
                    WriteWithRts(data);
                }
                catch (TimeoutException ex)
                {
                    throw new TransportException(ErrorCode.Timeout, $"Send on {ConnectionToken} timed out", ex);
                }
                catch (IOException ex)
                {
                    throw new TransportException(ErrorCode.ConnectionLost, $"Send on {ConnectionToken} failed", ex);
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
        ///     原生实现：响应直填调用方缓冲（消灭旧 byte[] 路径的
        ///     MemoryStream + 4096 读缓冲 + ToArray 三重分配，收口后为串口唯一接收路径）。
        ///     语义：ReadTimeout 内必须收到至少 1 字节；BytesToRead==0 即帧完；
        ///     缓冲写满即停（截断语义，返回写入数）。
        /// </remarks>
        public async ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_port.IsOpen)
            {
                throw new TransportException(ErrorCode.ConnectionFailed, "Serial port is not connected");
            }

            await _ioLock.WaitAsync(ct);
            try
            {
                return await ReadIntoAsync(buffer, ct);
            }
            finally
            {
                _ioLock.Release();
            }
        }

        /// <inheritdoc />
        /// <remarks>
        ///     原生实现：<see cref="ISerialPortContext.DiscardInBuffer" />。Win32 <c>PurgeComm</c> 的
        ///     <c>PURGE_RXCLEAR</c> 等价物 —— 丢掉驱动侧已收但未读的字节。
        ///     <para>
        ///         主站用它排除「上一轮的迟到应答还留在缓冲里」：RTU/ASCII 帧没有交易号，
        ///         发帧前不清就会把陈旧帧当成本轮应答读走（读到错值）。
        ///         在 IO 锁内执行，与并发的 Send/Receive 互斥，避免清掉正在被读的那一帧。
        ///         端口未打开时无缓冲可清，直接返回（不抛）。
        ///     </para>
        /// </remarks>
        public async ValueTask DiscardInputBufferAsync(CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!_port.IsOpen)
            {
                return;
            }

            await _ioLock.WaitAsync(ct);
            try
            {
                _port.DiscardInBuffer();
            }
            finally
            {
                _ioLock.Release();
            }
        }

        /// <inheritdoc />
        /// <remarks>原生实现：请求零拷贝直写 + 响应直填缓冲；同一把 IO 锁与 byte[] 路径互斥。</remarks>
        public async ValueTask<int> SendReceiveAsync(ReadOnlyMemory<byte> data, Memory<byte> responseBuffer, CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_port.IsOpen)
            {
                throw new TransportException(ErrorCode.ConnectionFailed, "Serial port is not connected");
            }

            await _ioLock.WaitAsync(ct);
            try
            {
                _port.DiscardInBuffer();
                await WriteWithRtsAsync(data, ct);

                return await ReadIntoAsync(responseBuffer, ct);
            }
            finally
            {
                _ioLock.Release();
            }
        }

        /// <summary>
        ///     Memory 版聚帧读取（收口后为串口唯一接收路径）：
        ///     零中间缓冲对称实现。首段读必须在 ReadTimeout 内返回至少 1 字节；
        ///     随后 BytesToRead==0 视为帧完；缓冲写满即停（返回写入数）。
        ///     与 byte[] 路径一致：超时且 0 字节 → TransportException(Timeout)。
        /// </summary>
        private async ValueTask<int> ReadIntoAsync(Memory<byte> buffer, CancellationToken ct)
        {
            if (buffer.Length == 0)
            {
                return 0;
            }

            // 超时判定在**发起读之前**完成（见 WaitForReadableAsync 的机理说明）；
            // 一旦驱动缓冲里有字节，同步 Read 立即返回，不会越过 deadline。
            Stopwatch clock = Stopwatch.StartNew();
            if (!await WaitForReadableAsync(clock, _port.ReadTimeout, ct).ConfigureAwait(false))
            {
                throw new TransportException(ErrorCode.Timeout,
                    $"Serial port read timeout after {_port.ReadTimeout}ms");
            }

            int total = 0;
            try
            {
                while (total < buffer.Length)
                {
                    ct.ThrowIfCancellationRequested();

                    int available = _port.BytesToRead;
                    if (available <= 0)
                    {
                        // 与旧语义一致：BytesToRead == 0 即帧完（尽力聚合）
                        break;
                    }

                    int want = Math.Min(available, buffer.Length - total);
                    int bytesRead = _port.BaseStream.Read(buffer.Span.Slice(total, want));
                    if (bytesRead == 0)
                    {
                        break; // 与旧语义一致：流关闭 → 空结果
                    }

                    total += bytesRead;
                }
            }
            catch (ObjectDisposedException)
            {
                if (total == 0)
                {
                    throw;
                }
            }
            catch (IOException ex)
            {
                if (total == 0)
                {
                    throw new TransportException(ErrorCode.ConnectionLost,
                        $"Read on {_port.PortName} failed", ex);
                }
            }

            return total;
        }

        /// <summary>
        ///     等待串口驱动缓冲出现可读字节 —— **不发起阻塞读**，超时与取消都在这里判定。
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         🔴 为什么不能直接 <c>await BaseStream.ReadAsync(...)</c>：Windows 上
        ///         <see cref="System.IO.Ports.SerialPort.BaseStream" /> 是叠加 I/O 流，异步读**既不认**
        ///         <see cref="System.IO.Ports.SerialPort.ReadTimeout" />（COMMTIMEOUTS 只作用于同步 Read），
        ///         **也不认**取消令牌。对端静默时该读永不返回。
        ///     </para>
        ///     <para>
        ///         实测（VSPD 回环对，对端不发任何字节）：<c>ComTransport</c> ReadTimeout=500ms、
        ///         取消令牌 4s 到期，18s 后 <c>ReceiveAsync</c> 仍未返回；同一端口用
        ///         <see cref="ISerialPortContext.BytesToRead" /> 轮询 + 同步读则正常。
        ///         没有这一步，任何「从站离线 / 不应答」的串口事务都会把调用方永久挂住，
        ///         而 <see cref="ITransport.ReadExactAsync" /> 文档承诺的是
        ///         <see cref="ErrorCode.Timeout" />。
        ///     </para>
        /// </remarks>
        /// <param name="clock">调用方已启动的计时器（deadline 基准）</param>
        /// <param name="timeoutMs">超时毫秒；<c>&lt;= 0</c>（<c>SerialPort.InfiniteTimeout</c>）表示不限时</param>
        /// <param name="ct">取消令牌</param>
        /// <returns><c>true</c> = 有可读字节；<c>false</c> = 到 deadline 仍无数据</returns>
        private async Task<bool> WaitForReadableAsync(Stopwatch clock, int timeoutMs, CancellationToken ct)
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();

                if (_port.BytesToRead > 0)
                {
                    return true;
                }

                if (timeoutMs > 0 && clock.ElapsedMilliseconds >= timeoutMs)
                {
                    return false;
                }

                await Task.Delay(2, ct).ConfigureAwait(false);
            }
        }

        /// <inheritdoc />
        /// <remarks>
        ///     原生实现：在 <see cref="ISerialPortContext.BaseStream" /> 上循环读满，
        ///     **不经** <see cref="ReadIntoAsync" /> 的 <c>BytesToRead == 0</c> 即停启发式——
        ///     那是"尽力聚合"语义，长度既已由 codec 精确算出就不该再用它猜帧边界。
        ///     <para>
        ///         与 <see cref="ReadIntoAsync" /> 的一处有意差异：那里流结束返回 0（空结果），
        ///         这里读不满 <c>count</c> 就是**错误**（<see cref="ErrorCode.ConnectionLost" />）——
        ///         半帧对长度驱动接收没有意义，静默返回会让调用方拿到截断数据去解析。
        ///     </para>
        ///     <para>
        ///         超时：<c>ReadTimeout</c> 覆盖"等满 count 字节"的**全程**，且**不像**
        ///         <see cref="ReadIntoAsync" /> 那样"已读到部分就吞掉超时"——部分数据不构成帧。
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

            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_port.IsOpen)
            {
                throw new TransportException(ErrorCode.ConnectionFailed,
                    $"Serial port {_port.PortName} is not open");
            }

            await _ioLock.WaitAsync(ct);
            try
            {
                // deadline 覆盖"等满 count 字节"的**全程**（与旧实现一致：部分数据不构成帧）
                Stopwatch clock = Stopwatch.StartNew();
                int timeoutMs = _port.ReadTimeout;

                int total = 0;
                while (total < count)
                {
                    if (!await WaitForReadableAsync(clock, timeoutMs, ct).ConfigureAwait(false))
                    {
                        throw new TransportException(ErrorCode.Timeout,
                            $"Read of {count} bytes on {_port.PortName} timed out after {total} bytes " +
                            $"({timeoutMs}ms)");
                    }

                    int available = _port.BytesToRead;
                    if (available <= 0)
                    {
                        continue;
                    }

                    int want = Math.Min(available, count - total);
                    int bytesRead;
                    try
                    {
                        bytesRead = _port.BaseStream.Read(buffer.Span.Slice(total, want));
                    }
                    catch (IOException ex)
                    {
                        throw new TransportException(ErrorCode.ConnectionLost,
                            $"Serial port {_port.PortName} failed after {total} of {count} requested bytes", ex);
                    }

                    if (bytesRead == 0)
                    {
                        throw new TransportException(ErrorCode.ConnectionLost,
                            $"Serial port {_port.PortName} closed after {total} of {count} requested bytes");
                    }

                    total += bytesRead;
                }

                return total;
            }
            finally
            {
                _ioLock.Release();
            }
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }

        /// <summary>
        ///     同步写路径（Span 不能跨 <c>await</c>，故 RTS 延时用 <see cref="Thread.Sleep(int)" />）。
        /// </summary>
        private void WriteWithRts(ReadOnlySpan<byte> data)
        {
            if (_port is not ISerialFlowControl flow || _rtsControl != SerialRtsControl.Manual)
            {
                _port.BaseStream.Write(data);
                _port.BaseStream.Flush();
                return;
            }

            flow.RtsEnable = true;
            try
            {
                if (_rtsDelayBeforeMs > 0)
                {
                    Thread.Sleep(_rtsDelayBeforeMs);
                }

                _port.BaseStream.Write(data);
                _port.BaseStream.Flush();

                if (_rtsDelayAfterMs > 0)
                {
                    Thread.Sleep(_rtsDelayAfterMs);
                }
            }
            finally
            {
                flow.RtsEnable = false;
            }
        }

        /// <summary>
        ///     异步写路径：<see cref="SerialRtsControl.Manual" /> 时按「拉高 → 前置延时 → 写 → flush → 后置延时 → 释放」
        ///     的顺序逐次改线——<see cref="ComTransportOptions.RtsDelayBeforeSendMs" /> /
        ///     <see cref="ComTransportOptions.RtsDelayAfterSendMs" /> 两个延时落的就是这条时序。
        /// </summary>
        private async Task WriteWithRtsAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
        {
            if (_port is not ISerialFlowControl flow || _rtsControl != SerialRtsControl.Manual)
            {
                await _port.BaseStream.WriteAsync(data, ct).ConfigureAwait(false);
                await _port.BaseStream.FlushAsync(ct).ConfigureAwait(false);
                return;
            }

            flow.RtsEnable = true;
            try
            {
                if (_rtsDelayBeforeMs > 0)
                {
                    await Task.Delay(_rtsDelayBeforeMs, ct).ConfigureAwait(false);
                }

                await _port.BaseStream.WriteAsync(data, ct).ConfigureAwait(false);
                await _port.BaseStream.FlushAsync(ct).ConfigureAwait(false);

                if (_rtsDelayAfterMs > 0)
                {
                    await Task.Delay(_rtsDelayAfterMs, ct).ConfigureAwait(false);
                }
            }
            finally
            {
                flow.RtsEnable = false;
            }
        }

        private static SerialPort CreateSerialPort(ComTransportOptions options)
        {
            return new SerialPort
            {
                PortName = options.PortName,
                BaudRate = options.BaudRate,
                DataBits = options.DataBits,
                StopBits = options.StopBits,
                Parity = options.Parity,
                ReadTimeout = options.ReadTimeoutMs,
                WriteTimeout = options.WriteTimeoutMs
            };
        }
    }
}
