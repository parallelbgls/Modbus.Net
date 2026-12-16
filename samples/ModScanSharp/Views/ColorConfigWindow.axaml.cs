using Avalonia.Controls;
using Avalonia.Interactivity;
using ModScanSharp.ViewModels;

namespace ModScanSharp.Views
{
    /// <summary>
    ///     View ▸ Config ▸ Colors ▸ Background / Foreground / Status 的最小颜色输入框。
    ///     参考件对话框形态未取证：只接受 #RRGGBB（或 RRGGBB），OK 前做格式校验。
    /// </summary>
    public partial class ColorConfigWindow : Window
    {
        public ColorConfigWindow()
            : this("Color", "#000000")
        {
        }

        public ColorConfigWindow(string title, string initialHex)
            : this(new ColorConfigDialogViewModel(title, initialHex))
        {
        }

        public ColorConfigWindow(ColorConfigDialogViewModel viewModel)
        {
            ArgumentNullException.ThrowIfNull(viewModel);
            InitializeComponent();
            DataContext = viewModel;
            ViewModel = viewModel;
        }

        public ColorConfigDialogViewModel ViewModel { get; }

        public bool Confirmed { get; private set; }

        /// <summary>Normalized #RRGGBB accepted by OK (null until Confirmed).</summary>
        public string? ResultColor { get; private set; }

        private void OnOk(object? sender, RoutedEventArgs e)
        {
            if (!ViewModel.TryGetNormalized(out string normalized)) return;
            ResultColor = normalized;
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
