using Avalonia.Controls;
using Avalonia.Interactivity;
using ModScanSharp.ViewModels;

namespace ModScanSharp.Views
{
    /// <summary>
    ///     `Modbus Protocol Selections` — the second-level dialog behind Connection Details ▸
    ///     `Protocol Selections...` (parity §4.6b, 一手取证, 363×335 #32770).
    /// </summary>
    /// <remarks>
    ///     OK 把五项写回打开它的文档 VM（<see cref="ProtocolSelectionsDialogViewModel.Commit" />），
    ///     Cancel 什么都不写。
    /// </remarks>
    public partial class ProtocolSelectionsWindow : Window
    {
        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public ProtocolSelectionsWindow()
            : this(new ProtocolSelectionsDialogViewModel())
        {
        }

        public ProtocolSelectionsWindow(ProtocolSelectionsDialogViewModel viewModel)
        {
            ArgumentNullException.ThrowIfNull(viewModel);

            InitializeComponent();
            DataContext = viewModel;
            ViewModel = viewModel;
        }

        public ProtocolSelectionsDialogViewModel ViewModel { get; }

        /// <summary>True when OK closed the dialog.</summary>
        public bool Confirmed { get; private set; }

        private void OnOk(object? sender, RoutedEventArgs e)
        {
            ViewModel.Commit();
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
