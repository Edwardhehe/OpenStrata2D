using System.Windows;
using System.Windows.Input;
using Geo2D.App.ViewModels;

namespace Geo2D.App.Services;

/// <summary>
/// 全局 Ctrl+S：任意窗口/焦点下保存当前工程（与文件菜单「保存」同一命令）。
/// 用 Window 级 PreviewKeyDown 类处理，避免模型树/视口/工具窗子控件吞掉快捷键。
/// </summary>
public static class ProjectSaveHotkey
{
    private static bool _registered;

    public static void Register()
    {
        if (_registered) return;
        _registered = true;
        EventManager.RegisterClassHandler(
            typeof(Window),
            Keyboard.PreviewKeyDownEvent,
            new KeyEventHandler(OnWindowPreviewKeyDown),
            handledEventsToo: true);
    }

    /// <summary>供单测与窗口内联调用：是否为 Ctrl+S（不含 Ctrl+Shift+S / Alt）。</summary>
    public static bool IsSaveGesture(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key != Key.S) return false;
        var mods = Keyboard.Modifiers;
        return (mods & ModifierKeys.Control) == ModifierKeys.Control
            && (mods & ModifierKeys.Alt) == ModifierKeys.None
            && (mods & ModifierKeys.Shift) == ModifierKeys.None;
    }

    /// <summary>执行与菜单相同的 SaveProjectCommand；无工程时返回 false。</summary>
    public static bool TrySave()
    {
        if (Application.Current?.MainWindow?.DataContext is not MainViewModel vm)
            return false;
        if (!vm.IsProjectReady)
            return false;
        if (!vm.SaveProjectCommand.CanExecute(null))
            return false;
        vm.SaveProjectCommand.Execute(null);
        return true;
    }

    private static void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        if (!IsSaveGesture(e)) return;
        if (!TrySave()) return;
        e.Handled = true;
    }
}
