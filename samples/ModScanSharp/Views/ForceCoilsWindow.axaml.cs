using Avalonia.Controls;
using Avalonia.Interactivity;
using ModScanSharp.ViewModels;

namespace ModScanSharp.Views
{
    /// <summary>
    ///     Setup ▸ Extended ▸ Force Coils（FC15）第一级：`Slave Device:` / `Address:` /
    ///     `Number of Points:` + OK/Cancel（parity §4.5 实测控件表，ID 32785）。
    ///     OK 校验通过后打开第二级（逐线圈 ON/OFF 单选 + 滚动翻页）。
    /// </summary>
    public partial class ForceCoilsWindow : Window
    {
        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public ForceCoilsWindow()
            : this(new ForceCoilsDialogViewModel())
        {
        }

        public ForceCoilsWindow(ForceCoilsDialogViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            ViewModel = viewModel;
        }

        public ForceCoilsDialogViewModel ViewModel { get; }

        /// <summary>第二级 OK 且 FC15 已发上线路时为 true（第一级随之关闭）。</summary>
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
                // 非法输入：留在第一级，重选出错字段（同 Write Register 对话框的处置）。
                AddressBox.SelectAll();
                AddressBox.Focus();
                return;
            }

            ViewModel.BuildPoints();
            ForceCoilsValuesWindow values = new(ViewModel);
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
