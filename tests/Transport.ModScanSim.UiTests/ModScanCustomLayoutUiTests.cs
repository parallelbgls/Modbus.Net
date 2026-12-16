using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using ModCommon.Models;
using ModCommon.Services;
using ModScanSharp.ViewModels;
using ModScanSharp.Views;
using Transport;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     A15 的窗口层锁：MDI 子窗的坐标真的能“拖动 → 记住 → 恢复”。
    ///
    ///     参考件（ModScan32）的子窗是标准 MDI 子窗口：拖动标题栏移动、右下角缩放，
    ///     Connection ▸ Auto-Start ▸ Save Config 把每条文档的 “associated screen coordinates”
    ///     写进配置，Restore Now / 开机 Auto-Start 时按保存值还原。
    ///
    ///     这里锁三件事：
    ///     <list type="number">
    ///         <item>真指针拖动标题栏 → ViewModel 的 Window* 变了、布局进入 Custom；</item>
    ///         <item>随后 Window ▸ Cascade 仍会重排（自定义不是“锁死”）；</item>
    ///         <item>Restore Now 用注入的 picker 恢复 → 子窗（含 Canvas 上的真实位置）落在保存坐标上。</item>
    ///     </list>
    /// </summary>
    public class ModScanCustomLayoutUiTests
    {
        /// <summary>
        ///     真指针手势：按下标题栏、移动 (+60,+40)、松开。ViewModel 矩形必须跟着走，
        ///     Layout 进入 Custom（否则下一次 RecalculateLayouts 就会把位置冲掉）。
        /// </summary>
        [AvaloniaFact]
        public void DraggingTheTitleBar_MovesTheChildWindow_AndEntersTheCustomLayout()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            try
            {
                ModScanShellViewModel shell = window.Shell;
                ModScanViewModel document = shell.Documents[0];
                double startLeft = document.WindowLeft;
                double startTop = document.WindowTop;

                Border titleBar = TitleBarOf(window, document);
                Point at = SmokeUi.CentreOf(window, titleBar);

                window.MouseDown(at, MouseButton.Left);
                SmokeUi.Pump(4);
                window.MouseMove(at + new Point(60, 40));
                SmokeUi.Pump(4);
                window.MouseUp(at + new Point(60, 40), MouseButton.Left);
                SmokeUi.Pump(6);

                Assert.Equal(DocumentLayout.Custom, shell.Layout);
                Assert.Equal(startLeft + 60, document.WindowLeft, 1);
                Assert.Equal(startTop + 40, document.WindowTop, 1);

                // 拖动后画布也真的挪了（Canvas.Left/Top 走的是同一条绑定）。
                Assert.Equal(startLeft + 60, Canvas.GetLeft(MdiChildOf(window, 0)), 1);
                Assert.Equal(startTop + 40, Canvas.GetTop(MdiChildOf(window, 0)), 1);

                // 自定义不是锁死：Window ▸ Cascade 依旧重排。
                shell.CascadeCommand.Execute(null);
                SmokeUi.Pump(6);

                Assert.Equal(DocumentLayout.Cascade, shell.Layout);
                Assert.Equal(0, document.WindowLeft, 1);
                Assert.Equal(0, document.WindowTop, 1);
            }
            finally
            {
                UiWindow.CloseModScan(window);
            }
        }

        /// <summary>
        ///     Restore Now（注入 picker，不弹真文件对话框）把每条文档摆回保存的坐标，
        ///     而且是用 Custom 布局摆的——恢复之后宿主尺寸变化也不会再把它们挪走。
        /// </summary>
        [AvaloniaFact]
        public void RestoreNow_PutsEveryChildWindowBackOnItsSavedCoordinates()
        {
            ModScanWindow window = UiWindow.Show(ScopedWindows.NewModScanWindow());
            string dir = Path.Combine(Path.GetTempPath(), "modscan-a15-ui-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);

            try
            {
                ModScanShellViewModel shell = window.Shell;

                string docA = Path.Combine(dir, "a.modscan");
                string docB = Path.Combine(dir, "b.modscan");
                DocumentFile.Save(docA, new ScanDocumentState { Name = "ModSca1" });
                DocumentFile.Save(docB, new ScanDocumentState { Name = "ModSca2" });

                string configPath = Path.Combine(dir, "auto.modscanauto");
                AutoStartConfigFile.Save(configPath, new AutoStartConfig
                {
                    Documents =
                    [
                        new AutoStartDocumentEntry { File = docA, Left = 96, Top = 72, Width = 640, Height = 360 },
                        new AutoStartDocumentEntry { File = docB, Left = 380, Top = 260, Width = 520, Height = 300 },
                    ],
                });

                // 恢复会逐条连接文档；桩传输避免了真实套接字，也不需要串口。
                shell.DocumentTransportFactory = _ => (new UiStubTransport(), new Transport.Modbus.Codec.ModbusTcpMSpecCodec());
                shell.Settings.AutoStartConfigFile = configPath;
                shell.AutoStartOpenFilePicker = () => Task.FromResult<string?>(configPath);

                Task restore = shell.RestoreNowCommand.ExecuteAsync(null);
                Assert.True(SmokeUi.PumpUntil(() => restore.IsCompleted), "Restore Now did not finish");
                SmokeUi.Pump(10);

                Assert.Equal(2, shell.Documents.Count);
                Assert.Equal(DocumentLayout.Custom, shell.Layout);

                Assert.Equal(96, shell.Documents[0].WindowLeft, 1);
                Assert.Equal(72, shell.Documents[0].WindowTop, 1);
                Assert.Equal(640, shell.Documents[0].WindowWidth, 1);
                Assert.Equal(360, shell.Documents[0].WindowHeight, 1);

                Assert.Equal(380, shell.Documents[1].WindowLeft, 1);
                Assert.Equal(260, shell.Documents[1].WindowTop, 1);
                Assert.Equal(520, shell.Documents[1].WindowWidth, 1);
                Assert.Equal(300, shell.Documents[1].WindowHeight, 1);

                // 画布上的真实位置：这是 A15 之前缺的那一步（恢复完还是级联位）。
                Assert.Equal(96, Canvas.GetLeft(MdiChildOf(window, 0)), 1);
                Assert.Equal(72, Canvas.GetTop(MdiChildOf(window, 0)), 1);
                Assert.Equal(380, Canvas.GetLeft(MdiChildOf(window, 1)), 1);
                Assert.Equal(260, Canvas.GetTop(MdiChildOf(window, 1)), 1);

                // 恢复出来的布局在宿主改尺寸后依然稳定。
                shell.HostWidth = shell.HostWidth + 120;
                SmokeUi.Pump(4);
                Assert.Equal(96, shell.Documents[0].WindowLeft, 1);
                Assert.Equal(380, shell.Documents[1].WindowLeft, 1);
            }
            finally
            {
                UiWindow.CloseModScan(window);
                try
                {
                    Directory.Delete(dir, recursive: true);
                }
                catch (IOException)
                {
                    // 临时目录清理失败不影响断言。
                }
            }
        }

        /// <summary>子窗标题栏 Border（DataContext 就是那条文档）。</summary>
        private static Border TitleBarOf(Window window, ModScanViewModel document)
        {
            SmokeUi.Pump(6);
            return window.GetVisualDescendants().OfType<Border>()
                .First(b => b.Classes.Contains("titlebar") && ReferenceEquals(b.DataContext, document));
        }

        /// <summary>MDI 画布上第 <paramref name="index"/> 个子窗容器（Canvas 的直接子元素）。</summary>
        private static Control MdiChildOf(Window window, int index)
        {
            SmokeUi.Pump(4);
            ItemsControl mdi = window.GetVisualDescendants().OfType<ItemsControl>()
                .Single(ic => ic.Name == "MdiWindows");
            Canvas canvas = mdi.GetVisualDescendants().OfType<Canvas>().First();
            return canvas.Children[index];
        }

        /// <summary>只支持 connect/disconnect 的桩传输（同单元测试口径）。</summary>
        private sealed class UiStubTransport : ITransport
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
}
