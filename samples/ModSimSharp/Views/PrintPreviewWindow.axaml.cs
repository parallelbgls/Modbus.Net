using Avalonia.Controls;
using Avalonia.Interactivity;

namespace ModSimSharp.Views
{
    /// <summary>
    ///     ModSim File ▸ Print Preview（参考件实测）：
    ///     shows a read-only snapshot of the active document's current data window.
    /// </summary>
    public partial class PrintPreviewWindow : Window
    {
        public PrintPreviewWindow()
            : this(string.Empty)
        {
        }

        public PrintPreviewWindow(string previewText)
        {
            InitializeComponent();
            PreviewText = previewText;
            DataContext = this;
        }

        public string PreviewText { get; }

        private void OnClose(object? sender, RoutedEventArgs e) => Close();
    }
}
