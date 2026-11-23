using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>MIDAS 尺寸控制「线」方法（点/自定义后做）。</summary>
public enum SizeControlLineMethod
{
    /// <summary>分割长度 → SeedSize（均匀）。</summary>
    DivisionLength,
    /// <summary>数量 → SeedCount（均匀）。</summary>
    Count,
    /// <summary>线性梯度(长度) → 起/末尺寸近似为 SeedCount + SeedBias（几何公比）。</summary>
    LinearGradLength,
    /// <summary>线性梯度(比率) → SeedCount + SeedBias。</summary>
    LinearGradRatio,
    /// <summary>双曲正切：UI 有；网格脚本仅 Progression，Bump/tanh 分布未落库。</summary>
    Tanh
}

/// <summary>方法下拉项。</summary>
public sealed record SizeControlMethodChoice(SizeControlLineMethod Id, string Label);

/// <summary>
/// MIDAS 式「新建尺寸控制」对话框（仅线页签）。对接边播种 SeedCount/SeedSize/SeedBias；
/// 名称暂不落库；双曲正切无 Bump 脚本支持。底栏确定/取消/适用。
/// </summary>
public partial class SizeControlEditorViewModel : ObservableObject
{
    public string Title => Loc.Get("SizeCtrl.TitleNew");
    public IReadOnlyList<SizeControlMethodChoice> Methods { get; }

    [ObservableProperty] private SizeControlLineMethod _method = SizeControlLineMethod.DivisionLength;
    [ObservableProperty] private string _targetText = "";
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _sizeText = "1";
    [ObservableProperty] private string _countText = "10";
    [ObservableProperty] private string _startSizeText = "0.5";
    [ObservableProperty] private string _endSizeText = "2";
    [ObservableProperty] private string _ratioText = "1.2";
    [ObservableProperty] private string _tanhCoefText = "2";
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private string _gapHint = "";

    public bool Accepted { get; private set; }
    public event Action<bool>? CloseRequested;
    public event Action? ApplyRequested;
    /// <summary>请求在视口选线（不关窗）。</summary>
    public event Action? PickRequested;
    /// <summary>确定/适用前请主窗把视口当前线选写入 TargetEdgeIds。</summary>
    public event Action? SyncTargetsRequested;
    /// <summary>窗口关闭时清理主窗钩子。</summary>
    public event Action? WindowClosed;

    /// <summary>当前目标边 Id（由宿主在打开/选线后刷新）。</summary>
    public List<long> TargetEdgeIds { get; } = new();

    public bool ShowSize => Method == SizeControlLineMethod.DivisionLength;
    public bool ShowCount => Method is SizeControlLineMethod.Count or SizeControlLineMethod.LinearGradRatio or SizeControlLineMethod.Tanh;
    public bool ShowGradLength => Method == SizeControlLineMethod.LinearGradLength;
    public bool ShowRatio => Method == SizeControlLineMethod.LinearGradRatio;
    public bool ShowTanh => Method == SizeControlLineMethod.Tanh;

    public SizeControlEditorViewModel()
    {
        Methods =
        [
            new(SizeControlLineMethod.DivisionLength, Loc.Get("SizeCtrl.Method.DivLen")),
            new(SizeControlLineMethod.Count, Loc.Get("SizeCtrl.Method.Count")),
            new(SizeControlLineMethod.LinearGradLength, Loc.Get("SizeCtrl.Method.GradLen")),
            new(SizeControlLineMethod.LinearGradRatio, Loc.Get("SizeCtrl.Method.GradRatio")),
            new(SizeControlLineMethod.Tanh, Loc.Get("SizeCtrl.Method.Tanh"))
        ];
        Name = Loc.Get("SizeCtrl.DefaultName");
        RefreshGapHint();
        SetTargets(Array.Empty<long>());
    }

    public static SizeControlEditorViewModel Create() => new();

    public static bool ShouldCommit(bool? dialogResult, SizeControlEditorViewModel editor) =>
        dialogResult == true && editor.Accepted;

    public void SetTargets(IEnumerable<long> edgeIds)
    {
        TargetEdgeIds.Clear();
        TargetEdgeIds.AddRange(edgeIds.Distinct());
        TargetText = TargetEdgeIds.Count == 0
            ? Loc.Get("SizeCtrl.NoTarget")
            : Loc.Get("SizeCtrl.TargetN", TargetEdgeIds.Count, string.Join(",", TargetEdgeIds.Select(id => "E" + id)));
    }

