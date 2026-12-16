namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     Machine-readable mirror of docs/ui-standard-modscansim.md (the repo's
    ///     first-hand fact source for the ModScan32/ModSim32 pixel standard,
    ///     extracted from C:\HermesWorkspace\screenshot and
    ///     independently re-measured by the orchestrator). Screenshots are
    ///     96 DPI / scale 1.00, so every pixel value below is 1:1 Avalonia DIP.
    ///     🔴 Do not restate numbers from memory — edit only together with the
    ///     fact-source document.
    /// </summary>
    public static class UiStandard
    {
        // ── Global (§0) ──────────────────────────────────────────────
        public const double Scale = 1.0;
        public const int ReferenceWindowWidth = 1424;   // maximized MDI frame at 96 DPI
        public const int ReferenceWindowHeight = 744;

        // ── Window frame bands, maximized 1424x744 reference (§1) ───
        public const int MenuBarHeight = 18;
        public const int ToolbarRowHeight = 22;      // both rows
        public const int StatusBarHeight = 21;
        public const int MdiChildTitleHeight = 30;

        // ── Toolbar (§2) ────────────────────────────────────────────
        public const int ToolbarButtonWidth = 23;
        public const int ToolbarButtonHeight = 22;
        public const int ToolbarGroupGap = 8;
        public const int ToolbarRow1ButtonCount = 11;   // 🔴 replica currently has 8 (defect 3)
        public const int ToolbarRow2ButtonCount = 8;
        public static readonly (int X0, int X1)[] ToolbarRow1Buttons =
        [
            (6, 28), (29, 51), (52, 74),
            (83, 105), (106, 128),
            (137, 159), (160, 182), (183, 205),
            (214, 236), (237, 259), (260, 282),
        ];
        public static readonly int[] ToolbarRow2ButtonX0 = [6, 29, 52, 75, 106, 129, 160, 183];

        // ── Address / definition panel (§3) ─────────────────────────
        // Edit-box OUTER sizes (1px border included), both apps identical:
        public const int EditBoxAddressWidth = 64;
        public const int EditBoxAddressHeight = 24;
        public const int EditBoxLengthWidth = 64;
        public const int EditBoxLengthHeight = 24;
        public const int EditBoxDeviceIdWidth = 32;
        public const int EditBoxDeviceIdHeight = 24;
        public const int ComboBoxWidth = 199;
        public const int ComboBoxHeight = 23;
        public const int ComboBoxDropdownButtonWidth = 17;
        public const int CounterBoxWidth = 244;      // ModScan only
        public const int CounterBoxHeight = 36;
        public const int ResetCtrsButtonWidth = 80;  // ModScan only, OUTSIDE the counter box
        public const int ResetCtrsButtonHeight = 24;
        public const int EditRowPitch = 32;          // top-of-box row distance (Address→Length)
        public const int PanelLabelInkHeight = 10;   // bold, no AA
        public const int CounterLinePitch = 16;

        // ── Data window (§4) ────────────────────────────────────────
        public static readonly (int R, int G, int B) DataBackground = (192, 192, 192); // 🔴 replica ModScan paints Black (defect 2)
        public static readonly (int R, int G, int B) DataInk = (0, 0, 0);
        public static readonly (int R, int G, int B) WarningInk = (255, 0, 0);
        public static readonly (int R, int G, int B) MdiBackground = (171, 171, 171);
        public const int CharPitch = 8;              // both apps, monospace

        // ModScan data grid: x = 15 + 128*c + 8*k, y_ink_top = 360 + 13*r
        public const int ModScanEntryPitch = 128;
        public const int ModScanLinePitch = 13;
        public const int ModScanEntriesPerRow = 9;
        public const int ModScanDataInkHeight = 9;
        public const string ModScanCellPattern = @"^\d{5}: <\d{5}>$";      // "40001: <00000>" (space after colon)
        public const string ModSimCellPattern = @"^\d{5}:<\d{5}>$";       // "40001:<00000>" (NO space)

        // ModSim data grid: x = 14 + 144*c + 8*k, y_ink_top = 217 + 16*r
        public const int ModSimEntryPitch = 144;
        public const int ModSimLinePitch = 16;
        public const int ModSimEntriesPerRow = 6;
        public const int ModSimDataInkHeight = 10;
        public const int ModSimDataBorderThickness = 1; // 1px pure black; ModScan uses 2px sunken gray

        // ── Fonts (§5): measurable ink-band heights ─────────────────
        public const int MenuTextInkHeight = 13;
        public const int TitleTextInkHeight = 12;
        public const int StatusTextInkHeight = 12;
        /// <summary>Any framework text rendering taller than this fails defect-1 acceptance.</summary>
        public const int MaxFrameworkInkHeight = 15;

        // ── Status bar panels (§1) ──────────────────────────────────
        public const int StatusPanel2Width = 105;
        public const int StatusPanel3Width = 110;
        public const int StatusGripperWidth = 17;

        // ── Verbatim strings (already locked by ClassicText/MenuConstants) ──
        public const string ModScanWarning = "** Device NOT CONNECTED! **";
        public const string ModSimWarning = "* * * NOT CONNECTED! * * *";
    }
}
