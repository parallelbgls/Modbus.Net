using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ModCommon.Models;
using ModCommon.Services;

namespace ModSimSharp.ViewModels
{
    /// <summary>
    ///     Shell ViewModel of the ModSim window after the P3 multi-document split.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         ModSim is the <b>slave</b> side, so unlike ModScan there is exactly ONE server per
    ///         window: it listens once and answers the <b>union</b> of every open document's range
    ///         (measured on the reference — two documents, both blocks readable, the hole between
    ///         them answers exception 02; docs/modscansim-parity.md §7).
    ///     </para>
    ///     <para>
    ///         The engine and its counters therefore live here; a document only owns its config row
    ///         and its visible data area. Any definition change republishes the union.
    ///     </para>
    /// </remarks>
    public partial class ModSimShellViewModel : ObservableObject, IAsyncDisposable
    {
        private int _nextDocumentNumber = 1;

        public ModSimShellViewModel()
        {
            Engine.CountersChanged += OnEngineCountersChanged;
            NewDocument();
        }

        /// <summary>The single slave engine every document shares.</summary>
        public ModSimEngine Engine { get; } = new();

        public ObservableCollection<ModSimViewModel> Documents { get; } = [];

        [ObservableProperty]
        private ModSimViewModel? _activeDocument;

        [ObservableProperty]
        private DocumentLayout _layout = DocumentLayout.Cascade;

        [ObservableProperty]
        private bool _showStatusBar = true;

        [ObservableProperty]
        private long _requestCount;

        [ObservableProperty]
        private long _responseCount;

        [ObservableProperty]
        private string _statusText = ClassicText.ModSimStatusStopped;

        /// <summary>Last TCP service port used by Connection ▸ Connect ▸ Modbus/TCP Svr (saved in test configs).</summary>
        [ObservableProperty]
        private int _lastTcpPort = 502;

        /// <summary>Last serial port name opened by Connection ▸ Connect ▸ Port N (saved in test configs).</summary>
        [ObservableProperty]
        private string? _lastSerialPortName;

        /// <summary>Injected file pickers so Save/Restore Test Config is headless-testable and never touches the user profile.</summary>
        public Func<string, Task<string?>>? TestConfigSaveFilePicker { get; set; }

        public Func<Task<string?>>? TestConfigOpenFilePicker { get; set; }

        /// <summary>Last Save/Restore failure text; null after a success or a cancelled picker.</summary>
        public string? LastTestConfigError { get; private set; }

        /// <summary>Whether any document is open — gates the two Test Config menu entries like the reference.</summary>
        public bool HasDocuments => Documents.Count > 0;

        // ── File ▸ Print / Print Setup

        /// <summary>
        ///     File ▸ Print... output endpoint. Tests / embedding inject a sink (e.g.
        ///     <see cref="MemoryPrintSink" />); when null the snapshot goes to the
        ///     configured file picker.
        /// </summary>
        public IPrintSink? PrintSink { get; set; }

        /// <summary>File ▸ Print... path picker when no sink is injected.</summary>
        public Func<string, Task<string?>>? PrintFilePicker { get; set; }

