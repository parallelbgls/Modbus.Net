namespace ModCommon.Services
{
    /// <summary>
    ///     Exact original WinTECH ModScan32 / ModSim32 UI strings (verbatim from
    ///     reference screenshots). Single source of truth so the XAML views and
    ///     tests can never drift from the originals.
    /// </summary>
    public static class ClassicText
    {
        // ── Status text ─────────────────────────────────────────────────
        public const string ModScanTitle = "ModScan32";
        public const string ModSimTitle = "ModSim32";
        public const string Unconnected = "UNCONNECTED";
        public const string ModScanStatusBarDisconnected = "ModScan32 - UNCONNECTED";

        /// <summary>ModScan data-area warning when not connected (two stars each side).</summary>
        public const string ModScanNotConnectedWarning = "** Device NOT CONNECTED! **";

        /// <summary>ModSim data-area warning when not connected (spaced single stars — NOT the same wording as ModScan).</summary>
        public const string ModSimNotConnectedWarning = "* * * NOT CONNECTED! * * *";

        /// <summary>Status-bar hint shown on the master before the first connection.</summary>
        public const string ShowModbusData = "Show modbus data";

        public static string ModScanStatusBarConnected(string target) => $"ModScan32 - ({target})";

        // ── Window / child-document titles ──────────────────────────────
        public const string ModScanChildTitle = "ModSca1";
        public const string ModSimChildTitle = "ModSim1";

        /// <summary>Shell status line while the shared slave server is stopped.</summary>
        public const string ModSimStatusStopped = "ModSim32 - STOPPED";

        /// <summary>
        ///     Verbatim original main-window title (ModScan.h–m title bar:
        ///     "ModScan32 - ModSca1" — the MDI frame shows the child name).
        /// </summary>
        public const string ModScanWindowTitle = "ModScan32 - ModSca1";

        /// <summary>
        ///     Verbatim original main-window title (ModSim.c–i title bar:
        ///     "ModSim32 - ModSim1").
        /// </summary>
        public const string ModSimWindowTitle = "ModSim32 - ModSim1";

        // ── Write Register dialog ───────────────────────────────────────
        public const string WriteRegisterTitle = "Write Register";
        public const string NodeLabel = "Node:";
        public const string AddressLabel = "Address:";
        /// <summary>Hint the reference prints under the Address box when Hex Addresses is on.</summary>
        public const string HexAddressesHint = "(HEX)";
        public const string LengthLabel = "Length:";
        public const string DeviceIdLabel = "Device Id:";
        public const string ValueLabel = "Value:";
        public const string UpdateButton = "Update";
        public const string CancelButton = "Cancel";
        public const string AutoSimulationButton = "Auto Simulation";

        // ── Select Service Port dialog (ModSim) ─────────────────────────
        public const string SelectServicePortTitle = "Select Service Port";
        public const string ModbusTcpServicePortLabel = "Modbus/TCP Service Port";
        public const string DefaultServicePort = "502";
        public const string OkButton = "OK";

        // ── ModSim Connection ▸ Status message box ──────────────────────
        public const string ModSimServerStopped = "Modbus/TCP Server STOPPED";

        /// <summary>RTU 宿主的状态行（Reference 在 SERIAL 模式同样报 LISTENING 但带端口名）。</summary>
        public static string ModSimSerialListening(string portName) => $"Modbus RTU Server LISTENING on {portName}";

        /// <summary>串口打不开时的状态行（参考件同样把失败放进状态栏而不是退出）。</summary>
        public static string ModSimSerialFailed(string portName) => $"Modbus RTU Server: cannot open {portName}";


        public static string ModSimServerListening(int port) => $"Modbus/TCP Server LISTENING on port {port}";

        // ── Exit save confirmation (A9, ModScan.m) ──────────────────────
        /// <summary>
        ///     Exit prompt when the session has unsaved state — original wording
        ///     uses the MDI child title: "Save changes to ModSca1?".
        /// </summary>
        public static string SaveChangesPrompt(string childTitle) => $"Save changes to {childTitle}?";

        public const string YesButton = "Yes";
        public const string NoButton = "No";

        // ── Counters ────────────────────────────────────────────────────
        public const string NumberOfPolls = "Number of Polls:";
        public const string ValidSlaveResponses = "Valid Slave Responses:";
        public const string ResetCtrs = "Reset Ctrs";

        // ── Point type combo ────────────────────────────────────────────
        public const string ModbusPointType = "MODBUS Point Type";
    }
}
