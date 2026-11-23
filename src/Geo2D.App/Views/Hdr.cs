using System.Windows;
using System.Windows.Controls;
using Geo2D.App.Services;

namespace Geo2D.App.Views;

/// <summary>
/// 数据列标题。DataGridColumn 不在可视树上，DynamicResource 切换语言后不会刷新，
/// 因此用附加属性记住资源键，并在 <see cref="Loc.CultureChanged"/> 时重写 Header。
/// </summary>
public static class Hdr
{
    public static readonly DependencyProperty KeyProperty = DependencyProperty.RegisterAttached(
        "Key", typeof(string), typeof(Hdr), new PropertyMetadata(null, OnKeyChanged));

    private static readonly List<WeakReference<DataGridColumn>> Columns = new();

    static Hdr() => Loc.CultureChanged += RefreshAll;

    public static void SetKey(DependencyObject element, string value) => element.SetValue(KeyProperty, value);

    public static string? GetKey(DependencyObject element) => (string?)element.GetValue(KeyProperty);

    private static void OnKeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not DataGridColumn column || e.NewValue is not string key || key.Length == 0) return;
        column.Header = Loc.Get(key);
        Columns.Add(new WeakReference<DataGridColumn>(column));
    }

    private static void RefreshAll()
    {
        for (var i = Columns.Count - 1; i >= 0; i--)
        {
            if (!Columns[i].TryGetTarget(out var column))
            {
                Columns.RemoveAt(i);
                continue;
            }
            var key = GetKey(column);
            if (!string.IsNullOrEmpty(key)) column.Header = Loc.Get(key);
        }
    }
}
