using Avalonia.Controls;
using Avalonia.Interactivity;
using ModCommon.Models;
using ModCommon.ViewModels;

namespace ModScanSharp.Views
{
    /// <summary>
    ///     Classic "Write Register" dialog, shared by both windows:
    ///     ModScan (Node:/Address:/Value:) and ModSim (Address:/Value: +
    ///     Auto Simulation). All wording comes from ClassicText constants.
    /// </summary>
    public partial class WriteRegisterWindow : Window
    {
        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public WriteRegisterWindow()
            : this(new WriteRegisterDialogViewModel(
                node: 1, address: 1, initialValue: "0",
                pointType: PointType.HoldingRegister,
                format: DisplayFormat.Decimal, masterWrite: false))
        {
        }

        public WriteRegisterWindow(WriteRegisterDialogViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            ViewModel = viewModel;
        }

        public WriteRegisterDialogViewModel ViewModel { get; }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            // Classic behaviour: the Value: field opens selected so typing replaces it.
            ValueBox.SelectAll();
            ValueBox.Focus();
        }

        private void OnUpdate(object? sender, RoutedEventArgs e)
        {
            if (!ViewModel.TryBuildRequest(out _))
            {
                // Invalid input: stay open, reselect the offending field.
                ValueBox.SelectAll();
                ValueBox.Focus();
                return;
            }

            ViewModel.Updated = true;
            Close();
        }

        private void OnCancel(object? sender, RoutedEventArgs e) => Close();

        private void OnAutoSimulation(object? sender, RoutedEventArgs e)
        {
            ViewModel.AutoSimulationRequested = true;
            Close();
        }
    }
}
