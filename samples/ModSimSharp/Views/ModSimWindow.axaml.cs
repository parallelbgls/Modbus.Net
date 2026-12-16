using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ModCommon.Services;
using ModSimSharp.ViewModels;

namespace ModSimSharp.Views
{
    /// <summary>
    ///     Shell window of the ModSim replica (P3/P4: multiple documents, ONE slave server).
    ///     Menu + MDI client area + status bar live here; each open document is a child
    ///     window hosting its own <see cref="ModSimDocumentView"/>.
    /// </summary>
    public partial class ModSimWindow : Window
    {
        private readonly ModSimShellViewModel _shell;
        private readonly Dictionary<ModSimViewModel, string> _documentPaths = [];

        public ModSimWindow()
        {
            InitializeComponent();
            _shell = new ModSimShellViewModel();
            DataContext = _shell;

            _shell.Documents.CollectionChanged += OnDocumentsChanged;
            RebuildWindowListMenu();

            Closing += OnWindowClosing;
            SizeChanged += OnWindowSizeChanged;

            // Save/Restore Test Config file pickers stay injected so headless tests never
            // touch the real user profile.
            _shell.TestConfigSaveFilePicker = PickSaveTestConfigAsync;
            _shell.TestConfigOpenFilePicker = PickOpenTestConfigAsync;
            _shell.PrintFilePicker = PickPrintFileAsync;
        }

        /// <summary>Exposed for the headless smoke tests (they drive the shell).</summary>
        public ModSimShellViewModel Shell => _shell;

        private ModSimViewModel? Active => _shell.ActiveDocument;

        private void OnWindowSizeChanged(object? sender, SizeChangedEventArgs e)
        {
            if (MdiHost.Bounds.Width > 0) _shell.HostWidth = MdiHost.Bounds.Width;
            if (MdiHost.Bounds.Height > 0) _shell.HostHeight = MdiHost.Bounds.Height;
        }

        // ── Document lifecycle ──────────────────────────────────────────

        private void OnDocumentsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            foreach (ModSimViewModel document in e.OldItems ?? System.Array.Empty<ModSimViewModel>())
                document.PropertyChanged -= OnDocumentPropertyChanged;

            foreach (ModSimViewModel document in e.NewItems ?? System.Array.Empty<ModSimViewModel>())
                document.PropertyChanged += OnDocumentPropertyChanged;

            RebuildWindowListMenu();
        }

