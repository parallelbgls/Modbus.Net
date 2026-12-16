using System.Buffers;
using System.Buffers.Binary;
using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ModCommon.Models;
using Transport;
using Transport.Configuration;
using Transport.Modbus;
using Transport.Scheduling;

namespace ModCommon.Services
{
    /// <summary>
    ///     Connection configuration for the ModScan master, covering both the
    ///     "Remote modbus/TCP Server" and serial RTU paths of the classic
    ///     Connection Details dialog.
    /// </summary>
    public sealed class ModScanConnectionConfig
    {
        public bool UseTcp { get; set; } = true;

        // TCP
        public string Host { get; set; } = "127.0.0.1";
        public int Port { get; set; } = 502;

        // RTU
        public string ComPort { get; set; } = "COM1";
        public int BaudRate { get; set; } = 19200;
        public int DataBits { get; set; } = 8;
        public string Parity { get; set; } = "NONE";
        public int StopBits { get; set; } = 1;

        // RTU modem lines (Connection Details ▸ Hardware Flow Control). Kept as the
        // dialog's verbatim text so the mapping to the transport enums lives in one
        // place (ConnectionSettingsMapper).
        public string DtrControl { get; set; } = "Disable";
        public string RtsControl { get; set; } = "Disable";
        public int RtsDelayBeforeMs { get; set; }
        public int RtsDelayAfterMs { get; set; }

        /// <summary>
        ///     `Wait for DSR from slave` → Win32 DCB <c>fDsrSensitivity</c>（接收只在 DSR 有效时进行）。
        ///     仅 Windows 生效；其余平台由传输层静默跳过。
        /// </summary>
        public bool WaitForDsr { get; set; }

        /// <summary>
        ///     `Wait for CTS from slave` → Win32 DCB <c>fOutxCtsFlow</c>（发送等 CTS）。仅 Windows 生效。
        /// </summary>
        public bool WaitForCts { get; set; }

        // Protocol Selections (parity §4.6b)
        /// <summary>
        ///     Transmission Mode 的成帧：串口分支据此选 ASCII / RTU codec
        ///     （网口分支固定 MBAP，不受此项影响）。
        /// </summary>
        public ModbusTransmissionMode TransferMode { get; set; } = ModbusTransmissionMode.Rtu;

        /// <summary>
        ///     `Slave Response Timeout`（毫秒）——**有效性阈值**，不是中止计时器：
        ///     应答到达时刻晚于它就判该次事务超时（见
        ///     <see cref="ModScanEngine.ResponseTimeoutMs" />），不绑传输层读超时。
        /// </summary>
        public int ResponseTimeoutMs { get; set; } = ProtocolSelections.DefaultResponseTimeoutMs;

        /// <summary>
        ///     传输层读窗口（毫秒），与 <see cref="ResponseTimeoutMs" /> 拆开：后者只判「应答算不算数」，
        ///     前者只决定一次读等多久。默认 <see cref="Timeout.Infinite" />（-1）＝**无读上界**，对齐参考件：
        ///     真机取证实测
        ///     TCP 应答延迟 5000 / 8000 ms 时下一帧分别在 5005.9–5011.4 / 8005.8–8013.6 ms 才发出
        ///     （应答到达后 6–14 ms），未发现读上界（若存在则 &gt;8000 ms）；`Slave Response Timeout`
        ///     只判应答有效性、不中止等待。显式设正数（毫秒）时仍在该值处中止（测试/调用方保留）。
        /// </summary>
        public int ReadTimeoutMs { get; set; } = DefaultReadTimeoutMs;

        /// <summary>
        ///     传输层读窗口默认值（毫秒）：<see cref="Timeout.Infinite" />（-1）＝无上界。
        ///     取证与理由见 <see cref="ReadTimeoutMs" />。
        ///     传输层把它原样落地：<see cref="TcpTransportOptions.ReadTimeoutMs" /> → <c>CancelAfter(-1)</c>
        ///     （永不取消）与 <c>ReceiveTimeout = -1</c>（无限等待）；<see cref="ComTransportOptions.ReadTimeoutMs" />
        ///     → <c>SerialPort.ReadTimeout = -1</c>（<see cref="System.IO.Ports.SerialPort.InfiniteTimeout" />）。
        /// </summary>
        public const int DefaultReadTimeoutMs = Timeout.Infinite;


        /// <summary>`Delay Between Polls` → 每一轮轮询完成后的固定等待（毫秒）。</summary>
        public int DelayBetweenPollsMs { get; set; } = ProtocolSelections.DefaultDelayBetweenPollsMs;

        /// <summary>
        ///     `Force modbus command 15 and 16 for single-point writes.` 连接时初始化
        ///     <see cref="ModScanEngine.ForceMultipleWrite" />（连接后仍可直接改该属性）。
        /// </summary>
        public bool ForceMultipleWrite { get; set; }
    }

