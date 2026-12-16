using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ModScanSharp.ViewModels;
using ModScanSharp.Views;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     ModScanSharp window vs the pixel standard (docs/ui-standard-modscansim.md,
    ///     §1-§6). Defect areas covered here (all three user-reported defects):
    ///     defect 1 = window/font sizes, defect 2 = address row + data grid layout,
    ///     defect 3 = toolbar button set. Tests are written against the STANDARD —
    ///     they stay red until the replica is fixed (TDD red phase).
    ///     Assertions are geometry/ink-band/pitch based (stable, explainable),
    ///     never golden-image based.
    /// </summary>
    public class ModScanWindowStandardTests
    {
        // ── Defect 1: framework sizes ───────────────────────────────

        /// <summary>
        ///     §0/§1/§6: the reference window is a maximized MDI frame at
        ///     1424x744 (96 DPI, scale 1.00). The replica is a fixed 860x680 —
        ///     defect 1 (window size). The standalone replica adopts the
        ///     reference's content geometry 1:1.
        /// </summary>
        [AvaloniaFact]
        public void Window_SizeMatchesReference1424x744()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                Assert.True(
                    Math.Abs(window.Width - UiStandard.ReferenceWindowWidth) <= 2 &&
                    Math.Abs(window.Height - UiStandard.ReferenceWindowHeight) <= 2,
                    $"window = {window.Width}x{window.Height}, standard = {UiStandard.ReferenceWindowWidth}x{UiStandard.ReferenceWindowHeight} (defect 1)");
            }
            finally
            {
                UiWindow.CloseModScan(window);
            }
        }

        /// <summary>
        ///     §5/G: menu bar text must render a 13px ink band (8-9pt system font at
        ///     96 DPI); anything above MaxFrameworkInkHeight (15px) is oversized.
        ///     Measured from a real headless render, same technique as the
        ///     forensic scripts on the original screenshots.
        /// </summary>
        [AvaloniaFact]
        public void MenuBar_TextInkBand_MatchesClassic13px()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                WriteableBitmap frame = PixelAssert.Capture(window);
                byte[] pixels = PixelAssert.ToBgra(frame);
                int width = frame.PixelSize.Width;

                // Menu strip: rows 0..(MenuBarHeight) of the client area.
                (int, int, int) background = PixelAssert.DominantColor(pixels, width, 2, 1, width - 2, UiStandard.MenuBarHeight - 1);
                List<(int Y0, int Y1, int H)> bands = PixelAssert.InkBands(
                    pixels, width, 0, 0, width, UiStandard.MenuBarHeight + 2, background);

                Assert.NotEmpty(bands);
                int inkHeight = bands.Max(b => b.H);
                Assert.True(
                    Math.Abs(inkHeight - UiStandard.MenuTextInkHeight) <= 2,
                    $"menu text ink band = {inkHeight}px, standard = {UiStandard.MenuTextInkHeight}px (defect 1: font size)");
                Assert.True(
                    inkHeight <= UiStandard.MaxFrameworkInkHeight,
                    $"menu text ink band {inkHeight}px exceeds the {UiStandard.MaxFrameworkInkHeight}px framework cap (defect 1)");
            }
            finally
            {
                UiWindow.CloseModScan(window);
            }
        }

        /// <summary>
        ///     §4: data cells render in a monospace font with an 8px character
        ///     advance (cell = 128px / 16 char-cells). Measured on the laid-out
        ///     TextBlock width ÷ char count — a robust control-geometry metric.
        ///     (NOT per-scanline ink-run gaps: PitchDiagProbe proved the modal
        ///     gap varies 3-8px by row for the SAME font because glyph strokes
        ///     split per scanline — that method is unreliable. The authoritative
        ///     advance is the layout width; the current Consolas 12 ≈ 6.6px is
        ///     defect 1, the fix targets ≈8px.)
        /// </summary>
        [AvaloniaFact]
        public void DataArea_CharPitch_Is8px()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                ModScanViewModel vm = GetVm(window);
                TextBlock cell = PixelAssert.Flatten(window).OfType<TextBlock>()
                    .First(tb => tb.DataContext is DataPointViewModel && tb.IsVisible);
                int charCount = (cell.Text ?? string.Empty).Length;
                Assert.True(charCount > 0, "cell text is empty");

                double advance = cell.Bounds.Width / charCount;
                Assert.True(
                    Math.Abs(advance - UiStandard.CharPitch) <= 1.0,
                    $"char advance = {advance:F2}px ({cell.Bounds.Width:F1}/{charCount}), standard = {UiStandard.CharPitch}px (defect 1: font size)");
            }
            finally
            {
                UiWindow.CloseModScan(window);
            }
        }

        // ── Defect 2: data window layout ────────────────────────────

        /// <summary>
        ///     §4: the ModScan data area background is (192,192,192) classic gray —
        ///     NOT black. The replica paints Background="Black" with white text
        ///     (defect 2, confirmed by pixel forensics on all five data screenshots).
        /// </summary>
        [AvaloniaFact]
        public void DataArea_Background_IsClassicGray192()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                WriteableBitmap frame = PixelAssert.Capture(window);
                byte[] pixels = PixelAssert.ToBgra(frame);
                int width = frame.PixelSize.Width;

                ScrollViewer dataArea = PixelAssert.Flatten(window)
                    .OfType<ScrollViewer>()
                    .Single(sv => sv.Content is StackPanel sp &&
                                  sp.Children.OfType<ItemsControl>().Any(ic => ic.ItemsSource == GetVm(window).Points));
                Point topLeft = dataArea.TranslatePoint(new Point(0, 0), window)!.Value;
                (int r, int g, int b) dominant = PixelAssert.DominantColor(
                    pixels, width,
                    (int)topLeft.X + 4, (int)topLeft.Y + 4,
                    (int)topLeft.X + Math.Min(300, width - (int)topLeft.X - 4), (int)topLeft.Y + 60);

                Assert.True(
                    Math.Abs(dominant.r - UiStandard.DataBackground.R) <= 8 &&
                    Math.Abs(dominant.g - UiStandard.DataBackground.G) <= 8 &&
                    Math.Abs(dominant.b - UiStandard.DataBackground.B) <= 8,
                    $"data area dominant colour = RGB({dominant.r},{dominant.g},{dominant.b}), standard = RGB{UiStandard.DataBackground} (defect 2)");
            }
            finally
            {
                UiWindow.CloseModScan(window);
            }
        }

        /// <summary>
        ///     §4: cell text format "40001: &lt;00000&gt;" (5-digit address, colon,
        ///     space, angle-bracketed 5-digit value). Locked at the VM text level —
        ///     the pixel grid tests below cover the layout.
        /// </summary>
        [AvaloniaFact]
        public void DataCells_TextFormat_MatchesClassicPattern()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                ModScanViewModel vm = GetVm(window);
                Assert.NotEmpty(vm.Points);
                Assert.All(vm.Points, p =>
                    Assert.Matches(UiStandard.ModScanCellPattern, p.Text));
            }
            finally
            {
                UiWindow.CloseModScan(window);
            }
        }

        /// <summary>
        ///     §4: entries land on a 128px entry grid, 9 entries per row, 13px
        ///     line pitch. Measured on CONTROL GEOMETRY (N4 strategy: geometry
        ///     first, pixels only for ink facts): every cell Border is 128 wide
        ///     and consecutive cells step exactly 128px. (An earlier ink-cluster
        ///     variant of this test was methodologically broken: with the correct
        ///     128px pitch the inter-entry ink gap is only ~16px, far below any
        ///     sane clustering threshold — it could never pass even when fixed.)
        /// </summary>
        [AvaloniaFact]
        public void DataArea_EntryPitch_Is128px()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                ModScanViewModel vm = GetVm(window);
                List<Border> cells = PixelAssert.Flatten(window).OfType<Border>()
                    .Where(b => b.DataContext is DataPointViewModel)
                    .ToList();
                Assert.True(cells.Count >= 10, $"need >=10 rendered cells, got {cells.Count}");

                // Cell geometry: 128px entry pitch (16 char cells x 8px advance).
                Assert.All(cells, c => Assert.True(
                    Math.Abs(c.Bounds.Width - UiStandard.ModScanEntryPitch) <= 2,
                    $"cell width = {c.Bounds.Width}, standard entry pitch = {UiStandard.ModScanEntryPitch} (defect 2)"));

                // Parity §7.1 (column-major): a column holds 12 rows; cells inside a
                // column share X and step 13px in Y; cell 12 starts the next column
                // at +128px X and resets to the first row.
                List<Point> tops = cells
                    .Select(c => c.TranslatePoint(new Point(0, 0), window)!.Value)
                    .ToList();
                for (int i = 1; i < tops.Count; i++)
                {
                    if (i % ColumnGridPanel.RowsPerColumn == 0)
                    {
                        Assert.True(
                            Math.Abs((tops[i].X - tops[i - 1].X) - UiStandard.ModScanEntryPitch) <= 2,
                            $"cell {i} starts a new column at x-step {tops[i].X - tops[i - 1].X}, standard = {UiStandard.ModScanEntryPitch} (defect 2)");
                        Assert.True(
                            Math.Abs(tops[i].Y - tops[0].Y) < 2,
                            $"cell {i} starts a new column but does not reset to the first row (y={tops[i].Y} vs {tops[0].Y})");
                    }
                    else
                    {
                        Assert.True(
                            Math.Abs(tops[i].X - tops[i - 1].X) < 2,
                            $"cell {i} must stay in the same column (x={tops[i].X} after {tops[i - 1].X})");
                        Assert.True(
                            Math.Abs((tops[i].Y - tops[i - 1].Y) - UiStandard.ModScanLinePitch) <= 2,
                            $"cell {i} y-step = {tops[i].Y - tops[i - 1].Y}, standard line pitch = {UiStandard.ModScanLinePitch}");
                    }
                }

                // 100 points / 12 per column ⇒ several columns.
                List<double> columnXs = tops.Select(p => p.X).Distinct().OrderBy(x => x).ToList();
                Assert.True(
                    columnXs.Count >= 2,
                    $"100 cells render in {columnXs.Count} column(s) — 12 rows per column must produce several columns");
            }
            finally
            {
                UiWindow.CloseModScan(window);
            }
        }

        /// <summary>
        ///     §4: consecutive data lines are 13px apart (ink-band start pitch).
        /// </summary>
        [AvaloniaFact]
        public void DataArea_LinePitch_Is13px()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                WriteableBitmap frame = PixelAssert.Capture(window);
                byte[] pixels = PixelAssert.ToBgra(frame);
                int width = frame.PixelSize.Width;

                ScrollViewer dataArea = PixelAssert.Flatten(window)
                    .OfType<ScrollViewer>()
                    .Single(sv => sv.Content is StackPanel sp &&
                                  sp.Children.OfType<ItemsControl>().Any(ic => ic.ItemsSource == GetVm(window).Points));
                Point topLeft = dataArea.TranslatePoint(new Point(0, 0), window)!.Value;
                int y0 = (int)topLeft.Y + 2;
                int y1 = Math.Min(frame.PixelSize.Height - 2, y0 + 200);

                // The red warning line is also an ink band but sits ABOVE the
                // grid (y348..356 vs first data row y360), so the warning→row0
                // pitch (~3px) is not a line pitch — skip the first band.
                // P3: the data area now sits inside an MDI child window, so scan only the
                // child's own columns — the host grey (#808080) outside it would otherwise
                // read as ink on every row and collapse the bands into one.
                int x1 = Math.Min(width - 2, (int)(topLeft.X + dataArea.Bounds.Width - 2));
                List<(int Y0, int Y1, int H)> bands = PixelAssert.InkBands(
                    pixels, width, (int)topLeft.X + 2, y0, x1, y1, UiStandard.DataBackground);
                Assert.True(bands.Count >= 4, $"need >=4 ink lines, found {bands.Count}");
                bands = bands.Skip(1).ToList();

                Dictionary<int, int> pitches = [];
                for (int i = 1; i < bands.Count; i++)
                {
                    int p = bands[i].Y0 - bands[i - 1].Y0;
                    pitches[p] = pitches.GetValueOrDefault(p) + 1;
                }

                int dominant = pitches.OrderByDescending(kv => kv.Value).First().Key;
                Assert.Equal(UiStandard.ModScanLinePitch, dominant);
            }
            finally
            {
                UiWindow.CloseModScan(window);
            }
        }

        // ── Defect 2: address/definition panel geometry (§3.1) ──────

        /// <summary>
        ///     §5: panel labels (Address:/Length:/Device Id:/MODBUS Point Type)
        ///     render BOLD with a 10px ink band. The replica inherits Segoe UI 12
        ///     Normal (defect 1). Weight asserted on the property, ink on pixels.
        /// </summary>
        [AvaloniaFact]
        public void AddressRow_LabelsAreBold()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                string[] labels =
                [
                    ModCommon.Services.ClassicText.AddressLabel,
                    ModCommon.Services.ClassicText.LengthLabel,
                    ModCommon.Services.ClassicText.DeviceIdLabel,
                    ModCommon.Services.ClassicText.ModbusPointType,
                ];
                foreach (string text in labels)
                {
                    TextBlock label = PixelAssert.Flatten(window).OfType<TextBlock>()
                        .First(tb => tb.Text == text && tb.IsVisible);
                    Assert.True(
                        label.GetValue(TextBlock.FontWeightProperty) == Avalonia.Media.FontWeight.Bold,
                        $"label '{text}' weight = {label.GetValue(TextBlock.FontWeightProperty)}, standard = Bold (defect 1)");
                }
            }
            finally
            {
                UiWindow.CloseModScan(window);
            }
        }

        /// <summary>
        ///     §3.1: Address edit box outer width 64, Length 64, Device Id 32,
        ///     ComboBox 199 — the replica uses 60/50/36/170 (defect 2).
        /// </summary>
        [AvaloniaTheory]
        [InlineData("AddressText", UiStandard.EditBoxAddressWidth)]
        [InlineData("LengthText", UiStandard.EditBoxLengthWidth)]
        [InlineData("DeviceIdText", UiStandard.EditBoxDeviceIdWidth)]
        public void AddressRow_EditBoxWidths_MatchStandard(string bindingProperty, double expectedWidth)
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                ModScanViewModel vm = GetVm(window);
                object boundValue = typeof(ModScanViewModel).GetProperty(bindingProperty)!.GetValue(vm)!;
                TextBox box = PixelAssert.Flatten(window)
                    .OfType<TextBox>()
                    .Single(tb => Equals(tb.Text, boundValue) && tb.IsVisible);

                // Outer width: the standard measures the 1px-border box; the
                // TextBox renders its border inside Bounds.Width.
                Assert.True(
                    Math.Abs(box.Bounds.Width - expectedWidth) <= 2,
                    $"{bindingProperty} box width = {box.Bounds.Width}, standard = {expectedWidth} (defect 2)");
            }
            finally
            {
                UiWindow.CloseModScan(window);
            }
        }

        [AvaloniaFact]
        public void AddressRow_ComboBoxWidth_Is199()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                ComboBox combo = PixelAssert.Flatten(window).OfType<ComboBox>().Single();
                Assert.True(
                    Math.Abs(combo.Bounds.Width - UiStandard.ComboBoxWidth) <= 2,
                    $"PointType ComboBox width = {combo.Bounds.Width}, standard = {UiStandard.ComboBoxWidth} (defect 2)");
            }
            finally
            {
                UiWindow.CloseModScan(window);
            }
        }

        /// <summary>
        ///     §3.1: the panel is a THREE-ROW layout — Address and Length boxes are
        ///     stacked vertically (box-top pitch 32px, same x column), not laid out
        ///     in one horizontal row. The replica uses a single-row Grid (defect 2).
        /// </summary>
        [AvaloniaFact]
        public void AddressRow_IsThreeRowLayout_AddressAboveLength()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                ModScanViewModel vm = GetVm(window);
                TextBox address = BoxFor(window, vm.AddressText);
                TextBox length = BoxFor(window, vm.LengthText);
                Point a = address.TranslatePoint(new Point(0, 0), window)!.Value;
                Point l = length.TranslatePoint(new Point(0, 0), window)!.Value;

                // Standard: Address row top y=161, Length row top y=193 → pitch 32,
                // identical x column (both at x=92).
                Assert.True(
                    Math.Abs((l.Y - a.Y) - UiStandard.EditRowPitch) <= 4,
                    $"Address→Length vertical pitch = {l.Y - a.Y}, standard = {UiStandard.EditRowPitch} (defect 2: single-row layout)");
                Assert.True(
                    Math.Abs(l.X - a.X) <= 2,
                    $"Address/Length boxes must share the x column (dx={l.X - a.X}), standard x=92 both (defect 2)");
            }
            finally
            {
                UiWindow.CloseModScan(window);
            }
        }

        /// <summary>
        ///     §3.1: the counter box is 244x36 with a 1px BLACK border and the
        ///     Reset Ctrs button (80x24) sits OUTSIDE the box at its bottom-right.
        ///     The replica wraps the button inside a #808080 border (defect 2).
        /// </summary>
        [AvaloniaFact]
        public void CounterBox_StandardGeometry_ButtonOutside()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                Button reset = PixelAssert.Flatten(window)
                    .OfType<Button>()
                    .Single(b => Equals(b.Content, ModCommon.Services.ClassicText.ResetCtrs) && b.IsVisible);
                // The counter box: the Border ancestor chain of the two counter
                // TextBlocks ("Number of Polls" / "Valid Slave Responses").
                TextBlock pollsText = PixelAssert.Flatten(window)
                    .OfType<TextBlock>()
                    .First(tb => tb.Text?.StartsWith("Number of Polls") == true);
                Border? counterBox = pollsText.GetVisualAncestors().OfType<Border>()
                    .FirstOrDefault(b => b.BorderThickness.Top >= 1 && b.Bounds.Width > 100);
                Assert.NotNull(counterBox);

                Rect box = counterBox!.Bounds;
                Assert.True(
                    Math.Abs(box.Width - UiStandard.CounterBoxWidth) <= 4 &&
                    Math.Abs(box.Height - UiStandard.CounterBoxHeight) <= 4,
                    $"counter box = {box.Width}x{box.Height}, standard = {UiStandard.CounterBoxWidth}x{UiStandard.CounterBoxHeight} (defect 2)");

                // Reset Ctrs must NOT be inside the counter box subtree.
                Assert.DoesNotContain(
                    reset.GetVisualAncestors().OfType<Border>(),
                    b => ReferenceEquals(b, counterBox));
                Assert.True(
                    Math.Abs(reset.Bounds.Width - UiStandard.ResetCtrsButtonWidth) <= 4,
                    $"Reset Ctrs width = {reset.Bounds.Width}, standard = {UiStandard.ResetCtrsButtonWidth} (defect 2)");
            }
            finally
            {
                UiWindow.CloseModScan(window);
            }
        }

        // ── Defect 3: toolbar (§2) ──────────────────────────────────

        /// <summary>
        ///     §2: toolbar row 1 carries ELEVEN 23x22 buttons in 4 groups
        ///     (New/Open/Save | definition/data-view | serial/viewA/viewB |
        ///     Print/About/Help). The replica has 8 buttons of 40x24 and wrongly
        ///     includes the Dec/Hex/Flt/Bin format buttons in row 1 (defect 3).
        /// </summary>
        [AvaloniaFact]
        public void Toolbar_Row1_HasElevenStandardButtons()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                // Row 1 = the horizontal StackPanel that contains the "New"
                // placeholder (anchor; group separators may split the row into
                // child panels — flatten from the toolbar root instead). The
                // numbered 01..08 row is an ItemsControl, excluded by anchor.
                StackPanel toolbarRoot = PixelAssert.Flatten(window)
                    .OfType<StackPanel>()
                    .First(sp => sp.Orientation == global::Avalonia.Layout.Orientation.Horizontal &&
                                 PixelAssert.Flatten(sp).OfType<Button>().Any(b => Equals(b.Content, "New")));
                List<Button> buttons = PixelAssert.Flatten(toolbarRoot).OfType<Button>().ToList();

                Assert.Equal(UiStandard.ToolbarRow1ButtonCount, buttons.Count);
                Assert.All(buttons, b =>
                {
                    Assert.True(Math.Abs(b.Bounds.Width - UiStandard.ToolbarButtonWidth) <= 2,
                        $"row1 button width = {b.Bounds.Width}, standard = {UiStandard.ToolbarButtonWidth}");
                    Assert.True(Math.Abs(b.Bounds.Height - UiStandard.ToolbarButtonHeight) <= 2,
                        $"row1 button height = {b.Bounds.Height}, standard = {UiStandard.ToolbarButtonHeight}");
                });

                // The four format buttons must not live in row 1 (they belong to the
                // row-2 point-type semantics in the standard).
                string[] forbidden = ["Dec", "Hex", "Flt", "Bin"];
                Assert.DoesNotContain(buttons, b => forbidden.Contains(b.Content as string));
            }
            finally
            {
                UiWindow.CloseModScan(window);
            }
        }

        /// <summary>
        ///     §2: toolbar row 2 = eight 23x22 display-format toggle cells
        ///     (Binary … Double(LSRF)) — verified against the running reference.
        /// </summary>
        [AvaloniaFact]
        public void Toolbar_Row2_EightFormatToggles_StandardGeometry()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                ItemsControl row2 = PixelAssert.Flatten(window)
                    .OfType<ItemsControl>()
                    .Single(ic => ic.ItemsSource == GetVm(window).ToolbarFormats);
                List<Button> buttons = PixelAssert.Flatten(row2).OfType<Button>().ToList();

                Assert.Equal(UiStandard.ToolbarRow2ButtonCount, buttons.Count);
                Assert.All(buttons, b =>
                {
                    Assert.True(Math.Abs(b.Bounds.Width - UiStandard.ToolbarButtonWidth) <= 2,
                        $"row2 button width = {b.Bounds.Width}, standard = {UiStandard.ToolbarButtonWidth}");
                    Assert.True(Math.Abs(b.Bounds.Height - UiStandard.ToolbarButtonHeight) <= 2,
                        $"row2 button height = {b.Bounds.Height}, standard = {UiStandard.ToolbarButtonHeight}");
                });
            }
            finally
            {
                UiWindow.CloseModScan(window);
            }
        }

        // ── helpers ─────────────────────────────────────────────────

        /// <summary>
        ///     P3 (real MDI): the window's DataContext is the shell; geometry and cell
        ///     assertions target the ACTIVE document — the child window the reference
        ///     would have on top.
        /// </summary>
        private static ModScanViewModel GetVm(ModScanWindow window)
        {
            ModScanShellViewModel shell = Assert.IsType<ModScanShellViewModel>(window.DataContext);
            ModScanViewModel? active = shell.ActiveDocument;
            Assert.NotNull(active);
            return active!;
        }

        private static TextBox BoxFor(ModScanWindow window, string text) =>
            PixelAssert.Flatten(window).OfType<TextBox>()
                .Single(tb => tb.Text == text && tb.IsVisible);
    }
}
