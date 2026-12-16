using Avalonia.Controls;
using Avalonia.Interactivity;
using ModScanSharp.ViewModels;

namespace ModScanSharp.Views
{
    /// <summary>
    ///     Setup ▸ Extended ▸ User Msg：命令串输入 + Send + 结果编辑框（只读）+ Close。
    /// </summary>
    public partial class UserMsgWindow : Window
    {
        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public UserMsgWindow()
            : this(new UserMsgDialogViewModel())
        {
        }

        public UserMsgWindow(UserMsgDialogViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            ViewModel = viewModel;
        }

        public UserMsgDialogViewModel ViewModel { get; }

        private async void OnSend(object? sender, RoutedEventArgs e) => await ViewModel.SendAsync();

        private void OnClose(object? sender, RoutedEventArgs e) => Close();
    }
}
