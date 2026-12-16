using Avalonia.Controls;
using Avalonia.Interactivity;
using ModbusTool.Slave.ViewModels;

namespace ModbusTool.Slave.Views
{

    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
        }

        private void OnCloseTabClick(object? sender, RoutedEventArgs e)
        {
            if (sender is Button button && button.DataContext is SlaveDataTabViewModel tab)
            {
                if (DataContext is SlaveViewModel viewModel)
                {
                    viewModel.CloseTabCommand.Execute(tab);
                }
            }
        }
    }
}
