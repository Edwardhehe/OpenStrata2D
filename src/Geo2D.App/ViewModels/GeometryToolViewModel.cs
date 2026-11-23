using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>
/// 坐标建几何 / MIDAS 式紧凑绘制对话框 / 改点坐标。
/// 曲线写入走 <see cref="CoordinateGeometryService"/> 与画线同一撤销栈；视口点选经 Drawing.PostClick 写入当前步。
/// </summary>
public partial class GeometryToolViewModel : ToolViewModel
{
    public sealed record KindOption(string Key, string LabelKey)
    {
        public override string ToString() => Loc.Get(LabelKey);
    }

    public sealed record MethodOption(string Key, string LabelKey)
    {
        public override string ToString() => Loc.Get(LabelKey);
    }

    public IReadOnlyList<KindOption> Kinds { get; } = new KindOption[]
    {
        new("line", "Geom.Kind.Line"),
        new("polyline", "Geom.Kind.Polyline"),
        new("circle", "Geom.Kind.Circle"),
        new("arc3p", "Geom.Kind.Arc3P"),
        new("arccse", "Geom.Kind.ArcCSE"),
        new("rect", "Geom.Kind.Rect")
    };

    public IReadOnlyList<MethodOption> Methods { get; } = new MethodOption[]
    {
        new("abs", "Geom.Method.Abs")
    };

    [ObservableProperty] private KindOption _kind;
    /// <summary>综合窗已移除。Prepare 会强制为 false，紧凑绘制窗才响应视口点选。</summary>
    [ObservableProperty] private bool _showRegionEditor;
    [ObservableProperty] private string _x1 = "0";
    [ObservableProperty] private string _y1 = "0";
    [ObservableProperty] private string _x2 = "10";
    [ObservableProperty] private string _y2 = "0";
    [ObservableProperty] private string _x3 = "5";
    [ObservableProperty] private string _y3 = "5";
    [ObservableProperty] private string _radius = "2";
    [ObservableProperty] private string _polyline = "0,0; 10,0; 10,5";
    [ObservableProperty] private bool _ccw = true;
    [ObservableProperty] private string _message = Loc.Get("Geom.Msg.Hint");

    [ObservableProperty] private string _editPointId = "";
    [ObservableProperty] private string _editX = "";
    [ObservableProperty] private string _editY = "";
    [ObservableProperty] private string _editEndId = "";
    [ObservableProperty] private string _editEndX = "";
    [ObservableProperty] private string _editEndY = "";

    /// <summary>当前拾取步（0 起）。多段线为已采点数。</summary>
    [ObservableProperty] private int _stepIndex;
    [ObservableProperty] private MethodOption _method;
    [ObservableProperty] private string _geomGroup = GeomGroups.Default;
    /// <summary>几何组下拉可选项（可扩展）。</summary>
    public List<string> GeomGroupChoices { get; } = new() { GeomGroups.Default };

    /// <summary>确认/取消时由窗口订阅，关闭紧凑对话框。</summary>
    public Action? RequestClose { get; set; }

    public bool ShowEnds => Kind.Key is "line" or "rect" or "arc3p" or "arccse";
    public bool ShowThird => Kind.Key is "arc3p" or "arccse";
    public bool ShowRadius => Kind.Key == "circle";
    public bool ShowPolyline => Kind.Key == "polyline";
    public bool ShowCcw => Kind.Key == "arccse";
    /// <summary>综合窗才显示改点坐标区。</summary>
    public bool ShowEditPoints => ShowRegionEditor;
    /// <summary>紧凑绘制窗才显示方法/组/适用确认。</summary>
    public bool IsDrawDialog => !ShowRegionEditor;

    /// <summary>窗口标题：当前只有紧凑绘制窗，按曲线种类取短名。</summary>
    public string WindowTitle => Loc.Get(Kind.Key switch
    {
        "polyline" => "Win.Draw.Polyline",
        "circle" => "Win.Draw.Circle",
        "arc3p" => "Win.Draw.Arc3P",
        "arccse" => "Win.Draw.ArcCSE",
        "rect" => "Win.Draw.Rect",
        _ => "Win.Draw.Line"
    });

