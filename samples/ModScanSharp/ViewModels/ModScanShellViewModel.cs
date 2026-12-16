using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ModCommon.Models;
using ModCommon.Services;
using Transport;

namespace ModScanSharp.ViewModels
{
    /// <summary>
    ///     Shell ViewModel of the ModScan main window after the P3 MDI split: it owns the
    ///     open documents (each with its own <see cref="ModScanViewModel"/> and therefore its
    ///     own engine, poll definition and counters), the active-document pointer the
    ///     content area binds through, the cross-document status-bar aggregate and the
    ///     File ▸ Recent File list.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         P5 adds the window-level persisted state: the last Connection Details values
    ///         (<see cref="ModScanAppSettings.LastConnection"/>) and the Connection ▸ Auto-Start
    ///         cascade (Enable / Disable / Save Config / Restore Now). The semantics come from
    ///         the reference help topics (docs/modscansim-parity.md §1, 一手取证):
    ///         a config file holds the document files with their screen coordinates plus the
    ///         connection parameters in effect when it was written.
    ///     </para>
    ///     <para>
    ///         🔴 Pickers are injected (<see cref="AutoStartSaveFilePicker"/> /
    ///         <see cref="AutoStartOpenFilePicker"/>) so the whole cascade is testable
    ///         headlessly; the window supplies the real Avalonia storage pickers.
    ///     </para>
    ///     <para>
    ///         A15: the child windows are real MDI windows — the user drags a title bar / the
    ///         bottom-right corner (<see cref="DocumentDragSession"/>) and the shell enters
    ///         <see cref="DocumentLayout.Custom"/>, where <see cref="RecalculateLayouts"/> stops
    ///         deriving rectangles from the document ordinal. Auto-Start restore uses the same
    ///         mode to put every document back on its saved screen coordinates.
    ///     </para>
    /// </remarks>
    public partial class ModScanShellViewModel : ObservableObject
    {
        private readonly string _recentFilePath;
        private readonly string _settingsPath;
        private int _nextDocumentNumber = 1;

        public ModScanShellViewModel(string? recentFilePath = null, string? settingsPath = null)
        {
            _recentFilePath = recentFilePath ?? RecentFileStore.DefaultPath;
            _settingsPath = settingsPath ?? AppSettingsStore.DefaultPath;

            foreach (string entry in RecentFileStore.Load(_recentFilePath))
                RecentFiles.Add(entry);

            Settings = AppSettingsStore.Load(_settingsPath);
            Settings.Appearance ??= new DisplayAppearance();
            Appearance = Settings.Appearance.Normalized();
            PrintOutputPath = Settings.PrintOutputPath;
            AutoStartEnabled = Settings.AutoStartEnabled;

            NewDocument();
        }

        /// <summary>Open documents, in creation order (the Window menu lists them in this order).</summary>
        public ObservableCollection<ModScanViewModel> Documents { get; } = [];

        /// <summary>File ▸ Recent File entries, newest first.</summary>
        public ObservableCollection<string> RecentFiles { get; } = [];

        /// <summary>Persisted window-level state (last connection + Auto-Start).</summary>
        public ModScanAppSettings Settings { get; }

        /// <summary>
        ///     View ▸ Config appearance (Colors ×3 + Font), window-level and persisted in
        ///     settings.json. Every open document receives a copy.
        /// </summary>
        public DisplayAppearance Appearance { get; private set; } = new();

        /// <summary>
        ///     File ▸ Print... output endpoint. Tests / embedding inject a sink (e.g.
        ///     <see cref="MemoryPrintSink" />); when null the snapshot goes to
        ///     <see cref="PrintOutputPath" /> or the configured file picker.
        /// </summary>
        public IPrintSink? PrintSink { get; set; }

        /// <summary>File ▸ Print Setup: fixed snapshot output path; null = ask at print time.</summary>
        public string? PrintOutputPath { get; set; }

        /// <summary>File ▸ Print... path picker when no sink / output path is configured.</summary>
        public Func<string, Task<string?>>? PrintFilePicker { get; set; }

        /// <summary>
        ///     Auto-Start ▸ Save Config, document step: this is the classic "supply a file name
        ///     for each document that was created without a previous File Save" prompt.
        ///     Suggested name in, chosen path out (<c>null</c> = cancelled → whole command aborts).
        /// </summary>
        public Func<string, Task<string?>>? AutoStartDocumentSaveFilePicker { get; set; }

