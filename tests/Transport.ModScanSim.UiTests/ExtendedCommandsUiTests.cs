using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ModCommon.Models;
using ModCommon.Services;
using ModScanSharp.ViewModels;
using ModScanSharp.Views;
using Transport;
using Transport.Modbus.Codec;
using Xunit;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     Setup ▸ Extended 四条命令的窗口层锁（parity §4.5）：
    ///     Force Coils（FC15）/ Preset Regs（FC16）两级对话框、Mask Write（FC22）的 16+16 位、
    ///     User Msg 的结果编辑框；以及 Setup ▸ Extended 菜单项真正打开各自对话框。
    /// </summary>
    public class ExtendedCommandsUiTests
    {
        // ── Force Coils（FC15）─────────────────────────────────────────

        [AvaloniaFact]
        public void ForceCoils_FirstLevel_ShowsTheReferenceControlTable()
        {
            ForceCoilsWindow dialog = new(new ForceCoilsDialogViewModel(new ModScanViewModel()));
            UiWindow.Show(dialog);
            try
            {
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(MenuConstants.ForceCoilsTitle, dialog.Title);
                List<string> texts = Texts(dialog);
                Assert.Contains(MenuConstants.SlaveDeviceLabel, texts);
                Assert.Contains(MenuConstants.AddressFieldLabel, texts);
                Assert.Contains(MenuConstants.NumberOfPointsLabel, texts);

                Assert.Equal("1", dialog.ViewModel.NodeText);
                Assert.Equal("0", dialog.ViewModel.AddressText); // default definition row 0001 → wire 0
                Assert.Equal("1", dialog.ViewModel.CountText);
                Assert.NotNull(ButtonByText(dialog, ClassicText.OkButton));
                Assert.NotNull(ButtonByText(dialog, ClassicText.CancelButton));
            }
            finally
            {
                dialog.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        [AvaloniaFact]
        public void ForceCoils_InvalidCount_StaysOnTheFirstLevel()
        {
            ForceCoilsDialogViewModel vm = new(new ModScanViewModel()) { CountText = "0" };
            ForceCoilsWindow dialog = new(vm);
            UiWindow.Show(dialog);
            try
            {
                Dispatcher.UIThread.RunJobs();
                SmokeUi.Press(dialog, ButtonByText(dialog, ClassicText.OkButton));

                Assert.False(SmokeUi.PumpUntil(() => dialog.OwnedWindows.OfType<ForceCoilsValuesWindow>().Any(), 300),
                    "invalid point count must not open the second level");
                Assert.True(dialog.IsVisible);
            }
            finally
            {
                dialog.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        [AvaloniaFact]
        public void ForceCoils_Ok_OpensSecondLevel_WithOnOffRadiosInAScrollViewer_AndAppliesFC15()
        {
            UiEchoTransport transport = new();
            ModScanViewModel document = Connect(transport);
            try
            {
                ForceCoilsDialogViewModel vm = new(document) { CountText = "3" };
                ForceCoilsWindow dialog = new(vm);
                UiWindow.Show(dialog);
                try
                {
                    Dispatcher.UIThread.RunJobs();
                    SmokeUi.Press(dialog, ButtonByText(dialog, ClassicText.OkButton));
                    Assert.True(SmokeUi.PumpUntil(() => dialog.OwnedWindows.OfType<ForceCoilsValuesWindow>().Any()),
                        "second-level Force Coils dialog did not open");

                    ForceCoilsValuesWindow values = dialog.OwnedWindows.OfType<ForceCoilsValuesWindow>().Single();
                    SmokeUi.Pump(4);
                    Assert.Equal(MenuConstants.ForceCoilsValuesTitle, values.Title);

                    // 每个线圈：一行标签 + ON/OFF 两个单选。
                    List<RadioButton> radios = PixelAssert.Flatten(values).OfType<RadioButton>().ToList();
                    Assert.Equal(6, radios.Count);
                    Assert.Equal(3, radios.Count(r => r.Content as string == MenuConstants.CoilOnLabel));
                    Assert.Equal(3, radios.Count(r => r.Content as string == MenuConstants.CoilOffLabel));
                    Assert.Contains("00001", Texts(values));

                    ScrollViewer scroll = PixelAssert.Flatten(values).OfType<ScrollViewer>().Single();
                    Assert.Equal(ScrollBarVisibility.Visible, scroll.VerticalScrollBarVisibility);

                    // 单选通过 TwoWay 绑定回 VM：第 1、3 个线圈置 ON。
                    RadioButton firstOn = radios.Single(r => r.GroupName == "Coil0" && (string?)r.Content == MenuConstants.CoilOnLabel);
                    RadioButton thirdOn = radios.Single(r => r.GroupName == "Coil2" && (string?)r.Content == MenuConstants.CoilOnLabel);
                    firstOn.IsChecked = true;
                    thirdOn.IsChecked = true;
                    SmokeUi.Pump(4);
                    Assert.True(vm.Points[0].IsOn);
                    Assert.False(vm.Points[0].IsOff);
                    Assert.True(vm.Points[2].IsOn);

                    SmokeUi.Press(values, ButtonByText(values, ClassicText.OkButton));
                    Assert.True(SmokeUi.PumpUntil(() => !dialog.OwnedWindows.OfType<ForceCoilsValuesWindow>().Any()),
                        "second-level dialog did not close after OK");
                    Assert.True(SmokeUi.PumpUntil(() => !dialog.IsVisible), "first-level dialog did not close");
                    Assert.True(dialog.Confirmed);
                    Assert.True(values.Confirmed);

                    byte[] frame = transport.Sent[^1];
                    Assert.Equal(0x0F, frame[7]);
                    Assert.Equal(0x00, frame[8]);
                    Assert.Equal(0x00, frame[9]);   // address 0
                    Assert.Equal(0x00, frame[10]);
                    Assert.Equal(0x03, frame[11]);  // quantity 3
                    Assert.Equal(0x01, frame[12]);
                    Assert.Equal(0b00000101, frame[13]);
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
            }
        }

        // ── Preset Regs（FC16）────────────────────────────────────────

        [AvaloniaFact]
        public void PresetRegs_FirstLevel_ShowsTheReferenceControlTable()
        {
            PresetRegsWindow dialog = new(new PresetRegsDialogViewModel(new ModScanViewModel()));
            UiWindow.Show(dialog);
            try
            {
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(MenuConstants.PresetRegsTitle, dialog.Title);
                List<string> texts = Texts(dialog);
                Assert.Contains(MenuConstants.SlaveDeviceLabel, texts);
                Assert.Contains(MenuConstants.AddressFieldLabel, texts);
                Assert.Contains(MenuConstants.NumberOfPointsLabel, texts);
                Assert.NotNull(ButtonByText(dialog, ClassicText.OkButton));
                Assert.NotNull(ButtonByText(dialog, ClassicText.CancelButton));
            }
            finally
            {
                dialog.Close();
                Dispatcher.UIThread.RunJobs();
            }
        }

        [AvaloniaFact]
        public void PresetRegs_SecondLevel_FollowsTheDisplayFormat_AndAppliesFC16()
        {
            UiEchoTransport transport = new();
            ModScanViewModel document = Connect(transport);
            document.DisplayFormat = DisplayFormat.Hex;
            try
            {
                PresetRegsDialogViewModel vm = new(document) { CountText = "2" };
                PresetRegsWindow dialog = new(vm);
                UiWindow.Show(dialog);
                try
                {
                    Dispatcher.UIThread.RunJobs();
                    SmokeUi.Press(dialog, ButtonByText(dialog, ClassicText.OkButton));
                    Assert.True(SmokeUi.PumpUntil(() => dialog.OwnedWindows.OfType<PresetRegsValuesWindow>().Any()),
                        "second-level Preset Regs dialog did not open");

                    PresetRegsValuesWindow values = dialog.OwnedWindows.OfType<PresetRegsValuesWindow>().Single();
                    SmokeUi.Pump(4);
                    Assert.Equal(MenuConstants.PresetRegsValuesTitle, values.Title);

                    // 两行寄存器（十六进制初始文本 "0000"）+ To File / From File + 滚动条。
                    List<TextBox> boxes = PixelAssert.Flatten(values).OfType<TextBox>().ToList();
                    Assert.Equal(2, boxes.Count);
                    Assert.All(boxes, b => Assert.Equal("0000", b.Text));
                    Assert.NotNull(ButtonByText(values, MenuConstants.ToFileButton));
                    Assert.NotNull(ButtonByText(values, MenuConstants.FromFileButton));
                    ScrollViewer scroll = PixelAssert.Flatten(values).OfType<ScrollViewer>()
                        .Single(s => s.Name == "RegisterScroll");
                    Assert.Equal(ScrollBarVisibility.Visible, scroll.VerticalScrollBarVisibility);

                    // 进制随显示格式（Hex）：000A / 00FF。
                    boxes[0].Text = "000A";
                    boxes[1].Text = "00FF";
                    SmokeUi.Pump(4);

                    SmokeUi.Press(values, ButtonByText(values, ClassicText.OkButton));
                    Assert.True(SmokeUi.PumpUntil(() => !dialog.OwnedWindows.OfType<PresetRegsValuesWindow>().Any()),
                        "second-level Preset Regs dialog did not close after OK");
                    Assert.True(SmokeUi.PumpUntil(() => !dialog.IsVisible));
                    Assert.True(dialog.Confirmed);

                    byte[] frame = transport.Sent[^1];
                    Assert.Equal(0x10, frame[7]);
                    Assert.Equal(0x00, frame[8]);
                    Assert.Equal(0x00, frame[9]);   // default 0001 → wire 0
                    Assert.Equal(0x00, frame[10]);
                    Assert.Equal(0x02, frame[11]);
                    Assert.Equal(0x04, frame[12]);
                    Assert.Equal(new byte[] { 0x00, 0x0A, 0x00, 0xFF }, frame[13..17]);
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
            }
        }

        [AvaloniaFact]
        public void PresetRegs_ToFileFromFile_UsesTheInjectedPaths()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-presetregs-ui-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "regs.txt");
                PresetRegsDialogViewModel vm = new(new ModScanViewModel()) { CountText = "2" };
                vm.BuildRegisters();

                PresetRegsValuesWindow window = new(vm)
                {
                    ToFilePicker = () => Task.FromResult<string?>(path),
                    FromFilePicker = () => Task.FromResult<string?>(path),
                };
                UiWindow.Show(window);
                try
                {
                    Dispatcher.UIThread.RunJobs();
                    List<TextBox> boxes = PixelAssert.Flatten(window).OfType<TextBox>().ToList();
                    boxes[0].Text = "10";
                    boxes[1].Text = "20";
                    SmokeUi.Pump(4);

                    SmokeUi.Press(window, ButtonByText(window, MenuConstants.ToFileButton));
                    Assert.True(SmokeUi.PumpUntil(() => File.Exists(path)), "To File wrote nothing");
                    Assert.Equal("10\n20\n", File.ReadAllText(path));

                    boxes[0].Text = "0";
                    boxes[1].Text = "0";
                    SmokeUi.Pump(4);

                    SmokeUi.Press(window, ButtonByText(window, MenuConstants.FromFileButton));
                    Assert.True(SmokeUi.PumpUntil(() => boxes[0].Text == "10" && boxes[1].Text == "20"),
                        $"From File did not restore the values (now '{boxes[0].Text}','{boxes[1].Text}')");
                }
                finally
                {
                    window.Close();
                    Dispatcher.UIThread.RunJobs();
                }
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        // ── Mask Write（FC22）────────────────────────────────────────

        [AvaloniaFact]
        public void MaskWrite_HasTwoGroupsOfSixteenBitCheckboxes_AndAppliesFC22()
        {
            UiEchoTransport transport = new();
            ModScanViewModel document = Connect(transport);
            try
            {
                MaskWriteDialogViewModel vm = new(document, 0x00F2, 0x0025);
                MaskWriteWindow dialog = new(vm);
                UiWindow.Show(dialog);
                try
                {
                    Dispatcher.UIThread.RunJobs();

                    Assert.Equal(MenuConstants.MaskWriteTitle, dialog.Title);
                    List<string> texts = Texts(dialog);
                    Assert.Contains(MenuConstants.NodeFieldLabel, texts);
                    Assert.Contains(MenuConstants.AddressFieldLabel, texts);
                    Assert.Contains(MenuConstants.AndMaskGroup, texts);
                    Assert.Contains(MenuConstants.OrMaskGroup, texts);
                    Assert.Contains("0x00F2", texts);
                    Assert.Contains("0x0025", texts);

                    // 两组各 16 个位复选框（4-4-4-4 分组，位权文字 8/4/2/1）。
                    List<CheckBox> bits = PixelAssert.Flatten(dialog).OfType<CheckBox>()
                        .Where(c => c.DataContext is MaskBitViewModel).ToList();
                    Assert.Equal(32, bits.Count);
                    Assert.Equal(8, bits.Count(c => (string?)c.Content == "8"));
                    Assert.Equal(8, bits.Count(c => (string?)c.Content == "4"));
                    Assert.Equal(8, bits.Count(c => (string?)c.Content == "2"));
                    Assert.Equal(8, bits.Count(c => (string?)c.Content == "1"));

                    // 勾上 AND mask 的 bit0（0x00F2 → 0x00F3），十六进制读数跟着变。
                    MaskBitViewModel andBit0 = vm.AndBits.Single(b => b.Bit == 0);
                    Assert.False(andBit0.IsOn);
                    CheckBox box = bits.Single(c => ReferenceEquals(c.DataContext, andBit0));
                    box.IsChecked = true;
                    SmokeUi.Pump(4);
                    Assert.True(andBit0.IsOn);
                    Assert.Equal((ushort)0x00F3, vm.AndMask);
                    Assert.Contains("0x00F3", Texts(dialog));

                    SmokeUi.Press(dialog, ButtonByText(dialog, MenuConstants.MaskWriteUpdateButton));
                    Assert.True(SmokeUi.PumpUntil(() => !dialog.IsVisible), "Mask Write dialog did not close after Update");
                    Assert.True(dialog.Confirmed);

                    byte[] frame = transport.Sent[^1];
                    Assert.Equal(0x16, frame[7]);
                    Assert.Equal(0x00, frame[8]);
                    Assert.Equal(0x00, frame[9]);   // default 0001 → wire 0
                    Assert.Equal(0x00, frame[10]);
                    Assert.Equal(0xF3, frame[11]);
                    Assert.Equal(0x00, frame[12]);
                    Assert.Equal(0x25, frame[13]);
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
            }
        }

        // ── User Msg ──────────────────────────────────────────────────

        [AvaloniaFact]
        public void UserMsg_SendsTheCommand_ShowsTheResponse_AndNeverCounts()
        {
            UiEchoTransport transport = new() { RawResponse = [0x01, 0x03, 0x02, 0x00, 0x0A] };
            ModScanViewModel document = Connect(transport);
            try
            {
                document.ResetCountersCommand.Execute(null);
                UserMsgDialogViewModel vm = new(document);
                UserMsgWindow dialog = new(vm);
                UiWindow.Show(dialog);
                try
                {
                    Dispatcher.UIThread.RunJobs();

                    Assert.Equal(MenuConstants.UserMsgTitle, dialog.Title);
                    List<string> texts = Texts(dialog);
                    Assert.Contains(MenuConstants.UserMsgCommandLabel, texts);
                    Assert.Contains(MenuConstants.UserMsgResponseLabel, texts);

                    TextBox command = PixelAssert.Flatten(dialog).OfType<TextBox>()
                        .Single(t => t.Name == "CommandBox");
                    TextBox response = PixelAssert.Flatten(dialog).OfType<TextBox>()
                        .Single(t => t.Name == "ResponseBox");
                    Assert.True(response.IsReadOnly);

                    command.Text = "01 03 00 00 00 01";
                    SmokeUi.Pump(4);
                    Assert.Equal("01 03 00 00 00 01", vm.CommandText);

                    SmokeUi.Press(dialog, ButtonByText(dialog, MenuConstants.UserMsgSendButton));
                    Assert.True(SmokeUi.PumpUntil(() => response.Text == "01 03 02 00 0A"),
                        $"response box did not show the result (now '{response.Text}')");

                    // 🔴 不计入消息计数器。
                    Assert.Equal(0, document.TxCount);
                    Assert.Equal(0, document.RxCount);
                    Assert.Equal(0, document.PollCount);
                    Assert.Equal(0, document.ValidResponses);

                    SmokeUi.Press(dialog, ButtonByText(dialog, MenuConstants.UserMsgCloseButton));
                    Assert.True(SmokeUi.PumpUntil(() => !dialog.IsVisible), "User Msg dialog did not close");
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
            }
        }

        // ── Setup ▸ Extended 菜单接线 ─────────────────────────────────

        [AvaloniaFact]
        public void ExtendedMenu_IsEnabled_AndOpensEachOfTheFourDialogs()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                List<MenuItem> setupItems = SmokeUi.OpenMenu(window, MenuConstants.ModScanSetup).ToList();
                MenuItem extended = setupItems.Single(m => (string?)m.Header == MenuConstants.SetupExtended);
                Assert.True(extended.IsEnabled, "Setup ▸ Extended is still disabled");

                MenuItem forceCoils = setupItems.Single(m => (string?)m.Header == MenuConstants.ExtendedForceCoils);
                MenuItem presetRegs = setupItems.Single(m => (string?)m.Header == MenuConstants.ExtendedPresetRegs);
                MenuItem maskWrite = setupItems.Single(m => (string?)m.Header == MenuConstants.ExtendedMaskWrite);
                MenuItem userMsg = setupItems.Single(m => (string?)m.Header == MenuConstants.ExtendedUserMsg);

                SmokeUi.ActivateMenuItem(window, forceCoils);
                ForceCoilsWindow forceDialog = SmokeUi.OwnedDialog<ForceCoilsWindow>(window);
                Assert.Same(window.Shell.ActiveDocument, forceDialog.ViewModel.Document);
                forceDialog.Close();
                Assert.True(SmokeUi.PumpUntil(() => SmokeUi.NoDialogOpen<ForceCoilsWindow>(window)));

                SmokeUi.ActivateMenuItem(window, presetRegs);
                PresetRegsWindow presetDialog = SmokeUi.OwnedDialog<PresetRegsWindow>(window);
                Assert.Same(window.Shell.ActiveDocument, presetDialog.ViewModel.Document);
                presetDialog.Close();
                Assert.True(SmokeUi.PumpUntil(() => SmokeUi.NoDialogOpen<PresetRegsWindow>(window)));

                SmokeUi.ActivateMenuItem(window, maskWrite);
                MaskWriteWindow maskDialog = SmokeUi.OwnedDialog<MaskWriteWindow>(window);
                Assert.Same(window.Shell.ActiveDocument, maskDialog.ViewModel.Document);
                maskDialog.Close();
                Assert.True(SmokeUi.PumpUntil(() => SmokeUi.NoDialogOpen<MaskWriteWindow>(window)));

                SmokeUi.ActivateMenuItem(window, userMsg);
                UserMsgWindow userDialog = SmokeUi.OwnedDialog<UserMsgWindow>(window);
                Assert.Same(window.Shell.ActiveDocument, userDialog.ViewModel.Document);
                userDialog.Close();
                Assert.True(SmokeUi.PumpUntil(() => SmokeUi.NoDialogOpen<UserMsgWindow>(window)));
            }
            finally
            {
                SmokeUi.CloseModScan(window);
            }
        }

        // ── helpers ───────────────────────────────────────────────────

        private static List<string> Texts(Window dialog) =>
            PixelAssert.Flatten(dialog).OfType<TextBlock>()
                .Where(t => t.Text is not null)
                .Select(t => t.Text!)
                .ToList();

        private static Button ButtonByText(Window dialog, string text) =>
            PixelAssert.Flatten(dialog).OfType<Button>()
                .Single(b => string.Equals(b.Content as string, text, StringComparison.Ordinal));

        private static ModScanViewModel Connect(UiEchoTransport transport)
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

        /// <summary>
        ///     Minimal Modbus/TCP slave double (MBAP reads → zeros; writes → echoing PDU;
        ///     FC22 → full PDU echo). A non-MBAP frame (raw User Msg command) is answered
        ///     once with <see cref="RawResponse" />.
        /// </summary>
        private sealed class UiEchoTransport : ITransport
        {
            private bool _rawServed;

            public List<byte[]> Sent { get; } = [];

            public byte[]? LastSent => Sent.Count > 0 ? Sent[^1] : null;

            public byte[]? RawResponse { get; set; }

            public string ConnectionToken => "ui-echo";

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
                byte[] request = LastSent ?? [];
                byte[] response;
                if (IsMbap(request))
                {
                    response = BuildMbapResponse(request);
                }
                else if (!_rawServed && RawResponse is not null)
                {
                    _rawServed = true;
                    response = RawResponse;
                }
                else
                {
                    return ValueTask.FromResult(0);
                }

                int n = Math.Min(response.Length, buffer.Length);
                response.AsMemory(0, n).CopyTo(buffer);
                return ValueTask.FromResult(n);
            }

            public ValueTask DisposeAsync()
            {
                IsConnected = false;
                return ValueTask.CompletedTask;
            }

            private static bool IsMbap(byte[] frame) =>
                frame.Length >= 7
                && frame[2] == 0x00
                && frame[3] == 0x00
                && (((frame[4] << 8) | frame[5]) + 6) == frame.Length;

            private static byte[] BuildMbapResponse(byte[] request)
            {
                byte fc = request[7];
                int quantity = request.Length >= 12 ? (request[10] << 8) | request[11] : 0;

                byte[] pdu = fc switch
                {
                    0x01 or 0x02 => ReadResponse(fc, (quantity + 7) / 8),
                    0x03 or 0x04 => ReadResponse(fc, quantity * 2),
                    0x16 => request[7..14],
                    _ => request[7..12],
                };

                byte[] frame = new byte[7 + pdu.Length];
                frame[0] = request[0];
                frame[1] = request[1];
                int length = pdu.Length + 1;
                frame[4] = (byte)(length >> 8);
                frame[5] = (byte)length;
                frame[6] = request[6];
                pdu.CopyTo(frame.AsSpan(7));
                return frame;
            }

            private static byte[] ReadResponse(byte fc, int byteCount)
            {
                byte[] pdu = new byte[2 + byteCount];
                pdu[0] = fc;
                pdu[1] = (byte)byteCount;
                return pdu;
            }
        }
    }
}
