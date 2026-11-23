using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Geo2D.App.Views;

/// <summary>RadioButton 与字符串 Mode 双向绑定（ConverterParameter = 目标值）。</summary>
public sealed class StringEqualsConverter : IValueConverter
{
    public static StringEqualsConverter Instance { get; } = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.Ordinal);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? (parameter?.ToString() ?? DependencyProperty.UnsetValue) : Binding.DoNothing;
}
