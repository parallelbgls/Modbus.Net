using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using ModCommon.Models;
using ModCommon.Services;
using ModScanSharp.ViewModels;
using ModScanSharp.Views;
using ModSimSharp.ViewModels;
using ModSimSharp.Views;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     GUI-2 §2.1 — sharp-side 22-state capture harness.
    ///
    ///     Renders the SAME 22 states the round-4 ref golden captures
    ///     (<c>C:/HermesWorkspace/screenshot/ref/round4/manifest.round4.json</c>)
    ///     through Avalonia headless, writes per-state PNG + a structural snapshot
    ///     manifest, and lets <c>tools/ui-parity/diff.py</c> do the two-channel
    ///     reconciliation. The state episodes mirror the round4 scenario scripts
    ///     — constructed through the probe-confirmed
    ///     <see cref="SmokeUi"/> seams, never through coordinate guesses.
    ///
    ///     Gated: runs ONLY when <c>GUI2_CAPTURE_DIR</c> points at the output
    ///     directory, so ordinary regression runs never write screenshots
    ///     (RED-3: capture is not a build side effect).
    ///
    ///     Geometry basis (round4, 1080p@100% — 4K-era constants are void):
    ///     ref outer 1440x745, ref client 1424x686, Win32 non-client inset
    ///     L8/T51/R8/B8. Headless has NO non-client frame, so the replica window
    ///     is sized to the ref CLIENT (1424x686) and the geometry gate compares
    ///     client to client. Dialog/menu overlay paste positions of the ref side
    ///     are recorded in the snapshot for the pixel channel; the STRUCTURE
    ///     channel is the hard gate (ticket §0.4).
    /// </summary>
    public sealed class SharpCaptureTests
    {
        public const int ClientW = 1424;
        public const int ClientH = 686;

        [AvaloniaFact(Timeout = 600_000)]
        public async Task Capture_22_States()
        {
            string dir = Environment.GetEnvironmentVariable("GUI2_CAPTURE_DIR") ?? string.Empty;
            if (dir.Length == 0)
            {
                // Capture mode off — this file must stay inert in regression runs.
                return;
            }

            SharpCapture cap = new(dir);
            cap.RunAll();
            cap.Finish();

            Assert.Equal(22, cap.States.Count);
            Assert.Empty(cap.Errors);
            await Task.CompletedTask;
        }
    }

    /// <summary>One captured state: PNG bytes + structural snapshot (built by SharpCapture).</summary>
    internal sealed class CapturedState
    {
        public required string Id;
        public byte[]? Png;
        public byte[]? BaseBgra;           // pre-paste client pixels (for image-derived gates)
        public int ClientW;
        public int ClientH;
        public string Title = string.Empty;
        public string? AliasOf;
        public List<Dictionary<string, object?>> Overlays = [];
        public List<Dictionary<string, object?>> Dialogs = [];
        public List<Dictionary<string, object?>> Controls = [];
        public List<Dictionary<string, object?>> Menus = [];
        public Dictionary<string, object?> Checks = [];
        public List<string> Notes = [];
    }

    internal sealed class SharpCapture
    {
        /// <summary>P4: the slave window is a shell — act on its active document / shared engine.</summary>
        private static ModSimSharp.ViewModels.ModSimShellViewModel ShellOf(ModSimSharp.Views.ModSimWindow window) =>
            (ModSimSharp.ViewModels.ModSimShellViewModel)window.DataContext!;

        private static ModSimViewModel ActiveSimDocument(ModSimSharp.Views.ModSimWindow window) =>
            ShellOf(window).ActiveDocument!;

        private readonly string _dir;
        public List<CapturedState> States { get; } = [];
        public List<string> Errors { get; } = [];
        private readonly Dictionary<string, CapturedState> _byId = [];
        private CapturedState? _current;

        public SharpCapture(string dir)
        {
            _dir = dir;
            Directory.CreateDirectory(dir);
        }

        private void Episode(string id, Action body, Action<CapturedState>? post = null)
        {
            _current = new CapturedState { Id = id, ClientW = SharpCaptureTests.ClientW, ClientH = SharpCaptureTests.ClientH };
            try
            {
                body();
            }
            catch (Exception ex)
            {
                _current.Notes.Add("capture_error: " + ex.GetType().Name + ": " + ex.Message);
                Errors.Add(id + ": " + ex.Message);
            }
            post?.Invoke(_current);
            States.Add(_current);
            _byId[id] = _current;
            _current = null;
        }

        public void RunAll()
        {
            // ── ModScan family ───────────────────────────────────────
            Episode("ModScan.a", () =>
            {
                ModScanWindow w = OpenScan();
                SnapshotScanWindow(w);
                CaptureMain(w);
                SmokeUi.CloseModScan(w);
            });

            ModScanWindow? simHost = null;      // shared ModSim server for the connect family
            int connectPort = 0;

            Episode("ModScan.b", () =>
            {
                ModScanWindow w = OpenScan();
                ComboBox combo = PointTypeCombo(w);
                // ref b is the picker at row 0 (round4 spec: CB_SETCURSEL 0,
                // deliberately un-notified — the golden's cursor sits on
                // "01: COIL STATUS"). Set the index the way the replica can;
                // nothing is connected in this episode so the notification
                // cannot leak into a driver switch.
                combo.SelectedIndex = 0;
                SmokeUi.Pump(4);
                combo.Focus();
                SmokeUi.Pump(4);
                combo.IsDropDownOpen = true;
                SmokeUi.Pump(10);
                _current!.Checks["combo_contents"] = combo.Items.Cast<object?>()
                    .Select(ComboItemText).ToList();
                _current.Checks["combo_cursor"] = combo.SelectedIndex;
                _current.Overlays.Add(new Dictionary<string, object?>
                {
                    ["class"] = "ComboPopup",
                    ["items"] = _current.Checks["combo_contents"],
                });
                SnapshotScanWindow(w);
                CaptureMain(w);
                combo.IsDropDownOpen = false;
                SmokeUi.Pump(4);
                SmokeUi.CloseModScan(w);
            });

            Episode("ModScan.c", () =>
            {
                ModScanWindow w = OpenScan();
                RecordPopup(OpenMenuRoot(w, MenuConstants.ModScanConnection), 0);
                SnapshotScanWindow(w);
                CaptureMain(w, includePopups: true);
                CloseMenus(w);
                SmokeUi.CloseModScan(w);
            });

            Episode("ModScan.g", () =>
            {
                ModScanWindow w = OpenScan();
                RecordPopup(OpenMenuRoot(w, MenuConstants.ModScanSetup), 0);
                SnapshotScanWindow(w);
                CaptureMain(w, includePopups: true);
                CloseMenus(w);
                SmokeUi.CloseModScan(w);
            });

            Episode("ModScan.h", () =>
            {
                // ref: Setup ▸ Extended submenu expanded (both layers).
                // Replica: 'Extended' is IsEnabled=False with NO children — record the
                // actual reachability, do not fabricate the submenu (structure gate
                // will flag the gap; that IS the finding).
                ModScanWindow w = OpenScan();
                MenuItem setupRoot = OpenMenuRoot(w, MenuConstants.ModScanSetup);
                RecordPopup(setupRoot, 0);
                MenuItem ext = setupRoot.GetLogicalChildren().OfType<MenuItem>()
                    .Single(m => (string?)m.Header == MenuConstants.SetupExtended);
                _current!.Checks["extended_openable"] = new Dictionary<string, object?>
                {
                    ["is_enabled"] = ext.IsEnabled,
                    ["child_items"] = ext.GetLogicalDescendants().OfType<MenuItem>().Count(),
                };
                SnapshotScanWindow(w);
                CaptureMain(w, includePopups: true);
                CloseMenus(w);
                SmokeUi.CloseModScan(w);
            });

            Episode("ModScan.d", () =>
            {
                ModScanWindow w = OpenScan();
                ConnectionDetailsWindow dlg = OpenConnectionDetails(w);
                // ref d = serial branch defaults: flip the Connect-Using combo to RTU.
                ComboBox usingCombo = PixelAssert.Flatten(dlg).OfType<ComboBox>().First();
                usingCombo.SelectedIndex = 1; // "RTU on Serial Port"
                SmokeUi.Pump(8);
                SnapshotDialog(dlg, w, "ConnectionDetails");
                _current!.Checks["dialog_fields"] = DialogFieldMap(dlg);
                CaptureMain(w, includePopups: true);
                dlg.Close();
                SmokeUi.Pump(6);
                SmokeUi.CloseModScan(w);
            });

            Episode("ModScan.e", () =>
            {
                ModScanWindow w = OpenScan();
                ConnectionDetailsWindow dlg = OpenConnectionDetails(w);
                ComboBox usingCombo = PixelAssert.Flatten(dlg).OfType<ComboBox>().First();
                usingCombo.Focus();
                SmokeUi.Pump(4);
                usingCombo.IsDropDownOpen = true;
                SmokeUi.Pump(10);
                List<string?> items = usingCombo.Items.Cast<object?>().Select(ComboItemText).ToList();
                _current!.Checks["combo_contents"] = items;
                _current.Checks["combo_cursor"] = usingCombo.SelectedIndex;
                _current.Overlays.Add(new Dictionary<string, object?> { ["class"] = "ComboPopup", ["items"] = items });
                SnapshotDialog(dlg, w, "ConnectionDetails");
                CaptureMain(w, includePopups: true);
                usingCombo.IsDropDownOpen = false;
                dlg.Close();
                SmokeUi.Pump(6);
                SmokeUi.CloseModScan(w);
            });

            Episode("ModScan.i", () =>
            {
                // ref i: polling with live data on screen (real loopback ModSim).
                (simHost, connectPort, ModScanWindow scan) = OpenConnectedPair(seed: 4242);
                _ = scan;
                SnapshotScanWindow(simHost);
                CaptureMain(simHost);
            });

            Episode("ModScan.j", () =>
            {
                // ref j: value dialog raised by a double-click in the table
                // (ref build shows 'Write Coil' for the coil area — open_question
                // left for the orchestrator; we record the replica's actual shape).
                ModScanWindow scan = simHost!;
                ModScanViewModel vm = (ModScanViewModel)scan.DataContext!;
                Assert.True(vm.IsConnected, "episode chain: ModScan must still be connected");
                Border cell = FirstCell(scan);
                SmokeUi.DoubleTap(scan, cell);
                ModScanSharp.Views.WriteRegisterWindow dlg = SmokeUi.OwnedDialog<ModScanSharp.Views.WriteRegisterWindow>(scan);
                SnapshotDialog(dlg, scan, "WriteRegister");
                _current!.Checks["dialog_fields"] = DialogFieldMap(dlg);
                CaptureMain(scan, includePopups: true);
            });

            Episode("ModScan.k", () =>
            {
                // ref k: same dialog with 78 typed into the edit the ref build
                // labels 'Node:' (Win32 id 1030) — replica's Node: box.
                ModScanWindow scan = simHost!;
                ModScanViewModel scanVm = (ModScanViewModel)scan.DataContext!;
                ModScanSharp.Views.WriteRegisterWindow dlg = SmokeUi.OwnedDialog<ModScanSharp.Views.WriteRegisterWindow>(scan);
                TextBox node = PixelAssert.Flatten(dlg).OfType<TextBox>().Single(t => t.Name == "NodeBox");
                SmokeUi.TypeInto(dlg, node, "78");
                _current!.Checks["edit_value"] = new Dictionary<string, object?>
                {
                    ["wrote"] = "78",
                    ["readback"] = node.Text,
                    ["node"] = node.Text,
                };
                SnapshotDialog(dlg, scan, "WriteRegister");
                CaptureMain(scan, includePopups: true);
                SmokeUi.Press(dlg, SmokeUi.ButtonByText(dlg, ClassicText.CancelButton));
                Assert.True(SmokeUi.PumpUntil(() => SmokeUi.NoDialogOpen<ModScanSharp.Views.WriteRegisterWindow>(scan)),
                    "Cancel did not dismiss the write dialog");
                SmokeUi.CloseModScan(scan);
                ModSimWindow sim = _simWindow!;
                ModSimViewModel simVm = ActiveSimDocument(sim);
                SmokeUi.CloseModSim(sim);
                SmokeUi.DisposeEngines([
                    () => scanVm.Engine.DisposeAsync().AsTask(),
                    () => simVm.Engine.DisposeAsync().AsTask(),
                ]);
            });

            Episode("ModScan.f", () =>
            {
                // 终裁①: f ≡ a is the TRUE expected
                // outcome — the 1080p text-list form has no selection reversal.
                // Capture the replica's own default state again under the f key.
                ModScanWindow w = OpenScan();
                SnapshotScanWindow(w);
                CaptureMain(w);
                _current!.AliasOf = "ModScan.a";
                _current.Notes.Add("alias_of ModScan.a per 终裁① (f≡a, 1080p text-list form; 4K reversal was a phantom)");
                SmokeUi.CloseModScan(w);
            });

            Episode("ModScan.l", () =>
            {
                // ref l: the same session 20s later (poll counter moved). The i/l
                // pair was already torn down with j/k, so re-run the connect pair
                // and wait for the poll counter to advance (RED-2: ephemeral port).
                (simHost, connectPort, _) = OpenConnectedPair(seed: 4242);
                ModScanWindow scan = simHost;
                ModScanViewModel vm = (ModScanViewModel)scan.DataContext!;
                long baseline = vm.PollCount;
                SmokeUi.PumpUntil(() => vm.PollCount >= baseline + 2, 20_000);
                _current!.Checks["poll_advance"] = new Dictionary<string, object?>
                {
                    ["baseline"] = baseline,
                    ["now"] = vm.PollCount,
                    ["ok"] = vm.PollCount > baseline,
                };
                SnapshotScanWindow(scan);
                CaptureMain(scan);
                SmokeUi.CloseModScan(scan);
                SmokeUi.CloseModSim(_simWindow!);
                SmokeUi.DisposeEngines([
                    () => vm.Engine.DisposeAsync().AsTask(),
                    () => ShellOf(_simWindow!).Engine.DisposeAsync().AsTask(),
                ]);
            });

            Episode("ModScan.m", () =>
            {
                // ref m: closing a dirtied session raises Save-changes box.
                ModScanWindow w = OpenScan();
                ModScanViewModel vm = (ModScanViewModel)w.DataContext!;
                TextBox addr = PixelAssert.Flatten(w).OfType<TextBox>().Single(t => t.Text == "0001");
                SmokeUi.TypeInto(w, addr, "0002");   // poll-definition edit ⇒ dirty
                Assert.True(vm.SessionDirty, "episode precondition: editing the poll def must dirty the session");
                w.Close();                            // re-arms + raises the dialog (async void)
                Assert.True(SmokeUi.PumpUntil(() => w.OwnedWindows.OfType<SaveChangesWindow>().Any()),
                    "dirty close did not raise SaveChangesWindow");
                SaveChangesWindow dlg = w.OwnedWindows.OfType<SaveChangesWindow>().Last();
                SnapshotDialog(dlg, w, "SaveChanges");
                _current!.Checks["prompt"] = dlg.Prompt;
                CaptureMain(w, includePopups: true);
                // Answer with No (ref answered IDNO). Button path — never block.
                SmokeUi.Press(dlg, SmokeUi.ButtonByText(dlg, ClassicText.NoButton));
                Assert.True(SmokeUi.PumpUntil(() => !w.IsVisible || SmokeUi.NoDialogOpen<SaveChangesWindow>(w), 8000),
                    "No did not dismiss the prompt/close the window");
            });

            // ── ModSim family ────────────────────────────────────────
            Episode("ModSim.a", () =>
            {
                ModSimWindow w = OpenSim();
                RecordPopup(OpenMenuRoot(w, MenuConstants.ModSimFile), 0);
                _current!.Checks["mdi_children"] = new Dictionary<string, object?>
                {
                    ["architecture"] = "single-window replica (MDI exception, samples README A12)",
                    ["windows"] = w.OwnedWindows.Count,
                };
                SnapshotSimWindow(w);
                CaptureMain(w, includePopups: true);
                CloseMenus(w);
                SmokeUi.CloseModSim(w);
            });

            Episode("ModSim.b", () =>
            {
                // ref b: new document, initial state — the replica OPENS with its
                // document already present (A12 single-window equivalence).
                ModSimWindow w = OpenSim();
                _current!.Title = w.Title ?? string.Empty;
                _current.Checks["mdi_children"] = new Dictionary<string, object?>
                {
                    ["architecture"] = "single-window replica (MDI exception, samples README A12)",
                    ["note"] = "replica starts with the document content present — no New step exists",
                };
                SnapshotSimWindow(w);
                CaptureMain(w);
                _simWindow = w;   // keep for c/f/g/h/i chain? no — closed below
            });

            // ModSim.c = NOT CONNECTED shown (replica default state), declared
            // duplicate of b. ModSim.f = server listening. g/h/i = write-dialog chain.
            ModSimWindow? chainSim = null;
            ModSimViewModel? chainVm = null;

            Episode("ModSim.c", () =>
            {
                chainSim = OpenSim();
                chainVm = ActiveSimDocument(chainSim);
                TextBlock warn = PixelAssert.Flatten(chainSim).OfType<TextBlock>()
                    .First(t => t.Text == ClassicText.ModSimNotConnectedWarning);
                Assert.True(warn.IsVisible);
                _current!.Checks["not_connected_text"] = new Dictionary<string, object?>
                {
                    ["text"] = warn.Text,
                    ["visible"] = true,
                };
                SnapshotSimWindow(chainSim);
                CaptureMain(chainSim);
                _current.Notes.Add("declared duplicate of ModSim.b on the replica too (same default state; ref round4 duplicate pair b/c/f)");
            });

            Episode("ModSim.d", () =>
            {
                ModSimWindow w = chainSim!;
                MenuItem connRoot = OpenMenuRoot(w, MenuConstants.ModSimConnection);
                // popup1 = Connection top-level rows (Connect / Disconnect / Status);
                // popup0 = the Connect cascade (Port 1..9 + Modbus/TCP Svr). The old
                // filter `m.Parent is Menu` never matched under OpenMenu (the flat
                // logical-descendant list) — that is why connection_top was empty.
                RecordPopup(connRoot, 1);
                MenuItem connect = connRoot.GetLogicalChildren().OfType<MenuItem>()
                    .Single(m => (string?)m.Header == MenuConstants.ModSimConnect);
                RecordPopup(connect, 0);
                _current!.Checks["sub_cascade"] = new Dictionary<string, object?>
                {
                    ["connect_cascade"] = connect.GetLogicalChildren().OfType<MenuItem>()
                        .Select(m => (string?)m.Header).ToList(),
                    ["connection_top"] = connRoot.GetLogicalChildren().OfType<MenuItem>()
                        .Select(m => (string?)m.Header).ToList(),
                };
                SnapshotSimWindow(w);
                CaptureMain(w, includePopups: true);
                CloseMenus(w);
            });

            Episode("ModSim.e", () =>
            {
                // ref e = Connection ▸ Connect ▸ Port 1 opens 'Setup Comm Port 1'
                // (a serial-parameter dialog). The replica has NO such dialog: Port N
                // is a placeholder command. Record the ACTUAL behaviour; the structure
                // gate flags the gap — that is the finding, not something to fake.
                ModSimWindow w = chainSim!;
                IReadOnlyList<MenuItem> conn = SmokeUi.OpenMenu(w, MenuConstants.ModSimConnection);
                MenuItem port1 = conn.Single(m => (string?)m.Header == MenuConstants.ModSimPort1);
                _current!.Checks["port1"] = new Dictionary<string, object?>
                {
                    ["is_enabled"] = port1.IsEnabled,
                    ["has_child_items"] = port1.GetLogicalDescendants().OfType<MenuItem>().Any(),
                };
                SmokeUi.ActivateMenuItem(w, port1);
                _current.Checks["port1_dialog_opened"] = w.OwnedWindows.Count > 0;
                SnapshotSimWindow(w);
                CaptureMain(w, includePopups: true);
                CloseMenus(w);
                _current.Notes.Add("replica Port N = placeholder command (MenuConstants serial cascade); ref golden is a Win32 serial dialog census — deviation, not faked");
            });

            Episode("ModSim.f", () =>
            {
                // ref f = ready listener (round4 golden at 1502 — a harness artifact;
                // RED-2 forbids pinning 502/1502 in tests ⇒ ephemeral port, the
                // LISTEN FACT is the standard, the port number is not).
                ModSimWindow w = chainSim!;
                ModSimViewModel vm = chainVm!;
                int port = ReserveEphemeralPort();
                _ = vm.StartOnPortAsync(port);
                Assert.True(SmokeUi.PumpUntil(() => vm.IsRunning, 10_000), "server never reported running");
                _current!.Checks["netstat_link"] = new Dictionary<string, object?>
                {
                    ["state"] = "LISTEN",
                    ["port"] = port,
                    ["ok"] = TcpListenerPortIsListening(port),
                };
                _current.Checks["port_note"] = "ephemeral (RED-2); ref golden port 1502 is a harness artifact";
                Assert.Contains("LISTENING", vm.StatusText);
                SnapshotSimWindow(w);
                CaptureMain(w);
            });

            Episode("ModSim.g", () =>
            {
                // ref g = Write Register Address=1 Value=5, Auto Simulation 'Enabled'
                // unchecked inside a child dialog (round4 golden shows BOTH #32770).
                // Replica: double-tap opens the dialog; Auto Simulation is a plain
                // push button with NO child dialog — record the actual shape.
                ModSimWindow w = chainSim!;
                ModSimViewModel vm = chainVm!;
                vm.Engine.StopAutoSimulation();
                Border cell = FirstSimCell(w);
                SmokeUi.DoubleTap(w, cell);
                ModSimSharp.Views.WriteRegisterWindow dlg = SmokeUi.OwnedDialog<ModSimSharp.Views.WriteRegisterWindow>(w);
                TextBox addr = PixelAssert.Flatten(dlg).OfType<TextBox>().Single(t => t.Name == "AddressBox");
                TextBox val = PixelAssert.Flatten(dlg).OfType<TextBox>().Single(t => t.Name == "ValueBox");
                SmokeUi.TypeInto(dlg, addr, "1");
                SmokeUi.TypeInto(dlg, val, "5");
                _current!.Checks["dialog_fields"] = new Dictionary<string, object?>
                {
                    ["address"] = addr.Text,
                    ["value"] = val.Text,
                };
                _current.Checks["check_state"] = new Dictionary<string, object?>
                {
                    ["target"] = "Enabled checkbox inside 'Auto Simulation' child dialog",
                    ["child_dialog_exists"] = false,
                    ["autosim_running"] = vm.Engine.IsAutoSimulating,
                    ["equals"] = vm.Engine.IsAutoSimulating ? 1 : 0,
                };
                SnapshotDialog(dlg, w, "WriteRegister");
                CaptureMain(w, includePopups: true);
            });

            Episode("ModSim.h", () =>
            {
                // ref h = same dialog, Value=75, 'Enabled' CHECKED (2 modals in golden).
                ModSimWindow w = chainSim!;
                ModSimViewModel vm = chainVm!;
                ModSimSharp.Views.WriteRegisterWindow dlg = SmokeUi.OwnedDialog<ModSimSharp.Views.WriteRegisterWindow>(w);
                TextBox val = PixelAssert.Flatten(dlg).OfType<TextBox>().Single(t => t.Name == "ValueBox");
                SmokeUi.TypeInto(dlg, val, "75");
                // Enable auto-simulation through the replica's only affordance:
                // clicking 'Auto Simulation' closes the dialog and toggles the timer.
                SmokeUi.Press(dlg, SmokeUi.ButtonByText(dlg, ClassicText.AutoSimulationButton));
                Assert.True(SmokeUi.PumpUntil(() => vm.Engine.IsAutoSimulating, 8000),
                    "Auto Simulation click never armed the timer");
                _current!.Checks["edit_value"] = new Dictionary<string, object?>
                {
                    ["value_before_click"] = "75",
                    ["dialog_still_open_after_autosim"] = w.OwnedWindows.OfType<ModSimSharp.Views.WriteRegisterWindow>().Any(),
                };
                _current.Checks["check_state"] = new Dictionary<string, object?>
                {
                    ["equals"] = 1,
                    ["autosim_running"] = true,
                    ["child_dialog_exists"] = false,
                };
                SnapshotSimWindow(w);
                CaptureMain(w);
                vm.Engine.StopAutoSimulation();
                SmokeUi.Pump(4);
            });

            Episode("ModSim.i", () =>
            {
                // ref i = after &Update the first table row is non-zero.
                ModSimWindow w = chainSim!;
                ModSimViewModel vm = chainVm!;
                ushort before = vm.Engine.GetHoldingRegister(0);
                Border cell = FirstSimCell(w);
                SmokeUi.DoubleTap(w, cell);
                ModSimSharp.Views.WriteRegisterWindow dlg = SmokeUi.OwnedDialog<ModSimSharp.Views.WriteRegisterWindow>(w);
                TextBox val = PixelAssert.Flatten(dlg).OfType<TextBox>().Single(t => t.Name == "ValueBox");
                SmokeUi.TypeInto(dlg, val, "1234");
                SmokeUi.Press(dlg, SmokeUi.ButtonByText(dlg, ClassicText.UpdateButton));
                Assert.True(SmokeUi.PumpUntil(() => SmokeUi.NoDialogOpen<ModSimSharp.Views.WriteRegisterWindow>(w)),
                    "Update did not close the dialog");
                Assert.True(SmokeUi.PumpUntil(() => vm.Engine.GetHoldingRegister(0) == 1234, 8000),
                    "write-back never reached the DataStore");
                _current!.Checks["dialog_gone"] = true;
                _current.Checks["first_row_writeback"] = new Dictionary<string, object?>
                {
                    ["before"] = before,
                    ["after"] = vm.Engine.GetHoldingRegister(0),
                    ["ok"] = vm.Engine.GetHoldingRegister(0) != 0,
                };
                SnapshotSimWindow(w);
                CaptureMain(w);
                SmokeUi.CloseModSim(w);
                SmokeUi.DisposeEngines([() => vm.Engine.DisposeAsync().AsTask()]);
                chainSim = null;
            });

            _byId["ModScan.i"].Notes.Add("paired with ModScan.l (poll advance)");
        }

        public void Finish()
        {
            // Cross-state image-derived evidence stays in the tool (diff.py); the
            // manifest carries bytes-derived shas so diff can compare without
            // re-implementing hashing policy decisions.
            foreach (CapturedState s in States)
            {
                s.Checks["sha256"] = s.Png is null ? null : Convert.ToHexString(SHA256.HashData(s.Png)).ToLowerInvariant();
            }

            Dictionary<string, object?> statesJson = new Dictionary<string, object?>();
            foreach (CapturedState s in States)
            {
                string pngName = s.Id + ".png";
                if (s.Png is not null)
                {
                    File.WriteAllBytes(Path.Combine(_dir, pngName), s.Png);
                }

                statesJson[s.Id] = new Dictionary<string, object?>
                {
                    ["png"] = Path.Combine(_dir, pngName).Replace('\\', '/'),
                    ["png_name"] = pngName,
                    ["client_size"] = new List<object?> { s.ClientW, s.ClientH },
                    ["outer_size"] = new List<object?> { s.ClientW + 16, s.ClientH + 59 },   // + measured round4 Win32 frame (L8/R8, T51+B8)
                    ["outer_size_source"] = "derived: client + round4 non-client inset (8,51,8,8) — headless has no frame",
                    ["title"] = s.Title,
                    ["alias_of"] = s.AliasOf,
                    ["overlays"] = s.Overlays,
                    ["dialogs"] = s.Dialogs,
                    ["controls"] = s.Controls,
                    ["menus"] = s.Menus,
                    ["checks"] = s.Checks,
                    ["notes"] = s.Notes,
                };
            }

            Dictionary<string, object?> doc = new Dictionary<string, object?>
            {
                ["schema"] = "sharp-2026-10-12.1",
                ["generated"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                ["env_lock"] = new Dictionary<string, object?>
                {
                    ["capture_mode"] = "avalonia-headless-client",
                    ["scale"] = 1.0,
                    ["target_client"] = new List<object?> { SharpCaptureTests.ClientW, SharpCaptureTests.ClientH },
                    ["ref_basis"] = "round4 (1080p@100%), 4K-era constants VOID per t_3e6f2b84 终裁",
                },
                ["errors"] = Errors,
                ["states_total"] = States.Count,
                ["states"] = statesJson,
            };
            File.WriteAllText(Path.Combine(_dir, "manifest.json"),
                JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true }));
        }

        // ── window plumbing ─────────────────────────────────────────
        private ModSimWindow? _simWindow;

        private static ModScanWindow OpenScan()
        {
            ModScanWindow w = ScopedWindows.NewModScanWindow();
            w.Width = SharpCaptureTests.ClientW;
            w.Height = SharpCaptureTests.ClientH;
            UiWindow.Show(w);
            SmokeUi.Pump(10);
            return w;
        }

        private ModSimWindow OpenSim()
        {
            ModSimWindow w = new ModSimWindow { Width = SharpCaptureTests.ClientW, Height = SharpCaptureTests.ClientH };
            UiWindow.Show(w);
            SmokeUi.Pump(10);
            _simWindow = w;
            return w;
        }

        private ModScanWindow _scanWindowForChain = null!;

        private (ModScanWindow, int, ModScanWindow) OpenConnectedPair(ushort seed)
        {
            ModSimWindow sim = OpenSim();
            ModSimViewModel simVm = ActiveSimDocument(sim);
            simVm.Engine.SetHoldingRegister(0, seed);

            ModScanWindow scan = OpenScan();
            ModScanViewModel scanVm = (ModScanViewModel)scan.DataContext!;

            int port = ReserveEphemeralPort();
            _ = simVm.StartOnPortAsync(port);
            Assert.True(SmokeUi.PumpUntil(() => simVm.IsRunning, 10_000), "modsim server never started");

            scanVm.Host = "127.0.0.1";
            scanVm.PortText = port.ToString(CultureInfo.InvariantCulture);
            scanVm.UseTcp = true;
            _ = scanVm.ConnectCommand.ExecuteAsync(null);
            Assert.True(SmokeUi.PumpUntil(() => scanVm.IsConnected && scanVm.IsPolling, 15_000),
                $"connect/poll never settled (err='{scanVm.LastError}')");
            Assert.True(SmokeUi.PumpUntil(() => scanVm.Points[0].Value == seed.ToString(), 15_000),
                "seeded value never reached the grid");

            _scanWindowForChain = scan;
            _current!.Checks["netstat_link"] = new Dictionary<string, object?>
            {
                ["state"] = "ESTABLISHED",
                ["port"] = port,
                ["ok"] = scanVm.IsConnected && TcpListenerPortIsListening(port),
            };
            _current.Checks["polling"] = new Dictionary<string, object?>
            {
                ["polls"] = scanVm.PollCount,
                ["first_cell"] = scanVm.Points[0].Text,
            };
            _current.Checks["port_note"] = "ephemeral (RED-2)";
            _simWindow = sim;
            return (scan, port, scan);
        }

        private ConnectionDetailsWindow OpenConnectionDetails(ModScanWindow w)
        {
            MenuItem connect = SmokeUi.OpenMenu(w, MenuConstants.ModScanConnection)
                .Single(m => (string?)m.Header == MenuConstants.ConnectionConnect);
            SmokeUi.ActivateMenuItem(w, connect);
            ConnectionDetailsWindow dlg = SmokeUi.OwnedDialog<ConnectionDetailsWindow>(w);
            return dlg;
        }

        private static ComboBox PointTypeCombo(ModScanWindow w) =>
            PixelAssert.Flatten(w).OfType<ComboBox>().Single(c => c.Items.Count == 4);

        private static Border FirstCell(ModScanWindow w) =>
            PixelAssert.Flatten(w).OfType<Border>().First(b => b.DataContext is DataPointViewModel);

        private static Border FirstSimCell(ModSimWindow w) =>
            PixelAssert.Flatten(w).OfType<Border>().First(b => b.DataContext is SimPointViewModel);

        private static int ReserveEphemeralPort()
        {
            TcpListener l = new(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }

        private static bool TcpListenerPortIsListening(int port) =>
            IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(ep => ep.Port == port);

        // ── snapshot plumbing ───────────────────────────────────────
        /// <summary>
        ///     Open a top-level menu and hand back the ROOT MenuItem so episodes can
        ///     record one popup layer at a time (see RecordPopup(MenuItem, int)).
        ///     Mirrors SmokeUi.OpenMenu's press seam; the flat logical-descendant list
        ///     that OpenMenu returns is what over-counted cascades before.
        /// </summary>
        private static MenuItem OpenMenuRoot(Window w, string header)
        {
            MenuItem root = SmokeUi.TopMenus(w).Single(m =>
                string.Equals(m.Header as string, header, StringComparison.Ordinal));
            SmokeUi.Press(w, root);
            Assert.True(root.IsSubMenuOpen, $"menu '{header}' did not open under a real press");
            SmokeUi.Pump(6);
            return root;
        }

        /// <summary>
        ///     Record ONE popup layer: the DIRECT MenuItem children of `root`
        ///     (Separators are not MenuItems and drop out naturally). Win32 menu
        ///     censuses count the visible rows of one popup, so the logical-tree
        ///     descendants (which include cascade grandchildren) must NOT be
        ///     recorded flat — review round-1 kind-account finding.
        /// </summary>
        private void RecordPopup(MenuItem root, int popupIndex)
        {
            foreach (MenuItem m in root.GetLogicalChildren().OfType<MenuItem>())
            {
                _current!.Menus.Add(new Dictionary<string, object?>
                {
                    ["text"] = (string?)m.Header,
                    ["popup"] = popupIndex,
                    ["enabled"] = m.IsEnabled,
                    ["checked"] = m.IsChecked,
                    ["has_cascade"] = m.GetLogicalChildren().OfType<MenuItem>().Any(),
                });
            }
        }

        private void RecordPopup(IEnumerable<MenuItem> items, int popupIndex)
        {
            foreach (MenuItem m in items)
            {
                _current!.Menus.Add(new Dictionary<string, object?>
                {
                    ["text"] = (string?)m.Header,
                    ["popup"] = popupIndex,
                    ["enabled"] = m.IsEnabled,
                    ["checked"] = m.IsChecked,
                });
            }
        }

        private static void CloseMenus(Window w)
        {
            foreach (MenuItem top in SmokeUi.TopMenus(w))
            {
                if (top.IsSubMenuOpen)
                {
                    top.IsSubMenuOpen = false;
                }
            }
            SmokeUi.Pump(6);
        }

        private void SnapshotScanWindow(ModScanWindow w)
        {
            _current!.Title = w.Title ?? string.Empty;
            _current.Checks["doc_field"] = new Dictionary<string, object?>
            {
                ["name"] = "address",
                ["actual"] = ((ModScanViewModel)w.DataContext!).AddressText,
            };
            _current.Controls.AddRange(SnapshotControls(w));
        }

        private void SnapshotSimWindow(ModSimWindow w)
        {
            _current!.Title = w.Title ?? string.Empty;
            ModSimViewModel vm = ActiveSimDocument(w);
            _current.Checks["doc_field"] = new Dictionary<string, object?>
            {
                ["name"] = "address",
                ["actual"] = vm.AddressText,
            };
            _current.Checks["first_row"] = vm.VisiblePoints.FirstOrDefault()?.Text;
            _current.Controls.AddRange(SnapshotControls(w));
        }

        private void SnapshotDialog(Window dlg, Window owner, string logicalName)
        {
            _current!.Dialogs.Add(new Dictionary<string, object?>
            {
                ["title"] = dlg.Title,
                ["cls"] = dlg.GetType().Name,
                ["logical"] = logicalName,
                ["client_size"] = new List<object?> { (int)dlg.Bounds.Width, (int)dlg.Bounds.Height },
                ["position"] = new List<object?> { dlg.Position.X, dlg.Position.Y },
            });
            _current.Overlays.Add(new Dictionary<string, object?>
            {
                ["class"] = "DialogWindow",
                ["title"] = dlg.Title,
                ["logical"] = logicalName,
            });
            _current.Controls.AddRange(SnapshotControls(dlg));
        }

        /// <summary>
        ///     ComboBox item text, resolved the way a Win32 CB_GETLBTEXT read works.
        ///     🔴 A ComboBoxItem's own ToString() is the type name
        ///     ("Avalonia.Controls.ComboBoxItem") — the label lives on its Content,
        ///     so the raw projection poisoned every declarative-items combo in the
        ///     sharp manifest (review round-1 finding, 10 sites). String-backed
        ///     ItemsSource (e.g. PointTypes) is unaffected, which is why ModScan.b
        ///     looked fine while ModScan.d/e did not.
        /// </summary>
        private static string? ComboItemText(object? item) => item switch
        {
            null => null,
            ComboBoxItem cbItem => cbItem.Content?.ToString(),
            _ => item.ToString(),
        };

        private static IEnumerable<Dictionary<string, object?>> SnapshotControls(Control root)
        {
            foreach (Control c in PixelAssert.Flatten(root))
            {
                switch (c)
                {
                    case TextBox tb:
                        yield return new Dictionary<string, object?> { ["cls"] = "Edit", ["name"] = tb.Name, ["text"] = tb.Text, ["enabled"] = tb.IsEnabled };
                        break;
                    case ComboBox cb:
                        yield return new Dictionary<string, object?>
                        {
                            ["cls"] = "ComboBox", ["name"] = cb.Name,
                            ["items"] = cb.Items.Cast<object?>().Select(ComboItemText).ToList(),
                            ["index"] = cb.SelectedIndex, ["enabled"] = cb.IsEnabled,
                        };
                        break;
                    case Button btn:
                        yield return new Dictionary<string, object?> { ["cls"] = "Button", ["name"] = btn.Name, ["text"] = btn.Content as string, ["enabled"] = btn.IsEnabled };
                        break;
                    case TextBlock tblk when !string.IsNullOrEmpty(tblk.Text):
                        yield return new Dictionary<string, object?> { ["cls"] = "Static", ["name"] = tblk.Name, ["text"] = tblk.Text };
                        break;
                }
            }
        }

        private static Dictionary<string, object?> DialogFieldMap(Window dlg)
        {
            Dictionary<string, object?> map = [];
            foreach (Control c in PixelAssert.Flatten(dlg))
            {
                switch (c)
                {
                    case TextBox tb when tb.Name?.Length > 0:
                        map[tb.Name!] = tb.Text;
                        break;
                    case ComboBox cb when cb.Name?.Length > 0:
                        map[cb.Name!] = new Dictionary<string, object?>
                        {
                            ["items"] = cb.Items.Cast<object?>().Select(ComboItemText).ToList(),
                            ["index"] = cb.SelectedIndex,
                        };
                        break;
                }
            }
            // unnamed combo = Connect Using (ConnectionDetails): first ComboBox in tree order
            ComboBox? first = PixelAssert.Flatten(dlg).OfType<ComboBox>().FirstOrDefault();
            if (first is not null)
            {
                map["using_combo"] = new Dictionary<string, object?>
                {
                    ["items"] = first.Items.Cast<object?>().Select(ComboItemText).ToList(),
                    ["index"] = first.SelectedIndex,
                };
            }
            return map;
        }

        // ── capture + composite ─────────────────────────────────────
        // NOTE (probe finding): in Avalonia 11.2 light-dismiss popups (menus, combo
        // dropdowns) live in a SEPARATE popup top-level — PixelAssert.Capture(window)
        // draws the window's own composition visual only, so popup PIXELS are not in
        // the frame. Popup STATE is nevertheless observable and is recorded via
        // OverlayClasses (what the parity structure channel grades); owned DIALOGS are
        // separate TopLevels and ARE pasted into the composite below.
        private void CaptureMain(Window w, bool includePopups = false)
        {
            WriteableBitmap frame = PixelAssert.Capture(w);
            byte[] bgra = PixelAssert.ToBgra(frame);
            int fw = frame.PixelSize.Width, fh = frame.PixelSize.Height;
            _current!.ClientW = fw;
            _current!.ClientH = fh;
            _current.BaseBgra = (byte[])bgra.Clone();

            if (includePopups)
            {
                // Overlay classes for the structure channel: any open menu popup or
                // combo dropdown right now ⇒ Win32-equivalent '#32768'/'ComboLBox'.
                _current.Overlays.AddRange(OverlayClasses(w));

                // Owned dialog TopLevels: capture + paste at the client offset.
                // Headless dialog placement is NOT native, so paste_rect is recorded
                // and the pixel channel must mask dialog regions per dialog instead
                // of trusting composited coordinates.
                foreach (Window d in w.OwnedWindows.OfType<Window>().Where(x => x.IsVisible))
                {
                    WriteableBitmap dbmp = PixelAssert.Capture(d);
                    byte[] dBgra = PixelAssert.ToBgra(dbmp);
                    int px = Math.Max(0, (int)(d.Position.X - w.Position.X));
                    int py = Math.Max(0, (int)(d.Position.Y - w.Position.Y));
                    PasteBitmap(dBgra, dbmp.PixelSize.Width, dbmp.PixelSize.Height, bgra, fw, fh, px, py);
                    _current.Dialogs.Find(x => Equals(x["title"], d.Title))?["paste_rect"] =
                        new List<object?> { px, py, dbmp.PixelSize.Width, dbmp.PixelSize.Height };
                }
            }

            _current.Png = PngFromBgra(bgra, fw, fh);
        }

        /// <summary>
        ///     Which popup surfaces are open right now, expressed in the ref side's
        ///     Win32 window-class vocabulary (#32768 menu, ComboLBox dropdown) so the
        ///     parity structure channel can compare overlay counts directly.
        /// </summary>
        private static List<Dictionary<string, object?>> OverlayClasses(Window w)
        {
            List<Dictionary<string, object?>> list = new List<Dictionary<string, object?>>();
            foreach (Menu menu in PixelAssert.Flatten(w).OfType<Menu>())
            {
                foreach (MenuItem top in menu.Items.OfType<MenuItem>())
                {
                    if (top.IsSubMenuOpen)
                    {
                        list.Add(new Dictionary<string, object?> { ["class"] = "#32768", ["owner"] = (string?)top.Header });
                    }
                }
            }

            foreach (ComboBox cb in PixelAssert.Flatten(w).OfType<ComboBox>())
            {
                if (cb.IsDropDownOpen)
                {
                    list.Add(new Dictionary<string, object?> { ["class"] = "ComboLBox", ["owner"] = cb.Name });
                }
            }

            return list;
        }

        private static void PasteBitmap(byte[] src, int sw, int sh, byte[] dst, int dw, int dh, int x, int y)
        {
            for (int row = 0; row < sh && y + row < dh; row++)
            {
                int dRow = ((y + row) * dw + x) * 4;
                int sRow = row * sw * 4;
                int bytes = Math.Min(sw * 4, (dw - x) * 4);
                if (bytes <= 0 || x >= dw)
                {
                    continue;
                }
                Array.Copy(src, sRow, dst, dRow, bytes);
            }
        }

        // ── minimal PNG writer (BGRA→RGBA, filter 0, .NET ZLibStream) ──
        private static byte[] PngFromBgra(byte[] bgra, int w, int h)
        {
            using MemoryStream ms = new MemoryStream();
            ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
            byte[] ihdr = [(byte)(w >> 24), (byte)(w >> 16), (byte)(w >> 8), (byte)w,
                           (byte)(h >> 24), (byte)(h >> 16), (byte)(h >> 8), (byte)h,
                           8, 6, 0, 0, 0];
            WriteChunk(ms, "IHDR", ihdr);

            byte[] raw = new byte[h * (w * 4 + 1)];
            for (int y = 0; y < h; y++)
            {
                int sRow = y * w * 4;
                int dRow = y * (w * 4 + 1) + 1; // leading filter byte stays 0
                for (int x = 0; x < w; x++)
                {
                    raw[dRow + x * 4 + 0] = bgra[sRow + x * 4 + 2]; // R
                    raw[dRow + x * 4 + 1] = bgra[sRow + x * 4 + 1]; // G
                    raw[dRow + x * 4 + 2] = bgra[sRow + x * 4 + 0]; // B
                    raw[dRow + x * 4 + 3] = bgra[sRow + x * 4 + 3]; // A
                }
            }
            using (ZLibStream z = new ZLibStream(new MemoryStream(), CompressionLevel.Optimal, true))
            {
                // writing into a sink memory stream so Dispose doesn't close it
            }
            MemoryStream comp = new MemoryStream();
            using (ZLibStream z = new ZLibStream(comp, CompressionLevel.Optimal, leaveOpen: true))
            {
                z.Write(raw, 0, raw.Length);
            }
            WriteChunk(ms, "IDAT", comp.ToArray());
            WriteChunk(ms, "IEND", []);
            return ms.ToArray();
        }

        private static void WriteChunk(Stream s, string type, byte[] data)
        {
            byte[] len = [(byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length];
            s.Write(len);
            byte[] t = System.Text.Encoding.ASCII.GetBytes(type);
            s.Write(t);
            s.Write(data);
            uint crc = Crc32(t.Concat(data).ToArray());
            s.Write([(byte)(crc >> 24), (byte)(crc >> 16), (byte)(crc >> 8), (byte)crc]);
        }

        private static readonly uint[] CrcTable = CreateCrcTable();

        private static uint[] CreateCrcTable()
        {
            uint[] table = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                {
                    c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
                }
                table[n] = c;
            }
            return table;
        }

        private static uint Crc32(byte[] bytes)
        {
            uint c = 0xFFFFFFFF;
            foreach (byte b in bytes)
            {
                c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
            }
            return c ^ 0xFFFFFFFF;
        }
    }
}
