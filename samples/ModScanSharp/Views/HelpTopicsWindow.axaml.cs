using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ModScanSharp.Views
{
    /// <summary>Help ▸ Help Topics — neutral local help placeholder（【推断】，见 MenuConstants）。</summary>
    public partial class HelpTopicsWindow : Window
    {
        public HelpTopicsWindow()
        {
            InitializeComponent();
        }

        private void OnOk(object? sender, RoutedEventArgs e) => Close();
    }
}
