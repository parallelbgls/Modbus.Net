using System.Globalization;
using Avalonia.Data.Converters;

namespace ModScanSharp.Converters
{
    /// <summary>true → 0, false → 1 (for ComboBox SelectedIndex bindings).</summary>
    public class BoolToIntConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is true ? 0 : 1;

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is int i ? i == 0 : false;
    }
}
