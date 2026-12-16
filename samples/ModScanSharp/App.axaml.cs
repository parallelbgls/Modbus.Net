using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ModScanSharp.Views;

namespace ModScanSharp
{
    public partial class App : Application
    {
        public override void Initialize()
        {
            AvaloniaXamlLoader.Load(this);
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                // 复刻 WinTECH ModScan32（主站）：独立进程，单窗口（P3 起为多文档 MDI 外壳）。
                ModScanWindow window = new ModScanWindow();
                desktop.MainWindow = window;

                int documents = DocumentCount(desktop.Args);
                for (int i = 1; i < documents; i++) window.Shell.NewDocumentCommand.Execute(null);

                if (Endpoint(desktop.Args) is { } endpoint && window.Shell.ActiveDocument is { } active)
                {
                    active.UseTcp = true;
                    active.Host = endpoint.host;
                    active.PortText = endpoint.port.ToString();
                    active.QuickConnectCommand.Execute(null);
                }

                // `--connection-details` opens the dialog once the window is up, so evidence
                // captures do not have to drive Avalonia menus with synthetic clicks.
                if (desktop.Args?.Contains("--connection-details") == true)
                {
                    window.Opened += (_, _) => window.OpenConnectionDetailsForEvidence();
                }
            }

            base.OnFrameworkInitializationCompleted();
        }

        /// <summary>
        ///     `--documents N` opens N documents at startup. The shipped product has no command
        ///     line; this exists so screenshots/demos and manual parity walks start from a
        ///     multi-document window instead of clicking File ▸ New by hand.
        /// </summary>
        private static int DocumentCount(string[]? args)
        {
            if (args is null) return 1;
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "--documents" && int.TryParse(args[i + 1], out int count))
                    return Math.Clamp(count, 1, 9);
            return 1;
        }

        /// <summary>`--connect host:port` connects the active document at startup (evidence shots).</summary>
        private static (string host, int port)? Endpoint(string[]? args)
        {
            if (args is null) return null;
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] != "--connect") continue;
                string[] parts = args[i + 1].Split(':');
                if (parts.Length == 2 && int.TryParse(parts[1], out int port)) return (parts[0], port);
            }

            return null;
        }
    }
}