    /// <summary>
    ///     Poll engine for the ModScan master window: connect, run periodic polls,
    ///     expose counters (Polls / Resps), and support single-point writes.
    ///     Keeps the transport/codec behind <see cref="ITransport"/>/<see cref="IProtocolCodec"/>
    ///     so tests can inject a fake.
    ///     <para>
    ///         C-11：周期轮询循环已迁移到 Transport.Core 的
    ///         <see cref="IWorkScheduler"/> —— <see cref="StartPolling(PollDefinition)"/> 注册一个
    ///         <see cref="IntervalTrigger"/>（**fixed-rate** 漂移策略 + clamp [50, 60000]，
    ///         按 Scan Rate 网格触发、不从完成后重新计时）驱动的
    ///         <see cref="IScheduledWork"/>；<see cref="StopPolling"/> 释放调度器。
    ///         公开签名与语义（IsPolling / 幂等 Start / ObjectDisposedException）保持不变。
    ///         启动仍为非阻塞：旧实现是 <c>_ = Task.Run(...)</c> fire-and-forget，
    ///         WorkScheduler.Start 同样只把循环任务入队（Task.Run）即返回，不卡 UI 线程。
    ///     </para>
    /// </summary>
    public sealed class ModScanEngine : IAsyncDisposable
    {
        /// <summary>轮询任务在调度器中的名称（同一引擎同一时刻只有一个轮询任务）。</summary>
        private const string PollWorkName = "modscan-poll";

        private readonly SemaphoreSlim _ioLock = new(1, 1);
        private readonly ILogger<ModScanEngine> _logger;
        private readonly Func<ModScanConnectionConfig, (ITransport transport, IProtocolCodec codec)> _transportFactory;

        private ITransport? _transport;
        private IProtocolCodec? _codec;

        /// <summary>
        ///     连接是否为 MBAP（网口）分支 —— 决定读到的帧要不要做**应答归属**校验。
        ///     串口分支没有交易号可判归属，只能在发帧前清输入缓冲（见
        ///     <see cref="SendReceivePooledAsync" />），故此处为 false 时不做归属判定。
        /// </summary>
        private bool _useTcp;
        private WorkScheduler? _pollScheduler;
        private long _pollCount;
        private long _validResponses;
        private long _txCount;
        private long _rxCount;
        private bool _disposed;

        public ModScanEngine(
            ILogger<ModScanEngine>? logger = null,
            Func<ModScanConnectionConfig, (ITransport, IProtocolCodec)>? transportFactory = null)
        {
            _logger = logger ?? NullLogger<ModScanEngine>.Instance;
            _transportFactory = transportFactory ?? DefaultTransportFactory;
        }

        public bool IsConnected => _transport?.IsConnected ?? false;
        public bool IsPolling { get; private set; }

        /// <summary>
        ///     当前连接的 codec 若实现 <see cref="IModbusRawFrameCodec" />，供 Run Script 引擎做
        ///     原始 PDU 成帧/剥壳（MBAP / RTU CRC / ASCII LRC）；未连接或非此类 codec 时为 <c>null</c>。
        /// </summary>
        public IModbusRawFrameCodec? RawFrameCodec => _codec as IModbusRawFrameCodec;

