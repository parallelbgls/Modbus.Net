using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     Pixel-measurement helpers for headless UI assertions. The reference
    ///     standard (docs/ui-standard-modscansim.md) is expressed in ink-band
    ///     heights, character pitch and background RGB — all measurable from a
    ///     <see cref="WriteableBitmap"/> capture with the same technique the
    ///     forensic scripts used on the original screenshots, so replica and
    ///     standard are compared on identical terms.
    /// </summary>
    public static class PixelAssert
    {
        /// <summary>
        ///     Capture the window through the real compositor and pump pending jobs
        ///     first. Retries: right after a previous window closed, the next
        ///     window's first frame can stay NULL until extra dispatcher passes
        ///     run (measured: w1 OK → w2 NULL → w3 OK — FontProbeTests diag).
        /// </summary>
        public static WriteableBitmap Capture(TopLevel window)
        {
            for (int i = 0; i < 10; i++)
            {
                Dispatcher.UIThread.RunJobs();
                WriteableBitmap? bitmap = window.CaptureRenderedFrame();
                if (bitmap is not null)
                {
                    return bitmap;
                }
            }

            Assert.Fail("CaptureRenderedFrame stayed null after 10 dispatcher passes");
            throw new InvalidOperationException("unreachable");
        }

        /// <summary>Copy a capture into a BGRA byte buffer (row-major, stride = width*4).</summary>
        public static byte[] ToBgra(WriteableBitmap bitmap)
        {
            int width = bitmap.PixelSize.Width;
            int height = bitmap.PixelSize.Height;
            byte[] buffer = new byte[width * height * 4];
            unsafe
            {
                fixed (byte* p = buffer)
                {
                    bitmap.CopyPixels(new PixelRect(0, 0, width, height), (IntPtr)p, buffer.Length, width * 4);
                }
            }

            return buffer;
        }

        public static (int R, int G, int B) At(byte[] bgra, int width, int x, int y)
        {
            int i = (y * width + x) * 4;
            return (bgra[i + 2], bgra[i + 1], bgra[i]);
        }

        /// <summary>The dominant (most common) colour inside a rectangle — background sampling.</summary>
        public static (int R, int G, int B) DominantColor(byte[] bgra, int width, int x0, int y0, int x1, int y1)
        {
            Dictionary<(int, int, int), int> counts = [];
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    (int r, int g, int b) = At(bgra, width, x, y);
                    counts[(r, g, b)] = counts.GetValueOrDefault((r, g, b)) + 1;
                }
            }

            (int, int, int) best = (0, 0, 0);
            int bestCount = -1;
            foreach (((int r, int g, int b) key, int count) in counts)
            {
                if (count > bestCount)
                {
                    bestCount = count;
                    best = key;
                }
            }

            return (best.Item1, best.Item2, best.Item3);
        }

        /// <summary>
        ///     Vertical ink bands relative to a sampled background: consecutive y
        ///     runs (within x0..x1) holding at least one pixel whose colour
        ///     differs from <paramref name="bg"/> by more than
        ///     <paramref name="tolerance"/> (per-channel sum). Background-relative
        ///     so it works for black-on-gray (standard) AND white-on-black
        ///     (current replica) — the measured band height means the same thing.
        ///     Returns (yStart, yEnd, height) per band — the measurable proxy for
        ///     font size used by the standard (menu 13px, panel labels 10px,
        ///     data ink 9-10px).
        /// </summary>
        public static List<(int Y0, int Y1, int H)> InkBands(
            byte[] bgra, int width, int x0, int y0, int x1, int y1,
            (int R, int G, int B) bg, int tolerance = 96)
        {
            List<(int, int, int)> bands = [];
            bool inBand = false;
            int start = 0;
            for (int y = y0; y <= y1; y++)
            {
                bool any = false;
                for (int x = x0; x <= x1; x++)
                {
                    if (IsInk(bgra, width, x, y, bg, tolerance))
                    {
                        any = true;
                        break;
                    }
                }

                if (any && !inBand)
                {
                    start = y;
                    inBand = true;
                }
                else if (!any && inBand)
                {
                    bands.Add((start, y - 1, y - start));
                    inBand = false;
                }
            }

            if (inBand)
            {
                bands.Add((start, y1, y1 - start + 1));
            }

            return bands;
        }

        /// <summary>Dark-on-light ink bands (kept for light-background strips like the menu bar).</summary>
        public static List<(int Y0, int Y1, int H)> DarkBands(
            byte[] bgra, int width, int x0, int y0, int x1, int y1, int threshold = 128) =>
            InkBands(bgra, width, x0, y0, x1, y1, (255, 255, 255), 3 * (255 - threshold));

        private static bool IsInk(byte[] bgra, int width, int x, int y, (int R, int G, int B) bg, int tolerance)
        {
            (int r, int g, int b) = At(bgra, width, x, y);
            return Math.Abs(r - bg.R) + Math.Abs(g - bg.G) + Math.Abs(b - bg.B) > tolerance;
        }

        /// <summary>
        ///     Horizontal ink runs on one scanline, relative to a sampled
        ///     background (see <see cref="InkBands"/>). Used for the monospace
        ///     character pitch (standard: 8px).
        /// </summary>
        public static List<(int X0, int X1)> InkRuns(
            byte[] bgra, int width, int y, int x0, int x1, (int R, int G, int B) bg, int tolerance = 96)
        {
            List<(int, int)> runs = [];
            bool inRun = false;
            int start = 0;
            for (int x = x0; x <= x1; x++)
            {
                bool ink = IsInk(bgra, width, x, y, bg, tolerance);
                if (ink && !inRun)
                {
                    start = x;
                    inRun = true;
                }
                else if (!ink && inRun)
                {
                    runs.Add((start, x - 1));
                    inRun = false;
                }
            }

            if (inRun)
            {
                runs.Add((start, x1));
            }

            return runs;
        }

        /// <summary>Dark-on-light runs on a scanline (light-background strips).</summary>
        public static List<(int X0, int X1)> DarkRuns(
            byte[] bgra, int width, int y, int x0, int x1, int threshold = 128) =>
            InkRuns(bgra, width, y, x0, x1, (255, 255, 255), 3 * (255 - threshold));

        /// <summary>
        ///     Most common gap between consecutive ink-run starts on one scanline —
        ///     the monospace advance width. Returns -1 when fewer than two runs.
        /// </summary>
        public static int MonospacePitch(
            byte[] bgra, int width, int y, int x0, int x1, (int R, int G, int B) bg, int tolerance = 96)
        {
            List<(int X0, int X1)> runs = InkRuns(bgra, width, y, x0, x1, bg, tolerance);
            if (runs.Count < 2)
            {
                return -1;
            }

            Dictionary<int, int> gaps = [];
            for (int i = 1; i < runs.Count; i++)
            {
                int gap = runs[i].X0 - runs[i - 1].X0;
                gaps[gap] = gaps.GetValueOrDefault(gap) + 1;
            }

            return gaps.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key).First().Key;
        }

        /// <summary>Flatten the visual tree (depth-first) — control inventory helper.</summary>
        public static IEnumerable<Control> Flatten(Control root)
        {
            yield return root;
            foreach (Control child in root.GetVisualDescendants().OfType<Control>())
            {
                yield return child;
            }
        }
    }

    /// <summary>
    ///     Window lifecycle discipline for headless tests (all five pitfalls are
    ///     probe-confirmed — see script/uitest_probes/headless_feasibility.md):
    ///     Show + Activate, pump jobs, and ALWAYS clear SessionDirty before Close
    ///     (otherwise the async-void SaveChanges dialog deadlocks the host).
    /// </summary>
    public static class UiWindow
    {
        public static T Show<T>(T window)
            where T : Window
        {
            window.Show();
            window.Activate();
            Dispatcher.UIThread.RunJobs();
            return window;
        }

        public static void CloseModScan(ModScanSharp.Views.ModScanWindow window)
        {
            // P3: the window is a shell hosting several documents; every one of them
            // must be clean or the closing prompt blocks the headless test.
            if (window.DataContext is ModScanSharp.ViewModels.ModScanShellViewModel shell)
            {
                foreach (ModScanSharp.ViewModels.ModScanViewModel document in shell.Documents)
                    ClearDirty(document);
            }
            else if (window.DataContext is ModScanSharp.ViewModels.ModScanViewModel vm)
            {
                ClearDirty(vm);
            }

            window.Close();
            Dispatcher.UIThread.RunJobs();
        }

        /// <summary>
        ///     Force the ModScan VM into the connected state through the same
        ///     seam the probe used (the IsConnected observable property setter).
        /// </summary>
        public static void SetModScanConnected(ModScanSharp.ViewModels.ModScanViewModel vm, bool value = true)
        {
            System.Reflection.PropertyInfo? property = vm.GetType().GetProperty("IsConnected");
            Assert.NotNull(property);
            property!.GetSetMethod(nonPublic: true)?.Invoke(vm, [value]);
        }

        private static void ClearDirty(ModScanSharp.ViewModels.ModScanViewModel vm)
        {
            System.Reflection.PropertyInfo? property = vm.GetType().GetProperty("SessionDirty");
            property?.GetSetMethod(nonPublic: true)?.Invoke(vm, [false]);
        }
    }
}
