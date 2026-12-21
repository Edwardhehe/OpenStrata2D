using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Geo2D.App.Views;

/// <summary>true 折叠，false 显示。属性面板在没有下拉项时显示文本框。</summary>
public sealed class InverseBoolVisConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
