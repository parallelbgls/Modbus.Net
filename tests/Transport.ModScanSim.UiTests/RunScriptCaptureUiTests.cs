using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ModCommon.Models;
using ModCommon.Services;
using ModScanSharp.ViewModels;
using ModScanSharp.Views;
using Transport;
using Transport.Modbus.Codec;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     Setup ▸ Extended ▸ Run Script 与 Setup ▸ Text Capture 的窗口层锁：
    ///     菜单真正接线、Run Script 对话框的路径选择/单步/日志、循环特性对话框、
    ///     Text Capture 的 Capture On/Off 切换。
    /// </summary>
    public class RunScriptCaptureUiTests
    {
        [AvaloniaFact]
        public void Setup_RunScript_OpensDialog_AndTextCaptureMenuIsEnabled()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                List<MenuItem> setup = SmokeUi.OpenMenu(window, MenuConstants.ModScanSetup).ToList();
                MenuItem runScript = setup.Single(m => (string?)m.Header == MenuConstants.ExtendedRunScript);
                Assert.True(runScript.IsEnabled, "Setup ▸ Extended ▸ Run Script is still disabled");

                SmokeUi.ActivateMenuItem(window, runScript);
                RunScriptWindow dialog = SmokeUi.OwnedDialog<RunScriptWindow>(window);
                Assert.Equal(MenuConstants.RunScriptTitle, dialog.Title);
                Assert.Same(window.Shell.ActiveDocument, dialog.ViewModel.Document);
                dialog.Close();
                Assert.True(SmokeUi.PumpUntil(() => SmokeUi.NoDialogOpen<RunScriptWindow>(window)));

                MenuItem capture = setup.Single(m => (string?)m.Header == MenuConstants.SetupTextCapture);
                MenuItem captureOff = setup.Single(m => (string?)m.Header == MenuConstants.SetupCaptureOff);
                Assert.True(capture.IsEnabled, "Setup ▸ Text Capture is still disabled");
                Assert.False(captureOff.IsEnabled, "Capture Off must be gray while not capturing");
            }
            finally
            {
                SmokeUi.CloseModScan(window);
            }
        }

        [AvaloniaFact]
        public void TextCapture_StartsFromTheMenu_AndCaptureOffStopsIt()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-ui-capture-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                string path = Path.Combine(dir, "capture.txt");
                window.TextCaptureFilePicker = () => Task.FromResult<string?>(path);

                List<MenuItem> setup = SmokeUi.OpenMenu(window, MenuConstants.ModScanSetup).ToList();
                MenuItem capture = setup.Single(m => (string?)m.Header == MenuConstants.SetupTextCapture);
                SmokeUi.ActivateMenuItem(window, capture);

                Assert.True(SmokeUi.PumpUntil(() => window.Shell.ActiveDocument!.TextCapture),
                    "Text Capture menu did not start capture");
                Assert.True(File.Exists(path), "Text Capture did not create the capture file");

                MenuItem captureOff = setup.Single(m => (string?)m.Header == MenuConstants.SetupCaptureOff);
                Assert.True(SmokeUi.PumpUntil(() => captureOff.IsEnabled),
                    "Capture Off must be enabled while capturing");

                SmokeUi.ActivateMenuItem(window, captureOff);
                Assert.True(SmokeUi.PumpUntil(() => !window.Shell.ActiveDocument!.TextCapture),
                    "Capture Off did not stop capture");
            }
            finally
            {
                SmokeUi.CloseModScan(window);
                Directory.Delete(dir, recursive: true);
            }
        }

        [AvaloniaFact]
        public void RunScriptWindow_UsesInjectedPickers_StepsAndRuns_WritesLog()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-ui-script-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            UiScriptTransport transport = new();
            ModScanViewModel document = Connect(transport);
            try
            {
                string scriptPath = Path.Combine(dir, "script.csv");
                string logPath = Path.Combine(dir, "results.log");
                File.WriteAllText(scriptPath, """
                    Read A,1,3,0,1,10,T
                    Read B,1,3,0,1,10,D
                    end
                    """);

                DateTimeOffset fixedTime = new(2026, 12, 15, 10, 0, 0, TimeSpan.FromHours(8));
                RunScriptDialogViewModel vm = new(document, () => fixedTime);
                RunScriptWindow dialog = new(vm)
                {
                    ScriptFilePicker = () => Task.FromResult<string?>(scriptPath),
                    LogFilePicker = () => Task.FromResult<string?>(logPath),
                };
                UiWindow.Show(dialog);
                try
                {
                    Dispatcher.UIThread.RunJobs();
                    Assert.Equal(MenuConstants.RunScriptTitle, dialog.Title);
                    List<string> texts = Texts(dialog);
                    Assert.Contains(MenuConstants.RunScriptScriptFileLabel, texts);
                    Assert.Contains(MenuConstants.RunScriptLogFileLabel, texts);
                    Assert.NotNull(ButtonByText(dialog, MenuConstants.RunScriptRunButton));
                    Assert.NotNull(ButtonByText(dialog, MenuConstants.RunScriptStepButton));
                    Assert.NotNull(ButtonByText(dialog, MenuConstants.RunScriptLoopButton));
                    Assert.NotNull(ButtonByText(dialog, MenuConstants.RunScriptCloseButton));

                    Button browseScript = PixelAssert.Flatten(dialog).OfType<Button>()
                        .Single(b => b.Name == "ScriptBrowseButton");
                    SmokeUi.Press(dialog, browseScript);
                    Assert.True(SmokeUi.PumpUntil(() => vm.CaseCount == 2),
                        "Browse script did not load the script cases");
                    Assert.Equal(scriptPath, vm.ScriptPath);

                    Button browseLog = PixelAssert.Flatten(dialog).OfType<Button>()
                        .Single(b => b.Name == "LogBrowseButton");
                    SmokeUi.Press(dialog, browseLog);
                    Assert.True(SmokeUi.PumpUntil(() => vm.LogPath == logPath),
                        "Browse log did not set the log path");

                    Button step = ButtonByText(dialog, MenuConstants.RunScriptStepButton);
                    SmokeUi.Press(dialog, step);
                    Assert.True(SmokeUi.PumpUntil(() => vm.ResultLines.Count == 1),
                        "Step did not execute one case");
                    Assert.Contains("PASS Read A: Data verified", vm.ResultLines[0]);
                    Assert.Equal(["2026-12-15 10:00:00 PASS Read A: Data verified"], File.ReadAllLines(logPath));

                    Button run = ButtonByText(dialog, MenuConstants.RunScriptRunButton);
                    SmokeUi.Press(dialog, run);
                    Assert.True(SmokeUi.PumpUntil(() => vm.ResultLines.Count == 2),
                        "Run did not execute the remaining case");
                    Assert.Contains("PASS Read B: Quantity verified", vm.ResultLines[1]);
                    Assert.Equal(2, File.ReadAllLines(logPath).Length);
                }
                finally
                {
                    if (dialog.IsVisible) dialog.Close();
                    Dispatcher.UIThread.RunJobs();
                }
            }
            finally
            {
                document.DisconnectCommand.Execute(null);
                Directory.Delete(dir, recursive: true);
            }
        }

        [AvaloniaFact]
        public void LoopDialogWindow_ValidatesThenConfirmsTheLoopCharacteristics()
        {
            LoopDialogViewModel vm = new() { LoopCountText = "0" };
            LoopDialogWindow dialog = new(vm);
            UiWindow.Show(dialog);
            try
            {
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(MenuConstants.RunScriptLoopTitle, dialog.Title);
                List<string> texts = Texts(dialog);
                Assert.Contains(MenuConstants.RunScriptLoopCountLabel, texts);
                Assert.Contains(MenuConstants.RunScriptLoopDelayLabel, texts);

                SmokeUi.Press(dialog, ButtonByText(dialog, ClassicText.OkButton));
                Assert.True(dialog.IsVisible, "invalid loop count must keep the dialog open");
                Assert.False(dialog.Confirmed);

                vm.LoopCountText = "3";
                vm.DelayText = "50";
                SmokeUi.Pump(4);
                SmokeUi.Press(dialog, ButtonByText(dialog, ClassicText.OkButton));
                Assert.True(SmokeUi.PumpUntil(() => !dialog.IsVisible), "dialog did not close after OK");
                Assert.True(dialog.Confirmed);
                Assert.Equal(3, dialog.Iterations);
                Assert.Equal(50, dialog.DelayMs);
            }
            finally
            {
                if (dialog.IsVisible) dialog.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        private static List<string> Texts(Window dialog) =>
            PixelAssert.Flatten(dialog).OfType<TextBlock>()
                .Where(t => t.Text is not null)
                .Select(t => t.Text!)
                .ToList();

        private static Button ButtonByText(Window dialog, string text) =>
            PixelAssert.Flatten(dialog).OfType<Button>()
                .Single(b => string.Equals(b.Content as string, text, StringComparison.Ordinal));

        private static ModScanViewModel Connect(UiScriptTransport transport)
        {
            ModScanViewModel document = new(_ => (transport, new ModbusTcpMSpecCodec()));
            document.PollIntervalText = "60000";
            Task connect = document.ConnectCommand.ExecuteAsync(null);
            Assert.True(SmokeUi.PumpUntil(() => connect.IsCompleted), "connect did not finish");
            Assert.True(document.IsConnected, document.LastError);
            document.StopPollCommand.Execute(null);
            Thread.Sleep(80);
            Dispatcher.UIThread.RunJobs();
            document.ResetCountersCommand.Execute(null);
            return document;
        }

        /// <summary>Modbus/TCP slave double: FC03 answers 2 bytes with value 10; echoes MBAP ids.</summary>
        private sealed class UiScriptTransport : ITransport
        {
            public List<byte[]> Sent { get; } = [];

            public string ConnectionToken => "ui-script";
            public bool IsConnected { get; private set; }
            public int ReceiveCapacity => 512;

            public Task ConnectAsync(CancellationToken ct = default)
            {
                IsConnected = true;
                return Task.CompletedTask;
            }

            public Task DisconnectAsync(CancellationToken ct = default)
            {
                IsConnected = false;
                return Task.CompletedTask;
            }

            public Task SendAsync(byte[] data, CancellationToken ct = default)
            {
                Sent.Add(data);
                return Task.CompletedTask;
            }

            public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                byte[] request = Sent.Count > 0 ? Sent[^1] : [];
                byte[] pdu = [0x03, 0x02, 0x00, 0x0A];
                byte[] frame = new byte[7 + pdu.Length];
                if (request.Length >= 7)
                {
                    frame[0] = request[0];
                    frame[1] = request[1];
                    frame[6] = request[6];
                }

                frame[4] = (byte)((pdu.Length + 1) >> 8);
                frame[5] = (byte)(pdu.Length + 1);
                pdu.CopyTo(frame.AsSpan(7));
                int n = Math.Min(frame.Length, buffer.Length);
                frame.AsMemory(0, n).CopyTo(buffer);
                return ValueTask.FromResult(n);
            }

            public ValueTask DisposeAsync()
            {
                IsConnected = false;
                return ValueTask.CompletedTask;
            }
        }
    }
}
