using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.VisualTree;
using ModCommon.Models;
using ModCommon.Services;
using ModScanSharp.ViewModels;
using ModScanSharp.Views;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     P6a 窗口层锁：View ▸ Toolbar / Status Bar / Display Bar 的勾选态与显隐联动、
    ///     View ▸ Config（Colors ×3 + Font）经菜单对话框改值并刷到数据区、
    ///     File ▸ Print / Print Preview / Print Setup 的可注入打印面。
    /// </summary>
    public class ModScanViewChromeAndPrintUiTests
    {
        [AvaloniaFact]
        public void ViewToolbar_Toggle_CheckStateAndVisibilityStayInSync()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                SmokeUi.Pump(4);
                StackPanel toolbar = window.GetVisualDescendants().OfType<StackPanel>()
                    .Single(s => s.Name == "ToolbarPanel");
                MenuItem item = SmokeUi.OpenMenu(window, MenuConstants.ModScanView)
                    .Single(m => (string?)m.Header == MenuConstants.ViewToolbar);

                Assert.True(item.IsChecked);
                Assert.True(toolbar.IsVisible);

                item.IsChecked = false;
                SmokeUi.Pump(3);
                Assert.False(window.Shell.ShowToolbar);
                Assert.False(toolbar.IsVisible);

                window.Shell.ShowToolbar = true;
                SmokeUi.Pump(3);
                Assert.True(item.IsChecked);
                Assert.True(toolbar.IsVisible);
            }
            finally
            {
                SmokeUi.CloseModScan(window);
            }
        }

        [AvaloniaFact]
        public void ViewStatusBar_Toggle_CheckStateAndVisibilityStayInSync()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                SmokeUi.Pump(4);
                Border statusBar = window.GetVisualDescendants().OfType<Border>()
                    .Single(b => b.Name == "StatusBarPanel");
                MenuItem item = SmokeUi.OpenMenu(window, MenuConstants.ModScanView)
                    .Single(m => (string?)m.Header == MenuConstants.ViewStatusBar);

                Assert.True(item.IsChecked);
                Assert.True(statusBar.IsVisible);

                item.IsChecked = false;
                SmokeUi.Pump(3);
                Assert.False(window.Shell.ShowStatusBar);
                Assert.False(statusBar.IsVisible);

                window.Shell.ShowStatusBar = true;
                SmokeUi.Pump(3);
                Assert.True(item.IsChecked);
                Assert.True(statusBar.IsVisible);
            }
            finally
            {
                SmokeUi.CloseModScan(window);
            }
        }

        [AvaloniaFact]
        public void ViewDisplayBar_Toggle_CheckStateAndVisibilityStayInSync()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                SmokeUi.Pump(4);
                ItemsControl displayBar = window.GetVisualDescendants().OfType<ItemsControl>()
                    .Single(ic => ic.Name == "DisplayBarPanel");
                MenuItem item = SmokeUi.OpenMenu(window, MenuConstants.ModScanView)
                    .Single(m => (string?)m.Header == MenuConstants.ViewDisplayBar);

                Assert.True(item.IsChecked);
                Assert.True(displayBar.IsVisible);

                item.IsChecked = false;
                SmokeUi.Pump(3);
                Assert.False(window.Shell.ShowDisplayBar);
                Assert.False(displayBar.IsVisible);

                window.Shell.ShowDisplayBar = true;
                SmokeUi.Pump(3);
                Assert.True(item.IsChecked);
                Assert.True(displayBar.IsVisible);
            }
            finally
            {
                SmokeUi.CloseModScan(window);
            }
        }

        [AvaloniaFact]
        public void ViewConfigMenu_ChangesAllThreeColorsAndFont_AndRepaintsTheDataArea()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                SmokeUi.Pump(4);
                ModScanShellViewModel shell = window.Shell;
                List<MenuItem> view = SmokeUi.OpenMenu(window, MenuConstants.ModScanView).ToList();
                MenuItem config = view.Single(m => (string?)m.Header == MenuConstants.ViewConfig);
                Assert.True(config.IsEnabled, "View ▸ Config must no longer be a gray placeholder");

                // Background
                SmokeUi.ActivateMenuItem(window, view.Single(m => (string?)m.Header == MenuConstants.ViewConfigBackground));
                ColorConfigWindow bgDialog = SmokeUi.OwnedDialog<ColorConfigWindow>(window);
                bgDialog.ViewModel.ColorHex = "#102030";
                Assert.True(SmokeUi.PressUntil(bgDialog, SmokeUi.ButtonByText(bgDialog, ClassicText.OkButton),
                    () => SmokeUi.NoDialogOpen<ColorConfigWindow>(window)), DialogStillOpen(bgDialog));
                Assert.Equal("#102030", shell.Appearance.BackgroundColor);

                // Foreground
                SmokeUi.ActivateMenuItem(window, view.Single(m => (string?)m.Header == MenuConstants.ViewConfigForeground));
                ColorConfigWindow fgDialog = SmokeUi.OwnedDialog<ColorConfigWindow>(window);
                fgDialog.ViewModel.ColorHex = "#FFFFFF";
                Assert.True(SmokeUi.PressUntil(fgDialog, SmokeUi.ButtonByText(fgDialog, ClassicText.OkButton),
                    () => SmokeUi.NoDialogOpen<ColorConfigWindow>(window)), DialogStillOpen(fgDialog));
                Assert.Equal("#FFFFFF", shell.Appearance.ForegroundColor);

                // Status
                SmokeUi.ActivateMenuItem(window, view.Single(m => (string?)m.Header == MenuConstants.ViewConfigStatus));
                ColorConfigWindow statusDialog = SmokeUi.OwnedDialog<ColorConfigWindow>(window);
                statusDialog.ViewModel.ColorHex = "#00FF00";
                Assert.True(SmokeUi.PressUntil(statusDialog, SmokeUi.ButtonByText(statusDialog, ClassicText.OkButton),
                    () => SmokeUi.NoDialogOpen<ColorConfigWindow>(window)), DialogStillOpen(statusDialog));
                Assert.Equal("#00FF00", shell.Appearance.StatusColor);

                // Font
                SmokeUi.ActivateMenuItem(window, view.Single(m => (string?)m.Header == MenuConstants.ViewConfigFont));
                FontConfigWindow fontDialog = SmokeUi.OwnedDialog<FontConfigWindow>(window);
                fontDialog.ViewModel.FontFamilyText = "Courier New";
                fontDialog.ViewModel.FontSizeText = "18";
                Assert.True(SmokeUi.PressUntil(fontDialog, SmokeUi.ButtonByText(fontDialog, ClassicText.OkButton),
                    () => SmokeUi.NoDialogOpen<FontConfigWindow>(window)));
                Assert.Equal("Courier New", shell.Appearance.FontFamily);
                Assert.Equal(18, shell.Appearance.FontSize);

                SmokeUi.Pump(4);

                ModScanViewModel document = shell.ActiveDocument!;
                Assert.Equal("#102030", document.BackgroundColor);
                Assert.Equal("#FFFFFF", document.ForegroundColor);
                Assert.Equal("#00FF00", document.StatusColor);
                Assert.Equal("Courier New", document.FontFamilyName);
                Assert.Equal(18, document.FontSize);

                // 数据区真的刷到了文档视图：背景 / 前景 / 字体。
                ScrollViewer dataArea = window.GetVisualDescendants().OfType<ScrollViewer>()
                    .Single(s => s.Name == "DataArea");
                Assert.Equal(Color.Parse("#102030"), Assert.IsType<SolidColorBrush>(dataArea.Background).Color);

                TextBlock cell = dataArea.GetVisualDescendants().OfType<TextBlock>()
                    .First(tb => tb.DataContext is DataPointViewModel);
                Assert.Equal(Color.Parse("#FFFFFF"), Assert.IsType<SolidColorBrush>(cell.Foreground).Color);
                Assert.Equal("Courier New", cell.FontFamily.Name);
                Assert.Equal(18, cell.FontSize);

                TextBlock status = window.GetVisualDescendants().OfType<TextBlock>()
                    .First(tb => tb.DataContext is ModScanShellViewModel && tb.Text == document.StatusText);
                Assert.Equal(Color.Parse("#00FF00"), Assert.IsType<SolidColorBrush>(status.Foreground).Color);
            }
            finally
            {
                SmokeUi.CloseModScan(window);
            }
        }

        [AvaloniaFact]
        public void FilePrint_UsesInjectedSink_AndModScanFileMenuHasNoPrintPreview_AndSetupStoresOutputPath()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            string dir = Path.Combine(Path.GetTempPath(), "modscan-ui-print-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                SmokeUi.Pump(4);
                ModScanShellViewModel shell = window.Shell;
                MemoryPrintSink sink = new();
                shell.PrintSink = sink;

                List<MenuItem> file = SmokeUi.OpenMenu(window, MenuConstants.ModScanFile).ToList();
                MenuItem print = file.Single(m => (string?)m.Header == MenuConstants.FilePrint);
                Assert.True(print.IsEnabled, "File ▸ Print... is still disabled");

                // 参考件实测：
                // ModScan32 的 File 菜单没有 Print Preview（只有 ModSim32 有）。
                Assert.DoesNotContain(file, m => (string?)m.Header == MenuConstants.FilePrintPreview);

                SmokeUi.ActivateMenuItem(window, print);
                Assert.True(SmokeUi.PumpUntil(() => sink.Text is not null), "File ▸ Print... did not write to the sink");
                string expected = shell.ActiveDocument!.RenderPrintSnapshot();
                Assert.Equal(expected, sink.Text);
                Assert.Contains("Device Id:", sink.Text!);
                Assert.All(shell.ActiveDocument.Points, p => Assert.Contains(p.Text, sink.Text!));

                MenuItem setup = file.Single(m => (string?)m.Header == MenuConstants.FilePrintSetup);
                Assert.True(setup.IsEnabled, "File ▸ Print Setup... is still disabled");
                SmokeUi.ActivateMenuItem(window, setup);
                PrintSetupWindow setupWindow = SmokeUi.OwnedDialog<PrintSetupWindow>(window);
                string outputPath = Path.Combine(dir, "snapshot.txt");
                setupWindow.ViewModel.OutputPath = outputPath;
                SmokeUi.Pump(4);
                setupWindow.Accept();
                Assert.True(SmokeUi.PumpUntil(() => SmokeUi.NoDialogOpen<PrintSetupWindow>(window)));
                Assert.Equal(outputPath, shell.PrintOutputPath);

                // Print Setup 指定的输出路径就是 Print... 的落盘目标（无需真打印机）。
                shell.PrintSink = null;
                SmokeUi.ActivateMenuItem(window, print);
                Assert.True(SmokeUi.PumpUntil(() => File.Exists(outputPath)), "Print... did not write the configured snapshot file");
                Assert.Equal(expected, File.ReadAllText(outputPath));
            }
            finally
            {
                SmokeUi.CloseModScan(window);
                Directory.Delete(dir, recursive: true);
            }
        }

        /// <summary>对话框没关掉时的现场：确认/颜色文本/校验错误/可见性/归属窗口数/点击点命中。</summary>
        private static string DialogStillOpen(ColorConfigWindow dialog)
        {
            string state =
                $"dialog still open: confirmed={dialog.Confirmed}, colorHex='{dialog.ViewModel.ColorHex}', " +
                $"error='{dialog.ViewModel.ErrorText}', isVisible={dialog.IsVisible}, " +
                $"owned={(dialog.Owner as Window)?.OwnedWindows.Count}";
            try
            {
                Button ok = SmokeUi.ButtonByText(dialog, ClassicText.OkButton);
                state += $", okBounds={ok.Bounds}, hit={SmokeUi.HitAt(dialog, SmokeUi.CentreOf(dialog, ok))}";
            }
            catch (Exception ex)
            {
                state += $", diag-failed={ex.GetType().Name}";
            }

            return state;
        }
    }
}
