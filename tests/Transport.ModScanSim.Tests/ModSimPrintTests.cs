using ModCommon.Services;
using ModSimSharp.ViewModels;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     ModSim32 的 File ▸ Print（parity A20：ModSim32 的 File 菜单含
    ///     Print 57607 / Print Preview 57609 / Print Setup 57606）。打印产物是文本快照，
    ///     输出端经 <see cref="IPrintSink" /> 注入，否则问文件选择器。Print Setup 在参考件
    ///     是 OS 通用「打印设置」对话框（无输出路径字段），复刻不另造自定义窗口（A19 差异记账）。
    /// </summary>
    public class ModSimPrintTests
    {
        [Fact]
        public async Task PrintActiveDocument_WritesSnapshotThroughTheInjectedSink()
        {
            ModSimShellViewModel shell = new();
            ModSimViewModel? document = shell.ActiveDocument;
            Assert.NotNull(document);
            MemoryPrintSink sink = new();
            shell.PrintSink = sink;

            await shell.PrintActiveDocumentAsync();

            Assert.Equal(1, sink.WriteCount);
            Assert.Equal(document!.RenderPrintPreviewText(), sink.Text);
        }

        [Fact]
        public async Task PrintActiveDocument_WithNothingConfigured_AsksTheFilePicker()
        {
            ModSimShellViewModel shell = new();
            string? suggested = null;
            shell.PrintFilePicker = name =>
            {
                suggested = name;
                return Task.FromResult<string?>(null);
            };

            await shell.PrintActiveDocumentAsync();

            Assert.NotNull(suggested);
            Assert.Contains("ModSim32", suggested);
        }
    }
}
