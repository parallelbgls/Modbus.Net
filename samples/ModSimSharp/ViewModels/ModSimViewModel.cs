using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ModCommon.Models;
using ModCommon.Services;
using ModCommon.ViewModels;

namespace ModSimSharp.ViewModels
{
    /// <summary>
    ///     One editable row in a ModSim data-area table.
    /// </summary>
    public partial class SimPointViewModel : ObservableObject
    {
        /// <summary>Zero-based protocol address (dialog Address: field).</summary>
        public int Address { get; init; }

        /// <summary>The Modbus data area this point lives in.</summary>
        public PointType Area { get; init; }

        [ObservableProperty]
        private string _displayAddress = string.Empty;

        /// <summary>Raw (unpadded) value text — feeds the Write Register dialog.</summary>
        [ObservableProperty]
        private string _value = string.Empty;

        /// <summary>B5: classic single-line cell text — "40001:&lt;00000&gt;" (no space, §4).</summary>
        [ObservableProperty]
        private string _text = string.Empty;
    }

    /// <summary>
    ///     ViewModel for the ModSim (slave) window: four editable data-area tables,
    ///     TCP server start/stop with a configurable port (default 502), and live
    ///     request/response counters. Edits go straight into the DataStore, so the
    ///     next master read picks them up.
    /// </summary>
    public partial class ModSimViewModel : ObservableObject
    {
        private readonly ModSimEngine _engine;

        /// <summary>
        ///     Wire addresses per data area. A classic cell shows five digits (area digit +
        ///     4-digit wire address, e.g. 49999), so each area addresses 0..9998 — the cap comes
        ///     from the display width, not from the 16-bit register space
        ///     (docs/modscansim-parity.md §7「可寻址空间的上限」). The store is a sparse
        ///     dictionary, so materialising every row costs view objects only.
        /// </summary>
        private const int AddressSpace = 9999;

        /// <summary>1 = a repaint is already queued on the UI thread (coalesces rapid store changes).</summary>
        private int _refreshScheduled;

        /// <summary>
        ///     Last valid value of the Length box. An empty/non-numeric entry must NOT change the
        ///     window (docs/modscansim-parity.md §S4: 清空期间网格保持原样、失焦回填),
        ///     so the model keeps the previous value instead of falling back to the full area.
        /// </summary>
        private int _effectiveLength = 100;

        /// <summary>
        ///     One ModSim child document. The slave server is ONE per window (ModSim32 answers
        ///     the union of every open document), so the shell hands its shared engine in;
        ///     a standalone document (unit tests, single-window use) creates its own and then
        ///     publishes its own range.
        /// </summary>
        public ModSimViewModel(ModSimEngine? sharedEngine = null)
        {
            _engine = sharedEngine ?? new ModSimEngine(watchRows: 100);
            OwnsEngine = sharedEngine is null;

            _engine.CountersChanged += (_, _) =>
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    RequestCount = _engine.RequestCount;
                    ResponseCount = _engine.ResponseCount;
                });
            _engine.AutoSimulationTick += (_, _) =>
                Avalonia.Threading.Dispatcher.UIThread.Post(RefreshAllAreas);
            _engine.DataChanged += OnEngineDataChanged;
            _engine.FrameLogged += OnFrameLogged;

            FillArea(Coils, PointType.CoilStatus);
            FillArea(DiscreteInputs, PointType.InputStatus);
            FillArea(InputRegisters, PointType.InputRegister);
            FillArea(HoldingRegisters, PointType.HoldingRegister);
            // The window starts as the default slice (Address 0001 / Length 100), NOT the whole
            // 9999-row area — the ItemsControl is not virtualised, so binding all rows would
            // materialise 9999 cells on startup.
            RebuildVisibleList();

