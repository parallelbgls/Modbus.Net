using Avalonia.Controls;
using Avalonia.Interactivity;
using ModSimSharp.ViewModels;

namespace ModSimSharp.Views
{
    /// <summary>
    ///     ModSim Connection ▸ Status → `Connection Status Counters`: counts only, no wording
    /// </summary>
    public partial class ConnectionStatusCountersWindow : Window
    {
        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public ConnectionStatusCountersWindow()
            : this(new ConnectionStatusCountersViewModel(new ModCommon.Services.ModSimEngine()))
        {
        }

        public ConnectionStatusCountersWindow(ConnectionStatusCountersViewModel viewModel)
        {
            InitializeComponent();
            DataContext = viewModel;
            ViewModel = viewModel;
            Closed += (_, _) => viewModel.Dispose();
        }

        public ConnectionStatusCountersViewModel ViewModel { get; }

        private void OnCancel(object? sender, RoutedEventArgs e) => Close();
    }
}
