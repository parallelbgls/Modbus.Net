using Avalonia.Controls;
using Avalonia.Interactivity;
using ModCommon.Services;

namespace ModSimSharp.Views
{
    /// <summary>
    ///     Classic "Select Service Port" dialog (ModSim.e). The Modbus/TCP service
    ///     port is chosen here (menu-triggered) instead of on the panel; default 502.
    ///     All wording comes from ClassicText constants.
    /// </summary>
    public partial class SelectServicePortWindow : Window
    {
        public SelectServicePortWindow()
        {
            InitializeComponent();
        }

        /// <summary>true when the user confirmed with a valid port.</summary>
        public bool Confirmed { get; private set; }

        /// <summary>The validated service port (default 502).</summary>
        public int Port { get; private set; } = 502;

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            PortBox.SelectAll();
            PortBox.Focus();
        }

        private void OnOk(object? sender, RoutedEventArgs e)
        {
            if (!ServicePortInput.TryParse(PortBox.Text ?? string.Empty, out int port))
            {
                // Invalid port: stay open and let the user fix it.
                PortBox.SelectAll();
                PortBox.Focus();
                return;
            }

            Port = port;
            Confirmed = true;
            Close();
        }

        private void OnCancel(object? sender, RoutedEventArgs e) => Close();
    }
}
