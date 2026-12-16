using System;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Simple;
using ModScanSharp.Converters;

[assembly: AvaloniaTestApplication(typeof(Transport.ModScanSim.UiTests.UiTestAppBuilder))]

namespace Transport.ModScanSim.UiTests
{
    /// <summary>
    ///     Headless AppBuilder for UI tests. The composition is load-bearing
    ///     (proven by the feasibility probe, 10/10 green):
    ///     <list type="bullet">
    ///         <item>UseWin32 — supplies the real IFontManagerImpl (Segoe UI /
    ///             Consolas / Courier New metrics). Headless alone throws
    ///             "Unable to locate 'Avalonia.Platform.IFontManagerImpl'".</item>
    ///         <item>UseSkia — real offscreen rasterizer for pixel captures.</item>
    ///         <item>UseHeadless(UseHeadlessDrawing=false) — headless window
    ///             platform with real drawing (not the stub).</item>
    ///     </list>
    ///     Pixel-level assertions therefore depend on the Windows font stack.
    /// </summary>
    public static class UiTestAppBuilder
    {
        public static AppBuilder BuildAvaloniaApp() =>
            AppBuilder.Configure<UiTestApp>()
                .UseWin32()
                .UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions
                {
                    UseHeadlessDrawing = false,
                });
    }

    /// <summary>
    ///     Test-host Application: superset of ModScanSharp/App.axaml and
    ///     ModSimSharp/App.axaml (both are SimpleTheme + the DataGrid simple
    ///     theme; ModScan additionally registers BoolToIntConverter at app
    ///     level, consumed by ConnectionDetailsWindow.axaml). One assembly can
    ///     only carry a single [AvaloniaTestApplication], so both windows are
    ///     hosted by this shared app — the views themselves are untouched.
    /// </summary>
    public class UiTestApp : Application
    {
        /// <summary>Minimal non-null provider: StyleInclude's baseUri resolution only needs a non-null IServiceProvider.</summary>
        private sealed class NullServiceProvider : IServiceProvider
        {
            public object? GetService(Type serviceType) => null;
        }

        public override void Initialize()
        {
            RequestedThemeVariant = ThemeVariant.Light;
            Styles.Add(new SimpleTheme());
            // Mirrors ModScanSharp/ModSimSharp App.axaml (DataGrid simple theme).
            // The shipped views contain no DataGrid (locked by AxamlStructureLockTests),
            // but the include is kept so rendering matches the real apps.
            Styles.Add(new StyleInclude(new NullServiceProvider())
            {
                Source = new Uri("avares://Avalonia.Controls.DataGrid/Themes/Simple.xaml"),
            });
            Resources.Add("BoolToIntConverter", new BoolToIntConverter());
        }
    }
}
