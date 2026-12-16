using System.Globalization;
using Avalonia.Data.Converters;

namespace ModbusTool.Master.Converters
{
    public class BoolToInverseConverter : IValueConverter
    {
        public static readonly BoolToInverseConverter Instance = new();

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is bool boolValue)
            {
                return !boolValue;
            }
            return true;
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            if (value is bool boolValue)
            {
                return !boolValue;
            }
            return true;
        }
    }
}
