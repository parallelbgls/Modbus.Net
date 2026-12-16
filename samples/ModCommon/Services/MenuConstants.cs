namespace ModCommon.Services
{
    /// <summary>
    ///     Verbatim menu / toolbar strings of the original WinTECH ModScan32
    ///     (v8.A00-10) and ModSim32, read straight out of the running reference
    ///     programs (Win32 GetMenu / UIA labels). The command IDs the
    ///     original assigns to each entry are recorded in
    ///     <c>docs/modscansim-parity.md</c> §1. Tests assert these literals so the
    ///     wording can never drift silently.
    /// </summary>
    public static class MenuConstants
    {
        // ── Top-level menus ────────────────────────────────────────────
        public const string ModScanFile = "File";
        public const string ModScanConnection = "Connection";
        public const string ModScanSetup = "Setup";
        public const string ModScanView = "View";
        public const string ModScanWindow = "Window";
        public const string ModScanHelp = "Help";

        public const string ModSimFile = "File";
        public const string ModSimConnection = "Connection";
        public const string ModSimDisplay = "Display";
        public const string ModSimWindow = "Window";
        public const string ModSimHelp = "Help";

        // ── ModScan File menu ──────────────────────────────────────────
        public const string FileNew = "New";
        public const string FileCustomForm = "Custom Form";
        public const string FileCustomFormCreate = "Create";
        public const string FileCustomFormOpen = "Open";
        public const string FileCustomFormLock = "Lock";
        public const string FileCustomFormUnLock = "UnLock";
        public const string FileOpen = "Open...";
        public const string FileClose = "Close";
        public const string FileSave = "Save";
        public const string FileSaveAs = "Save As...";
        public const string FilePrint = "Print...";
        public const string FilePrintSetup = "Print Setup...";
        public const string FileRecentFile = "Recent File";
        public const string FileExit = "Exit";

        // ── ModScan Connection menu ────────────────────────────────────
        public const string ConnectionConnect = "Connect";
        public const string ConnectionDisconnect = "Disconnect";
        public const string ConnectionAutoStart = "Auto-Start";
        public const string AutoStartEnable = "Enable";
        public const string AutoStartDisable = "Disable";
        public const string AutoStartSaveConfig = "Save Config";
        public const string AutoStartRestoreNow = "Restore Now";
        public const string ConnectionQuickConnect = "QuickConnect";

        // ── ModScan Setup menu ─────────────────────────────────────────
        public const string SetupDataDefinition = "Data Definition";
        public const string SetupDisplayOptions = "Display Options";
        public const string SetupExtended = "Extended";
        public const string SetupTextCapture = "Text Capture";
        public const string SetupDbaseCapture = "Dbase Capture";
        public const string SetupCaptureOff = "Capture Off";
        public const string SetupResetCtrs = "Reset Ctrs";

        // ── Setup ▸ Display Options ────────────────────────────────────
        public const string DisplayShowData = "Show Data";
        public const string DisplayShowTraffic = "Show Traffic";
        public const string DisplayBinary = "Binary";
        public const string DisplayHex = "Hex";
        public const string DisplayUnsignedDecimal = "Unsigned Decimal";
        public const string DisplayInteger = "Integer";
        public const string DisplayLongInteger = "Long Integer";
        public const string DisplayFloatingPoint = "Floating Point";
        public const string DisplayDoubleFloat = "Double Float";
        public const string DisplayHexAddresses = "Hex Addresses";

        /// <summary>Sub-item under every multi-word format entry (verbatim).</summary>
        public const string RegisterOrderMsrf = "Most Significant Register First";

        /// <summary>Sub-item under every multi-word format entry (verbatim).</summary>
        public const string RegisterOrderLsrf = "Least Significant Register First";

        // ── Setup ▸ Extended ───────────────────────────────────────────
        public const string ExtendedForceCoils = "Force Coils";
        public const string ExtendedPresetRegs = "Preset Regs";
        public const string ExtendedMaskWrite = "Mask Write";
        public const string ExtendedUserMsg = "User Msg";
        public const string ExtendedRunScript = "Run Script";

        // ── Setup ▸ Extended 四条命令的对话框文案（parity §4.5）─────────
        // Force Coils 一级（实测 ID 32785）：标题 `15: FORCE MULTIPLE COILS`，
        // 控件 Slave Device: / Address: / Number of Points: + OK/Cancel。
        public const string ForceCoilsTitle = "15: FORCE MULTIPLE COILS";

        /// <summary>Force Coils 二级标题（参考件未进入二级，取证缺口；取帮助正文的功能名）。</summary>
        public const string ForceCoilsValuesTitle = "Force Multiple Coils";

        public const string SlaveDeviceLabel = "Slave Device:";
        public const string AddressFieldLabel = "Address:";
        public const string NodeFieldLabel = "Node:";
        public const string NumberOfPointsLabel = "Number of Points:";
        public const string CoilOnLabel = "ON";
        public const string CoilOffLabel = "OFF";

        // Preset Regs（帮助正文：两级 + 逐寄存器输入 + To File / From File；标题照 Force Coils
        // 实测标题的同构写法，参考件二级控件表未取证）。
        public const string PresetRegsTitle = "16: PRESET MULTIPLE REGISTERS";
        public const string PresetRegsValuesTitle = "Preset Multiple Registers";
        public const string ToFileButton = "To File";
        public const string FromFileButton = "From File";

        // Mask Write（实测 ID 32825）：
        // 标题 `Mask Write Register`、Node: / Address: / AND Mask / OR Mask / Update / Cancel。
        // 参考件按钮原文是 `&Update`（`&` 为 Win32 助记符前缀，显示文字 Update）。
        public const string MaskWriteTitle = "Mask Write Register";
        public const string AndMaskGroup = "AND Mask";
        public const string OrMaskGroup = "OR Mask";
        public const string MaskWriteUpdateButton = "Update";

        /// <summary>位按钮的位权文字（每半字节 8/4/2/1 —— 参考件位按钮是 owner-draw 无 caption）。</summary>
        public static readonly string[] MaskBitWeights = ["8", "4", "2", "1"];

        // User Msg（帮助正文：发自定义命令串、收满超时、结果显示在编辑框、不计入计数器）。
        public const string UserMsgTitle = "User Msg";
        public const string UserMsgCommandLabel = "Command:";
        public const string UserMsgResponseLabel = "Response:";
        public const string UserMsgSendButton = "Send";
        public const string UserMsgCloseButton = "Close";

        // Run Script（parity §5 只规定脚本格式；对话框控件表/循环特性对话框未取证
        // —— 下列标题、字段名与按钮文字均为推断，集中在此供锁测试断言）。
        public const string RunScriptTitle = "Run Script";
        public const string RunScriptScriptFileLabel = "Script File:";
        public const string RunScriptLogFileLabel = "Log File:";
        public const string RunScriptBrowseButton = "Browse...";
        public const string RunScriptRunButton = "Run";
        public const string RunScriptStepButton = "Step";
        public const string RunScriptLoopButton = "Loop...";
        public const string RunScriptCloseButton = "Close";
        public const string RunScriptLoopTitle = "Loop Characteristics";
        public const string RunScriptLoopCountLabel = "Number of Loops:";
        public const string RunScriptLoopDelayLabel = "Delay (ms):";

        // ── ModScan View menu ──────────────────────────────────────────
        public const string ViewToolbar = "Toolbar";
        public const string ViewStatusBar = "Status Bar";
        public const string ViewDisplayBar = "Display Bar";
        public const string ViewConfig = "Config";
        public const string ViewConfigColors = "Colors";
        public const string ViewConfigBackground = "Background";
        public const string ViewConfigForeground = "Foreground";
        public const string ViewConfigStatus = "Status";
        public const string ViewConfigFont = "Font";

        // ── Window menu (both programs) ────────────────────────────────
        public const string WindowNewWindow = "New Window";
        public const string WindowCascade = "Cascade";
        public const string WindowTile = "Tile";
        public const string WindowArrangeIcons = "Arrange Icons";

        // ── Help menu ──────────────────────────────────────────────────
        public const string HelpTopics = "Help Topics";
        public const string AboutModScan = "About ModScan32...";
        public const string AboutModSim = "About Modsim32...";

        // ── Help ▸ Topics 窗口（【推断】：参考件打开 ModScan32.chm / ModSim32.HLP，
        //    复刻件不携带编译帮助文件，只开一个中性占位帮助窗口 —— 标题沿用菜单项原文，
        //    正文为复刻侧中性占位，不是参考件原文）─────────────────────────
        public const string HelpTopicsTitle = "Help Topics";
        public const string HelpTopicsPlaceholder =
            "Local help topics are not included in this recreation.";
        public const string HelpTopicsHint =
            "The original program opens its compiled help file here.\nRefer to the project documentation for usage help.";
        public const string HelpTopicsOkButton = "OK";

        // ── ModSim Help ▸ Topics 实测：
        //    本机无 WinHelp 引擎 → 标题 `ModSim32` 的消息框，正文逐字如下，单按钮确定（OK）。
        public const string HelpLaunchFailedMessage = "Failed to launch help.";

        // ── ModSim-only File entries ───────────────────────────────────
        public const string FileSaveTestConfig = "Save Test Config";
        public const string FileRestoreTestConfig = "Restore Test Config";
        public const string FilePrintPreview = "Print Preview";

        // ── ModSim Connection cascade ──────────────────────────────────
        public const string ModSimConnect = "Connect";
        public const string ModSimDisconnect = "Disconnect";
        public const string ModSimStatus = "Status";
        public const string ModSimTcpServer = "Modbus/TCP Svr";

        public static string ModSimSerialPort(int portNumber) => $"Port {portNumber}";

        public const string ModSimPort1 = "Port 1";
        public const string ModSimPort2 = "Port 2";
        public const string ModSimPort3 = "Port 3";
        public const string ModSimPort4 = "Port 4";
        public const string ModSimPort5 = "Port 5";
        public const string ModSimPort6 = "Port 6";
        public const string ModSimPort7 = "Port 7";
        public const string ModSimPort8 = "Port 8";
        public const string ModSimPort9 = "Port 9";

        // ── ModSim Display menu (10 entries; no Unsigned Decimal / Hex Addresses) ──
        public const string ModSimDisplayShowData = "Show Data";
        public const string ModSimDisplayShowTraffic = "Show Traffic";
        public const string ModSimDisplayBinary = "Binary";
        public const string ModSimDisplayDecimal = "Decimal";
        public const string ModSimDisplayHex = "Hex";
        public const string ModSimDisplayLongInteger = "Long Integer";
        public const string ModSimDisplayLongSwapped = "Long (Swapped)";
        public const string ModSimDisplayFloatingPoint = "Floating Point ";
        public const string ModSimDisplayFloatSwapped = "Float (Swapped) ";
        public const string ModSimDisplay64BitFloats = "64-Bit Floats";
        public const string ModSimDisplay64BitSwapped = "64-Bit Swapped";

        // ── ModScan toolbar row 1 (11 buttons) ─────────────────────────
        public const string ToolbarNew = "New";
        public const string ToolbarOpen = "Open";
        public const string ToolbarSave = "Save";
        public const string ToolbarQuickConnect = "Quick Connect";
        public const string ToolbarDisconnect = "Disconnect";
        public const string ToolbarDefineData = "Define Data";
        public const string ToolbarShowData = "Show Data";
        public const string ToolbarShowTraffic = "Show Traffic";
        public const string ToolbarPrint = "Print";
        public const string ToolbarAbout = "About";
        public const string ToolbarHelp = "Help";

        public const int ToolbarRow1ButtonCount = 11;

        // ── ModScan toolbar row 2 (8 format toggles) ───────────────────
        /// <summary>
        ///     Row 2 of the original toolbar selects the display format — it is NOT
        ///     a point-type selector. Labels are the UIA names of the running
        ///     reference program, in order, in three visual groups (4+2+2).
        ///     Word order for the multi-register entries comes from Setup ▸ Display
        ///     Options (MSRF / LSRF).
        /// </summary>
        public static readonly string[] ToolbarFormatLabels =
        [
            "Binary",
            "Decimal",
            "Integer",
            "Hex",
            "Float(MSRF)",
            "Float(LSRF)",
            "Double(MSRF)",
            "Double(LSRF)",
        ];

        public const int ToolbarRow2ButtonCount = 8;

        // ── Connection Details dialog ──────────────────────────────────
        public const string ConnectUsing = "Connect Using:";
        public const string RemoteModbusTcpServer = "Remote modbusTCP Server";
        public const string RemoteTelnetServer = "Remote TELNET Server";

        /// <summary>Serial entries of the cascade: COM1 … COM32 (verbatim label form).</summary>
        public static string DirectComPort(int n) => $"Direct Connection to COM{n}";

        public const int DirectComPortCount = 32;

        /// <summary>
        ///     The classic "Connect Using:" cascade in verbatim order — two remote entries
        ///     followed by Direct Connection to COM1 … COM32 (34 entries total,
        ///     docs/modscansim-parity.md §4.1).
        /// </summary>
        public static string[] ConnectUsingCascade()
        {
            string[] items = new string[2 + DirectComPortCount];
            items[0] = RemoteModbusTcpServer;
            items[1] = RemoteTelnetServer;
            for (int i = 0; i < DirectComPortCount; i++)
            {
                items[2 + i] = DirectComPort(i + 1);
            }

            return items;
        }

        public const string IpAddress = "IP Address:";
        public const string ServicePort = "Service Port:";
        public const string Configuration = "Configuration";
        public const string BaudRate = "Baud Rate:";
        public const string WordLength = "Word Length:";
        public const string ParityLabel = "Parity:";
        public const string StopBits = "Stop Bits:";
        public const string HardwareFlowControl = "Hardware Flow Control";
        public const string WaitForDsr = "Wait for DSR from slave";
        public const string WaitForCts = "Wait for CTS from slave";
        public const string DtrControlLabel = "DTR Control:";
        public const string RtsControlLabel = "RTS Control:";
        public const string RtsToggle = "Toggle";
        public const string RtsManual = "Manual";
        public const string DelayBeforeFirstChar = "ms after RTS before transmitting first character";
        public const string DelayAfterLastChar = "ms after last character before releasing RTS";
        public const string ProtocolSelections = "Protocol Selections...";

        // ── `Modbus Protocol Selections` 二级对话框（按钮 1019 打开的 #32770，363×335）──
        // 全部逐字来自参考件 controls.txt。
        public const string ProtocolSelectionsTitle = "Modbus Protocol Selections";
        public const string TransmissionMode = "Transmission Mode";
        public const string TransmissionStandard = "STANDARD";
        public const string TransmissionDanielEnronOmni = "DANIEL/ENRON/OMNI";
        public const string TransmissionAscii = "ASCII";
        public const string TransmissionRtu = "RTU";
        public const string SlaveResponseTimeout = "Slave Response Timeout";
        public const string DelayBetweenPolls = "Delay Between Polls";
        public const string MillisecondsSuffix = "(msecs)";
        public const string ForceMultipleWrite = "Force modbus command 15 and 16 for single-point writes.";
        public const string ForceMultipleWriteHint =
            "(To be used in cases where the slave does not support the single-point write functions 05 and 06.)";

        /// <summary>Baud cascade in verbatim order from the reference dialog.</summary>
        public static readonly string[] BaudRates =
        [
            "110", "300", "600", "1200", "2400", "4800", "9600", "14400",
            "19200", "38400", "56000", "57600", "115200", "128000", "256000",
        ];

        public static readonly string[] WordLengths = ["7", "8"];
        public static readonly string[] Parities = ["ODD", "EVEN", "NONE"];
        public static readonly string[] StopBitOptions = ["1", "2"];
        public static readonly string[] DtrControlOptions = ["Disable", "Enable", "Handshake"];
        public static readonly string[] RtsControlOptions = ["Disable", "Enable", "Handshake", "Toggle", "Manual"];

        // ── Display Definition dialog ──────────────────────────────────
        public const string DisplayDefinitionTitle = "Display Definition";
        public const string SlaveAddressLabel = "Slave Address:";
        public const string PointTypeLabel = "Point Type:";
        public const string PointAddressLabel = "Point Address:";
        public const string ScanRateLabel = "Scan Rate:";
        public const string MillisecondsLabel = "Milliseconds";
        public const string SecondsLabel = "Seconds";
        public const string ModbusDataGroup = "Modbus Data ";

        /// <summary>Point-type labels inside the dialog carry NO colon (verbatim).</summary>
        public static readonly string[] DialogPointTypes =
        [
            "01 COIL STATUS",
            "02 INPUT STATUS",
            "03 HOLDING REGISTER",
            "04 INPUT REGISTER",
        ];

        // ── About box（parity §4.4 逐字；ModScan32 实测 57664）───────────
        public const string AboutCaption = "ModScan...MODBUS DATA SCANNER";
        public const string AboutVersion = "ModScan - (Version 8.A00-10)";
        public const string AboutCopyright = "Copyright © 2014";
        public const string AboutLicenseLevel = "(OLE/JET Disabled, MMI Disabled)";
        public const string AboutRegisteredTo = "Registered To:";
        public const string AboutRegisteredOem = "OPTO22";
        public const string AboutRegisteredDealer = "APT";
        public const string AboutWeb = "Web: http://www.win-tech.com";
        public const string AboutEmail = "Email: support@win-tech.com";
        public const string AboutPostalAddress = "P.O.Box 907, Lewisburg, WV 24901";
        public const string AboutPhone = "(304) 645-5966";
        public const string AboutOkButton = "OK";

        /// <summary>
        ///     ModSim32 About 的版本行 —— 参考件 ModSim32 的 About 框内容未取证，
        ///     沿用复刻件既有文案（【推断】）；其余 §4.4 公共行两程序共用。
        /// </summary>
        public const string AboutSimVersion = "ModSim - (Version 8.A00)";

        // ── ModSim Connection ▸ Status：`Connection Status Counters`（实测）──
        public const string ConnectionStatusCountersTitle = "Connection Status Counters";
        public const string ConnectionStatusTcpChannel = "modbus/TCP:";
        public static string ConnectionStatusSerialChannel(int number) => $"COMM {number}:";
        public const string ConnectionStatusValidMessages = "Valid Messages";
        public const string ConnectionStatusInvalidCrcs = "Invalid CRCs";
        public const string ConnectionStatusResetButton = "Reset";
        public const string ConnectionStatusCancelButton = "Cancel";

        // ── ModSim File ▸ Save / Restore Test Config（实测菜单项 id 32781 / 32782；
        //    文件格式与内容未在参考件取证 → 复刻侧最小实现为版本化 JSON + 【推断】）──
        public const string TestConfigDialogTitle = "ModSim Test Config";
        public const string TestConfigSaveFailedTitle = "Save failed";
        public const string TestConfigRestoreFailedTitle = "Restore failed";
    }
}
