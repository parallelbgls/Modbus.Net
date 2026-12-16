using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Transport.Modbus.Server;

namespace ModCommon.Services
{
    /// <summary>
    ///     ModSim slave engine: owns the <see cref="DataStore"/> and the TCP server.
    ///     Value edits go straight into the DataStore, so they are visible to the
    ///     next master read with no extra wiring (ConcurrentDictionary is thread-safe).
    /// </summary>
    public sealed class ModSimEngine : IAsyncDisposable
    {
        private readonly ILogger<ModSimEngine> _logger;
        private readonly int _watchRows;
        private IModbusServer? _server;
        private Timer? _autoSimTimer;
        private Timer? _watchTimer;
        private DataSnapshot? _watchSnapshot;
        private long _requests;
        private long _responses;
        private readonly long[] _validMessages = new long[StatusChannelCount];
        private readonly long[] _invalidCrcs = new long[StatusChannelCount];
        private bool _disposed;

        /// <summary>Number of counter channels shown by `Connection Status Counters` (TCP + COMM 1..9).</summary>
        public const int StatusChannelCount = 10;

        /// <summary>Channel index 0 is the `modbus/TCP:` row; 1..9 are `COMM 1:` .. `COMM 9:`.</summary>
        public const int TcpStatusChannel = 0;

        /// <summary>How often the published data window is compared against the last snapshot.</summary>
        public const int WatchIntervalMs = 100;

        /// <summary>Upper bound of the watched span — the whole 0..9998 address space.</summary>
        private const int MaxWatchSpan = 10000;

        /// <param name="logger">Optional logger.</param>
        /// <param name="watchRows">
        ///     Rows of each data area the view renders. The store watcher compares exactly these
        ///     rows (the visible window) instead of the whole address space.
        /// </param>
        public ModSimEngine(ILogger<ModSimEngine>? logger = null, int watchRows = 100)
        {
            _logger = logger ?? NullLogger<ModSimEngine>.Instance;
            _watchRows = Math.Max(1, watchRows);
            DataStore = new DataStore();
        }

        public DataStore DataStore { get; }

        /// <summary>
        ///     从站应答裁剪策略：只应答已打开文档区间的并集，其余回异常 02
        ///     （ModSim32 语义，docs/modscansim-parity.md §7）。VM 在定义变化时喂新的区间集合。
        /// </summary>
        public SlaveRangePolicy RangePolicy { get; } = new();

        /// <summary>用当前打开的文档区间刷新裁剪策略（整体替换）。</summary>
        public void PublishDocuments(IEnumerable<SlaveRange> ranges) => RangePolicy.Update(ranges);
        public bool IsRunning => _server?.IsRunning ?? false;
        public int Port { get; private set; } = 502;

        /// <summary>
        ///     串口运行时占用的端口名（如 COM110）；TCP 模式为 <c>null</c>。
        ///     两种宿主互斥，同一时刻只有一个能跑（ModSim32 的 Connection ▸ Connect 语义：
        ///     一次一个连接，换承载就先断开旧的那个）。
        /// </summary>
        public string? SerialPortName { get; private set; }

        /// <summary>最近一次启动失败的原因（端口不存在/被占用等）；成功时为 <c>null</c>。</summary>
        public string? LastError { get; private set; }
        public long RequestCount => Interlocked.Read(ref _requests);
        public long ResponseCount => Interlocked.Read(ref _responses);
        public long TotalValidMessages => Sum(_validMessages);
        public long TotalInvalidCrcs => Sum(_invalidCrcs);
        public int ConnectedClients { get; private set; }

