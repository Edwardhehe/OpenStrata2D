using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;

namespace Geo2D.App.Services;

/// <summary>
/// 默认按钮在 TextBox 失焦之前就会执行命令。回车时先把焦点文本写回绑定，
/// 避免界面显示新值、工程里仍是旧值。非有限数字不写回，并吃掉这次回车。
/// </summary>
public static class BindingCommit
{
    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        EventManager.RegisterClassHandler(
            typeof(Window),
            Keyboard.PreviewKeyDownEvent,
            new KeyEventHandler(OnPreviewKeyDown),
            handledEventsToo: false);
    }

    private static void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        if (e.Key is not (Key.Return or Key.Enter)) return;
        if (Keyboard.FocusedElement is not TextBox tb || tb.AcceptsReturn || tb.IsReadOnly) return;
        if (TryFlush(tb)) return;
        e.Handled = true;
        MessageBox.Show(Loc.Get("Err.BadNumber"), Loc.Get("App.Name"), MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>把文本框当前文本写回绑定。数值属性拒绝 NaN、无穷和非数字。</summary>
    public static bool TryFlush(TextBox tb)
    {
        var expr = BindingOperations.GetBindingExpression(tb, TextBox.TextProperty);
        if (expr == null) return true;
        if (IsNumeric(expr) && !string.IsNullOrWhiteSpace(tb.Text) && !NumericText.TryParse(tb.Text, out _))
            return false;
        expr.UpdateSource();
        return !expr.HasValidationError;
    }

    private static bool IsNumeric(BindingExpression expr)
    {
        var src = expr.ResolvedSource;
        var name = expr.ResolvedSourcePropertyName;
        if (src == null || string.IsNullOrEmpty(name)) return false;
        var prop = src.GetType().GetProperty(name);
        if (prop == null) return false;
        var t = Nullable.GetUnderlyingType(prop.PropertyType) ?? prop.PropertyType;
        return t == typeof(double);
    }
}
