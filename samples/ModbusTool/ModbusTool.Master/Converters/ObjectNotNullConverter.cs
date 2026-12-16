using System.Globalization;
using Avalonia.Data.Converters;

namespace ModbusTool.Master.Converters
{

    public class ObjectNotNullConverter : IValueConverter
    {
        public static readonly ObjectNotNullConverter Instance = new();

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is not null;
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
