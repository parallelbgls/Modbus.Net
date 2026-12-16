using System.IO;
using System.Linq;
using Avalonia;
using ModCommon.Models;
using ModCommon.Services;
using ModScanSharp.ViewModels;

namespace Transport.ModScanSim.Tests
{
    /// <summary>
    ///     P3 (real MDI): the shell owns the document collection, the active-document
    ///     pointer, the cross-document status-bar aggregate and the Recent File list.
    ///     These lock the ViewModel contract the shell window binds to; the child
    ///     document keeps its own engine and counters (one ModScanViewModel per window).
    /// </summary>
    public class ModScanShellViewModelTests
    {
        [Fact]
        public void Starts_WithOneActiveDocumentNamedModSca1()
        {
            ModScanShellViewModel shell = new();

            Assert.Single(shell.Documents);
            Assert.Equal("ModSca1", shell.Documents[0].DocumentName);
            Assert.Same(shell.Documents[0], shell.ActiveDocument);
        }

        [Fact]
        public void NewDocument_AppendsSequentiallyNamedDocument_AndActivatesIt()
        {
            ModScanShellViewModel shell = new();

            shell.NewDocumentCommand.Execute(null);
            shell.NewDocumentCommand.Execute(null);

            Assert.Equal(3, shell.Documents.Count);
            Assert.Equal(["ModSca1", "ModSca2", "ModSca3"], shell.Documents.Select(d => d.DocumentName));
            Assert.Same(shell.Documents[2], shell.ActiveDocument);
        }

        [Fact]
        public void CloseDocument_RemovesIt_AndActivatesTheNeighbour()
        {
            ModScanShellViewModel shell = new();
            shell.NewDocumentCommand.Execute(null);
            shell.NewDocumentCommand.Execute(null);

            ModScanViewModel second = shell.Documents[1];
            shell.ActiveDocument = second;

            bool closed = shell.CloseDocument(second);

            Assert.True(closed);
            Assert.Equal(2, shell.Documents.Count);
            Assert.DoesNotContain(second, shell.Documents);
            // The previous neighbour becomes active; the closed document is not retained.
            Assert.Same(shell.Documents[1], shell.ActiveDocument);
        }

        [Fact]
        public void CloseLastDocument_LeavesNoActiveDocument()
        {
            ModScanShellViewModel shell = new();
            bool closed = shell.CloseDocument(shell.Documents[0]);

            Assert.True(closed);
            Assert.Empty(shell.Documents);
            Assert.Null(shell.ActiveDocument);
        }

        [Fact]
        public void StatusBarCounters_SumAcrossDocuments()
        {
            ModScanShellViewModel shell = new();
            shell.NewDocumentCommand.Execute(null);

            // Counters are per document (each has its own engine).
            shell.Documents[0].PollCount = 10;
            shell.Documents[0].ValidResponses = 9;
            shell.Documents[1].PollCount = 5;
            shell.Documents[1].ValidResponses = 4;

            Assert.Equal(15, shell.PollCount);
            Assert.Equal(13, shell.ValidResponses);
        }

        [Fact]
        public void LayoutCommands_SwitchBetweenCascadeTileAndArrangeIcons()
        {
            ModScanShellViewModel shell = new();
            Assert.Equal(DocumentLayout.Cascade, shell.Layout);

            shell.TileCommand.Execute(null);
            Assert.Equal(DocumentLayout.Tile, shell.Layout);

            shell.ArrangeIconsCommand.Execute(null);
            Assert.Equal(DocumentLayout.ArrangeIcons, shell.Layout);

            shell.CascadeCommand.Execute(null);
            Assert.Equal(DocumentLayout.Cascade, shell.Layout);
        }

        [Fact]
        public void Cascade_OffsetsEachChildWindow()
        {
            ModScanShellViewModel shell = new();
            shell.NewDocumentCommand.Execute(null);
            shell.NewDocumentCommand.Execute(null);

            List<Rect> bounds = shell.Documents.Select(shell.BoundsOf).ToList();

            Assert.Equal(0, bounds[0].X);
            Assert.True(bounds[1].X > bounds[0].X);
            Assert.True(bounds[2].X > bounds[1].X);
        }

        [Fact]
        public void Documents_KeepIndependentEnginesAndCounters()
        {
            ModScanShellViewModel shell = new();
            shell.NewDocumentCommand.Execute(null);
            shell.NewDocumentCommand.Execute(null);

            // Each child document owns its own engine (its own polling task / socket).
            Assert.NotSame(shell.Documents[0].Engine, shell.Documents[1].Engine);
            Assert.NotSame(shell.Documents[2].Engine, shell.Documents[0].Engine);

            shell.Documents[1].PollCount = 7;
            shell.Documents[2].PollCount = 11;

            Assert.Equal(0, shell.Documents[0].PollCount);
            Assert.Equal(7, shell.Documents[1].PollCount);
            Assert.Equal(11, shell.Documents[2].PollCount);
            Assert.Equal(18, shell.PollCount);   // aggregate only
        }

        [Fact]
        public void RecalculateLayouts_PushesChildRectsAndActiveFlag()
        {
            ModScanShellViewModel shell = new();
            shell.HostWidth = 1000;
            shell.HostHeight = 500;
            shell.NewDocumentCommand.Execute(null);

            // Cascade: all children share one size (host minus the deepest offset) and step.
            Assert.Equal(1000 - DocumentLayoutGeometry.CascadeStepX, shell.Documents[0].WindowWidth, 3);
            Assert.Equal(500 - DocumentLayoutGeometry.CascadeStepY, shell.Documents[0].WindowHeight, 3);
            Assert.Equal(24, shell.Documents[1].WindowLeft, 3);
            Assert.Equal(18, shell.Documents[1].WindowTop, 3);

            // Only the active document carries the title-bar highlight.
            Assert.False(shell.Documents[0].IsActiveDocument);
            Assert.True(shell.Documents[1].IsActiveDocument);

            shell.ActiveDocument = shell.Documents[0];
            Assert.True(shell.Documents[0].IsActiveDocument);
            Assert.False(shell.Documents[1].IsActiveDocument);
        }

        [Fact]
        public void RecentFiles_DedupeCapAndPersist()
        {
            string recentPath = Path.Combine(Path.GetTempPath(), "modscan-recent-" + Path.GetRandomFileName() + ".json");
            ModScanShellViewModel shell = new(recentPath);
            try
            {

            for (int i = 1; i <= 12; i++)
                shell.AddRecentFile($@"C:\docs\scan{i}.modscan");

            Assert.Equal(RecentFileStore.MaxEntries, shell.RecentFiles.Count);
            // Newest first, and the oldest entries fell off the end.
            Assert.EndsWith("scan12.modscan", shell.RecentFiles[0]);
            Assert.DoesNotContain(shell.RecentFiles, p => p.EndsWith("scan1.modscan"));

            shell.AddRecentFile(@"C:\docs\scan5.modscan"); // re-open an existing entry
            Assert.Equal(RecentFileStore.MaxEntries, shell.RecentFiles.Count);
            Assert.EndsWith("scan5.modscan", shell.RecentFiles[0]);
            Assert.Single(shell.RecentFiles, p => p.EndsWith("scan5.modscan"));

            // Persisted: a second shell over the same file sees the same list.
            ModScanShellViewModel reloaded = new(recentPath);
            Assert.Equal(shell.RecentFiles, reloaded.RecentFiles);
            }
            finally
            {
                if (File.Exists(recentPath)) File.Delete(recentPath);
            }
        }
    }
}
