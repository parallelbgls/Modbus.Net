using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ModCommon.Models;
using ModCommon.Services;
using ModCommon.ViewModels;
using Transport;
using Transport.Modbus;

namespace ModScanSharp.ViewModels
{
    /// <summary>
    ///     One row of the polled-data grid.
    /// </summary>
    public partial class DataPointViewModel : ObservableObject
    {
        /// <summary>Zero-based protocol address behind this cell (dialog Address: field).</summary>
        public int ProtocolAddress { get; init; }

        [ObservableProperty]
        private string _address = string.Empty;

        /// <summary>Raw (unpadded) display value — feeds the Write Register dialog's Value: field.</summary>
        [ObservableProperty]
        private string _value = string.Empty;

        /// <summary>A5: classic single-line cell text — "40001: &lt;00000&gt;".</summary>
        [ObservableProperty]
        private string _text = string.Empty;
    }

    /// <summary>
    ///     ViewModel for the ModScan (master) window, replicating the classic
    ///     ModScan32 child-document: poll definition panel, data grid, and counters.
    /// </summary>
    public partial class ModScanViewModel : ObservableObject
    {
        private readonly ModScanEngine _engine;

        public ModScanViewModel()
        {
            _engine = new ModScanEngine();
            _engine.PollCompleted += OnPollCompleted;
            _engine.FrameLogged += OnFrameLogged;
            BuildGrid();
        }

        /// <summary>
        ///     Test/embedding seam: lets a caller supply the transport/codec pair (fake or
        ///     loopback) instead of the engine's real TCP/RTU factory.
        /// </summary>
        public ModScanViewModel(Func<ModScanConnectionConfig, (ITransport transport, IProtocolCodec codec)> transportFactory)
        {
            _engine = new ModScanEngine(transportFactory: transportFactory);
            _engine.PollCompleted += OnPollCompleted;
            _engine.FrameLogged += OnFrameLogged;
            BuildGrid();
        }

        /// <summary>
        ///     Child-document name shown in the MDI title bar and the Window menu
        ///     ("ModSca1", "ModSca2", …). The shell assigns it when the document is created.
        /// </summary>
        [ObservableProperty]
        private string _documentName = ClassicText.ModScanChildTitle;

        /// <summary>
        ///     On-disk document file this child window was opened from / saved to. Owned by
        ///     the document (not the window) because Auto-Start ▸ Save Config has to persist
        ///     every open document, including ones that have no file yet.
        /// </summary>
        [ObservableProperty]
        private string? _filePath;

        // ── MDI child-window geometry (the shell lays the documents out) ──
        /// <summary>Canvas position of the child window inside the MDI host.</summary>
        [ObservableProperty]
        private double _windowLeft;

        [ObservableProperty]
        private double _windowTop;

        [ObservableProperty]
        private double _windowWidth = 700;

        [ObservableProperty]
        private double _windowHeight = 460;

        /// <summary>True for the document the shell treats as active (title bar highlight).</summary>
        [ObservableProperty]
        private bool _isActiveDocument;

        // ── Poll definition (Mirrors ModScan1 panel fields) ──────────────
        [ObservableProperty]
        private string _addressText = "0001";

        [ObservableProperty]
        private string _lengthText = "100";

        [ObservableProperty]
        private string _deviceIdText = "1";

        [ObservableProperty]
        private int _selectedPointTypeIndex = 2; // 03: HOLDING REGISTER default

        public ObservableCollection<string> PointTypes { get; } =
        [
            PointType.CoilStatus.ToDisplayLabel(),
            PointType.InputStatus.ToDisplayLabel(),
            PointType.HoldingRegister.ToDisplayLabel(),
            PointType.InputRegister.ToDisplayLabel(),
        ];

        // ── Display options ─────────────────────────────────────────────
        public ObservableCollection<DisplayFormat> DisplayFormats { get; } =
        [
            DisplayFormat.Decimal,
            DisplayFormat.Hex,
            DisplayFormat.Float,
            DisplayFormat.Binary,
        ];

        [ObservableProperty]
        private DisplayFormat _displayFormat = DisplayFormat.Decimal;

        /// <summary>
        ///     Round 3 (A5 fidelity): the classic ModScan Address field is entered
        ///     one-based — ModScan.h/i show "Address: 0001" with the data area
        ///     starting at 40001. Zero-based entry made 0001 poll protocol address
        ///     1 and display 40002. ModSim's config row already parses one-based.
        /// </summary>
        [ObservableProperty]
        private AddressBase _addressBase = AddressBase.OneBased;

        // ── Setup ▸ Display Options state (A2/A3) ───────────────────────
        /// <summary>Show Data — checked by default; hides the data area when off.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowDataGrid))]
        private bool _showData = true;

        /// <summary>
        ///     Show Traffic — replaces the data points with the raw frame stream
        ///     (help: "the serial data stream is displayed in place of the data
        ///     points"), while polling keeps running.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowDataGrid))]
        private bool _showTraffic;

        /// <summary>The point grid shows only when Show Data is on and Show Traffic is off.</summary>
        public bool ShowDataGrid => ShowData && !ShowTraffic;

        /// <summary>Captured frames for the Show Traffic view (TX/RX, newest last, capped).</summary>
        public ObservableCollection<string> TrafficLines { get; } = [];

        private const int MaxTrafficLines = 500;

