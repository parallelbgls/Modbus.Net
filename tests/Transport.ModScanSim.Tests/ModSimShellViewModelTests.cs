using System.Linq;
using ModCommon.Models;
using ModCommon.Services;
using ModSimSharp.ViewModels;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     ModSim 多文档（P3/P4）：服务端是**每个窗口一个**，应答范围 = 所有已打开文档区间的并集
    ///     （docs/modscansim-parity.md §7 实测：两个文档都可读，中间空洞回 02）。
    ///     文档只拥有配置行与可视区，引擎与计数器归 shell。
    /// </summary>
    public class ModSimShellViewModelTests
    {
        [Fact]
        public void Starts_WithOneDocumentOnTheSharedEngine()
        {
            ModSimShellViewModel shell = new();

            Assert.Single(shell.Documents);
            Assert.Equal("ModSim1", shell.Documents[0].DocumentName);
            Assert.Same(shell.Documents[0], shell.ActiveDocument);
            // The document does NOT own the engine — the shell does.
            Assert.False(shell.Documents[0].OwnsEngine);
            Assert.Same(shell.Engine, shell.Documents[0].Engine);
            Assert.Single(shell.Engine.RangePolicy.Ranges);
        }

        [Fact]
        public void SecondDocument_IsServedFromTheSameServer_AsTheUnion()
        {
            ModSimShellViewModel shell = new();
            shell.Documents[0].AddressText = "0600";
            shell.Documents[0].LengthText = "5";

            ModSimViewModel second = shell.NewDocumentCore();
            second.AddressText = "1000";
            second.LengthText = "5";

            // One engine, one policy, two ranges.
            Assert.Same(shell.Documents[0].Engine, second.Engine);
            Assert.Equal(2, shell.Engine.RangePolicy.Ranges.Count);
            Assert.True(shell.Engine.RangePolicy.IsServed(0x03, 599, 5));    // 文档 1
            Assert.True(shell.Engine.RangePolicy.IsServed(0x03, 999, 5));    // 文档 2
            Assert.False(shell.Engine.RangePolicy.IsServed(0x03, 700, 1));   // 两文档之间的空洞
        }

        [Fact]
        public void ClosingADocument_DropsItsRangeButKeepsTheOther()
        {
            ModSimShellViewModel shell = new();
            shell.Documents[0].AddressText = "0600";
            shell.Documents[0].LengthText = "5";
            ModSimViewModel second = shell.NewDocumentCore();
            second.AddressText = "1000";
            second.LengthText = "5";

            shell.CloseDocument(second);

            Assert.Single(shell.Engine.RangePolicy.Ranges);
            Assert.True(shell.Engine.RangePolicy.IsServed(0x03, 599, 5));
            Assert.False(shell.Engine.RangePolicy.IsServed(0x03, 999, 5));
        }

        [Fact]
        public void DefinitionChange_RepublishesTheUnionImmediately()
        {
            ModSimShellViewModel shell = new();
            shell.Documents[0].AddressText = "0600";
            shell.Documents[0].LengthText = "5";

            Assert.True(shell.Engine.RangePolicy.IsServed(0x03, 599, 5));

            shell.Documents[0].AddressText = "0001";

            Assert.False(shell.Engine.RangePolicy.IsServed(0x03, 599, 5));
            // Length stayed 5, so the moved window is wire 0..4.
            Assert.True(shell.Engine.RangePolicy.IsServed(0x03, 0, 5));
            Assert.False(shell.Engine.RangePolicy.IsServed(0x03, 0, 6));
        }

        [Fact]
        public void DocumentPointTypeDecidesWhichFunctionCodesItServes()
        {
            ModSimShellViewModel shell = new();
            shell.Documents[0].SelectedPointTypeIndex = 0;   // 01: COIL STATUS
            shell.Documents[0].AddressText = "0001";
            shell.Documents[0].LengthText = "100";

            Assert.True(shell.Engine.RangePolicy.IsServed(0x01, 0, 100));
            Assert.False(shell.Engine.RangePolicy.IsServed(0x03, 0, 100));
        }

        [Fact]
        public void StandaloneDocument_StillPublishesItsOwnRange()
        {
            // Unit-test / single-window usage must keep working without a shell.
            ModSimViewModel document = new();

            Assert.True(document.OwnsEngine);
            Assert.True(document.Engine.RangePolicy.IsServed(0x03, 0, 100));
        }

        [Fact]
        public void Layout_IsSharedWithTheScanShell()
        {
            ModSimShellViewModel shell = new();
            shell.HostWidth = 1000;
            shell.HostHeight = 500;
            shell.NewDocumentCore();

            Assert.Equal(0, shell.Documents[0].WindowLeft);
            Assert.Equal(1000 - DocumentLayoutGeometry.CascadeStepX, shell.Documents[0].WindowWidth, 3);
            Assert.Equal(DocumentLayoutGeometry.CascadeStepX, shell.Documents[1].WindowLeft, 3);
            Assert.True(shell.Documents[1].IsActiveDocument);
        }
    }
}
