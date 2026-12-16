using Avalonia.Controls;
using Avalonia.Interactivity;
using ModScanSharp.ViewModels;

namespace ModScanSharp.Views
{
    /// <summary>
    ///     Setup ▸ Extended ▸ Preset Regs（FC16）第一级：`Slave Device:` / `Address:` /
    ///     `Number of Points:` + OK/Cancel（parity §4.5 帮助正文：两级对话框）。
    ///     OK 校验通过后打开第二级（逐寄存器输入 + To File / From File）。
    /// </summary>
    public partial class PresetRegsWindow : Window
    {
        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public PresetRegsWindow()
            : this(new PresetRegsDialogViewModel())
        {
        }

        public PresetRegsWindow(PresetRegsDialogViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            ViewModel = viewModel;
        }

        public PresetRegsDialogViewModel ViewModel { get; }

        /// <summary>第二级 OK 且 FC16 已发上线路时为 true（第一级随之关闭）。</summary>
        public bool Confirmed { get; private set; }

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            AddressBox.SelectAll();
            AddressBox.Focus();
        }

        private async void OnOk(object? sender, RoutedEventArgs e)
        {
            if (!ViewModel.TryBuildRequest(out _))
            {
                AddressBox.SelectAll();
                AddressBox.Focus();
                return;
            }

            ViewModel.BuildRegisters();
            PresetRegsValuesWindow values = new(ViewModel);
            await values.ShowDialog(this);
            if (values.Confirmed)
            {
                Confirmed = true;
                Close();
            }
        }

        private void OnCancel(object? sender, RoutedEventArgs e) => Close();
    }
}
