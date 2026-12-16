using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ModSimSharp.Views
{
    /// <summary>ModSim Help ▸ Topics — `Failed to launch help.` message box (reference-evidenced).</summary>
    public partial class HelpLaunchFailedWindow : Window
    {
        public HelpLaunchFailedWindow()
        {
            InitializeComponent();
        }

        private void OnOk(object? sender, RoutedEventArgs e) => Close();
    }
}