        /// <summary>Auto-Start ▸ Save Config, configuration-file step (extension `.modscanauto`).</summary>
        public Func<string, Task<string?>>? AutoStartConfigSaveFilePicker { get; set; }

        /// <summary>Auto-Start ▸ Enable / Restore Now file picker; <c>null</c> = cancelled.</summary>
        public Func<Task<string?>>? AutoStartOpenFilePicker { get; set; }

        /// <summary>
        ///     Optional transport/codec factory handed to every document the shell creates
        ///     (tests / embedding). <c>null</c> = the document's real TCP/RTU factory.
        /// </summary>
        public Func<ModScanConnectionConfig, (ITransport transport, IProtocolCodec codec)>? DocumentTransportFactory { get; set; }

        /// <summary>Connection ▸ Auto-Start ▸ Enable/Disable state (the two radio items).</summary>
        [ObservableProperty]
        private bool _autoStartEnabled;

        /// <summary>One-line feedback for the Auto-Start commands (status bar / tests).</summary>
        [ObservableProperty]
        private string _autoStartStatus = string.Empty;

        /// <summary>The document the menu / toolbar commands act on.</summary>
        [ObservableProperty]
        private ModScanViewModel? _activeDocument;

        [ObservableProperty]
        private DocumentLayout _layout = DocumentLayout.Cascade;

        // ── Window chrome (View ▸ Toolbar / Status Bar / Display Bar) ──
        [ObservableProperty]
        private bool _showToolbar = true;

        [ObservableProperty]
        private bool _showStatusBar = true;

        [ObservableProperty]
        private bool _showDisplayBar = true;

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

        /// <summary>Child window size in the cascade / icon layouts.</summary>
        public double DocumentWidth => 700;

        public double DocumentHeight => 460;

        /// <summary>File ▸ New — append a document named ModSca&lt;n&gt; with the lowest free n.</summary>
        [RelayCommand]
        private void NewDocument() => NewDocumentCore();

        /// <summary>
        ///     Create a document, wire its counter notifications and activate it. A new
        ///     document starts from the persisted connection parameters, so Connection
        ///     Details is pre-filled exactly like the reference does after a restart.
        /// </summary>
        public ModScanViewModel NewDocumentCore()
        {
            ModScanViewModel document = DocumentTransportFactory is null
                ? new ModScanViewModel { DocumentName = "ModSca" + NextDocumentNumber() }
                : new ModScanViewModel(DocumentTransportFactory) { DocumentName = "ModSca" + NextDocumentNumber() };

            document.ApplyConnection(Settings.LastConnection);
            document.ApplyAppearance(Appearance);
            document.PropertyChanged += OnDocumentPropertyChanged;
            Documents.Add(document);
            ActiveDocument = document;

            // Custom layout: the shell no longer re-arranges the whole client area, so a new
            // child window would land on top of the first one. Give it the classic cascade
            // spot for its ordinal instead — it never covers an already-placed window.
            if (Layout == DocumentLayout.Custom)
            {
                (double x, double y, double width, double height) = DocumentLayoutGeometry.Compute(
                    DocumentLayout.Cascade, Documents.Count - 1, Documents.Count, HostWidth, HostHeight);
                document.WindowLeft = x;
                document.WindowTop = y;
                document.WindowWidth = width;
                document.WindowHeight = height;
            }

            RecalculateLayouts();
            return document;
        }

        /// <summary>
        ///     Remove a document. The caller is responsible for the classic
        ///     "Save changes to &lt;name&gt;?" prompt while <see cref="ModScanViewModel.SessionDirty"/>
        ///     is set; this method only performs the structural removal.
        /// </summary>
        public bool CloseDocument(ModScanViewModel document)
        {
            int index = Documents.IndexOf(document);
            if (index < 0) return false;

            document.PropertyChanged -= OnDocumentPropertyChanged;
            Documents.RemoveAt(index);

            if (ReferenceEquals(ActiveDocument, document))
                ActiveDocument = Documents.Count == 0 ? null : Documents[Math.Min(index, Documents.Count - 1)];

            RaiseAggregates();
            RecalculateLayouts();
            return true;
        }

        /// <summary>Status bar: polls summed over every open document.</summary>
        public long PollCount => Documents.Sum(d => d.PollCount);

