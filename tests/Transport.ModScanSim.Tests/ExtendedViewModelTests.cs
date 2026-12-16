using ModCommon.Models;
using ModCommon.Services;
using ModScanSharp.ViewModels;
using Transport.Modbus.Codec;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     Setup ▸ Extended 四条命令的文档 VM 落点（parity §4.5）：Force Coils / Preset Regs /
    ///     Mask Write 走 <see cref="ModScanEngine" /> 的写路径；User Msg 的结果回到 VM 但
    ///     **绝不增** TxCount / RxCount / PollCount / ValidResponses。
    /// </summary>
    public class ModScanViewModelExtendedTests
    {
        private static async Task<ModScanViewModel> ConnectAsync(ModbusEchoTransport transport)
        {
            ModScanViewModel document = new(_ => (transport, new ModbusTcpMSpecCodec()));
            document.PollIntervalText = "60000";
            await document.ConnectCommand.ExecuteAsync(null);
            Assert.True(document.IsConnected, document.LastError);
            document.StopPollCommand.Execute(null);
            await Task.Delay(80); // 让可能已在途的一轮轮询先落地
            return document;
        }

        [Fact]
        public async Task ApplyForceCoils_PutsAnFC15FrameOnTheWire()
        {
            ModbusEchoTransport transport = new();
            ModScanViewModel document = await ConnectAsync(transport);
            try
            {
                bool ok = await document.ApplyForceCoilsAsync(
                    new ForceCoilsRequest(1, 0x0013, 10),
                    [true, false, true, true, false, false, false, false, true, false]);

                Assert.True(ok, document.LastError);
                byte[] frame = transport.Sent[^1];
                Assert.Equal(0x0F, frame[7]);
                Assert.Equal(0x00, frame[8]);
                Assert.Equal(0x13, frame[9]);
                Assert.Equal(0x00, frame[10]);
                Assert.Equal(0x0A, frame[11]);
                Assert.Equal(0x02, frame[12]);
                Assert.Equal(0x0D, frame[13]);
                Assert.Equal(0x01, frame[14]);
                Assert.Equal(string.Empty, document.LastError);
            }
            finally
            {
                document.DisconnectCommand.Execute(null);
            }
        }

        [Fact]
        public async Task ApplyPresetRegs_PutsAnFC16FrameOnTheWire()
        {
            ModbusEchoTransport transport = new();
            ModScanViewModel document = await ConnectAsync(transport);
            try
            {
                bool ok = await document.ApplyPresetRegsAsync(new PresetRegsRequest(1, 0x0064, 2), [0x1234, 0xABCD]);

                Assert.True(ok, document.LastError);
                byte[] frame = transport.Sent[^1];
                Assert.Equal(0x10, frame[7]);
                Assert.Equal(0x00, frame[8]);
                Assert.Equal(0x64, frame[9]);
                Assert.Equal(0x00, frame[10]);
                Assert.Equal(0x02, frame[11]);
                Assert.Equal(0x04, frame[12]);
                Assert.Equal([0x12, 0x34, 0xAB, 0xCD], frame[13..17]);
                Assert.Equal(string.Empty, document.LastError);
            }
            finally
            {
                document.DisconnectCommand.Execute(null);
            }
        }

        [Fact]
        public async Task ApplyMaskWrite_PutsAnFC22FrameOnTheWire()
        {
            ModbusEchoTransport transport = new();
            ModScanViewModel document = await ConnectAsync(transport);
            try
            {
                bool ok = await document.ApplyMaskWriteAsync(new MaskWriteRequest(1, 0x0004, 0x00F2, 0x0025));

                Assert.True(ok, document.LastError);
                byte[] frame = transport.Sent[^1];
                Assert.Equal(0x16, frame[7]);
                Assert.Equal(0x00, frame[8]);
                Assert.Equal(0x04, frame[9]);
                Assert.Equal(0x00, frame[10]);
                Assert.Equal(0xF2, frame[11]);
                Assert.Equal(0x00, frame[12]);
                Assert.Equal(0x25, frame[13]);
                Assert.Equal(string.Empty, document.LastError);
            }
            finally
            {
                document.DisconnectCommand.Execute(null);
            }
        }

        [Fact]
        public async Task SendUserMessage_ReturnsTheResponse_AndCountersStayUntouched()
        {
            ModbusEchoTransport transport = new() { RawResponse = [0x01, 0x03, 0x02, 0x00, 0x0A] };
            ModScanViewModel document = await ConnectAsync(transport);
            try
            {
                document.ResetCountersCommand.Execute(null);
                Assert.Equal(0, document.TxCount);
                Assert.Equal(0, document.RxCount);

                UserMsgResult result = await document.SendUserMessageAsync("01 03 00 00 00 01");
                await Task.Delay(50);

                Assert.True(result.Success, result.Error);
                Assert.Equal("01 03 02 00 0A", result.ResponseText);
                Assert.Equal([0x01, 0x03, 0x00, 0x00, 0x00, 0x01], transport.Sent[^1]);

                // 🔴 不计入消息计数器。
                Assert.Equal(0, document.TxCount);
                Assert.Equal(0, document.RxCount);
                Assert.Equal(0, document.PollCount);
                Assert.Equal(0, document.ValidResponses);
                Assert.Equal(0, document.Engine.TxCount);
                Assert.Equal(0, document.Engine.RxCount);
            }
            finally
            {
                document.DisconnectCommand.Execute(null);
            }
        }

        [Fact]
        public async Task SendUserMessage_InvalidCommand_ReportsFailure_AndSendsNothing()
        {
            ModbusEchoTransport transport = new();
            ModScanViewModel document = await ConnectAsync(transport);
            try
            {
                int sentBefore = transport.Sent.Count;

                UserMsgResult result = await document.SendUserMessageAsync("zz");

                Assert.False(result.Success);
                Assert.False(string.IsNullOrEmpty(result.Error));
                Assert.Equal(sentBefore, transport.Sent.Count);
            }
            finally
            {
                document.DisconnectCommand.Execute(null);
            }
        }

        [Fact]
        public async Task ExtendedWrites_WithoutConnection_FailWithAnError()
        {
            ModScanViewModel document = new();

            Assert.False(await document.ApplyForceCoilsAsync(new ForceCoilsRequest(1, 0, 1), [true]));
            Assert.False(string.IsNullOrEmpty(document.LastError));
            Assert.False(await document.ApplyPresetRegsAsync(new PresetRegsRequest(1, 0, 1), [1]));
            Assert.False(await document.ApplyMaskWriteAsync(new MaskWriteRequest(1, 0, 0, 0)));

            UserMsgResult send = await document.SendUserMessageAsync("01 03");
            Assert.False(send.Success);
            Assert.False(string.IsNullOrEmpty(send.Error));
        }

        [Fact]
        public void DefaultNodeAndAddress_ComeFromTheDefinitionRow()
        {
            ModScanViewModel document = new() { DeviceIdText = "3", AddressText = "0005" };

            Assert.Equal(3, document.DefaultNode);
            Assert.Equal(4, document.DefaultAddress); // one-based 0005 → wire 4
        }
    }

    /// <summary>Force Coils 两级对话框的 ViewModel 锁。</summary>
    public class ForceCoilsDialogViewModelTests
    {
        [Fact]
        public void FirstLevel_PrefillsFromTheDocument()
        {
            ModScanViewModel document = new() { DeviceIdText = "3", AddressText = "0005" };
            ForceCoilsDialogViewModel vm = new(document);

            Assert.Equal("3", vm.NodeText);
            Assert.Equal("4", vm.AddressText);
            Assert.Equal("1", vm.CountText);
            Assert.Same(document, vm.Document);
        }

        [Fact]
        public void BuildPoints_CreatesOneOnOffPairPerCoil_WithClassicCoilAddresses()
        {
            ModScanViewModel document = new() { DeviceIdText = "1", AddressText = "0001" };
            ForceCoilsDialogViewModel vm = new(document) { CountText = "3" };

            Assert.True(vm.TryBuildRequest(out ForceCoilsRequest request));
            vm.BuildPoints();

            Assert.Equal(3, vm.Points.Count);
            Assert.Equal("00001", vm.Points[0].Label);
            Assert.Equal("00002", vm.Points[1].Label);
            Assert.Equal("00003", vm.Points[2].Label);
            Assert.Equal("Coil0", vm.Points[0].GroupName);
            Assert.Equal("Coil1", vm.Points[1].GroupName);
            Assert.All(vm.Points, p => Assert.False(p.IsOn));
            Assert.Equal(0, request.Address);
        }

        [Fact]
        public void OnOffRadios_AreMutuallyExclusive()
        {
            ModScanViewModel document = new();
            ForceCoilsDialogViewModel vm = new(document) { CountText = "1" };
            vm.BuildPoints();
            CoilPointViewModel point = vm.Points[0];

            point.IsOn = true;
            Assert.True(point.IsOn);
            Assert.False(point.IsOff);

            point.IsOff = true;
            Assert.False(point.IsOn);
            Assert.True(point.IsOff);
        }

        [Fact]
        public void CurrentValues_ReflectsTheCheckedRadios()
        {
            ModScanViewModel document = new() { AddressText = "0001" };
            ForceCoilsDialogViewModel vm = new(document) { CountText = "4" };
            vm.BuildPoints();
            vm.Points[0].IsOn = true;
            vm.Points[2].IsOn = true;

            Assert.Equal([true, false, true, false], vm.CurrentValues());
        }

        [Fact]
        public async Task ApplyAsync_WhenNotConnected_SetsErrorText()
        {
            ModScanViewModel document = new();
            ForceCoilsDialogViewModel vm = new(document) { CountText = "1" };
            vm.BuildPoints();

            Assert.False(await vm.ApplyAsync());
            Assert.True(vm.HasError);
            Assert.False(string.IsNullOrEmpty(vm.ErrorText));
        }
    }

    /// <summary>Preset Regs 两级对话框的 ViewModel 锁（含 To File / From File）。</summary>
    public class PresetRegsDialogViewModelTests
    {
        [Fact]
        public void FirstLevel_PrefillsFromTheDocument_AndCarriesTheDisplayFormat()
        {
            ModScanViewModel document = new()
            {
                DeviceIdText = "2",
                AddressText = "0100",
                DisplayFormat = DisplayFormat.Hex,
            };
            PresetRegsDialogViewModel vm = new(document);

            Assert.Equal("2", vm.NodeText);
            Assert.Equal("99", vm.AddressText);       // one-based 0100 → wire 99
            Assert.Equal("1", vm.CountText);
            Assert.Equal(DisplayFormat.Hex, vm.Format);
        }

        [Fact]
        public void BuildRegisters_UsesTheDisplayFormatForInitialTexts()
        {
            ModScanViewModel document = new() { AddressText = "0100", DisplayFormat = DisplayFormat.Hex };
            PresetRegsDialogViewModel vm = new(document) { CountText = "2" };

            Assert.True(vm.TryBuildRequest(out PresetRegsRequest request));
            vm.BuildRegisters();

            Assert.Equal(2, vm.Registers.Count);
            Assert.Equal("40100", vm.Registers[0].Label);
            Assert.Equal("40101", vm.Registers[1].Label);
            Assert.All(vm.Registers, r => Assert.Equal("0000", r.Text));
            Assert.Equal(99, request.Address);
        }

        [Fact]
        public void BuildRegisters_DecimalFormat_UsesPlainDecimalText()
        {
            ModScanViewModel document = new();
            PresetRegsDialogViewModel vm = new(document) { CountText = "1" };
            vm.BuildRegisters();

            Assert.Equal("0", vm.Registers[0].Text);
        }

        [Fact]
        public void TryCollectValues_ParsesEachRowWithTheDialogFormat()
        {
            ModScanViewModel document = new() { DisplayFormat = DisplayFormat.Hex };
            PresetRegsDialogViewModel vm = new(document) { CountText = "3" };
            vm.BuildRegisters();
            vm.Registers[0].Text = "000A";
            vm.Registers[1].Text = "00FF";
            vm.Registers[2].Text = "0x10";

            Assert.True(vm.TryCollectValues(out ushort[] values, out int failedIndex));
            Assert.Equal([0x000A, 0x00FF, 0x0010], values);
            Assert.Equal(-1, failedIndex);
        }

        [Fact]
        public void TryCollectValues_ReportsTheBadRow()
        {
            ModScanViewModel document = new() { DisplayFormat = DisplayFormat.Hex };
            PresetRegsDialogViewModel vm = new(document) { CountText = "2" };
            vm.BuildRegisters();
            vm.Registers[0].Text = "000A";
            vm.Registers[1].Text = "xyz";

            Assert.False(vm.TryCollectValues(out _, out int failedIndex));
            Assert.Equal(1, failedIndex);
        }

        [Fact]
        public async Task ApplyAsync_WhenNotConnected_SetsErrorText()
        {
            ModScanViewModel document = new();
            PresetRegsDialogViewModel vm = new(document) { CountText = "1" };
            vm.BuildRegisters();

            Assert.False(await vm.ApplyAsync());
            Assert.True(vm.HasError);
        }

        [Fact]
        public void ToFile_ThenFromFile_RoundTripsTheRegisterValues()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-presetregs-vm-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "regs.txt");
                ModScanViewModel document = new();
                PresetRegsDialogViewModel vm = new(document) { CountText = "3" };
                vm.BuildRegisters();
                vm.Registers[0].Text = "10";
                vm.Registers[1].Text = "20";
                vm.Registers[2].Text = "65535";

                Assert.True(vm.SaveToFile(path));
                Assert.True(File.Exists(path));

                // 清空三格，再从文件读回 → 值复原（十进制落盘与显示格式无关）。
                vm.Registers[0].Text = "0";
                vm.Registers[1].Text = "0";
                vm.Registers[2].Text = "0";
                Assert.True(vm.LoadFromFile(path));

                Assert.Equal("10", vm.Registers[0].Text);
                Assert.Equal("20", vm.Registers[1].Text);
                Assert.Equal("65535", vm.Registers[2].Text);
                Assert.False(vm.HasError);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public void FromFile_MissingFile_ReturnsFalse_AndSetsErrorText()
        {
            ModScanViewModel document = new();
            PresetRegsDialogViewModel vm = new(document) { CountText = "1" };
            vm.BuildRegisters();

            Assert.False(vm.LoadFromFile(Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid().ToString("N") + ".txt")));
            Assert.True(vm.HasError);
        }

        [Fact]
        public void FromFile_AdoptsTheFileLength_WhenItDiffersFromThePointCount()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-presetregs-len-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "regs.txt");
                PresetRegsController.SaveValues(path, [1, 2, 3, 4]);

                PresetRegsDialogViewModel vm = new(new ModScanViewModel()) { CountText = "2" };
                vm.BuildRegisters();
                Assert.Equal(2, vm.Registers.Count);

                Assert.True(vm.LoadFromFile(path));
                Assert.Equal(4, vm.Registers.Count);
                Assert.Equal("4", vm.CountText);
                Assert.Equal(new[] { "1", "2", "3", "4" }, vm.Registers.Select(r => r.Text));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }

    /// <summary>Mask Write（FC22）对话框的 ViewModel 锁。</summary>
    public class MaskWriteDialogViewModelTests
    {
        [Fact]
        public void FirstLevel_PrefillsNodeAndAddressFromTheDocument()
        {
            ModScanViewModel document = new() { DeviceIdText = "1", AddressText = "0005" };
            MaskWriteDialogViewModel vm = new(document);

            Assert.Equal("1", vm.NodeText);
            Assert.Equal("4", vm.AddressText);
            Assert.Equal("0xFFFF", vm.AndMaskHex);
            Assert.Equal("0x0000", vm.OrMaskHex);
        }

        [Fact]
        public void Bits_AreSixteenPerGroup_DisplayedFromMsbInFourNibbles()
        {
            MaskWriteDialogViewModel vm = new(new ModScanViewModel());

            Assert.Equal(16, vm.AndBits.Count);
            Assert.Equal(16, vm.OrBits.Count);
            Assert.Equal(4, vm.AndNibbles.Count);
            Assert.All(vm.AndNibbles, nibble => Assert.Equal(4, nibble.Count));

            // 显示顺序 bit15 → bit0；每个半字节的位权文字 8/4/2/1。
            Assert.Equal(15, vm.AndBits[0].Bit);
            Assert.Equal("8", vm.AndBits[0].WeightLabel);
            Assert.Equal("4", vm.AndBits[1].WeightLabel);
            Assert.Equal("2", vm.AndBits[2].WeightLabel);
            Assert.Equal("1", vm.AndBits[3].WeightLabel);
            Assert.Equal(0, vm.AndBits[15].Bit);
            Assert.Equal("1", vm.AndBits[15].WeightLabel);
            Assert.Equal("bit 15", vm.AndBits[0].BitLabel);
        }

        [Fact]
        public void Masks_SeedFromTheConstructorArguments()
        {
            MaskWriteDialogViewModel vm = new(new ModScanViewModel(), 0x00F2, 0x0025);

            Assert.Equal(0x00F2, vm.AndMask);
            Assert.Equal(0x0025, vm.OrMask);
            Assert.Equal("0x00F2", vm.AndMaskHex);
            Assert.Equal("0x0025", vm.OrMaskHex);

            bool[] andBits = MaskWriteController.MaskToBits(0x00F2);
            Assert.All(vm.AndBits, b => Assert.Equal(andBits[b.Bit], b.IsOn));
        }

        [Fact]
        public void TogglingABit_RecomputesTheMaskAndItsHexText()
        {
            MaskWriteDialogViewModel vm = new(new ModScanViewModel(), 0xFFFF, 0x0000);

            vm.AndBits.Single(b => b.Bit == 0).IsOn = false;
            Assert.Equal(0xFFFE, vm.AndMask);
            Assert.Equal("0xFFFE", vm.AndMaskHex);

            vm.OrBits.Single(b => b.Bit == 0).IsOn = true;
            Assert.Equal(0x0001, vm.OrMask);
            Assert.Equal("0x0001", vm.OrMaskHex);
        }

        [Fact]
        public void TryBuildRequest_ValidatesNodeAndAddress()
        {
            MaskWriteDialogViewModel vm = new(new ModScanViewModel(), 0x00F2, 0x0025)
            {
                NodeText = "1",
                AddressText = "4",
            };

            Assert.True(vm.TryBuildRequest(out MaskWriteRequest request));
            Assert.Equal(1, request.Node);
            Assert.Equal(4, request.Address);
            Assert.Equal(0x00F2, request.AndMask);
            Assert.Equal(0x0025, request.OrMask);

            vm.AddressText = "x";
            Assert.False(vm.TryBuildRequest(out _));
            Assert.True(vm.HasError);
        }

        [Fact]
        public async Task ApplyAsync_WhenNotConnected_SetsErrorText()
        {
            MaskWriteDialogViewModel vm = new(new ModScanViewModel());

            Assert.False(await vm.ApplyAsync());
            Assert.True(vm.HasError);
        }
    }

    /// <summary>User Msg 对话框的 ViewModel 锁。</summary>
    public class UserMsgDialogViewModelTests
    {
        [Fact]
        public async Task SendAsync_WhenNotConnected_ReportsAnError()
        {
            UserMsgDialogViewModel vm = new(new ModScanViewModel()) { CommandText = "01 03 00 00 00 01" };

            Assert.False(await vm.SendAsync());
            Assert.True(vm.HasError);
            Assert.Equal(string.Empty, vm.ResponseText);
            Assert.False(vm.IsSending);
        }

        [Fact]
        public async Task SendAsync_InvalidCommand_ReportsAnError()
        {
            ModbusEchoTransport transport = new() { RawResponse = [0x01, 0x03, 0x02, 0x00, 0x0A] };
            ModScanViewModel document = new(_ => (transport, new ModbusTcpMSpecCodec()));
            document.PollIntervalText = "60000";
            await document.ConnectCommand.ExecuteAsync(null);
            document.StopPollCommand.Execute(null);
            try
            {
                UserMsgDialogViewModel vm = new(document) { CommandText = "zz" };

                Assert.False(await vm.SendAsync());
                Assert.True(vm.HasError);
                Assert.Equal(string.Empty, vm.ResponseText);
            }
            finally
            {
                document.DisconnectCommand.Execute(null);
            }
        }
    }
}
