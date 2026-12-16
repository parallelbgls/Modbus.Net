using ModCommon.Services;

namespace ModCommon.Models
{
    /// <summary>
    ///     View ▸ Config 的外观设置（Background / Foreground / Status 三个颜色 + 字体）。
    ///     默认值取参考件实测：
    ///     Background <c>#C0C0C0</c> / Foreground <c>#000000</c> / Status <c>#FF0000</c>，Font <c>Courier</c> 10（Win32 点）。
    ///     🔴 Avalonia 的 FontSize 是 DIP 像素：Win32 10 pt ≈ 10×96/72 = 13.333 px，故默认存
    ///     <c>Courier New</c> + <c>13.333</c>；实测 headless 下 "Courier"（无 New）会落到 0.52 字宽的
    ///     回退字体（10 → 5.21 px、13.333 → 6.93 px），而 "Courier New" 13.333 → 8.0 px，正好对上
    ///     参考件像素栅格（<c>UiStandard.CharPitch = 8</c>，见 ModScanWindowStandardTests）。
    ///     全部可改并持久化到 settings.json（旧文件里已写明的值原样保留）。
    /// </summary>
    public sealed class DisplayAppearance
    {
        public const string DefaultBackgroundColor = "#C0C0C0";
        public const string DefaultForegroundColor = "#000000";
        public const string DefaultStatusColor = "#FF0000";
        public const string DefaultFontFamily = "Courier New";
        public const double DefaultFontSize = 13.333;

        public string BackgroundColor { get; set; } = DefaultBackgroundColor;

        public string ForegroundColor { get; set; } = DefaultForegroundColor;

        public string StatusColor { get; set; } = DefaultStatusColor;

        public string FontFamily { get; set; } = DefaultFontFamily;

        public double FontSize { get; set; } = DefaultFontSize;

        /// <summary>Value copy (settings / shell / documents never share the instance).</summary>
        public DisplayAppearance Clone() => (DisplayAppearance)MemberwiseClone();

        /// <summary>Return a copy with invalid colors / font values replaced by the neutral defaults.</summary>
        public DisplayAppearance Normalized()
        {
            DisplayAppearance copy = Clone();
            copy.BackgroundColor = ColorHex.NormalizeOrFallback(copy.BackgroundColor, DefaultBackgroundColor);
            copy.ForegroundColor = ColorHex.NormalizeOrFallback(copy.ForegroundColor, DefaultForegroundColor);
            copy.StatusColor = ColorHex.NormalizeOrFallback(copy.StatusColor, DefaultStatusColor);
            if (string.IsNullOrWhiteSpace(copy.FontFamily)) copy.FontFamily = DefaultFontFamily;
            copy.FontFamily = copy.FontFamily.Trim();
            if (!double.IsFinite(copy.FontSize) || copy.FontSize <= 0) copy.FontSize = DefaultFontSize;
            return copy;
        }
    }
}
