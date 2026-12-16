using ModCommon.Services;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     Verbatim wording locks for <see cref="MenuConstants"/> — the original
    ///     WinTECH ModScan32 / ModSim32 menu strings from reference screenshots.
    ///     Every literal is asserted exactly; these tests FAIL on any drift so the
    ///     recreation can never silently wander from the originals.
    /// </summary>
    public class MenuConstantsLockTests
    {
        [Fact]
        public void ModScan_TopLevelMenus_Verbatim()
        {
            Assert.Equal("File", MenuConstants.ModScanFile);
            Assert.Equal("Connection", MenuConstants.ModScanConnection);
            Assert.Equal("Setup", MenuConstants.ModScanSetup);
            Assert.Equal("View", MenuConstants.ModScanView);
            Assert.Equal("Window", MenuConstants.ModScanWindow);
            Assert.Equal("Help", MenuConstants.ModScanHelp);
        }

        [Fact]
        public void ModScan_SetupMenu_Verbatim_Order()
        {
            // 7 items, top to bottom, as captured from ModScan.h.png
            string[] items = new[]
            {
                MenuConstants.SetupDataDefinition,
                MenuConstants.SetupDisplayOptions,
                MenuConstants.SetupExtended,
                MenuConstants.SetupTextCapture,
                MenuConstants.SetupDbaseCapture,   // disabled in the original
                MenuConstants.SetupCaptureOff,     // disabled in the original
                MenuConstants.SetupResetCtrs,
            };
            Assert.Equal(new[]
            {
                "Data Definition",
                "Display Options",
                "Extended",
                "Text Capture",
                "Dbase Capture",
                "Capture Off",
                "Reset Ctrs",
            }, items);
        }

        [Fact]
        public void ModScan_DisplayOptions_Verbatim_Order()
        {
            // 10 items, top to bottom, as captured from ModScan.h.png
            string[] items = new[]
            {
                MenuConstants.DisplayShowData,        // ✓ checked by default
                MenuConstants.DisplayShowTraffic,
                MenuConstants.DisplayBinary,
                MenuConstants.DisplayHex,
                MenuConstants.DisplayUnsignedDecimal, // ✓ checked by default
                MenuConstants.DisplayInteger,         // ▸ byte-order cascade
                MenuConstants.DisplayLongInteger,
                MenuConstants.DisplayFloatingPoint,
                MenuConstants.DisplayDoubleFloat,
                MenuConstants.DisplayHexAddresses,
            };
            Assert.Equal(new[]
            {
                "Show Data",
                "Show Traffic",
                "Binary",
                "Hex",
                "Unsigned Decimal",
                "Integer",
                "Long Integer",
                "Floating Point",
                "Double Float",
                "Hex Addresses",
            }, items);
        }

        [Fact]
        public void ModScan_ConnectionMenu_Verbatim()
        {
            Assert.Equal("Connect", MenuConstants.ConnectionConnect);
            Assert.Equal("Disconnect", MenuConstants.ConnectionDisconnect);
            Assert.Equal("Auto-Start", MenuConstants.ConnectionAutoStart);
            Assert.Equal("QuickConnect", MenuConstants.ConnectionQuickConnect);
            // Auto-Start cascade, verified from the running reference: Enable /
            // Disable / ─ / Save Config / Restore Now.
            Assert.Equal("Enable", MenuConstants.AutoStartEnable);
            Assert.Equal("Disable", MenuConstants.AutoStartDisable);
            Assert.Equal("Save Config", MenuConstants.AutoStartSaveConfig);
            Assert.Equal("Restore Now", MenuConstants.AutoStartRestoreNow);
        }

        [Fact]
        public void RegisterOrderCascade_Verbatim_MsrfLsrf()
        {
            // The reference's multi-word cascades carry exactly two items, not the
            // old AB CD / DC BA / BA DC / CD AB quartet.
            Assert.Equal("Most Significant Register First", MenuConstants.RegisterOrderMsrf);
            Assert.Equal("Least Significant Register First", MenuConstants.RegisterOrderLsrf);
        }

        [Fact]
        public void ModSim_TopLevelMenus_Verbatim_DisplayNotView()
        {
            Assert.Equal("File", MenuConstants.ModSimFile);
            Assert.Equal("Connection", MenuConstants.ModSimConnection);
            Assert.Equal("Display", MenuConstants.ModSimDisplay);  // NOT "View"
            Assert.Equal("Window", MenuConstants.ModSimWindow);
            Assert.Equal("Help", MenuConstants.ModSimHelp);
        }

        [Fact]
        public void ModSim_ConnectionCascade_Verbatim()
        {
            Assert.Equal("Connect", MenuConstants.ModSimConnect);
            Assert.Equal("Disconnect", MenuConstants.ModSimDisconnect);
            Assert.Equal("Status", MenuConstants.ModSimStatus);
            Assert.Equal("Modbus/TCP Svr", MenuConstants.ModSimTcpServer);

            // Port 1 … Port 9 serial ports (ModSim.d.png) — both the helper and the XAML constants
            for (int i = 1; i <= 9; i++)
                Assert.Equal($"Port {i}", MenuConstants.ModSimSerialPort(i));

            Assert.Equal("Port 1", MenuConstants.ModSimPort1);
            Assert.Equal("Port 2", MenuConstants.ModSimPort2);
            Assert.Equal("Port 3", MenuConstants.ModSimPort3);
            Assert.Equal("Port 4", MenuConstants.ModSimPort4);
            Assert.Equal("Port 5", MenuConstants.ModSimPort5);
            Assert.Equal("Port 6", MenuConstants.ModSimPort6);
            Assert.Equal("Port 7", MenuConstants.ModSimPort7);
            Assert.Equal("Port 8", MenuConstants.ModSimPort8);
            Assert.Equal("Port 9", MenuConstants.ModSimPort9);
        }

        [Fact]
        public void ConnectUsing_Cascade_ExactTenItems()
        {
            string[] items = Enumerable.Range(1, 9)
                .Select(MenuConstants.ModSimSerialPort)
                .Append(MenuConstants.ModSimTcpServer)
                .ToArray();

            Assert.Equal(new[]
            {
                "Port 1", "Port 2", "Port 3", "Port 4", "Port 5",
                "Port 6", "Port 7", "Port 8", "Port 9", "Modbus/TCP Svr",
            }, items);
        }

        [Fact]
        public void ModScanToolbar_Row2_FormatToggles_Verbatim()
        {
            // Reference program, UIA labels (not a screenshot reading): row 2 is the
            // display-format selector, in three visual groups (4+2+2).
            Assert.Equal(8, MenuConstants.ToolbarRow2ButtonCount);
            Assert.Equal(new[]
            {
                "Binary", "Decimal", "Integer", "Hex",
                "Float(MSRF)", "Float(LSRF)",
                "Double(MSRF)", "Double(LSRF)",
            }, MenuConstants.ToolbarFormatLabels);
        }

        [Fact]
        public void ModScanToolbar_Row1_ElevenButtons_Verbatim()
        {
            Assert.Equal(11, MenuConstants.ToolbarRow1ButtonCount);
            Assert.Equal(new[]
            {
                MenuConstants.ToolbarNew, MenuConstants.ToolbarOpen, MenuConstants.ToolbarSave,
                MenuConstants.ToolbarQuickConnect, MenuConstants.ToolbarDisconnect,
                MenuConstants.ToolbarDefineData, MenuConstants.ToolbarShowData, MenuConstants.ToolbarShowTraffic,
                MenuConstants.ToolbarPrint, MenuConstants.ToolbarAbout, MenuConstants.ToolbarHelp,
            }, new[]
            {
                "New", "Open", "Save", "Quick Connect", "Disconnect",
                "Define Data", "Show Data", "Show Traffic", "Print", "About", "Help",
            });
        }

        [Fact]
        public void ModScan_FileMenu_Verbatim()
        {
            Assert.Equal("New", MenuConstants.FileNew);
            Assert.Equal("Custom Form", MenuConstants.FileCustomForm);
            Assert.Equal("Create", MenuConstants.FileCustomFormCreate);
            Assert.Equal("Open", MenuConstants.FileCustomFormOpen);
            Assert.Equal("Lock", MenuConstants.FileCustomFormLock);
            Assert.Equal("UnLock", MenuConstants.FileCustomFormUnLock);
            Assert.Equal("Open...", MenuConstants.FileOpen);
            Assert.Equal("Close", MenuConstants.FileClose);
            Assert.Equal("Save", MenuConstants.FileSave);
            Assert.Equal("Save As...", MenuConstants.FileSaveAs);
            Assert.Equal("Print...", MenuConstants.FilePrint);
            Assert.Equal("Print Setup...", MenuConstants.FilePrintSetup);
            Assert.Equal("Recent File", MenuConstants.FileRecentFile);
            Assert.Equal("Exit", MenuConstants.FileExit);

            // 参考件实测：
            // Print Preview 属于 ModSim32 的 File 菜单，不是 ModScan32。
            Assert.Equal("Print Preview", MenuConstants.FilePrintPreview);
        }

        [Fact]
        public void ModScan_ExtendedMenu_Verbatim()
        {
            Assert.Equal("Force Coils", MenuConstants.ExtendedForceCoils);
            Assert.Equal("Preset Regs", MenuConstants.ExtendedPresetRegs);
            Assert.Equal("Mask Write", MenuConstants.ExtendedMaskWrite);
            Assert.Equal("User Msg", MenuConstants.ExtendedUserMsg);
            Assert.Equal("Run Script", MenuConstants.ExtendedRunScript);
        }

        /// <summary>
        ///     Setup ▸ Extended 四个命令的对话框文案锁（parity §4.5：Force Coils 一级与
        ///     Mask Write 的控件表是实跑取证；Preset Regs / User Msg 只有帮助正文，标题与
        ///     字段名照同构写法，标注为推断）。
        /// </summary>
        [Fact]
        public void ModScan_ExtendedDialogs_Verbatim()
        {
            // Force Coils 一级（实测 ID 32785）：`15: FORCE MULTIPLE COILS` + 三个字段。
            Assert.Equal("15: FORCE MULTIPLE COILS", MenuConstants.ForceCoilsTitle);
            Assert.Equal("Force Multiple Coils", MenuConstants.ForceCoilsValuesTitle);
            Assert.Equal("Slave Device:", MenuConstants.SlaveDeviceLabel);
            Assert.Equal("Address:", MenuConstants.AddressFieldLabel);
            Assert.Equal("Number of Points:", MenuConstants.NumberOfPointsLabel);
            Assert.Equal("ON", MenuConstants.CoilOnLabel);
            Assert.Equal("OFF", MenuConstants.CoilOffLabel);

            // Preset Regs（帮助正文：两级 + 逐寄存器输入 + To File / From File）。
            Assert.Equal("16: PRESET MULTIPLE REGISTERS", MenuConstants.PresetRegsTitle);
            Assert.Equal("Preset Multiple Registers", MenuConstants.PresetRegsValuesTitle);
            Assert.Equal("To File", MenuConstants.ToFileButton);
            Assert.Equal("From File", MenuConstants.FromFileButton);

            // Mask Write（实测 ID 32825，maskwrite.tree.txt）。
            Assert.Equal("Mask Write Register", MenuConstants.MaskWriteTitle);
            Assert.Equal("Node:", MenuConstants.NodeFieldLabel);
            Assert.Equal("AND Mask", MenuConstants.AndMaskGroup);
            Assert.Equal("OR Mask", MenuConstants.OrMaskGroup);
            Assert.Equal("Update", MenuConstants.MaskWriteUpdateButton);
            Assert.Equal(new[] { "8", "4", "2", "1" }, MenuConstants.MaskBitWeights);

            // User Msg（帮助正文：发自定义命令 + 结果显示在编辑框）。
            Assert.Equal("User Msg", MenuConstants.UserMsgTitle);
            Assert.Equal("Command:", MenuConstants.UserMsgCommandLabel);
            Assert.Equal("Response:", MenuConstants.UserMsgResponseLabel);
            Assert.Equal("Send", MenuConstants.UserMsgSendButton);
            Assert.Equal("Close", MenuConstants.UserMsgCloseButton);

            // Run Script / Text Capture（帮助正文仅有功能描述，控件表未取证 → 措辞为推断）。
            Assert.Equal("Text Capture", MenuConstants.SetupTextCapture);
            Assert.Equal("Capture Off", MenuConstants.SetupCaptureOff);
            Assert.Equal("Run Script", MenuConstants.ExtendedRunScript);
            Assert.Equal("Run Script", MenuConstants.RunScriptTitle);
            Assert.Equal("Script File:", MenuConstants.RunScriptScriptFileLabel);
            Assert.Equal("Log File:", MenuConstants.RunScriptLogFileLabel);
            Assert.Equal("Browse...", MenuConstants.RunScriptBrowseButton);
            Assert.Equal("Run", MenuConstants.RunScriptRunButton);
            Assert.Equal("Step", MenuConstants.RunScriptStepButton);
            Assert.Equal("Loop...", MenuConstants.RunScriptLoopButton);
            Assert.Equal("Close", MenuConstants.RunScriptCloseButton);
            Assert.Equal("Loop Characteristics", MenuConstants.RunScriptLoopTitle);
            Assert.Equal("Number of Loops:", MenuConstants.RunScriptLoopCountLabel);
            Assert.Equal("Delay (ms):", MenuConstants.RunScriptLoopDelayLabel);
        }

        [Fact]
        public void ModScan_ViewMenu_Verbatim()
        {
            Assert.Equal("Toolbar", MenuConstants.ViewToolbar);
            Assert.Equal("Status Bar", MenuConstants.ViewStatusBar);
            Assert.Equal("Display Bar", MenuConstants.ViewDisplayBar);
            Assert.Equal("Config", MenuConstants.ViewConfig);
            Assert.Equal("Colors", MenuConstants.ViewConfigColors);
            Assert.Equal("Background", MenuConstants.ViewConfigBackground);
            Assert.Equal("Foreground", MenuConstants.ViewConfigForeground);
            Assert.Equal("Status", MenuConstants.ViewConfigStatus);
            Assert.Equal("Font", MenuConstants.ViewConfigFont);
        }

        [Fact]
        public void ModScan_AutoStartCascade_Verbatim()
        {
            Assert.Equal("Enable", MenuConstants.AutoStartEnable);
            Assert.Equal("Disable", MenuConstants.AutoStartDisable);
            Assert.Equal("Save Config", MenuConstants.AutoStartSaveConfig);
            Assert.Equal("Restore Now", MenuConstants.AutoStartRestoreNow);
        }

        [Fact]
        public void ModSim_DisplayMenu_TenEntries_Verbatim()
        {
            Assert.Equal(new[]
            {
                "Show Data", "Show Traffic", "Binary", "Decimal", "Hex",
                "Long Integer", "Long (Swapped)", "Floating Point ", "Float (Swapped) ",
                "64-Bit Floats", "64-Bit Swapped",
            }, new[]
            {
                MenuConstants.ModSimDisplayShowData,
                MenuConstants.ModSimDisplayShowTraffic,
                MenuConstants.ModSimDisplayBinary,
                MenuConstants.ModSimDisplayDecimal,
                MenuConstants.ModSimDisplayHex,
                MenuConstants.ModSimDisplayLongInteger,
                MenuConstants.ModSimDisplayLongSwapped,
                MenuConstants.ModSimDisplayFloatingPoint,
                MenuConstants.ModSimDisplayFloatSwapped,
                MenuConstants.ModSimDisplay64BitFloats,
                MenuConstants.ModSimDisplay64BitSwapped,
            });
        }

        [Fact]
        public void ConnectionDetailsDialog_Verbatim()
        {
            Assert.Equal("Connect Using:", MenuConstants.ConnectUsing);
            Assert.Equal("Remote modbusTCP Server", MenuConstants.RemoteModbusTcpServer);
            Assert.Equal("Remote TELNET Server", MenuConstants.RemoteTelnetServer);
            Assert.Equal("Direct Connection to COM1", MenuConstants.DirectComPort(1));
            Assert.Equal("Direct Connection to COM32", MenuConstants.DirectComPort(32));
            Assert.Equal(32, MenuConstants.DirectComPortCount);

            Assert.Equal("IP Address:", MenuConstants.IpAddress);
            Assert.Equal("Service Port:", MenuConstants.ServicePort);
            Assert.Equal("Configuration", MenuConstants.Configuration);
            Assert.Equal("Baud Rate:", MenuConstants.BaudRate);
            Assert.Equal("Word Length:", MenuConstants.WordLength);
            Assert.Equal("Parity:", MenuConstants.ParityLabel);
            Assert.Equal("Stop Bits:", MenuConstants.StopBits);
            Assert.Equal("Hardware Flow Control", MenuConstants.HardwareFlowControl);
            Assert.Equal("Wait for DSR from slave", MenuConstants.WaitForDsr);
            Assert.Equal("Wait for CTS from slave", MenuConstants.WaitForCts);
            Assert.Equal("DTR Control:", MenuConstants.DtrControlLabel);
            Assert.Equal("RTS Control:", MenuConstants.RtsControlLabel);
            Assert.Equal("Protocol Selections...", MenuConstants.ProtocolSelections);
        }

        /// <summary>
        ///     `Modbus Protocol Selections` 二级对话框的逐控件文案。
        /// </summary>
        [Fact]
        public void ProtocolSelectionsDialog_Verbatim()
        {
            Assert.Equal("Modbus Protocol Selections", MenuConstants.ProtocolSelectionsTitle);
            Assert.Equal("Transmission Mode", MenuConstants.TransmissionMode);
            Assert.Equal("STANDARD", MenuConstants.TransmissionStandard);
            Assert.Equal("DANIEL/ENRON/OMNI", MenuConstants.TransmissionDanielEnronOmni);
            Assert.Equal("ASCII", MenuConstants.TransmissionAscii);
            Assert.Equal("RTU", MenuConstants.TransmissionRtu);
            Assert.Equal("Slave Response Timeout", MenuConstants.SlaveResponseTimeout);
            Assert.Equal("Delay Between Polls", MenuConstants.DelayBetweenPolls);
            Assert.Equal("(msecs)", MenuConstants.MillisecondsSuffix);
            Assert.Equal("Force modbus command 15 and 16 for single-point writes.", MenuConstants.ForceMultipleWrite);
            Assert.Equal(
                "(To be used in cases where the slave does not support the single-point write functions 05 and 06.)",
                MenuConstants.ForceMultipleWriteHint);
        }

        [Fact]
        public void ConnectionDetailsDialog_CascadeContents_Verbatim()
        {
            Assert.Equal(new[]
            {
                "110", "300", "600", "1200", "2400", "4800", "9600", "14400",
                "19200", "38400", "56000", "57600", "115200", "128000", "256000",
            }, MenuConstants.BaudRates);
            Assert.Equal(new[] { "7", "8" }, MenuConstants.WordLengths);
            Assert.Equal(new[] { "ODD", "EVEN", "NONE" }, MenuConstants.Parities);
            Assert.Equal(new[] { "1", "2" }, MenuConstants.StopBitOptions);
            Assert.Equal(new[] { "Disable", "Enable", "Handshake" }, MenuConstants.DtrControlOptions);
            Assert.Equal(new[] { "Disable", "Enable", "Handshake", "Toggle", "Manual" }, MenuConstants.RtsControlOptions);
        }

        [Fact]
        public void DisplayDefinitionDialog_Verbatim()
        {
            Assert.Equal("Display Definition", MenuConstants.DisplayDefinitionTitle);
            Assert.Equal("Slave Address:", MenuConstants.SlaveAddressLabel);
            Assert.Equal("Point Type:", MenuConstants.PointTypeLabel);
            Assert.Equal("Point Address:", MenuConstants.PointAddressLabel);
            Assert.Equal("Scan Rate:", MenuConstants.ScanRateLabel);
            Assert.Equal("Milliseconds", MenuConstants.MillisecondsLabel);
            Assert.Equal("Seconds", MenuConstants.SecondsLabel);
            // Inside the dialog the point types carry no colon (main window adds it).
            Assert.Equal(new[]
            {
                "01 COIL STATUS", "02 INPUT STATUS", "03 HOLDING REGISTER", "04 INPUT REGISTER",
            }, MenuConstants.DialogPointTypes);
        }

        [Fact]
        public void AboutBox_Verbatim()
        {
            // parity §4.4 — every line of the About dialog, verbatim.
            Assert.Equal("ModScan...MODBUS DATA SCANNER", MenuConstants.AboutCaption);
            Assert.Equal("ModScan - (Version 8.A00-10)", MenuConstants.AboutVersion);
            Assert.Equal("Copyright © 2014", MenuConstants.AboutCopyright);
            Assert.Equal("(OLE/JET Disabled, MMI Disabled)", MenuConstants.AboutLicenseLevel);
            Assert.Equal("Registered To:", MenuConstants.AboutRegisteredTo);
            Assert.Equal("OPTO22", MenuConstants.AboutRegisteredOem);
            Assert.Equal("APT", MenuConstants.AboutRegisteredDealer);
            Assert.Equal("Web: http://www.win-tech.com", MenuConstants.AboutWeb);
            Assert.Equal("Email: support@win-tech.com", MenuConstants.AboutEmail);
            Assert.Equal("P.O.Box 907, Lewisburg, WV 24901", MenuConstants.AboutPostalAddress);
            Assert.Equal("(304) 645-5966", MenuConstants.AboutPhone);
            Assert.Equal("OK", MenuConstants.AboutOkButton);
        }

        [Fact]
        public void HelpTopics_And_ConnectionStatusCounters_Verbatim()
        {
            Assert.Equal("Help Topics", MenuConstants.HelpTopics);
            Assert.Equal("Help Topics", MenuConstants.HelpTopicsTitle);
            Assert.Equal("Local help topics are not included in this recreation.", MenuConstants.HelpTopicsPlaceholder);
            Assert.Equal("OK", MenuConstants.HelpTopicsOkButton);

            // Connection ▸ Status → `Connection Status Counters`
            Assert.Equal("Connection Status Counters", MenuConstants.ConnectionStatusCountersTitle);
            Assert.Equal("modbus/TCP:", MenuConstants.ConnectionStatusTcpChannel);
            for (int i = 1; i <= 9; i++)
                Assert.Equal($"COMM {i}:", MenuConstants.ConnectionStatusSerialChannel(i));
            Assert.Equal("Valid Messages", MenuConstants.ConnectionStatusValidMessages);
            Assert.Equal("Invalid CRCs", MenuConstants.ConnectionStatusInvalidCrcs);
            Assert.Equal("Reset", MenuConstants.ConnectionStatusResetButton);
            Assert.Equal("Cancel", MenuConstants.ConnectionStatusCancelButton);
        }
    }

    /// <summary>
    ///     Verbatim wording locks for <see cref="ClassicText"/> — dialog titles,
    ///     field labels, buttons, counters and status/warning strings.
    /// </summary>
    public class ClassicTextLockTests
    {
        [Fact]
        public void TitlesAndChildWindows_Verbatim()
        {
            Assert.Equal("ModScan32", ClassicText.ModScanTitle);
            Assert.Equal("ModSim32", ClassicText.ModSimTitle);
            Assert.Equal("ModSca1", ClassicText.ModScanChildTitle);
            Assert.Equal("ModSim1", ClassicText.ModSimChildTitle);
            // Round 3: the main-window title bars show the MDI child name verbatim
            // (ModScan.h–m "ModScan32 - ModSca1"; ModSim.c–i "ModSim32 - ModSim1").
            Assert.Equal("ModScan32 - ModSca1", ClassicText.ModScanWindowTitle);
            Assert.Equal("ModSim32 - ModSim1", ClassicText.ModSimWindowTitle);
        }

        [Fact]
        public void WriteRegisterDialog_Verbatim()
        {
            Assert.Equal("Write Register", ClassicText.WriteRegisterTitle);
            Assert.Equal("Node:", ClassicText.NodeLabel);
            Assert.Equal("Address:", ClassicText.AddressLabel);
            Assert.Equal("Value:", ClassicText.ValueLabel);
            Assert.Equal("Update", ClassicText.UpdateButton);
            Assert.Equal("Cancel", ClassicText.CancelButton);
            Assert.Equal("Auto Simulation", ClassicText.AutoSimulationButton);
        }

        [Fact]
        public void SelectServicePortDialog_Verbatim()
        {
            Assert.Equal("Select Service Port", ClassicText.SelectServicePortTitle);
            Assert.Equal("Modbus/TCP Service Port", ClassicText.ModbusTcpServicePortLabel);
            Assert.Equal("502", ClassicText.DefaultServicePort);
            Assert.Equal("OK", ClassicText.OkButton);
            Assert.Equal("Cancel", ClassicText.CancelButton);
        }

        [Fact]
        public void StatusAndWarnings_Verbatim()
        {
            Assert.Equal("UNCONNECTED", ClassicText.Unconnected);
            Assert.Equal("ModScan32 - UNCONNECTED", ClassicText.ModScanStatusBarDisconnected);
            Assert.Equal("** Device NOT CONNECTED! **", ClassicText.ModScanNotConnectedWarning);
            Assert.Equal("* * * NOT CONNECTED! * * *", ClassicText.ModSimNotConnectedWarning); // spaced stars — different wording from ModScan!
            Assert.Equal("Show modbus data", ClassicText.ShowModbusData);
            Assert.Equal("ModScan32 - (127.0.0.1)", ClassicText.ModScanStatusBarConnected("127.0.0.1"));
        }

        [Fact]
        public void CountersAndLabels_Verbatim()
        {
            Assert.Equal("Number of Polls:", ClassicText.NumberOfPolls);
            Assert.Equal("Valid Slave Responses:", ClassicText.ValidSlaveResponses);
            Assert.Equal("Reset Ctrs", ClassicText.ResetCtrs);
            Assert.Equal("MODBUS Point Type", ClassicText.ModbusPointType);
            Assert.Equal("Length:", ClassicText.LengthLabel);
            Assert.Equal("Device Id:", ClassicText.DeviceIdLabel);
        }

        [Fact]
        public void ModSimServerStatus_Verbatim()
        {
            Assert.Equal("Modbus/TCP Server STOPPED", ClassicText.ModSimServerStopped);
            Assert.Equal("Modbus/TCP Server LISTENING on port 502", ClassicText.ModSimServerListening(502));
            Assert.Equal("Modbus/TCP Server LISTENING on port 1502", ClassicText.ModSimServerListening(1502));
        }

        [Fact]
        public void ExitSaveConfirmation_Verbatim()
        {
            // A9 (ModScan.m): title bar "ModScan32", question icon, prompt names the
            // MDI child exactly as the glossary records it — "Save changes to ModSca1?"
            Assert.Equal("Save changes to ModSca1?", ClassicText.SaveChangesPrompt(ClassicText.ModScanChildTitle));
            Assert.Equal("Yes", ClassicText.YesButton);
            Assert.Equal("No", ClassicText.NoButton);
            Assert.Equal("Cancel", ClassicText.CancelButton);
        }
    }
}
