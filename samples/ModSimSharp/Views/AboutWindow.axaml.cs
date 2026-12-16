using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ModSimSharp.Views
{
    /// <summary>Help ▸ About Modsim32... — §4.4 content lines; ModSim version line is inferred.</summary>
    public partial class AboutWindow : Window
    {
        public AboutWindow()
        {
            InitializeComponent();
        }

        private void OnOk(object? sender, RoutedEventArgs e) => Close();
    }
}
