using System;
using System.IO;
using System.Threading;
using ModScanSharp.Views;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     Creates ModScan windows whose settings / recent-file state lives in a fresh
    ///     temp folder. Without this the window-level persistence (last connection
    ///     parameters, Auto-Start) would make one test's connection leak into the next
    ///     test's Connection Details defaults — and would read/write the real user profile.
    /// </summary>
    internal static class ScopedWindows
    {
        private static int _counter;

        public static ModScanWindow NewModScanWindow()
        {
            string dir = Path.Combine(
                Path.GetTempPath(),
                "modscan-ui-" + Environment.ProcessId + "-" + Interlocked.Increment(ref _counter));

            Directory.CreateDirectory(dir);

            return new ModScanWindow(
                recentFilePath: Path.Combine(dir, "recent.json"),
                settingsPath: Path.Combine(dir, "settings.json"));
        }
    }
}
