using Avalonia.Controls;
using Avalonia.Interactivity;
using ModScanSharp.ViewModels;

namespace ModScanSharp.Views
{
    /// <summary>View ▸ Config ▸ Font 的最小字体名/字号输入框（参考件对话框形态未取证）。</summary>
    public partial class FontConfigWindow : Window
    {
        public FontConfigWindow()
            : this("Consolas", 14)
        {
        }

        public FontConfigWindow(string family, double size)
            : this(new FontConfigDialogViewModel(family, size))
        {
        }

        public FontConfigWindow(FontConfigDialogViewModel viewModel)
        {
            ArgumentNullException.ThrowIfNull(viewModel);
            InitializeComponent();
            DataContext = viewModel;
            ViewModel = viewModel;
        }

        public FontConfigDialogViewModel ViewModel { get; }

        public bool Confirmed { get; private set; }

        public string? ResultFamily { get; private set; }

        public double ResultSize { get; private set; }

        private void OnOk(object? sender, RoutedEventArgs e)
        {
            if (!ViewModel.TryGetResult(out string family, out double size)) return;
            ResultFamily = family;
            ResultSize = size;
            Confirmed = true;
            Close();
        }

        private void OnCancel(object? sender, RoutedEventArgs e)
        {
            Confirmed = false;
            Close();
        }
    }
}
