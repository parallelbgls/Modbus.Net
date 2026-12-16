using Avalonia.Controls;
using Avalonia.Interactivity;
using ModScanSharp.ViewModels;

namespace ModScanSharp.Views
{
    /// <summary>
    ///     File ▸ Print Setup: picks the text-snapshot destination because the replica's print
    ///     path never talks to a real printer (reference dialog layout not evidenced).
    /// </summary>
    public partial class PrintSetupWindow : Window
    {
        public PrintSetupWindow()
            : this(new PrintSetupDialogViewModel())
        {
        }

        public PrintSetupWindow(PrintSetupDialogViewModel viewModel)
        {
            ArgumentNullException.ThrowIfNull(viewModel);
            InitializeComponent();
            DataContext = viewModel;
            ViewModel = viewModel;
        }

        public PrintSetupDialogViewModel ViewModel { get; }

        public bool Confirmed { get; private set; }

        /// <summary>Commit the dialog (the OK button calls this).</summary>
        public void Accept()
        {
            Confirmed = true;
            Close();
        }

        private void OnOk(object? sender, RoutedEventArgs e) => Accept();

        private void OnCancel(object? sender, RoutedEventArgs e)
        {
            Confirmed = false;
            Close();
        }
    }
}
