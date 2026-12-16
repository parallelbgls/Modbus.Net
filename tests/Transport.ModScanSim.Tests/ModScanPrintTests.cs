using ModCommon.Services;
using ModScanSharp.ViewModels;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     File ▸ Print / Print Preview 的打印快照（P6a）。
    ///     打印不依赖真实打印机：渲染结果是一个文本快照，Print 与 Preview 走同一个渲染函数，
    ///     输出端经 <see cref="IPrintSink" /> 注入。
    /// </summary>
    public class ModScanPrintTests
    {
        [Fact]
        public void RenderPrintSnapshot_ContainsDefinitionRow_Counters_AndEveryDataCell()
        {
            ModScanViewModel document = new()
            {
                DocumentName = "ModSca2",
                DeviceIdText = "7",
                AddressText = "0100",
                LengthText = "12",
                PollCount = 15,
                ValidResponses = 9,
                TxCount = 22,
                RxCount = 23,
            };
            document.Points[0].Text = "40100: <01234>";

            string snapshot = document.RenderPrintSnapshot();

            Assert.Contains("ModScan32 - ModSca2", snapshot);
            Assert.Contains("Device Id: 7", snapshot);
            Assert.Contains("Address: 0100", snapshot);
            Assert.Contains("Length: 12", snapshot);
            Assert.Contains("03: HOLDING REGISTER", snapshot);
            Assert.Contains("Number of Polls: 15", snapshot);
            Assert.Contains("Valid Slave Responses: 9", snapshot);
            Assert.Contains("Tx: 22", snapshot);
            Assert.Contains("Rx: 23", snapshot);
            Assert.All(document.Points, point => Assert.Contains(point.Text, snapshot));
        }

        [Fact]
        public void Print_AndPrintPreview_UseTheSameRenderFunction_ThroughInjectedSinks()
        {
            ModScanViewModel document = new() { LengthText = "20" };
            document.Points[3].Text = "40004: <00042>";
            MemoryPrintSink printSink = new();
            MemoryPrintSink previewSink = new();

            document.Print(printSink);
            document.PrintPreview(previewSink);

            Assert.Equal(1, printSink.WriteCount);
            Assert.Equal(1, previewSink.WriteCount);
            Assert.NotNull(printSink.Text);
            Assert.Equal(printSink.Text, previewSink.Text);
            Assert.Equal(document.RenderPrintSnapshot(), printSink.Text);
            Assert.Contains("40004: <00042>", previewSink.Text);
        }

        [Fact]
        public void TextSnapshotPrintSink_WritesTheSnapshotToAFile()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-print-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "print.txt");
                ModScanViewModel document = new() { LengthText = "5" };
                TextSnapshotPrintSink sink = new TextSnapshotPrintSink(path);

                document.Print(sink);

                Assert.True(File.Exists(path));
                Assert.Equal(document.RenderPrintSnapshot(), File.ReadAllText(path));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }

        [Fact]
        public async Task Shell_PrintActiveDocument_UsesInjectedSink_AndConfiguredOutputPath()
        {
            string dir = Path.Combine(Path.GetTempPath(), "modscan-print-shell-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string settingsPath = Path.Combine(dir, "settings.json");
                string recentPath = Path.Combine(dir, "recent.json");
                ModScanShellViewModel shell = new(recentPath, settingsPath);

                MemoryPrintSink sink = new();
                shell.PrintSink = sink;
                await shell.PrintActiveDocumentAsync();
                Assert.Equal(shell.ActiveDocument!.RenderPrintSnapshot(), sink.Text);

                string outputPath = Path.Combine(dir, "out.txt");
                shell.PrintSink = null;
                shell.PrintOutputPath = outputPath;
                await shell.PrintActiveDocumentAsync();
                Assert.Equal(shell.ActiveDocument!.RenderPrintSnapshot(), File.ReadAllText(outputPath));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
