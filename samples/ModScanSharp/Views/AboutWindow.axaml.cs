using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ModScanSharp.Views
{
    /// <summary>Help ▸ About ModScan32... — verbatim About box (docs/modscansim-parity.md §4.4).</summary>
    public partial class AboutWindow : Window
    {
        public AboutWindow()
        {
            InitializeComponent();
        }

        private void OnOk(object? sender, RoutedEventArgs e) => Close();
    }
}
