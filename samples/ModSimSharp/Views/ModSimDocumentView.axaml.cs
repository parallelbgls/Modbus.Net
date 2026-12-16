using Avalonia.Controls;
using Avalonia.Input;
using ModCommon.ViewModels;
using ModSimSharp.ViewModels;

namespace ModSimSharp.Views
{
    /// <summary>
    ///     One MDI child document of the slave window: config row + classic data area.
    ///     Its DataContext is a <see cref="ModSimViewModel"/> owned by
    ///     <see cref="ModSimShellViewModel"/>, which owns the single server.
    /// </summary>
    public partial class ModSimDocumentView : UserControl
    {
        public ModSimDocumentView()
        {
            InitializeComponent();
        }

        /// <summary>B6: double-click a cell opens the classic Write Register dialog.</summary>
        private async void OnPointDoubleTapped(object? sender, TappedEventArgs e)
        {
            if (DataContext is not ModSimViewModel vm) return;
            if (sender is not Control { DataContext: SimPointViewModel point }) return;

            int area = ModSimViewModel.PointTypeToArea(point.Area);
            WriteRegisterDialogViewModel dialogVm = vm.CreateWriteDialog(point, area);
            WriteRegisterWindow dialog = new WriteRegisterWindow(dialogVm);

            Window? owner = TopLevel.GetTopLevel(this) as Window;
            if (owner is null) return;

            await dialog.ShowDialog(owner);

            if (dialogVm.AutoSimulationRequested)
                vm.ToggleAutoSimulationCommand.Execute(null);
            else if (dialogVm.Updated)
                vm.ApplyWriteDialog(dialogVm);
        }
    }
}