    partial void OnMethodChanged(SizeControlLineMethod value)
    {
        OnPropertyChanged(nameof(ShowSize));
        OnPropertyChanged(nameof(ShowCount));
        OnPropertyChanged(nameof(ShowGradLength));
        OnPropertyChanged(nameof(ShowRatio));
        OnPropertyChanged(nameof(ShowTanh));
        RefreshGapHint();
    }

    void RefreshGapHint()
    {
        var parts = new List<string> { Loc.Get("SizeCtrl.Gap.Name") };
        if (Method == SizeControlLineMethod.LinearGradLength)
            parts.Add(Loc.Get("SizeCtrl.Gap.GradLen"));
        if (Method == SizeControlLineMethod.Tanh)
            parts.Add(Loc.Get("SizeCtrl.Gap.Tanh"));
        GapHint = string.Join(" ", parts);
    }

    static double? Num(string? s) =>
        NumericText.TryParse(s, out var v) ? v : null;

    /// <summary>
    /// 校验并导出可写入 MeshControlService.SetSeed 的参数。
    /// 线性梯度(长度)请用 TryExportGradLength；本方法对其返回 startSize 于 size、end/start 于 bias 仅作兼容，宿主应优先 GradLength。
    /// </summary>
    public bool TryExport(out int? count, out double? size, out double? bias, out string error)
    {
        count = null; size = null; bias = null; error = "";
        if (TargetEdgeIds.Count == 0) { error = Loc.Get("Draw.NeedLine"); return false; }

        switch (Method)
        {
            case SizeControlLineMethod.DivisionLength:
            {
                var sz = Num(SizeText);
                if (sz is not > 0) { error = Loc.Get("SizeCtrl.NeedSize"); return false; }
                size = sz; bias = 1;
                return true;
            }
            case SizeControlLineMethod.Count:
            {
                var c = Num(CountText);
                if (c is not >= 1) { error = Loc.Get("SizeCtrl.NeedCount"); return false; }
                count = (int)Math.Round(c.Value); bias = 1;
                return true;
            }
            case SizeControlLineMethod.LinearGradLength:
            {
                if (!TryExportGradLength(out var s0, out var s1, out error)) return false;
                size = s0; bias = s1 / s0;
                return true;
            }
            case SizeControlLineMethod.LinearGradRatio:
            {
                var c = Num(CountText); var r = Num(RatioText);
                if (c is not >= 1) { error = Loc.Get("SizeCtrl.NeedCount"); return false; }
                if (r is not > 0) { error = Loc.Get("SizeCtrl.NeedRatio"); return false; }
                count = (int)Math.Round(c.Value); bias = r;
                return true;
            }
            case SizeControlLineMethod.Tanh:
            {
                var c = Num(CountText);
                if (c is not >= 1) { error = Loc.Get("SizeCtrl.NeedCount"); return false; }
                _ = Num(TanhCoefText); // 系数仅 UI，不导出
                count = (int)Math.Round(c.Value); bias = 1;
                return true;
            }
            default:
                error = "unknown method"; return false;
        }
    }

    /// <summary>线性梯度(长度)的起/末尺寸。</summary>
    public bool TryExportGradLength(out double startSize, out double endSize, out string error)
    {
        startSize = 0; endSize = 0; error = "";
        if (TargetEdgeIds.Count == 0) { error = Loc.Get("Draw.NeedLine"); return false; }
        var s0 = Num(StartSizeText); var s1 = Num(EndSizeText);
        if (s0 is not > 0 || s1 is not > 0) { error = Loc.Get("SizeCtrl.NeedStartEnd"); return false; }
        startSize = s0.Value; endSize = s1.Value;
        return true;
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(false);

    [RelayCommand]
    private void Pick() => PickRequested?.Invoke();

    public void NotifyWindowClosed() => WindowClosed?.Invoke();

    [RelayCommand]
    private void Accept()
    {
        SyncTargetsRequested?.Invoke();
        if (!TryExport(out _, out _, out _, out var error))
        {
            Error = error;
            return;
        }
        Error = "";
        Accepted = true;
        CloseRequested?.Invoke(true);
    }

    [RelayCommand]
    private void Apply()
    {
        SyncTargetsRequested?.Invoke();
        if (!TryExport(out _, out _, out _, out var error))
        {
            Error = error;
            return;
        }
        Error = "";
        ApplyRequested?.Invoke();
    }
}
