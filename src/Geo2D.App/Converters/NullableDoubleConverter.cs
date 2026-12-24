using System.Globalization;
using System.Windows.Data;
using Geo2D.App.Services;

namespace Geo2D.App.Converters;

/// <summary>TextBox ↔ double?：空串=null（该向不限制）；不完整输入不写回。</summary>
public sealed class NullableDoubleConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null) return "";
        if (value is double d)
            return d.ToString(CultureInfo.InvariantCulture);
        return value.ToString() ?? "";
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var s = value?.ToString();
        if (string.IsNullOrWhiteSpace(s)) return null; // double? null = unconstrained
        if (NumericText.IsIncomplete(s)) return Binding.DoNothing;
        return NumericText.TryParse(s, out var v) ? v : Binding.DoNothing;
    }
}
