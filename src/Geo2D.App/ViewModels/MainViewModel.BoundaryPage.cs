using System.Collections.ObjectModel;
using System.Windows.Threading;
using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

public partial class MainViewModel
{
    /// <summary>约束窗才显示铰接/无转动下拉。其它类型有自己的窗口，不把类型名画出来。</summary>
    public bool ShowConstraintTypePicker =>
        string.Equals(BoundDialogMode, "constraint", StringComparison.OrdinalIgnoreCase);

    /// <summary>线弹性窗脚注。独立窗口里说明始终可见，这个标志留给测试核对当前模式。</summary>
    public bool ShowLineSpringNote =>
        string.Equals(BoundDialogMode, "line_spring", StringComparison.OrdinalIgnoreCase);

    /// <summary>随当前边界窗限制的目标类型。集合实例保持不变，避免下拉在换窗时把选中项写丢。</summary>
    public ObservableCollection<BoundTargetKindChoice> PageTargetKindChoices { get; } = new();

    /// <summary>树上这条力学边界该打开哪一扇窗。</summary>
    internal static string DialogModeOf(ConstraintModel row)
    {
        var t = (row.Type ?? "").Trim().ToLowerInvariant();
        return t switch
        {
            "disp" or "displacement" => "disp",
            "spring" => "spring",
            "line_spring" => "line_spring",
            _ => "constraint",
        };
    }

    /// <summary>新建草稿的默认名称键。线弹性、节点弹簧和强制位移不沿用「约束-n」。</summary>
    internal static string NewConstraintNameKey(string type) => type switch
    {
        "line_spring" => "Bound.LineSpring.DefaultName",
        "spring" => "Bound.NodeSpring.DefaultName",
        "disp" or "displacement" => "Bound.Disp.DefaultName",
        _ => "Bound.DefaultName",
    };

    /// <summary>新建时强制的目标种类。空表示沿用当前种类。</summary>
    internal static string? ForcedTargetKind(string mode) => mode switch
    {
        "line_spring" => "line",
        "spring" => "vertex",
        _ => null,
    };

    /// <summary>按当前窗重填目标类型，并在条目就位后把选中值写回去。</summary>
    void RefreshPageTargetKindChoices()
    {
        var keep = BoundTargetKind;
        var was = _syncingBoundTarget;
        _syncingBoundTarget = true;
        try
        {
            PageTargetKindChoices.Clear();
            foreach (var id in PageTargetKindIds())
            {
                var src = BoundTargetKindChoices.FirstOrDefault(c =>
                    string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
                if (src != null)
                    PageTargetKindChoices.Add(new BoundTargetKindChoice(src.Id, src.Label));
            }
            if (string.IsNullOrEmpty(keep) || !PageTargetKindChoices.Any(c =>
                    string.Equals(c.Id, keep, StringComparison.OrdinalIgnoreCase)))
                keep = PageTargetKindChoices.FirstOrDefault()?.Id ?? keep;
            if (!string.IsNullOrEmpty(keep))
                BoundTargetKind = keep;
        }
        finally { _syncingBoundTarget = was; }
        // 清空 ItemsSource 时组合框会把选中显示丢掉，同一次调用里写回 SelectedValue 来不及画上。
        var disp = System.Windows.Application.Current?.Dispatcher;
        if (disp == null || string.IsNullOrEmpty(keep)) return;
        var shown = keep;
        var gen = ++_boundTargetSyncGen;
        disp.BeginInvoke(DispatcherPriority.Loaded, () => PushBoundTargetKind(shown, gen));
    }

    private int _boundTargetSyncGen;

    /// <summary>强制组合框按当前 Id 重选，不改目标几何。</summary>
    void PushBoundTargetKind(string kind, int gen)
    {
        if (gen != _boundTargetSyncGen || string.IsNullOrEmpty(kind)) return;
        if (!PageTargetKindChoices.Any(c => string.Equals(c.Id, kind, StringComparison.OrdinalIgnoreCase)))
            return;
        _syncingBoundTarget = true;
        try
        {
            BoundTargetKind = "";
            BoundTargetKind = kind;
        }
        finally { _syncingBoundTarget = false; }
    }

    IEnumerable<string> PageTargetKindIds()
    {
        var mode = (BoundDialogMode ?? "").Trim().ToLowerInvariant();
        if (mode == "line_spring")
            return new[] { "line" };
        if (mode == "spring")
        {
            var edgeSpring = SelectedConstraint != null
                && string.Equals(SelectedConstraint.Type, "spring", StringComparison.OrdinalIgnoreCase)
                && string.Equals(BoundaryLoadService.InferTargetKind(SelectedConstraint.Target), "line", StringComparison.OrdinalIgnoreCase);
            return edgeSpring ? new[] { "line" } : new[] { "vertex", "node" };
        }
        return new[] { "vertex", "node", "line" };
    }

    /// <summary>节点弹簧 Kx（N/m），直接对应库存。</summary>
    public string BoundNodeKx
    {
        get => SelectedConstraint?.Kx is double k ? NumericText.Fmt(k) : "";
        set => SetNodeSpring(value, horizontal: true);
    }

    /// <summary>节点弹簧 Ky（N/m）。</summary>
    public string BoundNodeKy
    {
        get => SelectedConstraint?.Ky is double k ? NumericText.Fmt(k) : "";
        set => SetNodeSpring(value, horizontal: false);
    }

    /// <summary>线弹性水平基床系数，界面 kN/m³，库存 N/m³。</summary>
    public string BoundLineKh
    {
        get => SiUnit.ToKpa(SelectedConstraint?.Kx);
        set => SetLineSpring(value, horizontal: true);
    }

    /// <summary>线弹性竖向基床系数，界面 kN/m³，库存 N/m³。</summary>
    public string BoundLineKv
    {
        get => SiUnit.ToKpa(SelectedConstraint?.Ky);
        set => SetLineSpring(value, horizontal: false);
    }

    void SetNodeSpring(string? text, bool horizontal)
    {
        if (SelectedConstraint == null) return;
        double? v = null;
        if (!string.IsNullOrWhiteSpace(text))
        {
            if (!NumericText.TryParse(text, out var n)) return;
            v = n;
        }
        if (horizontal) SelectedConstraint.Kx = v;
        else SelectedConstraint.Ky = v;
    }

    void SetLineSpring(string? text, bool horizontal)
    {
        if (SelectedConstraint == null) return;
        if (!SiUnit.TryKpa(text, out var si)) return;
        if (horizontal) SelectedConstraint.Kx = si;
        else SelectedConstraint.Ky = si;
    }

    void NotifyBoundaryPageChrome()
    {
        OnPropertyChanged(nameof(ShowConstraintTypePicker));
        OnPropertyChanged(nameof(ShowLineSpringNote));
        RefreshPageTargetKindChoices();
        OnPropertyChanged(nameof(BoundNodeKx));
        OnPropertyChanged(nameof(BoundNodeKy));
        OnPropertyChanged(nameof(BoundLineKh));
        OnPropertyChanged(nameof(BoundLineKv));
    }
}
