using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using ModCommon.Models;
using ModCommon.Services;
using ModCommon.ViewModels;
using ModScanSharp.ViewModels;
using ModScanSharp.Views;
using ModSimSharp.ViewModels;
using ModSimSharp.Views;

// Both apps declare a WriteRegisterWindow of the same shape; alias the ModScan
// one so every reference stays unambiguous (bare name = CS0104 otherwise).
using WriteRegisterWindow = ModScanSharp.Views.WriteRegisterWindow;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     Window-level behavioural smoke regression for ModScanSharp /
    ///     ModSimSharp — 选型 = Avalonia Headless.
    ///
    ///     WHY THIS SUITE EXISTS: the pixel-standard suites
    ///     (*WindowStandardTests.cs) prove geometry and typography, and the
    ///     ViewModel/engine unit suites prove logic — but three real, shipped
    ///     defects in this repo all lived in the WINDOW layer, between those
    ///     two surfaces, where neither could see them. Each fix commit is the
    ///     first-hand evidence this suite guards:
    ///     <list type="number">
    ///         <item><c>a667c4c</c> — the windows never set DataContext, so every
    ///         DataContext-guarded handler (Connection ▸ Connect, double-tap
    ///         write, …) silently no-op'd while all VM tests stayed green.
    ///         Guarded by the DataContext-wired tests and every dialog test
    ///         below — they assert through the live UI tree, not a VM instance.</item>
    ///         <item><c>23a1fd4</c> — a DataTemplate with a cast binding crashed
    ///         the app at startup (Avalonia compiles XAML deferred, so only a
    ///         real Show() catches it). Guarded by the show-and-render tests
    ///         plus the toolbar-card press test — that card's
    ///         Window-ancestor command binding is the exact line that broke.</item>
    ///         <item><c>52fa2b9</c> — XAML <c>CommandParameter="1"</c> arrives as
    ///         a STRING; the then-<c>RelayCommand&lt;int&gt;</c> threw on Connect.
    ///         Guarded by the Port-1 placeholder test, which activates the item
    ///         through the routed Click pipeline — the same conversion a user
    ///         click drives.</item>
    ///     </list>
    ///
    ///     Honest boundary (the accepted cost of D-1=A): this suite walks the
    ///     Avalonia UI tree inside the headless platform (UseWin32 font stack +
    ///     UseSkia + UseHeadless, see UiTestApp.cs). Window-manager behaviour,
    ///     OS-level mouse tracking and real DPI are NOT covered; the modal
    ///     dialog loop is driven by dispatcher pumping, not a message pump.
    ///     See docs/ui-automation-conventions.md.
    ///
    ///     Conventions: no pixel-standard asserts (those live in
    ///     *WindowStandardTests.cs); never block the UI thread on awaitables
    ///     (see WindowSmokeHarness.cs for the probe-confirmed seams); every
    ///     test tears down windows first, then engines, so a hang in one test
    ///     cannot poison the host for the whole collection.
    /// </summary>
    public class WindowSmokeTests
    {
        // ── 1. 启动冒烟：两应用 Show 不崩、渲染出真帧 ──────────────────

        /// <summary>
        ///     ModScan: constructing and showing the window must load its XAML,
        ///     wire the DataContext through the real constructor path, lay out,
        ///     materialise all 100 data cells from the DataTemplate and the
        ///     eight numbered toolbar cards, and render a non-black frame. A
        ///     template/type-resolution crash (23a1fd4 class) fails here before
        ///     any assertion can even run — that IS the point.
        /// </summary>
        [AvaloniaFact]
        public void ModScan_WindowShows_DataContextWired_AndRenders()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                ModScanViewModel vm = ActiveDocumentOf(window);
                Assert.True(window.IsLoaded, "window never presented");
                Assert.True(window.Bounds.Width > 100 && window.Bounds.Height > 100,
                    $"window bounds = {window.Bounds}");

                List<Control> controls = PixelAssert.Flatten(window).ToList();
                Assert.Contains(controls, c => c is Menu);

                // The six classic top-level menus (File/Connection/Setup/View/Window/Help).
                Assert.Equal(6, SmokeUi.TopMenus(window).Count);

                // DataTemplate realised: one bordered cell per poll row, all 100.
                int cells = controls.OfType<Border>().Count(b => b.DataContext is DataPointViewModel);
                Assert.Equal(100, vm.Points.Count);
                Assert.Equal(vm.Points.Count, cells);

                // §2 row 2: the eight display-format toggles (Binary … Double(LSRF))
                // realized from the toolbar DataTemplate with a Window-ancestor binding.
                List<Button> formatToggles = controls.OfType<Button>()
                    .Where(b => b.Content is string s && MenuConstants.ToolbarFormatLabels.Contains(s))
                    .ToList();
                Assert.Equal(MenuConstants.ToolbarRow2ButtonCount, formatToggles.Count);

                // Offscreen frame proves the render pass ran (menubar ink, not
                // a black box) — a broken template leaves nothing to draw.
                using WriteableBitmap frame = PixelAssert.Capture(window);
                Assert.True(frame.PixelSize.Width > 100 && frame.PixelSize.Height > 100);
                (int r, int g, int b) = PixelAssert.DominantColor(
                    PixelAssert.ToBgra(frame), frame.PixelSize.Width,
                    0, 0, frame.PixelSize.Width - 1, 10);
                Assert.True(r + g + b > 30, $"menubar band renders near-black: ({r},{g},{b})");
            }
            finally
            {
                SmokeUi.CloseModScan(window);
            }
        }

        /// <summary>ModSim twin of the startup smoke.</summary>
        [AvaloniaFact]
        public void ModSim_WindowShows_DataContextWired_AndRenders()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                // P4: the window's DataContext is the slave shell; act on the active document.
                ModSimViewModel vm = ActiveSimDocumentOf(window);
                Assert.True(window.IsLoaded, "window never presented");

                // Five top-level menus (File/Connection/Display/Window/Help).
                Assert.Equal(5, SmokeUi.TopMenus(window).Count);
                // P4: the four areas model the whole 0..9998 address space; what the grid
                // SHOWS stays the config row's slice (default Length 100).
                Assert.Equal(9999, vm.HoldingRegisters.Count);
                Assert.Equal(100, vm.VisiblePoints.Count);

                List<Control> controls = PixelAssert.Flatten(window).ToList();
                int cells = controls.OfType<Border>().Count(b => b.DataContext is SimPointViewModel);
                Assert.True(cells > 0, "no data cells materialised from the DataTemplate");

                using WriteableBitmap frame = PixelAssert.Capture(window);
                Assert.True(frame.PixelSize.Width > 100 && frame.PixelSize.Height > 100);
            }
            finally
            {
                SmokeUi.CloseModSim(window);
            }
        }

        // ── 2. a667c4c 守护：DataContext 真正接通到命令/绑定 ───────────

        /// <summary>
        ///     a667c4c regression at window level: the Connection menu items
        ///     bind IsEnabled through DataContext to the VM state machine. An
        ///     unwired DataContext leaves the bindings unresolved, so prove
        ///     BOTH directions through the live UI tree.
        /// </summary>
        [AvaloniaFact]
        public void ModScan_DataContextIsWiredAndMenuBindingsResolve()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                ModScanViewModel vm = ActiveDocumentOf(window);

                MenuItem connect = SmokeUi.MenuItemByHeader(window, MenuConstants.ConnectionConnect);
                MenuItem quickConnect = SmokeUi.MenuItemByHeader(window, MenuConstants.ConnectionQuickConnect);
                MenuItem disconnect = SmokeUi.MenuItemByHeader(window, MenuConstants.ConnectionDisconnect);

                Assert.True(connect.IsEnabled, "Connect must be enabled while disconnected");
                Assert.True(quickConnect.IsEnabled, "QuickConnect must be enabled while disconnected");
                Assert.False(disconnect.IsEnabled, "Disconnect must be disabled while disconnected");

                vm.IsConnected = true;
                SmokeUi.Pump(6);
                Assert.False(connect.IsEnabled, "Connect must disable when connected");
                Assert.False(quickConnect.IsEnabled, "QuickConnect must disable when connected");
                Assert.True(disconnect.IsEnabled, "Disconnect must enable when connected");

                vm.IsConnected = false;
                SmokeUi.Pump(6);
                Assert.True(connect.IsEnabled, "Connect must re-enable after disconnect");
            }
            finally
            {
                SmokeUi.CloseModScan(window);
            }
        }

        // ── 3. 52fa2b9 守护：XAML CommandParameter 类型转换 ────────────

        /// <summary>
        ///     52fa2b9 guard at the real seam: the "Port 9" MenuItem must carry a usable Command and
        ///     a string CommandParameter, and running it must report the outcome in the status bar.
        ///     A parameter type mismatch (XAML string vs a value-typed RelayCommand) fails LOUDLY
        ///     here instead of no-op'ing above the VM tests' reach.
        ///     <para>
        ///         Port 9 maps to COM9 which this machine does not have: the command must still run
        ///         and report the failure (reference behaviour). Asserting that also keeps the smoke
        ///         run off any physical COM port.
        ///     </para>
        ///     <para>
        ///         The command is invoked through its binding rather than by raising Click: MenuItem's
        ///         command execution is a class-level handler and the async command's continuation
        ///         would race the harness pump. Binding-level assertions (Command non-null, parameter
        ///         is the XAML string) are what the original defect broke, so they are spelled out.
        ///     </para>
        /// </summary>
        [AvaloniaFact]
        public void ModSim_SerialPortMenuItemCarriesStringParameterAndReports()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                ModSimSharp.ViewModels.ModSimShellViewModel shell =
                    Assert.IsType<ModSimSharp.ViewModels.ModSimShellViewModel>(window.DataContext);
                MenuItem port9 = SmokeUi.MenuItemByHeader(window, MenuConstants.ModSimConnect, MenuConstants.ModSimPort9);

                Assert.NotNull(port9.Command);
                Assert.Equal("9", port9.CommandParameter as string);

                port9.Command!.Execute(port9.CommandParameter);

                bool reported = SmokeUi.PumpUntil(() =>
                    shell.StatusText.Contains("COM9", StringComparison.Ordinal));

                Assert.True(reported, $"status stayed at '{shell.StatusText}'");
                Assert.False(shell.IsRunning);
            }
            finally
            {
                SmokeUi.CloseModSim(window);
            }
        }

        // ── 4. 23a1fd4 守护：DataTemplate 内 Window 祖先绑定可执行 ─────

        /// <summary>
        ///     The toolbar cards live inside a DataTemplate and bind their
        ///     Command via {Binding DataContext.SelectToolbarPointTypeCommand,
        ///     RelativeSource AncestorType=Window} — the construct 23a1fd4
        ///     fixed. A REAL pointer press (buttons ignore synthetic Click
        ///     raises — probe finding, see harness) must drive the command: the
        ///     row-2 toggle "Hex" switches the display format to Hex.
        /// </summary>
        [AvaloniaFact]
        public void ModScan_ToolbarFormatPress_SwitchesDisplayFormat()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                ModScanViewModel vm = ActiveDocumentOf(window);
                Assert.Equal(DisplayFormat.Decimal, vm.DisplayFormat);   // classic default

                Button hexToggle = PixelAssert.Flatten(window).OfType<Button>()
                    .Single(b => b.Content is string label && label == "Hex");
                SmokeUi.Press(window, hexToggle);

                Assert.Equal(DisplayFormat.Hex, vm.DisplayFormat);       // command executed
                Assert.Equal(100, vm.Points.Count);
            }
            finally
            {
                SmokeUi.CloseModScan(window);
            }
        }

        // ── 4b. Connection ▸ Auto-Start 四项接线（P5） ──────────────────

        /// <summary>
        ///     P5: the Auto-Start cascade is no longer a grey placeholder — Enable reflects
        ///     and toggles the persisted state, Disable clears it, and Save Config / Restore
        ///     Now carry live commands. Enable / Restore Now need a file picker; with none
        ///     injected they must report "no configuration file selected" instead of
        ///     inventing a path.
        /// </summary>
        [AvaloniaFact]
        public void ModScan_AutoStartMenu_IsWired_InsteadOfGreyPlaceholders()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                ModScanShellViewModel shell = window.Shell;
                shell.AutoStartEnabled = true;

                IReadOnlyList<MenuItem> connectionItems =
                    SmokeUi.OpenMenu(window, MenuConstants.ModScanConnection);
                MenuItem autoStart = connectionItems
                    .Single(m => (string?)m.Header == MenuConstants.ConnectionAutoStart);

                List<MenuItem> cascade = autoStart.Items.OfType<MenuItem>().ToList();
                MenuItem enable = cascade.Single(m => (string?)m.Header == MenuConstants.AutoStartEnable);
                MenuItem disable = cascade.Single(m => (string?)m.Header == MenuConstants.AutoStartDisable);
                MenuItem saveConfig = cascade.Single(m => (string?)m.Header == MenuConstants.AutoStartSaveConfig);
                MenuItem restoreNow = cascade.Single(m => (string?)m.Header == MenuConstants.AutoStartRestoreNow);

                Assert.True(enable.IsEnabled);
                Assert.True(disable.IsEnabled);
                Assert.True(saveConfig.IsEnabled);
                Assert.True(restoreNow.IsEnabled);
                Assert.True(enable.IsChecked);
                Assert.False(disable.IsChecked);

                SmokeUi.ActivateMenuItem(window, disable);
                Assert.False(shell.AutoStartEnabled);
                Assert.True(disable.IsChecked);

                SmokeUi.ActivateMenuItem(window, enable);
                Assert.False(shell.AutoStartEnabled); // no picker → nothing gets enabled
                Assert.Contains("no configuration file", shell.AutoStartStatus, StringComparison.OrdinalIgnoreCase);
            }
            finally
            {
                SmokeUi.CloseModScan(window);
            }
        }

        // ── 4c. Setup ▸ Display Options 的勾选项必须写回文档（P5 修） ─────

        /// <summary>
        ///     Avalonia 的 <c>MenuItem.IsChecked</c> 绑定**默认是 OneWay**：点勾选不回写 ViewModel，
        ///     视图开关看起来"能勾"但文档状态不变。八个可勾菜单项现已显式 <c>Mode=TwoWay</c>，
        ///     这里用菜单项本身作判别（改 IsChecked → 文档属性变）。
        /// </summary>
        [AvaloniaFact]
        public void ModScan_DisplayOptionToggles_WriteBackToTheDocument()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                ModScanViewModel vm = ActiveDocumentOf(window);
                Assert.True(vm.ShowData);

                MenuItem displayOptions = SmokeUi.OpenMenu(window, MenuConstants.ModScanSetup)
                    .Single(m => (string?)m.Header == MenuConstants.SetupDisplayOptions);
                List<MenuItem> items = displayOptions.Items.OfType<MenuItem>().ToList();

                MenuItem showData = items.Single(m => (string?)m.Header == MenuConstants.DisplayShowData);
                MenuItem showTraffic = items.Single(m => (string?)m.Header == MenuConstants.DisplayShowTraffic);
                MenuItem hexAddresses = items.Single(m => (string?)m.Header == MenuConstants.DisplayHexAddresses);

                showData.IsChecked = false;
                SmokeUi.Pump(2);
                Assert.False(vm.ShowData);

                showTraffic.IsChecked = true;
                SmokeUi.Pump(2);
                Assert.True(vm.ShowTraffic);
                Assert.False(vm.ShowDataGrid);

                hexAddresses.IsChecked = true;
                SmokeUi.Pump(2);
                Assert.True(vm.HexAddresses);
            }
            finally
            {
                SmokeUi.CloseModScan(window);
            }
        }

        // ── 5. Connection ▸ Connect 弹框 ───────────────────────────────

        /// <summary>
        ///     The historic zero-coverage path from a667c4c: a real press opens
        ///     the Connection menu, activating Connect pops the real
        ///     ConnectionDetailsWindow — owned by the main window, loaded
        ///     (modal loop actually ran), bound to the SAME VM instance, with
        ///     the classic TCP defaults rendered, and Close() detaches it.
        /// </summary>
        [AvaloniaFact]
        public void ModScan_ConnectMenu_OpensConnectionDetailsDialog_BoundToSameVm()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                IReadOnlyList<MenuItem> connectionItems =
                    SmokeUi.OpenMenu(window, MenuConstants.ModScanConnection);
                MenuItem connect = connectionItems
                    .Single(m => (string?)m.Header == MenuConstants.ConnectionConnect);

                Assert.Empty(window.OwnedWindows);
                SmokeUi.ActivateMenuItem(window, connect);

                ConnectionDetailsWindow dialog = SmokeUi.OwnedDialog<ConnectionDetailsWindow>(window);
                Assert.Equal("Connection Details", dialog.Title);
                // P3: the dialog edits the ACTIVE document, not the shell.
                Assert.Same(ActiveDocumentOf(window), dialog.DataContext);

                List<TextBox> boxes = PixelAssert.Flatten(dialog).OfType<TextBox>().ToList();
                Assert.Contains("127.0.0.1", boxes.Select(b => b.Text));
                Assert.Contains("502", boxes.Select(b => b.Text));

                // The serial port is chosen by the 34-entry "Connect Using:" cascade — the
                // reference dialog has no separate "Port Name" field (parity §4.1).
                ComboBox cascade = PixelAssert.Flatten(dialog).OfType<ComboBox>()
                    .Single(c => c.Items.Count == 34);
                Assert.Equal(MenuConstants.RemoteModbusTcpServer, (string?)cascade.SelectedItem);

                dialog.Close();
                Assert.True(SmokeUi.PumpUntil(() => SmokeUi.NoDialogOpen<ConnectionDetailsWindow>(window)),
                    "dialog stayed owned after Close");
            }
            finally
            {
                SmokeUi.CloseModScan(window);
            }
        }

        /// <summary>
        ///     The full dialog round trip through the WINDOW handler: type the
        ///     port into the dialog's own field (two-way binding must land it on
        ///     the VM), press OK with a real pointer (button seam, not
        ///     RaiseEvent), the dialog closes and OnConnect awaits
        ///     ConnectAsync. Against a CLOSED loopback port the classic failure
        ///     contract must hold — not connected, status bar back to
        ///     UNCONNECTED, LastError set, no auto-poll (A8 starts polling only
        ///     on success). The success path runs end-to-end in the loopback
        ///     test below.
        /// </summary>
        [AvaloniaFact]
        public void ModScan_DialogOk_RunsConnectAndHandlesRefusalCleanly()
        {
            int deadPort = ReserveEphemeralPort();
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                ModScanViewModel vm = ActiveDocumentOf(window);
                MenuItem connect = SmokeUi.OpenMenu(window, MenuConstants.ModScanConnection)
                    .Single(m => (string?)m.Header == MenuConstants.ConnectionConnect);
                SmokeUi.ActivateMenuItem(window, connect);
                ConnectionDetailsWindow dialog = SmokeUi.OwnedDialog<ConnectionDetailsWindow>(window);

                TextBox portBox = PixelAssert.Flatten(dialog).OfType<TextBox>()
                    .Single(b => b.Text == "502");
                SmokeUi.TypeInto(dialog, portBox, deadPort.ToString());
                Assert.Equal(deadPort.ToString(), vm.PortText);   // binding updated live

                SmokeUi.Press(dialog, SmokeUi.ButtonByText(dialog, ClassicText.OkButton));
                Assert.True(SmokeUi.PumpUntil(() => SmokeUi.NoDialogOpen<ConnectionDetailsWindow>(window)),
                    "OK did not close the Connection Details dialog");

                // The handler awaited ConnectAsync — the refusal must be clean.
                Assert.True(SmokeUi.PumpUntil(() => vm.LastError.Length > 0),
                    "connect to a closed port never reported an error");
                Assert.False(vm.IsConnected, "connect to a closed port must not report connected");
                Assert.Equal(ClassicText.ModScanStatusBarDisconnected, vm.StatusText);
                Assert.False(vm.IsPolling, "A8: polling must not start after a failed connect");
            }
            finally
            {
                SmokeUi.CloseModScan(window);
            }
        }

        // ── 6. 写值对话框（双击数据格）─────────────────────────────────

        /// <summary>
        ///     Double-clicking a ModScan data cell while connected opens the
        ///     classic Write Register dialog pre-filled from the clicked row.
        ///     The handler is DataContext-guarded twice (vm null → no-op;
        ///     sender.DataContext null → no-op) — precisely the shape a667c4c
        ///     silently broke. Cancel closes without committing.
        /// </summary>
        [AvaloniaFact]
        public void ModScan_DoubleClickCellWhileConnected_OpensWriteDialog()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                ModScanViewModel vm = ActiveDocumentOf(window);
                UiWindow.SetModScanConnected(vm);
                SmokeUi.Pump(6);

                Border cell = PixelAssert.Flatten(window).OfType<Border>()
                    .First(b => b.DataContext is DataPointViewModel);
                DataPointViewModel point = (DataPointViewModel)cell.DataContext!;

                SmokeUi.DoubleTap(window, cell);

                WriteRegisterWindow dialog = SmokeUi.OwnedDialog<WriteRegisterWindow>(window);
                Assert.Equal(ClassicText.WriteRegisterTitle, dialog.Title);
                WriteRegisterDialogViewModel dialogVm = dialog.ViewModel;
                Assert.True(dialogVm.MasterWrite, "ModScan variant must be the master-write shape");
                Assert.Equal(point.ProtocolAddress.ToString(), dialogVm.AddressText);
                Assert.Equal(vm.DeviceIdText, dialogVm.NodeText);

                SmokeUi.Press(dialog, SmokeUi.ButtonByText(dialog, ClassicText.CancelButton));
                Assert.True(SmokeUi.PumpUntil(() => SmokeUi.NoDialogOpen<WriteRegisterWindow>(window)),
                    "Cancel did not close the Write Register dialog");
                Assert.False(dialogVm.Updated, "Cancel must not commit");
            }
            finally
            {
                SmokeUi.CloseModScan(window);
            }
        }

        /// <summary>
        ///     While NOT connected the double-tap handler must no-op silently —
        ///     the classic inert-cell contract. If the guard regressed into a
        ///     pass-through, the write path would hit a null transport; either
        ///     way no dialog may open.
        /// </summary>
        [AvaloniaFact]
        public void ModScan_DoubleClickCellWhileDisconnected_OpensNothing()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                Border cell = PixelAssert.Flatten(window).OfType<Border>()
                    .First(b => b.DataContext is DataPointViewModel);

                SmokeUi.DoubleTap(window, cell);
                Assert.Empty(window.OwnedWindows);
            }
            finally
            {
                SmokeUi.CloseModScan(window);
            }
        }

        // ── 7. ModSim 起服务 + ModScan 回环读取（票面完整场景）─────────

        /// <summary>
        ///     The full 票面 scenario with zero real-machine dependencies, and
        ///     with BOTH connections driven through their REAL dialog paths:
        ///     ModSim starts its TCP server via Connection ▸ Connect ▸
        ///     Modbus/TCP Svr → Select Service Port dialog → typed port → OK;
        ///     a live ModScan WINDOW connects via its Connection Details dialog
        ///     and auto-polls (A8). The register seeded into the simulator's
        ///     DataStore must surface in the ModScan grid cell, an FC06 write
        ///     committed through the Write Register dialog must land back in the
        ///     DataStore, and the simulator's request counter must move — i.e.
        ///     real Modbus frames over a real loopback socket, orchestrated by
        ///     window-layer handlers.
        /// </summary>
        /// <summary>
        ///     P4 regression: the cascade must be visible, not just correct in the ViewModel.
        ///     Canvas places its DIRECT children (the generated ContentPresenters) — attaching
        ///     Canvas.Left inside the item template put every document at (0,0) and only the
        ///     top one stayed visible while the unit test on WindowLeft/WindowTop still passed.
        /// </summary>
        [AvaloniaFact]
        public void ModScan_ThreeDocuments_StackAsAVisibleCascade()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            ModScanSharp.ViewModels.ModScanShellViewModel shell =
                Assert.IsType<ModScanSharp.ViewModels.ModScanShellViewModel>(window.DataContext);

            for (int i = 1; i < 3; i++) shell.NewDocumentCommand.Execute(null);
            SmokeUi.Pump();

            ItemsControl host = window.FindControl<ItemsControl>("MdiWindows")!;
            Assert.NotNull(host);

            // Canvas arranges its DIRECT children — the generated ContentPresenters.
            Canvas? panel = null;
            Assert.True(SmokeUi.PumpUntil(() =>
            {
                panel = host.GetVisualDescendants().OfType<Canvas>().FirstOrDefault();
                return panel is { Children.Count: 3 };
            }), "three child presenters never materialised");

            List<(double left, double top)> positions = panel!.Children
                .Select(child => (left: Canvas.GetLeft(child), top: Canvas.GetTop(child)))
                .ToList();

            Assert.Equal(new double[] { 0, DocumentLayoutGeometry.CascadeStepX, 2 * DocumentLayoutGeometry.CascadeStepX },
                positions.Select(p => p.left).OrderBy(x => x).ToArray());
            Assert.Equal(new double[] { 0, DocumentLayoutGeometry.CascadeStepY, 2 * DocumentLayoutGeometry.CascadeStepY },
                positions.Select(p => p.top).OrderBy(x => x).ToArray());

            window.Close();
        }

        [AvaloniaFact]
        public void ModSim_StartsServerViaDialog_ModScan_Loopback_ReadAndWrite()
        {
            const ushort Seeded = 4242;
            int port = ReserveEphemeralPort();

            ModSimWindow sim = UiWindow.Show(new ModSimWindow());
            ModScanWindow scan = UiWindow.Show(ScopedWindows.NewModScanWindow());
            ModScanViewModel scanVm = ActiveDocumentOf(scan);
            ModSimViewModel simVm = ActiveSimDocumentOf(sim);
            try
            {
                // P4: the slave answers only its document window (parity §7), so put the
                // ModSim document on the same one-based address ModScan polls (0001/100
                // ⇒ wire 0..99) instead of the ini default 0100.
                simVm.AddressText = "0001";
                simVm.LengthText = "100";
                simVm.Engine.SetHoldingRegister(0, Seeded);

                // 1) ModSim: Connection ▸ Connect ▸ Modbus/TCP Svr. Two same-
                //    labelled items exist (start under Connect, stop under
                //    Disconnect); only the enabled one may act while the server
                //    is down — that IS the IsRunning binding, assert it here.
                IReadOnlyList<MenuItem> connectCascade =
                    SmokeUi.OpenMenu(sim, MenuConstants.ModSimConnection);
                List<MenuItem> svrItems = connectCascade
                    .Where(m => (string?)m.Header == MenuConstants.ModSimTcpServer).ToList();
                Assert.Equal(2, svrItems.Count);
                MenuItem tcpSvr = Assert.Single(svrItems, m => m.IsEnabled);
                SmokeUi.ActivateMenuItem(sim, tcpSvr);

                SelectServicePortWindow portDialog = SmokeUi.OwnedDialog<SelectServicePortWindow>(sim);
                Assert.Equal(ClassicText.SelectServicePortTitle, portDialog.Title);
                TextBox portBox = PixelAssert.Flatten(portDialog).OfType<TextBox>().Single();
                SmokeUi.TypeInto(portDialog, portBox, port.ToString());
                SmokeUi.Press(portDialog, SmokeUi.ButtonByText(portDialog, ClassicText.OkButton));
                Assert.True(SmokeUi.PumpUntil(() => SmokeUi.NoDialogOpen<SelectServicePortWindow>(sim)),
                    "OK did not close the Select Service Port dialog");

                ModSimSharp.ViewModels.ModSimShellViewModel simShell =
                    Assert.IsType<ModSimSharp.ViewModels.ModSimShellViewModel>(sim.DataContext);
                Assert.True(SmokeUi.PumpUntil(() => simShell.IsRunning), "server never reported running");
                Assert.True(simVm.IsRunning, "documents must see the shell's running server");
                Assert.Contains("LISTENING", simShell.StatusText);

                // 2) ModScan: same dialog path against 127.0.0.1:<port>.
                MenuItem connect = SmokeUi.OpenMenu(scan, MenuConstants.ModScanConnection)
                    .Single(m => (string?)m.Header == MenuConstants.ConnectionConnect);
                SmokeUi.ActivateMenuItem(scan, connect);
                ConnectionDetailsWindow cdDialog = SmokeUi.OwnedDialog<ConnectionDetailsWindow>(scan);
                TextBox scanPortBox = PixelAssert.Flatten(cdDialog).OfType<TextBox>()
                    .Single(b => b.Text == "502");
                SmokeUi.TypeInto(cdDialog, scanPortBox, port.ToString());
                SmokeUi.Press(cdDialog, SmokeUi.ButtonByText(cdDialog, ClassicText.OkButton));
                Assert.True(SmokeUi.PumpUntil(() => SmokeUi.NoDialogOpen<ConnectionDetailsWindow>(scan)));

                // 3) The window handler awaits ConnectAsync — must succeed.
                Assert.True(SmokeUi.PumpUntil(() => scanVm.IsConnected || scanVm.LastError.Length > 0),
                    $"connect never settled (LastError='{scanVm.LastError}')");
                Assert.True(scanVm.IsConnected, $"master failed to connect: {scanVm.LastError}");
                Assert.True(SmokeUi.PumpUntil(() => scanVm.IsPolling),
                    "A8: polling must auto-start right after a successful connect");

                // 4) First poll round-trip must render the seeded value into the
                //    grid cell (engine posts results back onto the UI thread).
                Assert.True(SmokeUi.PumpUntil(
                        () => scanVm.Points[0].Value == Seeded.ToString(), 15000),
                    "loopback value never reached the grid (cell=" + scanVm.Points[0].Text +
                    ", polls=" + scanVm.PollCount + ", responses=" + scanVm.ValidResponses +
                    ", err='" + scanVm.LastError + "')");
                Assert.Equal($"40001: <{Seeded:D5}>", scanVm.Points[0].Text);
                Assert.True(simVm.RequestCount >= 1, "slave never saw a request");

                // 5) Write back through the WINDOW write path: double-tap the
                //    cell → type into Value: → Update (FC06 over the loopback).
                Border cell = PixelAssert.Flatten(scan).OfType<Border>()
                    .First(b => b.DataContext is DataPointViewModel);
                SmokeUi.DoubleTap(scan, cell);
                WriteRegisterWindow writeDialog = SmokeUi.OwnedDialog<WriteRegisterWindow>(scan);
                // Value: field — pre-filled with the cell value, classic select-
                // all-on-open behaviour; identify it by that content, not by
                // x:Name (generated fields are not part of the public surface).
                TextBox valueBox = PixelAssert.Flatten(writeDialog).OfType<TextBox>()
                    .Single(b => b.Text == Seeded.ToString());
                SmokeUi.TypeInto(writeDialog, valueBox, "777");
                SmokeUi.Press(writeDialog, SmokeUi.ButtonByText(writeDialog, ClassicText.UpdateButton));
                Assert.True(SmokeUi.PumpUntil(() => SmokeUi.NoDialogOpen<WriteRegisterWindow>(scan)),
                    "Update did not close the Write Register dialog");
                Assert.True(writeDialog.ViewModel.Updated);

                // 6) The write must reach the simulator's DataStore, and the
                //    next poll round must echo it back into the cell.
                Assert.True(SmokeUi.PumpUntilOffUi(
                        () => simVm.Engine.GetHoldingRegister(0) == 777),
                    "FC06 write from the dialog never reached the ModSim DataStore"
                    + $" (LastError='{scanVm.LastError}')");
                Assert.True(SmokeUi.PumpUntil(
                        () => scanVm.Points[0].Value == "777", 15000),
                    "polled grid never caught up with the written value");
            }
            finally
            {
                // Teardown discipline (harness docs): windows first — never
                // block the UI thread on engine disposal afterwards.
                SmokeUi.CloseModScan(scan);
                SmokeUi.CloseModSim(sim);
                SmokeUi.DisposeEngines([
                    () => scanVm.Engine.DisposeAsync().AsTask(),
                    () => simVm.Engine.DisposeAsync().AsTask(),
                ]);
            }
        }

        // ── helpers ───────────────────────────────────────────────────

        /// <summary>
        ///     Bind an ephemeral loopback port, release it, return the number —
        ///     so tests never hardcode 502 (already-assigned ports were part of
        ///     the flake history) and a refused connect is deterministic.
        /// </summary>
        /// <summary>
        ///     P3 end-to-end: File ▸ New opens additional MDI child documents. Three
        ///     documents must be listed by the shell, realised as three child views and
        ///     listed in the Window menu; the newest one becomes active.
        /// </summary>
        [AvaloniaFact]
        public void ModScan_FileNew_OpensAdditionalDocumentWindows()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                ModScanShellViewModel shell = Assert.IsType<ModScanShellViewModel>(window.DataContext);
                Assert.Single(shell.Documents);

                // MenuItem activation honours RaiseEvent(ClickEvent) for Command-bound
                // items without realising the popup (harness seam), which is what the
                // shell's File ▸ New wiring is.
                for (int i = 0; i < 2; i++)
                {
                    MenuItem newItem = SmokeUi.MenuItemByHeader(window, MenuConstants.FileNew);
                    SmokeUi.ActivateMenuItem(window, newItem);
                    SmokeUi.Pump(10);
                }

                Assert.Equal(3, shell.Documents.Count);
                Assert.Equal(["ModSca1", "ModSca2", "ModSca3"], shell.Documents.Select(d => d.DocumentName));
                Assert.Same(shell.Documents[2], shell.ActiveDocument);

                // One realised child document view per open document.
                int childViews = PixelAssert.Flatten(window).OfType<ModScanSharp.Views.ModScanDocumentView>().Count();
                Assert.Equal(3, childViews);

                // The Window menu lists every document.
                IReadOnlyList<MenuItem> windowItems = SmokeUi.OpenMenu(window, MenuConstants.ModScanWindow);
                Assert.Contains(windowItems, m => (string?)m.Header == "1 ModSca1");
                Assert.Contains(windowItems, m => (string?)m.Header == "3 ModSca3");
                SmokeUi.Pump(3);
            }
            finally
            {
                UiWindow.CloseModScan(window);
            }
        }

        /// <summary>P4: the slave window's shell owns the single engine and the documents.</summary>
        private static ModSimViewModel ActiveSimDocumentOf(ModSimSharp.Views.ModSimWindow window)
        {
            ModSimSharp.ViewModels.ModSimShellViewModel shell =
                Assert.IsType<ModSimSharp.ViewModels.ModSimShellViewModel>(window.DataContext);
            ModSimViewModel? active = shell.ActiveDocument;
            Assert.NotNull(active);
            return active!;
        }

        /// <summary>P3: the shell owns the documents; the smoke tests act on the active one.</summary>
        private static ModScanViewModel ActiveDocumentOf(ModScanSharp.Views.ModScanWindow window)
        {
            ModScanShellViewModel shell = Assert.IsType<ModScanShellViewModel>(window.DataContext);
            ModScanViewModel? active = shell.ActiveDocument;
            Assert.NotNull(active);
            return active!;
        }

        private static int ReserveEphemeralPort()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }
    }
}