        /// <summary>
        ///     Map a serial port name to its `Connection Status Counters` row: COM1..COM9 → 1..9,
        ///     anything else (COM110, already occupies a row not in the reference dialog) → -1.
        /// </summary>
        public static int StatusChannelForPort(string? portName)
        {
            if (string.IsNullOrWhiteSpace(portName)) return -1;
            ReadOnlySpan<char> span = portName.AsSpan().Trim();
            if (span.Length <= 3 || !span.StartsWith("COM", StringComparison.OrdinalIgnoreCase)) return -1;
            return int.TryParse(span.Slice(3), out int number) && number is >= 1 and <= 9 ? number : -1;
        }

        /// <summary>Valid messages counted for one `Connection Status Counters` row (0 = modbus/TCP, 1..9 = COMM).</summary>
        public long GetValidMessages(int channel) =>
            channel >= 0 && channel < StatusChannelCount ? Interlocked.Read(ref _validMessages[channel]) : 0;

        /// <summary>Invalid CRC frames counted for one `Connection Status Counters` row.</summary>
        public long GetInvalidCrcs(int channel) =>
            channel >= 0 && channel < StatusChannelCount ? Interlocked.Read(ref _invalidCrcs[channel]) : 0;

        /// <summary>Zero every counter (dialog Reset button and `Reset Ctrs` semantics).</summary>
        public void ResetCounters()
        {
            Interlocked.Exchange(ref _requests, 0);
            Interlocked.Exchange(ref _responses, 0);
            for (int i = 0; i < StatusChannelCount; i++)
            {
                Interlocked.Exchange(ref _validMessages[i], 0);
                Interlocked.Exchange(ref _invalidCrcs[i], 0);
            }

            CountersChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Record an invalid-CRC frame on the serial port's channel (called by the server logger hook).</summary>
        public void RecordInvalidCrc(string? portName)
        {
            int channel = StatusChannelForPort(portName);
            if (channel < 0) return;
            Interlocked.Increment(ref _invalidCrcs[channel]);
            CountersChanged?.Invoke(this, EventArgs.Empty);
        }

        private static long Sum(long[] counters)
        {
            long total = 0;
            for (int i = 0; i < counters.Length; i++) total += Interlocked.Read(ref counters[i]);
            return total;
        }

        public event EventHandler? ServerStarted;

        /// <summary>
        ///     Raised for **every frame on the wire** — request and response — backing the classic
        ///     Display ▸ Show Traffic view.
        /// </summary>
        /// <remarks>
        ///     参考件实测：一条帧一行，请求与
        ///     应答**都记**（受控 FC03 读 4 寄存器后，同一 TID 出现两行，应答行为 17 格，含字节数
        ///     008 与写回值）。此前的「只记收帧」读法已被该取证更正。
        /// </remarks>
        public event EventHandler<TrafficEventArgs>? FrameLogged;
        public event EventHandler? ServerStopped;
        public event EventHandler? CountersChanged;

        // ── Auto Simulation (classic ModSim "Auto Simulation" toggle) ───
        /// <summary>Whether register values are currently being varied automatically.</summary>
        public bool IsAutoSimulating => _autoSimTimer is not null;

        /// <summary>Raised after each auto-simulation tick mutates the DataStore.</summary>
        public event EventHandler? AutoSimulationTick;

        /// <summary>
        ///     Raised when the visible data window changed in the store without this process's
        ///     own edits — i.e. a remote master wrote through the slave server, or a local edit
        ///     landed outside the calling VM. The view repaints on it so the grid follows the
        ///     reference (ModSim32 shows remote writes immediately).
        /// </summary>
        public event EventHandler? DataChanged;

        /// <summary>
        ///     Start comparing the visible data window against the last snapshot. Called by
        ///     <see cref="StartAsync" />: a stopped slave cannot receive remote writes, so the
        ///     watcher idles with the server.
        /// </summary>
        public void StartWatching()
        {
            if (_watchTimer is not null) return;
            _watchSnapshot = CaptureSnapshot();
            _watchTimer = new Timer(_ => WatchTick(), null, WatchIntervalMs, WatchIntervalMs);
        }

        /// <summary>Stop watching the store (idempotent; also called by <see cref="StopAsync" />).</summary>
        public void StopWatching()
        {
            Timer? timer = Interlocked.Exchange(ref _watchTimer, null);
            timer?.Dispose();
            _watchSnapshot = null;
        }

        private void WatchTick()
        {
            if (_disposed) return;
            try
            {
                DataSnapshot current = CaptureSnapshot();
                DataSnapshot? previous = _watchSnapshot;
                if (previous is not null && current.ContentEquals(previous)) return;

                _watchSnapshot = current;
                DataChanged?.Invoke(this, EventArgs.Empty);
            }
            catch (ObjectDisposedException)
            {
                // The window tore down between the timer callback being queued and it running.
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "ModSim store watcher failed; continuing");
            }
        }

