using Avalonia.Controls;
using Avalonia.Interactivity;
using ModScanSharp.ViewModels;

namespace ModScanSharp.Views
{
    /// <summary>
    ///     `Display Definition` 对话框 —— Setup ▸ Data Definition 打开（ID 32792；parity §4.2）。
    /// </summary>
    /// <remarks>OK 把五项写回打开它的文档 VM（<see cref="DisplayDefinitionDialogViewModel.Commit" />），Cancel 什么都不写。</remarks>
    public partial class DisplayDefinitionWindow : Window
    {
        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public DisplayDefinitionWindow()
            : this(new DisplayDefinitionDialogViewModel())
        {
        }

        public DisplayDefinitionWindow(DisplayDefinitionDialogViewModel viewModel)
        {
            ArgumentNullException.ThrowIfNull(viewModel);

            InitializeComponent();
            DataContext = viewModel;
            ViewModel = viewModel;
        }

        public DisplayDefinitionDialogViewModel ViewModel { get; }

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
