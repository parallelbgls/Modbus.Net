using CommunityToolkit.Mvvm.ComponentModel;
using ModCommon.Models;

namespace ModScanSharp.ViewModels
{
    /// <summary>
    ///     View ▸ Config ▸ Colors ▸ Background / Foreground / Status 的对话框 VM。
    ///     参考件的颜色对话框形态与取值未取证 —— 这里是一个最小的 #RRGGBB 输入框，
    ///     只做格式校验，不发明预设调色板。
    /// </summary>
    public partial class ColorConfigDialogViewModel : ObservableObject
    {
        public ColorConfigDialogViewModel(string title, string initialHex)
        {
            Title = title;
            ColorHex = ModCommon.Services.ColorHex.NormalizeOrFallback(
                initialHex, DisplayAppearance.DefaultForegroundColor);
        }

        public ColorConfigDialogViewModel()
            : this("Color", DisplayAppearance.DefaultForegroundColor)
        {
        }

        public string Title { get; }

        [ObservableProperty]
        private string _colorHex;

        [ObservableProperty]
        private string _errorText = string.Empty;

        public bool HasError => ErrorText.Length > 0;

        partial void OnErrorTextChanged(string value) => OnPropertyChanged(nameof(HasError));

        /// <summary>Validate the current input and return the normalized #RRGGBB form.</summary>
        public bool TryGetNormalized(out string normalized)
        {
            if (ModCommon.Services.ColorHex.TryNormalize(ColorHex, out normalized))
            {
                ErrorText = string.Empty;
                return true;
            }

            ErrorText = "Enter a color as #RRGGBB";
            return false;
        }
    }

    /// <summary>View ▸ Config ▸ Font 的对话框 VM（字体名 + 字号，均为文本输入）。</summary>
    public partial class FontConfigDialogViewModel : ObservableObject
    {
        public FontConfigDialogViewModel(string family, double size)
        {
            FontFamilyText = family;
            FontSizeText = size.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        public FontConfigDialogViewModel()
            : this(DisplayAppearance.DefaultFontFamily, DisplayAppearance.DefaultFontSize)
        {
        }

        [ObservableProperty]
        private string _fontFamilyText;

        [ObservableProperty]
        private string _fontSizeText;

        [ObservableProperty]
        private string _errorText = string.Empty;

        public bool HasError => ErrorText.Length > 0;

        partial void OnErrorTextChanged(string value) => OnPropertyChanged(nameof(HasError));

        public bool TryGetResult(out string family, out double size)
        {
            family = (FontFamilyText ?? string.Empty).Trim();
            if (family.Length == 0)
            {
                size = 0;
                ErrorText = "Enter a font family";
                return false;
            }

            if (!double.TryParse(
                    FontSizeText,
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out size) || !double.IsFinite(size) || size <= 0)
            {
                size = 0;
                ErrorText = "Enter a positive font size";
                return false;
            }

            ErrorText = string.Empty;
            return true;
        }
    }

    /// <summary>File ▸ Print Setup 的对话框 VM：只保存文本快照的输出路径（无真实打印机）。</summary>
    public partial class PrintSetupDialogViewModel : ObservableObject
    {
        public PrintSetupDialogViewModel(string? outputPath)
        {
            OutputPath = outputPath ?? string.Empty;
        }

        public PrintSetupDialogViewModel()
            : this(null)
        {
        }

        [ObservableProperty]
        private string _outputPath;
    }
}