        /// <summary>Status bar: valid slave responses summed over every open document.</summary>
        public long ValidResponses => Documents.Sum(d => d.ValidResponses);

        public long TxCount => Documents.Sum(d => d.TxCount);

        public long RxCount => Documents.Sum(d => d.RxCount);

        /// <summary>Window menu entry caption, e.g. "1 ModSca1".</summary>
        public string MenuCaptionOf(ModScanViewModel document)
        {
            int index = Documents.IndexOf(document);
            return index < 0 ? document.DocumentName : (index + 1) + " " + document.DocumentName;
        }

        /// <summary>
        ///     Where the MDI host draws a child window for the current
        ///     <see cref="Layout"/>. Pure so the headless UI tests can assert it.
        /// </summary>
        /// <remarks>
        ///     In <see cref="DocumentLayout.Custom"/> the answer is the document's own rectangle:
        ///     that is the whole point of the mode (A15 — a dragged / Auto-Start restored window
        ///     must not be re-derived from its ordinal).
        /// </remarks>
        public Rect BoundsOf(ModScanViewModel document)
        {
            if (Layout == DocumentLayout.Custom)
                return new Rect(document.WindowLeft, document.WindowTop, document.WindowWidth, document.WindowHeight);

            int index = Documents.IndexOf(document);
            (double x, double y, double width, double height) = DocumentLayoutGeometry.Compute(
                Layout, index, Documents.Count, HostWidth, HostHeight);
            return new Rect(x, y, width, height);
        }

        /// <summary>
        ///     Place <paramref name="document"/> at an explicit rectangle and put the whole shell
        ///     into <see cref="DocumentLayout.Custom"/>, so later recalcs (host resize, new
        ///     document, activation) stop overwriting it. <paramref name="clamp"/> keeps an
        ///     interactively dragged window grabbable; Auto-Start restore passes
        ///     <c>false</c> to honour the saved coordinates verbatim.
        /// </summary>
        public void ApplyCustomBounds(ModScanViewModel document, Rect bounds, bool clamp = true)
        {
            if (Documents.IndexOf(document) < 0) return;

            // Entering Custom is a layout change: RecalculateLayouts runs from
            // OnLayoutChanged, and in Custom it only refreshes the active flags.
            Layout = DocumentLayout.Custom;

            (double X, double Y, double Width, double Height) rect = clamp
                ? DocumentLayoutGeometry.ClampCustom(
                    bounds.X, bounds.Y, bounds.Width, bounds.Height, HostWidth, HostHeight)
                : (bounds.X, bounds.Y, bounds.Width, bounds.Height);

            document.WindowLeft = rect.X;
            document.WindowTop = rect.Y;
            document.WindowWidth = rect.Width;
            document.WindowHeight = rect.Height;
        }

        /// <summary>
        ///     Begin an interactive drag of a child window: title bar = move, bottom-right
        ///     corner = resize. The view feeds pointer deltas to
        ///     <see cref="DocumentDragSession.Track"/> and drops the session on release.
        /// </summary>
        public DocumentDragSession BeginDocumentDrag(ModScanViewModel document, bool resize = false)
        {
            return new DocumentDragSession(this, document, resize);
        }

        [RelayCommand]
        private void Cascade() => Layout = DocumentLayout.Cascade;

        [RelayCommand]
        private void Tile() => Layout = DocumentLayout.Tile;

        [RelayCommand]
        private void ArrangeIcons() => Layout = DocumentLayout.ArrangeIcons;

        /// <summary>Activate a document (click on its child window, or the Window menu entry).</summary>
        [RelayCommand]
        private void ActivateDocument(ModScanViewModel? document)
        {
            if (document is not null) ActiveDocument = document;
        }

        [RelayCommand]
        private void CloseActiveDocument()
        {
            if (ActiveDocument is not null) CloseDocument(ActiveDocument);
        }

        /// <summary>File ▸ Open / Save As: push a path onto the Recent File list and persist it.</summary>
        public void AddRecentFile(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;

            IReadOnlyList<string> updated = RecentFileStore.Add(RecentFiles, path);
            RecentFiles.Clear();
            foreach (string entry in updated) RecentFiles.Add(entry);

            try
            {
                RecentFileStore.Save(_recentFilePath, RecentFiles);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A read-only profile must not break opening a document.
            }
        }