        /// <summary>
        ///     Span the watcher scans: the union of every published document range, so a document
        ///     defined at wire 9000 is watched exactly like one at 0. Falls back to the visible-row
        ///     default while no range is published.
        /// </summary>
        private DataSnapshot CaptureSnapshot()
        {
            IReadOnlyList<SlaveRange> ranges = RangePolicy.Ranges;
            int start = int.MaxValue;
            int end = 0;
            foreach (SlaveRange range in ranges)
            {
                start = Math.Min(start, range.Start);
                end = Math.Max(end, range.End);
            }

            if (end <= start)
                return new DataSnapshot(this, 0, _watchRows);

            start = Math.Max(0, start);
            return new DataSnapshot(this, start, Math.Min(end - start, MaxWatchSpan));
        }

        /// <summary>
        ///     Immutable copy of the visible data window. Comparing content (not object identity)
        ///     keeps a read-only poll storm from repainting the grid: Modbus reads never mutate
        ///     the store, so only writes produce a difference.
        /// </summary>
        private sealed class DataSnapshot
        {
            private readonly ushort[] _holding;
            private readonly ushort[] _input;
            private readonly bool[] _coils;
            private readonly bool[] _discrete;

            internal DataSnapshot(ModSimEngine engine, int start, int rows)
            {
                _holding = new ushort[rows];
                _input = new ushort[rows];
                _coils = new bool[rows];
                _discrete = new bool[rows];
                for (int i = 0; i < rows; i++)
                {
                    int address = start + i;
                    _holding[i] = engine.GetHoldingRegister(address);
                    _input[i] = engine.GetInputRegister(address);
                    _coils[i] = engine.GetCoil(address);
                    _discrete[i] = engine.GetDiscreteInput(address);
                }
            }

            internal bool ContentEquals(DataSnapshot other) =>
                _holding.AsSpan().SequenceEqual(other._holding) &&
                _input.AsSpan().SequenceEqual(other._input) &&
                _coils.AsSpan().SequenceEqual(other._coils) &&
                _discrete.AsSpan().SequenceEqual(other._discrete);
        }

        /// <summary>
        ///     Start varying register values automatically (classic "Auto Simulation").
        ///     Holding and input registers count up each tick; coils and discrete inputs
        ///     ripple. Values land directly in the <see cref="DataStore"/>, so a connected
        ///     master sees them on its next read.
        /// </summary>
        public void StartAutoSimulation(int intervalMs = 500)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (IsAutoSimulating) return;

            int period = Math.Clamp(intervalMs, 50, 60000);
            _autoSimTimer = new Timer(_ => SimulateTick(), null, period, period);
            _logger.LogInformation("ModSim auto simulation started ({IntervalMs} ms)", period);
        }

        /// <summary>Stop auto simulation (values hold at their current state).</summary>
        public void StopAutoSimulation()
        {
            Timer? timer = Interlocked.Exchange(ref _autoSimTimer, null);
            if (timer is null) return;
            timer.Dispose();
            _logger.LogInformation("ModSim auto simulation stopped");
        }

