using System.Globalization;
using Avalonia.Data.Converters;

namespace ModScanSharp.Converters
{
    /// <summary>
    ///     Compares a bound value's string form with the converter parameter.
    ///     Used for radio/check marks on enum-driven menu items
    ///     (Setup ▸ Display Options). Two-way: converts back to the parameter's
    ///     enum value when the parameter names one.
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