        /// <summary>
        ///     File ▸ Print... — render the active document's snapshot and write it through
        ///     the injected sink or the file picker.
        /// </summary>
        public async Task PrintActiveDocumentAsync()
        {
            ModSimViewModel? document = ActiveDocument;
            if (document is null) return;

            if (PrintSink is not null)
            {
                document.Print(PrintSink);
                return;
            }

            string? path = PrintFilePicker is null
                ? null
                : await PrintFilePicker(ClassicText.ModSimTitle + " - " + document.DocumentName + ".txt");

            if (string.IsNullOrWhiteSpace(path)) return;

            try
            {
                document.Print(new TextSnapshotPrintSink(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                StatusText = "Print failed: " + ex.Message;
            }
        }

        private double _hostWidth = 1200;
        private double _hostHeight = 600;

        /// <summary>Size of the MDI client area; the view pushes it so layout maths stays pure.</summary>
        public double HostWidth
        {
            get => _hostWidth;
            set
            {
                if (Math.Abs(_hostWidth - value) < 0.5) return;
                _hostWidth = value;
                RecalculateLayouts();
            }
        }

        public double HostHeight
        {
            get => _hostHeight;
            set
            {
                if (Math.Abs(_hostHeight - value) < 0.5) return;
                _hostHeight = value;
                RecalculateLayouts();
            }
        }

        /// <summary>File ▸ New — append a document named ModSim&lt;n&gt; with the lowest free n.</summary>
        [RelayCommand]
        private void NewDocument() => NewDocumentCore();

        /// <summary>Create a document on the shared engine and make it active.</summary>
        public ModSimViewModel NewDocumentCore()
        {
            int number = NextDocumentNumber();
            ModSimViewModel document = new(Engine) { DocumentName = "ModSim" + number };
            document.PropertyChanged += OnDocumentPropertyChanged;
            document.DefinitionChanged += OnDocumentDefinitionChanged;

            Documents.Add(document);
            ActiveDocument = document;
            PublishRanges();
            RecalculateLayouts();
            OnPropertyChanged(nameof(HasDocuments));
            return document;
        }

        /// <summary>Remove a document (the reference closes the child window; the server keeps running).</summary>
        public bool CloseDocument(ModSimViewModel document)
        {
            int index = Documents.IndexOf(document);
            if (index < 0) return false;

            document.PropertyChanged -= OnDocumentPropertyChanged;
            document.DefinitionChanged -= OnDocumentDefinitionChanged;
            document.DetachEngine();
            Documents.RemoveAt(index);

            if (ReferenceEquals(ActiveDocument, document))
                ActiveDocument = Documents.Count == 0 ? null : Documents[Math.Min(index, Documents.Count - 1)];

            PublishRanges();
            RecalculateLayouts();
            OnPropertyChanged(nameof(HasDocuments));
            return true;
        }

        /// <summary>Rebuild the engine's answer window from every open document (union).</summary>
        public void PublishRanges() =>
            Engine.PublishDocuments(Documents.Select(d => d.RangeForSlave()).ToList());

        /// <summary>Canvas rectangle of a child window under the current arrangement.</summary>
        public Rect BoundsOf(ModSimViewModel document)
        {
            int index = Documents.IndexOf(document);
            (double x, double y, double width, double height) = DocumentLayoutGeometry.Compute(
                Layout, index, Documents.Count, HostWidth, HostHeight);
            return new Rect(x, y, width, height);
        }

        [RelayCommand]
        private void Cascade() => Layout = DocumentLayout.Cascade;

        [RelayCommand]
        private void Tile() => Layout = DocumentLayout.Tile;

        [RelayCommand]
        private void ArrangeIcons() => Layout = DocumentLayout.ArrangeIcons;

        [RelayCommand]
        private void ActivateDocument(ModSimViewModel? document)
        {
            if (document is not null) ActiveDocument = document;
        }

        [RelayCommand]
        private void CloseActiveDocument()
        {
            if (ActiveDocument is not null) CloseDocument(ActiveDocument);
        }

        /// <summary>
        ///     Connection ▸ Connect ▸ Port 1..9: starts the RTU slave on the serial port behind the
        ///     chosen menu item. Same document-range publication as the TCP host — the slave only
        ///     answers the union of open document windows — and the engine enforces the
        ///     one-connection-at-a-time rule against the Modbus/TCP server.
        /// </summary>
        [RelayCommand]
        private async Task ConnectSerial(string? portNumber)
        {
            string? portName = ModSimViewModelMapping.ComPortFor(portNumber);
            if (portName is null) return;

            PublishRanges();
            bool started = await Engine.TryStartSerialAsync(portName);
            if (started) LastSerialPortName = portName;

            StatusText = started
                ? ClassicText.ModSimSerialListening(portName)
                : ClassicText.ModSimSerialFailed(portName);
            NotifyRunningChanged();
        }

        /// <summary>Connection ▸ Disconnect ▸ Modbus/TCP Svr.</summary>
        [RelayCommand]
        private async Task Stop() => await StopServerAsync();

        /// <summary>
        ///     Connection ▸ Disconnect ▸ Port N. The reference lists all nine ports independently of
        ///     which one is up; disconnecting a port that is not the live one must not tear down the
        ///     live connection.
        /// </summary>
        /// <remarks>
        ///     **不再写任何状态句**。参考件实测：
        ///     断开后的可见文本只有数据区里闪烁的
        ///     `* * * NOT CONNECTED! * * *`，没有 `Port COMx: not connected` 这类逐端口句子；
        ///     原先那句是复刻侧的拟稿，已删除，不做「双模式」保留。
        /// </remarks>
        [RelayCommand]
        private async Task DisconnectSerial(string? portNumber)
        {
            string? portName = ModSimViewModelMapping.ComPortFor(portNumber);
            if (portName is null) return;

            if (!string.Equals(Engine.SerialPortName, portName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            await StopServerAsync();
        }

        /// <summary>Every child document shows the same server state.</summary>
        private void NotifyRunningChanged()
        {
            OnPropertyChanged(nameof(IsRunning));
            foreach (ModSimViewModel document in Documents) document.NotifyRunningChanged();
        }

        /// <summary>Connection ▸ Connect ▸ Modbus/TCP Svr: one server for the whole window.</summary>
        public async Task<bool> StartServerAsync(int port)
        {
            try
            {
                PublishRanges();
                await Engine.StartAsync(port);
                LastTcpPort = port;
                StatusText = "ModSim32 - LISTENING on port " + port;
                NotifyRunningChanged();
                return true;
            }
            catch (Exception ex)
            {
                StatusText = "ModSim32 - START FAILED: " + ex.Message;
                return false;
            }
        }

        /// <summary>Connection ▸ Disconnect: stops the shared server.</summary>
        public async Task StopServerAsync()
        {
            await Engine.StopAsync();
            StatusText = ClassicText.ModSimStatusStopped;
            NotifyRunningChanged();
        }

        public bool IsRunning => Engine.IsRunning;

        // ── File ▸ Save Test Config / Restore Test Config ────────────────────
        // 参考件实测：
        // 菜单项 id 32781 / 32782，有文档时可用；文件内容与恢复语义未取证 ⇒ 最小实现：
        // 存全部打开文档的配置 + 上次连接参数（【推断】），恢复时替换文档并回填参数。

        /// <summary>Snapshot the current documents + connection parameters (【推断】payload).</summary>
        public ModSimTestConfig BuildTestConfig() => new()
        {
            Connection = new TestConfigConnection
            {
                TcpPort = LastTcpPort,
                SerialPortName = LastSerialPortName,
            },
            Documents = Documents.Select(document => new TestConfigDocument
            {
                Name = document.DocumentName,
                State = document.ToDocumentState(),
            }).ToList(),
        };

        /// <summary>Replace the open documents with the given configuration and restore the connection parameters.</summary>
        public void ApplyTestConfig(ModSimTestConfig config)
        {
            ArgumentNullException.ThrowIfNull(config);

            foreach (ModSimViewModel document in Documents.ToList()) CloseDocument(document);

            foreach (TestConfigDocument entry in config.Documents)
            {
                ModSimViewModel document = NewDocumentCore();
                document.ApplyDocumentState(entry.State);
                if (!string.IsNullOrWhiteSpace(entry.Name)) document.DocumentName = entry.Name;
            }

            // The window always hosts at least one document; an empty payload must not leave it bare.
            if (Documents.Count == 0) NewDocumentCore();

            if (config.Connection is not null)
            {
                LastTcpPort = config.Connection.TcpPort;
                LastSerialPortName = config.Connection.SerialPortName;
            }
        }

        /// <summary>File ▸ Save Test Config: pick a path, write the snapshot. Returns false when cancelled/failed.</summary>
        public async Task<bool> SaveTestConfigAsync()
        {
            LastTestConfigError = null;
            if (Documents.Count == 0 || TestConfigSaveFilePicker is null) return false;

            string? path = await TestConfigSaveFilePicker(MenuConstants.TestConfigDialogTitle);
            if (string.IsNullOrWhiteSpace(path)) return false;

            try
            {
                TestConfigFile.Save(path, BuildTestConfig());
                return true;
            }
            catch (Exception ex)
            {
                LastTestConfigError = ex.Message;
                return false;
            }
        }

        /// <summary>File ▸ Restore Test Config: pick a file, load and apply it. Returns false when cancelled/failed.</summary>
        public async Task<bool> RestoreTestConfigAsync()
        {
            LastTestConfigError = null;
            if (TestConfigOpenFilePicker is null) return false;

            string? path = await TestConfigOpenFilePicker();
            if (string.IsNullOrWhiteSpace(path)) return false;

            ModSimTestConfig config;
            try
            {
                config = TestConfigFile.Load(path);
            }
            catch (Exception ex)
            {
                LastTestConfigError = ex.Message;
                return false;
            }

            ApplyTestConfig(config);
            return true;
        }

        public async ValueTask DisposeAsync()
        {
            Engine.CountersChanged -= OnEngineCountersChanged;
            foreach (ModSimViewModel document in Documents)
            {
                document.PropertyChanged -= OnDocumentPropertyChanged;
                document.DefinitionChanged -= OnDocumentDefinitionChanged;
                document.DetachEngine();
            }

            await Engine.DisposeAsync();
        }

        private void OnEngineCountersChanged(object? sender, EventArgs e)
        {
            RequestCount = Engine.RequestCount;
            ResponseCount = Engine.ResponseCount;
        }

        private void OnDocumentDefinitionChanged(object? sender, EventArgs e) => PublishRanges();

        private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(ModSimViewModel.DocumentName) or nameof(ModSimViewModel.IsActiveDocument))
                RecalculateLayouts();
        }

        /// <summary>Push each document's canvas rect (and its active flag) from <see cref="BoundsOf"/>.</summary>
        public void RecalculateLayouts()
        {
            for (int i = 0; i < Documents.Count; i++)
            {
                ModSimViewModel document = Documents[i];
                Rect bounds = BoundsOf(document);
                document.WindowLeft = bounds.X;
                document.WindowTop = bounds.Y;
                document.WindowWidth = bounds.Width;
                document.WindowHeight = bounds.Height;
                document.IsActiveDocument = ReferenceEquals(document, ActiveDocument);
            }
        }

        private int NextDocumentNumber()
        {
            while (true)
            {
                int candidate = _nextDocumentNumber++;
                string name = "ModSim" + candidate;
                if (!Documents.Any(d => string.Equals(d.DocumentName, name, StringComparison.OrdinalIgnoreCase)))
                    return candidate;
            }
        }
    }
}
