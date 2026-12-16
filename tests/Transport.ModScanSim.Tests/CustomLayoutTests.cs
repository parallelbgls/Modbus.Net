using Avalonia;
using ModCommon.Models;
using ModCommon.Services;
using ModScanSharp.ViewModels;
using Transport;
using Transport.Modbus.Codec;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     A15：自定义布局（Custom MDI layout）。参考件的子窗是可拖动/缩放的 MDI 窗口，
    ///     每条文档的 “associated screen coordinates” 随 Save Config 落盘、Restore Now 时还原。
    ///     本组测试全部 headless —— 拖拽/恢复都走 shell 的 ViewModel 面，文件 picker 用注入委托，
    ///     文档传输用桩，不碰真实串口/套接字。
    /// </summary>
    public class CustomLayoutTests
    {
        [Fact]
        public void CustomLayout_RecalculateLayouts_KeepsTheDocumentRectangles()
        {
            CustomLayoutHarness harness = new();
            ModScanShellViewModel shell = harness.CreateShell();
            shell.HostWidth = 1000;
            shell.HostHeight = 500;
            shell.NewDocumentCore();

            shell.ApplyCustomBounds(shell.Documents[0], new Rect(120, 80, 640, 400));

            Assert.Equal(DocumentLayout.Custom, shell.Layout);

            // 之前这里按 Layout + 序号重算，会把拖动结果冲掉。
            shell.RecalculateLayouts();
            Assert.Equal(120, shell.Documents[0].WindowLeft, 3);
            Assert.Equal(80, shell.Documents[0].WindowTop, 3);
            Assert.Equal(640, shell.Documents[0].WindowWidth, 3);
            Assert.Equal(400, shell.Documents[0].WindowHeight, 3);

            // 宿主改尺寸也不得挪动自定义矩形（只有 Cascade/Tile 才跟着宿主走）。
            shell.HostWidth = 1400;
            shell.HostHeight = 800;
            Assert.Equal(120, shell.Documents[0].WindowLeft, 3);
            Assert.Equal(400, shell.Documents[0].WindowHeight, 3);

            // 没被拖过的第二个窗口保持切入自定义布局那一刻的级联位。
            Assert.Equal(DocumentLayoutGeometry.CascadeStepX, shell.Documents[1].WindowLeft, 3);
            Assert.Equal(DocumentLayoutGeometry.CascadeStepY, shell.Documents[1].WindowTop, 3);
        }

        [Fact]
        public void CustomLayout_KeepsTheActiveFlagUpToDate()
        {
            CustomLayoutHarness harness = new();
            ModScanShellViewModel shell = harness.CreateShell();
            shell.ApplyCustomBounds(shell.Documents[0], new Rect(10, 20, 300, 200));

            shell.ActiveDocument = shell.Documents[0];

            Assert.True(shell.Documents[0].IsActiveDocument);

            shell.NewDocumentCore();
            Assert.False(shell.Documents[0].IsActiveDocument);
            Assert.True(shell.Documents[1].IsActiveDocument);

            // 切回自定义外的新文档不应挤动已定位的窗口。
            Assert.Equal(10, shell.Documents[0].WindowLeft, 3);
        }

        [Fact]
        public void Drag_MovesTheChildWindow_AndEntersTheCustomLayout()
        {
            CustomLayoutHarness harness = new();
            ModScanShellViewModel shell = harness.CreateShell();
            shell.HostWidth = 1000;
            shell.HostHeight = 500;

            ModScanViewModel document = shell.Documents[0];
            DocumentDragSession session = shell.BeginDocumentDrag(document);
            Rect start = session.StartBounds;

            session.Track(40, 30);

            Assert.Equal(DocumentLayout.Custom, shell.Layout);
            Assert.Equal(start.X + 40, document.WindowLeft, 3);
            Assert.Equal(start.Y + 30, document.WindowTop, 3);
            Assert.Equal(start.Width, document.WindowWidth, 3);
            Assert.Equal(start.Height, document.WindowHeight, 3);
        }

        [Fact]
        public void DragTracksFromThePressRectangle_NotFromThePreviousStep()
        {
            CustomLayoutHarness harness = new();
            ModScanShellViewModel shell = harness.CreateShell();
            ModScanViewModel document = shell.Documents[0];
            DocumentDragSession session = shell.BeginDocumentDrag(document);
            Rect start = session.StartBounds;

            // 指针连续位移：每一步都相对按下那一刻的矩形计算，不是累加。
            session.Track(10, 0);
            session.Track(50, 25);
            session.Track(50, 25);

            Assert.Equal(start.X + 50, document.WindowLeft, 3);
            Assert.Equal(start.Y + 25, document.WindowTop, 3);
        }

        [Fact]
        public void Resize_ChangesOnlyTheSize()
        {
            CustomLayoutHarness harness = new();
            ModScanShellViewModel shell = harness.CreateShell();
            ModScanViewModel document = shell.Documents[0];
            DocumentDragSession session = shell.BeginDocumentDrag(document, resize: true);
            Rect start = session.StartBounds;

            session.Track(60, 40);

            Assert.Equal(DocumentLayout.Custom, shell.Layout);
            Assert.Equal(start.X, document.WindowLeft, 3);
            Assert.Equal(start.Y, document.WindowTop, 3);
            Assert.Equal(start.Width + 60, document.WindowWidth, 3);
            Assert.Equal(start.Height + 40, document.WindowHeight, 3);
        }

        [Fact]
        public void Resize_ClampsToTheMinimumWindowSize()
        {
            CustomLayoutHarness harness = new();
            ModScanShellViewModel shell = harness.CreateShell();
            ModScanViewModel document = shell.Documents[0];

            shell.BeginDocumentDrag(document, resize: true).Track(-5000, -5000);

            Assert.Equal(DocumentLayoutGeometry.MinWindowWidth, document.WindowWidth, 3);
            Assert.Equal(DocumentLayoutGeometry.MinWindowHeight, document.WindowHeight, 3);
        }

        [Fact]
        public void Drag_KeepsTheTitleBarInsideTheHost()
        {
            CustomLayoutHarness harness = new();
            ModScanShellViewModel shell = harness.CreateShell();
            shell.HostWidth = 1000;
            shell.HostHeight = 500;
            ModScanViewModel document = shell.Documents[0];

            shell.BeginDocumentDrag(document).Track(-100000, -100000);
            Assert.Equal(0, document.WindowLeft, 3);
            Assert.Equal(0, document.WindowTop, 3);

            shell.BeginDocumentDrag(document).Track(100000, 100000);
            Assert.True(document.WindowLeft <= shell.HostWidth - DocumentLayoutGeometry.MinVisibleWidth + 0.5);
            Assert.True(document.WindowTop <= shell.HostHeight - DocumentLayoutGeometry.TitleBarHeight + 0.5);
        }

        [Fact]
        public void Cascade_AfterCustom_RecomputesEveryRectangle()
        {
            CustomLayoutHarness harness = new();
            ModScanShellViewModel shell = harness.CreateShell();
            shell.HostWidth = 1000;
            shell.HostHeight = 500;
            shell.ApplyCustomBounds(shell.Documents[0], new Rect(400, 300, 300, 200));

            shell.CascadeCommand.Execute(null);

            Assert.Equal(DocumentLayout.Cascade, shell.Layout);
            Assert.Equal(0, shell.Documents[0].WindowLeft, 3);
            Assert.Equal(0, shell.Documents[0].WindowTop, 3);
            // One open document → no cascade offset at all, the child fills the host.
            Assert.Equal(1000, shell.Documents[0].WindowWidth, 3);

            // 再拖一次仍能进入自定义布局（Cascade → Custom 来回可逆）。
            shell.BeginDocumentDrag(shell.Documents[0]).Track(15, 15);
            Assert.Equal(DocumentLayout.Custom, shell.Layout);
            Assert.Equal(15, shell.Documents[0].WindowLeft, 3);
        }

        [Fact]
        public void NewDocument_InCustomLayout_LandsOnTheCascadeSpot_WithoutMovingTheOthers()
        {
            CustomLayoutHarness harness = new();
            ModScanShellViewModel shell = harness.CreateShell();
            shell.HostWidth = 1000;
            shell.HostHeight = 500;
            shell.ApplyCustomBounds(shell.Documents[0], new Rect(120, 80, 640, 400));

            ModScanViewModel added = shell.NewDocumentCore();

            Assert.Equal(DocumentLayout.Custom, shell.Layout);
            Assert.Equal(120, shell.Documents[0].WindowLeft, 3);
            Assert.Equal(DocumentLayoutGeometry.CascadeStepX, added.WindowLeft, 3);
            Assert.Equal(DocumentLayoutGeometry.CascadeStepY, added.WindowTop, 3);
        }

        [Fact]
        public async Task SaveConfig_StoresTheDraggedRectangle_AndRestoreReappliesIt()
        {
            CustomLayoutHarness harness = new();
            ModScanShellViewModel writer = harness.CreateShell();
            writer.NewDocumentCore();
            writer.HostWidth = 1000;
            writer.HostHeight = 500;

            // 把第二条文档拖到别的角落，模拟用户手工摆放。
            writer.BeginDocumentDrag(writer.Documents[1]).Track(210, 140);

            string docA = harness.PathOf("a.modscan");
            string docB = harness.PathOf("b.modscan");
            string configPath = harness.PathOf("auto.modscanauto");
            Queue<string> answers = new([docA, docB]);
            writer.AutoStartDocumentSaveFilePicker = _ => Task.FromResult<string?>(answers.Dequeue());
            writer.AutoStartConfigSaveFilePicker = _ => Task.FromResult<string?>(configPath);

            await writer.SaveAutoStartConfigCommand.ExecuteAsync(null);

            AutoStartConfig config = AutoStartConfigFile.Load(configPath);
            Assert.Equal(2, config.Documents.Count);
            Assert.Equal(writer.Documents[1].WindowLeft, config.Documents[1].Left, 3);
            Assert.Equal(writer.Documents[1].WindowTop, config.Documents[1].Top, 3);
            Assert.Equal(writer.Documents[1].WindowWidth, config.Documents[1].Width, 3);

            // 重启后的另一个 shell 恢复：坐标必须落在保存值上，而不是按序号重算的级联位。
            ModScanShellViewModel reader = harness.CreateShell();
            reader.HostWidth = 1000;
            reader.HostHeight = 500;
            reader.Settings.AutoStartConfigFile = configPath;
            reader.AutoStartOpenFilePicker = () => Task.FromResult<string?>(configPath);

            await reader.RestoreNowCommand.ExecuteAsync(null);

            Assert.Equal(2, reader.Documents.Count);
            Assert.Equal(DocumentLayout.Custom, reader.Layout);
            for (int i = 0; i < config.Documents.Count; i++)
            {
                Assert.Equal(config.Documents[i].Left, reader.Documents[i].WindowLeft, 3);
                Assert.Equal(config.Documents[i].Top, reader.Documents[i].WindowTop, 3);
                Assert.Equal(config.Documents[i].Width, reader.Documents[i].WindowWidth, 3);
                Assert.Equal(config.Documents[i].Height, reader.Documents[i].WindowHeight, 3);
            }
        }

        [Fact]
        public async Task RestoreNow_AppliesTheSavedCoordinatesVerbatim_EvenOutsideTheCurrentHost()
        {
            CustomLayoutHarness harness = new();
            string docA = harness.PathOf("a.modscan");
            string docB = harness.PathOf("b.modscan");
            DocumentFile.Save(docA, new ScanDocumentState { Name = "ModSca1" });
            DocumentFile.Save(docB, new ScanDocumentState { Name = "ModSca2" });

            string configPath = harness.PathOf("auto.modscanauto");
            AutoStartConfigFile.Save(configPath, new AutoStartConfig
            {
                Documents =
                [
                    // 第一条故意落在“默认宿主 1200x600 之外”：参考件按保存值还原，不夹回宿主。
                    new AutoStartDocumentEntry { File = docA, Left = 1333, Top = 644, Width = 810, Height = 390 },
                    new AutoStartDocumentEntry { File = docB, Left = 55, Top = 61, Width = 640, Height = 320 },
                ],
            });

            // 恢复时宿主还没布局完（默认 1200x600）：参考件按保存值还原，不做“夹回宿主”的修正。
            ModScanShellViewModel shell = harness.CreateShell();
            shell.Settings.AutoStartConfigFile = configPath;
            shell.AutoStartOpenFilePicker = () => Task.FromResult<string?>(configPath);

            await shell.RestoreNowCommand.ExecuteAsync(null);

            Assert.Equal(2, shell.Documents.Count);
            Assert.Equal(1333, shell.Documents[0].WindowLeft, 3);
            Assert.Equal(644, shell.Documents[0].WindowTop, 3);
            Assert.Equal(810, shell.Documents[0].WindowWidth, 3);
            Assert.Equal(390, shell.Documents[0].WindowHeight, 3);
            Assert.Equal(55, shell.Documents[1].WindowLeft, 3);
            Assert.Equal(61, shell.Documents[1].WindowTop, 3);
            Assert.Equal(640, shell.Documents[1].WindowWidth, 3);
            Assert.Equal(320, shell.Documents[1].WindowHeight, 3);

            // 恢复出来的布局在窗口尺寸变化后仍然稳定。
            shell.HostWidth = 1600;
            shell.HostHeight = 900;
            Assert.Equal(1333, shell.Documents[0].WindowLeft, 3);

            // 但 Window ▸ Cascade 依旧是“重排”，会覆盖自定义矩形。
            shell.CascadeCommand.Execute(null);
            Assert.Equal(0, shell.Documents[0].WindowLeft, 3);
        }

        [Fact]
        public async Task RestoreNow_FallsBackToTheDefaultSize_WhenTheFileCarriesNoSize()
        {
            CustomLayoutHarness harness = new();
            string docA = harness.PathOf("a.modscan");
            DocumentFile.Save(docA, new ScanDocumentState { Name = "ModSca1" });

            string configPath = harness.PathOf("auto.modscanauto");
            AutoStartConfigFile.Save(configPath, new AutoStartConfig
            {
                Documents = [new AutoStartDocumentEntry { File = docA, Left = 40, Top = 30, Width = 0, Height = 0 }],
            });

            ModScanShellViewModel shell = harness.CreateShell();
            shell.Settings.AutoStartConfigFile = configPath;
            shell.AutoStartOpenFilePicker = () => Task.FromResult<string?>(configPath);

            await shell.RestoreNowCommand.ExecuteAsync(null);

            Assert.Single(shell.Documents);
            Assert.Equal(shell.DocumentWidth, shell.Documents[0].WindowWidth, 3);
            Assert.Equal(shell.DocumentHeight, shell.Documents[0].WindowHeight, 3);
            Assert.Equal(40, shell.Documents[0].WindowLeft, 3);
        }

        [Fact]
        public async Task TryAutoStart_RestoresTheSavedCoordinates()
        {
            CustomLayoutHarness harness = new();
            string docA = harness.PathOf("a.modscan");
            DocumentFile.Save(docA, new ScanDocumentState { Name = "ModSca1" });

            string configPath = harness.PathOf("auto.modscanauto");
            AutoStartConfigFile.Save(configPath, new AutoStartConfig
            {
                Documents = [new AutoStartDocumentEntry { File = docA, Left = 300, Top = 90, Width = 700, Height = 460 }],
            });

            ModScanShellViewModel shell = harness.CreateShell();
            shell.Settings.AutoStartConfigFile = configPath;
            AutoStartConfigFile.Save(configPath, AutoStartConfigFile.Load(configPath));
            await shell.EnableAutoStartCommand.ExecuteAsync(null);

            Assert.True(await shell.TryAutoStartAsync());

            Assert.Single(shell.Documents);
            Assert.Equal(DocumentLayout.Custom, shell.Layout);
            Assert.Equal(300, shell.Documents[0].WindowLeft, 3);
            Assert.Equal(90, shell.Documents[0].WindowTop, 3);
        }
    }

    /// <summary>
    ///     A15 的测试夹具：临时目录 + 桩传输（文档能连上，串口/套接字一律不碰）。
    /// </summary>
    internal sealed class CustomLayoutHarness
    {
        private readonly string _root = Path.Combine(
            Path.GetTempPath(), "modscan-a15-" + Guid.NewGuid().ToString("N"));

        public CustomLayoutHarness()
        {
            Directory.CreateDirectory(_root);
        }

        public string SettingsPath => Path.Combine(_root, "settings.json");

        public string PathOf(string name) => Path.Combine(_root, name);

        public ModScanShellViewModel CreateShell()
        {
            ModScanShellViewModel shell = new(
                recentFilePath: Path.Combine(_root, "recent.json"),
                settingsPath: SettingsPath);

            shell.DocumentTransportFactory = _ => (new CustomLayoutStubTransport(), new ModbusTcpMSpecCodec());
            return shell;
        }
    }

    /// <summary>只支持 connect/disconnect 的桩传输（同 AutoStartFlowTests 的口径）。</summary>
    internal sealed class CustomLayoutStubTransport : ITransport
    {
        public string ConnectionToken => "stub";

        public bool IsConnected { get; private set; }

        public int ReceiveCapacity => 256;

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

        public Task SendAsync(byte[] data, CancellationToken ct = default) => Task.CompletedTask;

        public ValueTask<int> ReceiveAsync(Memory<byte> buffer, CancellationToken ct = default) => new(0);

        public ValueTask DisposeAsync()
        {
            IsConnected = false;
            return ValueTask.CompletedTask;
        }
    }
}
