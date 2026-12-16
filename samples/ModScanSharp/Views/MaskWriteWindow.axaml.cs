using Avalonia.Controls;
using Avalonia.Interactivity;
using ModScanSharp.ViewModels;

namespace ModScanSharp.Views
{
    /// <summary>
    ///     Setup ▸ Extended ▸ Mask Write（FC22）：`Mask Write Register` 对话框
    ///     （parity §4.5 / maskwrite.tree.txt：Node: / Address: / AND Mask / OR Mask / Update / Cancel）。
    /// </summary>
    public partial class MaskWriteWindow : Window
    {
        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public MaskWriteWindow()
            : this(new MaskWriteDialogViewModel())
        {
        }

        public MaskWriteWindow(MaskWriteDialogViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            ViewModel = viewModel;
        }

        public MaskWriteDialogViewModel ViewModel { get; }

        /// <summary>Update 且 FC22 已发上线路时为 true。</summary>
        public bool Confirmed { get; private set; }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            AddressBox.SelectAll();
            AddressBox.Focus();
        }

        private async void OnUpdate(object? sender, RoutedEventArgs e)
        {
            if (!await ViewModel.ApplyAsync()) return;

            Confirmed = true;
            Close();
        }

        private void OnCancel(object? sender, RoutedEventArgs e) => Close();
    }
}
