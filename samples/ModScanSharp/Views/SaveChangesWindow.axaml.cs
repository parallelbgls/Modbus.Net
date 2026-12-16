using Avalonia.Controls;
using Avalonia.Interactivity;
using ModCommon.Services;

namespace ModScanSharp.Views
{
    /// <summary>
    ///     A9 (ModScan.m): classic exit confirmation — a message box titled
    ///     "ModScan32" asking "Save changes to ModSca1?" with Yes / No / Cancel.
    /// </summary>
    public partial class SaveChangesWindow : Window
    {
        /// <summary>Parameterless ctor for the Avalonia XAML runtime loader.</summary>
        public SaveChangesWindow()
            : this(ClassicText.ModScanChildTitle)
        {
        }

        public SaveChangesWindow(string childTitle)
        {
            InitializeComponent();
            Prompt = ClassicText.SaveChangesPrompt(childTitle);
            DataContext = this;
        }

        /// <summary>Exact prompt text shown in the box ("Save changes to ModSca1?").</summary>
        public string Prompt { get; }

        /// <summary>Which button closed the dialog.</summary>
        public SaveChoice Choice { get; private set; } = SaveChoice.Cancel;

        protected override void OnOpened(EventArgs e)
        {
            base.OnOpened(e);
            YesBtn.Focus();
        }

        private void OnYes(object? sender, RoutedEventArgs e)
        {
            Choice = SaveChoice.Yes;
            Close();
        }

        private void OnNo(object? sender, RoutedEventArgs e)
        {
            Choice = SaveChoice.No;
            Close();
        }

        private void OnCancel(object? sender, RoutedEventArgs e) => Close();
    }

    /// <summary>Outcome of the A9 exit confirmation dialog.</summary>
    public enum SaveChoice
    {
        Yes,
        No,
        Cancel,
    }
}
