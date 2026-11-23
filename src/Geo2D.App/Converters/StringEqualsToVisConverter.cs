using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Geo2D.App.Converters;

/// <summary>字符串相等则 Visible，否则 Collapsed。ConverterParameter 为期望值。</summary>
public sealed class StringEqualsToVisConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var got = value?.ToString() ?? "";
        var want = parameter?.ToString() ?? "";
        return string.Equals(got, want, StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
