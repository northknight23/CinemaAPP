using System;
using System.Globalization;
using System.Windows.Data;
using CinemaAPP.Helpers;

namespace CinemaAPP.Converters
{
    /// <summary>
    /// Chuyển đường dẫn / tên file PosterPath sang ImageSource để Model không phụ thuộc WPF.
    /// </summary>
    public sealed class PosterConverter : IValueConverter
    {
        public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            return value is string path ? PosterLoader.Load(path) : null;
        }

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