        private void SimulateTick()
        {
            // Registers count up; bits ripple across the first word of each area.
            for (int i = 0; i < 10; i++)
            {
                ushort hr = DataStore.HoldingRegisters.TryGetValue(i, out ushort h) ? h : (ushort)0;
                DataStore.WriteHoldingRegister(i, (ushort)(hr + 1));
                ushort ir = DataStore.InputRegisters.TryGetValue(i, out ushort r) ? r : (ushort)0;
                DataStore.SetInputRegister(i, (ushort)(ir + 1));
                DataStore.WriteCoil(i, (hr & 1) != 0);
                DataStore.SetDiscreteInput(i, (r & 1) != 0);
            }

            AutoSimulationTick?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        ///     ModSim32 参考件实测的从站语义（A18）：
        ///     FC03 无 125 上限（qty=0 回 <c>03 00</c>）、unit id 不静默过滤而是交 <see cref="RangePolicy"/>
        ///     判：只认文档 Device Id 与 0，其余一律异常 02。库侧默认仍保持严格 Modbus 规范，
        ///     这里只是在复刻宿主配置里显式打开兼容开关。
        /// </summary>
        private ModbusServerCompatibilityOptions BuildCompatibility() => new()
        {
            UnboundedHoldingRegisterQuantity = true,
            RequestGate = RangePolicy.IsRequestServed,
        };

        /// <summary>Start the TCP slave on the given port (default 502).</summary>
        public async Task StartAsync(int port = 502, CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // One connection at a time: switching transports tears the old host down first.
            if (IsRunning) await StopAsync(ct);

            // The window lives on the DATA STORE: an out-of-window access throws
            // range-unavailable, and the declaration face turns that into the protocol's
            // illegal-data-address answer (Modbus: 01 83 02) with a properly encoded frame.
            DataStore.AddressPolicy = RangePolicy;

            ModbusTcpServer server = new(
                DataStore,
                new ModbusTcpServerOptions { Port = port, MaxConnections = 32, Compatibility = BuildCompatibility() },
                NullLogger<ModbusTcpServer>.Instance);
            _server = server;
            server.RequestReceived += (_, e) =>
            {
                Interlocked.Increment(ref _requests);
                Interlocked.Increment(ref _validMessages[TcpStatusChannel]);
                FrameLogged?.Invoke(this, new TrafficEventArgs(isTransmit: false, e.RawBytes));
                CountersChanged?.Invoke(this, EventArgs.Empty);
            };
            server.ResponseSent += (_, e) =>
            {
                Interlocked.Increment(ref _responses);
                FrameLogged?.Invoke(this, new TrafficEventArgs(isTransmit: true, e.RawBytes));
                CountersChanged?.Invoke(this, EventArgs.Empty);
            };
            server.ClientConnected += (_, _) => ConnectedClients++;
            server.ClientDisconnected += (_, _) => ConnectedClients = Math.Max(0, ConnectedClients - 1);

            Port = port;
            SerialPortName = null;
            LastError = null;
            Task start = server.StartAsync(ct);
            StartWatching();
            _logger.LogInformation("ModSim TCP server started on port {Port}", port);
            ServerStarted?.Invoke(this, EventArgs.Empty);
            await start;
        }

        /// <summary>
        ///     在串口上启动 RTU 从站（ModSim32 的 Connection ▸ Connect ▸ Port N）。
        ///     与 TCP 宿主互斥：已在运行时先停掉旧宿主。
        /// </summary>
        /// <returns><c>true</c> 表示已开始监听；失败时原因写在 <see cref="LastError"/>，不抛异常。</returns>
        public async Task<bool> TryStartSerialAsync(string portName, int baudRate = 9600, byte unitId = 1, CancellationToken ct = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (IsRunning) await StopAsync(ct);

            DataStore.AddressPolicy = RangePolicy;

            ModbusRtuServer server = new(
                DataStore,
                new ModbusRtuServerOptions
                {
                    PortName = portName,
                    BaudRate = baudRate,
                    UnitId = unitId,
                    Compatibility = BuildCompatibility(),
                },
                new CrcCountingLogger(this, portName));
            int statusChannel = StatusChannelForPort(portName);
            server.RequestReceived += (_, e) =>
            {
                Interlocked.Increment(ref _requests);
                // COM1..COM9 map to the dialog's COMM 1..9 rows; other ports only bump totals.
                if (statusChannel >= 0) Interlocked.Increment(ref _validMessages[statusChannel]);
                FrameLogged?.Invoke(this, new TrafficEventArgs(isTransmit: false, e.RawBytes));
                CountersChanged?.Invoke(this, EventArgs.Empty);
            };
            server.ResponseSent += (_, e) =>
            {
                Interlocked.Increment(ref _responses);
                FrameLogged?.Invoke(this, new TrafficEventArgs(isTransmit: true, e.RawBytes));
                CountersChanged?.Invoke(this, EventArgs.Empty);
            };

            try
            {
                await server.StartAsync(ct);
            }
            catch (Exception ex)
            {
                // Port missing / already open: the reference reports it in the status bar
                // instead of exiting, so the failure has to stay recoverable here.
                await server.DisposeAsync().ConfigureAwait(false);
                LastError = ex.Message;
                SerialPortName = null;
                _logger.LogWarning(ex, "ModSim RTU server failed to open {PortName}", portName);
                return false;
            }

            _server = server;
            SerialPortName = portName;
            LastError = null;
            StartWatching();
            _logger.LogInformation("ModSim RTU server started on {PortName}", portName);
            ServerStarted?.Invoke(this, EventArgs.Empty);
            return true;
        }

        public async Task StopAsync(CancellationToken ct = default)
        {
            StopWatching();
            SerialPortName = null;
            if (_server is null) return;
            await _server.StopAsync(ct);
            await _server.DisposeAsync();
            _server = null;
            ConnectedClients = 0;
            _logger.LogInformation("ModSim TCP server stopped");
            ServerStopped?.Invoke(this, EventArgs.Empty);
        }

        // ── Data editing helpers (classic ModSim four areas) ────────────

        public void SetCoil(int address, bool value) => DataStore.WriteCoil(address, value);
        public void SetDiscreteInput(int address, bool value) => DataStore.SetDiscreteInput(address, value);
        public void SetInputRegister(int address, ushort value) => DataStore.SetInputRegister(address, value);
        public void SetHoldingRegister(int address, ushort value) => DataStore.WriteHoldingRegister(address, value);

        public bool GetCoil(int address) => DataStore.Coils.TryGetValue(address, out bool v) && v;
        public bool GetDiscreteInput(int address) => DataStore.DiscreteInputs.TryGetValue(address, out bool v) && v;
        public ushort GetInputRegister(int address) => DataStore.InputRegisters.TryGetValue(address, out ushort v) ? v : (ushort)0;
        public ushort GetHoldingRegister(int address) => DataStore.HoldingRegisters.TryGetValue(address, out ushort v) ? v : (ushort)0;

        public async ValueTask DisposeAsync()
        {
            if (_disposed) return;
            _disposed = true;
            StopAutoSimulation();
            await StopAsync();
        }

        /// <summary>
        ///     The RTU server logs `CRC validation failed for frame from {Port}` when a frame fails
        ///     its checksum (src/…/ModbusRtuServer.cs). The engine cannot see those rejected frames
        ///     through the public events, so it owns a tiny logger that turns that one warning into
        ///     the `Connection Status Counters` Invalid CRCs increment.
        /// </summary>
        private sealed class CrcCountingLogger(ModSimEngine engine, string portName) : ILogger<ModbusRtuServer>
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (logLevel != LogLevel.Warning) return;
                string message = formatter(state, exception);
                if (message.Contains("CRC validation failed", StringComparison.Ordinal))
                {
                    engine.RecordInvalidCrc(portName);
                }
            }
        }
    }
}