    /// <summary>红字当前步提示（紧凑窗）。</summary>
    public string StepPrompt
    {
        get
        {
            if (ShowRegionEditor) return "";
            return Kind.Key switch
            {
                "line" => Loc.Get(StepIndex == 0 ? "Geom.Step.Start" : "Geom.Step.End"),
                "rect" => Loc.Get(StepIndex == 0 ? "Geom.Step.Corner" : "Geom.Step.Opposite"),
                "circle" => Loc.Get(StepIndex == 0 ? "Geom.Step.Center" : "Geom.Step.Radius"),
                "arc3p" => Loc.Get(StepIndex switch { 0 => "Geom.Step.Start", 1 => "Geom.Step.Pt2", _ => "Geom.Step.End" }),
                "arccse" => Loc.Get(StepIndex switch { 0 => "Geom.Step.Start", 1 => "Geom.Step.Center", _ => "Geom.Step.EndDir" }),
                "polyline" => Loc.Get(StepIndex == 0 ? "Geom.Step.Start" : "Geom.Step.NextPt"),
                _ => Loc.Get("Geom.Step.Start")
            };
        }
    }

    public bool HighlightStep0 => IsDrawDialog && StepIndex == 0;
    public bool HighlightStep1 => IsDrawDialog && StepIndex == 1;
    public bool HighlightStep2 => IsDrawDialog && StepIndex == 2;
    public bool HighlightPolyline => IsDrawDialog && Kind.Key == "polyline";

    public string StartCaption => Loc.Get(Kind.Key switch
    {
        "circle" => "Geom.Center",
        "arccse" => "Geom.Start",
        "rect" => "Geom.Corner",
        _ => "Geom.Start"
    });

    public string EndCaption => Loc.Get(Kind.Key switch
    {
        "rect" => "Geom.Opposite",
        "arccse" => "Geom.Center",
        "arc3p" => "Geom.Pt2",
        _ => "Geom.End"
    });

    public string ThirdCaption => Loc.Get(Kind.Key == "arccse" ? "Geom.EndDir" : "Geom.End");

    public GeometryToolViewModel(MainViewModel main) : base(main)
    {
        _kind = Kinds[0];
        _method = Methods[0];
    }

    /// <summary>语言切换后刷新种类下拉与坐标栏标题。</summary>
    public void RefreshLanguage()
    {
        var key = Kind.Key;
        Kind = Kinds.First(x => x.Key == key);
        Method = Methods.First(x => x.Key == Method.Key);
        NotifyShape();
        OnPropertyChanged(nameof(Kinds));
        OnPropertyChanged(nameof(Methods));
        Message = Loc.Get("Geom.Msg.Hint");
    }

    partial void OnKindChanged(KindOption value)
    {
        NotifyShape();
        if (IsDrawDialog) ResetSteps(clearValues: true);
    }

    partial void OnShowRegionEditorChanged(bool value) => NotifyShape();

    partial void OnStepIndexChanged(int value) => NotifyStep();

