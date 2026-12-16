using System.Globalization;
using Avalonia.Data.Converters;

namespace ModbusTool.Master.Converters
{

    public class IntEqualConverter : IValueConverter
    {
        public static readonly IntEqualConverter Instance = new();

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is int intValue && parameter is string paramStr && int.TryParse(paramStr, out int target))
            {
                return intValue == target;
            }

            return false;
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is true && parameter is string paramStr && int.TryParse(paramStr, out int target))
            {
                return target;
            }

            return Avalonia.Data.BindingOperations.DoNothing;
        }
    }
}
