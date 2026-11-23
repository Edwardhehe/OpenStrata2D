using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Geo2D.App.Services;

/// <summary>
/// Real-click helper: find visible Button / MenuItem / TabItem in the visual tree,
/// invoke via UI Automation (or Click routed event). Do not call ViewModel commands here.
/// </summary>
public static class UiClick
{
    public static string Norm(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Replace("_", "", StringComparison.Ordinal).Replace("&", "", StringComparison.Ordinal).Trim();
    }

    public static string ContentText(object? content)
    {
        return content switch
        {
            string s => Norm(s),
            TextBlock tb => Norm(tb.Text),
            AccessText at => Norm(at.Text),
            _ => Norm(content?.ToString()),
        };
    }

    public static bool TextMatch(string actual, string expect)
    {
        var a = Norm(actual);
        var e = Norm(expect);
        if (a.Length == 0 || e.Length == 0) return false;
        return a.Equals(e, StringComparison.OrdinalIgnoreCase)
               || a.Contains(e, StringComparison.OrdinalIgnoreCase)
               || e.Contains(a, StringComparison.OrdinalIgnoreCase);
    }

    public static IEnumerable<T> FindVisualChildren<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root == null) yield break;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var nested in FindVisualChildren<T>(child))
                yield return nested;
        }
    }

    public static Button? FindButton(DependencyObject root, string contentExpect, Func<Button, bool>? pred = null)
    {
        Button? fuzzy = null;
        var expect = Norm(contentExpect);
        foreach (var b in FindVisualChildren<Button>(root))
        {
            if (!b.IsVisible || b.Visibility != Visibility.Visible) continue;
            var actual = ContentText(b.Content);
            if (pred != null && !pred(b)) continue;
            // Prefer exact (after Norm) so expect "折线" does not hit short button "线".
            if (actual.Equals(expect, StringComparison.OrdinalIgnoreCase))
                return b;
            if (fuzzy == null && TextMatch(actual, contentExpect))
                fuzzy = b;
        }
        return fuzzy;
    }

    public static MenuItem? FindMenuItem(DependencyObject root, string headerExpect)
    {
        MenuItem? fuzzy = null;
        var expect = Norm(headerExpect);
        foreach (var m in FindVisualChildren<MenuItem>(root).Concat(FindLogicalChildren<MenuItem>(root)))
        {
            var actual = ContentText(m.Header);
            if (actual.Equals(expect, StringComparison.OrdinalIgnoreCase))
                return m;
            if (fuzzy == null && TextMatch(actual, headerExpect))
                fuzzy = m;
        }
        return fuzzy;
    }

    public static IEnumerable<T> FindLogicalChildren<T>(DependencyObject? root) where T : DependencyObject
    {
        if (root == null) yield break;
        foreach (var raw in LogicalTreeHelper.GetChildren(root))
        {
            if (raw is not DependencyObject child) continue;
            if (child is T tt) yield return tt;
            foreach (var nested in FindLogicalChildren<T>(child))
                yield return nested;
        }
    }

    public static TabItem? FindTabItem(DependencyObject root, string headerExpect)
    {
        foreach (var t in FindVisualChildren<TabItem>(root))
        {
            if (!TextMatch(ContentText(t.Header), headerExpect)) continue;
            return t;
        }
        return null;
    }

    public static string InvokeButton(Button btn)
    {
        if (!btn.IsVisible)
            return "FAIL: button not visible";
        btn.BringIntoView();
        btn.UpdateLayout();
        var peer = new ButtonAutomationPeer(btn);
        if (peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider inv)
        {
            inv.Invoke();
            return "UIA-Invoke";
        }
        btn.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, btn));
        return "RaiseEvent-Click";
    }

    public static string InvokeMenuItem(MenuItem item)
    {
        item.UpdateLayout();
        var peer = new MenuItemAutomationPeer(item);
        if (peer.GetPattern(PatternInterface.Invoke) is IInvokeProvider inv)
        {
            inv.Invoke();
            return "UIA-Invoke";
        }
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent, item));
        return "RaiseEvent-Click";
    }

    public static string SelectTab(TabItem tab)
    {
        tab.UpdateLayout();
        tab.IsSelected = true;
        tab.BringIntoView();
        var peer = FrameworkElementAutomationPeer.FromElement(tab)
                   ?? FrameworkElementAutomationPeer.CreatePeerForElement(tab);
        if (peer?.GetPattern(PatternInterface.SelectionItem) is ISelectionItemProvider sel)
        {
            sel.Select();
            return "UIA-Select+IsSelected";
        }
        return "IsSelected-visible-TabItem";
    }

    public static string ClickButtonByContent(DependencyObject root, string contentExpect)
    {
        var btn = FindButton(root, contentExpect);
        if (btn == null) return $"FAIL: button not found {contentExpect}";
        return InvokeButton(btn);
    }

    public static string ClickMenuByHeader(DependencyObject root, string headerExpect)
    {
        var mi = FindMenuItem(root, headerExpect);
        if (mi == null) return $"FAIL: menu not found {headerExpect}";
        if (mi.Parent is MenuItem parent)
            parent.IsSubmenuOpen = true;
        return InvokeMenuItem(mi);
    }

    public static string SelectTabByHeader(DependencyObject root, string headerExpect)
    {
        var tab = FindTabItem(root, headerExpect);
        if (tab == null) return $"FAIL: tab not found {headerExpect}";
        return SelectTab(tab);
    }

    public static Window? FindWindow<T>() where T : Window
        => Application.Current?.Windows.OfType<T>().FirstOrDefault(w => w.IsVisible)
           ?? Application.Current?.Windows.OfType<T>().FirstOrDefault();

    public static Window? FindOwned(Window owner, Func<Window, bool> pred)
        => Application.Current?.Windows.OfType<Window>().FirstOrDefault(w =>
            w.IsVisible && !ReferenceEquals(w, owner) && pred(w));
}
