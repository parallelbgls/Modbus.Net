using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using ModCommon.Services;
using ModSimSharp.ViewModels;
using ModSimSharp.Views;
using Xunit;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     Display ▸ Show Traffic（ModSim 从站侧，parity A11）的窗口级 e2e：
    ///     勾上之后寄存器网格被收帧流水替换，真实 TCP 请求产生一行「行号 + 三格十进制字节」。
    /// </summary>
    public class ModSimTrafficViewTests
    {
        private static int FreePort()
        {
            TcpListener probe = new(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        private static void WriteOnce(int port)
        {
            Task send = Task.Run(async () =>
            {
                byte[] request = [0x00, 0x00, 0x00, 0x00, 0x00, 0x06, 0x01, 0x03, 0x00, 0x00, 0x00, 0x02];
                using TcpClient client = new();
                using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
                await client.ConnectAsync(IPAddress.Loopback, port, timeout.Token);
                NetworkStream stream = client.GetStream();
                await stream.WriteAsync(request, timeout.Token);
                byte[] header = new byte[7];
                await stream.ReadExactlyAsync(header, timeout.Token);
                int bodyLength = (header[4] << 8) | header[5];
                byte[] body = new byte[bodyLength - 1];
                await stream.ReadExactlyAsync(body, timeout.Token);
            });

            Assert.True(SmokeUi.PumpUntil(() => send.IsCompleted, 12_000),
                "slave never answered the FC03 request");
            send.GetAwaiter().GetResult();
        }

        [AvaloniaFact]
        public void ShowTraffic_SwapsTheGrid_AndLogsEachReceivedFrame()
        {
            int port = FreePort();
            ModSimWindow window = UiWindow.Show(new ModSimWindow());
            ModSimShellViewModel shell = Assert.IsType<ModSimShellViewModel>(window.DataContext);
            ModSimViewModel document = shell.ActiveDocument!;

            try
            {
                _ = document.StartOnPortAsync(port);
                Assert.True(SmokeUi.PumpUntil(() => document.IsRunning, 10_000), "slave server never started");
                Assert.True(document.ShowDataGrid);

                // Display ▸ Show Traffic via the real menu item (checkbox semantics).
                IReadOnlyList<MenuItem> display = SmokeUi.OpenMenu(window, MenuConstants.ModSimDisplay);
                MenuItem traffic = display.Single(m => (string?)m.Header == MenuConstants.ModSimDisplayShowTraffic);
                Assert.True(traffic.IsEnabled);
                Assert.False(traffic.IsChecked);

                SmokeUi.ActivateMenuItem(window, traffic);
                if (!document.ShowTraffic)
                {
                    // Avalonia only flips ToggleType menu items on a real pointer press;
                    // the two-way binding is what we assert here (same seam the other
                    // Display toggles use in these tests).
                    traffic.IsChecked = true;
                    SmokeUi.Pump(2);
                }

                Assert.True(document.ShowTraffic);
                Assert.False(document.ShowDataGrid);

                WriteOnce(port);

                // 参考件实测：一条帧一行，请求与应答都记 ⇒ 一次交换两行。
                Assert.True(SmokeUi.PumpUntil(() => document.TrafficLines.Count == 2, 10_000),
                    $"traffic view did not record both directions (lines={document.TrafficLines.Count})");
                Assert.Equal(
                    "000 [000] [000] [000] [000] [000] [006] [001] [003] [000] [000] [000] [002]",
                    document.TrafficLines[0]);
                Assert.Equal(
                    "001 [000] [000] [000] [000] [000] [007] [001] [003] [004] [000] [000] [000] [000]",
                    document.TrafficLines[1]);

                // Second exchange ⇒ two more rows, sequence keeps counting.
                WriteOnce(port);
                Assert.True(SmokeUi.PumpUntil(() => document.TrafficLines.Count == 4, 10_000));
                Assert.StartsWith("002 ", document.TrafficLines[2], StringComparison.Ordinal);
                Assert.StartsWith("003 ", document.TrafficLines[3], StringComparison.Ordinal);
            }
            finally
            {
                SmokeUi.DisposeEngines([() => shell.DisposeAsync().AsTask()]);
                SmokeUi.CloseModSim(window);
            }
        }
    }
}
