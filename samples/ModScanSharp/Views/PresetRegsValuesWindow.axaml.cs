using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using ModScanSharp.ViewModels;

namespace ModScanSharp.Views
{
    /// <summary>
    ///     Preset Regs 第二级：逐寄存器输入框 + 右侧 `To File` / `From File`（parity §4.5）。
    ///     两个文件按钮的路径来源做成可注入的 <see cref="ToFilePicker" /> / <see cref="FromFilePicker" />
    ///     （null 时用真文件对话框），这样 headless 测试能直接验证存盘/读回。
    /// </summary>
    public partial class PresetRegsValuesWindow : Window
    {
        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public PresetRegsValuesWindow()
            : this(new PresetRegsDialogViewModel())
        {
        }

        public PresetRegsValuesWindow(PresetRegsDialogViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            ViewModel = viewModel;
        }

        public PresetRegsDialogViewModel ViewModel { get; }

        /// <summary>FC16 已发上线路时为 true。</summary>
        public bool Confirmed { get; private set; }

        /// <summary>`To File` 的路径选择器（测试注入）；null = 用 StorageProvider 的保存对话框。</summary>
        public Func<Task<string?>>? ToFilePicker { get; set; }

        /// <summary>`From File` 的路径选择器（测试注入）；null = 用 StorageProvider 的打开对话框。</summary>
        public Func<Task<string?>>? FromFilePicker { get; set; }

        private async void OnToFile(object? sender, RoutedEventArgs e)
        {
            string? path = ToFilePicker is not null ? await ToFilePicker() : await PickSaveFileAsync();
            if (path is null) return;

            ViewModel.SaveToFile(path);
        }

        private async void OnFromFile(object? sender, RoutedEventArgs e)
        {
            string? path = FromFilePicker is not null ? await FromFilePicker() : await PickOpenFileAsync();
            if (path is null) return;

            ViewModel.LoadFromFile(path);
        }

        private async Task<string?> PickSaveFileAsync()
        {
            IStorageFile? file = await StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
            {
                Title = ModCommon.Services.MenuConstants.ToFileButton,
                SuggestedFileName = "presetregs.txt",
                DefaultExtension = "txt",
            });

            return file?.Path.LocalPath;
        }

        private async Task<string?> PickOpenFileAsync()
        {
            IReadOnlyList<IStorageFile> files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = ModCommon.Services.MenuConstants.FromFileButton,
                AllowMultiple = false,
            });

            return files.Count == 0 ? null : files[0].Path.LocalPath;
        }

        private async void OnOk(object? sender, RoutedEventArgs e)
        {
            if (!await ViewModel.ApplyAsync()) return;

            Confirmed = true;
            Close();
        }

        private void OnCancel(object? sender, RoutedEventArgs e) => Close();
    }
}