        // ── Connection ▸ Auto-Start (docs/modscansim-parity.md §1) ──────

        /// <summary>
        ///     Remember the Connection Details values of <paramref name="document"/> so the
        ///     dialog is pre-filled next launch. Called by the window after a successful
        ///     connection (best-effort: a read-only profile must not break connecting).
        /// </summary>
        public void RememberConnection(ModScanViewModel document)
        {
            Settings.LastConnection = document.CaptureConnection();
            PersistSettings();
        }

        /// <summary>Persist the window-level settings (best-effort).</summary>
        public void PersistSettings()
        {
            Settings.AutoStartEnabled = AutoStartEnabled;
            Settings.Appearance = Appearance.Clone();
            Settings.PrintOutputPath = PrintOutputPath;
            try
            {
                AppSettingsStore.Save(_settingsPath, Settings);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Settings are a convenience; never surface a failed write as a connect error.
            }
        }

        // ── View ▸ Config appearance（Colors ×3 + Font）─────────────────

        /// <summary>
        ///     Replace the window-level appearance, push it to every open document, and persist
        ///     it to settings.json.
        /// </summary>
        public void ApplyAppearance(DisplayAppearance appearance)
        {
            ArgumentNullException.ThrowIfNull(appearance);
            Appearance = appearance.Normalized();
            foreach (ModScanViewModel document in Documents)
                document.ApplyAppearance(Appearance);
            PersistSettings();
        }

        public void SetBackgroundColor(string colorHex)
        {
            DisplayAppearance next = Appearance.Clone();
            next.BackgroundColor = colorHex;
            ApplyAppearance(next);
        }

        public void SetForegroundColor(string colorHex)
        {
            DisplayAppearance next = Appearance.Clone();
            next.ForegroundColor = colorHex;
            ApplyAppearance(next);
        }

        public void SetStatusColor(string colorHex)
        {
            DisplayAppearance next = Appearance.Clone();
            next.StatusColor = colorHex;
            ApplyAppearance(next);
        }

        public void SetFont(string family, double size)
        {
            DisplayAppearance next = Appearance.Clone();
            next.FontFamily = family;
            next.FontSize = size;
            ApplyAppearance(next);
        }

        // ── File ▸ Print / Print Setup（P6a）────────────────────────────

