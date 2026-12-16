using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using ModCommon.Services;
using ModScanSharp.ViewModels;
using ModScanSharp.Views;
using ModSimSharp.ViewModels;
using ModSimSharp.Views;
using Xunit;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     P5 剩余项 1：区间边界的 **UI 级** e2e。字节级双承载探针（TCP/RTU）已有
    ///     `ModSimRangeBoundaryTests`；缺的是「在窗口里改 Address / Length 之后点出来」——
    ///     参考件的定义行是 EN_CHANGE 即时生效（parity §7），复刻侧必须同样把改后的窗口
    ///     真正送上链路，而不是只重画网格。
    /// </summary>
    public class ModScanRangeWindowTests
    {
        private static int FreePort()
        {
            TcpListener probe = new(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private static ModScanViewModel ActiveDocumentOf(ModScanWindow window) =>
            Assert.IsType<ModScanShellViewModel>(window.DataContext).ActiveDocument
            ?? throw new InvalidOperationException("no active document");

        /// <summary>
        ///     Address 0600 / Length 5 = wire 599..603（parity §7 实测口径）。两边都按
        ///     参考件的方式**真键入**：从站用文档行，主站用定义行。
        /// </summary>
        [AvaloniaFact]
        public void TypedDefinition_DrivesTheGridAndTheWireWindow()
        {
            int port = FreePort();

            ModSimWindow sim = UiWindow.Show(new ModSimWindow());
            ModScanWindow scan = UiWindow.Show(ScopedWindows.NewModScanWindow());
            ModScanViewModel scanVm = ActiveDocumentOf(scan);
            ModSimShellViewModel simShell = Assert.IsType<ModSimShellViewModel>(sim.DataContext);
            ModSimViewModel simVm = simShell.ActiveDocument!;

            try
            {
                // Slave document: Address 0600 / Length 5, seeded at wire 599..603.
                simVm.AddressText = "0600";
                simVm.LengthText = "5";
                simVm.Engine.SetHoldingRegister(599, 1111);
                simVm.Engine.SetHoldingRegister(600, 2222);
                simVm.Engine.SetHoldingRegister(601, 3333);
                simVm.Engine.SetHoldingRegister(602, 4444);
                simVm.Engine.SetHoldingRegister(603, 5555);

                _ = simVm.StartOnPortAsync(port);
                Assert.True(SmokeUi.PumpUntil(() => simVm.IsRunning, 10_000), "slave server never started");

                // Master definition row: type the same window (classic 4-digit address).
                TextBox addressBox = PixelAssert.Flatten(scan).OfType<TextBox>()
                    .Single(b => b.Text == "0001");
                SmokeUi.TypeInto(scan, addressBox, "0600");

                TextBox lengthBox = PixelAssert.Flatten(scan).OfType<TextBox>()
                    .Single(b => b.Text == "100");
                SmokeUi.TypeInto(scan, lengthBox, "5");

                // The grid follows the typed definition immediately (EN_CHANGE semantics).
                Assert.True(SmokeUi.PumpUntil(() => scanVm.Points.Count == 5, 5_000),
                    $"grid did not follow the typed Length (rows = {scanVm.Points.Count})");
                Assert.Equal("40600", scanVm.Points[0].Address);
                Assert.Equal("40604", scanVm.Points[4].Address);

                // Connect through the same command the Connection menu executes.
                scanVm.Host = "127.0.0.1";
                scanVm.PortText = port.ToString();
                _ = scanVm.ConnectCommand.ExecuteAsync(null);
                Assert.True(SmokeUi.PumpUntil(() => scanVm.IsConnected || scanVm.LastError.Length > 0, 10_000),
                    "connect never settled");
                Assert.True(scanVm.IsConnected, "master failed to connect: " + scanVm.LastError);

                // The typed window must be what goes on the wire: value of wire 599 renders
                // in the first row, and the whole 5-row window fills up.
                Assert.True(SmokeUi.PumpUntil(() => scanVm.Points[0].Value == "1111", 15_000),
                    $"no value at wire 599 (cell='{scanVm.Points[0].Text}', polls={scanVm.PollCount}, " +
                    $"resps={scanVm.ValidResponses}, err='{scanVm.LastError}')");
                Assert.Equal("40600: <01111>", scanVm.Points[0].Text);
                Assert.Equal("5555", scanVm.Points[4].Value);
                Assert.Equal("40604: <05555>", scanVm.Points[4].Text);

                // Now move the window completely outside the slave document (wire 603..607
                // starts before 599 but crosses the right edge → whole request rejected with
                // exception 02, parity §7). Requests must keep flowing; values must not move.
                scanVm.PollIntervalText = "100";
                TextBox addressBox2 = PixelAssert.Flatten(scan).OfType<TextBox>()
                    .Single(b => b.Text == "0600");
                SmokeUi.TypeInto(scan, addressBox2, "0604");

                // Baseline after the definition change has restarted the loop: a poll that was
                // already in flight on the old (valid) window may have completed while the
                // field was being typed, and that legitimate response is not an error.
                long responsesBefore = scanVm.ValidResponses;
                long pollsBefore = scanVm.PollCount;
                Assert.True(SmokeUi.PumpUntil(() => scanVm.PollCount >= pollsBefore + 2, 10_000),
                    "polling stopped after the definition change");
                Assert.Equal(responsesBefore, scanVm.ValidResponses);
                Assert.Equal("0", scanVm.Points[0].Value);
            }
            finally
            {
                scanVm.DisconnectCommand.Execute(null);
                SmokeUi.DisposeEngines([() => simShell.DisposeAsync().AsTask()]);
                SmokeUi.CloseModScan(scan);
                SmokeUi.CloseModSim(sim);
            }
        }
    }
}
