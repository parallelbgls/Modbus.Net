using Avalonia.Controls;
using Avalonia.Interactivity;
using ModbusTool.Master.ViewModels;

namespace ModbusTool.Master.Views
{

    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
        }

        private void OnCloseTabClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.DataContext is DataTabViewModel tab)
            {
                if (DataContext is MasterViewModel viewModel)
                {
                    viewModel.CloseTabCommand.Execute(tab);
                }
            }
        }
    }
}
