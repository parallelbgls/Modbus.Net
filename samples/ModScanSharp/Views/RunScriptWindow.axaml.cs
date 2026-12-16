using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ModScanSharp.ViewModels;

namespace ModScanSharp.Views
{
    /// <summary>
    ///     Setup ▸ Extended ▸ Run Script 对话框：脚本/日志路径（选择器可注入，headless 测试不弹真文件框）、
    ///     单步 / 全跑 / 循环（打开循环特性小对话框）/ 关闭。
    /// </summary>
    public partial class RunScriptWindow : Window
    {
        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public RunScriptWindow()
            : this(new RunScriptDialogViewModel())
        {
        }

        public RunScriptWindow(RunScriptDialogViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            ViewModel = viewModel;
        }

        public RunScriptDialogViewModel ViewModel { get; }

        /// <summary>脚本文件选择器（测试注入）；null = 用 StorageProvider 的打开对话框。</summary>
        public Func<Task<string?>>? ScriptFilePicker { get; set; }

        /// <summary>日志文件选择器（测试注入）；null = 用 StorageProvider 的保存对话框。</summary>
        public Func<Task<string?>>? LogFilePicker { get; set; }

        private async void OnBrowseScript(object? sender, RoutedEventArgs e)
        {
            string? path = ScriptFilePicker is not null ? await ScriptFilePicker() : await PickScriptFileAsync();
            if (path is null) return;

            ViewModel.LoadScript(path);
        }

        private async void OnBrowseLog(object? sender, RoutedEventArgs e)
        {
            string? path = LogFilePicker is not null ? await LogFilePicker() : await PickLogFileAsync();
            if (path is null) return;

            ViewModel.LogPath = path;
        }

        private async void OnRun(object? sender, RoutedEventArgs e) => await ViewModel.RunAllAsync();

        private async void OnStep(object? sender, RoutedEventArgs e) => await ViewModel.StepAsync();

        private async void OnLoop(object? sender, RoutedEventArgs e)
        {
            LoopDialogWindow dialog = new(new LoopDialogViewModel());
            await dialog.ShowDialog(this);
            if (!dialog.Confirmed) return;

            await ViewModel.RunLoopAsync(dialog.Iterations, dialog.DelayMs);
        }

        private void OnClose(object? sender, RoutedEventArgs e) => Close();

        private async Task<string?> PickScriptFileAsync()
        {
            IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = ModCommon.Services.MenuConstants.ExtendedRunScript,
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new Avalonia.Platform.Storage.FilePickerFileType("ModScan script")
                    {
                        Patterns = ["*.csv", "*.txt"],
                    },
                ],
            });

            return files.Count == 0 ? null : files[0].Path.LocalPath;
        }

        private async Task<string?> PickLogFileAsync()
        {
            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
            {
                Title = ModCommon.Services.MenuConstants.RunScriptLogFileLabel,
                SuggestedFileName = "scriptlog",
                DefaultExtension = "txt",
            });

            return file?.Path.LocalPath;
        }
    }
}
