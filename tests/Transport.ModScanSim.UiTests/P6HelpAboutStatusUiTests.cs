using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using ModCommon.Services;
using ModScanSharp.Views;
using ModSimSharp.Views;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     P6 后半窗口层锁：Help ▸ Topics / Help ▸ About（§4.4 逐字）、
    ///     ModSim Connection ▸ Status（Connection Status Counters）、
    ///     File ▸ Save/Restore Test Config、Dbase Capture / Custom Form 置灰。
    /// </summary>
    public class P6HelpAboutStatusUiTests
    {
        private static Window? WaitOwned(Window owner, Func<Window, bool> predicate)
        {
            SmokeUi.PumpUntil(() => owner.OwnedWindows.Any(predicate), 2000);
            return owner.OwnedWindows.FirstOrDefault(predicate);
        }

        private static List<string> Texts(Window window) =>
            PixelAssert.Flatten(window).OfType<TextBlock>()
                .Select(t => t.Text ?? string.Empty)
                .Where(t => t.Length > 0)
                .ToList();

        [AvaloniaFact]
        public void ModScan_HelpTopics_MenuOpensLocalHelpWindow()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                SmokeUi.Pump(4);
                MenuItem topics = SmokeUi.OpenMenu(window, MenuConstants.ModScanHelp)
                    .Single(m => (string?)m.Header == MenuConstants.HelpTopics);

                Assert.True(topics.IsEnabled, "Help ▸ Help Topics is still disabled");
                SmokeUi.ActivateMenuItem(window, topics);

                Window? help = WaitOwned(window, w => w.Title == "Help Topics");
                Assert.NotNull(help);
                Assert.Contains("Local help topics are not included in this recreation.", Texts(help!));
            }
            finally
            {
                foreach (Window owned in window.OwnedWindows.ToList()) owned.Close();
                SmokeUi.CloseModScan(window);
            }
        }

        /// <summary>
        ///     参考件实测：
        ///     ModSim Help ▸ Topics 在本机（无 WinHelp 引擎）弹一个标题 `ModSim32`、正文
        ///     `Failed to launch help.`、单按钮确定的消息框，不是本地帮助占位窗口。
        /// </summary>
        [AvaloniaFact]
        public void ModSim_HelpTopics_ShowsFailedToLaunchHelpMessageBox()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                SmokeUi.Pump(4);
                MenuItem topics = SmokeUi.OpenMenu(window, MenuConstants.ModSimHelp)
                    .Single(m => (string?)m.Header == MenuConstants.HelpTopics);

                Assert.True(topics.IsEnabled, "ModSim Help ▸ Help Topics is still disabled");
                SmokeUi.ActivateMenuItem(window, topics);

                Window? help = WaitOwned(window, w => w.Title == ClassicText.ModSimTitle);
                Assert.NotNull(help);
                Assert.Contains("Failed to launch help.", Texts(help!));
                Button ok = PixelAssert.Flatten(help!).OfType<Button>()
                    .Single(b => b.Content as string == ClassicText.OkButton);
                SmokeUi.Press(help!, ok);
                Assert.True(SmokeUi.PumpUntil(() => !window.OwnedWindows.Contains(help!)),
                    "OK did not close the Failed to launch help. message box");
            }
            finally
            {
                foreach (Window owned in window.OwnedWindows.ToList()) owned.Close();
                SmokeUi.CloseModSim(window);
            }
        }

        /// <summary>
        ///     参考件实测：
        ///     Print Preview 只存在于 ModSim32（有文档时）；点开给当前文档的只读文本预览。
        /// </summary>
        [AvaloniaFact]
        public void ModSim_PrintPreview_OpensReadOnlyPreviewOfTheCurrentDocument()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                SmokeUi.Pump(4);
                List<MenuItem> file = SmokeUi.OpenMenu(window, MenuConstants.ModSimFile).ToList();
                MenuItem preview = file.Single(m => (string?)m.Header == MenuConstants.FilePrintPreview);
                Assert.True(preview.IsEnabled, "ModSim File ▸ Print Preview is still disabled");

                SmokeUi.ActivateMenuItem(window, preview);

                Window? previewWindow = null;
                Assert.True(SmokeUi.PumpUntil(() => (previewWindow = window.OwnedWindows
                    .FirstOrDefault(w => w.Title == MenuConstants.FilePrintPreview)) is not null),
                    "ModSim File ▸ Print Preview did not open a preview window");
                SmokeUi.Pump(6);

                TextBox box = PixelAssert.Flatten(previewWindow!).OfType<TextBox>()
                    .Single(tb => tb.Name == "PreviewBox");
                Assert.True(box.IsReadOnly);
                string text = box.Text ?? string.Empty;
                Assert.Contains("Device Id:", text);
                Assert.Contains(window.Shell.ActiveDocument!.DeviceIdText, text);
                Assert.All(window.Shell.ActiveDocument.VisiblePoints, p => Assert.Contains(p.Text, text));

                Button cancel = PixelAssert.Flatten(previewWindow!).OfType<Button>()
                    .Single(b => b.Content as string == ClassicText.CancelButton);
                SmokeUi.Press(previewWindow!, cancel);
                Assert.True(SmokeUi.PumpUntil(() => !window.OwnedWindows.Contains(previewWindow!)),
                    "Cancel did not close the ModSim Print Preview window");
            }
            finally
            {
                foreach (Window owned in window.OwnedWindows.ToList()) owned.Close();
                SmokeUi.CloseModSim(window);
            }
        }

        [AvaloniaFact]
        public void ModScan_About_ShowsVerbatimSection44Content()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                SmokeUi.Pump(4);
                MenuItem about = SmokeUi.OpenMenu(window, MenuConstants.ModScanHelp)
                    .Single(m => (string?)m.Header == MenuConstants.AboutModScan);
                SmokeUi.ActivateMenuItem(window, about);

                Window? dialog = WaitOwned(window, w => w.Title == MenuConstants.AboutCaption);
                Assert.NotNull(dialog);
                List<string> texts = Texts(dialog!);
                Assert.Contains("ModScan - (Version 8.A00-10)", texts);
                Assert.Contains("Copyright © 2014", texts);
                Assert.Contains("(OLE/JET Disabled, MMI Disabled)", texts);
                Assert.Contains("Registered To:", texts);
                Assert.Contains("OPTO22", texts);
                Assert.Contains("APT", texts);
                Assert.Contains("Web: http://www.win-tech.com", texts);
                Assert.Contains("Email: support@win-tech.com", texts);
                Assert.Contains("P.O.Box 907, Lewisburg, WV 24901", texts);
                Assert.Contains("(304) 645-5966", texts);
            }
            finally
            {
                foreach (Window owned in window.OwnedWindows.ToList()) owned.Close();
                SmokeUi.CloseModScan(window);
            }
        }

        [AvaloniaFact]
        public void ModSim_About_ShowsLicenseAndVerbatimSection44Content()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                SmokeUi.Pump(4);
                MenuItem about = SmokeUi.OpenMenu(window, MenuConstants.ModSimHelp)
                    .Single(m => (string?)m.Header == MenuConstants.AboutModSim);
                SmokeUi.ActivateMenuItem(window, about);

                Window? dialog = WaitOwned(window, w => w.Title == MenuConstants.AboutModSim);
                Assert.NotNull(dialog);
                List<string> texts = Texts(dialog!);
                Assert.Contains("(OLE/JET Disabled, MMI Disabled)", texts);
                Assert.Contains("Web: http://www.win-tech.com", texts);
                Assert.Contains("Email: support@win-tech.com", texts);
                Assert.Contains("P.O.Box 907, Lewisburg, WV 24901", texts);
                Assert.Contains("(304) 645-5966", texts);
            }
            finally
            {
                foreach (Window owned in window.OwnedWindows.ToList()) owned.Close();
                SmokeUi.CloseModSim(window);
            }
        }

        [AvaloniaFact]
        public void ModSim_ConnectionStatus_OpensConnectionStatusCountersDialog()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                SmokeUi.Pump(4);
                MenuItem status = SmokeUi.OpenMenu(window, MenuConstants.ModSimConnection)
                    .Single(m => (string?)m.Header == MenuConstants.ModSimStatus);
                Assert.True(status.IsEnabled);
                SmokeUi.ActivateMenuItem(window, status);

                Window? dialog = WaitOwned(window, w => w.Title == "Connection Status Counters");
                Assert.NotNull(dialog);
                List<string> texts = Texts(dialog!);
                Assert.Contains("modbus/TCP:", texts);
                for (int i = 1; i <= 9; i++)
                {
                    Assert.Contains($"COMM {i}:", texts);
                }

                Assert.Contains("Valid Messages", texts);
                Assert.Contains("Invalid CRCs", texts);
                Assert.Contains(PixelAssert.Flatten(dialog!).OfType<Button>(), b => b.Content as string == "Reset");
                Assert.Contains(PixelAssert.Flatten(dialog!).OfType<Button>(), b => b.Content as string == "Cancel");
            }
            finally
            {
                foreach (Window owned in window.OwnedWindows.ToList()) owned.Close();
                SmokeUi.CloseModSim(window);
            }
        }

        [AvaloniaFact]
        public void ModSim_TestConfigMenuItems_AreEnabledAndWired()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                SmokeUi.Pump(4);
                List<MenuItem> file = SmokeUi.OpenMenu(window, MenuConstants.ModSimFile).ToList();
                MenuItem save = file.Single(m => (string?)m.Header == MenuConstants.FileSaveTestConfig);
                MenuItem restore = file.Single(m => (string?)m.Header == MenuConstants.FileRestoreTestConfig);

                Assert.True(save.IsEnabled, "File ▸ Save Test Config is still disabled");
                Assert.True(restore.IsEnabled, "File ▸ Restore Test Config is still disabled");
            }
            finally
            {
                foreach (Window owned in window.OwnedWindows.ToList()) owned.Close();
                SmokeUi.CloseModSim(window);
            }
        }

        [AvaloniaFact]
        public void ModScan_DbaseCapture_And_CustomForm_Items_AreDisabled()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                SmokeUi.Pump(4);
                List<MenuItem> all = window.GetLogicalDescendants().OfType<MenuItem>().ToList();
                MenuItem customForm = all.Single(m => (string?)m.Header == MenuConstants.FileCustomForm);
                Assert.False(customForm.IsEnabled, "File ▸ Custom Form must be gray (MMI Disabled)");
                foreach (string child in new[]
                         {
                             MenuConstants.FileCustomFormCreate,
                             MenuConstants.FileCustomFormOpen,
                             MenuConstants.FileCustomFormLock,
                             MenuConstants.FileCustomFormUnLock,
                         })
                {
                    MenuItem item = customForm.Items.OfType<MenuItem>()
                        .Single(m => (string?)m.Header == child);
                    Assert.False(item.IsEnabled, $"File ▸ Custom Form ▸ {child} must be gray (MMI Disabled)");
                }

                MenuItem dbase = all.Single(m => (string?)m.Header == MenuConstants.SetupDbaseCapture);
                Assert.False(dbase.IsEnabled, "Setup ▸ Dbase Capture must be gray (Jet Disabled)");
            }
            finally
            {
                foreach (Window owned in window.OwnedWindows.ToList()) owned.Close();
                SmokeUi.CloseModScan(window);
            }
        }

        [AvaloniaFact]
        public void ModScan_ToolbarHelpButton_OpensHelpTopicsWindow()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                SmokeUi.Pump(6);
                Button helpButton = PixelAssert.Flatten(window).OfType<Button>()
                    .Single(b => b.Content as string == "Hlp");
                Assert.True(helpButton.IsEnabled, "toolbar Help button is still disabled");
                SmokeUi.Press(window, helpButton);

                Window? help = WaitOwned(window, w => w.Title == "Help Topics");
                Assert.NotNull(help);
                Assert.Contains(MenuConstants.HelpTopicsPlaceholder, Texts(help!));
            }
            finally
            {
                foreach (Window owned in window.OwnedWindows.ToList()) owned.Close();
                SmokeUi.CloseModScan(window);
            }
        }

        [AvaloniaFact]
        public void ModSim_SaveRestoreTestConfig_ViaMenu_WithInjectedPickers_RoundTrips()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modsim-p6-ui-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "cfg" + TestConfigFile.Extension);
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                SmokeUi.Pump(4);
                window.Shell.Documents[0].AddressText = "0600";
                window.Shell.Documents[0].LengthText = "5";
                window.Shell.Documents[0].DeviceIdText = "7";
                window.Shell.LastTcpPort = 1502;
                window.Shell.LastSerialPortName = "COM6";

                window.Shell.TestConfigSaveFilePicker = _ => Task.FromResult<string?>(path);
                window.Shell.TestConfigOpenFilePicker = () => Task.FromResult<string?>(path);

                List<MenuItem> file = SmokeUi.OpenMenu(window, MenuConstants.ModSimFile).ToList();
                MenuItem save = file.Single(m => (string?)m.Header == MenuConstants.FileSaveTestConfig);
                SmokeUi.ActivateMenuItem(window, save);
                Assert.True(SmokeUi.PumpUntil(() => File.Exists(path), 2000), "Save Test Config did not write the file");

                window.Shell.Documents[0].AddressText = "0001";
                window.Shell.Documents[0].LengthText = "99";
                window.Shell.LastTcpPort = 502;
                window.Shell.LastSerialPortName = null;

                MenuItem restore = file.Single(m => (string?)m.Header == MenuConstants.FileRestoreTestConfig);
                SmokeUi.ActivateMenuItem(window, restore);
                Assert.True(SmokeUi.PumpUntil(() => window.Shell.Documents[0].AddressText == "0600", 2000),
                    "Restore Test Config did not apply the saved document");

                Assert.Equal("5", window.Shell.Documents[0].LengthText);
                Assert.Equal("7", window.Shell.Documents[0].DeviceIdText);
                Assert.Equal(1502, window.Shell.LastTcpPort);
                Assert.Equal("COM6", window.Shell.LastSerialPortName);
            }
            finally
            {
                foreach (Window owned in window.OwnedWindows.ToList()) owned.Close();
                SmokeUi.CloseModSim(window);
                Directory.Delete(dir, recursive: true);
            }
        }

        [AvaloniaFact]
        public void ModSim_TestConfigMenuItems_AreDisabled_WhenNoDocumentsOpen()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                SmokeUi.Pump(4);
                window.Shell.CloseActiveDocumentCommand.Execute(null);
                SmokeUi.Pump(4);
                Assert.False(window.Shell.HasDocuments);

                MenuItem save = window.GetLogicalDescendants().OfType<MenuItem>()
                    .Single(m => (string?)m.Header == MenuConstants.FileSaveTestConfig);
                MenuItem restore = window.GetLogicalDescendants().OfType<MenuItem>()
                    .Single(m => (string?)m.Header == MenuConstants.FileRestoreTestConfig);
                Assert.False(save.IsEnabled, "Save Test Config must be gray with no documents (reference fresh-start dump)");
                Assert.False(restore.IsEnabled, "Restore Test Config must be gray with no documents (reference fresh-start dump)");
            }
            finally
            {
                foreach (Window owned in window.OwnedWindows.ToList()) owned.Close();
                SmokeUi.CloseModSim(window);
            }
        }

        [AvaloniaFact]
        public void ModSim_ConnectionStatusCounters_ShowsEngineCounts_ResetClearsThem_CancelCloses()
        {
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            try
            {
                SmokeUi.Pump(4);
                window.Shell.Engine.RecordInvalidCrc("COM6");

                MenuItem status = SmokeUi.OpenMenu(window, MenuConstants.ModSimConnection)
                    .Single(m => (string?)m.Header == MenuConstants.ModSimStatus);
                SmokeUi.ActivateMenuItem(window, status);

                Window? dialog = WaitOwned(window, w => w.Title == "Connection Status Counters");
                Assert.NotNull(dialog);
                ConnectionStatusCountersWindow counters = Assert.IsType<ConnectionStatusCountersWindow>(dialog);
                SmokeUi.Pump(6);

                Assert.Equal(10, counters.ViewModel.Channels.Count);
                Assert.Equal(1, counters.ViewModel.Channels[6].InvalidCrcs);
                Assert.Contains(PixelAssert.Flatten(counters).OfType<TextBox>(), tb => tb.Text == "1");

                Button reset = PixelAssert.Flatten(counters).OfType<Button>()
                    .Single(b => b.Content as string == MenuConstants.ConnectionStatusResetButton);
                SmokeUi.Press(counters, reset);
                SmokeUi.Pump(4);

                Assert.Equal(0, window.Shell.Engine.TotalInvalidCrcs);
                Assert.All(counters.ViewModel.Channels, row => Assert.Equal(0, row.InvalidCrcs));
                Assert.All(PixelAssert.Flatten(counters).OfType<TextBox>(), tb => Assert.Equal("0", tb.Text));

                Button cancel = PixelAssert.Flatten(counters).OfType<Button>()
                    .Single(b => b.Content as string == MenuConstants.ConnectionStatusCancelButton);
                SmokeUi.Press(counters, cancel);
                Assert.True(SmokeUi.PumpUntil(() => SmokeUi.NoDialogOpen<ConnectionStatusCountersWindow>(window), 2000),
                    "Cancel did not close Connection Status Counters");
            }
            finally
            {
                foreach (Window owned in window.OwnedWindows.ToList()) owned.Close();
                SmokeUi.CloseModSim(window);
            }
        }
    }
}
