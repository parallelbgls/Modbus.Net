using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ModSimSharp.Views;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     ModSimSharp window vs the pixel standard (docs/ui-standard-modscansim.md,
    ///     §3.2/§4/§6). Same discipline as ModScanWindowStandardTests: assertions
    ///     follow the STANDARD, so defect areas are red until fixed.
    ///     🔴 The ModSim toolbar was NOT forensically measured (the frame agent
    ///     covered ModScan only) — no toolbar assertions here until ModSim.c–h
    ///     y51..109 are measured with the same scripts (fact-source §2 note).
    /// </summary>
    public class ModSimWindowStandardTests
    {
        // ── Defect 1: framework sizes ───────────────────────────────

        /// <summary>
        ///     §0/§1/§6: reference window = maximized MDI frame 1424x744. The
        ///     replica is a fixed 760x620 — defect 1 (window size).
        /// </summary>
        [AvaloniaFact]
        public void Window_SizeMatchesReference1424x744()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                Assert.True(
                    Math.Abs(window.Width - UiStandard.ReferenceWindowWidth) <= 2 &&
                    Math.Abs(window.Height - UiStandard.ReferenceWindowHeight) <= 2,
                    $"window = {window.Width}x{window.Height}, standard = {UiStandard.ReferenceWindowWidth}x{UiStandard.ReferenceWindowHeight} (defect 1)");
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        // ── Defect 2: data window (§4, ModSim column) ───────────────

        /// <summary>
        ///     §4: ModSim data background is (192,192,192) — the replica already
        ///     paints #C0C0C0, so this locks the correct side (must stay green).
        /// </summary>
        [AvaloniaFact]
        public void DataArea_Background_IsClassicGray192()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                WriteableBitmap frame = PixelAssert.Capture(window);
                byte[] pixels = PixelAssert.ToBgra(frame);
                int width = frame.PixelSize.Width;

                ScrollViewer dataArea = FindDataArea(window);
                Point topLeft = dataArea.TranslatePoint(new Point(0, 0), window)!.Value;
                (int r, int g, int b) dominant = PixelAssert.DominantColor(
                    pixels, width,
                    (int)topLeft.X + 4, (int)topLeft.Y + 4,
                    (int)topLeft.X + Math.Min(300, width - (int)topLeft.X - 4), (int)topLeft.Y + 60);

                Assert.True(
                    Math.Abs(dominant.r - UiStandard.DataBackground.R) <= 8 &&
                    Math.Abs(dominant.g - UiStandard.DataBackground.G) <= 8 &&
                    Math.Abs(dominant.b - UiStandard.DataBackground.B) <= 8,
                    $"data area dominant colour = RGB({dominant.r},{dominant.g},{dominant.b}), standard = RGB{UiStandard.DataBackground}");
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        /// <summary>
        ///     §4: ModSim cells are "40001:&lt;00000&gt;" — colon with NO space
        ///     (13 character cells). The replica shares ModScan's spaced formatter
        ///     → red until a ModSim-specific format lands (defect 2).
        /// </summary>
        [AvaloniaFact]
        public void DataCells_TextFormat_NoSpaceAfterColon()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                ModSimSharp.ViewModels.ModSimViewModel vm = GetVm(window);
                Assert.NotEmpty(vm.VisiblePoints);
                Assert.All(vm.VisiblePoints, p =>
                    Assert.Matches(UiStandard.ModSimCellPattern, p.Text));
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        /// <summary>
        ///     §4/§6: the data list must WRAP into rows of 6 entries at a 144px
        ///     pitch. The replica's WrapPanel measured 9700px wide (single
        ///     overflowing line, headless-confirmed) — defect 2. Measured on the
        ///     ItemsControl layout bounds: it must fit the viewport and show
        ///     multiple rows.
        /// </summary>
        [AvaloniaFact]
        public void DataList_WrapsIntoSixEntryRows()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                ScrollViewer dataArea = FindDataArea(window);
                ItemsControl items = PixelAssert.Flatten(dataArea)
                    .OfType<ItemsControl>()
                    .Single(ic => ic.ItemsSource == GetVm(window).VisiblePoints);

                double viewportWidth = dataArea.Viewport.Width;
                Assert.True(viewportWidth > 100, $"data viewport unmeasurably narrow: {viewportWidth}");

                // The panel must wrap: its width is constrained to the viewport,
                // NOT the sum of all cells on one line.
                Assert.True(
                    items.Bounds.Width <= viewportWidth + 2,
                    $"ItemsControl width {items.Bounds.Width} overflows the {viewportWidth}px viewport (defect 2: WrapPanel not width-constrained)");

                // Entry pitch: consecutive cell borders in row 1 are 144px apart.
                List<Border> cells = PixelAssert.Flatten(items).OfType<Border>()
                    .Where(b => b.DataContext is ModSimSharp.ViewModels.SimPointViewModel)
                    .ToList();
                Assert.True(cells.Count >= 6, $"need >=6 rendered cells, got {cells.Count}");

                List<double> row1X = cells
                    .Select(c => c.TranslatePoint(new Point(0, 0), items)!.Value)
                    .Where(p => Math.Abs(p.Y - cells[0].TranslatePoint(new Point(0, 0), items)!.Value.Y) < 2)
                    .Select(p => p.X)
                    .OrderBy(x => x)
                    .ToList();
                Assert.True(row1X.Count >= 2, $"only {row1X.Count} cells on the first row — wrapping wrong");
                double pitch = row1X[1] - row1X[0];
                Assert.True(
                    Math.Abs(pitch - UiStandard.ModSimEntryPitch) <= 4,
                    $"entry pitch = {pitch}, standard = {UiStandard.ModSimEntryPitch} (defect 2)");
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        /// <summary>§4: ModSim line pitch = 16px between data rows.</summary>
        [AvaloniaFact]
        public void DataList_LinePitch_Is16px()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                ItemsControl items = PixelAssert.Flatten(window)
                    .OfType<ItemsControl>()
                    .Single(ic => ic.ItemsSource == GetVm(window).VisiblePoints);
                List<Border> cells = PixelAssert.Flatten(items).OfType<Border>()
                    .Where(b => b.DataContext is ModSimSharp.ViewModels.SimPointViewModel)
                    .ToList();
                Assert.True(cells.Count >= 12, $"need >=2 rows of cells, got {cells.Count}");

                List<double> rowYs = cells
                    .Select(c => c.TranslatePoint(new Point(0, 0), items)!.Value.Y)
                    .Distinct()
                    .OrderBy(y => y)
                    .ToList();
                Assert.True(rowYs.Count >= 2, $"cells render on {rowYs.Count} row(s) — must wrap");
                double pitch = rowYs[1] - rowYs[0];
                Assert.True(
                    Math.Abs(pitch - UiStandard.ModSimLinePitch) <= 4,
                    $"line pitch = {pitch}, standard = {UiStandard.ModSimLinePitch} (defect 2)");
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        /// <summary>§4: ModSim data-window border is 1px pure black.</summary>
        [AvaloniaFact]
        public void DataArea_HasOnePxBlackBorder()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                WriteableBitmap frame = PixelAssert.Capture(window);
                byte[] pixels = PixelAssert.ToBgra(frame);
                int width = frame.PixelSize.Width;

                ScrollViewer dataArea = FindDataArea(window);
                Point topLeft = dataArea.TranslatePoint(new Point(0, 0), window)!.Value;

                // Walk outward from the data area top-left to find the border line:
                // the pixel just above the gray client area must be black-ish.
                int x = (int)topLeft.X + 20;
                int y = (int)topLeft.Y;
                (int r, int g, int b) borderColor = (255, 255, 255);
                bool foundBlack = false;
                for (int dy = 1; dy <= 4; dy++)
                {
                    (int r, int g, int b) sample = PixelAssert.At(pixels, width, x, y - dy);
                    if (sample.r < 64 && sample.g < 64 && sample.b < 64)
                    {
                        borderColor = sample;
                        foundBlack = true;
                        break;
                    }
                }

                Assert.True(
                    foundBlack,
                    $"expected a 1px black border above the data area, got RGB({borderColor.r},{borderColor.g},{borderColor.b}) (standard §4: ModSim 1px pure black)");
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        // ── Defect 2: config panel geometry (§3.2) ──────────────────

        /// <summary>
        ///     §3.2: ModSim edit boxes — Address 64, Length 64, Device Id 32,
        ///     ComboBox 199x23. Replica: 56/50/40/180 (defect 2).
        /// </summary>
        [AvaloniaFact]
        public void ConfigRow_ControlWidths_MatchStandard()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                ModSimSharp.ViewModels.ModSimViewModel vm = GetVm(window);
                double addressWidth = BoxFor(window, vm.AddressText).Bounds.Width;
                double lengthWidth = BoxFor(window, vm.LengthText).Bounds.Width;
                double deviceIdWidth = BoxFor(window, vm.DeviceIdText).Bounds.Width;
                double comboWidth = PixelAssert.Flatten(window).OfType<ComboBox>().Single().Bounds.Width;

                Assert.True(Math.Abs(addressWidth - UiStandard.EditBoxAddressWidth) <= 2,
                    $"Address width = {addressWidth}, standard = {UiStandard.EditBoxAddressWidth} (defect 2)");
                Assert.True(Math.Abs(lengthWidth - UiStandard.EditBoxLengthWidth) <= 2,
                    $"Length width = {lengthWidth}, standard = {UiStandard.EditBoxLengthWidth} (defect 2)");
                Assert.True(Math.Abs(deviceIdWidth - UiStandard.EditBoxDeviceIdWidth) <= 2,
                    $"Device Id width = {deviceIdWidth}, standard = {UiStandard.EditBoxDeviceIdWidth} (defect 2)");
                Assert.True(Math.Abs(comboWidth - UiStandard.ComboBoxWidth) <= 2,
                    $"ComboBox width = {comboWidth}, standard = {UiStandard.ComboBoxWidth} (defect 2)");
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        /// <summary>
        ///     §3.2: ModSim config panel is a THREE-ROW layout — Address (row 2
        ///     left) sits ABOVE Length (row 3 left) in the same x column. The
        ///     replica lays all five controls in one horizontal row (defect 2).
        /// </summary>
        [AvaloniaFact]
        public void ConfigRow_IsThreeRowLayout_AddressAboveLength()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                ModSimSharp.ViewModels.ModSimViewModel vm = GetVm(window);
                Point a = BoxFor(window, vm.AddressText).TranslatePoint(new Point(0, 0), window)!.Value;
                Point l = BoxFor(window, vm.LengthText).TranslatePoint(new Point(0, 0), window)!.Value;

                // Standard: Address top y=117, Length top y=149 → pitch 32, same x=92.
                Assert.True(
                    Math.Abs((l.Y - a.Y) - UiStandard.EditRowPitch) <= 4,
                    $"Address→Length vertical pitch = {l.Y - a.Y}, standard = {UiStandard.EditRowPitch} (defect 2: single-row layout)");
                Assert.True(
                    Math.Abs(l.X - a.X) <= 2,
                    $"Address/Length must share the x column (dx={l.X - a.X}), standard x=92 both (defect 2)");
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        // ── Defect 1: framework font sizes (§5) ─────────────────────

        /// <summary>
        ///     §5: config-panel labels render with a 10px BOLD ink band. The
        ///     replica uses Segoe UI 11-12 regular (≈9px ink, Normal weight) —
        ///     defect 1. Weight is asserted on the control property (stable);
        ///     ink height on the rendered pixels.
        /// </summary>
        [AvaloniaFact]
        public void ConfigPanel_LabelInkBand_Is10pxBold()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                // "Device Id:" label bounds from the tree dump; measure its strip.
                TextBlock label = PixelAssert.Flatten(window).OfType<TextBlock>()
                    .First(tb => tb.Text == ModCommon.Services.ClassicText.DeviceIdLabel);

                // Standard: panel labels are BOLD (§5: 粗体系统字体). The replica
                // inherits the window default (Normal) — red until fixed.
                Assert.Equal(
                    Avalonia.Media.FontWeight.Bold,
                    label.GetValue(Avalonia.Controls.TextBlock.FontWeightProperty));

                WriteableBitmap frame = PixelAssert.Capture(window);
                byte[] pixels = PixelAssert.ToBgra(frame);
                int width = frame.PixelSize.Width;
                Point topLeft = label.TranslatePoint(new Point(0, 0), window)!.Value;
                int x0 = Math.Max(0, (int)topLeft.X);
                int x1 = Math.Min(width - 1, (int)(topLeft.X + label.Bounds.Width));
                int y0 = Math.Max(0, (int)topLeft.Y - 2);
                int y1 = (int)(topLeft.Y + label.Bounds.Height + 2);

                (int, int, int) background = PixelAssert.DominantColor(pixels, width, x0, y0, x1, y1);
                List<(int Y0, int Y1, int H)> bands = PixelAssert.InkBands(pixels, width, x0, y0, x1, y1, background);
                Assert.NotEmpty(bands);
                int inkHeight = bands.Max(b => b.H);
                Assert.True(
                    Math.Abs(inkHeight - UiStandard.PanelLabelInkHeight) <= 1,
                    $"panel label ink band = {inkHeight}px, standard = {UiStandard.PanelLabelInkHeight}px bold (defect 1)");
            }
            finally
            {
                window.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        // ── helpers ─────────────────────────────────────────────────

        /// <summary>
        ///     P3/P4 (multi-document slave window): the window's DataContext is the shell; the
        ///     assertions target the ACTIVE document (the child window on top).
        /// </summary>
        private static ModSimSharp.ViewModels.ModSimViewModel GetVm(ModSimWindow window)
        {
            ModSimSharp.ViewModels.ModSimShellViewModel shell =
                Assert.IsType<ModSimSharp.ViewModels.ModSimShellViewModel>(window.DataContext);
            ModSimSharp.ViewModels.ModSimViewModel? active = shell.ActiveDocument;
            Assert.NotNull(active);
            return active!;
        }

        private static ScrollViewer FindDataArea(ModSimWindow window) =>
            PixelAssert.Flatten(window)
                .OfType<ScrollViewer>()
                .Single(sv => sv.Content is StackPanel sp &&
                              sp.Children.OfType<ItemsControl>().Any(ic => ic.ItemsSource == GetVm(window).VisiblePoints));

        private static TextBox BoxFor(ModSimWindow window, string text) =>
            PixelAssert.Flatten(window).OfType<TextBox>()
                .Single(tb => tb.Text == text && tb.IsVisible);
    }
}
