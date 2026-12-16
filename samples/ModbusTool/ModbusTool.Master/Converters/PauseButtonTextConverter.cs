using System.Globalization;
using Avalonia.Data.Converters;

namespace ModbusTool.Master.Converters
{

    public class PauseButtonTextConverter : IValueConverter
    {
        public static readonly PauseButtonTextConverter Instance = new();

        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is true ? "Resume" : "Pause";
        }

        public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotImplementedException();
        }
    }
}