        /// <summary>
        ///     File ▸ Print... — render the active document's snapshot and write it through
        ///     the injected sink, the Print Setup output path, or the file picker.
        /// </summary>
        public async Task PrintActiveDocumentAsync()
        {
            ModScanViewModel? document = ActiveDocument;
            if (document is null) return;

            if (PrintSink is not null)
            {
                document.Print(PrintSink);
                return;
            }

            string? path = PrintOutputPath;
            if (string.IsNullOrWhiteSpace(path))
            {
                path = PrintFilePicker is null
                    ? null
                    : await PrintFilePicker(ClassicText.ModScanTitle + " - " + document.DocumentName + ".txt");
            }

            if (string.IsNullOrWhiteSpace(path)) return;

            try
            {
                document.Print(new TextSnapshotPrintSink(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                AutoStartStatus = "Print failed: " + ex.Message;
            }
        }

        /// <summary>File ▸ Print Setup: remember the snapshot output path and persist it.</summary>
        public void SetPrintOutputPath(string? path)
        {
            PrintOutputPath = string.IsNullOrWhiteSpace(path) ? null : path;
            PersistSettings();
        }

        /// <summary>
        ///     Connection ▸ Auto-Start ▸ Enable: pick the configuration file to load on
        ///     start-up and remember it. A path already remembered by Save Config is reused
        ///     without asking again.
        /// </summary>
        [RelayCommand]
        private async Task EnableAutoStart()
        {
            string? path = Settings.AutoStartConfigFile;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                path = AutoStartOpenFilePicker is null ? null : await AutoStartOpenFilePicker();
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                AutoStartStatus = "Auto-Start: no configuration file selected";
                return;
            }

            if (!File.Exists(path))
            {
                AutoStartStatus = "Auto-Start: " + path + " does not exist";
                return;
            }

            Settings.AutoStartConfigFile = path;
            AutoStartEnabled = true;
            PersistSettings();
            AutoStartStatus = "Auto-Start enabled: " + path;
        }

        /// <summary>Connection ▸ Auto-Start ▸ Disable (the remembered file is kept).</summary>
        [RelayCommand]
        private void DisableAutoStart()
        {
            AutoStartEnabled = false;
            PersistSettings();
            AutoStartStatus = "Auto-Start disabled";
        }

        /// <summary>
        ///     Connection ▸ Auto-Start ▸ Save Config: write every open document (asking for a
        ///     file name when it was never saved — reference help wording) and then the
        ///     configuration file holding those documents plus the current connection
        ///     parameters. Cancelling any picker aborts the whole command, leaving no
        ///     half-written config behind.
        /// </summary>
        [RelayCommand]
        private async Task SaveAutoStartConfig()
        {
            if (Documents.Count == 0)
            {
                AutoStartStatus = "Auto-Start: no documents to save";
                return;
            }

            List<AutoStartDocumentEntry> entries = new List<AutoStartDocumentEntry>();

            foreach (ModScanViewModel document in Documents)
            {
                string? path = document.FilePath;
                if (string.IsNullOrWhiteSpace(path))
                {
                    path = AutoStartDocumentSaveFilePicker is null
                        ? null
                        : await AutoStartDocumentSaveFilePicker(document.DocumentName);
                    if (string.IsNullOrWhiteSpace(path))
                    {
                        AutoStartStatus = "Auto-Start: Save Config cancelled";
                        return;
                    }

                    document.FilePath = path;
                }

                try
                {
                    DocumentFile.Save(path, document.ToDocumentState());
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    AutoStartStatus = "Auto-Start: cannot save " + path + " (" + ex.Message + ")";
                    return;
                }

                document.SessionDirty = false;
                AddRecentFile(path);
                entries.Add(new AutoStartDocumentEntry
                {
                    File = path,
                    Left = document.WindowLeft,
                    Top = document.WindowTop,
                    Width = document.WindowWidth,
                    Height = document.WindowHeight,
                });
            }

            string? configPath = AutoStartConfigSaveFilePicker is null
                ? null
                : await AutoStartConfigSaveFilePicker("ModScanAutoStart");
            if (string.IsNullOrWhiteSpace(configPath))
            {
                AutoStartStatus = "Auto-Start: Save Config cancelled";
                return;
            }

            AutoStartConfig config = new AutoStartConfig
            {
                Connection = ActiveDocument?.CaptureConnection() ?? new ConnectionSettings(),
                Documents = entries,
            };

            try
            {
                AutoStartConfigFile.Save(configPath, config);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AutoStartStatus = "Auto-Start: cannot write " + configPath + " (" + ex.Message + ")";
                return;
            }

            Settings.AutoStartConfigFile = configPath;
            PersistSettings();
            AutoStartStatus = "Auto-Start configuration saved: " + configPath;
        }

        /// <summary>
        ///     Connection ▸ Auto-Start ▸ Restore Now: close every open document, re-open the
        ///     documents recorded in the configuration, re-apply its connection parameters and
        ///     connect (reference help: "All currently open documents will be closed … as well
        ///     as the connection parameters which were in effect whenever the file was created").
        /// </summary>
        [RelayCommand]
        private async Task RestoreNow()
        {
            string? path = Settings.AutoStartConfigFile;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                path = AutoStartOpenFilePicker is null ? null : await AutoStartOpenFilePicker();
            }

            if (string.IsNullOrWhiteSpace(path))
            {
                AutoStartStatus = "Auto-Start: no configuration file selected";
                return;
            }

            if (await RestoreConfigAsync(path))
            {
                AutoStartStatus = "Auto-Start restored: " + path;
            }
        }

        /// <summary>
        ///     Start-up hook (called once the main window is open): restore the remembered
        ///     Auto-Start configuration when Enable is on. Returns false when nothing was
        ///     restored, which is the normal case for a clean profile.
        /// </summary>
        public async Task<bool> TryAutoStartAsync()
        {
            if (!AutoStartEnabled) return false;

            string? path = Settings.AutoStartConfigFile;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                AutoStartStatus = "Auto-Start: configuration file missing";
                return false;
            }

            bool restored = await RestoreConfigAsync(path);
            AutoStartStatus = restored ? "Auto-Start restored: " + path : AutoStartStatus;
            return restored;
        }

