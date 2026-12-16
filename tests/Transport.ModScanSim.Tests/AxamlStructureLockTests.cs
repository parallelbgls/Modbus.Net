using System.Reflection;
using System.Xml.Linq;
using ModCommon.Services;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     Round-3 structure locks for the shipped .axaml views. Avalonia views
    ///     cannot be rendered inside a unit test, so the source XML is the
    ///     assertion target: the views are copied next to the test assembly
    ///     (see the csproj) and parsed here. Every menu/label assertion resolves
    ///     the "{x:Static svc:…}" markup through reflection — a literal string
    ///     where a constant reference is required FAILS the test, which is what
    ///     "constants exist ≠ menu is wired" needs to guard against.
    /// </summary>
    public class AxamlStructureLockTests
    {
        private static readonly XNamespace Av = "https://github.com/avaloniaui";
        private const string StaticPrefix = "{x:Static svc:";

        private static XDocument LoadView(string app, string fileName)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "axaml", app, fileName);
            Assert.True(File.Exists(path), $"shipped view not copied to the test output: {path}");
            return XDocument.Load(path);
        }

        private static XDocument ModScanView(string fileName) => LoadView("ModScanSharp", fileName);
        private static XDocument ModSimView(string fileName) => LoadView("ModSimSharp", fileName);

        /// <summary>
        ///     Resolve an "{x:Static svc:MenuConstants.X}" / "{x:Static svc:ClassicText.Y}"
        ///     attribute to the verbatim constant string it references.
        /// </summary>
        private static string ResolveStatic(string expression, string context)
        {
            Assert.True(
                expression.StartsWith(StaticPrefix, StringComparison.Ordinal) && expression.EndsWith('}'),
                $"{context}: expected an x:Static constant reference (no AXAML literals), got '{expression}'");
            string member = expression.Substring(StaticPrefix.Length, expression.Length - StaticPrefix.Length - 1);
            string[] parts = member.Split('.');
            Assert.True(parts.Length == 2, $"{context}: malformed x:Static reference '{expression}'");
            Type type = parts[0] switch
            {
                nameof(MenuConstants) => typeof(MenuConstants),
                nameof(ClassicText) => typeof(ClassicText),
                _ => throw new InvalidOperationException($"unknown constant class '{parts[0]}' in {context}"),
            };
            FieldInfo? field = type.GetField(parts[1], BindingFlags.Public | BindingFlags.Static);
            Assert.True(field is not null, $"{context}: {parts[0]}.{parts[1]} does not exist");
            return (string)field!.GetRawConstantValue()!;
        }

        private static string Header(XElement item) =>
            ResolveStatic(item.Attribute("Header")!.Value, "MenuItem header");

        private static IEnumerable<XElement> MenuItems(XElement parent) =>
            parent.Elements(Av + "MenuItem");

        private static XElement TopMenu(XDocument doc, string header)
        {
            XElement menu = doc.Descendants(Av + "Menu").Single();
            XElement? found = MenuItems(menu).FirstOrDefault(m => Header(m) == header);
            Assert.True(found is not null, $"top-level menu '{header}' not found");
            return found!;
        }

        private static string[] ChildHeaders(XElement parent) =>
            MenuItems(parent).Select(Header).ToArray();

        // ── A1 + menu bar order (ModScan.h/i/l: File/Connection/Setup/View/Window/Help) ──

        [Fact]
        public void ModScan_MenuBar_SixMenus_IncludingView_InOriginalOrder()
        {
            XDocument doc = ModScanView("ModScanWindow.axaml");
            XElement menu = doc.Descendants(Av + "Menu").Single();
            string[] headers = MenuItems(menu).Select(Header).ToArray();

            // A1: "View" was missing from the replica menu bar — locked here.
            Assert.Equal(
                ["File", "Connection", "Setup", "View", "Window", "Help"],
                headers);
        }

        [Fact]
        public void ModSim_MenuBar_DisplayNotView_WithWindowMenu()
        {
            XDocument doc = ModSimView("ModSimWindow.axaml");
            XElement menu = doc.Descendants(Av + "Menu").Single();
            string[] headers = MenuItems(menu).Select(Header).ToArray();

            // B1: Display (NOT View) + Window.
            Assert.Equal(
                ["File", "Connection", "Display", "Window", "Help"],
                headers);
        }

        // ── A2/A3: Setup menu and Display Options are WIRED, not just constants ──
        // §1: the reference Setup menu is Data Definition / Display Options /
        // Extended / ─ / Text Capture / Dbase Capture / Capture Off / ─ / Reset Ctrs.

        [Fact]
        public void ModScan_SetupMenu_SevenItems_VerbatimOrder()
        {
            XDocument doc = ModScanView("ModScanWindow.axaml");
            Assert.Equal(
                [
                    "Data Definition",
                    "Display Options",
                    "Extended",
                    "Text Capture",
                    "Dbase Capture",
                    "Capture Off",
                    "Reset Ctrs",
                ],
                ChildHeaders(TopMenu(doc, "Setup")));
        }

        [Fact]
        public void ModScan_DisplayOptions_TenItems_VerbatimOrder()
        {
            XDocument doc = ModScanView("ModScanWindow.axaml");
            XElement displayOptions = MenuItems(TopMenu(doc, "Setup"))
                .Single(m => Header(m) == "Display Options");

            // A3: the ten entries, top to bottom (ModScan.h).
            Assert.Equal(
                [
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
                ],
                ChildHeaders(displayOptions));
        }

        [Theory]
        [InlineData("Long Integer")]
        [InlineData("Floating Point")]
        [InlineData("Double Float")]
        public void ModScan_MultiWordFormats_CarryMsrfLsrfCascade(string entry)
        {
            XDocument doc = ModScanView("ModScanWindow.axaml");
            XElement displayOptions = MenuItems(TopMenu(doc, "Setup"))
                .Single(m => Header(m) == "Display Options");
            XElement item = MenuItems(displayOptions).Single(m => Header(m) == entry);

            // The reference cascade is exactly two items (MSRF / LSRF) — the old
            // four-entry AB CD / DC BA / BA DC / CD AB reading was wrong.
            Assert.Equal(
                ["Most Significant Register First", "Least Significant Register First"],
                ChildHeaders(item));
        }

        // ── Setup ▸ Extended（parity §4.5）：四条命令接线 + 对话框视图锁 ──

        [Fact]
        public void ModScan_ExtendedMenu_FiveChildren_VerbatimOrder_AndEnabled()
        {
            XDocument doc = ModScanView("ModScanWindow.axaml");
            XElement extended = MenuItems(TopMenu(doc, "Setup")).Single(m => Header(m) == "Extended");

            Assert.Equal(
                ["Force Coils", "Preset Regs", "Mask Write", "User Msg", "Run Script"],
                ChildHeaders(extended));
            Assert.NotEqual("False", extended.Attribute("IsEnabled")?.Value);
        }

        [Fact]
        public void ModScan_ExtendedCommands_AreWiredWithClickHandlers()
        {
            XDocument doc = ModScanView("ModScanWindow.axaml");
            XElement extended = MenuItems(TopMenu(doc, "Setup")).Single(m => Header(m) == "Extended");

            foreach (string header in new[] { "Force Coils", "Preset Regs", "Mask Write", "User Msg", "Run Script" })
            {
                XElement item = MenuItems(extended).Single(m => Header(m) == header);
                Assert.False(
                    string.IsNullOrEmpty(item.Attribute("Click")?.Value),
                    $"'{header}' has no Click handler wired");
            }

            // Text Capture 已接线：菜单项可点（Capture On），Capture Off 用 ActiveDocument.TextCapture 控制可用性。
            XElement capture = MenuItems(TopMenu(doc, "Setup")).Single(m => Header(m) == "Text Capture");
            Assert.NotEqual("False", capture.Attribute("IsEnabled")?.Value);
            Assert.False(string.IsNullOrEmpty(capture.Attribute("Click")?.Value),
                "'Text Capture' has no Click handler wired");

            XElement captureOff = MenuItems(TopMenu(doc, "Setup")).Single(m => Header(m) == "Capture Off");
            Assert.False(string.IsNullOrEmpty(captureOff.Attribute("Click")?.Value),
                "'Capture Off' has no Click handler wired");
            Assert.Equal("{Binding ActiveDocument.TextCapture}", captureOff.Attribute("IsEnabled")?.Value);
        }

        [Fact]
        public void RunScriptWindow_HasPathBoxesAndCommandButtons()
        {
            XDocument doc = ModScanView("RunScriptWindow.axaml");
            Assert.Equal("Run Script", ResolveStatic(doc.Root!.Attribute("Title")!.Value, "RunScript Title"));

            string[] labels = StaticTexts(doc);
            Assert.Contains("Script File:", labels);
            Assert.Contains("Log File:", labels);

            string[] buttons = Buttons(doc);
            Assert.Contains("Browse...", buttons);
            Assert.Contains("Run", buttons);
            Assert.Contains("Step", buttons);
            Assert.Contains("Loop...", buttons);
            Assert.Contains("Close", buttons);

            List<XElement> scriptBoxes = doc.Descendants(Av + "TextBox").ToList();
            Assert.Contains(scriptBoxes, tb =>
                tb.Attribute("Text")?.Value == "{Binding ScriptPath, Mode=TwoWay}");
            Assert.Contains(scriptBoxes, tb =>
                tb.Attribute("Text")?.Value == "{Binding LogPath, Mode=TwoWay}");
        }

        [Fact]
        public void LoopDialogWindow_HasLoopCharacteristicsFields()
        {
            XDocument doc = ModScanView("LoopDialogWindow.axaml");
            Assert.Equal("Loop Characteristics",
                ResolveStatic(doc.Root!.Attribute("Title")!.Value, "LoopDialog Title"));

            string[] labels = StaticTexts(doc);
            Assert.Contains("Number of Loops:", labels);
            Assert.Contains("Delay (ms):", labels);

            Assert.Equal(["OK", "Cancel"], Buttons(doc));
        }

        [Fact]
        public void ForceCoilsWindow_UsesTheFirstLevelControlTable()
        {
            XDocument doc = ModScanView("ForceCoilsWindow.axaml");
            Assert.Equal("15: FORCE MULTIPLE COILS", ResolveStatic(doc.Root!.Attribute("Title")!.Value, "ForceCoils Title"));

            string[] labels = StaticTexts(doc);
            Assert.Contains("Slave Device:", labels);
            Assert.Contains("Address:", labels);
            Assert.Contains("Number of Points:", labels);

            Assert.Equal(["OK", "Cancel"], Buttons(doc));
        }

        [Fact]
        public void ForceCoilsValuesWindow_IsScrollableWithOneOnOffPairPerCoil()
        {
            XDocument doc = ModScanView("ForceCoilsValuesWindow.axaml");

            XElement scroll = doc.Descendants(Av + "ScrollViewer").Single();
            Assert.Equal("Visible", scroll.Attribute("VerticalScrollBarVisibility")?.Value);

            // 每个线圈一行，模板里 ON/OFF 各一个单选。
            Assert.Equal(2, doc.Descendants(Av + "RadioButton").Count());
            Assert.Equal(["ON", "OFF"], doc.Descendants(Av + "RadioButton")
                .Select(r => ResolveStatic(r.Attribute("Content")!.Value, "coil radio")).ToArray());
            Assert.Equal(["{Binding IsOn, Mode=TwoWay}", "{Binding IsOff, Mode=TwoWay}"],
                doc.Descendants(Av + "RadioButton")
                    .Select(r => r.Attribute("IsChecked")!.Value).ToArray());
            Assert.Equal(["OK", "Cancel"], Buttons(doc));
        }

        [Fact]
        public void PresetRegsWindow_UsesTheSameFirstLevelFields()
        {
            XDocument doc = ModScanView("PresetRegsWindow.axaml");
            Assert.Equal("16: PRESET MULTIPLE REGISTERS", ResolveStatic(doc.Root!.Attribute("Title")!.Value, "PresetRegs Title"));

            string[] labels = StaticTexts(doc);
            Assert.Contains("Slave Device:", labels);
            Assert.Contains("Address:", labels);
            Assert.Contains("Number of Points:", labels);
            Assert.Equal(["OK", "Cancel"], Buttons(doc));
        }

        [Fact]
        public void PresetRegsValuesWindow_HasPerRegisterBoxesAndToFromFileButtons()
        {
            XDocument doc = ModScanView("PresetRegsValuesWindow.axaml");

            XElement scroll = doc.Descendants(Av + "ScrollViewer").Single();
            Assert.Equal("Visible", scroll.Attribute("VerticalScrollBarVisibility")?.Value);
            Assert.Contains(doc.Descendants(Av + "TextBox"),
                tb => tb.Attribute("Text")?.Value == "{Binding Text, Mode=TwoWay}");
            Assert.Equal(["To File", "From File", "OK", "Cancel"], Buttons(doc));
        }

        [Fact]
        public void MaskWriteWindow_HasBothSixteenBitGroups()
        {
            XDocument doc = ModScanView("MaskWriteWindow.axaml");
            Assert.Equal("Mask Write Register", ResolveStatic(doc.Root!.Attribute("Title")!.Value, "MaskWrite Title"));

            string[] labels = StaticTexts(doc);
            Assert.Contains("Node:", labels);
            Assert.Contains("Address:", labels);
            Assert.Contains("AND Mask", labels);
            Assert.Contains("OR Mask", labels);

            string[] bitSources = doc.Descendants(Av + "ItemsControl")
                .Select(ic => ic.Attribute("ItemsSource")?.Value ?? string.Empty)
                .ToArray();
            Assert.Contains("{Binding AndNibbles}", bitSources);
            Assert.Contains("{Binding OrNibbles}", bitSources);
            Assert.Equal(["Update", "Cancel"], Buttons(doc));
        }

        [Fact]
        public void UserMsgWindow_HasCommandAndResultBoxes()
        {
            XDocument doc = ModScanView("UserMsgWindow.axaml");

            string[] labels = StaticTexts(doc);
            Assert.Contains("Command:", labels);
            Assert.Contains("Response:", labels);

            XElement result = doc.Descendants(Av + "TextBox")
                .Single(tb => tb.Attribute("Text")?.Value == "{Binding ResponseText}");
            Assert.Equal("True", result.Attribute("IsReadOnly")?.Value);
            Assert.Equal(["Send", "Close"], Buttons(doc));
        }

        private static string[] StaticTexts(XDocument doc) =>
            doc.Descendants(Av + "TextBlock")
                .Select(t => t.Attribute("Text")?.Value)
                .Where(v => v is not null && v.StartsWith(StaticPrefix, StringComparison.Ordinal))
                .Select(v => ResolveStatic(v!, "TextBlock Text"))
                .ToArray();

        private static string[] Buttons(XDocument doc) =>
            doc.Descendants(Av + "Button")
                .Select(b => ResolveStatic(b.Attribute("Content")!.Value, "Button Content"))
                .ToArray();

        [Fact]
        public void ModScan_ConnectionMenu_ConnectDisconnectAutoStartQuickConnect()
        {
            XDocument doc = ModScanView("ModScanWindow.axaml");
            Assert.Equal(
                ["Connect", "Disconnect", "Auto-Start", "QuickConnect"],
                ChildHeaders(TopMenu(doc, "Connection")));
        }

        [Fact]
        public void ModSim_ConnectionMenu_CascadeWithNinePortsAndTcpServer()
        {
            XDocument doc = ModSimView("ModSimWindow.axaml");
            XElement connection = TopMenu(doc, "Connection");
            Assert.Equal(["Connect", "Disconnect", "Status"], ChildHeaders(connection));

            string[] ninePorts =
            [
                "Port 1", "Port 2", "Port 3", "Port 4", "Port 5",
                "Port 6", "Port 7", "Port 8", "Port 9", "Modbus/TCP Svr",
            ];

            XElement connect = MenuItems(connection).Single(m => Header(m) == "Connect");
            Assert.Equal(ninePorts, ChildHeaders(connect));

            // Disconnect mirrors the same nine ports + the TCP server (reference ids
            // 32771-32774/32788-32792): which port is up does not change the item list.
            XElement disconnect = MenuItems(connection).Single(m => Header(m) == "Disconnect");
            Assert.Equal(ninePorts, ChildHeaders(disconnect));

            // The reference's two submenus hold exactly 10 items with no separators
            // (Win32 menu read: items=10 for both), so a Separator here would be a drift.
            Assert.DoesNotContain(connect.Elements(), e => e.Name.LocalName == "Separator");
            Assert.DoesNotContain(disconnect.Elements(), e => e.Name.LocalName == "Separator");
        }

        // ── Round-3 title fix: verbatim MDI-child titles via ClassicText ──

        [Fact]
        public void ModScan_WindowTitle_IsVerbatimOriginal()
        {
            XDocument doc = ModScanView("ModScanWindow.axaml");
            string title = ResolveStatic(
                doc.Root!.Attribute("Title")!.Value, "ModScanWindow Title");
            Assert.Equal("ModScan32 - ModSca1", title);
        }

        [Fact]
        public void ModSim_WindowTitle_IsVerbatimOriginal()
        {
            XDocument doc = ModSimView("ModSimWindow.axaml");
            string title = ResolveStatic(
                doc.Root!.Attribute("Title")!.Value, "ModSimWindow Title");
            Assert.Equal("ModSim32 - ModSim1", title);
        }

        // ── A6/B7: the two DIFFERENT not-connected warnings, red, atop the data area ──

        private static XElement FindWarningBlock(XDocument doc, string expectedText, string context)
        {
            XElement? block = doc.Descendants(Av + "TextBlock").FirstOrDefault(tb =>
                tb.Attribute("Text") is not null &&
                tb.Attribute("Text")!.Value.StartsWith(StaticPrefix, StringComparison.Ordinal) &&
                ResolveStatic(tb.Attribute("Text")!.Value, context) == expectedText);
            Assert.True(block is not null, $"{context}: warning TextBlock not found");
            return block!;
        }

        [Fact]
        public void ModScan_NotConnectedWarning_RedAndBoundToConnectionState()
        {
            // P3: the data area lives in the MDI child document view.
            XDocument doc = ModScanView("ModScanDocumentView.axaml");
            XElement warning = FindWarningBlock(
                doc, "** Device NOT CONNECTED! **", "ModScan A6 warning");

            Assert.Equal("Red", warning.Attribute("Foreground")!.Value);
            Assert.Equal("{Binding !IsConnected}", warning.Attribute("IsVisible")!.Value);
        }

        [Fact]
        public void ModSim_NotConnectedWarning_SpacedStars_RedAndBoundToServerState()
        {
            XDocument doc = ModSimView("ModSimDocumentView.axaml");
            XElement warning = FindWarningBlock(
                doc, "* * * NOT CONNECTED! * * *", "ModSim B7 warning");

            Assert.Equal("Red", warning.Attribute("Foreground")!.Value);
            Assert.Equal("{Binding !IsRunning}", warning.Attribute("IsVisible")!.Value);
        }

        // ── A5/B5: classic flowing single-line data cells ──

        [Fact]
        public void ModScan_DataArea_FlowsClassicCellText()
        {
            // P3: the data area lives in the MDI child document view.
            XDocument doc = ModScanView("ModScanDocumentView.axaml");
            XElement items = doc.Descendants(Av + "ItemsControl")
                .Single(ic => ic.Attribute("ItemsSource")?.Value == "{Binding Points}");

            // Parity §7.1: cells fill a column top-to-bottom in 12-row columns before
            // the next column starts — ColumnGridPanel (not a flowing WrapPanel).
            XNamespace views = "using:ModScanSharp.Views";
            Assert.True(items.Descendants(views + "ColumnGridPanel").Any(),
                "Points ItemsControl must use a ColumnGridPanel (12 rows per column, parity §7.1)");
            XElement cell = items.Descendants(Av + "TextBlock")
                .Single(tb => tb.Attribute("Text")?.Value == "{Binding Text}");
            Assert.Equal("gridcell", cell.Attribute("Classes")!.Value);
            // A4: double-click opens the Write Register dialog.
            Assert.Contains(
                cell.Ancestors(Av + "Border"),
                b => b.Attribute("DoubleTapped")?.Value == "OnPointDoubleTapped");
        }

        [Fact]
        public void ModSim_DataArea_GreyBackgroundFlowsClassicCellText()
        {
            XDocument doc = ModSimView("ModSimDocumentView.axaml");
            XElement items = doc.Descendants(Av + "ItemsControl")
                .Single(ic => ic.Attribute("ItemsSource")?.Value == "{Binding VisiblePoints}");

            Assert.True(items.Descendants(Av + "WrapPanel").Any(), "VisiblePoints ItemsControl must use a WrapPanel");
            XElement cell = items.Descendants(Av + "TextBlock")
                .Single(tb => tb.Attribute("Text")?.Value == "{Binding Text}");
            Assert.Equal("simcell", cell.Attribute("Classes")!.Value);
            // B5: the single list sits on the original grey background.
            XElement viewer = items.Ancestors(Av + "ScrollViewer").Single();
            Assert.Equal("#C0C0C0", viewer.Attribute("Background")!.Value);
            // B6: double-click opens the Write Register dialog.
            Assert.Contains(
                cell.Ancestors(Av + "Border"),
                b => b.Attribute("DoubleTapped")?.Value == "OnPointDoubleTapped");
            // B4/B5 core layout: no TabControl / DataGrid anywhere in the window.
            Assert.False(doc.Descendants(Av + "TabControl").Any(), "B5: TabControl must be gone");
            Assert.False(doc.Descendants(Av + "DataGrid").Any(), "B5: DataGrid must be gone");
        }

        // ── B4: ModSim config row drives the single list ──

        [Fact]
        public void ModSim_ConfigRow_DeviceIdAddressPointTypeLength()
        {
            XDocument doc = ModSimView("ModSimDocumentView.axaml");
            string[] labels = doc.Descendants(Av + "TextBlock")
                .Where(tb => tb.Attribute("Text")?.Value.StartsWith(StaticPrefix, StringComparison.Ordinal) == true)
                .Select(tb => ResolveStatic(tb.Attribute("Text")!.Value, "ModSim config label"))
                .ToArray();

            Assert.Contains("Device Id:", labels);
            Assert.Contains("Address:", labels);
            Assert.Contains("MODBUS Point Type", labels);
            Assert.Contains("Length:", labels);

            Assert.True(BoundControlExists(doc, "DeviceIdText"));
            Assert.True(BoundControlExists(doc, "AddressText"));
            Assert.True(BoundControlExists(doc, "LengthText"));
            XElement combo = doc.Descendants(Av + "ComboBox").Single();
            Assert.Equal("{Binding PointTypes}", combo.Attribute("ItemsSource")!.Value);
            Assert.Equal("{Binding SelectedPointTypeIndex}", combo.Attribute("SelectedIndex")!.Value);
        }

        private static bool BoundControlExists(XDocument doc, string propertyName) =>
            doc.Descendants().Any(e =>
                e.Attribute("Text")?.Value == "{Binding " + propertyName + "}");

        /// <summary>
        ///     Serialise a view to its markup with all XML comments stripped, so
        ///     "the replica must not contain X" locks assert on real markup and
        ///     never trip over an explanatory comment that mentions X.
        /// </summary>
        private static string MarkupWithoutComments(XDocument doc)
        {
            XDocument copy = new(doc);
            foreach (XComment comment in copy.DescendantNodes().OfType<XComment>().ToList())
            {
                comment.Remove();
            }

            return copy.ToString();
        }

        // ── A4/B6: Write Register dialogs ──

        private static void AssertWriteRegisterDialog(XDocument doc)
        {
            string title = ResolveStatic(doc.Root!.Attribute("Title")!.Value, "WriteRegister Title");
            Assert.Equal("Write Register", title);

            Assert.True(BoundControlExists(doc, "NodeText"));
            Assert.True(BoundControlExists(doc, "AddressText"));
            Assert.True(BoundControlExists(doc, "ValueText"));

            string[] buttons = doc.Descendants(Av + "Button")
                .Select(b => ResolveStatic(b.Attribute("Content")!.Value, "WriteRegister button"))
                .ToArray();
            Assert.Contains("Update", buttons);
            Assert.Contains("Cancel", buttons);
            Assert.Contains("Auto Simulation", buttons);

            // The Auto Simulation button belongs to the ModSim variant only
            // (hidden when MasterWrite=true); the Node: row hides for ModSim.
            XElement autoSim = doc.Descendants(Av + "Button")
                .Single(b => ResolveStatic(b.Attribute("Content")!.Value, "Auto Simulation button") == "Auto Simulation");
            Assert.Equal("{Binding !MasterWrite}", autoSim.Attribute("IsVisible")!.Value);
            XElement nodeLabel = doc.Descendants(Av + "TextBlock")
                .Single(tb => tb.Attribute("Text")?.Value == StaticPrefix + "ClassicText.NodeLabel}");
            Assert.Equal("{Binding MasterWrite}", nodeLabel.Attribute("IsVisible")!.Value);
        }

        [Fact]
        public void ModScan_WriteRegisterDialog_NodeAddressValue_UpdateCancel()
        {
            AssertWriteRegisterDialog(ModScanView("WriteRegisterWindow.axaml"));
        }

        [Fact]
        public void ModSim_WriteRegisterDialog_AddressValue_UpdateCancelAutoSimulation()
        {
            AssertWriteRegisterDialog(ModSimView("WriteRegisterWindow.axaml"));
        }

        // ── B3: Select Service Port dialog ──

        [Fact]
        public void ModSim_SelectServicePortDialog_LabelDefault502_OkCancel()
        {
            XDocument doc = ModSimView("SelectServicePortWindow.axaml");
            string title = ResolveStatic(doc.Root!.Attribute("Title")!.Value, "SelectServicePort Title");
            Assert.Equal("Select Service Port", title);

            string[] texts = doc.Descendants(Av + "TextBlock")
                .Select(tb => ResolveStatic(tb.Attribute("Text")!.Value, "SelectServicePort label"))
                .ToArray();
            Assert.Contains("Modbus/TCP Service Port", texts);

            XElement portBox = doc.Descendants(Av + "TextBox").Single();
            Assert.Equal("502", ResolveStatic(portBox.Attribute("Text")!.Value, "SelectServicePort default"));

            string[] buttons = doc.Descendants(Av + "Button")
                .Select(b => ResolveStatic(b.Attribute("Content")!.Value, "SelectServicePort button"))
                .ToArray();
            Assert.Equal(["OK", "Cancel"], buttons);
        }

        // ── A9: exit save confirmation ──

        [Fact]
        public void ModScan_SaveChangesDialog_PromptBinding_YesNoCancel()
        {
            XDocument doc = ModScanView("SaveChangesWindow.axaml");
            string title = ResolveStatic(doc.Root!.Attribute("Title")!.Value, "SaveChanges Title");
            Assert.Equal("ModScan32", title);

            XElement prompt = doc.Descendants(Av + "TextBlock")
                .Single(tb => tb.Attribute("Text")?.Value == "{Binding Prompt}");
            Assert.NotNull(prompt);

            string[] buttons = doc.Descendants(Av + "Button")
                .Select(b => ResolveStatic(b.Attribute("Content")!.Value, "SaveChanges button"))
                .ToArray();
            Assert.Equal(["Yes", "No", "Cancel"], buttons);
        }

        // ── §2: toolbar (row 1 = 11 buttons, row 2 = 8 format toggles) ──

        [Fact]
        public void ModScan_Toolbar_SecondRow_BindsEightFormatToggles()
        {
            XDocument doc = ModScanView("ModScanWindow.axaml");
            // P3: the display bar drives the ACTIVE document's format list / command.
            XElement toolbar = doc.Descendants(Av + "ItemsControl")
                .Single(ic => ic.Attribute("ItemsSource")?.Value == "{Binding ActiveDocument.ToolbarFormats}");
            XElement button = toolbar.Descendants(Av + "Button").Single();
            Assert.Equal("{Binding}", button.Attribute("Content")!.Value);
            Assert.Equal(
                "{Binding DataContext.ActiveDocument.SelectToolbarFormatCommand, RelativeSource={RelativeSource AncestorType=Window}}",
                button.Attribute("Command")!.Value);
        }

        [Fact]
        public void ModScan_Toolbar_FirstRow_HasElevenButtons()
        {
            XDocument doc = ModScanView("ModScanWindow.axaml");
            XElement toolbar = doc.Descendants(Av + "StackPanel")
                .First(sp => sp.Attribute("IsVisible")?.Value == "{Binding ShowToolbar}");
            // The first horizontal strip is row 1; the ItemsControl below it is
            // row 2 and carries its own templated Button.
            XElement row1 = toolbar.Elements(Av + "StackPanel")
                .Single(sp => sp.Attribute("Orientation")?.Value == "Horizontal");
            int buttons = row1.Elements(Av + "Button").Count()
                          + row1.Elements(Av + "ToggleButton").Count();
            Assert.Equal(MenuConstants.ToolbarRow1ButtonCount, buttons);
        }

        // ── A11/B8: self-invented controls stay OUT of the views (VM state may keep them) ──

        [Fact]
        public void ModScan_View_HasNoSelfInventedPollControls()
        {
            XDocument doc = ModScanView("ModScanWindow.axaml");
            string raw = MarkupWithoutComments(doc);

            // A11: the original polls automatically after connecting — no
            // "Poll ms:" field, no Start/Stop polling buttons in the view.
            Assert.DoesNotContain("Poll ms", raw);
            Assert.DoesNotContain("Start Polling", raw);
            Assert.DoesNotContain("Stop Polling", raw);
            Assert.DoesNotContain("{Binding StartPollCommand}", raw);
            Assert.DoesNotContain("{Binding StopPollCommand}", raw);
            Assert.DoesNotContain("{Binding PollIntervalText}", raw);
        }

        [Fact]
        public void ModSim_View_HasNoSelfInventedCounterBoxes()
        {
            XDocument doc = ModSimView("ModSimDocumentView.axaml");
            string raw = MarkupWithoutComments(doc);

            // B8: the original ModSim child window shows NO request/response counters.
            Assert.DoesNotContain("{Binding RequestCount", raw);
            Assert.DoesNotContain("{Binding ResponseCount", raw);
            // B3: no panel-level TCP port field / server buttons (menu-triggered dialog instead).
            Assert.DoesNotContain("Start Server", raw);
            Assert.DoesNotContain("Stop Server", raw);
            Assert.DoesNotContain("TCP Port:", raw);
        }

        // ── P6 后半：Help ▸ Topics / About（§4.4 逐字）/ Connection Status Counters /
        //              Save/Restore Test Config / Dbase Capture + Custom Form 置灰 ──

        [Theory]
        [InlineData("ModScanSharp", "ModScanHelp", "About ModScan32...")]
        [InlineData("ModSimSharp", "ModSimHelp", "About Modsim32...")]
        public void HelpMenu_TopicsEnabledWithClick_AndAboutWired(string app, string helpConst, string aboutText)
        {
            XDocument doc = LoadView(app, app == "ModScanSharp" ? "ModScanWindow.axaml" : "ModSimWindow.axaml");
            XElement help = MenuItems(doc.Descendants(Av + "Menu").Single())
                .Single(m => Header(m) == ResolveStatic("{x:Static svc:MenuConstants." + helpConst + "}", "help menu"));

            XElement topics = MenuItems(help).Single(m => Header(m) == "Help Topics");
            Assert.NotEqual("False", topics.Attribute("IsEnabled")?.Value);
            Assert.False(string.IsNullOrEmpty(topics.Attribute("Click")?.Value), "Help ▸ Help Topics has no Click handler");

            XElement about = MenuItems(help).Single(m => Header(m) == aboutText);
            Assert.False(string.IsNullOrEmpty(about.Attribute("Click")?.Value), "Help ▸ About has no Click handler");
        }

        [Theory]
        [InlineData("ModScanSharp")]
        public void HelpTopicsWindow_TitleAndNeutralPlaceholder_ThroughConstants(string app)
        {
            XDocument doc = LoadView(app, "HelpTopicsWindow.axaml");
            Assert.Equal("Help Topics", ResolveStatic(doc.Root!.Attribute("Title")!.Value, "HelpTopics Title"));
            string[] texts = StaticTexts(doc);
            Assert.Contains("Local help topics are not included in this recreation.", texts);
            Assert.Contains("The original program opens its compiled help file here.\nRefer to the project documentation for usage help.", texts);
            Assert.Equal(["OK"], Buttons(doc));
        }

        /// <summary>
        ///     参考件实测：
        ///     Print Preview 只在 ModSim32 的 File 菜单里（有文档时），ModScan32 的 File 菜单没有它。
        /// </summary>
        [Fact]
        public void ModScan_FileMenu_HasNoPrintPreview_AndModSim_FileMenu_HasPrintPreviewWired()
        {
            XDocument scan = ModScanView("ModScanWindow.axaml");
            Assert.DoesNotContain(MenuConstants.FilePrintPreview, ChildHeaders(TopMenu(scan, "File")));

            XDocument sim = ModSimView("ModSimWindow.axaml");
            XElement preview = MenuItems(TopMenu(sim, "File"))
                .Single(m => Header(m) == MenuConstants.FilePrintPreview);
            Assert.False(string.IsNullOrEmpty(preview.Attribute("Click")?.Value),
                "ModSim File ▸ Print Preview has no Click handler");
            Assert.Equal("{Binding HasDocuments}", preview.Attribute("IsEnabled")?.Value);
        }

        [Theory]
        [InlineData("ModScanSharp", "ModScan...MODBUS DATA SCANNER", "ModScan - (Version 8.A00-10)")]
        [InlineData("ModSimSharp", "About Modsim32...", "ModSim - (Version 8.A00)")]
        public void AboutWindow_LoadsEverySection44Line_ThroughConstants(string app, string expectedTitle, string expectedVersion)
        {
            XDocument doc = LoadView(app, "AboutWindow.axaml");
            Assert.Equal(expectedTitle, ResolveStatic(doc.Root!.Attribute("Title")!.Value, "About Title"));
            string[] texts = StaticTexts(doc);
            Assert.Contains(expectedVersion, texts);
            Assert.Contains("Copyright © 2014", texts);
            Assert.Contains("(OLE/JET Disabled, MMI Disabled)", texts);
            Assert.Contains("Registered To:", texts);
            Assert.Contains("OPTO22", texts);
            Assert.Contains("APT", texts);
            Assert.Contains("Web: http://www.win-tech.com", texts);
            Assert.Contains("Email: support@win-tech.com", texts);
            Assert.Contains("P.O.Box 907, Lewisburg, WV 24901", texts);
            Assert.Contains("(304) 645-5966", texts);
            Assert.Equal(["OK"], Buttons(doc));
            // 逐字：不再带复刻侧自加的说明行。
            Assert.DoesNotContain("Recreated with Avalonia", doc.ToString());
        }

        [Fact]
        public void ModSim_ConnectionStatusCountersWindow_HasReferenceLabelsAndButtons()
        {
            XDocument doc = ModSimView("ConnectionStatusCountersWindow.axaml");
            Assert.Equal("Connection Status Counters",
                ResolveStatic(doc.Root!.Attribute("Title")!.Value, "ConnectionStatusCounters Title"));
            string[] texts = StaticTexts(doc);
            Assert.Contains("Valid Messages", texts);
            Assert.Contains("Invalid CRCs", texts);
            Assert.Equal(["Reset", "Cancel"], Buttons(doc));

            XElement rows = doc.Descendants(Av + "ItemsControl")
                .Single(ic => ic.Attribute("ItemsSource")?.Value == "{Binding Channels}");
            string template = rows.ToString();
            Assert.Contains("{Binding Label}", template);
            Assert.Contains("{Binding ValidMessages}", template);
            Assert.Contains("{Binding InvalidCrcs}", template);
        }

        [Fact]
        public void ModScan_DbaseCapture_And_CustomForm_Items_AreExplicitlyDisabled()
        {
            XDocument doc = ModScanView("ModScanWindow.axaml");

            XElement customForm = MenuItems(TopMenu(doc, "File"))
                .Single(m => Header(m) == "Custom Form");
            Assert.Equal("False", customForm.Attribute("IsEnabled")?.Value);
            foreach (XElement child in MenuItems(customForm))
            {
                Assert.Equal("False", child.Attribute("IsEnabled")?.Value);
                Assert.Null(child.Attribute("Click")?.Value);
            }

            XElement dbase = MenuItems(TopMenu(doc, "Setup"))
                .Single(m => Header(m) == "Dbase Capture");
            Assert.Equal("False", dbase.Attribute("IsEnabled")?.Value);
            Assert.Null(dbase.Attribute("Click")?.Value);
        }

        [Fact]
        public void ModSim_SaveRestoreTestConfig_WiredWithClickAndHasDocumentsGate()
        {
            XDocument doc = ModSimView("ModSimWindow.axaml");
            XElement file = TopMenu(doc, "File");

            XElement save = MenuItems(file).Single(m => Header(m) == "Save Test Config");
            Assert.False(string.IsNullOrEmpty(save.Attribute("Click")?.Value), "Save Test Config has no Click handler");
            Assert.Equal("{Binding HasDocuments}", save.Attribute("IsEnabled")?.Value);

            XElement restore = MenuItems(file).Single(m => Header(m) == "Restore Test Config");
            Assert.False(string.IsNullOrEmpty(restore.Attribute("Click")?.Value), "Restore Test Config has no Click handler");
            Assert.Equal("{Binding HasDocuments}", restore.Attribute("IsEnabled")?.Value);
        }
    }
}
