using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Post;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>后处理窗口的 ViewModel：结果选择、云图物理量、色阶、变形。修改后通知主窗口重绘视口。</summary>
public partial class PostViewModel : ObservableObject
{
    private readonly Action _changed;
    private readonly Action<string> _log;
    public PostViewModel(Action changed, Action<string>? log = null) { _changed = changed; _log = log ?? (_ => { }); }

    // ---------------------------------------------------------------- 视口拾取
    [ObservableProperty] private PostPick _pick = PostPick.None;

    /// <summary>视口左键（世界坐标）。返回 true = 已消费。</summary>
    public bool Click(double x, double y)
    {
        if (Pick == PostPick.Cut)
        {
            var pts = PostSection.Parse(CutText); pts.Add((x, y));
            CutText = PostSection.Format(pts); UpdateSection(); _changed();
            return true;
        }
        return ClickQuery(x, y);
    }

    /// <summary>右键/双击：结束剖面线绘制。</summary>
    public bool FinishPick()
    {
        if (Pick == PostPick.None) return false;
        Pick = PostPick.None; UpdateSection(); _changed();
        return true;
    }

    // ---------------------------------------------------------------- 剖面线
    [ObservableProperty] private string _cutText = "";
    [ObservableProperty] private int _tabIndex;
    partial void OnCutTextChanged(string value) { if (Pick == PostPick.None) { UpdateSection(); if (Active) _changed(); } }
    [ObservableProperty] private string _sectionInfo = Loc.Get("Post.SectionHint");
    [ObservableProperty] private System.Windows.Media.PointCollection _chartPoints = new();
    [ObservableProperty] private string _chartYMax = "";
    [ObservableProperty] private string _chartYMin = "";
    [ObservableProperty] private string _chartXMax = "";
    public const double ChartW = 360, ChartH = 180;
    public ObservableCollection<SectionPoint> Section { get; } = new();
    /// <summary>接触页文字。每延米已除厚度。</summary>
    public ObservableCollection<string> ContactRows { get; } = new();

    [RelayCommand] public void DrawCut() { CutText = ""; Pick = PostPick.Cut; Active = true; UpdateSection(); _changed(); }
    [RelayCommand] public void ClearCut() { CutText = ""; Pick = PostPick.None; UpdateSection(); _changed(); }

    public void UpdateSection()
    {
        Section.Clear(); ChartPoints = new();
        var line = PostSection.Parse(CutText);
        ChartYMax = ChartYMin = ChartXMax = "";
        if (Data == null || Current == null || Quantity == null || line.Count < 2)
        {
            SectionInfo = Loc.Get("Post.SectionHint");
            return;
        }
        var q = Quantity.Q;
        var pts = PostSection.Sample(Data, PostService.NodalField(Data, Current, q), line, PostService.Unit(q));
        foreach (var p in pts) Section.Add(p);
        if (pts.Count == 0) { SectionInfo = Loc.Get("Post.NoSection"); return; }
        double lo = pts.Min(p => p.Value), hi = pts.Max(p => p.Value), sm = Math.Max(pts[^1].S, 1e-12);
        if (hi - lo < 1e-12) { hi += 0.5; lo -= 0.5; }
        var pc = new System.Windows.Media.PointCollection();
        foreach (var p in pts) pc.Add(new System.Windows.Point(p.S / sm * ChartW, ChartH - (p.Value - lo) / (hi - lo) * ChartH));
        ChartPoints = pc;
        ChartYMax = hi.ToString("G5", CultureInfo.InvariantCulture); ChartYMin = lo.ToString("G5", CultureInfo.InvariantCulture);
        ChartXMax = $"s = {sm.ToString("G4", CultureInfo.InvariantCulture)} m";
        SectionInfo = Loc.Get("Post.AlongQty", Quantity.Label, pts.Count, lo.ToString("G5"), hi.ToString("G5"));
    }