        private async Task<bool> RestoreConfigAsync(string path)
        {
            AutoStartConfig config;
            try
            {
                config = AutoStartConfigFile.Load(path);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                AutoStartStatus = "Auto-Start: " + ex.Message;
                return false;
            }

            while (Documents.Count > 0)
            {
                Documents[^1].SessionDirty = false;
                CloseDocument(Documents[^1]);
            }

            List<ModScanViewModel> restoredDocuments = new List<ModScanViewModel>();
            foreach (AutoStartDocumentEntry entry in config.Documents)
            {
                if (string.IsNullOrWhiteSpace(entry.File)) continue;

                ScanDocumentState state;
                try
                {
                    state = DocumentFile.Load(entry.File);
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    AutoStartStatus = "Auto-Start: cannot open " + entry.File + " (" + ex.Message + ")";
                    continue;
                }

                ModScanViewModel document = NewDocumentCore();
                document.ApplyDocumentState(state);
                document.DocumentName = state.Name;
                document.FilePath = entry.File;
                document.ApplyConnection(config.Connection);
                document.SessionDirty = false;

                // A15: the reference restores each document's "associated screen coordinates"
                // verbatim (no re-derivation from the ordinal, no clamping to the current host —
                // the host may not even be laid out yet at start-up). Applying the rectangle also
                // switches the shell to Custom, so the recalc below cannot overwrite it.
                // 手改坏的配置若把宽高写成 0/负值，退回默认窗尺寸，绝不还原出一扇看不见的子窗。
                ApplyCustomBounds(
                    document,
                    new Rect(
                        entry.Left,
                        entry.Top,
                        entry.Width > 0 ? entry.Width : DocumentWidth,
                        entry.Height > 0 ? entry.Height : DocumentHeight),
                    clamp: false);

                restoredDocuments.Add(document);
                AddRecentFile(entry.File);
            }

            // In Custom this only refreshes the active-document flags; with an empty document
            // list the shell keeps whatever arrangement it was in.
            RecalculateLayouts();

            Settings.LastConnection = config.Connection;
            Settings.AutoStartConfigFile = path;
            PersistSettings();

            foreach (ModScanViewModel document in restoredDocuments)
            {
                await document.ConnectCommand.ExecuteAsync(null);
            }

            return true;
        }

        private int NextDocumentNumber()
        {
            // Lowest unused ordinal, so closing ModSca2 and pressing New reuses the name.
            while (true)
            {
                int candidate = _nextDocumentNumber++;
                string name = "ModSca" + candidate;
                if (!Documents.Any(d => string.Equals(d.DocumentName, name, StringComparison.OrdinalIgnoreCase)))
                    return candidate;
            }
        }

        private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(ModScanViewModel.PollCount):
                case nameof(ModScanViewModel.ValidResponses):
                case nameof(ModScanViewModel.TxCount):
                case nameof(ModScanViewModel.RxCount):
                    RaiseAggregates();
                    break;
                case nameof(ModScanViewModel.DocumentName):
                    OnPropertyChanged(nameof(Documents));
                    break;
            }
        }

        private void RaiseAggregates()
        {
            OnPropertyChanged(nameof(PollCount));
            OnPropertyChanged(nameof(ValidResponses));
            OnPropertyChanged(nameof(TxCount));
            OnPropertyChanged(nameof(RxCount));
        }

        partial void OnLayoutChanged(DocumentLayout value) => RecalculateLayouts();

        partial void OnActiveDocumentChanged(ModScanViewModel? value) => RecalculateLayouts();

        /// <summary>
        ///     Push each document's canvas rect (and its active flag) from <see cref="BoundsOf"/>.
        ///     <see cref="DocumentLayout.Custom"/> is the exception: the rectangles belong to the
        ///     user (or to the restored Auto-Start file), so only the active flag is refreshed.
        /// </summary>
        public void RecalculateLayouts()
        {
            bool custom = Layout == DocumentLayout.Custom;

            for (int i = 0; i < Documents.Count; i++)
            {
                ModScanViewModel document = Documents[i];

                if (!custom)
                {
                    Rect bounds = BoundsOf(document);
                    document.WindowLeft = bounds.X;
                    document.WindowTop = bounds.Y;
                    document.WindowWidth = bounds.Width;
                    document.WindowHeight = bounds.Height;
                }

                document.IsActiveDocument = ReferenceEquals(document, ActiveDocument);
            }
        }
    }
}
