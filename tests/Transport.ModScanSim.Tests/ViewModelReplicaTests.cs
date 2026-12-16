using ModCommon.Models;
using ModCommon.Services;
using ModCommon.ViewModels;
using ModScanSharp.ViewModels;
using ModSimSharp.ViewModels;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     Round-3 ViewModel behaviour locks for the UI replica. Avalonia views
    ///     cannot render inside unit tests, so these lock the state/commands the
    ///     AXAML binds to: original defaults (ModScan.h/i, ModSim.c/f), classic
    ///     "40001: &lt;00000&gt;" cell text generation (A5/B5), not-connected
    ///     warning preconditions (A6/B7), the A9 dirty-session trigger, A10
    ///     toolbar labels, and the B4/B5 config-row-driven single data list.
    /// </summary>
    public class ModScanViewModelReplicaTests
    {
        // ── Original defaults (ModScan.h/i: Address 0001, Length 100,
        //    Device Id 1, "03: HOLDING REGISTER", Show Data ✓, Unsigned Decimal ✓) ──

        [Fact]
        public void Defaults_MatchOriginalChildDocument()
        {
            ModScanViewModel vm = new();

            Assert.Equal("0001", vm.AddressText);
            Assert.Equal("100", vm.LengthText);
            Assert.Equal("1", vm.DeviceIdText);
            Assert.Equal(2, vm.SelectedPointTypeIndex); // 03: HOLDING REGISTER
            Assert.True(vm.ShowData);                    // Display Options: Show Data ✓
            Assert.Equal(DisplayFormat.Decimal, vm.DisplayFormat); // Unsigned Decimal ✓
            Assert.False(vm.IsConnected);                // A6: warning visible while !IsConnected
            Assert.Equal("ModScan32 - UNCONNECTED", vm.StatusText);
            Assert.False(vm.SessionDirty);               // A9: clean until something happens
        }

        [Fact]
        public void PointTypes_ComboCarriesFourClassicLabels()
        {
            ModScanViewModel vm = new();

            Assert.Equal(
                ["01: COIL STATUS", "02: INPUT STATUS", "03: HOLDING REGISTER", "04: INPUT REGISTER"],
                vm.PointTypes.ToArray());
        }

        // ── A5: data cells are classic single-line "40001: <00000>" text ──

        [Fact]
        public void BuildGrid_DefaultRange_ProducesClassicCellText()
        {
            ModScanViewModel vm = new();

            Assert.Equal(100, vm.Points.Count);
            Assert.Equal("40001: <00000>", vm.Points[0].Text);
            Assert.Equal("40100: <00000>", vm.Points[99].Text);
            Assert.Equal(0, vm.Points[0].ProtocolAddress); // dialog Address: field is the protocol address
        }

        [Fact]
        public void EditingLength_RebuildsGrid_AndMarksSessionDirty()
        {
            ModScanViewModel vm = new();

            vm.LengthText = "10";

            Assert.Equal(10, vm.Points.Count);
            Assert.Equal("40001: <00000>", vm.Points[0].Text);
            Assert.True(vm.SessionDirty); // A9 trigger: poll-definition edit
        }

        [Fact]
        public void SwitchingPointType_RebuildsGridWithZonePrefix()
        {
            ModScanViewModel vm = new();

            vm.SelectedPointTypeIndex = 0; // 01: COIL STATUS

            Assert.Equal("00001: <00000>", vm.Points[0].Text);
            Assert.True(vm.SessionDirty);
        }

        // ── §2: second toolbar row = the eight display-format toggles ──

        [Fact]
        public void ToolbarFormats_EightFormatLabels()
        {
            ModScanViewModel vm = new();

            Assert.Equal(
                ["Binary", "Decimal", "Integer", "Hex", "Float(MSRF)", "Float(LSRF)", "Double(MSRF)", "Double(LSRF)"],
                vm.ToolbarFormats.ToArray());
        }

        [Fact]
        public void SelectToolbarFormat_DrivesFormatAndRegisterOrder()
        {
            ModScanViewModel vm = new();

            vm.SelectToolbarFormatCommand.Execute("Hex");
            Assert.Equal(DisplayFormat.Hex, vm.DisplayFormat);

            vm.SelectToolbarFormatCommand.Execute("Float(LSRF)");
            Assert.Equal(DisplayFormat.Float, vm.DisplayFormat);
            Assert.Equal(ByteOrder.LittleEndian, vm.ByteOrder);

            vm.SelectToolbarFormatCommand.Execute("Double(MSRF)");
            Assert.Equal(DisplayFormat.DoubleFloat, vm.DisplayFormat);
            Assert.Equal(ByteOrder.BigEndian, vm.ByteOrder);
        }

        // ── Multi-register cascades: MSRF / LSRF only ──

        [Theory]
        [InlineData("Integer:MSRF", DisplayFormat.Integer, ByteOrder.BigEndian)]
        [InlineData("LongInteger:LSRF", DisplayFormat.LongInteger, ByteOrder.LittleEndian)]
        [InlineData("Float:MSRF", DisplayFormat.Float, ByteOrder.BigEndian)]
        [InlineData("DoubleFloat:LSRF", DisplayFormat.DoubleFloat, ByteOrder.LittleEndian)]
        public void SetMultiWordFormat_ParsesFormatAndRegisterOrder(string spec, DisplayFormat format, ByteOrder order)
        {
            ModScanViewModel vm = new();

            vm.SetMultiWordFormatCommand.Execute(spec);

            Assert.True(vm.DisplayFormat == format, $"expected {format} for '{spec}'");
            Assert.True(vm.ByteOrder == order, $"expected {order} for '{spec}'");
        }

        // ── Hex Addresses / Show Traffic (Setup ▸ Display Options) ──

        [Fact]
        public void HexAddresses_RendersAddressColumnInHex()
        {
            ModScanViewModel vm = new();

            Assert.Equal("40001", vm.Points[0].Address);   // classic 4-zone notation
            vm.HexAddresses = true;
            Assert.Equal("0001H", vm.Points[0].Address);   // measured: 4 hex digits + "H"
            vm.HexAddresses = false;
            Assert.Equal("40001", vm.Points[0].Address);
        }

        [Fact]
        public void HexAddresses_MakesTheAddressBoxReadDigitsAsHex()
        {
            // Measured: with Hex Addresses on, "0258" polls wire 599 and the column
            // renders "0258H" (docs/modscansim-parity.md §7.1).
            ModScanViewModel vm = new()
            {
                AddressText = "0258",
                LengthText = "5",
                HexAddresses = true,
            };

            Assert.Equal(599, vm.Points[0].ProtocolAddress);
            Assert.Equal("0258H", vm.Points[0].Address);
            Assert.Equal(5, vm.Points.Count);
        }

        [Fact]
        public void ShowTraffic_HidesThePointGrid()
        {
            ModScanViewModel vm = new();

            Assert.True(vm.ShowDataGrid);
            vm.ShowTraffic = true;
            Assert.False(vm.ShowDataGrid);
            Assert.True(vm.TrafficLines.Count == 0);       // nothing captured yet
            vm.ShowTraffic = false;
            Assert.True(vm.ShowDataGrid);
        }

        // ── Document persistence: VM ⇄ document state ──

        [Fact]
        public void DocumentState_RoundTrip_RestoresDefinitionAndDisplay()
        {
            ModScanViewModel source = new();
            source.DeviceIdText = "7";
            source.AddressText = "0100";
            source.LengthText = "10";
            source.SelectedPointTypeIndex = 3;          // 04: INPUT REGISTER
            source.DisplayFormat = DisplayFormat.Hex;
            source.HexAddresses = true;
            source.ShowTraffic = true;

            ScanDocumentState state = source.ToDocumentState();

            ModScanViewModel restored = new();
            restored.ApplyDocumentState(state);

            Assert.Equal("7", restored.DeviceIdText);
            Assert.Equal("0064", restored.AddressText);   // 100 one-based, rendered as hex
            Assert.Equal("10", restored.LengthText);
            Assert.Equal(3, restored.SelectedPointTypeIndex);
            Assert.Equal(DisplayFormat.Hex, restored.DisplayFormat);
            Assert.True(restored.HexAddresses);
            Assert.True(restored.ShowTraffic);
            Assert.Equal(10, restored.Points.Count);
            // Hex Addresses was restored, so the column is hex: start address 100
            // (one-based) → protocol address 99 → +1 = 100 = 0x0064, plus the
            // reference's trailing "H" (docs/modscansim-parity.md §7.1).
            Assert.Equal("0064H", restored.Points[0].Address);
        }

        // ── A4: Write Register dialog state (Node:/Address:/Value:) ──

        [Fact]
        public void CreateWriteDialog_MasterVariant_CarriesNodeAddressValue()
        {
            ModScanViewModel vm = new();
            vm.DeviceIdText = "7";

            WriteRegisterDialogViewModel dialog = vm.CreateWriteDialog(vm.Points[0]);

            Assert.True(dialog.MasterWrite);
            Assert.Equal("7", dialog.NodeText);
            Assert.Equal("0", dialog.AddressText); // protocol address, not the 4xxxx display address
            Assert.Equal("0", dialog.ValueText);
            Assert.Equal(PointType.HoldingRegister, dialog.PointType);
        }

        // ── A9: dirty-session triggers ──

        [Fact]
        public void MarkSessionDirty_FlagsForExitPrompt()
        {
            ModScanViewModel vm = new();
            Assert.False(vm.SessionDirty);

            vm.MarkSessionDirty();

            Assert.True(vm.SessionDirty);
            Assert.Equal("Save changes to ModSca1?",
                ClassicText.SaveChangesPrompt(ClassicText.ModScanChildTitle));
        }

        // ── Counters (Reset Ctrs wired from Setup menu + panel button) ──

        [Fact]
        public void ResetCountersCommand_ZeroesEveryCounter()
        {
            ModScanViewModel vm = new();

            vm.ResetCountersCommand.Execute(null);

            Assert.Equal(0, vm.PollCount);
            Assert.Equal(0, vm.ValidResponses);
            Assert.Equal(0, vm.TxCount); // A7: self-invented extras stay but reset together
            Assert.Equal(0, vm.RxCount);
        }

        // ── A8: QuickConnect / connection commands exist and guard on state ──

        [Fact]
        public void ConnectionCommands_ExistForMenuWiring()
        {
            ModScanViewModel vm = new();

            Assert.NotNull(vm.ConnectCommand);
            Assert.NotNull(vm.DisconnectCommand);
            Assert.NotNull(vm.QuickConnectCommand);
            Assert.False(vm.IsPolling); // polling starts only after a successful connect
        }
    }

    /// <summary>
    ///     ModSim (slave) ViewModel replica locks: B4/B5 config row driving one
    ///     classic data list, B6 local Write Register (no Node:), B7 warning
    ///     precondition, and the B2 serial placeholder behaviour.
    /// </summary>
    public class ModSimViewModelReplicaTests
    {
        // ── B4: config row defaults (ModSim.c/f: Device Id 1, Address 0001,
        //    "03: HOLDING REGISTER", Length 100) ──

        [Fact]
        public void Defaults_MatchOriginalChildDocument()
        {
            ModSimViewModel vm = new();

            Assert.Equal("1", vm.DeviceIdText);
            Assert.Equal("0001", vm.AddressText);
            Assert.Equal("100", vm.LengthText);
            Assert.Equal(2, vm.SelectedPointTypeIndex); // 03: HOLDING REGISTER
            Assert.False(vm.IsRunning);                 // B7: warning visible while !IsRunning
            Assert.False(vm.IsAutoSimulating);
        }

        [Fact]
        public void PointTypes_ComboCarriesFourClassicLabels()
        {
            ModSimViewModel vm = new();

            Assert.Equal(
                ["01: COIL STATUS", "02: INPUT STATUS", "03: HOLDING REGISTER", "04: INPUT REGISTER"],
                vm.PointTypes.ToArray());
        }

        // ── B5: one flowing list of classic cells, driven by the config row ──

        [Fact]
        public void VisiblePoints_DefaultSlice_ClassicCellText()
        {
            ModSimViewModel vm = new();

            Assert.Equal(100, vm.VisiblePoints.Count);
            // 像素证据：ModSim 原版无空格（docs/ui-standard-modscansim.md §4）；原期望钉的是复刻复用 ModScan 格式器的缺陷
            Assert.Equal("40001:<00000>", vm.VisiblePoints[0].Text);
            Assert.Equal("40100:<00000>", vm.VisiblePoints[99].Text);
        }

        [Fact]
        public void EditingLength_SlicesTheSingleList()
        {
            ModSimViewModel vm = new();

            vm.LengthText = "10";

            Assert.Equal(10, vm.VisiblePoints.Count);
            // 像素证据：ModSim 原版无空格（docs/ui-standard-modscansim.md §4）；原期望钉的是复刻复用 ModScan 格式器的缺陷
            Assert.Equal("40001:<00000>", vm.VisiblePoints[0].Text);
        }

        [Fact]
        public void EditingAddress_SlidesTheSliceStart()
        {
            ModSimViewModel vm = new();

            vm.AddressText = "0011"; // one-based entry → protocol address 10

            // 像素证据：ModSim 原版无空格（docs/ui-standard-modscansim.md §4）；原期望钉的是复刻复用 ModScan 格式器的缺陷
            Assert.Equal("40011:<00000>", vm.VisiblePoints[0].Text);
        }

        [Fact]
        public void SwitchingPointType_SwapsTheBackendArea()
        {
            ModSimViewModel vm = new();

            vm.SelectedPointTypeIndex = 0; // 01: COIL STATUS

            // 像素证据：ModSim 原版无空格（docs/ui-standard-modscansim.md §4）；原期望钉的是复刻复用 ModScan 格式器的缺陷
            Assert.Equal("00001:<00000>", vm.VisiblePoints[0].Text);
            Assert.Same(vm.Coils[0], vm.VisiblePoints[0]);
        }

        [Fact]
        public void InvalidLength_KeepsTheCurrentWindow()
        {
            ModSimViewModel vm = new();

            vm.LengthText = "abc";

            // 规范 §S4：Length 无数字时「不发生变化」（清空期间网格保持原样、失焦回填），
            // 不是回退到整个地址空间 —— 否则清空一下就会要求渲染 9999 行。
            Assert.Equal(100, vm.VisiblePoints.Count);
            Assert.Equal(100, vm.RangeForSlave().Length);
        }

        // ── P4: the address space is 0..9998 (five display digits), not 4×100 ──

        /// <summary>
        ///     规范 §S4「可寻址空间的上限」：5 位显示 = 区号 + 4 位 wire，因此每区 wire 0..9998，
        ///     Address 框 one-based 可填 1..9999。`9999` 是最后一个可表示的地址。
        /// </summary>
        [Fact]
        public void AddressSpace_ReachesTheLastFiveDigitCell()
        {
            ModSimViewModel vm = new();

            vm.AddressText = "9999"; // one-based → wire 9998

            Assert.Single(vm.VisiblePoints);
            Assert.Equal(9998, vm.VisiblePoints[0].Address);
            Assert.Equal("49999:<00000>", vm.VisiblePoints[0].Text);

            SlaveRange range = vm.RangeForSlave();
            Assert.Equal(9998, range.Start);
            Assert.Equal(1, range.Length); // 剩下 1 行，不会被钳成 100
        }

        /// <summary>Length 可以覆盖整个地址空间（9999 行），不再是硬上限 100。</summary>
        [Fact]
        public void Length_CoversTheWholeAddressSpace()
        {
            ModSimViewModel vm = new();

            vm.LengthText = "9999";

            Assert.Equal(9999, vm.VisiblePoints.Count);
            Assert.Equal(9999, vm.RangeForSlave().Length);
            Assert.Equal("40001:<00000>", vm.VisiblePoints[0].Text);
            Assert.Equal("49999:<00000>", vm.VisiblePoints[^1].Text);
        }

        /// <summary>四个数据区都按同一地址空间建行（不再各 100 格）。</summary>
        [Fact]
        public void AllFourAreasMaterialiseTheFullAddressSpace()
        {
            ModSimViewModel vm = new();

            Assert.Equal(9999, vm.Coils.Count);
            Assert.Equal(9999, vm.DiscreteInputs.Count);
            Assert.Equal(9999, vm.InputRegisters.Count);
            Assert.Equal(9999, vm.HoldingRegisters.Count);
        }

        // ── B6: local Write Register dialog (Address:/Value:, NO Node: field) ──

        [Fact]
        public void CreateWriteDialog_SlaveVariant_HasNoNodeField()
        {
            ModSimViewModel vm = new();

            WriteRegisterDialogViewModel dialog =
                vm.CreateWriteDialog(vm.HoldingRegisters[0], ModSimViewModel.PointTypeToArea(PointType.HoldingRegister));

            Assert.False(dialog.MasterWrite); // AXAML hides Node: and shows Auto Simulation
            Assert.Equal(PointType.HoldingRegister, dialog.PointType);
        }

        [Fact]
        public void ApplyWriteDialog_WritesIntoDataStore_AndRefreshesCellText()
        {
            ModSimViewModel vm = new();
            WriteRegisterDialogViewModel dialog =
                vm.CreateWriteDialog(vm.HoldingRegisters[0], ModSimViewModel.PointTypeToArea(PointType.HoldingRegister));
            dialog.ValueText = "15";

            bool applied = vm.ApplyWriteDialog(dialog);

            Assert.True(applied);
            Assert.Equal((ushort)15, vm.Engine.GetHoldingRegister(0));
            // ModSim.i: the written value shows immediately as "40001:<00015>".
            // 像素证据：ModSim 原版无空格（docs/ui-standard-modscansim.md §4）；原期望钉的是复刻复用 ModScan 格式器的缺陷
            Assert.Equal("40001:<00015>", vm.HoldingRegisters[0].Text);
        }

        // ── B6: Auto Simulation toggle command exists for the dialog's third button ──

        [Fact]
        public void ToggleAutoSimulation_FlipsStateAndCanStop()
        {
            ModSimViewModel vm = new();

            vm.ToggleAutoSimulationCommand.Execute(null);
            Assert.True(vm.IsAutoSimulating);

            vm.ToggleAutoSimulationCommand.Execute(null);
            Assert.False(vm.IsAutoSimulating);
        }

        // ── B2: serial ports start the RTU slave; TCP server start/stop commands exist ──

        [Fact]
        public void ConnectSerial_OnMissingPort_ReportsInsteadOfConnecting()
        {
            ModSimViewModel vm = new();

            vm.ConnectSerialCommand.Execute("199");

            Assert.Equal(ClassicText.ModSimSerialFailed("COM199"), vm.StatusText);
            Assert.False(vm.IsRunning);
        }

        [Fact]
        public void ServerCommands_ExistForMenuWiring()
        {
            ModSimViewModel vm = new();

            Assert.NotNull(vm.StartCommand);
            Assert.NotNull(vm.StopCommand);
            Assert.Equal("502", vm.PortText); // Select Service Port dialog default
            Assert.Equal("Modbus/TCP Server STOPPED", vm.StatusMessage());
        }
    }
}
