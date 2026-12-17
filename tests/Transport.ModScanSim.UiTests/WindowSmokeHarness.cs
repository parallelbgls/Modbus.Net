using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     Shared interaction seams for the window-level smoke suite
    ///     (<c>WindowSmokeTests.cs</c>).
    ///
    ///     Every helper here encodes a seam that was PROBED against Avalonia
    ///     11.2.8 headless in this repository (throwaway probe
    ///     rounds) — they are not guesses. The load-bearing rules:
    ///     <list type="bullet">
    ///         <item>Button (and ButtonBase-derived) controls IGNORE a synthetic
    ///         <c>RaiseEvent(Button.ClickEvent)</c> — the click pipeline starts
    ///         from real pointer input, so use <see cref="Press"/>.</item>
    ///         <item>MenuItem activation DOES honour
    ///         <c>RaiseEvent(MenuItem.ClickEvent)</c> for both
    ///         <c>Click="…"</c> handlers and Command/CommandParameter bindings,
    ///         without needing the submenu popup realised — see
    ///         <see cref="ActivateMenuItem"/>. This is the seam a 52fa2b9-class
    ///         XAML parameter mismatch can be tested through.</item>
    ///         <item>A cell's <c>DoubleTapped="…"</c> handler only fires through
    ///         <c>RaiseEvent(TappedEventArgs(DoubleTappedEvent, …))</c> carrying
    ///         a genuine captured <see cref="PointerPressedEventArgs"/> — two
    ///         bare MouseDown/MouseUp pairs raise window-level ClickCount but
    ///         never reach a XAML DoubleTapped handler on the cell.</item>
    ///         <item>NEVER block the UI thread on an awaitable whose continuations
    ///         resume on it. The test body already IS the Avalonia UI thread; a
    ///         plain <c>.GetAwaiter().GetResult()</c> on engine/ViewModel work
    ///         hung the whole test host in the probe. Wait by PUMPING
    ///         (<see cref="PumpUntil"/> / <see cref="PumpUntilOffUi"/>) and tear
    ///         engines down with fire-and-pump (<see cref="DisposeEngines"/>).</item>
    ///         <item>Headless has no IClassicDesktopStyleApplicationLifetime, so
    ///         <c>Application.Current.Windows</c> is not a usable seam —
    ///         <c>owner.OwnedWindows</c> is the only dialog-discovery surface.</item>
    ///     </list>
    /// </summary>
    internal static class SmokeUi
    {
        /// <summary>Pump the dispatcher a fixed number of rounds.</summary>
        public static void Pump(int rounds = 5)
        {
            for (int i = 0; i < rounds; i++)
            {
                Dispatcher.UIThread.RunJobs();
            }
        }

        /// <summary>
        ///     Pump the dispatcher until <paramref name="condition"/> holds or the
        ///     timeout expires — the headless-safe replacement for Task.Delay /
        ///     blocking waits. Posted continuations only run while jobs are being
        ///     pumped, so wait by pumping, never by sleeping alone.
        /// </summary>
        public static bool PumpUntil(Func<bool> condition, int timeoutMs = 8000)
        {
            int waited = 0;
            while (!condition() && waited < timeoutMs)
            {
                Thread.Sleep(25);
                Dispatcher.UIThread.RunJobs();
                waited += 25;
            }

            Dispatcher.UIThread.RunJobs();
            return condition();
        }

        /// <summary>
        ///     Like <see cref="PumpUntil"/> but the condition is evaluated OFF the
        ///     UI thread: required for state the Modbus engines finish on
        ///     thread-pool continuations (e.g. the slave's DataStore changing
        ///     between poll rounds while the UI thread has nothing to pump).
        /// </summary>
        public static bool PumpUntilOffUi(Func<bool> condition, int timeoutMs = 15000)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            bool done = false;
            while (DateTime.UtcNow < deadline)
            {
                done = Task.Run(condition).GetAwaiter().GetResult();
                if (done)
                {
                    break;
                }

                Thread.Sleep(25);
                Dispatcher.UIThread.RunJobs();
            }

            Pump(4);
            return done || condition();
        }

        /// <summary>Viewport point (window coordinates) at a control's centre.</summary>
        public static Point CentreOf(Window window, Control target)
        {
            Point? centre = target.TranslatePoint(
                new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window);
            Assert.True(centre.HasValue,
                $"{target.GetType().Name} has no translatable position inside its window");
            return centre!.Value;
        }

        /// <summary>
        ///     Real synthetic pointer press (down + up) at a control's centre —
        ///     the ONLY seam that makes Button respond under headless (see the
        ///     class summary).
        /// </summary>
        public static void Press(Window window, Control target)
        {
            // 慢机上刚 Show 的对话框内容可能还没完成布局（Bounds 为 0）：此时算出的
            // "中心"落在空处，按钮收不到按下。先等布局落地再按。
            Assert.True(PumpUntil(() => target.Bounds is { Width: > 0, Height: > 0 }),
                $"{target.GetType().Name} has zero bounds — layout never ran before press");
            Point at = CentreOf(window, target);
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Pump(6);
        }

        /// <summary>
        ///     Press <paramref name="target"/> and wait for <paramref name="done"/>; if the click
        ///     was lost (a freshly shown dialog's hit-test state may not be settled yet on slow
        ///     hosts), press again until <paramref name="done"/> holds or the timeout expires.
        ///     Safe for idempotent clicks such as a dialog's OK button.
        /// </summary>
        public static bool PressUntil(Window window, Control target, Func<bool> done, int timeoutMs = 4000)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            do
            {
                Press(window, target);
                if (PumpUntil(done, 250))
                {
                    return true;
                }
            }
            while (DateTime.UtcNow < deadline);

            return done();
        }

        /// <summary>What sits under a point (element type / name chain) — hit-test diagnostics.</summary>
        public static string HitAt(Window window, Point point)
        {
            IInputElement? hit = window.InputHitTest(point);
            IEnumerable<Visual> visuals = window.GetVisualsAt(point);
            return (hit?.GetType().Name ?? "<null>") + " | " +
                string.Join(" < ", visuals.Take(4).Select(v =>
                    v.GetType().Name + (v is Control { Name: { Length: > 0 } name } ? "#" + name : string.Empty)));
        }

        /// <summary>
        ///     Capture a real <see cref="PointerPressedEventArgs"/> by pressing an
        ///     inert spot of the window and observing it on the tunnel.
        ///     <c>TappedEventArgs</c> refuses synthesised args, so a genuine press
        ///     is required before DoubleTapped can be raised.
        /// </summary>
        public static PointerPressedEventArgs CapturePressed(Window window, Point at)
        {
            PointerPressedEventArgs? captured = null;
            void Handler(object? sender, PointerPressedEventArgs e)
            {
                captured = e;
            }

            window.AddHandler(InputElement.PointerPressedEvent, Handler, RoutingStrategies.Tunnel);
            try
            {
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
                Pump();
            }
            finally
            {
                window.RemoveHandler(InputElement.PointerPressedEvent, Handler);
            }

            Assert.NotNull(captured);
            return captured!;
        }

        /// <summary>
        ///     Fire a control's <c>DoubleTapped</c> XAML handler with genuine
        ///     event args (see class summary for why bare presses fail).
        /// </summary>
        public static void DoubleTap(Window window, Control cell)
        {
            PointerPressedEventArgs pressed = CapturePressed(window, CentreOf(window, cell));
            cell.RaiseEvent(new TappedEventArgs(InputElement.DoubleTappedEvent, pressed));
            Pump(10);
        }

        /// <summary>
        ///     Replace a TextBox's content the way a user types: focus, select
        ///     all, send headless TextInput. Two-way bindings update per
        ///     character, which is exactly what these tests observe.
        /// </summary>
        public static void TypeInto(Window window, TextBox box, string text)
        {
            box.Focus();
            Pump();
            box.SelectionStart = 0;
            box.SelectionEnd = box.Text?.Length ?? 0;
            window.KeyTextInput(text);
            Pump(4);
        }

        /// <summary>Top-level menu items of a window (File / Connection / …).</summary>
        public static IReadOnlyList<MenuItem> TopMenus(Window window)
        {
            return window.GetLogicalDescendants().OfType<MenuItem>().Where(m => m.Parent is Menu).ToList();
        }

        /// <summary>
        ///     Find a menu item by exact header string (headers come from
        ///     MenuConstants via x:Static, so they are plain strings).
        /// </summary>
        public static MenuItem MenuItemByHeader(Window window, string header)
        {
            return window.GetLogicalDescendants().OfType<MenuItem>()
                .Single(m => string.Equals(m.Header as string, header, StringComparison.Ordinal));
        }

        /// <summary>
        ///     Find a menu item by header <b>within the submenu of another item</b>.
        ///     Needed once the same header appears in two cascades (ModSim lists "Port 1…9"
        ///     under both Connect and Disconnect): a bare header lookup would be ambiguous.
        /// </summary>
        public static MenuItem MenuItemByHeader(Window window, string parentHeader, string header)
        {
            MenuItem parent = MenuItemByHeader(window, parentHeader);
            return parent.Items.OfType<MenuItem>()
                .Single(m => string.Equals(m.Header as string, header, StringComparison.Ordinal));
        }

        /// <summary>
        ///     Open a top-level menu with a real pointer press on its header and
        ///     return its logical descendant menu items (nested cascades
        ///     included — submenu items live in the LOGICAL tree long before
        ///     they are realised as popup visuals).
        /// </summary>
        public static IReadOnlyList<MenuItem> OpenMenu(Window window, string header)
        {
            MenuItem root = TopMenus(window).Single(m =>
                string.Equals(m.Header as string, header, StringComparison.Ordinal));
            Press(window, root);
            Assert.True(root.IsSubMenuOpen, $"menu '{header}' did not open under a real press");
            Pump(6);
            return root.GetLogicalDescendants().OfType<MenuItem>().ToList();
        }

        /// <summary>
        ///     Activate a menu item through the routed Click event — honours both
        ///     <c>Click="…"</c> code-behind handlers and Command/CommandParameter
        ///     bindings (probe-confirmed). Prefer this over pressing an unrealised
        ///     popup row: a modal loop started from inside a popup is not pumped
        ///     reliably by RunJobs.
        /// </summary>
        public static void ActivateMenuItem(Window owner, MenuItem item)
        {
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
            Pump(10);
        }

        /// <summary>Find a Button anywhere in the tree by its string Content.</summary>
        public static Button ButtonByText(Control root, string text)
        {
            return PixelAssert.Flatten(root).OfType<Button>()
                .Single(b => string.Equals(b.Content as string, text, StringComparison.Ordinal));
        }

        /// <summary>
        ///     The owned dialog of <typeparamref name="T"/> currently showing —
        ///     OwnedWindows is the only window-enumeration seam headless offers,
        ///     and IsLoaded proves the modal loop actually presented it.
        /// </summary>
        public static T OwnedDialog<T>(Window owner)
            where T : Window
        {
            Pump(6);
            List<T> dialogs = owner.OwnedWindows.OfType<T>().ToList();
            Assert.NotEmpty(dialogs);
            T dialog = dialogs[^1];
            Assert.True(dialog.IsLoaded, $"{typeof(T).Name} is owned but never loaded");
            return dialog;
        }

        /// <summary>True when no owned dialog of T remains open.</summary>
        public static bool NoDialogOpen<T>(Window owner)
        {
            return !owner.OwnedWindows.OfType<T>().Any();
        }

        /// <summary>
        ///     Close a ModScan window without deadlocking the host: a dirty
        ///     session turns Close() into an async-void SaveChanges dialog
        ///     (probe-confirmed hang). Clears the dirty flag through the same
        ///     seam the pixel-standard tests use.
        /// </summary>
        public static void CloseModScan(ModScanSharp.Views.ModScanWindow window)
        {
            UiWindow.CloseModScan(window);
        }

        /// <summary>Close a ModSim window (no dirty-session prompt exists there).</summary>
        public static void CloseModSim(ModSimSharp.Views.ModSimWindow window)
        {
            window.Close();
            Pump();
        }

        /// <summary>
        ///     Tear down engines after their windows are gone. Disposal awaits
        ///     socket/server closes whose continuations do not resume on the UI
        ///     thread — blocking on them from the test body hangs the headless
        ///     host (probe-confirmed). Kick each stop onto the thread pool and
        ///     keep pumping the dispatcher for a bounded grace period, then move
        ///     on: a disposal still unfinished afterwards is harmless (the
        ///     sockets die with the process; each [AvaloniaFact] gets a fresh
        ///     headless app lifetime).
        /// </summary>
        public static void DisposeEngines(IEnumerable<Func<Task>> engineStops)
        {
            List<Task> running = engineStops
                .Select(stop => Task.Run(async () => await stop()))
                .ToList();

            int waited = 0;
            while (running.Any(t => !t.IsCompleted) && waited < 2000)
            {
                Thread.Sleep(25);
                Dispatcher.UIThread.RunJobs();
                waited += 25;
            }

            // Swallow teardown faults — they must never mask the real assertion.
            foreach (Task t in running.Where(t => t.IsFaulted))
            {
                _ = t.Exception;
            }
        }
    }
}
