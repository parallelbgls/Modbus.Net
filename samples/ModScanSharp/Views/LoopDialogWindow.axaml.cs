using Avalonia.Controls;
using Avalonia.Interactivity;
using ModScanSharp.ViewModels;

namespace ModScanSharp.Views
{
    /// <summary>Run Script 的循环特性小对话框：次数 + 轮间隔（字段为推断）。</summary>
    public partial class LoopDialogWindow : Window
    {
        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public LoopDialogWindow()
            : this(new LoopDialogViewModel())
        {
        }

        public LoopDialogWindow(LoopDialogViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            ViewModel = viewModel;
        }

        public LoopDialogViewModel ViewModel { get; }

        /// <summary>OK 且字段合法时为 true。</summary>
        public bool Confirmed { get; private set; }

        public int Iterations { get; private set; }

        public int DelayMs { get; private set; }

        private void OnOk(object? sender, RoutedEventArgs e)
        {
            if (!ViewModel.TryBuild(out int iterations, out int delayMs)) return;

            Iterations = iterations;
            DelayMs = delayMs;
            Confirmed = true;
            Close();
        }

        private void OnCancel(object? sender, RoutedEventArgs e) => Close();
    }
}