        /// <summary>
        ///     Hex Addresses — render the address column in hexadecimal (Setup ▸ Display
        ///     Options). The reference help only says "displays the addresses of data
        ///     points in hexadecimal notation"; the exact form is registered as an open
        ///     item in docs/modscansim-parity.md §A (A10).
        /// </summary>
        [ObservableProperty]
        private bool _hexAddresses;

        /// <summary>
        ///     Text Capture — Setup ▸ Text Capture 的捕获状态（true = 正在追写捕获文件）。
        ///     `Capture Off`（或 <see cref="StopTextCapture" />）把它置回 false。
        /// </summary>
        [ObservableProperty]
        private bool _textCapture;

        private readonly object _textCaptureGate = new();
        private TextCaptureSink? _textCaptureSink;

        /// <summary>
        ///     开始 Text Capture：创建/追加 <paramref name="path" />（UTF-8 无 BOM，无回卷），
        ///     之后每次查询完成追写一行（见 <see cref="TextCaptureSink" />）。
        /// </summary>
        public bool StartTextCapture(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;

            TextCaptureSink sink;
            try
            {
                sink = new TextCaptureSink(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = ex.Message;
                return false;
            }

            lock (_textCaptureGate)
            {
                _textCaptureSink = sink;
            }

            TextCapture = true;
            return true;
        }

        /// <summary>`Capture Off`：停止追写（已写内容保留）。</summary>
        public void StopTextCapture()
        {
            lock (_textCaptureGate)
            {
                _textCaptureSink = null;
            }

            TextCapture = false;
        }

        private void AppendTextCapture(PollResultEventArgs e)
        {
            TextCaptureSink? sink;
            lock (_textCaptureGate)
            {
                sink = _textCaptureSink;
            }

            if (sink is null) return;

            try
            {
                sink.Append(TextCaptureSink.FormatPollLine(e, DisplayFormat, ByteOrder));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                LastError = ex.Message;
            }
        }

        /// <summary>Byte order for multi-word formats (Integer/Long Integer/Floating Point/Double Float cascades).</summary>
        [ObservableProperty]
        private ByteOrder _byteOrder = ByteOrder.BigEndian;

        [ObservableProperty]
        private string _pollIntervalText = "1000";

        // ── Connection / counters ───────────────────────────────────────
        [ObservableProperty]
        private bool _isConnected;

        [ObservableProperty]
        private bool _isPolling;

        [ObservableProperty]
        private long _pollCount;

        [ObservableProperty]
        private long _validResponses;

        [ObservableProperty]
        private long _txCount;

        [ObservableProperty]
        private long _rxCount;

        [ObservableProperty]
        private string _statusText = ClassicText.ModScanStatusBarDisconnected;

        [ObservableProperty]
        private string _lastError = string.Empty;

        /// <summary>
        ///     数据区顶部的红色横幅文本：失败的那一轮把错误摆上来（`Slave Response Timeout` 判超时时
        ///     就是参考件的逐字红字 <c>** MODBUS Message TIME-OUT **</c>），成功的一轮清空。
        ///     取证：T2500 / T4000 组出现该横幅，T2500-TO5000（阈值抬到 5000）消失。
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasPollError))]
        private string _pollErrorText = string.Empty;

        /// <summary>是否有横幅要显示（空串 = 无横幅）。</summary>
        public bool HasPollError => PollErrorText.Length > 0;

        /// <summary>
        ///     A9: the session is "dirty" once anything happened that the original
        ///     MDI document would have counted as unsaved state — a connection was
        ///     made, a write was committed, or a poll-definition field was edited.
        ///     Closing the window while dirty raises the classic
        ///     "Save changes to ModSca1?" confirmation.
        /// </summary>
        [ObservableProperty]
        private bool _sessionDirty;

        public void MarkSessionDirty() => SessionDirty = true;

        public ObservableCollection<DataPointViewModel> Points { get; } = [];

        /// <summary>
        ///     Row 2 of the original toolbar is the display-format selector: eight
        ///     toggles (Binary / Decimal / Integer / Hex / Float(MSRF) /
        ///     Float(LSRF) / Double(MSRF) / Double(LSRF)). It is NOT a point-type
        ///     selector — see docs/modscansim-parity.md §2.
        /// </summary>
        public ObservableCollection<string> ToolbarFormats { get; } =
            new(MenuConstants.ToolbarFormatLabels);

        /// <summary>
        ///     Toolbar row 2 clicked: switch the display format (and register
        ///     order for the multi-register formats) to the clicked toggle.
        /// </summary>
        [RelayCommand]
        private void SelectToolbarFormat(string? label)
        {
            switch (label)
            {
                case "Binary": DisplayFormat = DisplayFormat.Binary; break;
                case "Decimal": DisplayFormat = DisplayFormat.Decimal; break;
                case "Integer": DisplayFormat = DisplayFormat.Integer; break;
                case "Hex": DisplayFormat = DisplayFormat.Hex; break;
                case "Float(MSRF)": DisplayFormat = DisplayFormat.Float; ByteOrder = ByteOrder.BigEndian; break;
                case "Float(LSRF)": DisplayFormat = DisplayFormat.Float; ByteOrder = ByteOrder.LittleEndian; break;
                case "Double(MSRF)": DisplayFormat = DisplayFormat.DoubleFloat; ByteOrder = ByteOrder.BigEndian; break;
                case "Double(LSRF)": DisplayFormat = DisplayFormat.DoubleFloat; ByteOrder = ByteOrder.LittleEndian; break;
            }
        }

        // ── View menu toggles (Toolbar / Status Bar / Display Bar) ──────
        /// <summary>View ▸ Toolbar — show/hide the command toolbar row.</summary>
        [ObservableProperty]
        private bool _showToolbar = true;

        /// <summary>View ▸ Status Bar — show/hide the bottom status bar.</summary>
        [ObservableProperty]
        private bool _showStatusBar = true;

        /// <summary>View ▸ Display Bar — show/hide the format toolbar row.</summary>
        [ObservableProperty]
        private bool _showDisplayBar = true;

        // ── View ▸ Config appearance (Colors ×3 + Font) ──────────────────
        /// <summary>Data area background color (#RRGGBB). Default = classic gray.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(BackgroundBrush))]
        private string _backgroundColor = DisplayAppearance.DefaultBackgroundColor;

        /// <summary>Data cell text color (#RRGGBB).</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ForegroundBrush))]
        private string _foregroundColor = DisplayAppearance.DefaultForegroundColor;

        /// <summary>Status text color (#RRGGBB).</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(StatusBrush))]
        private string _statusColor = DisplayAppearance.DefaultStatusColor;

        /// <summary>Data area font family name.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(DataFontFamily))]
        private string _fontFamilyName = DisplayAppearance.DefaultFontFamily;

        /// <summary>Data area font size.</summary>
        [ObservableProperty]
        private double _fontSize = DisplayAppearance.DefaultFontSize;

        public FontFamily DataFontFamily => new(FontFamilyName);

        public IBrush BackgroundBrush => new SolidColorBrush(ParseColor(BackgroundColor, Colors.Gray));

        public IBrush ForegroundBrush => new SolidColorBrush(ParseColor(ForegroundColor, Colors.Black));

        public IBrush StatusBrush => new SolidColorBrush(ParseColor(StatusColor, Colors.Black));

        /// <summary>Apply the shell's window-level appearance to this document.</summary>
        public void ApplyAppearance(DisplayAppearance appearance)
        {
            ArgumentNullException.ThrowIfNull(appearance);
            DisplayAppearance normalized = appearance.Normalized();
            BackgroundColor = normalized.BackgroundColor;
            ForegroundColor = normalized.ForegroundColor;
            StatusColor = normalized.StatusColor;
            FontFamilyName = normalized.FontFamily;
            FontSize = normalized.FontSize;
        }

        /// <summary>Snapshot this document's current appearance (tests / embedding).</summary>
        public DisplayAppearance CaptureAppearance() => new()
        {
            BackgroundColor = BackgroundColor,
            ForegroundColor = ForegroundColor,
            StatusColor = StatusColor,
            FontFamily = FontFamilyName,
            FontSize = FontSize,
        };

        private static Color ParseColor(string? hex, Color fallback) =>
            Color.TryParse(hex, out Color color) ? color : fallback;

        // ── File ▸ Print / Print Preview（P6a）──────────────────────────
        /// <summary>
        ///     Build the print content of the current document: definition row, counters and
        ///     every data cell as currently rendered.
        /// </summary>
        public ModScanPrintModel BuildPrintModel() => new()
        {
            Title = ClassicText.ModScanTitle + " - " + DocumentName,
            DeviceId = DeviceIdText,
            Address = AddressText,
            Length = LengthText,
            PointType = SelectedPointTypeIndex >= 0 && SelectedPointTypeIndex < PointTypes.Count
                ? PointTypes[SelectedPointTypeIndex]
                : string.Empty,
            PollCount = PollCount,
            ValidResponses = ValidResponses,
            TxCount = TxCount,
            RxCount = RxCount,
            StatusText = StatusText,
            Cells = Points.Select(point => point.Text).ToArray(),
        };

        /// <summary>Single print renderer shared by Print and Print Preview.</summary>
        public string RenderPrintSnapshot() => PrintDocumentRenderer.Render(BuildPrintModel());

        /// <summary>File ▸ Print...: render and write the snapshot to <paramref name="sink" />.</summary>
        public void Print(IPrintSink sink)
        {
            ArgumentNullException.ThrowIfNull(sink);
            sink.Write(RenderPrintSnapshot());
        }

        /// <summary>File ▸ Print Preview: same rendering path as <see cref="Print" />.</summary>
        public void PrintPreview(IPrintSink sink) => Print(sink);

        public ModScanEngine Engine => _engine;

        // ── Connection dialog fields ────────────────────────────────────
        [ObservableProperty]
        private bool _useTcp = true;

        [ObservableProperty]
        private string _host = "127.0.0.1";

        [ObservableProperty]
        private string _portText = "502";

        [ObservableProperty]
        private string _comPort = "COM1";

        [ObservableProperty]
        private string _baudRate = "9600";

        [ObservableProperty]
        private string _parity = "NONE";

        // ── Hardware Flow Control subgroup (C: Connection Details, serial branch) ──
        /// <summary>
        ///     Index into <see cref="ConnectUsingOptions"/>: 0 = Remote modbusTCP Server,
        ///     1 = Remote TELNET Server, 2..33 = Direct Connection to COM1..COM32
        ///     (docs/modscansim-parity.md §4.1 — the classic dialog offers 34 entries).
        /// </summary>
        [ObservableProperty]
        private int _selectedConnectUsing;

        [ObservableProperty]
        private bool _waitForDsr;

        [ObservableProperty]
        private bool _waitForCts;

        [ObservableProperty]
        private string _dtrControl = "Disable";

        [ObservableProperty]
        private string _rtsControl = "Disable";

        [ObservableProperty]
        private string _rtsBeforeDelayText = "0";

        [ObservableProperty]
        private string _rtsAfterDelayText = "0";

        [ObservableProperty]
        private string _wordLength = "8";

        [ObservableProperty]
        private string _stopBitsValue = "1";

        /// <summary>
        ///     `Connection Details ▸ Protocol Selections...` 的五项（parity §4.6b）。
        ///     二级对话框读写的就是这个对象；持久化与 Auto-Start 都带它。
        /// </summary>
        public ProtocolSelections Protocol { get; private set; } = new();

        /// <summary>
        ///     Replace the protocol selections with a value-copy of <paramref name="selections" />
        ///     (never shares the instance, same rule as the connection settings).
        /// </summary>
        public void ApplyProtocolSelections(ProtocolSelections selections)
        {
            ArgumentNullException.ThrowIfNull(selections);

            Protocol = selections.Clone();
            OnPropertyChanged(nameof(Protocol));
            MarkSessionDirty();

            // 轮询间隙在每轮完成后读取（画进 PollDefinition），改完要重启循环才生效；
            // 传输模式/超时在下一次 Connect 生效。
            RestartPollingIfRunning();
        }

        /// <summary>The 34-entry "Connect Using:" cascade, verbatim.</summary>
        public ObservableCollection<string> ConnectUsingOptions { get; } =
            new(MenuConstants.ConnectUsingCascade());

        public ObservableCollection<string> BaudRates { get; } =
            new(MenuConstants.BaudRates);

        public ObservableCollection<string> Parities { get; } =
            new(MenuConstants.Parities);

        public ObservableCollection<string> WordLengthOptions { get; } =
            new(MenuConstants.WordLengths);

        public ObservableCollection<string> StopBitOptions { get; } =
            new(MenuConstants.StopBitOptions);

        public ObservableCollection<string> DtrControlOptions { get; } =
            new(MenuConstants.DtrControlOptions);

        public ObservableCollection<string> RtsControlOptions { get; } =
            new(MenuConstants.RtsControlOptions);

        /// <summary>TELNET branch: still a network connection, so the IP/Port fields stay live.</summary>
        public bool IsTelnet => SelectedConnectUsing == 1;

        /// <summary>Serial branch: Configuration + Hardware Flow Control groups are enabled.</summary>
        public bool IsSerialConnection => SelectedConnectUsing >= 2;

        partial void OnSelectedConnectUsingChanged(int value)
        {
            // TCP and TELNET are both network transports; only the Direct-Connection entries are serial.
            UseTcp = value <= 1;
            if (value >= 2)
            {
                ComPort = $"COM{value - 1}";
            }

            OnPropertyChanged(nameof(IsTelnet));
            OnPropertyChanged(nameof(IsSerialConnection));
        }

        /// <summary>
        ///     Keeps the older <see cref="UseTcp"/> switch (used by QuickConnect and by callers that
        ///     only express "network vs serial") consistent with the cascade selection.
        /// </summary>
        partial void OnUseTcpChanged(bool value)
        {
            if (value)
            {
                if (SelectedConnectUsing != 0) SelectedConnectUsing = 0;
            }
            else if (SelectedConnectUsing < 2)
            {
                SelectedConnectUsing = 2;
            }
        }

        private PointType SelectedPointType => SelectedPointTypeIndex switch
        {
            0 => PointType.CoilStatus,
            1 => PointType.InputStatus,
            3 => PointType.InputRegister,
            _ => PointType.HoldingRegister,
        };

        [RelayCommand]
        private async Task ConnectAsync()
        {
            ModScanConnectionConfig config = new ModScanConnectionConfig
            {
                UseTcp = UseTcp,
                Host = Host,
                Port = int.TryParse(PortText, out int p) ? p : 502,
                ComPort = ComPort,
                BaudRate = ConnectionSettingsMapper.ParseBaudRate(BaudRate),
                DataBits = ConnectionSettingsMapper.ParseDataBits(WordLength),
                StopBits = ConnectionSettingsMapper.ParseStopBits(StopBitsValue),
                Parity = Parity,
                DtrControl = DtrControl,
                RtsControl = RtsControl,
                RtsDelayBeforeMs = ConnectionSettingsMapper.ParseDelayMs(RtsBeforeDelayText),
                RtsDelayAfterMs = ConnectionSettingsMapper.ParseDelayMs(RtsAfterDelayText),
                WaitForDsr = WaitForDsr,
                WaitForCts = WaitForCts,
                // Protocol Selections（二级对话框）
                TransferMode = Protocol.Mode,
                ResponseTimeoutMs = Protocol.ResponseTimeoutMs,
                DelayBetweenPollsMs = Protocol.DelayBetweenPollsMs,
                ForceMultipleWrite = Protocol.ForceMultipleWrite,
            };

            try
            {
                await _engine.ConnectAsync(config);
                IsConnected = true;
                LastError = string.Empty;
                StatusText = ClassicText.ModScanStatusBarConnected(UseTcp ? Host : ComPort);
                MarkSessionDirty();
                StartPoll(); // classic behaviour (A8): polling begins right after connecting
            }
            catch (Exception ex)
            {
                IsConnected = false;
                LastError = ex.Message;
                StatusText = ClassicText.ModScanStatusBarDisconnected;
            }
        }

        /// <summary>
        ///     A8: QuickConnect — skip the Connection Details dialog and connect
        ///     straight to the current TCP host/port, then start polling.
        /// </summary>
        [RelayCommand]
        private async Task QuickConnectAsync()
        {
            if (IsConnected) return;
            UseTcp = true;
            await ConnectAsync();
        }

        /// <summary>
        ///     Snapshot every Connection Details field so it can be persisted (settings file /
        ///     Auto-Start config) or handed to another document.
        /// </summary>
        public ConnectionSettings CaptureConnection() => new()
        {
            ConnectUsingIndex = SelectedConnectUsing,
            Host = Host,
            PortText = PortText,
            ComPort = ComPort,
            BaudRate = BaudRate,
            WordLength = WordLength,
            Parity = Parity,
            StopBits = StopBitsValue,
            WaitForDsr = WaitForDsr,
            WaitForCts = WaitForCts,
            DtrControl = DtrControl,
            RtsControl = RtsControl,
            RtsBeforeDelayText = RtsBeforeDelayText,
            RtsAfterDelayText = RtsAfterDelayText,
            Protocol = Protocol.Clone(),
        };

        /// <summary>
        ///     Restore a persisted Connection Details state (settings file / Restore Now).
        ///     The cascade index goes first: it owns the COM port in the serial branch.
        /// </summary>
        public void ApplyConnection(ConnectionSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);

            SelectedConnectUsing = Math.Clamp(settings.ConnectUsingIndex, 0, ConnectUsingOptions.Count - 1);
            Host = settings.Host;
            PortText = settings.PortText;
            // The cascade index owns the COM port on the serial branch; the stored ComPort is
            // only authoritative for the two network entries (kept for readability).
            ComPort = settings.IsSerial ? settings.ComPortFromCascade : settings.ComPort;
            BaudRate = settings.BaudRate;
            WordLength = settings.WordLength;
            Parity = settings.Parity;
            StopBitsValue = settings.StopBits;
            WaitForDsr = settings.WaitForDsr;
            WaitForCts = settings.WaitForCts;
            DtrControl = settings.DtrControl;
            RtsControl = settings.RtsControl;
            RtsBeforeDelayText = settings.RtsBeforeDelayText;
            RtsAfterDelayText = settings.RtsAfterDelayText;
            // 旧 settings.json / Auto-Start 配置里没有 protocol 段 → 参考件默认值。
            Protocol = (settings.Protocol ?? new ProtocolSelections()).Clone();
            OnPropertyChanged(nameof(Protocol));
        }

        [RelayCommand]
        private async Task DisconnectAsync()
        {
            StopPoll();
            await _engine.DisconnectAsync();
            IsConnected = false;
            StatusText = ClassicText.ModScanStatusBarDisconnected;
        }

        [RelayCommand]
        private void StartPoll()
        {
            if (!IsConnected) return;
            PollDefinition? poll = BuildPollDefinition();
            if (poll is null) return;
            _engine.StartPolling(poll);
            IsPolling = true;
        }

        [RelayCommand]
        private void StopPoll()
        {
            _engine.StopPolling();
            IsPolling = false;
        }

        [RelayCommand]
        private void ResetCounters()
        {
            _engine.ResetCounters();
            PollCount = 0;
            ValidResponses = 0;
            TxCount = 0;
            RxCount = 0;
        }

        [RelayCommand]
        private void SetDisplayFormat(string format)
        {
            if (Enum.TryParse<DisplayFormat>(format, out DisplayFormat f))
                DisplayFormat = f;
        }

        /// <summary>Byte-order cascade under the four multi-word Display Options entries.</summary>
        [RelayCommand]
        private void SetByteOrder(string order)
        {
            if (Enum.TryParse<ByteOrder>(order, out ByteOrder o))
                ByteOrder = o;
        }

        /// <summary>
        ///     Select a multi-word display format together with its register order
        ///     (cascade parameter "LongInteger:MSRF", "Float:LSRF",
        ///     "DoubleFloat:MSRF", … — the original's two sub-items).
        /// </summary>
        [RelayCommand]
        private void SetMultiWordFormat(string spec)
        {
            string[] parts = spec.Split(':');
            if (parts.Length != 2) return;
            if (Enum.TryParse<DisplayFormat>(parts[0], out DisplayFormat f))
                DisplayFormat = f;
            ByteOrder = parts[1] switch
            {
                "MSRF" => ByteOrder.BigEndian,
                "LSRF" => ByteOrder.LittleEndian,
                _ => ByteOrder,
            };
        }

        [RelayCommand]
        private void SetAddressBase(string basis)
        {
            if (Enum.TryParse<AddressBase>(basis, out AddressBase b))
                AddressBase = b;
        }

        /// <summary>Build the classic Write Register dialog state for a clicked cell.</summary>
        public WriteRegisterDialogViewModel CreateWriteDialog(DataPointViewModel point) =>
            new(
                node: byte.TryParse(DeviceIdText, out byte id) ? id : 1,
                address: point.ProtocolAddress,
                initialValue: point.Value,
                pointType: SelectedPointType,
                format: DisplayFormat,
                masterWrite: true);

        /// <summary>
        ///     Commit a confirmed Write Register dialog through the engine write
        ///     path — FC05 for coil areas, FC06 for holding registers.
        /// </summary>
        public async Task<bool> ApplyWriteDialogAsync(WriteRegisterDialogViewModel dialog)
        {
            if (!IsConnected) return false;
            if (!dialog.TryBuildRequest(out WriteRegisterRequest request)) return false;

            try
            {
                if (request.IsCoil)
                    await _engine.WriteSingleCoilAsync((byte)request.Node, request.Address, request.Value != 0);
                else
                    await _engine.WriteSingleRegisterAsync((byte)request.Node, request.Address, request.Value);
                LastError = string.Empty;
                MarkSessionDirty();
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        // ── Setup ▸ Extended 四条命令（Force Coils / Preset Regs / Mask Write / User Msg）──

        /// <summary>一级对话框的默认 slave 地址 —— 定义行的 Device Id（解析失败退回 1）。</summary>
        public int DefaultNode => byte.TryParse(DeviceIdText, out byte id) ? id : 1;

        /// <summary>一级对话框的默认起始点地址 —— 定义行的 Address（按地址基数/Hex Addresses 解析，失败退回 0）。</summary>
        public int DefaultAddress =>
            AddressConverter.TryParse(AddressText, AddressBase, HexAddresses, out int address) ? address : 0;

        /// <summary>Force Coils（FC15）：写多个线圈。失败时 <see cref="LastError" /> 带原因。</summary>
        public async Task<bool> ApplyForceCoilsAsync(ForceCoilsRequest request, bool[] values)
        {
            if (!IsConnected) { LastError = "Not connected"; return false; }
            try
            {
                await _engine.WriteMultipleCoilsAsync((byte)request.Node, request.Address, values);
                LastError = string.Empty;
                MarkSessionDirty();
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        /// <summary>Preset Regs（FC16）：写多个保持寄存器。</summary>
        public async Task<bool> ApplyPresetRegsAsync(PresetRegsRequest request, ushort[] values)
        {
            if (!IsConnected) { LastError = "Not connected"; return false; }
            try
            {
                await _engine.WriteMultipleRegistersAsync((byte)request.Node, request.Address, values);
                LastError = string.Empty;
                MarkSessionDirty();
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        /// <summary>Mask Write（FC22）：AND/OR 掩码写一个保持寄存器。</summary>
        public async Task<bool> ApplyMaskWriteAsync(MaskWriteRequest request)
        {
            if (!IsConnected) { LastError = "Not connected"; return false; }
            try
            {
                await _engine.MaskWriteRegisterAsync((byte)request.Node, request.Address, request.AndMask, request.OrMask);
                LastError = string.Empty;
                MarkSessionDirty();
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                return false;
            }
        }

        /// <summary>
        ///     Run Script：为一份已解析脚本创建执行引擎（parity §5）。帧成帧/剥壳复用当前连接的
        ///     codec（<see cref="ModScanEngine.RawFrameCodec" />），收发走
        ///     <see cref="ExchangeScriptFrameAsync" />。未连接时抛 <see cref="InvalidOperationException" />。
        /// </summary>
        public ScriptRunner CreateScriptRunner(
            IReadOnlyList<ScriptCase> cases,
            Action<string>? logWriter = null,
            Func<DateTimeOffset>? clock = null)
        {
            IModbusRawFrameCodec? codec = _engine.RawFrameCodec;
            if (!IsConnected || codec is null)
                throw new InvalidOperationException("Not connected");

            return new ScriptRunner(cases, codec, ExchangeScriptFrameAsync, clock, logWriter);
        }

        /// <summary>Run Script 的原始帧交换（经 <see cref="ModScanEngine.ExchangeScriptFrameAsync" />）。</summary>
        public Task<byte[]?> ExchangeScriptFrameAsync(byte[] frame, CancellationToken ct = default)
        {
            if (!IsConnected)
                throw new InvalidOperationException("Not connected");
            return _engine.ExchangeScriptFrameAsync(frame, ct);
        }

        /// <summary>
        ///     User Msg：发自定义命令串、收满整个连接超时时间，返回对话框要显示的应答文本。
        ///     🔴 **不计入消息计数器** —— 这里刻意不碰 <see cref="TxCount" /> / <see cref="RxCount" /> /
        ///     <see cref="PollCount" /> / <see cref="ValidResponses" />，引擎侧同样不动（parity §4.5）。
        /// </summary>
        public async Task<UserMsgResult> SendUserMessageAsync(string commandText, CancellationToken ct = default)
        {
            if (!IsConnected) return new UserMsgResult(false, string.Empty, "Not connected");
            if (!UserMsgController.TryParseCommand(commandText, out byte[] command))
                return new UserMsgResult(false, string.Empty, "Invalid command");

            try
            {
                byte[] response = await _engine.SendUserMessageAsync(command, ct);
                return new UserMsgResult(true, UserMsgController.FormatResponse(response), null);
            }
            catch (Exception ex)
            {
                return new UserMsgResult(false, string.Empty, ex.Message);
            }
        }

        // ── Document persistence (File ▸ Save / Save As / Open) ─────────

        /// <summary>Snapshot the document for <see cref="DocumentFile"/>.</summary>
        public ScanDocumentState ToDocumentState() => new()
        {
            Name = DocumentName,
            DeviceId = int.TryParse(DeviceIdText, out int id) ? id : 1,
            Address = int.TryParse(AddressText, out int a) ? a : 1,
            Length = int.TryParse(LengthText, out int l) ? l : 100,
            PointType = SelectedPointType,
            DisplayFormat = DisplayFormat,
            ByteOrder = ByteOrder,
            ShowData = ShowData,
            ShowTraffic = ShowTraffic,
            HexAddresses = HexAddresses,
            ScanRateMs = int.TryParse(PollIntervalText, out int ms) ? ms : 1000,
            Protocol = Protocol.Clone(),
        };

        /// <summary>Restore a document snapshot (File ▸ Open). Rebuilds the grid and,
        /// when connected, restarts polling with the restored definition.</summary>
        public void ApplyDocumentState(ScanDocumentState state)
        {
            // Hex Addresses must be restored first: the Address text is read as
            // hexadecimal when it is on (docs/modscansim-parity.md §7.1), so the same
            // numeric address needs a different text form in each mode.
            HexAddresses = state.HexAddresses;

            DeviceIdText = state.DeviceId.ToString(CultureInfo.InvariantCulture);
            AddressText = HexAddresses
                ? state.Address.ToString("X4", CultureInfo.InvariantCulture)
                : state.Address.ToString("D4", CultureInfo.InvariantCulture); // classic 4-digit entry form
            LengthText = state.Length.ToString(CultureInfo.InvariantCulture);
            SelectedPointTypeIndex = state.PointType switch
            {
                PointType.CoilStatus => 0,
                PointType.InputStatus => 1,
                PointType.InputRegister => 3,
                _ => 2,
            };
            DisplayFormat = state.DisplayFormat;
            ByteOrder = state.ByteOrder;
            ShowData = state.ShowData;
            ShowTraffic = state.ShowTraffic;
            PollIntervalText = state.ScanRateMs.ToString(CultureInfo.InvariantCulture);
            // 旧版 .modscan 没有 protocol 段（或显式 null）→ 参考件默认值。
            Protocol = (state.Protocol ?? new ProtocolSelections()).Clone();
            OnPropertyChanged(nameof(Protocol));

            BuildGrid();

            if (IsConnected)
            {
                StopPoll();
                StartPoll();
            }
        }

        /// <summary>
        ///     Build the poll definition handed to the engine. Public because the scroll/refresh
        ///     seams and the headless tests both need to see exactly what will be polled
        ///     (including the `Delay Between Polls` from Protocol Selections).
        /// </summary>
        /// <remarks>
        ///     `Delay Between Polls` 在这里**按路径折进** <see cref="PollDefinition.IntervalMs" />
        ///     （真机时序取证）：
        ///     <list type="bullet">
        ///         <item>串口 RTU：周期 = <b>max(Scan Rate, Delay)</b> —— 六组实测
        ///         S0=1000.0、S500=1000.0、S1000=1008.8、S2000=2006.3、
        ///         scan500+delay2000=2011.4、scan2000+delay500=2000.0 ms；既不是相加，也不是被忽略。</item>
        ///         <item>Remote modbusTCP Server：delay 完全不影响周期（七组实测恒等于
        ///         Scan Rate：scan1000 配 0/500/2000 → 1000.1/999.6/1000.1 ms）。</item>
        ///     </list>
        ///     delay ≤ 0 时两条路径都退回 Scan Rate。字段本身仍原样带在
        ///     <see cref="PollDefinition.DelayBetweenPollsMs" />（存档值），引擎不再据它延时。
        /// </remarks>
        public PollDefinition? BuildPollDefinition()
        {
            if (!AddressConverter.TryParse(AddressText, AddressBase, HexAddresses, out int start))
            {
                LastError = "Invalid address";
                return null;
            }
            if (!int.TryParse(LengthText, out int length) || length <= 0)
            {
                LastError = "Invalid length";
                return null;
            }

            int scanRateMs = int.TryParse(PollIntervalText, out int ms) ? ms : 1000;
            int delayMs = Protocol.DelayBetweenPollsMs;

            // 见上面的 remarks：串口取大（delay 是周期下限），TCP 忽略 delay。
            int intervalMs = UseTcp ? scanRateMs : Math.Max(scanRateMs, delayMs);

            return new PollDefinition
            {
                StartAddress = start,
                Length = length,
                DeviceId = byte.TryParse(DeviceIdText, out byte id) ? id : (byte)1,
                PointType = SelectedPointType,
                IntervalMs = intervalMs,
                DelayBetweenPollsMs = delayMs,
            };
        }

        private void BuildGrid()
        {
            if (!AddressConverter.TryParse(AddressText, AddressBase, HexAddresses, out int start)) start = 0;
            if (!int.TryParse(LengthText, out int length) || length <= 0) length = 100;

            Points.Clear();
            for (int i = 0; i < length; i++)
            {
                int protocolAddress = start + i;
                string address = FormatAddress(protocolAddress, SelectedPointType);
                Points.Add(new DataPointViewModel
                {
                    ProtocolAddress = protocolAddress,
                    Address = address,
                    Value = "0",
                    Text = ValueFormatter.FormatClassicCell(address, 0),
                });
            }
        }

        /// <summary>
        ///     Address column text for a protocol address — classic 4-zone notation
        ///     (00001/10001/30001/40001) or, with Hex Addresses on, the one-based value in
        ///     4-digit uppercase hex with the reference's trailing "H" (measured "0600H:",
        ///     no "0x" prefix — docs/modscansim-parity.md §7.1).
        /// </summary>
        private string FormatAddress(int protocolAddress, PointType type) =>
            HexAddresses
                ? (protocolAddress + 1).ToString("X4", CultureInfo.InvariantCulture) + "H"
                : ValueFormatter.FormatClassicAddress(protocolAddress, type);

        private void OnFrameLogged(object? sender, TrafficEventArgs e)
        {
            string prefix = e.IsTransmit ? "TX: " : "RX: ";
            // Help: "Data will be displayed in either decimal or hex, depending on the
            // preference settings in effect for viewing the modbus data points."
            string body = DisplayFormat switch
            {
                DisplayFormat.Decimal or DisplayFormat.Integer => string.Join(' ', e.Frame.Select(b => b.ToString(CultureInfo.InvariantCulture))),
                DisplayFormat.Binary => string.Join(' ', e.Frame.Select(b => Convert.ToString(b, 2).PadLeft(8, '0'))),
                _ => string.Join(' ', e.Frame.Select(b => b.ToString("X2", CultureInfo.InvariantCulture))),
            };

            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                TrafficLines.Add(prefix + body);
                while (TrafficLines.Count > MaxTrafficLines)
                    TrafficLines.RemoveAt(0);
            });
        }

        private void OnPollCompleted(object? sender, PollResultEventArgs e)
        {
            // Text Capture 在引擎线程上同步追写（不依赖 UI 调度器排队，结束即落盘）。
            AppendTextCapture(e);

            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                PollCount = _engine.PollCount;
                ValidResponses = _engine.ValidResponses;
                TxCount = _engine.TxCount;
                RxCount = _engine.RxCount;

                if (!e.IsSuccess || e.Data is null)
                {
                    // 失败的一轮：把错误文案摆到数据区顶部（超时那轮 = 红字 TIME-OUT 横幅）。
                    PollErrorText = e.Error ?? string.Empty;
                    LastError = PollErrorText;
                    return;
                }

                // 成功的一轮把横幅清掉。
                if (PollErrorText.Length > 0) PollErrorText = string.Empty;
                RenderData(e);
            });
        }

        private void RenderData(PollResultEventArgs e)
        {
            PollDefinition poll = e.Poll;
            byte[] data = e.Data!;

            if (poll.PointType.IsBitArea())
            {
                for (int i = 0; i < poll.Length && i < Points.Count; i++)
                {
                    int byteIndex = i / 8;
                    int bitIndex = i % 8;
                    bool on = byteIndex < data.Length && (data[byteIndex] & (1 << bitIndex)) != 0;
                    Points[i].Value = ValueFormatter.FormatBit(on);
                    Points[i].Text = ValueFormatter.FormatClassicBitCell(Points[i].Address, on);
                }
                return;
            }

            int regCount = Math.Min(data.Length / 2, poll.Length);
            ushort[] registers = new ushort[regCount];
            for (int i = 0; i < regCount; i++)
                registers[i] = ReadReg(data, i);

            // Multi-register formats (Long Integer / Float / Double Float) put the value
            // in the first cell of their span and blank the continuation cells.
            string[] rendered = ValueFormatter.FormatRegisterRun(registers, DisplayFormat, ByteOrder);

            for (int i = 0; i < regCount && i < Points.Count; i++)
            {
                string text = rendered[i];
                Points[i].Value = text;
                Points[i].Text = DisplayFormat switch
                {
                    DisplayFormat.Decimal => ValueFormatter.FormatClassicCell(Points[i].Address, registers[i]),
                    // Float / Double print the bare value: the reference shows no angle
                    // brackets for these formats (§7.1).
                    DisplayFormat.Float or DisplayFormat.DoubleFloat => ValueFormatter.FormatClassicPlainCell(Points[i].Address, text),
                    _ => ValueFormatter.FormatClassicRawCell(Points[i].Address, text),
                };
            }
        }

        private static ushort ReadReg(byte[] data, int index) =>
            (ushort)((data[index * 2] << 8) | data[index * 2 + 1]);

        /// <summary>
        ///     parity §7: the reference's definition row takes effect on EN_CHANGE — the very
        ///     next poll uses the new window. Restart the loop only when the edited values still
        ///     parse; a half-typed field must not kill the poll that is already running.
        /// </summary>
        private void RestartPollingIfRunning()
        {
            if (!IsPolling) return;
            if (BuildPollDefinition() is null) return;
            StopPoll();
            StartPoll();
        }

        partial void OnSelectedPointTypeIndexChanged(int value) { MarkSessionDirty(); BuildGrid(); RestartPollingIfRunning(); }
        partial void OnLengthTextChanged(string value) { MarkSessionDirty(); BuildGrid(); RestartPollingIfRunning(); }
        partial void OnAddressTextChanged(string value) { MarkSessionDirty(); BuildGrid(); RestartPollingIfRunning(); }
        partial void OnPollIntervalTextChanged(string value) => RestartPollingIfRunning();
        partial void OnDeviceIdTextChanged(string value) => RestartPollingIfRunning();
        partial void OnAddressBaseChanged(AddressBase value) { BuildGrid(); RestartPollingIfRunning(); }
        partial void OnDisplayFormatChanged(DisplayFormat value) => BuildGrid();
        partial void OnHexAddressesChanged(bool value) { BuildGrid(); RestartPollingIfRunning(); }
    }
}
