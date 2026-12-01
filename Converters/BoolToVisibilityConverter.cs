using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace CinemaAPP.Converters
{
    /// <summary>
    /// Chuyển bool sang Visibility; truyền ConverterParameter="Invert" (hoặc "Inverse") để đảo ngược.
    /// </summary>
    public sealed class BoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            bool flag = value is bool b && b;
            if (parameter is string p &&
                (p.Equals("Invert", StringComparison.OrdinalIgnoreCase) ||
                 p.Equals("Inverse", StringComparison.OrdinalIgnoreCase)))
            {
                flag = !flag;
            }
            return flag ? Visibility.Visible : Visibility.Collapsed;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            bool visible = value is Visibility v && v == Visibility.Visible;
            if (parameter is string p &&
                (p.Equals("Invert", StringComparison.OrdinalIgnoreCase) ||
                 p.Equals("Inverse", StringComparison.OrdinalIgnoreCase)))
            {
                visible = !visible;
            }
            return visible;
        }
    }
}