        /// <summary>
        ///     Run Script 的单次原始帧交换：把已成帧的请求字节发上线并等一帧应答。
        ///     无应答（超时 / 空读）返回 <c>null</c>（供 <c>R</c> 控制码判「期望无响应」）；
        ///     超时窗口取 <see cref="ResponseTimeoutMs" />（≤0 时取默认 <see cref="ModScanConnectionConfig.DefaultReadTimeoutMs" />
        ///     = <see cref="Timeout.Infinite" />，即无上界、等回帧或取消）。
        ///     <para>脚本帧照常进 Show Traffic（<see cref="FrameLogged" />），不碰消息计数器。</para>
        /// </summary>
        public async Task<byte[]?> ExchangeScriptFrameAsync(byte[] frame, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(frame);
            if (_transport is null)
                throw new InvalidOperationException("Not connected. Call ConnectAsync first.");

            await _ioLock.WaitAsync(ct);
            try
            {
                ITransport transport = _transport;
                await transport.DiscardInputBufferAsync(ct).ConfigureAwait(false);
                await transport.SendAsync(frame, ct).ConfigureAwait(false);
                LogFrame(true, frame);

                int timeoutMs = ResponseTimeoutMs > 0 ? ResponseTimeoutMs : ModScanConnectionConfig.DefaultReadTimeoutMs;
                using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(timeoutMs);

                byte[] buffer = ArrayPool<byte>.Shared.Rent(transport.ReceiveCapacity);
                try
                {
                    int count;
                    try
                    {
                        count = await transport.ReceiveAsync(buffer, timeoutCts.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    {
                        return null;
                    }
                    catch (TimeoutException)
                    {
                        return null;
                    }

                    if (count <= 0) return null;

                    byte[] received = buffer.AsSpan(0, count).ToArray();
                    LogFrame(false, received);
                    return received;
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }
            }
            finally
            {
                _ioLock.Release();
            }
        }

        /// <summary>
        ///     `Force modbus command 15 and 16 for single-point writes.`（Protocol Selections
        ///     复选框 1102）：开启时单点写改走 FC15（写 1 个线圈）/ FC16（写 1 个寄存器），
        ///     供不支持 FC05/FC06 的从站使用。连接时由
        ///     <see cref="ModScanConnectionConfig.ForceMultipleWrite" /> 初始化，连接后可直接改。
        /// </summary>
        public bool ForceMultipleWrite { get; set; }

        /// <summary>
        ///     `Slave Response Timeout`（毫秒）——**有效性阈值**，不是中止计时器：
        ///     一轮事务从**发帧**到**收到应答**的时长超过它就判该次超时（对外语义与异常路径一致：
        ///     <see cref="PollCompleted" /> 带错误、<see cref="ValidResponses" /> 不增），错误文案固定为
        ///     <c>** MODBUS Message TIME-OUT **</c>。迟到应答被丢弃，但不因此断链、重连或重发。
        ///     <para>
        ///         取证：T2500 / T4000 判超时、
        ///         T500 / T1200 正常计数，T2500-TO5000（阈值抬到 5000）恢复计数 ⇒ 判据就是本阈值。
        ///         连接时由 <see cref="ModScanConnectionConfig.ResponseTimeoutMs" /> 初始化，连接后可直接改
        ///         （同 <see cref="ForceMultipleWrite" />）。&lt;= 0 表示不做有效性判定。
        ///     </para>
        /// </summary>
        public int ResponseTimeoutMs { get; set; } = ProtocolSelections.DefaultResponseTimeoutMs;

        /// <summary>参考件超时横幅的逐字文案（红字，由界面展示）。</summary>
        public const string TimeoutMessage = "** MODBUS Message TIME-OUT **";

        public long PollCount => Interlocked.Read(ref _pollCount);
        public long ValidResponses => Interlocked.Read(ref _validResponses);

        /// <summary>Classic status-bar message counters: frames sent (Tx) and received (Rx).</summary>
        public long TxCount => Interlocked.Read(ref _txCount);
        public long RxCount => Interlocked.Read(ref _rxCount);

        /// <summary>Raised on every completed poll cycle (success or failure) with raw results.</summary>
        public event EventHandler<PollResultEventArgs>? PollCompleted;

        /// <summary>
        ///     Raised for every frame actually put on / taken from the wire — backs the
        ///     classic Setup ▸ Display Options ▸ Show Traffic view (help: "the serial
        ///     data stream is displayed in place of the data points").
        /// </summary>
        public event EventHandler<TrafficEventArgs>? FrameLogged;

        private void LogFrame(bool isTransmit, byte[] frame) =>
            FrameLogged?.Invoke(this, new TrafficEventArgs(isTransmit, frame));

        /// <summary>Reset the Polls / Resps counters (classic "Reset Ctrs").</summary>
        public void ResetCounters()
        {
            Interlocked.Exchange(ref _pollCount, 0);
            Interlocked.Exchange(ref _validResponses, 0);
            Interlocked.Exchange(ref _txCount, 0);
            Interlocked.Exchange(ref _rxCount, 0);
        }

        public async Task ConnectAsync(ModScanConnectionConfig config, CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            await DisconnectAsync(ct);

            (ITransport? transport, IProtocolCodec? codec) = _transportFactory(config);
            await transport.ConnectAsync(ct);

            // Protocol Selections 的强制 FC15/16 与有效性阈值随连接生效（连接后仍可直接改属性）。
            ForceMultipleWrite = config.ForceMultipleWrite;
            ResponseTimeoutMs = config.ResponseTimeoutMs;
            _useTcp = config.UseTcp;

            await _ioLock.WaitAsync(ct);
            try
            {
                _transport = transport;
                _codec = codec;
            }
            finally
            {
                _ioLock.Release();
            }

            _logger.LogInformation("ModScan connected ({Target})", config.UseTcp ? $"{config.Host}:{config.Port}" : config.ComPort);
        }

        public async Task DisconnectAsync(CancellationToken ct = default)
        {
            StopPolling();
            await _ioLock.WaitAsync(ct);
            try
            {
                if (_transport is not null)
                {
                    try { await _transport.DisconnectAsync(ct); }
                    catch (Exception ex) { _logger.LogWarning(ex, "Error during disconnect"); }
                    await _transport.DisposeAsync();
                    _transport = null;
                    _codec = null;
                }
            }
            finally
            {
                _ioLock.Release();
            }
        }

        /// <summary>Run a single poll (one read of the whole poll range).</summary>
        public async Task<bool> PollOnceAsync(PollDefinition poll, CancellationToken ct = default)
        {
            if (_transport is null || _codec is null)
                throw new InvalidOperationException("Not connected. Call ConnectAsync first.");

            Interlocked.Increment(ref _pollCount);

            await _ioLock.WaitAsync(ct);
            try
            {
                ProtocolRequest request = new ProtocolRequest
                {
                    FunctionCode = poll.PointType.ReadFunctionCode(),
                    SlaveAddress = poll.DeviceId,
                    StartAddress = poll.StartAddress,
                    Quantity = poll.Length,
                };

                byte[] encoded = _codec.Encode(request);
                Interlocked.Increment(ref _txCount);
                LogFrame(true, encoded);

                // 有效性阈值：
                // 量「发帧 → 收到应答」的整段时长；超过 `Slave Response Timeout` 就判该次事务超时 ——
                // 应答丢弃、Valid Slave Responses 不增、Polls 照常递增，且**不断链、不重连、不重发**
                // （下文 catch 路径的对外语义与本分支一致：PollCompleted 带错误）。
                // 参考件 T2500 / T4000（阈值 2000）判超时，T500 / T1200 正常计数，
                // 阈值抬到 5000 后同样的 2500 ms 延迟恢复计数 ⇒ 判据就是本阈值。
                long sentAt = Stopwatch.GetTimestamp();
                byte[] responseBytes = await SendReceivePooledAsync(_transport, encoded, ct);
                TimeSpan elapsed = Stopwatch.GetElapsedTime(sentAt);
                Interlocked.Increment(ref _rxCount);
                LogFrame(false, responseBytes);

                int validityThresholdMs = ResponseTimeoutMs;
                if (validityThresholdMs > 0 && elapsed.TotalMilliseconds > validityThresholdMs)
                {
                    _logger.LogWarning(
                        "Poll response arrived after {ElapsedMs:0} ms — beyond the {ThresholdMs} ms Slave Response Timeout; discarded",
                        elapsed.TotalMilliseconds, validityThresholdMs);
                    PollCompleted?.Invoke(this, new PollResultEventArgs(poll, null, TimeoutMessage));
                    return false;
                }

                ProtocolResponse decoded = _codec.Decode(responseBytes);

                if (!decoded.IsSuccess || decoded.Data is null)
                {
                    PollCompleted?.Invoke(this, new PollResultEventArgs(poll, null,
                        $"Modbus exception {decoded.ErrorCode}"));
                    return false;
                }

                Interlocked.Increment(ref _validResponses);
                // N10/C-1b：Data 是 Memory<byte>?（可能是切片视图），PollResultEventArgs.Data
                // 是 byte[]?（订阅者长期持有）→ ToArray 物化 owned 副本，事件语义不变。
                PollCompleted?.Invoke(this, new PollResultEventArgs(poll, decoded.Data.Value.ToArray(), null));
                return true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Poll failed");
                PollCompleted?.Invoke(this, new PollResultEventArgs(poll, null, ex.Message));
                return false;
            }
            finally
            {
                _ioLock.Release();
            }
        }

        /// <summary>
        ///     Start the periodic poll loop (adjustable interval, start/stop).
        ///     C-11：内部委托给 <see cref="WorkScheduler"/> + <see cref="IntervalTrigger"/>
        ///     （**fixed-rate**，clamp [50, 60000] —— 参考件的下一次请求落在 Scan Rate 网格上，
        ///     见 <see cref="DriftPolicy.FixedRate" /> 与该调用处的取证注释）；
        ///     非阻塞、幂等、失败跳过继续（SkipFailurePolicy 默认策略 = 旧
        ///     "catch → LogWarning → 继续下一轮"行为）。
        /// </summary>
        public void StartPolling(PollDefinition poll)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (IsPolling) return;

            // 默认 SkipFailurePolicy（跳过不重试）= 旧循环 catch → LogWarning → 继续的语义；
            // PollOnceAsync 自身已捕获并记录所有非取消异常（"Poll failed"），任务体不外抛。
            WorkScheduler scheduler = new();
            IScheduledWork work = new ScheduledWork(
                PollWorkName,
                async ct =>
                {
                    try
                    {
                        // `Delay Between Polls` **不参与**这里的节拍：它在 ViewModel 组装
                        // PollDefinition 时已按路径折算进 IntervalMs（串口 = max(Scan Rate, Delay)，
                        // TCP = Scan Rate；七组实测 TCP 读数）。该字段本身只随文档/连接参数持久化。
                        await PollOnceAsync(poll, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        // 停止轮询时的正常路径（旧循环 L192-195：break）
                    }
                },
                // fixed-rate：参考件的下一次请求是「Scan Rate 网格上第一个 ≥ 本轮应答到达时刻的点」
                // （T500→1000、T1200→2000、T2500→3000 ms），不是「完成后 + interval」——
                // fixed-delay 会把每轮的传输/解码耗时叠进周期（100 ms 网格 + 40 ms 耗时会变成 140 ms）。
                new IntervalTrigger(poll.IntervalMs, initialDelayMs: 0, DriftPolicy.FixedRate));
            scheduler.Register(work);
            scheduler.Start();

            _pollScheduler = scheduler;
            IsPolling = true;
        }

        /// <summary>
        ///     Stop the periodic poll loop.
        ///     C-11：停止并释放调度器（停止即释放定时器、无泄漏；
        ///     停止后不再有回调）。
        /// </summary>
        public void StopPolling()
        {
            WorkScheduler? scheduler = _pollScheduler;
            _pollScheduler = null;
            IsPolling = false;
            if (scheduler is not null)
            {
                scheduler.Stop();
                // Stop 已同步取消全部循环；异步释放（DisposeAsync）不阻塞 UI 线程，
                // 与旧实现"_pollCts?.Cancel() 后即返回"的非阻塞语义一致。
                _ = scheduler.DisposeAsync().AsTask();
            }
        }

        /// <summary>
        ///     Write a single coil: FC 05 normally, FC 15 (Force Multiple Coils, quantity 1)
        ///     when <see cref="ForceMultipleWrite" /> is on — the reference's workaround for slaves
        ///     that do not implement the single-point write functions.
        /// </summary>
        /// <remarks>
        ///     FC05 载荷是 <c>0xFF00</c>/<c>0x0000</c>；FC15 载荷是「字节数 + 位图」，单点写即
        ///     1 字节 <c>0x01</c>/<c>0x00</c>（语料 modbus.mspec：<c>byteCount = COUNT(value)</c>）。
        /// </remarks>
        public Task WriteSingleCoilAsync(byte deviceId, int address, bool value, CancellationToken ct = default)
        {
            if (ForceMultipleWrite)
            {
                byte[] bits = [value ? (byte)0x01 : (byte)0x00];
                return SendWriteAsync(0x0F, deviceId, address, 1, bits, ct);
            }

            byte[] data = value ? [(byte)0xFF, 0x00] : [(byte)0x00, 0x00];
            return SendWriteAsync(0x05, deviceId, address, 1, data, ct);
        }

        /// <summary>
        ///     Write a single holding register: FC 06 normally, FC 16 (Write Multiple Registers,
        ///     quantity 1) when <see cref="ForceMultipleWrite" /> is on.
        /// </summary>
        public Task WriteSingleRegisterAsync(byte deviceId, int address, ushort value, CancellationToken ct = default)
        {
            byte[] data = new byte[2];
            BinaryPrimitives.WriteUInt16BigEndian(data, value);
            return SendWriteAsync(ForceMultipleWrite ? (byte)0x10 : (byte)0x06, deviceId, address, 1, data, ct);
        }

        /// <summary>
        ///     Force Coils（Setup ▸ Extended ▸ Force Coils）：FC15 写多个线圈。
        ///     <paramref name="values" />[i] 是地址 <paramref name="address" />+i 的线圈状态；
        ///     位图由 <see cref="ForceCoilsController.PackBits" /> 打包（低位先发）。
        /// </summary>
        public Task WriteMultipleCoilsAsync(byte deviceId, int address, bool[] values, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(values);
            return SendWriteAsync(
                ForceCoilsController.FcForceMultipleCoils, deviceId, address, values.Length,
                ForceCoilsController.PackBits(values), ct);
        }

        /// <summary>
        ///     Preset Regs（Setup ▸ Extended ▸ Preset Regs）：FC16 写多个保持寄存器。
        ///     载荷 = 每寄存器 2 字节大端（<see cref="PresetRegsController.PackRegisters" />）。
        /// </summary>
        public Task WriteMultipleRegistersAsync(byte deviceId, int address, ushort[] values, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(values);
            return SendWriteAsync(
                PresetRegsController.FcPresetMultipleRegisters, deviceId, address, values.Length,
                PresetRegsController.PackRegisters(values), ct);
        }

        /// <summary>
        ///     Mask Write（Setup ▸ Extended ▸ Mask Write）：FC22 Mask Write Register。
        ///     PDU 字段名是 <c>referenceAddress</c> / <c>andMask</c> / <c>orMask</c>
        ///     （modbus.mspec <c>ModbusPDUMaskWriteHoldingRegisterRequest</c>），由
        ///     <see cref="ProtocolRequest.Extensions" /> 送进 PDU 字典 —— 复用 FC22 语料能力，
        ///     不手写帧。
        /// </summary>
        public Task MaskWriteRegisterAsync(byte deviceId, int address, ushort andMask, ushort orMask, CancellationToken ct = default)
        {
            Dictionary<string, object> extensions = new()
            {
                ["referenceAddress"] = address,
                ["andMask"] = andMask,
                ["orMask"] = orMask,
            };

            return SendWriteAsync(MaskWriteController.FcMaskWriteRegister, deviceId, address, 1, null, ct, extensions);
        }

        /// <summary>
        ///     User Msg（Setup ▸ Extended ▸ User Msg）：把自定义命令字节原样发上线路，**收满整个连接超时时间**
        ///     （`Slave Response Timeout`；≤0 时取默认无上界 <see cref="ModScanConnectionConfig.DefaultReadTimeoutMs" />
        ///     = <see cref="Timeout.Infinite" />），
        ///     返回收到的全部字节（连续到达的分片按到达顺序拼接）。超时窗口到点、传输层读窗口先到点
        ///     （<see cref="TimeoutException" />）或空读（0 字节）都结束收集。
        ///     <para>
        ///         🔴 **不计入消息计数器**（parity §4.5）：TxCount / RxCount / PollCount / ValidResponses
        ///         全部不动。线上帧照常进 Show Traffic（<see cref="FrameLogged" />）—— 那是「真的上过线」
        ///         的记录，不是计数器。
        ///     </para>
        /// </summary>
        public async Task<byte[]> SendUserMessageAsync(byte[] command, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(command);
            if (_transport is null || _codec is null)
                throw new InvalidOperationException("Not connected. Call ConnectAsync first.");

            await _ioLock.WaitAsync(ct);
            try
            {
                int timeoutMs = ResponseTimeoutMs > 0 ? ResponseTimeoutMs : ModScanConnectionConfig.DefaultReadTimeoutMs;
                using CancellationTokenSource timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeoutCts.CancelAfter(timeoutMs);

                LogFrame(true, command);
                await _transport.SendAsync(command, timeoutCts.Token).ConfigureAwait(false);

                List<byte> received = [];
                byte[] buffer = ArrayPool<byte>.Shared.Rent(_transport.ReceiveCapacity);
                try
                {
                    while (true)
                    {
                        int count;
                        try
                        {
                            count = await _transport.ReceiveAsync(buffer, timeoutCts.Token).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                        {
                            // 超时窗口到点：收满整个连接超时时间，结束收集。
                            break;
                        }
                        catch (TimeoutException)
                        {
                            // 传输层自己的读窗口先到点（ReadTimeoutMs）。
                            break;
                        }

                        if (count <= 0) break;

                        byte[] chunk = buffer.AsSpan(0, count).ToArray();
                        received.AddRange(chunk);
                        LogFrame(false, chunk);
                    }
                }
                finally
                {
                    ArrayPool<byte>.Shared.Return(buffer);
                }

                return received.ToArray();
            }
            finally
            {
                _ioLock.Release();
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;
            await DisconnectAsync();
            _ioLock.Dispose();
        }

        private async Task SendWriteAsync(
            byte functionCode, byte deviceId, int address, int quantity, byte[]? data,
            CancellationToken ct, IReadOnlyDictionary<string, object>? extensions = null)
        {
            if (_transport is null || _codec is null)
                throw new InvalidOperationException("Not connected. Call ConnectAsync first.");

            await _ioLock.WaitAsync(ct);
            try
            {
                ProtocolRequest request = new ProtocolRequest
                {
                    FunctionCode = functionCode,
                    SlaveAddress = deviceId,
                    StartAddress = address,
                    Quantity = quantity,
                    WriteData = data,
                    // 协议特有字段（如 FC22 的 referenceAddress/andMask/orMask）经扩展参数进 PDU 字典。
                    Extensions = extensions is null ? null : new Dictionary<string, object>(extensions),
                };
                byte[] encoded = _codec.Encode(request);
                Interlocked.Increment(ref _txCount);
                LogFrame(true, encoded);
                byte[] responseBytes = await SendReceivePooledAsync(_transport, encoded, ct);
                Interlocked.Increment(ref _rxCount);
                LogFrame(false, responseBytes);
                ProtocolResponse decoded = _codec.Decode(responseBytes);
                if (!decoded.IsSuccess)
                    throw new InvalidOperationException($"Write failed: {decoded.ErrorCode}");
            }
            finally
            {
                _ioLock.Release();
            }
        }

        /// <summary>
        ///     旧 <c>ITransport.SendReceiveAsync(byte[])</c> 已删除 ——
        ///     等价迁移为 <c>SendAsync</c> + <c>ReceiveAsync(Memory)</c> 池化单发单收
        ///     （真实 TCP/COM 传输的 ReceiveAsync(Memory) 仍是 50ms inter-byte 尽力聚合，
        ///     与旧路径同构；ToArray 精确裁剪，响应超过 ReceiveCapacity 时截断语义同旧 DIM 桥）。
        ///     <para>
        ///         parity §A A17 —— **应答归属**：上一轮超阈值/迟到的应答可能还滞留在接收侧，
        ///         若原样当成本轮应答就会读错值（TCP 上交易号不匹配；RTU 没有交易号）。两条判据：
        ///     </para>
        ///     <list type="number">
        ///         <item>
        ///             串口：发帧前清驱动输入缓冲（<see cref="ITransport.DiscardInputBufferAsync" />）
        ///             —— RTU/ASCII 帧里没有可判归属的字段，这是唯一手段。
        ///         </item>
        ///         <item>
        ///             网口：比对发送帧与本轮收到的帧的 MBAP 交易号（编码后前 2 字节），
        ///             不匹配就**丢弃该帧并继续读**，最多 <see cref="MaxDiscardedFramesPerRound" /> 帧；
        ///             每次重读仍受传输层自己的读窗口约束，故一轮不会被无限拖长。
        ///         </item>
        ///     </list>
        /// </summary>
        private async Task<byte[]> SendReceivePooledAsync(ITransport transport, byte[] encoded, CancellationToken ct)
        {
            // 串口先清缓冲：上一轮的迟到应答留在驱动缓冲里时，本轮第一次读就会拿到它。
            // TCP 的 DIM 实现是无操作 —— 字节流上不能丢字节（会切断在途帧边界），归属改由交易号判。
            await transport.DiscardInputBufferAsync(ct).ConfigureAwait(false);

            await transport.SendAsync(encoded, ct).ConfigureAwait(false);
            byte[] buffer = ArrayPool<byte>.Shared.Rent(transport.ReceiveCapacity);
            try
            {
                int count = await transport.ReceiveAsync(buffer, ct).ConfigureAwait(false);

                for (int discarded = 0; ; discarded++)
                {
                    byte[] received = buffer.AsSpan(0, count).ToArray();
                    if (!IsForeignTransaction(encoded, received))
                    {
                        return received;
                    }

                    // 这一帧属于更早的一轮（交易号对不上本轮请求）：丢弃、继续读本轮的应答。
                    // Tx/Rx 计数与 Show Traffic 仍按「真的上过线/下过线」记账 —— 它确实被收到了。
                    Interlocked.Increment(ref _rxCount);
                    LogFrame(false, received);
                    _logger.LogWarning(
                        "Discarded a stale response for transaction 0x{StaleTransaction:X4} while waiting for 0x{RequestTransaction:X4}",
                        TransactionId(received), TransactionId(encoded));

                    if (discarded + 1 >= MaxDiscardedFramesPerRound)
                    {
                        // 沿用既有的异常路径（PollCompleted 带错误、Valid Slave Responses 不增、不重发）。
                        throw new TransportException(ErrorCode.InvalidFrame,
                            $"No response for transaction 0x{TransactionId(encoded):X4} within the read window " +
                            $"({discarded + 1} stale frames discarded)");
                    }

                    count = await transport.ReceiveAsync(buffer, ct).ConfigureAwait(false);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        /// <summary>一轮里最多丢弃多少条**不属于本轮**的帧，之后判本轮失败。</summary>
        private const int MaxDiscardedFramesPerRound = 4;

        /// <summary>
        ///     收到的帧是否**不属于本轮**（上一轮滞留的应答）。
        /// </summary>
        /// <remarks>
        ///     只在「网口分支 + 本轮请求确实是 MBAP 成帧」时判定：串口没有交易号，
        ///     非 MBAP 的 codec（测试替身/其它协议）没有可判字段，两者都退回原有行为（一律接受）。
        ///     应答短到连交易号都没有时也一律接受 —— 让 codec 按原有错误路径报错，不在这里吞帧。
        /// </remarks>
        private bool IsForeignTransaction(byte[] request, byte[] response)
        {
            if (!_useTcp || !IsMbapFrame(request) || response.Length < 2)
            {
                return false;
            }

            return request[0] != response[0] || request[1] != response[1];
        }

        /// <summary>
        ///     MBAP 形状判定：协议号恒为 0 且长度字段自洽（length + 6 == 帧长）。
        ///     用它区分「有交易号的 MBAP 帧」与「其它成帧」—— 不靠 codec 类型判断，
        ///     这样引擎只依赖帧本身。
        /// </summary>
        private static bool IsMbapFrame(byte[] frame) =>
            frame.Length >= 7
            && frame[2] == 0x00
            && frame[3] == 0x00
            && (((frame[4] << 8) | frame[5]) + 6) == frame.Length;

        /// <summary>MBAP 交易号（前 2 字节，大端）。</summary>
        private static ushort TransactionId(byte[] frame) =>
            frame.Length >= 2 ? (ushort)((frame[0] << 8) | frame[1]) : (ushort)0;


        private static (ITransport, IProtocolCodec) DefaultTransportFactory(ModScanConnectionConfig config) =>
            CreateDefaultTransport(config);

        /// <summary>
        ///     The real TCP / serial transport + codec pair for a connection configuration.
        ///     Public so the frame-level wiring (codec choice, read timeout) can be asserted
        ///     without opening a socket or a COM port.
        /// </summary>
        public static (ITransport transport, IProtocolCodec codec) CreateDefaultTransport(ModScanConnectionConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);

            if (config.UseTcp)
            {
                return (new TcpTransport(BuildTcpOptions(config), NullLogger<TcpTransport>.Instance),
                        new Transport.Modbus.Codec.ModbusTcpMSpecCodec());
            }

            return (new ComTransport(BuildSerialOptions(config)), CreateSerialCodec(config));
        }

        /// <summary>
        ///     Serial branch codec: `Transmission Mode` picks the framing
        ///     (`ASCII` → ModbusAsciiMSpecCodec, everything else → RTU).
        /// </summary>
        /// <remarks>
        ///     🔴 方言差异未接线：STANDARD 与 DANIEL/ENRON/OMNI 两组的帧差异**未取证**
        ///     （参考件只暴露两对单选，没有任何可观测的帧证据），因此两组目前选同一个 codec，
        ///     方言值只随文档持久化。不得在这里编造差异。
        /// </remarks>
        public static IProtocolCodec CreateSerialCodec(ModScanConnectionConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);

            return config.TransferMode == ModbusTransmissionMode.Ascii
                ? new Transport.Modbus.Codec.ModbusAsciiMSpecCodec()
                : new Transport.Modbus.Codec.ModbusRtuMSpecCodec();
        }

        /// <summary>MBAP branch options — 读超时取独立的 <see cref="ModScanConnectionConfig.ReadTimeoutMs" />，
        /// 与 `Slave Response Timeout`（有效性阈值）无关。</summary>
        public static TcpTransportOptions BuildTcpOptions(ModScanConnectionConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);

            return new TcpTransportOptions
            {
                Host = config.Host,
                Port = config.Port,
                ReadTimeoutMs = config.ReadTimeoutMs,
            };
        }

        /// <summary>Serial branch options — 读超时同样取 <see cref="ModScanConnectionConfig.ReadTimeoutMs" />。</summary>
        public static ComTransportOptions BuildSerialOptions(ModScanConnectionConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);

            return new ComTransportOptions
            {
                PortName = config.ComPort,
                BaudRate = config.BaudRate,
                DataBits = config.DataBits,
                Parity = ConnectionSettingsMapper.ParseParity(config.Parity),
                StopBits = config.StopBits == 2 ? System.IO.Ports.StopBits.Two : System.IO.Ports.StopBits.One,
                ReadTimeoutMs = config.ReadTimeoutMs,
                DtrControl = ConnectionSettingsMapper.ParseDtrControl(config.DtrControl),
                RtsControl = ConnectionSettingsMapper.ParseRtsControl(config.RtsControl),
                RtsDelayBeforeSendMs = config.RtsDelayBeforeMs,
                RtsDelayAfterSendMs = config.RtsDelayAfterMs,
                WaitForDsr = config.WaitForDsr,
                WaitForCts = config.WaitForCts,
            };
        }
    }

    /// <summary>Event args for a completed poll cycle.</summary>
    public sealed class PollResultEventArgs : EventArgs
    {
        public PollResultEventArgs(PollDefinition poll, byte[]? data, string? error)
        {
            Poll = poll;
            Data = data;
            Error = error;
        }

        public PollDefinition Poll { get; }
        public byte[]? Data { get; }
        public string? Error { get; }
        public bool IsSuccess => Data is not null && Error is null;
    }

    /// <summary>One frame of the master/slave exchange, for the Show Traffic view.</summary>
    public sealed class TrafficEventArgs : EventArgs
    {
        public TrafficEventArgs(bool isTransmit, byte[] frame)
        {
            IsTransmit = isTransmit;
            Frame = frame;
        }

        /// <summary>True for a frame written to the wire, false for a received frame.</summary>
        public bool IsTransmit { get; }

        public byte[] Frame { get; }
    }
}