        private void OnDocumentPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName is nameof(ModSimViewModel.DocumentName) or nameof(ModSimViewModel.IsActiveDocument))
                RebuildWindowListMenu();
        }

        private void RebuildWindowListMenu()
        {
            WindowListMenu.Items.Clear();
            for (int i = 0; i < _shell.Documents.Count; i++)
            {
                ModSimViewModel document = _shell.Documents[i];
                WindowListMenu.Items.Add(new MenuItem
                {
                    Header = (i + 1) + " " + document.DocumentName,
                    ToggleType = MenuItemToggleType.Radio,
                    IsChecked = ReferenceEquals(document, _shell.ActiveDocument),
                    Command = _shell.ActivateDocumentCommand,
                    CommandParameter = document,
                });
            }
        }

        private void OnDocumentTitlePressed(object? sender, PointerPressedEventArgs e)
        {
            if (sender is Control { DataContext: ModSimViewModel document })
                _shell.ActiveDocument = document;
        }

        private void OnDocumentCloseClick(object? sender, RoutedEventArgs e)
        {
            if (sender is not Control { DataContext: ModSimViewModel document }) return;
            _shell.CloseDocument(document);
        }

        private void OnWindowClosing(object? sender, CancelEventArgs e)
        {
            // The slave server outlives documents but not the window: stop it on exit.
            if (e.Cancel) return;
            if (_shell.IsRunning) _ = _shell.StopServerAsync();
        }

        // ── Connection (server side) ────────────────────────────────────

        private async void OnConnectTcpServer(object? sender, RoutedEventArgs e)
        {
            if (_shell.IsRunning) return;

            SelectServicePortWindow dialog = new SelectServicePortWindow();
            await dialog.ShowDialog(this);

            if (dialog.Confirmed)
            {
                bool started = await _shell.StartServerAsync(dialog.Port);
                RebuildWindowListMenu();
                if (!started)
                {
                    // Keep the failure visible instead of pretending the server is up.
                    await ShowMessage(ClassicText.ModSimTitle, _shell.StatusText);
                }
            }
        }

        private void OnStatus(object? sender, RoutedEventArgs e)
        {
            // Reference:
            // Connection ▸ Status opens `Connection Status Counters` — counters only, no wording.
            ConnectionStatusCountersWindow dialog = new(new ConnectionStatusCountersViewModel(_shell.Engine));
            dialog.ShowDialog(this);
        }

        private Task ShowMessage(string title, string message)
        {
            Window box = new()
            {
                Title = title,
                Width = 380,
                Height = 150,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                CanResize = false,
                Content = new TextBlock
                {
                    Text = message,
                    Margin = new Avalonia.Thickness(16),
                    TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                },
            };
            return box.ShowDialog(this);
        }

        // ── File ▸ Open / Save / Save As ────────────────────────────────

        private async void OnFileOpen(object? sender, RoutedEventArgs e)
        {
            IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = MenuConstants.FileOpen,
                AllowMultiple = false,
                FileTypeFilter = [SimFileType()],
            });
            if (files.Count == 0) return;

            try
            {
                string path = files[0].Path.LocalPath;
                ScanDocumentState state = DocumentFile.Load(path);
                ModSimViewModel document = _shell.NewDocumentCore();
                document.ApplyDocumentState(state);
                document.DocumentName = state.Name;
                _documentPaths[document] = path;
            }
            catch (Exception ex)
            {
                await ShowMessage("Open failed", ex.Message);
            }
        }

        private async void OnFileSave(object? sender, RoutedEventArgs e)
        {
            if (Active is not { } document) return;
            if (!_documentPaths.TryGetValue(document, out string? path))
            {
                await SaveDocumentAsAsync(document);
                return;
            }

            try
            {
                DocumentFile.Save(path, document.ToDocumentState());
            }
            catch (Exception ex)
            {
                await ShowMessage("Save failed", ex.Message);
            }
        }

        private async void OnFileSaveAs(object? sender, RoutedEventArgs e)
        {
            if (Active is { } document) await SaveDocumentAsAsync(document);
        }

        private async Task SaveDocumentAsAsync(ModSimViewModel document)
        {
            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
            {
                Title = MenuConstants.FileSaveAs,
                SuggestedFileName = document.DocumentName,
                DefaultExtension = "modsim",
                FileTypeChoices = [SimFileType()],
            });
            if (file is null) return;

            try
            {
                string path = file.Path.LocalPath;
                DocumentFile.Save(path, document.ToDocumentState());
                _documentPaths[document] = path;
            }
            catch (Exception ex)
            {
                await ShowMessage("Save failed", ex.Message);
            }
        }

        private static Avalonia.Platform.Storage.FilePickerFileType SimFileType() => new("ModSim document")
        {
            Patterns = ["*" + DocumentFile.SimExtension],
        };

        private void OnExit(object? sender, RoutedEventArgs e) => Close();

        // ── File ▸ Print Preview（参考件 doc-only：ModSim32 有、ModScan32 没有）──

        private async void OnPrintPreview(object? sender, RoutedEventArgs e)
        {
            if (Active is not { } document) return;

            PrintPreviewWindow preview = new(document.RenderPrintPreviewText());
            await preview.ShowDialog(this);
        }

        // ── File ▸ Print / Print Setup ────────────────────────────────

        private async void OnPrint(object? sender, RoutedEventArgs e) =>
            await _shell.PrintActiveDocumentAsync();

        // 参考件 File ▸ Print Setup 打开 OS 通用「打印设置」（无输出路径字段）；复刻的
        // 打印面是文本快照、headless 无 OS 打印对话框，故不另造自定义窗口 —— 菜单项保持
        // 启用，点击不弹窗（docs/modscansim-parity.md A19 差异记账）。
        private void OnPrintSetup(object? sender, RoutedEventArgs e)
        {
        }

        private async Task<string?> PickPrintFileAsync(string suggestedName)
        {
            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
            {
                Title = MenuConstants.FilePrint,
                SuggestedFileName = suggestedName,
                DefaultExtension = "txt",
                FileTypeChoices =
                [
                    new Avalonia.Platform.Storage.FilePickerFileType("Text snapshot")
                    {
                        Patterns = ["*.txt"],
                    },
                ],
            });

            return file?.Path.LocalPath;
        }

        // ── File ▸ Save / Restore Test Config ────────────────────────────

        private async void OnSaveTestConfig(object? sender, RoutedEventArgs e)
        {
            bool saved = await _shell.SaveTestConfigAsync();
            if (!saved && _shell.LastTestConfigError is not null)
                await ShowMessage(MenuConstants.TestConfigSaveFailedTitle, _shell.LastTestConfigError);
        }

        private async void OnRestoreTestConfig(object? sender, RoutedEventArgs e)
        {
            bool restored = await _shell.RestoreTestConfigAsync();
            if (!restored && _shell.LastTestConfigError is not null)
                await ShowMessage(MenuConstants.TestConfigRestoreFailedTitle, _shell.LastTestConfigError);
        }

        private async Task<string?> PickSaveTestConfigAsync(string suggestedName)
        {
            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
            {
                Title = MenuConstants.TestConfigDialogTitle,
                SuggestedFileName = suggestedName,
                DefaultExtension = "modsimtest",
                FileTypeChoices = [TestConfigFileType()],
            });
            return file?.Path.LocalPath;
        }

        private async Task<string?> PickOpenTestConfigAsync()
        {
            IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = MenuConstants.TestConfigDialogTitle,
                AllowMultiple = false,
                FileTypeFilter = [TestConfigFileType()],
            });
            return files.Count == 0 ? null : files[0].Path.LocalPath;
        }

        private static Avalonia.Platform.Storage.FilePickerFileType TestConfigFileType() => new("ModSim test configuration")
        {
            Patterns = ["*" + TestConfigFile.Extension],
        };

        // ── Help ▸ Help Topics / About ──────────────────────────────────

        /// <summary>
        ///     ModSim Help ▸ Topics — 参考件实测：
        ///     本机（无 WinHelp 引擎）不打开帮助窗口，而是弹一个 `Failed to launch help.` 消息框
        ///     （标题 `ModSim32`，单按钮确定）。
        /// </summary>
        private void OnHelpTopics(object? sender, RoutedEventArgs e)
        {
            HelpLaunchFailedWindow dialog = new();
            dialog.ShowDialog(this);
        }

        /// <summary>Help ▸ About Modsim32... — verbatim §4.4 content lines (ModSim version inferred).</summary>
        private void OnAbout(object? sender, RoutedEventArgs e)
        {
            AboutWindow about = new();
            about.ShowDialog(this);
        }
    }
}
