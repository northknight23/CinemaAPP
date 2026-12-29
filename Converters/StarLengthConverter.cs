using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace CinemaAPP.Converters
{
    // Giữ nguyên trọng số theo tiền hoặc số ghế, không làm tròn sang phần trăm.
    public sealed class StarLengthConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            double weight = value switch
            {
                decimal amount => (double)amount,
                int count => count,
                _ => 0
            };
            return new GridLength(Math.Max(0, weight), GridUnitType.Star);
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}