    private void NotifyShape()
    {
        OnPropertyChanged(nameof(ShowEnds));
        OnPropertyChanged(nameof(ShowThird));
        OnPropertyChanged(nameof(ShowRadius));
        OnPropertyChanged(nameof(ShowPolyline));
        OnPropertyChanged(nameof(ShowCcw));
        OnPropertyChanged(nameof(ShowEditPoints));
        OnPropertyChanged(nameof(IsDrawDialog));
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(StartCaption));
        OnPropertyChanged(nameof(EndCaption));
        OnPropertyChanged(nameof(ThirdCaption));
        NotifyStep();
    }

    private void NotifyStep()
    {
        OnPropertyChanged(nameof(StepPrompt));
        OnPropertyChanged(nameof(HighlightStep0));
        OnPropertyChanged(nameof(HighlightStep1));
        OnPropertyChanged(nameof(HighlightStep2));
        OnPropertyChanged(nameof(HighlightPolyline));
    }

    /// <summary>打开紧凑绘制窗前预设曲线种类。几何/区域综合窗已移除，这里只准备紧凑绘制。</summary>
    public void Prepare(string? kindKey, TreeNodeViewModel? node = null)
    {
        ShowRegionEditor = false;
        if (!string.IsNullOrWhiteSpace(kindKey))
        {
            var k = Kinds.FirstOrDefault(x => string.Equals(x.Key, kindKey, StringComparison.OrdinalIgnoreCase));
            if (k != null)
            {
                if (Equals(Kind, k)) NotifyShape();
                else Kind = k;
            }
        }
        else
            NotifyShape();

        EnsureDefaultGroup();
        ResetSteps(clearValues: true);
        Message = Loc.Get("Geom.Msg.MidasHint", Kind.ToString());

        var project = Main.Project;
        switch (node?.Payload)
        {
            case GeoPoint q:
                FillPoint(q, end: false);
                EditEndId = ""; EditEndX = ""; EditEndY = "";
                Message = Loc.Get("Geom.Msg.Point", q.Id);
                break;
            case GeoEdge e when project != null:
                var a = project.Points.FirstOrDefault(pt => pt.Id == e.StartId);
                var b = project.Points.FirstOrDefault(pt => pt.Id == e.EndId);
                if (a != null) FillPoint(a, end: false);
                if (b != null) FillPoint(b, end: true);
                Message = Loc.Get("Geom.Msg.Edge", e.Id);
                break;
            case RegionModel r:
                Message = Loc.Get("Geom.Msg.Region", r.Name);
                break;
            default:
                if (!string.IsNullOrWhiteSpace(kindKey))
                    Message = Loc.Get("Geom.Msg.MidasHint", Kind.ToString());
                break;
        }
    }

    private void EnsureDefaultGroup()
    {
        GeomGroupChoices.Clear();
        if (Main.Project != null)
            foreach (var n in GeomGroups.Names(Main.Project))
                GeomGroupChoices.Add(n);
        if (GeomGroupChoices.Count == 0)
            GeomGroupChoices.Add(GeomGroups.Default);
        if (string.IsNullOrWhiteSpace(GeomGroup) || !GeomGroupChoices.Contains(GeomGroup))
            GeomGroup = GeomGroupChoices[0];
        Main.Drawing.DrawGeomGroup = GeomGroups.Normalize(GeomGroup);
        OnPropertyChanged(nameof(GeomGroupChoices));
    }

    /// <summary>紧凑窗打开时挂接视口点选；关闭时解除。</summary>
    public void BeginInteractive()
    {
        if (!IsDrawDialog) return;
        var d = Drawing;
        d.PostClick = OnViewportPick;
        d.PostFinish = OnViewportFinish;
        d.PreviewOverlay = BuildRubberPreview;
        // Select avoids fighting toolbar draw tools; PostClick owns picks. Snap via Drawing.SnapWorld in LeftDown/Redraw.
        d.Tool = DrawTool.Select;
        ResetSteps(clearValues: false);
        Message = Loc.Get("Geom.Msg.MidasHint", Kind.ToString());
        d.Invalidate();
    }

    public void EndInteractive()
    {
        var d = Drawing;
        if (d.PostClick == OnViewportPick) d.PostClick = null;
        if (d.PostFinish == OnViewportFinish) d.PostFinish = null;
        if (d.PreviewOverlay == BuildRubberPreview) d.PreviewOverlay = null;
        d.Invalidate();
    }

    /// <summary>紧凑窗橡皮筋：已采点不足时按光标画临时线/圆/矩形/弧。</summary>
    public IReadOnlyList<V2[]> BuildRubberPreview(V2 cursor)
    {
        if (!IsDrawDialog) return Array.Empty<V2[]>();
        var list = new List<V2[]>();
        void Seg(V2 a, V2 b) { if (a.Dist(b) > 1e-12) list.Add(new[] { a, b }); }
        void Cs(IEnumerable<Curve>? curves)
        {
            if (curves == null) return;
            foreach (var c in curves) list.Add(c.Tessellate().ToArray());
        }
        bool TryPt(string? xs, string? ys, out V2 p)
        {
            p = default;
            if (!double.TryParse(xs?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) return false;
            if (!double.TryParse(ys?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var y)) return false;
            p = new V2(x, y);
            return true;
        }
        static List<V2> ParsePoly(string? s)
        {
            var pts = new List<V2>();
            if (string.IsNullOrWhiteSpace(s)) return pts;
            foreach (var part in s.Split(new[] { ';', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var xy = part.Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (xy.Length >= 2
                    && double.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                    && double.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
                    pts.Add(new V2(x, y));
            }
            return pts;
        }
        switch (Kind.Key)
        {
            case "line":
                if (StepIndex >= 1 && TryPt(X1, Y1, out var l0)) Seg(l0, cursor);
                break;
            case "polyline":
            {
                var pts = ParsePoly(Polyline);
                for (int i = 1; i < pts.Count; i++) Seg(pts[i - 1], pts[i]);
                if (pts.Count >= 1) Seg(pts[^1], cursor);
                break;
            }
            case "rect":
                if (StepIndex >= 1 && TryPt(X1, Y1, out var r0) && r0.Dist(cursor) > 1e-9)
                    Cs(Geom.Rect(r0, cursor));
                break;
            case "circle":
                if (StepIndex >= 1 && TryPt(X1, Y1, out var c0))
                {
                    var rad = c0.Dist(cursor);
                    if (rad > 1e-9) { Cs(Geom.Circle(c0, rad)); Seg(c0, cursor); }
                }
                break;
            case "arc3p":
                if (StepIndex == 1 && TryPt(X1, Y1, out var a0)) Seg(a0, cursor);
                else if (StepIndex >= 2 && TryPt(X1, Y1, out a0) && TryPt(X2, Y2, out var a1))
                    Cs(Geom.Arc3P(a0, a1, cursor));
                break;
            case "arccse":
                if (StepIndex == 1 && TryPt(X1, Y1, out var s0)) Seg(s0, cursor);
                else if (StepIndex >= 2 && TryPt(X1, Y1, out s0) && TryPt(X2, Y2, out var cen))
                {
                    Seg(cen, cursor);
                    Cs(Geom.ArcCSE(s0, cen, cursor, Ccw));
                }
                break;
        }
        return list;
    }

    private bool OnViewportPick(V2 w)
    {
        if (!IsDrawDialog) return false;
        AcceptPick(w);
        return true;
    }

    private bool OnViewportFinish()
    {
        if (!IsDrawDialog) return false;
        if (Kind.Key == "polyline" && StepIndex >= 2)
        {
            Apply();
            return true;
        }
        return true; // 吞掉右键，避免触发其它工具 Finish
    }

    /// <summary>视口或命令行坐标写入当前步并前进；满步后自动「适用」以便连续画。</summary>
    public void AcceptPick(V2 w)
    {
        var xs = w.X.ToString("G8", CultureInfo.InvariantCulture);
        var ys = w.Y.ToString("G8", CultureInfo.InvariantCulture);
        switch (Kind.Key)
        {
            case "polyline":
                if (StepIndex == 0) Polyline = $"{xs},{ys}";
                else Polyline = (Polyline ?? "").Trim().TrimEnd(';') + $"; {xs},{ys}";
                StepIndex++;
                Message = Loc.Get("Geom.Msg.PickN", StepIndex);
                NotifyStep();
                break;
            case "circle":
                if (StepIndex == 0)
                {
                    X1 = xs; Y1 = ys;
                    StepIndex = 1;
                    Message = Loc.Get("Geom.Msg.PickCenter");
                }
                else
                {
                    var cx = CoordinateGeometryService.Num(X1, "X1");
                    var cy = CoordinateGeometryService.Num(Y1, "Y1");
                    var r = Math.Sqrt((w.X - cx) * (w.X - cx) + (w.Y - cy) * (w.Y - cy));
                    Radius = r.ToString("G8", CultureInfo.InvariantCulture);
                    StepIndex = 2;
                    Apply(); // 满步自动适用
                }
                NotifyStep();
                break;
            case "line":
            case "rect":
                if (StepIndex == 0) { X1 = xs; Y1 = ys; StepIndex = 1; }
                else { X2 = xs; Y2 = ys; StepIndex = 2; Apply(); }
                NotifyStep();
                break;
            case "arc3p":
            case "arccse":
                if (StepIndex == 0) { X1 = xs; Y1 = ys; StepIndex = 1; }
                else if (StepIndex == 1) { X2 = xs; Y2 = ys; StepIndex = 2; }
                else { X3 = xs; Y3 = ys; StepIndex = 3; Apply(); }
                NotifyStep();
                break;
        }
        NotifyStep();
        Drawing.Invalidate();
    }

    private void ResetSteps(bool clearValues)
    {
        StepIndex = 0;
        if (clearValues)
        {
            X1 = "0"; Y1 = "0";
            X2 = "10"; Y2 = "0";
            X3 = "5"; Y3 = "5";
            Radius = "2";
            Polyline = "";
            Ccw = true;
        }
        NotifyStep();
    }

    private void FillPoint(GeoPoint q, bool end)
    {
        var id = q.Id.ToString(CultureInfo.InvariantCulture);
        var x = q.X.ToString("G8", CultureInfo.InvariantCulture);
        var y = q.Y.ToString("G8", CultureInfo.InvariantCulture);
        if (end) { EditEndId = id; EditEndX = x; EditEndY = y; }
        else { EditPointId = id; EditX = x; EditY = y; }
    }

    /// <summary>综合窗「生成」；紧凑窗亦可用。</summary>
    [RelayCommand]
    private void Generate() => TryCreate();

    /// <summary>适用：创建后保持对话框，重置步以便连续画。</summary>
    [RelayCommand]
    private void Apply()
    {
        if (TryCreate())
            ResetSteps(clearValues: true);
    }

    /// <summary>确认：创建并关闭。</summary>
    [RelayCommand]
    private void Confirm()
    {
        if (TryCreate())
            RequestClose?.Invoke();
    }

    /// <summary>取消：关闭不创建。</summary>
    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke();

    private bool TryCreate()
    {
        try
        {
            var curves = CoordinateGeometryService.Build(ToRequest());
            var layer = GeomGroups.Normalize(GeomGroup);
            Main.Drawing.DrawGeomGroup = layer;
            var n = Main.Drawing.AddCoordinateCurves(curves, layer);
            Message = n > 0
                ? Loc.Get("Geom.Msg.Created", n)
                : (string.IsNullOrEmpty(Main.Drawing.LastMessage) ? Loc.Get("Geom.Msg.None") : Main.Drawing.LastMessage);
            return n > 0;
        }
        catch (Exception ex)
        {
            Message = ex.Message;
            return false;
        }
    }

    [RelayCommand]
    private void ApplyPoints()
    {
        try
        {
            (long Id, double X, double Y)? One(string id, string x, string y)
            {
                if (string.IsNullOrWhiteSpace(id)) return null;
                return (long.Parse(id.Trim(), CultureInfo.InvariantCulture),
                    CoordinateGeometryService.Num(x, "X"), CoordinateGeometryService.Num(y, "Y"));
            }
            var a = One(EditPointId, EditX, EditY);
            var b = One(EditEndId, EditEndX, EditEndY);
            Main.Drawing.UpdatePointCoordinates(a, b);
            Message = string.IsNullOrEmpty(Main.Drawing.LastMessage) ? Loc.Get("Geom.Msg.Updated") : Main.Drawing.LastMessage;
        }
        catch (Exception ex) { Message = ex.Message; }
    }

    private CoordGeomRequest ToRequest() => new()
    {
        Kind = Kind.Key switch
        {
            "polyline" => CoordGeomKind.Polyline,
            "circle" => CoordGeomKind.Circle,
            "arc3p" => CoordGeomKind.Arc3P,
            "arccse" => CoordGeomKind.ArcCse,
            "rect" => CoordGeomKind.Rect,
            _ => CoordGeomKind.Line
        },
        X1 = Need(ShowEnds || ShowRadius || Kind.Key == "line", X1, "X1"),
        Y1 = Need(ShowEnds || ShowRadius || Kind.Key == "line", Y1, "Y1"),
        X2 = Need(ShowEnds, X2, "X2"),
        Y2 = Need(ShowEnds, Y2, "Y2"),
        X3 = Need(ShowThird, X3, "X3"),
        Y3 = Need(ShowThird, Y3, "Y3"),
        Radius = Need(ShowRadius, Radius, Loc.Get("Geom.Radius")),
        Ccw = Ccw,
        Polyline = Polyline
    };

    private static double Need(bool use, string text, string name) =>
        use ? CoordinateGeometryService.Num(text, name) : 0;
}
