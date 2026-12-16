using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using ModScanSharp.ViewModels;

namespace ModScanSharp.Views
{
    /// <summary>
    ///     Force Coils 第二级：逐线圈 ON/OFF 单选 + 滚动条翻页（每次一屏 —— PageUp/PageDown
    ///     按一屏高度滚动，滚动条本身也按屏翻页）。OK 把位序列经 FC15 发上线路。
    /// </summary>
    public partial class ForceCoilsValuesWindow : Window
    {
        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public ForceCoilsValuesWindow()
            : this(new ForceCoilsDialogViewModel())
        {
        }

        public ForceCoilsValuesWindow(ForceCoilsDialogViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            ViewModel = viewModel;
        }

        public ForceCoilsDialogViewModel ViewModel { get; }

        /// <summary>FC15 已发上线路时为 true。</summary>
        public bool Confirmed { get; private set; }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.PageDown)
            {
                PageBy(1);
                e.Handled = true;
                return;
            }

            if (e.Key == Key.PageUp)
            {
                PageBy(-1);
                e.Handled = true;
                return;
            }

            base.OnKeyDown(e);
        }

        /// <summary>按一屏（viewport 高度）滚动；夹在 [0, extent - viewport] 之间。</summary>
        private void PageBy(int pages)
        {
            double viewport = CoilScroll.Viewport.Height;
            double max = Math.Max(0, CoilScroll.Extent.Height - viewport);
            double y = Math.Clamp(CoilScroll.Offset.Y + pages * viewport, 0, max);
            CoilScroll.Offset = new Vector(CoilScroll.Offset.X, y);
        }

        private async void OnOk(object? sender, RoutedEventArgs e)
        {
            if (!await ViewModel.ApplyAsync()) return;

            Confirmed = true;
            Close();
        }

        private void OnCancel(object? sender, RoutedEventArgs e) => Close();
    }
}