    [RelayCommand]
    public void ExportSection()
    {
        if (Data == null || Quantity == null || Section.Count == 0) { _log("[post][warn] " + Loc.Get("Post.NeedSection")); return; }
        var f = PostSection.Write(ProjectDir, Quantity.Q, Section);
        SectionInfo = Loc.Get("Post.Exported", f); _log("[post] " + SectionInfo);
    }

    public string ProjectDir => Path.GetDirectoryName(Path.GetDirectoryName(Data!.SourcePath))!;

    /// <summary>视图窗口（局部放大，命令行 --view x0,y0,x1,y1）；null = 全图。</summary>
    public (double X0, double Y0, double X1, double Y1)? ViewBox { get; set; }

    // ---------------------------------------------------------------- 导出
    /// <summary>视图层注入：把视口渲染为 PNG（路径）。</summary>
    public Action<string>? CaptureViewport { get; set; }
    [ObservableProperty] private string _exportInfo = Loc.Get("Post.ExportHint");

    [RelayCommand]
    public void ExportViewport()
    {
        if (Data == null) return;
        var safeTarget = string.Concat((Target ?? "").Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
        var f = Path.Combine(ProjectDir, "export", $"viewport_{Quantity?.Q}_{safeTarget}.png");
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        CaptureViewport?.Invoke(f);
        ExportInfo = Loc.Get("Post.ViewportTo", f); _log("[post] " + ExportInfo);
    }

    [RelayCommand]
    public void ExportTables()
    {
        if (Data == null || Current == null) { _log("[post][warn] " + Loc.Get("Post.NeedResult")); return; }
        var sec = Quantity != null && Section.Count > 0 ? PostExport.Section(Quantity.Q, Section) : null;
        var files = PostExport.ExportAll(ProjectDir, Data, Current, sec);
        ExportInfo = Loc.Get("Post.ExportedList", string.Join("\n", files));
        _log("[post] " + string.Join(Loc.Get("Common.ListSep"), files.Select(f => Path.GetFileName(f))));
    }

    // ---------------------------------------------------------------- 塑性区
    [ObservableProperty] private bool _showPlastic;
    [ObservableProperty] private string _plasticInfo = "";
    partial void OnShowPlasticChanged(bool value) => Notify();

    public void UpdatePlasticInfo()
    {
        if (Current == null) { PlasticInfo = ""; return; }
        if (!PostPlastic.HasDp(Current)) { PlasticInfo = Loc.Get("Post.NoPlastic"); return; }
        var (e, p, n) = PostPlastic.Count(Current);
        PlasticInfo = Loc.Get("Post.Plastic.Count", e, p, n, e == 0 ? Loc.Get("Post.Plastic.NoneYield") : "");
    }

    // ---------------------------------------------------------------- 查询
    [ObservableProperty] private string _queryText = Loc.Get("Post.PickHint");
    [ObservableProperty] private bool _showExtremes = true;
    public (double X, double Y)? QueryPoint { get; private set; }
    partial void OnShowExtremesChanged(bool value) => Notify();

    [RelayCommand] public void StartQuery() { Pick = PostPick.Query; Active = true; }

    private bool ClickQuery(double x, double y)
    {
        if (Pick != PostPick.Query) return false;
        Query(x, y);
        return true;
    }

    public void Query(double x, double y)
    {
        if (Data == null || Current == null || Quantity == null) return;
        QueryPoint = (x, y);
        QueryText = PostQuery.Describe(Data, Current, x, y, Quantity.Q, Data.HasWater);
        _log("[post][query] " + QueryText.Replace("\r", "").Replace("\n", " | "));
        _changed();
    }

    public PostData? Data { get; private set; }
    public ObservableCollection<string> Targets { get; } = new();
    public ObservableCollection<PostQuantityItem> Quantities { get; } = new();

    [ObservableProperty] private bool _active;
    [ObservableProperty] private string _target = "";
    [ObservableProperty] private PostQuantityItem? _quantity;
    [ObservableProperty] private bool _autoRange = true;
    [ObservableProperty] private string _minText = "";
    [ObservableProperty] private string _maxText = "";
    [ObservableProperty] private int _levels = 12;
    [ObservableProperty] private bool _deformed;
    [ObservableProperty] private string _scaleText = "auto";
    [ObservableProperty] private bool _showMesh = true;
    [ObservableProperty] private string _info = Loc.Get("Post.NoResult");
    [ObservableProperty] private bool _showContour = true;

    [ObservableProperty] private bool _showStreamlines;
    // 内力图
    public IReadOnlyList<DiagramKind> DiagramKinds { get; } = Enum.GetValues<DiagramKind>();
    [ObservableProperty] private DiagramKind _diagram = DiagramKind.None;
    [ObservableProperty] private string _diagramScaleText = "auto";
    [ObservableProperty] private bool _showMaxLabels = true;

    public double DiagramScale()
    {
        if (Diagram == DiagramKind.None || Current == null || Data == null) return 0;
        var auto = PostDiagrams.AutoScale(Data, Current, Diagram);
        return DiagramScaleText.Trim().ToLowerInvariant() is "auto" or "" ? auto : auto * (Num(DiagramScaleText) ?? 1);
    }

    public PostTarget? Current => Data != null && !string.IsNullOrEmpty(Target) && Data.Targets.TryGetValue(Target, out var t) ? t : null;
    /// <summary>当前目标为稳态渗流结果：物理量树仅渗流场，不显示位移/应力。</summary>
    public bool IsSeepage => Current != null ? Current.IsSeepage : Data?.IsSeepage == true;
    public bool IsMechanical => !IsSeepage;


    public void Load(string projectPath)
    {
        var f = Path.Combine(projectPath, "results", "post.json");
        if (!File.Exists(f)) { ClearLoaded(); return; }
        if (!string.Equals(Data?.SourcePath, f, StringComparison.OrdinalIgnoreCase))
            ClearLoaded();
        var keep = Target; var kq = Quantity?.Q; var kh = HistorySel?.Key;
        PostData loaded;
        try
        {
            loaded = PostData.Load(f);
            if (!loaded.Targets.ContainsKey(loaded.Main))
                throw new InvalidDataException(Loc.Get("Post.NoResult"));
        }
        catch
        {
            ClearLoaded();
            throw;
        }
        Data = loaded;
        Targets.Clear(); foreach (var k in Data.Targets.Keys) Targets.Add(k);
        StageList.Clear(); foreach (var s in Data.Stages) StageList.Add(s);
        HistorySeries.Clear(); foreach (var s in PostHistory.Series(Data)) HistorySeries.Add(s);
        Target = Targets.Contains(keep) ? keep : Data.Main;
        Data.SetTarget(Target);
        SelectedStage = Data.StageOf(Target);
        Quantities.Clear(); foreach (var q in PostService.Available(Data, Current)) Quantities.Add(new PostQuantityItem(q, PostService.Label(q, Data.HasWater)));
        Quantity = Quantities.FirstOrDefault(x => x.Q == kq)
            ?? Quantities.FirstOrDefault(x => x.Q == (IsSeepage ? PostQuantity.TotalHead : PostQuantity.Uy))
            ?? Quantities.FirstOrDefault();
        if (IsSeepage) { Deformed = false; Diagram = DiagramKind.None; ShowPlastic = false; ShowStreamlines = true; }
        OnPropertyChanged(nameof(IsSeepage));
        OnPropertyChanged(nameof(IsMechanical));
        HistorySel = HistorySeries.FirstOrDefault(s => s.Key == kh) ?? DefaultSeries();
        RefreshContacts();
        UpdateHistory();
        RefreshQuery();
        Notify();
        OnPropertyChanged(nameof(IsStaged));
        Info = Data.IsStaged
            ? Loc.Get("Post.StagedInfo", Data.Stages.Count, Data.InitMethod, Data.Nodes.Count, Data.AllCells.Count)
            : Loc.Get("Post.ResultInfo", Data.Targets.Count, string.Join(Loc.Get("Common.ListSep"), Data.Targets.Keys), Data.Nodes.Count, Data.Cells.Count);
    }

    /// <summary>没有结果文件时清空上一工程残留的目标、阶段和曲线。</summary>
    public void ClearLoaded()
    {
        Data = null;
        Active = false;
        Pick = PostPick.None;
        QueryPoint = null;
        QueryText = Loc.Get("Post.PickHint");
        CutText = "";
        ViewBox = null;
        ExportInfo = Loc.Get("Post.ExportHint");
        ContactRows.Clear();
        Targets.Clear();
        Target = "";
        StageList.Clear();
        HistorySeries.Clear();
        Quantities.Clear();
        SelectedStage = null;
        HistorySel = null;
        Quantity = null;
        Info = Loc.Get("Post.NoJson");
        OnPropertyChanged(nameof(IsSeepage));
        OnPropertyChanged(nameof(IsMechanical));
        OnPropertyChanged(nameof(IsStaged));
    }

    // ---------------------------------------------------------------- 施工阶段
    public bool IsStaged => Data?.IsStaged == true;
    public ObservableCollection<StageInfo> StageList { get; } = new();
    [ObservableProperty] private StageInfo? _selectedStage;
    partial void OnSelectedStageChanged(StageInfo? value) { if (value != null && value.Target != Target) Target = value.Target; }

    [RelayCommand] public void PrevStage() => StepStage(-1);
    [RelayCommand] public void NextStage() => StepStage(+1);
    private void StepStage(int d)
    {
        if (StageList.Count == 0) return;
        var i = SelectedStage == null ? 0 : StageList.IndexOf(SelectedStage) + d;
        SelectedStage = StageList[Math.Clamp(i, 0, StageList.Count - 1)];
    }

    /// <summary>按阶段 seq、序号或名称选择（命令行 --stage）。</summary>
    public bool SelectStage(string key)
    {
        var s = StageList.FirstOrDefault(x => x.Seq.ToString(CultureInfo.InvariantCulture) == key || x.Target == key)
                ?? StageList.FirstOrDefault(x => x.Name == key)
                ?? (key.StartsWith('#') && int.TryParse(key[1..], out var i) && i >= 0 && i < StageList.Count ? StageList[i] : null);
        if (s != null) SelectedStage = s;
        return s != null;
    }

    // ---------------------------------------------------------------- 阶段历史曲线
    public ObservableCollection<HistorySeries> HistorySeries { get; } = new();
    public ObservableCollection<HistoryRow> HistoryRows { get; } = new();
    [ObservableProperty] private HistorySeries? _historySel;
    [ObservableProperty] private System.Windows.Media.PointCollection _histPoints = new();
    [ObservableProperty] private string _histYMax = "";
    [ObservableProperty] private string _histYMin = "";
    [ObservableProperty] private string _histInfo = "";
    [ObservableProperty] private double _histCursorX = -10;
    public ObservableCollection<System.Windows.Point> HistMarkers { get; } = new();
    partial void OnHistorySelChanged(HistorySeries? value) => UpdateHistory();

    /// <summary>默认曲线：第一道墙/桩的最大水平位移，否则最大位移。</summary>
    private HistorySeries? DefaultSeries() =>
        HistorySeries.FirstOrDefault(s => s.Key.EndsWith(".max_ux")) ?? HistorySeries.FirstOrDefault();

    public bool SelectHistory(string key)
    {
        var s = HistorySeries.FirstOrDefault(x => x.Key == key) ?? HistorySeries.FirstOrDefault(x => x.Label.Contains(key));
        if (s != null) HistorySel = s;
        return s != null;
    }

    public void UpdateHistory()
    {
        HistoryRows.Clear(); HistMarkers.Clear(); HistPoints = new(); HistCursorX = -10;
        if (Data == null || !Data.IsStaged || HistorySel == null) { HistInfo = Data?.IsStaged == true ? "" : Loc.Get("Post.NotStaged"); HistYMax = HistYMin = ""; return; }
        var vals = Data.History.Select(h => (h, v: HistorySel.Value(h))).ToList();
        foreach (var (h, v) in vals) HistoryRows.Add(new HistoryRow(h.Index, h.Name, v));
        var ys = vals.Where(x => x.v != null).Select(x => x.v!.Value).ToList();
        if (ys.Count == 0) { HistInfo = Loc.Get("Post.HistEmpty"); HistYMax = HistYMin = ""; return; }
        double lo = Math.Min(0, ys.Min()), hi = Math.Max(0, ys.Max());
        if (hi - lo < 1e-12) { hi += 0.5; lo -= 0.5; }
        int n = Math.Max(1, Data.History.Count - 1);
        double X(int i) => i * ChartW / n;
        double Y(double v) => ChartH - (v - lo) / (hi - lo) * ChartH;
        var pc = new System.Windows.Media.PointCollection();
        for (int i = 0; i < vals.Count; i++)
            if (vals[i].v is double v) { var p = new System.Windows.Point(X(i), Y(v)); pc.Add(p); HistMarkers.Add(p); }
        HistPoints = pc;
        if (SelectedStage != null) HistCursorX = X(Math.Max(0, Data.History.FindIndex(h => h.Seq == SelectedStage.Seq)));
        HistYMax = hi.ToString("G5", CultureInfo.InvariantCulture); HistYMin = lo.ToString("G5", CultureInfo.InvariantCulture);
        HistInfo = Loc.Get("Post.HistValues", HistorySel.Label, ys.Count, vals.Count, ys.Min().ToString("G5"), ys.Max().ToString("G5"), HistorySel.Unit);
    }

    [RelayCommand]
    public void ExportHistory()
    {
        if (Data is not { IsStaged: true }) { _log("[post][warn] " + Loc.Get("Post.NeedHist")); return; }
        var f = PostHistory.WriteCsv(ProjectDir, Data);
        HistInfo = Loc.Get("Post.Exported", f); _log("[post] " + HistInfo);
    }

    private static double? Num(string s) => double.TryParse(s?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>显示范围（显示单位：mm / kPa）。自动 = 当前场的 min/max。</summary>
    public (double Min, double Max) Range(Dictionary<long, double> field)
    {
        var u = PostService.Unit(Quantity!.Q);
        double lo = field.Count > 0 ? field.Values.Min() * u : 0, hi = field.Count > 0 ? field.Values.Max() * u : 1;
        if (!AutoRange) { lo = Num(MinText) ?? lo; hi = Num(MaxText) ?? hi; }
        if (hi - lo < 1e-12 * Math.Max(1, Math.Abs(hi))) { hi = lo + Math.Max(1e-9, Math.Abs(lo) * 1e-6); }
        return (lo, hi);
    }

    public double Scale()
    {
        if (!Deformed || Current == null || Data == null) return 0;
        return ScaleText.Trim().ToLowerInvariant() is "auto" or "" ? PostService.AutoScale(Data, Current) : Num(ScaleText) ?? 1;
    }

    partial void OnTabIndexChanged(int value)
    {
        RefreshContacts();
        if (Active) _changed();
    }

    /// <summary>按当前目标重填接触页。</summary>
    public void RefreshContacts()
    {
        ContactRows.Clear();
        if (Current == null) return;
        foreach (var c in Current.Contacts) ContactRows.Add(ContactPost.FormatLine(c));
    }

    partial void OnTargetChanged(string value)
    {
        if (string.IsNullOrEmpty(value)) return;
        Data?.SetTarget(value);
        if (Data?.StageOf(value) is { } s && s != SelectedStage) SelectedStage = s;
        OnPropertyChanged(nameof(IsSeepage));
        OnPropertyChanged(nameof(IsMechanical));
        // 切换到渗流结果时刷新物理量列表（与力学量互斥）
        if (Data != null)
        {
            var keep = Quantity?.Q;
            Quantities.Clear();
            foreach (var q in PostService.Available(Data, Current)) Quantities.Add(new PostQuantityItem(q, PostService.Label(q, Data.HasWater)));
            Quantity = Quantities.FirstOrDefault(x => x.Q == keep)
                ?? Quantities.FirstOrDefault(x => x.Q == (IsSeepage ? PostQuantity.TotalHead : PostQuantity.Uy))
                ?? Quantities.FirstOrDefault();
            if (IsSeepage) { Deformed = false; Diagram = DiagramKind.None; ShowPlastic = false; }
        }
        UpdateHistory();
        RefreshContacts();
        RefreshQuery();
        Notify();
    }
    partial void OnQuantityChanged(PostQuantityItem? value)
    {
        RefreshQuery();
        Notify();
    }
    partial void OnAutoRangeChanged(bool value) => Notify();
    partial void OnLevelsChanged(int value) => Notify();
    partial void OnDeformedChanged(bool value) => Notify();
    partial void OnShowMeshChanged(bool value) => Notify();
    partial void OnShowContourChanged(bool value) => Notify();
    partial void OnShowStreamlinesChanged(bool value) => Notify();
    partial void OnDiagramChanged(DiagramKind value) => Notify();
    partial void OnShowMaxLabelsChanged(bool value) => Notify();
    /// <summary>色阶/变形系数失焦写入后立刻重画，不必再点应用。</summary>
    partial void OnMinTextChanged(string value) => Notify();
    partial void OnMaxTextChanged(string value) => Notify();
    partial void OnScaleTextChanged(string value) => Notify();
    partial void OnDiagramScaleTextChanged(string value) => Notify();
    partial void OnActiveChanged(bool value) => _changed();
    /// <summary>语言切换后刷新后处理文案与物理量标签。</summary>
    public void RefreshLanguage()
    {
        SectionInfo = Section.Count == 0 ? Loc.Get("Post.SectionHint") : SectionInfo;
        ExportInfo = Loc.Get("Post.ExportHint");
        RefreshQuery();
        if (Data == null) Info = Loc.Get("Post.NoResult");
        if (Quantities.Count > 0 && Data != null)
        {
            var q = Quantity?.Q;
            Quantities.Clear();
            foreach (var x in PostService.Available(Data, Current)) Quantities.Add(new PostQuantityItem(x, PostService.Label(x, Data.HasWater)));
            Quantity = Quantities.FirstOrDefault(i => i.Q == q) ?? Quantities.FirstOrDefault();
        }
        UpdateSection();
        UpdatePlasticInfo();
        UpdateHistory();
    }

    /// <summary>工况、物理量或同名结果改变时，重新计算已拾取位置的读数。</summary>
    private void RefreshQuery()
    {
        QueryText = QueryPoint is { } qp && Data != null && Current != null && Quantity != null
            ? PostQuery.Describe(Data, Current, qp.X, qp.Y, Quantity.Q, Data.HasWater)
            : Loc.Get("Post.PickHint");
    }

    private void Notify() { UpdateSection(); UpdatePlasticInfo(); if (Active) _changed(); }

    /// <summary>应用（色阶最小/最大、放大系数等文本输入后）。</summary>
    [RelayCommand] public void Apply() { Active = true; _changed(); }
    [RelayCommand] public void Close() { Active = false; }
}

public enum PostPick { None, Cut, Query }

public sealed record PostQuantityItem(PostQuantity Q, string Label) { public override string ToString() => Label; }