            // Publish the initial document window: ModSim32 answers only its defined ranges
            // (parity §7), so an engine with no published range must not be reachable by accident.
            PublishSlaveRange();
        }

        public ModSimEngine Engine => _engine;

        // ── Document identity / MDI geometry (the shell owns the layout) ──
        /// <summary>Child-window name shown in the title bar and the Window menu.</summary>
        [ObservableProperty]
        private string _documentName = ClassicText.ModSimChildTitle;

        [ObservableProperty]
        private double _windowLeft;

        [ObservableProperty]
        private double _windowTop;

        [ObservableProperty]
        private double _windowWidth = 700;

        [ObservableProperty]
        private double _windowHeight = 460;

        [ObservableProperty]
        private bool _isActiveDocument;

        /// <summary>
        ///     Raised when the config row (device id / address / length / point type) changes,
        ///     so a shell can rebuild the slave's answer window from ALL open documents.
        /// </summary>
        public event EventHandler? DefinitionChanged;

        /// <summary>True when this document created the engine (and therefore publishes its own range).</summary>
        public bool OwnsEngine { get; }

        /// <summary>
        ///     ModSim32 当前文档的只读打印预览文本（File ▸ Print Preview；参考件该菜单只存在于
        ///     ModSim32 且仅在有文档时出现 ）。
        /// </summary>
        public string RenderPrintPreviewText()
        {
            StringBuilder text = new System.Text.StringBuilder();
            text.Append(ClassicText.ModSimTitle).Append(" - ").Append(DocumentName).Append('\n');
            string pointType = SelectedPointTypeIndex >= 0 && SelectedPointTypeIndex < PointTypes.Count
                ? PointTypes[SelectedPointTypeIndex]
                : string.Empty;
            text.Append("Device Id: ").Append(DeviceIdText)
                .Append("    Address: ").Append(AddressText)
                .Append("    Length: ").Append(LengthText)
                .Append("    MODBUS Point Type: ").Append(pointType)
                .Append('\n');
            text.Append('\n');

            const int cellsPerRow = 9;
            for (int i = 0; i < VisiblePoints.Count; i += cellsPerRow)
            {
                int count = Math.Min(cellsPerRow, VisiblePoints.Count - i);
                text.Append(string.Join("    ", VisiblePoints.Skip(i).Take(count).Select(p => p.Text))).Append('\n');
            }

            return text.ToString();
        }

        /// <summary>File ▸ Print...: write the current document's snapshot through <paramref name="sink" />.</summary>
        public void Print(IPrintSink sink)
        {
            ArgumentNullException.ThrowIfNull(sink);
            sink.Write(RenderPrintPreviewText());
        }

        /// <summary>The slave window this document contributes to the shared server.</summary>
        public SlaveRange RangeForSlave()
        {
            int start = AddressConverter.TryParse(AddressText, AddressBase.OneBased, out int parsed) ? parsed : 0;
            start = Math.Clamp(start, 0, AddressSpace - 1);
            int length = Math.Clamp(_effectiveLength, 1, AddressSpace - start);
            int deviceId = int.TryParse(DeviceIdText, out int id) ? id : 1;
            return new SlaveRange(SelectedPointType, deviceId, start, length);
        }

        public ObservableCollection<SimPointViewModel> Coils { get; } = [];
        public ObservableCollection<SimPointViewModel> DiscreteInputs { get; } = [];
        public ObservableCollection<SimPointViewModel> InputRegisters { get; } = [];
        public ObservableCollection<SimPointViewModel> HoldingRegisters { get; } = [];

        // ── Display ▸ Show Traffic (parity A11，参考件实测) ─────────
        /// <summary>
        ///     Show Traffic replaces the register grid with the slave's received-frame log,
        ///     exactly like the reference: one row per request, leading 3-digit row number,
        ///     then every byte as a bracketed 3-digit decimal cell
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowDataGrid))]
        private bool _showTraffic;

        /// <summary>
        ///     Every frame the slave handled — request and response, oldest first
        ///     (参考件 Show Traffic 实测：一条帧一行、两个方向都记；上限同主站侧)。
        /// </summary>
        public ObservableCollection<string> TrafficLines { get; } = [];

        private const int MaxTrafficLines = 500;

        private int _trafficSequence;

        /// <summary>The register grid shows only while Show Data is on and Show Traffic is off.</summary>
        public bool ShowDataGrid => ShowData && !ShowTraffic;

        // ── B4/B5: config row drives one classic flowing list ───────────
        public ObservableCollection<string> PointTypes { get; } =
        [
            PointType.CoilStatus.ToDisplayLabel(),
            PointType.InputStatus.ToDisplayLabel(),
            PointType.HoldingRegister.ToDisplayLabel(),
            PointType.InputRegister.ToDisplayLabel(),
        ];

        // ── Server control ──────────────────────────────────────────────
        [ObservableProperty]
        private string _portText = "502";

        /// <summary>Start the server on an explicitly chosen port (Select Service Port dialog / Connect menu).</summary>
        public async Task<bool> StartOnPortAsync(int port)
        {
            PortText = port.ToString(CultureInfo.InvariantCulture);
            await StartAsync();
            return IsRunning;
        }

        /// <summary>
        ///     Whether the slave server is up. Read straight from the engine so a document in a
        ///     multi-document window sees the shell's server, and a standalone document sees its own.
        /// </summary>
        public bool IsRunning => _engine.IsRunning;

        /// <summary>Re-raise <see cref="IsRunning"/> after the owner started/stopped the server.</summary>
        public void NotifyRunningChanged() => OnPropertyChanged(nameof(IsRunning));

        [ObservableProperty]
        private string _statusText = "ModSim32 - STOPPED";

        [ObservableProperty]
        private long _requestCount;

        [ObservableProperty]
        private long _responseCount;

        /// <summary>B4: MODBUS Point Type combo — selects which area the list shows.</summary>
        [ObservableProperty]
        private int _selectedPointTypeIndex = 2; // 03: HOLDING REGISTER default

        /// <summary>B5: the single flowing data list currently displayed.</summary>
        [ObservableProperty]
        private ObservableCollection<SimPointViewModel> _visiblePoints = [];

        // ── Display menu (10 formats; see SimDisplayFormat) ────────────
        [ObservableProperty]
        private SimDisplayFormat _displayFormat = SimDisplayFormat.Decimal;

        /// <summary>Display ▸ Show Data — hide the data list without stopping the server.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ShowDataGrid))]
        private bool _showData = true;

        /// <summary>Display ▸ &lt;format&gt; — switch the rendering and repaint the list.</summary>
        [RelayCommand]
        private void SetDisplayFormat(string name)
        {
            if (Enum.TryParse<SimDisplayFormat>(name, out SimDisplayFormat f))
                DisplayFormat = f;
        }

        partial void OnDisplayFormatChanged(SimDisplayFormat value) => RefreshAllAreas();

        // ── B4: config row fields (ModSim.c/f defaults) ─────────────────
        [ObservableProperty]
        private string _deviceIdText = "1";

        [ObservableProperty]
        private string _addressText = "0001";

        [ObservableProperty]
        private string _lengthText = "100";

        partial void OnSelectedPointTypeIndexChanged(int value)
        {
            RebuildVisibleList();
            PublishSlaveRange();
            DefinitionChanged?.Invoke(this, EventArgs.Empty);
        }

        partial void OnAddressTextChanged(string value)
        {
            RebuildVisibleList();
            PublishSlaveRange();
            DefinitionChanged?.Invoke(this, EventArgs.Empty);
        }

        partial void OnLengthTextChanged(string value)
        {
            if (int.TryParse(value, out int parsed) && parsed > 0) _effectiveLength = parsed;
            RebuildVisibleList();
            PublishSlaveRange();
            DefinitionChanged?.Invoke(this, EventArgs.Empty);
        }

        partial void OnDeviceIdTextChanged(string value)
        {
            PublishSlaveRange();
            DefinitionChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        ///     Re-publish the slave answer window to the engine: ModSim32 answers ONLY the
        ///     ranges its open documents define, everything else is exception 02
        ///     (docs/modscansim-parity.md §7). One document = one range for now; the
        ///     multi-document shell feeds several ranges through the same call.
        /// </summary>
        public void PublishSlaveRange()
        {
            // A shelved document must not overwrite the union: the shell publishes all ranges.
            if (!OwnsEngine) return;

            _engine.PublishDocuments([RangeForSlave()]);
        }

        private PointType SelectedPointType => SelectedPointTypeIndex switch
        {
            0 => PointType.CoilStatus,
            1 => PointType.InputStatus,
            3 => PointType.InputRegister,
            _ => PointType.HoldingRegister,
        };

        private ObservableCollection<SimPointViewModel> AreaFor(PointType type) => type switch
        {
            PointType.CoilStatus => Coils,
            PointType.InputStatus => DiscreteInputs,
            PointType.InputRegister => InputRegisters,
            _ => HoldingRegisters,
        };

        /// <summary>
        ///     B4/B5: rebuild the single visible list from the config row (point type +
        ///     Address + Length). The four backend data areas stay intact — the config
        ///     row only chooses which slice of which area is shown. Rows entering the
        ///     window must show the stored value immediately, not the classic "0" they
        ///     were materialised with.
        /// </summary>
        public void RebuildVisibleList()
        {
            ObservableCollection<SimPointViewModel> area = AreaFor(SelectedPointType);
            int start = AddressConverter.TryParse(AddressText, AddressBase.OneBased, out int s) ? s : 0;
            start = Math.Clamp(start, 0, AddressSpace - 1);

            int available = area.Count - start;
            int length = Math.Clamp(_effectiveLength, 1, available);

            ObservableCollection<SimPointViewModel> list = new ObservableCollection<SimPointViewModel>();
            for (int i = start; i < start + length; i++)
                list.Add(area[i]);
            VisiblePoints = list;
            RefreshVisible();
        }

        /// <summary>
        ///     File ▸ New — restore the document to the original defaults
        ///     (ModSim32.ini: Device Number 1, Modbus Command 3, Address 100,
        ///     Length 100) and clear the document's own block. Other addresses belong
        ///     to no document, so resetting them would be inventing state.
        /// </summary>
        public void ResetToDefaults()
        {
            DeviceIdText = "1";
            AddressText = "0100";
            LengthText = "100";
            SelectedPointTypeIndex = 2;

            SlaveRange range = RangeForSlave();
            int end = Math.Min(range.Start + range.Length, AddressSpace);
            for (int i = range.Start; i < end; i++)
            {
                _engine.SetCoil(i, false);
                _engine.SetDiscreteInput(i, false);
                _engine.SetInputRegister(i, 0);
                _engine.SetHoldingRegister(i, 0);
            }

            RebuildVisibleList();
            PublishSlaveRange();
        }

        /// <summary>
        ///     One received request frame → one traffic row, in the reference's measured form:
        ///     a 3-digit row number followed by every byte as a bracketed 3-digit decimal
        ///     (OCR of the live reference: `000 [000] [000] [000] [006] [001] [003] …`).
        /// </summary>
        public static string FormatTrafficLine(int sequence, IReadOnlyList<byte> frame) =>
            sequence.ToString("D3", CultureInfo.InvariantCulture) + " " +
            string.Join(' ', frame.Select(b => "[" + b.ToString("D3", CultureInfo.InvariantCulture) + "]"));

        private void OnFrameLogged(object? sender, TrafficEventArgs e)
        {
            // 请求与应答都记（参考件实测：同一次交换出两行）。
            string line = FormatTrafficLine(_trafficSequence++, e.Frame);
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                TrafficLines.Add(line);
                while (TrafficLines.Count > MaxTrafficLines)
                {
                    TrafficLines.RemoveAt(0);
                }
            });
        }

        // ── Document persistence (File ▸ Save / Save As / Open) ─────────

        /// <summary>Map a persisted core format + register order onto ModSim's label set.</summary>
        private static SimDisplayFormat MapToSimFormat(
            ModCommon.Models.DisplayFormat format, ByteOrder order) => format switch
        {
            ModCommon.Models.DisplayFormat.Hex => SimDisplayFormat.Hex,
            ModCommon.Models.DisplayFormat.Binary => SimDisplayFormat.Binary,
            ModCommon.Models.DisplayFormat.LongInteger => order == ByteOrder.LittleEndian
                ? SimDisplayFormat.LongSwapped
                : SimDisplayFormat.LongInteger,
            ModCommon.Models.DisplayFormat.Float => order == ByteOrder.LittleEndian
                ? SimDisplayFormat.FloatSwapped
                : SimDisplayFormat.Float,
            ModCommon.Models.DisplayFormat.DoubleFloat => order == ByteOrder.LittleEndian
                ? SimDisplayFormat.DoubleSwapped
                : SimDisplayFormat.Double,
            _ => SimDisplayFormat.Decimal,
        };

        /// <summary>Snapshot the slave document for <see cref="DocumentFile"/>.</summary>
        public ScanDocumentState ToDocumentState() => new()
        {
            Name = ClassicText.ModSimChildTitle,
            DeviceId = int.TryParse(DeviceIdText, out int id) ? id : 1,
            Address = int.TryParse(AddressText, out int a) ? a : 1,
            Length = int.TryParse(LengthText, out int l) ? l : 100,
            PointType = SelectedPointType,
            DisplayFormat = DisplayFormat.ToDisplayFormat(),
            ByteOrder = DisplayFormat.ToByteOrder(),
            ShowData = ShowData,
            ShowTraffic = ShowTraffic,
            ScanRateMs = 1000,
        };

        /// <summary>Restore a slave document snapshot (File ▸ Open).</summary>
        public void ApplyDocumentState(ScanDocumentState state)
        {
            DeviceIdText = state.DeviceId.ToString(CultureInfo.InvariantCulture);
            AddressText = state.Address.ToString("D4", CultureInfo.InvariantCulture); // classic 4-digit entry form
            LengthText = state.Length.ToString(CultureInfo.InvariantCulture);
            SelectedPointTypeIndex = state.PointType switch
            {
                PointType.CoilStatus => 0,
                PointType.InputStatus => 1,
                PointType.InputRegister => 3,
                _ => 2,
            };
            DisplayFormat = MapToSimFormat(state.DisplayFormat, state.ByteOrder);
            ShowData = state.ShowData;
            ShowTraffic = state.ShowTraffic;
            RebuildVisibleList();
            RefreshAllAreas();
        }

        [RelayCommand]
        private async Task StartAsync()
        {
            int port = int.TryParse(PortText, out int p) ? p : 502;
            try
            {
                await _engine.StartAsync(port);
                NotifyRunningChanged();
                StatusText = $"ModSim32 - LISTENING on port {port}";
            }
            catch (Exception ex)
            {
                StatusText = $"ModSim32 - START FAILED: {ex.Message}";
            }
        }

        [RelayCommand]
        private async Task StopAsync()
        {
            await _engine.StopAsync();
            NotifyRunningChanged();
            StatusText = "ModSim32 - STOPPED";
        }

        /// <summary>Commit an edited cell value back into the DataStore.</summary>
        [RelayCommand]
        private void CommitEdit((SimPointViewModel point, int area) args)
        {
            (SimPointViewModel? point, int area) = args;
            switch (area)
            {
                case 0: // coils
                    _engine.SetCoil(point.Address, point.Value == "1");
                    break;
                case 1: // discrete inputs
                    _engine.SetDiscreteInput(point.Address, point.Value == "1");
                    break;
                case 2: // input registers
                    if (ushort.TryParse(point.Value, out ushort ir))
                        _engine.SetInputRegister(point.Address, ir);
                    break;
                case 3: // holding registers
                    if (ushort.TryParse(point.Value, out ushort hr))
                        _engine.SetHoldingRegister(point.Address, hr);
                    break;
            }
            UpdateCellText(point);
        }

        // ── Auto Simulation (classic ModSim dialog third button) ────────
        [ObservableProperty]
        private bool _isAutoSimulating;

        /// <summary>Map a data-area index (0 coils, 1 discrete, 2 input regs, 3 holding regs) to its point type.</summary>
        public static PointType AreaPointType(int area) => area switch
        {
            0 => PointType.CoilStatus,
            1 => PointType.InputStatus,
            2 => PointType.InputRegister,
            _ => PointType.HoldingRegister,
        };

        /// <summary>Inverse of <see cref="AreaPointType"/> — maps a point type to its data-area index.</summary>
        public static int PointTypeToArea(PointType type) => type switch
        {
            PointType.CoilStatus => 0,
            PointType.InputStatus => 1,
            PointType.InputRegister => 2,
            _ => 3, // HoldingRegister
        };

        /// <summary>Build the classic Write Register dialog state for a clicked row (no Node: field).</summary>
        public WriteRegisterDialogViewModel CreateWriteDialog(SimPointViewModel point, int area) =>
            new(
                node: 0,
                address: point.Address,
                initialValue: point.Value,
                pointType: AreaPointType(area),
                format: ModCommon.Models.DisplayFormat.Decimal,
                masterWrite: false);

        /// <summary>Commit a confirmed Write Register dialog straight into the DataStore.</summary>
        public bool ApplyWriteDialog(WriteRegisterDialogViewModel dialog)
        {
            if (!dialog.TryBuildRequest(out WriteRegisterRequest request)) return false;

            switch (dialog.PointType)
            {
                case PointType.CoilStatus:
                    _engine.SetCoil(request.Address, request.Value != 0);
                    break;
                case PointType.InputStatus:
                    _engine.SetDiscreteInput(request.Address, request.Value != 0);
                    break;
                case PointType.InputRegister:
                    _engine.SetInputRegister(request.Address, request.Value);
                    break;
                default:
                    _engine.SetHoldingRegister(request.Address, request.Value);
                    break;
            }

            RefreshAllAreas();
            return true;
        }

        [RelayCommand]
        private void ToggleAutoSimulation()
        {
            if (_engine.IsAutoSimulating)
                _engine.StopAutoSimulation();
            else
                _engine.StartAutoSimulation();
            IsAutoSimulating = _engine.IsAutoSimulating;
        }

        /// <summary>
        ///     Store content changed outside this VM (a remote master wrote through the slave
        ///     server, or Auto Simulation ran) — repaint on the UI thread. Rapid changes are
        ///     coalesced: a 10 Hz master poll would otherwise queue 10 repaints per second of
        ///     the same rows.
        /// </summary>
        private void OnEngineDataChanged(object? sender, EventArgs e)
        {
            if (Interlocked.Exchange(ref _refreshScheduled, 1) == 1) return;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                Interlocked.Exchange(ref _refreshScheduled, 0);
                RefreshAllAreas();
            });
        }

        /// <summary>Stop listening to the shared engine (the shell calls this when closing a document).</summary>
        public void DetachEngine() => _engine.DataChanged -= OnEngineDataChanged;

        /// <summary>
        ///     Re-read the visible window from the DataStore (after writes / auto-simulation
        ///     ticks / store changes). Only rows in <see cref="VisiblePoints" /> are repainted:
        ///     the address space is 0..9998, so a whole-area repaint would touch 40 000 cells
        ///     on every store change.
        /// </summary>
        public void RefreshAllAreas() => RefreshVisible();

        private void RefreshVisible()
        {
            if (VisiblePoints.Count == 0) return;

            if (SelectedPointType.IsBitArea())
            {
                bool readCoils = SelectedPointType == PointType.CoilStatus;
                foreach (SimPointViewModel point in VisiblePoints)
                {
                    bool on = readCoils
                        ? _engine.GetCoil(point.Address)
                        : _engine.GetDiscreteInput(point.Address);
                    point.Value = on ? "1" : "0";
                    UpdateCellText(point);
                }

                return;
            }

            RenderVisibleRegisters(SelectedPointType);
        }

        /// <summary>
        ///     Repaint the visible register window using the current Display format.
        ///     Multi-register formats (Long/Float/64-Bit and their Swapped variants) put the
        ///     value in the first cell of their span and blank the continuation cells.
        /// </summary>
        private void RenderVisibleRegisters(PointType area)
        {
            if (VisiblePoints.Count == 0) return;

            int firstAddress = VisiblePoints[0].Address;
            ushort[] registers = new ushort[VisiblePoints.Count];
            for (int i = 0; i < registers.Length; i++)
            {
                registers[i] = area == PointType.InputRegister
                    ? _engine.GetInputRegister(firstAddress + i)
                    : _engine.GetHoldingRegister(firstAddress + i);
            }

            string[] rendered = ValueFormatter.FormatRegisterRun(
                registers, DisplayFormat.ToDisplayFormat(), DisplayFormat.ToByteOrder());

            bool singleWord = ValueFormatter.RegisterWidth(DisplayFormat.ToDisplayFormat()) == 1;

            for (int i = 0; i < registers.Length; i++)
            {
                SimPointViewModel row = VisiblePoints[i];
                row.Value = rendered[i];
                // Classic cells zero-pad plain decimal values to five digits
                // ("40001: <00015>"); every other format brackets the text verbatim.
                row.Text = singleWord && !rendered[i].StartsWith('-')
                    ? ValueFormatter.FormatClassicSimCell(row.DisplayAddress, registers[i])
                    : ValueFormatter.FormatClassicSimRawCell(row.DisplayAddress, rendered[i]);
            }
        }

        // ── Connection ▸ Connect ▸ Port 1…9 (B2) ────────────────────────
        /// <summary>
        ///     Starts the RTU slave on the serial port behind the chosen menu item
        ///     (reference: Connection ▸ Connect ▸ Port N). The engine owns the mutual exclusion
        ///     against the Modbus/TCP host, so switching transports just stops the old one first.
        /// </summary>
        [RelayCommand]
        private async Task ConnectSerialAsync(string portNumber)
        {
            string? portName = ModSimViewModelMapping.ComPortFor(portNumber);
            if (portName is null) return;

            // Same publication the shell does: an unpublished window means every address answers 02.
            _engine.PublishDocuments([RangeForSlave()]);
            await _engine.TryStartSerialAsync(portName);
            NotifyRunningChanged();

            StatusText = _engine.IsRunning
                ? ClassicText.ModSimSerialListening(portName)
                : ClassicText.ModSimSerialFailed(portName);
        }

        /// <summary>Status text for the Connection ▸ Status message box.</summary>
        public string StatusMessage() =>
            IsRunning
                ? ClassicText.ModSimServerListening(_engine.Port)
                : ClassicText.ModSimServerStopped;

        private void FillArea(ObservableCollection<SimPointViewModel> target, PointType area)
        {
            target.Clear();
            for (int i = 0; i < AddressSpace; i++)
            {
                string display = ValueFormatter.FormatClassicAddress(i, area);
                target.Add(new SimPointViewModel
                {
                    Address = i,
                    Area = area,
                    DisplayAddress = display,
                    Value = "0",
                    // Cell text is rendered when the row enters the visible window
                    // (RefreshVisible), not here: materialising five-digit text for all
                    // 9999 rows × 4 areas on every document costs far more than it shows.
                    Text = string.Empty,
                });
            }
        }

        private static void UpdateCellText(SimPointViewModel point)
        {
            // pixel verdict: the
            // original ModSim32 renders "40001:<00000>" — NO space after the colon.
            // The spaced FormatClassic* family is ModScan semantics and stays there.
            if (point.Area.IsBitArea())
            {
                point.Text = ValueFormatter.FormatClassicSimBitCell(point.DisplayAddress, point.Value == "1");
                return;
            }

            // Register areas are repainted by RenderRegisterArea (format-aware).
            point.Text = ValueFormatter.FormatClassicSimRawCell(point.DisplayAddress, point.Value);
        }
    }
}
