using System.Globalization;
using System.Windows.Data;
using Geo2D.App.Services;

namespace Geo2D.App.Converters;

/// <summary>DataGrid：绑定 Pa，显示/编辑 kPa。</summary>
public sealed class PaKpaConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null || value is string { Length: 0 }) return "";
        if (value is double d) return SiUnit.ToKpa(d);
        if (value is float f) return SiUnit.ToKpa(f);
        return value;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var s = value?.ToString();
        if (string.IsNullOrWhiteSpace(s) || NumericText.IsIncomplete(s)) return Binding.DoNothing;
        return SiUnit.TryKpaRequired(s, out var pa) ? pa : Binding.DoNothing;
    }
}
