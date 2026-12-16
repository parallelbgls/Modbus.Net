using Avalonia.Controls;
using Avalonia.Input;
using ModCommon.ViewModels;
using ModScanSharp.ViewModels;

namespace ModScanSharp.Views
{
    /// <summary>
    ///     One MDI child document: the poll-definition panel and the data / traffic area.
    ///     Its DataContext is a <see cref="ModScanViewModel"/> owned by
    ///     <see cref="ModScanShellViewModel"/>, so every window keeps its own engine,
    ///     poll definition, display state and counters.
    /// </summary>
    public partial class ModScanDocumentView : UserControl
    {
        public ModScanDocumentView()
        {
            InitializeComponent();
        }

        /// <summary>
        ///     A4: double-clicking a data cell opens the classic Write Register dialog;
        ///     Update commits the write through the document's own engine.
        /// </summary>
        private async void OnPointDoubleTapped(object? sender, TappedEventArgs e)
        {
            if (DataContext is not ModScanViewModel vm) return;
            if (sender is not Control { DataContext: DataPointViewModel point }) return;
            if (!vm.IsConnected) return;

            WriteRegisterDialogViewModel dialogVm = vm.CreateWriteDialog(point);
            WriteRegisterWindow dialog = new WriteRegisterWindow(dialogVm);
            Window? owner = TopLevel.GetTopLevel(this) as Window;
            if (owner is null) return;

            await dialog.ShowDialog(owner);

            if (dialogVm.Updated)
                await vm.ApplyWriteDialogAsync(dialogVm);
        }
    }
}
