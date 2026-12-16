using Avalonia.Controls;
using Avalonia.Interactivity;
using ModScanSharp.ViewModels;

namespace ModScanSharp.Views
{
    public partial class ConnectionDetailsWindow : Window
    {
        public ConnectionDetailsWindow()
        {
            InitializeComponent();
        }

        public bool Confirmed { get; private set; }

        private void OnOk(object? sender, RoutedEventArgs e)
        {
            Confirmed = true;
            Close();
        }

        private void OnCancel(object? sender, RoutedEventArgs e)
        {
            Confirmed = false;
            Close();
        }

        /// <summary>
        ///     Opens the second-level `Modbus Protocol Selections` dialog on the same document
        ///     (docs/modscansim-parity.md §4.6b). It is modal to this dialog, exactly like the
        ///     reference, and only the child's OK writes the five selections back.
        /// </summary>
        private async void OnProtocolSelections(object? sender, RoutedEventArgs e)
        {
            if (DataContext is not ModScanViewModel document) return;

            ProtocolSelectionsWindow dialog = new(new ProtocolSelectionsDialogViewModel(document));
            await dialog.ShowDialog(this);
        }
    }
}
