using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace ModbusTool.Master.Converters
{

    public class BoolToColorConverter : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is true ? Brushes.Red : Brushes.LimeGreen;
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
