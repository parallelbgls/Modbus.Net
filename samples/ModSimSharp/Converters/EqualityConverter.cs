using System.Globalization;
using Avalonia.Data.Converters;

namespace ModSimSharp.Converters
{
    /// <summary>
    ///     Compares a bound value's string form with the converter parameter.
    ///     Used for the radio marks on the enum-driven Display menu items.
    ///     Mirrors ModScanSharp.Converters.EqualityConverter (the two sample apps do
    ///     not reference each other, so each keeps its own copy).
    /// </summary>
    public class EqualityConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value?.ToString() == parameter as string;

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            // Only meaningful when checked (radio group unchecks the rest itself).
            if (value is true && parameter is string name && targetType.IsEnum)
            {
                foreach (object? candidate in Enum.GetValues(targetType))
                    if (candidate.ToString() == name)
                        return candidate;
            }

            return Avalonia.Data.BindingOperations.DoNothing;
        }
    }
}
