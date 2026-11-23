using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

public enum DrawTool { Select, Line, Polyline, Rect, Circle, Arc3P, ArcCSE, Move, Copy, Break, Trim, Extend, Face, Measure, Embed }

/// <summary>视口框选过滤：全部 / 顶点(几何点P#) / 线 / 面；Box=网格节点范围（不入下拉，仅边界/荷载节点拾取）。</summary>
public enum SelectionFilterKind { All, Point, Line, Face, Box, Mesh, MeshGroup }

/// <summary>视口叠加层（橡皮筋、捕捉标记、选择框、选中高亮），纯数据，视图只负责画。</summary>
public sealed class OverlayModel
{
    public List<V2[]> Preview { get; } = new();
    public List<V2[]> Selected { get; } = new();
    public List<V2[]> Hover { get; } = new();
    public V2? Snap { get; set; }
    public SnapKind SnapKind { get; set; }
    public V2? BoxA { get; set; }
    public V2? BoxB { get; set; }
    public bool Crossing { get; set; }
    /// <summary>选择框装饰线（交叉选对角线，加强可视）。</summary>
    public List<V2[]> BoxDecor { get; } = new();
    public V2? Cursor { get; set; }
    public double PixelSize { get; set; } = 0.05;
    /// <summary>测量标注文字（中点附近）。</summary>
    public string? MeasureText { get; set; }
    public V2? MeasureLabelAt { get; set; }
    /// <summary>选中的几何点（小十字）。</summary>
    public List<V2> SelectedPoints { get; } = new();
    /// <summary>选中面半透明填充（每项 3 点三角形）。</summary>
    public List<V2[]> SelectedFills { get; } = new();
}

/// <summary>
/// 画线/编辑交互状态机（无 WPF 依赖，可单元测试）。视口只把世界坐标的鼠标事件与按键转发进来。
/// </summary>
public partial class DrawingController : ObservableObject
{
    private readonly LineEditService _svc;
    private readonly Func<ProjectData?> _project;
    private readonly Action<string> _changed;

    private readonly List<V2> _pts = new();
    private V2 _cursor;
    private V2? _down;
    private bool _downCtrl;
    private V2? _base;
    private Dictionary<long, Curve>? _curves;
    private List<V2>? _ints;

    private readonly Action? _beforeEdit;

    /// <param name="beforeEdit">编辑前回调（宿主把界面表格里的边界/荷载同步回 ProjectData）。</param>
    public DrawingController(LineEditService svc, Func<ProjectData?> project, Action<string> changed, Action? beforeEdit = null)
    {
        _svc = svc; _project = project; _changed = changed; _beforeEdit = beforeEdit;
        UpdatePrompt();
    }

    /// <summary>宿主提供。返回 false 时撤销、删除和提交几何都不改工程（求解中 / 结果锁定）。</summary>
    public Func<bool>? CanEdit { get; set; }

    /// <summary>上一条可重复的命令（工具名或别名，不含坐标）。空格/空回车在选择工具下重放。</summary>
    public string? LastCommand { get; private set; }

    private bool AllowEdit()
    {
        if (CanEdit == null || CanEdit()) return true;
        LastMessage = Loc.Get("Draw.Locked");
        return false;
    }

    public LineEditService Service => _svc;
    /// <summary>宿主提供“生成面”默认材料 ID（null = 首个材料 / 自动建默认材料）。</summary>
    public Func<long?>? DefaultMaterial { get; set; }
    /// <summary>最近一次“生成面”结果（供测试/日志）。</summary>
    public FaceBuildReport? LastFaceReport { get; private set; }

    /// <summary>最近一次 ApplySeed*/ClearSeed 实际写入的边数（辅助播种跳过已有种子时可为 0）。</summary>
    public int LastSeedWriteCount { get; private set; }

    /// <summary>true = 生成面对话框「选择线」模式：框选只积累选择，不自动生成（由适用/确认触发）。</summary>
    public bool FaceDeferGenerate { get; set; }

    /// <summary>生成面对话框「误差」：端点合并与交点容差（模型单位）。</summary>
    public double FaceTolerance { get; set; } = 1e-6;

    /// <summary>生成面对话框「几何组」：写入新面 Layer（几何组，非网格组）。</summary>
    public string? FaceGeomGroup { get; set; }

    /// <summary>新建线/弧时写入 Edge.Layer 的几何组（与生成对话框一致，默认「几何组-1」）。</summary>
    public string DrawGeomGroup { get; set; } = GeomGroups.Default;

    /// <summary>线生成面：对所选线（未选且非延后模式 = 进入生成面工具，框选后自动执行）找闭合区域生成面。</summary>
    [RelayCommand]
    public void FacesFromSelection()
    {
        if (Selection.Count == 0)
        {
            if (Tool != DrawTool.Face) Tool = DrawTool.Face;
            LastMessage = Loc.Get(FaceDeferGenerate ? "Face.Dlg.SelectPrompt" : "Draw.FaceBox");
            return;
        }
        var ids = Selection.ToList();
        var tol = FaceTolerance;
        // 没走对话框时 FaceGeomGroup 为空，回退到当前几何组，
        // 保证新面与它所属的线同组（否则 regions.layer 落库为 NULL）。
        var group = string.IsNullOrWhiteSpace(FaceGeomGroup) ? DrawGeomGroup : FaceGeomGroup;
        Commit(Loc.Get("Draw.What.Face"), p =>
        {
            var r = new FaceService(_svc).FacesFromLines(p, ids, DefaultMaterial?.Invoke(), tol, group);
            LastFaceReport = r;             LastMessage = r.Message;
            return r.Created > 0 || r.HolesAdded > 0 || r.SplitEdges > 0;
        }); // message already localized by FaceService
        RememberCommand("F");
        Selection.Clear(); Redraw();
    }
    public HashSet<long> Selection { get; } = new();
    /// <summary>选中的面（区域 ID）：选择工具下在面内（无线处）点击选面，Ctrl 加选；框选时外环全部被选中的面也选上。</summary>
    public HashSet<long> SelectedRegions { get; } = new();
    /// <summary>选中的几何顶点 ID（P#，非网格节点）。</summary>
    public HashSet<long> SelectedPoints { get; } = new();

    /// <summary>选中的网格单元下标（0-based，Mesh 过滤）。</summary>
    public HashSet<int> SelectedElements { get; } = new();
    /// <summary>选中的网格组名（MeshGroup 过滤）。</summary>
    public HashSet<string> SelectedMeshGroups { get; } = new(StringComparer.Ordinal);
    /// <summary>选中的网格节点 ID（Box/节点 过滤；节点=网格节点）。</summary>
    public HashSet<int> SelectedMeshNodes { get; } = new();
    /// <summary>主 VM 注入：当前已加载网格（节点/单元拾取）。</summary>
    public Func<MeshGeometryData?>? MeshProvider { get; set; }


    /// <summary>框选过滤类型（全部几何 / 顶点 / 线 / 面；Box=网格节点，不入下拉）。</summary>
    [ObservableProperty] private SelectionFilterKind _selectionFilter = SelectionFilterKind.All;
    /// <summary>true = 交叉即选中；false = 须全框进入（窗选）。</summary>
    [ObservableProperty] private bool _crossingSelect;

    public IReadOnlyList<SelectionFilterKind> SelectionFilterChoices { get; } =
        new[]
        {
            SelectionFilterKind.All, SelectionFilterKind.Point, SelectionFilterKind.Line, SelectionFilterKind.Face,
            SelectionFilterKind.Mesh, SelectionFilterKind.MeshGroup, SelectionFilterKind.Box,
        };

    /// <summary>过滤器显示名（本地化）。</summary>
    public string SelectionFilterLabel => SelectionFilter switch
    {
        SelectionFilterKind.Point => Loc.Get("Sel.Filter.Point"),
        SelectionFilterKind.Line => Loc.Get("Sel.Filter.Line"),
        SelectionFilterKind.Face => Loc.Get("Sel.Filter.Face"),
        SelectionFilterKind.Mesh => Loc.Get("Sel.Filter.Mesh"),
        SelectionFilterKind.MeshGroup => Loc.Get("Sel.Filter.MeshGroup"),
        SelectionFilterKind.Box => Loc.Get("Sel.Filter.Node"),
        _ => Loc.Get("Sel.Filter.All"),
    };

    partial void OnCrossingSelectChanged(bool value)
    {
        LastMessage = Loc.Get(value ? "Sel.Crossing.On" : "Sel.Crossing.Off");
        Redraw();
    }

    partial void OnSelectionFilterChanged(SelectionFilterKind value)
    {
        LastMessage = Loc.Get("Sel.Filter.Set", SelectionFilterLabel);
        // switch filter: drop incompatible selection
        var meshLike = value is SelectionFilterKind.Box or SelectionFilterKind.Mesh or SelectionFilterKind.MeshGroup;
        if (meshLike || value is SelectionFilterKind.Point or SelectionFilterKind.Face) Selection.Clear();
        if (meshLike || value is SelectionFilterKind.Line or SelectionFilterKind.Face) SelectedPoints.Clear();
        if (meshLike || value is SelectionFilterKind.Point or SelectionFilterKind.Line) SelectedRegions.Clear();
        if (value is not SelectionFilterKind.Mesh) SelectedElements.Clear();
        if (value is not SelectionFilterKind.MeshGroup) SelectedMeshGroups.Clear();
        if (value is not SelectionFilterKind.Box) SelectedMeshNodes.Clear();
        Redraw();
    }

    // ================================================================ 网格控制（第 4 步）
    /// <summary>面网格尺寸（空 = 全局 lc）。</summary>
    [ObservableProperty] private string _meshLcText = "";
    /// <summary>面单元类型：全局 / quad / tri。</summary>
    [ObservableProperty] private string _meshElement = Loc.Get("Mesh.Elem.Global");
    /// <summary>面网格组名。网格窗留空时填入默认名（网格组-1 / Mesh group-1 起）并显示在组框。</summary>
    [ObservableProperty] private string _meshGroupText = "";
    /// <summary>网格窗组下拉：已有网格组，以及尚未入库的默认组名。</summary>
    public List<string> MeshGroupChoices { get; } = new();
    [ObservableProperty] private string _seedCountText = "";
    [ObservableProperty] private string _seedSizeText = "";
    [ObservableProperty] private string _seedBiasText = "1";
    public IReadOnlyList<string> MeshElementChoices => new[] { Loc.Get("Mesh.Elem.Global"), "quad", "tri", "mix" };

    /// <summary>界面「全局」选项（兼容旧值「全局」）。</summary>
    public static bool IsMeshGlobal(string? s) =>
        string.IsNullOrEmpty(s) || s == Loc.Get("Mesh.Elem.Global") || s == "全局";

    private static double? Num(string s) => double.TryParse(s?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    /// <summary>把网格尺寸 / 单元类型 / 网格组应用到所选面（可撤销）。</summary>
    [RelayCommand]
    public void ApplyFaceMesh()
    {
        if (SelectedRegions.Count == 0) { LastMessage = Loc.Get("Draw.NeedFace"); return; }
        var ids = SelectedRegions.ToList();
        var lc = string.IsNullOrWhiteSpace(MeshLcText) ? 0 : Num(MeshLcText) ?? throw new FormatException(Loc.Get("Draw.BadLc"));
        var el = IsMeshGlobal(MeshElement) ? "" : MeshElement;
        Commit(Loc.Get("Draw.What.FaceMesh"), p =>
        {
            var n = MeshControlService.SetFace(p, ids, lc, el, MeshGroupText ?? "");
            LastMessage = Loc.Get("Draw.FaceMesh", n, lc > 0 ? lc.ToString(CultureInfo.InvariantCulture) : Loc.Get("Common.Global"), MeshElement, string.IsNullOrWhiteSpace(MeshGroupText) ? "-" : MeshGroupText);
            return n > 0;
        });
    }

    /// <summary>把所选面加入当前网格组名（空 = 从组移除）。不改尺寸/单元。</summary>
    [RelayCommand]
    public void AssignMeshGroup()
    {
        if (SelectedRegions.Count == 0) { LastMessage = Loc.Get("Draw.NeedFace"); return; }
        var ids = SelectedRegions.ToList();
        var g = MeshGroupText ?? "";
        Commit(Loc.Get("Draw.What.MeshGroup"), p =>
        {
            var n = MeshControlService.AssignGroup(p, ids, g);
            LastMessage = string.IsNullOrWhiteSpace(g)
                ? Loc.Get("Draw.UngroupFace", n)
                : Loc.Get("Draw.GroupFace", n, g);
            return n > 0;
        });
    }

    /// <summary>所选面退出各自网格组。</summary>
    [RelayCommand]
    public void UngroupFaces()
    {
        MeshGroupText = "";
        AssignMeshGroup();
    }

    /// <summary>把指定土材料赋给所选面。结构材拒绝。</summary>
    public bool AssignSoilToSelection(long materialId)
    {
        if (SelectedRegions.Count == 0) { LastMessage = Loc.Get("Draw.NeedFace"); return false; }
        var ids = SelectedRegions.ToList();
        var ok = false;
        Commit(Loc.Get("Draw.What.AssignMat"), p =>
        {
            var n = SoilMaterial.AssignToFaces(p, ids, materialId);
            var name = p.Materials.FirstOrDefault(m => m.Id == materialId)?.Name ?? materialId.ToString();
            LastMessage = Loc.Get("Draw.AssignMat", n, name);
            ok = n > 0;
            return n > 0;
        });
        return ok;
    }

    /// <summary>刷新网格组下拉（已有组名）。默认组名由网格窗在组框为空时写入并列入。</summary>
    public void RefreshMeshGroups()
    {
        MeshGroupChoices.Clear();
        if (_project() is { } p)
        {
            foreach (var g in MeshControlService.Groups(p))
                MeshGroupChoices.Add(g.Name);
            // 一维枚取写入 StructMember.Group 后，组名也进下拉（与面网格组并列可选）
            foreach (var (name, _) in StructService.Groups(p))
            {
                if (name == "-" || MeshGroupChoices.Contains(name)) continue;
                MeshGroupChoices.Add(name);
            }
        }
        OnPropertyChanged(nameof(MeshGroupChoices));
    }

    /// <summary>把尚未入库的组名放进下拉，使组框里的默认名也能在列表中看到。</summary>
    public void EnsureMeshGroupChoice(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var n = name.Trim();
        if (MeshGroupChoices.Contains(n)) return;
        MeshGroupChoices.Insert(0, n);
        OnPropertyChanged(nameof(MeshGroupChoices));
    }

    /// <summary>把还没有网格组的面写入组名（已有组的面不动）。返回新写入的面数。</summary>
    public int AssignGroupWhereMissing(IEnumerable<long> regionIds, string group)
    {
        if (string.IsNullOrWhiteSpace(group)) return 0;
        var ids = regionIds.ToList();
        var g = group.Trim();
        var n = 0;
        Commit(Loc.Get("Draw.What.MeshGroup"), p =>
        {
            var missing = ids.Where(id => p.Regions.Any(r => r.Id == id && string.IsNullOrWhiteSpace(r.MeshGroup))).ToList();
            n = missing.Count == 0 ? 0 : MeshControlService.AssignGroup(p, missing, g);
            if (n > 0) LastMessage = Loc.Get("Draw.GroupFace", n, g);
            return n > 0;
        });
        return n;
    }

    /// <summary>所选线播种（段数优先，否则尺寸；均空 = 清除），偏置 = 相邻段公比。可撤销。</summary>
    [RelayCommand]
    public void ApplySeed() => ApplySeedCore(onlyIfNoSeed: false);

    /// <summary>生成网格(线)辅助播种：已有尺寸控制（HasSeed）的边跳过，不被全局播种尺寸盖掉。</summary>
    public void ApplySeedAuxiliary() => ApplySeedCore(onlyIfNoSeed: true);

    void ApplySeedCore(bool onlyIfNoSeed)
    {
        if (Selection.Count == 0) { LastMessage = Loc.Get("Draw.NeedLine"); return; }
        var ids = Selection.ToList();
        int? cnt = Num(SeedCountText) is double c && c >= 1 ? (int)Math.Round(c) : null;
        var size = Num(SeedSizeText);
        var bias = Num(SeedBiasText) ?? 1.0;
        Commit(Loc.Get("Draw.What.Seed"), p =>
        {
            var n = MeshControlService.SetSeed(p, ids, cnt, size, bias, onlyIfNoSeed);
            LastSeedWriteCount = n;
            LastMessage = cnt is null && size is not > 0
                ? Loc.Get("Draw.ClearSeedN", n)
                : Loc.Get("Draw.SeedN", n, (cnt is int k ? Loc.Get("Draw.SeedCount", k) : Loc.Get("Draw.SeedSize", size)) + (Math.Abs(bias - 1) > 1e-12 ? Loc.Get("Draw.SeedBias", bias) : ""));
            return n > 0;
        });
    }

    [RelayCommand]
    public void ClearSeed()
    {
        if (Selection.Count == 0) { LastMessage = Loc.Get("Draw.NeedLine"); return; }
        var ids = Selection.ToList();
        Commit(Loc.Get("Draw.What.ClearSeed"), p => { var n = MeshControlService.SetSeed(p, ids, null, null, null);
            LastSeedWriteCount = n; LastMessage = Loc.Get("Draw.ClearSeedN", n); return n > 0; });
    }

    /// <summary>尺寸控制对话框：对指定边写入播种（不依赖界面 Seed*Text）。</summary>
    public void ApplySeedParams(IEnumerable<long> edgeIds, int? count, double? size, double? bias)
    {
        var ids = edgeIds.Distinct().ToList();
        if (ids.Count == 0) { LastMessage = Loc.Get("Draw.NeedLine"); return; }
        var b = bias ?? 1.0;
        Commit(Loc.Get("Draw.What.Seed"), p =>
        {
            var n = MeshControlService.SetSeed(p, ids, count, size, b);
            LastSeedWriteCount = n;
            LastMessage = count is null && size is not > 0
                ? Loc.Get("Draw.ClearSeedN", n)
                : Loc.Get("Draw.SeedN", n, (count is int k ? Loc.Get("Draw.SeedCount", k) : Loc.Get("Draw.SeedSize", size)) + (Math.Abs(b - 1) > 1e-12 ? Loc.Get("Draw.SeedBias", b) : ""));
            return n > 0;
        });
    }

    /// <summary>尺寸控制：线性梯度(长度)，按边长映射段数与公比。</summary>
    public void ApplySeedGradLength(IEnumerable<long> edgeIds, double startSize, double endSize)
    {
        var ids = edgeIds.Distinct().ToList();
        if (ids.Count == 0) { LastMessage = Loc.Get("Draw.NeedLine"); return; }
        Commit(Loc.Get("Draw.What.Seed"), p =>
        {
            double Len(long id) => LineEditService.CurveOf(p, p.Edges.First(e => e.Id == id))?.Length ?? 0;
            var n = MeshControlService.SetSeedGradLength(p, ids, startSize, endSize, Len);
            LastSeedWriteCount = n;
            LastMessage = Loc.Get("Draw.SeedN", n, Loc.Get("SizeCtrl.Method.GradLen"));
            return n > 0;
        });
    }

    /// <summary>
    /// 线嵌入面：已选直线则嵌入（若已选一面则嵌入该面，否则按中点自动归属）；
    /// 未选线时进入交互——先点已生成面，再点面内直线。
    /// </summary>
    [RelayCommand]
    public void EmbedLines()
    {
        if (Selection.Count > 0)
        {
            var ids = Selection.ToList();
            long? faceId = SelectedRegions.Count == 1 ? SelectedRegions.First() : null;
            Commit(Loc.Get("Draw.What.Embed"), p =>
            {
                var (n, sk) = faceId is long rid
                    ? MeshControlService.EmbedInFace(p, rid, ids, _svc)
                    : MeshControlService.Embed(p, ids, _svc);
                LastMessage = Loc.Get("Draw.EmbedN", n) + (sk.Count > 0 ? Loc.Get("Draw.EmbedSkip", string.Join(Loc.Get("Common.ListSep"), sk)) : "");
                return n > 0;
            });
            Selection.Clear(); Redraw();
            return;
        }
        // 交互：点面 → 点面内直线
        if (SelectedRegions.Count == 1)
        {
            Tool = DrawTool.Embed;
            LastMessage = Loc.Get("Draw.EmbedPickLine", SelectedRegions.First());
            UpdatePrompt(); Redraw();
            return;
        }
        SelectedRegions.Clear(); Selection.Clear();
        Tool = DrawTool.Embed;
        LastMessage = Loc.Get("Draw.EmbedPickFace");
        UpdatePrompt(); Redraw();
    }

    [RelayCommand]
    public void UnembedLines()
    {
        var ids = Selection.ToList();
        Commit(Loc.Get("Draw.What.Unembed"), p => { var n = MeshControlService.Unembed(p, ids); LastMessage = Loc.Get("Draw.UnembedN", n); return n > 0; });
    }

    // ================================================================ 结构单元（第 5 步）
    [ObservableProperty] private string _structTemplate = "";
    [ObservableProperty] private string _structGroupText = "";
    [ObservableProperty] private string _structFixStart = "free";
    [ObservableProperty] private string _structFixEnd = "free";
    /// <summary>网格节点链（折线坐标 "x1,y1; x2,y2; ..."），用于由网格边析取。</summary>
    [ObservableProperty] private string _structChainText = "";
    public IReadOnlyList<string> FixChoices => StructService.Fixities;
    public List<string> TemplateChoices => _project()?.StructTemplates.Select(t => t.Name).ToList() ?? new();
    /// <summary>选中的结构构件（视口高亮、属性面板）。</summary>
    public HashSet<long> SelectedMembers { get; } = new();

    private StructTemplate CurrentTemplate(ProjectData p)
    {
        StructService.EnsureTemplates(p);
        return p.StructTemplates.FirstOrDefault(t => t.Name == StructTemplate) ?? p.StructTemplates[0];
    }

    /// <summary>由所选几何线析取结构构件（模板 = 当前模板；面内线自动嵌入；锚杆按自由段长度打断）。可撤销。</summary>
    [RelayCommand]
    public void ExtractStruct()
    {
        var ids = Selection.ToList();
        if (ids.Count == 0 && string.IsNullOrWhiteSpace(StructChainText)) { LastMessage = Loc.Get("Draw.NeedExtract"); return; }
        Commit(Loc.Get("Draw.What.Extract"), p =>
        {
            var t = CurrentTemplate(p);
            List<StructMember> ms;
            if (ids.Count > 0)
                ms = StructService.ExtractFromLines(p, _svc, ids, t.Id, StructGroupText, StructFixStart, StructFixEnd);
            else
            {
                var chain = StructChainText.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(x =>
                {
                    var v = x.Split(',').Select(z => Num(z) ?? throw new FormatException(Loc.Get("Draw.BadChain"))).ToArray();
                    return new V2(v[0], v[1]);
                }).ToList();
                ms = new() { StructService.ExtractFromChain(p, chain, t.Id, StructGroupText, StructFixStart, StructFixEnd) };
            }
            var q = StructService.Equivalent(p, t);
            LastMessage = Loc.Get("Draw.ExtractN", ms.Count, StructService.TypeLabel(t.Type), t.Name, q.Element, q.A, q.I) +
                          (q.Prestress != 0 ? Loc.Get("Draw.ExtractPre", q.Prestress) : "") + Loc.Get("Draw.ExtractHint");
            SelectedMembers.Clear(); foreach (var m in ms) SelectedMembers.Add(m.Id);
            OnPropertyChanged(nameof(TemplateChoices));
            return ms.Count > 0;
        });
        Selection.Clear(); Redraw();
    }

    /// <summary>
    /// 网格页一维属性：新建模板并赋给所选线，一次撤销。
    /// kind：truss 桁架 | embtruss 植入式桁架 | beam 梁 | embbeam 植入式梁 | pile 桩。
    /// </summary>
    public bool Assign1D(string kind, string name, long? materialId, double a, double i, double d, double spacing, double e)
    {
        var ids = Selection.ToList();
        if (ids.Count == 0) { LastMessage = Loc.Get("Prop1D.NeedLine"); return false; }
        var ok = false;
        Commit(Loc.Get("Prop1D.What"), p =>
        {
            var label = Loc.Get("Prop1D.Kind." + kind);
            var t = new StructTemplate
            {
                Id = GeometryService.NextId(p.StructTemplates.Select(x => x.Id)),
                Name = UniqueTemplateName(p, string.IsNullOrWhiteSpace(name) ? label : name.Trim()),
                MaterialId = materialId,
                E = e > 0 ? e : 30e9,
                Spacing = spacing > 0 ? spacing : 1,
            };
            switch (kind)
            {
                case "truss":
                    t.Type = "strut"; t.Element = "truss"; t.A = a;
                    break;
                case "embtruss":
                    t.Type = "anchor"; t.Element = "truss"; t.A = a; t.FreeLength = 0;
                    break;
                case "beam":
                case "embbeam":
                    t.Type = "beam"; t.Element = "beam"; t.A = a; t.I = i;
                    break;
                case "pile":
                    t.Type = "pile"; t.Element = "beam"; t.D = d;
                    break;
                default:
                    throw new ArgumentException(kind);
            }
            p.StructTemplates.Add(t);
            var ms = StructService.ExtractFromLines(p, _svc, ids, t.Id, label);
            var q = StructService.Equivalent(p, t);
            LastMessage = Loc.Get("Prop1D.Assigned", ms.Count, t.Name, q.A, q.I);
            SelectedMembers.Clear();
            foreach (var m in ms) SelectedMembers.Add(m.Id);
            OnPropertyChanged(nameof(TemplateChoices));
            ok = ms.Count > 0;
            return ok;
        });
        if (ok) { Selection.Clear(); Redraw(); GeomPicked?.Invoke(); }
        return ok;
    }

    /// <summary>模板名重复时在后面加序号。</summary>
    private static string UniqueTemplateName(ProjectData p, string name)
    {
        if (!p.StructTemplates.Any(x => x.Name == name)) return name;
        var n = 2;
        while (p.StructTemplates.Any(x => x.Name == name + " " + n)) n++;
        return name + " " + n;
    }

    /// <summary>把已有一维属性（构件模板）赋给所选线。一次撤销。
    /// group：网格组名（写入 StructMember.Group）；空则用类型标签。</summary>
    public bool AssignTemplate(long templateId, string? group = null)
    {
        var ids = Selection.ToList();
        if (ids.Count == 0) { LastMessage = Loc.Get("Prop1D.NeedLine"); return false; }
        var ok = false;
        Commit(Loc.Get("Prop1D.What"), p =>
        {
            var t = p.StructTemplates.FirstOrDefault(x => x.Id == templateId) ?? throw new InvalidOperationException(Loc.Get("Prop.Missing"));
            var g = string.IsNullOrWhiteSpace(group) ? StructService.TypeLabel(t.Type) : group.Trim();
            var ms = StructService.ExtractFromLines(p, _svc, ids, t.Id, g);
            var q = StructService.Equivalent(p, t);
            LastMessage = Loc.Get("Prop1D.Assigned", ms.Count, t.Name, q.A, q.I);
            SelectedMembers.Clear();
            foreach (var m in ms) SelectedMembers.Add(m.Id);
            OnPropertyChanged(nameof(TemplateChoices));
            ok = ms.Count > 0;
            return ok;
        });
        if (ok) { Selection.Clear(); Redraw(); GeomPicked?.Invoke(); }
        return ok;
    }

    /// <summary>结构析取引导：切到选择工具 + 线过滤，提示在视口点选/框选要析取的几何线。</summary>
    [RelayCommand]
    public void PickStructLines()
    {
        SetTool("Select");
        SelectionFilter = SelectionFilterKind.Line;
        LastMessage = Loc.Get("Struct.PickHint");
    }

    /// <summary>删除所选构件（或所选线所属构件）。几何线保留。可撤销。</summary>
    [RelayCommand]
    public void DeleteStruct()
    {
        var p0 = _project(); if (p0 == null) return;
        var ids = SelectedMembers.Union(StructService.MembersOfEdges(p0, Selection)).ToList();
        if (ids.Count == 0) { LastMessage = Loc.Get("Draw.NeedMember"); return; }
        Commit(Loc.Get("Draw.What.DelMember"), p => { var n = StructService.Delete(p, ids); LastMessage = Loc.Get("Draw.DelMember", n); return n > 0; });
        SelectedMembers.Clear(); Redraw();
    }

    [ObservableProperty] private DrawTool _tool = DrawTool.Select;
    [ObservableProperty] private string _prompt = "";
    [ObservableProperty] private string _coordText = "";
    [ObservableProperty] private string _commandText = "";
    [ObservableProperty] private bool _snapEnabled = true;
    [ObservableProperty] private bool _snapEnd = true;
    [ObservableProperty] private bool _snapMid = true;
    [ObservableProperty] private bool _snapIntersection = true;
    [ObservableProperty] private bool _snapGrid = false;
    [ObservableProperty] private bool _ortho = false;
    [ObservableProperty] private double _gridSpacing = 1.0;
    [ObservableProperty] private OverlayModel _overlay = new();
    [ObservableProperty] private string _lastMessage = "";

    /// <summary>每像素对应的世界长度（视口在缩放后设置），用于拾取/捕捉容差。</summary>
    public double PixelSize { get; set; } = 0.05;
    public double PickPixels { get; set; } = 8;
    private V2? _measureA;
    private V2? _measureB;
    private double Tol => PickPixels * PixelSize;

    partial void OnToolChanged(DrawTool value) { ResetState(); UpdatePrompt(); Redraw(); }
    partial void OnOrthoChanged(bool value) => LastMessage = Loc.Get(value ? "Draw.OrthoOn" : "Draw.OrthoOff");

    public void Invalidate()
    {
        _curves = null; _ints = null;
        var p = _project();
        if (p != null)
        {
            Selection.IntersectWith(p.Edges.Select(e => e.Id)); SelectedRegions.IntersectWith(p.Regions.Select(r => r.Id)); SelectedPoints.IntersectWith(p.Points.Select(q => q.Id));
            SelectedMembers.IntersectWith(p.StructMembers.Select(m => m.Id));
            OnPropertyChanged(nameof(TemplateChoices));
            if (!p.StructTemplates.Any(t => t.Name == StructTemplate) && p.StructTemplates.Count > 0) StructTemplate = p.StructTemplates[0].Name;
        }
        Redraw();
    }

    private Dictionary<long, Curve> Curves => _curves ??= _project() is { } p ? LineEditService.Curves(p) : new();
    private List<V2> Ints => _ints ??= Geom.AllIntersections(Curves.Values.ToList());

    // ================================================================ 输入事件
    public void MouseMove(V2 w)
    {
        _cursor = w;
        CoordText = string.Create(CultureInfo.InvariantCulture, $"X = {w.X:F3}   Y = {w.Y:F3}");
        Redraw();
    }

    /// <summary>后处理拾取（剖面线 / 查询）：返回 true 表示点击已被后处理消费。</summary>
    public Func<V2, bool>? PostClick { get; set; }
    public Func<bool>? PostFinish { get; set; }
    /// <summary>对话框/外部工具橡皮筋：按当前光标返回预览折线（世界坐标）。非空时与工具态预览合并绘制。</summary>
    public Func<V2, IReadOnlyList<V2[]>>? PreviewOverlay { get; set; }

    public void LeftDown(V2 w, bool ctrl = false)
    {
        _cursor = w;
        // Dialog draw (PostClick) stays in Select tool but still needs object snap.
        if (PostClick != null)
        {
            var (sp, _) = SnapWorld(w);
            _cursor = sp;
            if (PostClick.Invoke(sp) == true) { Redraw(); return; }
        }
        if (IsSelecting) { _down = w; _downCtrl = ctrl; Redraw(); return; }
        Click(Resolve(w).P);
    }

    public void LeftUp(V2 w, bool ctrl = false)
    {
        _cursor = w;
        if (!IsSelecting || _down is not V2 d) return;
        _down = null;
        LastSelectBox = null;
        LastClickPoint = null;
        var p = _project(); if (p == null) return;
        if (!(ctrl || _downCtrl))
        {
            Selection.Clear(); SelectedRegions.Clear(); SelectedPoints.Clear();
            SelectedElements.Clear(); SelectedMeshGroups.Clear(); SelectedMeshNodes.Clear();
        }
        var allowLine = SelectionFilter is SelectionFilterKind.All or SelectionFilterKind.Line;
        var allowFace = SelectionFilter is SelectionFilterKind.All or SelectionFilterKind.Face;
        var allowPoint = SelectionFilter is SelectionFilterKind.All or SelectionFilterKind.Point;
        var meshMode = SelectionFilter is SelectionFilterKind.Mesh;
        var meshGroupMode = SelectionFilter is SelectionFilterKind.MeshGroup;
        var nodeMode = SelectionFilter is SelectionFilterKind.Box;
        if (d.Dist(w) <= 4 * PixelSize) LastClickPoint = w;
        if (d.Dist(w) > 4 * PixelSize)
        {
            bool crossing = CrossingSelect;
            var lo = new V2(Math.Min(d.X, w.X), Math.Min(d.Y, w.Y));
            var hi = new V2(Math.Max(d.X, w.X), Math.Max(d.Y, w.Y));
            LastSelectBox = (lo, hi);
            if (allowLine)
                foreach (var id in LineEditService.BoxSelect(p, d, w, crossing)) Selection.Add(id);
            if (allowPoint)
                foreach (var q in p.Points)
                    if (q.X >= lo.X && q.X <= hi.X && q.Y >= lo.Y && q.Y <= hi.Y
                        && !(allowLine && PointLeaksToUnselectedEdge(p, q.Id)))
                        SelectedPoints.Add(q.Id);
            if (allowFace)
            {
                foreach (var r in p.Regions)
                {
                    if (RegionHitsBox(p, r.Id, lo, hi, crossing)) SelectedRegions.Add(r.Id);
                    else if (allowLine)
                    {
                        var outer = p.Loops.FirstOrDefault(l => l.RegionId == r.Id && l.Role == "outer");
                        if (outer != null && GeometryService.ParseEdges(outer.EdgesJson).All(v => Selection.Contains(Math.Abs(v))))
                            SelectedRegions.Add(r.Id);
                    }
                }
            }
            if (nodeMode)
            {
                foreach (var nid in MeshNodesInBox(lo, hi)) SelectedMeshNodes.Add(nid);
                LastMessage = Loc.Get("Pick.NodeBoxSet", lo.X, lo.Y, hi.X, hi.Y);
            }
            else if (meshMode)
            {
                foreach (var ei in MeshElementsInBox(lo, hi, crossing)) SelectedElements.Add(ei);
                LastMessage = Loc.Get("Sel.Mesh.Box", SelectedElements.Count);
            }
            else if (meshGroupMode)
            {
                foreach (var g in MeshGroupsInBox(p, lo, hi, crossing)) SelectedMeshGroups.Add(g);
                SyncRegionsFromMeshGroups(p);
                LastMessage = Loc.Get("Sel.MeshGroup.Box", SelectedMeshGroups.Count);
            }
            else
                LastMessage = Loc.Get(crossing ? "Draw.SelCross" : "Draw.SelWin", Selection.Count + SelectedRegions.Count + SelectedPoints.Count);
        }
        else if (allowLine && LineEditService.Pick(p, w, Tol) is long id)
        {
            if ((ctrl || _downCtrl) && Selection.Contains(id)) Selection.Remove(id); else Selection.Add(id);
            LastMessage = Loc.Get("Draw.SelN", Selection.Count, id);
        }
        else if (allowPoint && PickPoint(p, w, Tol) is long pid)
        {
            if ((ctrl || _downCtrl) && SelectedPoints.Contains(pid)) SelectedPoints.Remove(pid); else SelectedPoints.Add(pid);
            LastMessage = Loc.Get("Draw.SelPoint", SelectedPoints.Count, pid);
        }
        else if (allowFace && MeshControlService.RegionAt(p, w) is long rid)
        {
            if ((ctrl || _downCtrl) && SelectedRegions.Contains(rid)) SelectedRegions.Remove(rid); else SelectedRegions.Add(rid);
            LastMessage = Loc.Get("Draw.SelFace", string.Join(",", SelectedRegions.Select(x => "R" + x)));
        }
        else if (nodeMode && LastClickPoint is not null)
        {
            if (PickMeshNode(w, Tol) is int nid)
            {
                if ((ctrl || _downCtrl) && SelectedMeshNodes.Contains(nid)) SelectedMeshNodes.Remove(nid);
                else SelectedMeshNodes.Add(nid);
                LastMessage = Loc.Get("Sel.Node.Pick", nid, SelectedMeshNodes.Count);
            }
            else
                LastMessage = Loc.Get("Pick.NodeClickSet");
        }
        else if (meshMode)
        {
            if (PickMeshElement(w) is int ei)
            {
                if ((ctrl || _downCtrl) && SelectedElements.Contains(ei)) SelectedElements.Remove(ei);
                else SelectedElements.Add(ei);
                LastMessage = Loc.Get("Sel.Mesh.Pick", ei + 1, SelectedElements.Count);
            }
            else
                LastMessage = Loc.Get("Sel.Mesh.Miss");
        }
        else if (meshGroupMode)
        {
            if (MeshControlService.RegionAt(p, w) is long grid
                && p.Regions.FirstOrDefault(r => r.Id == grid) is { } rr
                && !string.IsNullOrWhiteSpace(rr.MeshGroup))
            {
                var g = rr.MeshGroup!;
                if ((ctrl || _downCtrl) && SelectedMeshGroups.Contains(g)) SelectedMeshGroups.Remove(g);
                else SelectedMeshGroups.Add(g);
                SyncRegionsFromMeshGroups(p);
                LastMessage = Loc.Get("Sel.MeshGroup.Pick", g, SelectedMeshGroups.Count);
            }
            else
                LastMessage = Loc.Get("Sel.MeshGroup.Miss");
        }
        UpdatePrompt();
        Redraw();
        if (Tool == DrawTool.Face && !FaceDeferGenerate && Selection.Count > 0 && d.Dist(w) > 4 * PixelSize) FacesFromSelection();
        GeomPicked?.Invoke();
    }

    /// <summary>视口点选或框选结束后刷新属性窗。</summary>
    public Action? GeomPicked { get; set; }

    /// <summary>最近一次橡皮筋框选世界坐标范围（点选时为 null）。</summary>
    public (V2 Lo, V2 Hi)? LastSelectBox { get; private set; }

    /// <summary>最近一次点选（非框选）世界坐标；框选时为 null。节点模式用它吸附网格节点。</summary>
    public V2? LastClickPoint { get; private set; }


    /// <summary>开始边界/荷载「选择目标」前清空，避免沿用上一次框选/点选造成假 BOX。</summary>
    public void ClearLastPickBox()
    {
        LastSelectBox = null;
        LastClickPoint = null;
    }

    /// <summary>拾取最近几何点（容差内）。</summary>
    
    void SyncRegionsFromMeshGroups(ProjectData p)
    {
        SelectedRegions.Clear();
        foreach (var r in p.Regions)
            if (!string.IsNullOrWhiteSpace(r.MeshGroup) && SelectedMeshGroups.Contains(r.MeshGroup))
                SelectedRegions.Add(r.Id);
    }

    IEnumerable<int> MeshNodesInBox(V2 lo, V2 hi)
    {
        var mesh = MeshProvider?.Invoke();
        if (mesh == null) yield break;
        foreach (var (nid, n) in mesh.Nodes)
            if (n.X >= lo.X && n.X <= hi.X && n.Y >= lo.Y && n.Y <= hi.Y)
                yield return nid;
    }

    int? PickMeshNode(V2 w, double tol)
    {
        var mesh = MeshProvider?.Invoke();
        if (mesh == null || mesh.Nodes.Count == 0) return null;
        int? best = null; var bd = tol;
        foreach (var (nid, n) in mesh.Nodes)
        {
            var d = new V2(n.X, n.Y).Dist(w);
            if (d <= bd) { bd = d; best = nid; }
        }
        return best;
    }

    int? PickMeshElement(V2 w)
    {
        var mesh = MeshProvider?.Invoke();
        if (mesh == null) return null;
        for (int k = mesh.Elements.Count - 1; k >= 0; k--)
            if (PointInElement(mesh, k, w)) return k;
        return null;
    }

    IEnumerable<int> MeshElementsInBox(V2 lo, V2 hi, bool crossing)
    {
        var mesh = MeshProvider?.Invoke();
        if (mesh == null) yield break;
        for (int k = 0; k < mesh.Elements.Count; k++)
        {
            var pts = ElementPoints(mesh, k);
            if (pts.Count == 0) continue;
            if (crossing)
            {
                if (pts.Any(q => q.X >= lo.X && q.X <= hi.X && q.Y >= lo.Y && q.Y <= hi.Y)
                    || PointInElement(mesh, k, new V2((lo.X + hi.X) * 0.5, (lo.Y + hi.Y) * 0.5)))
                    yield return k;
            }
            else if (pts.All(q => q.X >= lo.X && q.X <= hi.X && q.Y >= lo.Y && q.Y <= hi.Y))
                yield return k;
        }
    }

    IEnumerable<string> MeshGroupsInBox(ProjectData p, V2 lo, V2 hi, bool crossing)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in p.Regions)
        {
            if (string.IsNullOrWhiteSpace(r.MeshGroup)) continue;
            if (!RegionHitsBox(p, r.Id, lo, hi, crossing)) continue;
            if (seen.Add(r.MeshGroup!)) yield return r.MeshGroup!;
        }
    }

    static List<V2> ElementPoints(MeshGeometryData mesh, int index)
    {
        var list = new List<V2>();
        if (index < 0 || index >= mesh.Elements.Count) return list;
        var el = mesh.Elements[index];
        var ids = el.D is int d ? new[] { el.A, el.B, el.C, d } : new[] { el.A, el.B, el.C };
        foreach (var id in ids)
            if (mesh.Nodes.TryGetValue(id, out var n)) list.Add(new V2(n.X, n.Y));
        return list;
    }

    static bool PointInElement(MeshGeometryData mesh, int index, V2 w)
    {
        var pts = ElementPoints(mesh, index);
        if (pts.Count < 3) return false;
        for (int t = 1; t + 1 < pts.Count; t++)
            if (PointInTri(w, pts[0], pts[t], pts[t + 1])) return true;
        return false;
    }

    static bool PointInTri(V2 p, V2 a, V2 b, V2 c)
    {
        var c1 = (b - a).Cross(p - a);
        var c2 = (c - b).Cross(p - b);
        var c3 = (a - c).Cross(p - c);
        bool hasNeg = c1 < -1e-14 || c2 < -1e-14 || c3 < -1e-14;
        bool hasPos = c1 > 1e-14 || c2 > 1e-14 || c3 > 1e-14;
        return !(hasNeg && hasPos);
    }

private static long? PickPoint(ProjectData p, V2 w, double tol)
    {
        long? best = null; var bd = tol;
        foreach (var q in p.Points)
        {
            var d = new V2(q.X, q.Y).Dist(w);
            if (d <= bd) { bd = d; best = q.Id; }
        }
        return best;
    }

    /// <summary>面是否与选择框相交（crossing）或完全落入（窗选）。</summary>
    private static bool RegionHitsBox(ProjectData p, long rid, V2 lo, V2 hi, bool crossing)
    {
        var outer = p.Loops.FirstOrDefault(l => l.RegionId == rid && l.Role == "outer");
        if (outer == null) return false;
        var poly = GeometryService.TessellateLoop(p, outer, 24);
        if (poly.Count == 0) return false;
        static bool In(V2 pt, V2 a, V2 b) => pt.X >= a.X && pt.X <= b.X && pt.Y >= a.Y && pt.Y <= b.Y;
        var pts = poly.Select(v => new V2(v.X, v.Y)).ToList();
        if (crossing)
        {
            if (pts.Any(pt => In(pt, lo, hi))) return true;
            var mid = new V2((lo.X + hi.X) * 0.5, (lo.Y + hi.Y) * 0.5);
            return FaceFinder.PointInPolygon(mid, pts);
        }
        return pts.All(pt => In(pt, lo, hi));
    }

    public void DoubleClick(V2 w) { if (PostFinish?.Invoke() == true) return; if (Tool == DrawTool.Polyline) Finish(); }
    public void RightClick() { if (PostFinish?.Invoke() == true) return; Finish(); }
    [RelayCommand]
    public void Enter()
    {
        if (!string.IsNullOrWhiteSpace(CommandText))
        {
            var t = CommandText.Trim();
            Submit(t);
            CommandText = "";
            return;
        }
        if (Tool != DrawTool.Select && (_pts.Count > 0 || _down != null)) { Finish(); return; }
        RepeatLast();
    }

    /// <summary>空格重复上一条命令（选择工具且命令行为空时）。</summary>
    [RelayCommand]
    public void RepeatLast()
    {
        if (string.IsNullOrWhiteSpace(LastCommand)) { Finish(); return; }
        Submit(LastCommand);
    }

    void RememberCommand(string t)
    {
        if (string.IsNullOrWhiteSpace(t)) return;
        if (Geom.ParseCoord(t.Trim(), null) is not null) return;
        var up = t.Trim().ToUpperInvariant();
        if (up is "S" or "SEL" or "SELECT" or "U" or "UNDO" or "REDO" or "F8" or "ORTHO" or "SNAP") return;
        if (up.StartsWith("GRID")) return;
        LastCommand = t.Trim();
    }

    [RelayCommand]
    public void Escape()
    {
        if (Tool == DrawTool.Embed)
        {
            // 退出嵌入交互：清掉临时面选，回到选择工具
            Selection.Clear(); SelectedRegions.Clear();
            Tool = DrawTool.Select;
            ResetState(); UpdatePrompt(); Redraw();
            return;
        }
        if (Tool == DrawTool.Select) { Selection.Clear(); SelectedRegions.Clear(); SelectedPoints.Clear(); SelectedElements.Clear(); SelectedMeshGroups.Clear(); SelectedMeshNodes.Clear(); _down = null; _measureA = null; _measureB = null; }
        Tool = DrawTool.Select;
        ResetState(); UpdatePrompt(); Redraw();
    }

    /// <summary>命令行：工具别名、坐标（x,y / @dx,dy / @L&lt;a）、半径数值、U/REDO 等。</summary>
    public void Submit(string text)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) { Finish(); return; }
        RememberCommand(t);
        var up = t.ToUpperInvariant();
        if (Tool == DrawTool.Polyline && up == "C" && _pts.Count >= 2) { AddSeg(new Curve(_pts[^1], _pts[0])); ResetState(); UpdatePrompt(); Redraw(); return; }
        if (Tool == DrawTool.Circle && _pts.Count == 1 && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var rad))
        {
            if (rad > 0) Commit(Loc.Get("Draw.What.Circle"), p => _svc.AddCurves(p, Geom.Circle(_pts[0], rad), "draw", GeomGroups.Normalize(DrawGeomGroup)));
            ResetState(); UpdatePrompt(); Redraw(); return;
        }
        if (up.StartsWith("GRID") && double.TryParse(up[4..].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var g) && g > 0)
        { GridSpacing = g; SnapGrid = true; LastMessage = Loc.Get("Draw.GridSp", g); return; }
        switch (up)
        {
            case "L": case "LINE": Tool = DrawTool.Line; return;
            case "PL": case "PLINE": Tool = DrawTool.Polyline; return;
            case "REC": case "RECT": Tool = DrawTool.Rect; return;
            case "C": case "CIRCLE": Tool = DrawTool.Circle; return;
            case "A": case "ARC": Tool = DrawTool.Arc3P; return;
            case "AC": Tool = DrawTool.ArcCSE; return;
            case "M": case "MOVE": Tool = DrawTool.Move; return;
            case "CO": case "COPY": Tool = DrawTool.Copy; return;
            case "BR": case "BREAK": Tool = DrawTool.Break; return;
            case "BRI": BreakIntersections(); return;
            case "XS": case "XSPLIT": case "交叉分割": CrossSplit(); return;
            case "SF": case "SPLITFACE": case "用线分割面":
                if (Selection.Count == 0) { LastMessage = Loc.Get("SplitFace.Dlg.Hint"); return; }
                SplitFacesByLines(); return;
            case "F": case "FACE": case "REG": FacesFromSelection(); return;
            case "TR": case "TRIM": Tool = DrawTool.Trim; return;
            case "EX": case "EXTEND": Tool = DrawTool.Extend; return;
            case "E": case "DEL": case "ERASE": DeleteSelected(); return;
            case "S": case "SEL": Tool = DrawTool.Select; return;
            case "DI": case "DIST": case "MEASURE": case "测量": Tool = DrawTool.Measure; return;
            case "EM": case "EMBED": case "嵌入": EmbedLines(); return;
            case "U": case "UNDO": Undo(); return;
            case "REDO": Redo(); return;
            case "F8": case "ORTHO": Ortho = !Ortho; return;
            case "SNAP": SnapEnabled = !SnapEnabled; return;
        }
        var last = _base is V2 b && (Tool is DrawTool.Move or DrawTool.Copy) ? b : (_pts.Count > 0 ? _pts[^1] : (V2?)null);
        if (Geom.ParseCoord(t, last) is V2 pt) { _cursor = pt; Click(pt); return; }
        LastMessage = Loc.Get("Draw.Unknown", t);
    }

    // ================================================================ 命令
    [RelayCommand] public void SetTool(string name)
    {
        if (!Enum.TryParse<DrawTool>(name, true, out var t)) return;
        Tool = t;
        RememberCommand(name);
    }
    [RelayCommand] public void ToggleOrtho() => Ortho = !Ortho;
    [RelayCommand] public void ToggleSnap() => SnapEnabled = !SnapEnabled;

    /// <summary>按当前过滤器全选点/线/面。</summary>
    [RelayCommand]
    public void SelectAll()
    {
        var p = _project(); if (p == null) return;
        var allowLine = SelectionFilter is SelectionFilterKind.All or SelectionFilterKind.Line;
        var allowFace = SelectionFilter is SelectionFilterKind.All or SelectionFilterKind.Face;
        var allowPoint = SelectionFilter is SelectionFilterKind.All or SelectionFilterKind.Point;
        if (SelectionFilter == SelectionFilterKind.Mesh)
        {
            SelectedElements.Clear();
            var mesh = MeshProvider?.Invoke();
            if (mesh != null) for (int i = 0; i < mesh.Elements.Count; i++) SelectedElements.Add(i);
            LastMessage = Loc.Get("Sel.Mesh.Box", SelectedElements.Count);
        }
        else if (SelectionFilter == SelectionFilterKind.MeshGroup)
        {
            SelectedMeshGroups.Clear();
            foreach (var (name, _) in MeshControlService.Groups(p))
                if (!string.IsNullOrWhiteSpace(name)) SelectedMeshGroups.Add(name);
            SyncRegionsFromMeshGroups(p);
            LastMessage = Loc.Get("Sel.MeshGroup.Box", SelectedMeshGroups.Count);
        }
        else if (SelectionFilter == SelectionFilterKind.Box)
        {
            SelectedMeshNodes.Clear();
            var mesh = MeshProvider?.Invoke();
            if (mesh != null) foreach (var nid in mesh.Nodes.Keys) SelectedMeshNodes.Add(nid);
            LastMessage = Loc.Get("Sel.Node.All", SelectedMeshNodes.Count);
        }
        else
        {
            if (allowLine) { Selection.Clear(); foreach (var e in p.Edges) Selection.Add(e.Id); }
            if (allowFace) { SelectedRegions.Clear(); foreach (var r in p.Regions) SelectedRegions.Add(r.Id); }
            if (allowPoint) { SelectedPoints.Clear(); foreach (var q in p.Points) SelectedPoints.Add(q.Id); }
            LastMessage = Loc.Get("Sel.AllDone", Selection.Count, SelectedRegions.Count, SelectedPoints.Count);
        }
        Redraw();
    }

    /// <summary>清除全部选择。</summary>
    [RelayCommand]
    public void ClearSelection()
    {
        Selection.Clear(); SelectedRegions.Clear(); SelectedPoints.Clear(); SelectedMembers.Clear();
        SelectedElements.Clear(); SelectedMeshGroups.Clear(); SelectedMeshNodes.Clear();
        LastMessage = Loc.Get("Sel.Cleared");
        Redraw();
    }

    /// <summary>切换交叉选择模式。</summary>
    [RelayCommand]
    public void ToggleCrossingSelect() => CrossingSelect = !CrossingSelect;


    public bool CanUndo => (CanEdit == null || CanEdit()) && _svc.CanUndo;
    public bool CanRedo => (CanEdit == null || CanEdit()) && _svc.CanRedo;
    private bool CanDeleteSelected() => CanEdit == null || CanEdit();

    /// <summary>历史栈变化后刷新工具栏/快捷键 Enabled。</summary>
    public void NotifyUndoCanExecute()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        UndoCommand.NotifyCanExecuteChanged();
        RedoCommand.NotifyCanExecuteChanged();
        DeleteSelectedCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanUndo))]
    public void Undo()
    {
        if (!AllowEdit()) return;
        var p = _project(); if (p == null) return;
        ResetState();
        _beforeEdit?.Invoke();
        if (_svc.Undo(p)) { LastMessage = Loc.Get("Draw.Undo"); Notify(LastMessage); }
        else LastMessage = Loc.Get("Draw.NoUndo");
        NotifyUndoCanExecute();
    }

    [RelayCommand(CanExecute = nameof(CanRedo))]
    public void Redo()
    {
        if (!AllowEdit()) return;
        var p = _project(); if (p == null) return;
        ResetState();
        _beforeEdit?.Invoke();
        if (_svc.Redo(p)) { LastMessage = Loc.Get("Draw.Redo"); Notify(LastMessage); }
        else LastMessage = Loc.Get("Draw.NoRedo");
        NotifyUndoCanExecute();
    }

    private bool HasGeomSelection => Selection.Count > 0 || SelectedPoints.Count > 0 || SelectedRegions.Count > 0;
    private int GeomSelectionCount => Selection.Count + SelectedRegions.Count + SelectedPoints.Count;

    /// <summary>
    /// 框选时该点是否只被「未选中的线」引用。
    /// 「全部几何」下框内端点若同时属于未选中线，删除会连带删线、移动会把未选线拽变形；
    /// 这类点不进 <see cref="SelectedPoints"/>，让选择严格跟随用户框到的线。
    /// </summary>
    private bool PointLeaksToUnselectedEdge(ProjectData p, long pointId)
    {
        var sel = Selection;
        foreach (var e in p.Edges)
        {
            if (e.StartId != pointId && e.EndId != pointId) continue;
            if (!sel.Contains(e.Id)) return true;
        }
        return false;
    }

    [RelayCommand(CanExecute = nameof(CanDeleteSelected))]
    public void DeleteSelected()
    {
        if (!AllowEdit()) return;
        if (!HasGeomSelection) { LastMessage = Loc.Get("Draw.NeedSel"); return; }
        var edges = Selection.ToList();
        var points = SelectedPoints.ToList();
        var regions = SelectedRegions.ToList();
        Commit(Loc.Get("Draw.What.Delete"), p =>
        {
            var (de, dp, dr, se, sp) = _svc.DeleteSelection(p, edges, points, regions);
            LastMessage = Loc.Get("Draw.DelGeom", de, dp, dr)
                + (se > 0 ? Loc.Get("Draw.DelKept", se) : "")
                + (sp > 0 ? Loc.Get("Draw.DelPointKept", sp) : "");
            return de + dp + dr > 0;
        });
        Selection.Clear(); SelectedPoints.Clear(); SelectedRegions.Clear();
        Redraw();
    }

    [RelayCommand]
    public void BreakIntersections()
    {
        var ids = Selection.ToList();
        Commit(Loc.Get("Draw.What.BreakI"), p => { var n = _svc.BreakAtIntersections(p, ids); LastMessage = Loc.Get("Draw.BreakN", n); return n > 0; });
        RememberCommand("BRI");
        Selection.Clear(); Redraw();
    }

    /// <summary>交叉分割：所选线（未选=全部）与相交线在交点断开，原线不保留为连续实体。</summary>
    [RelayCommand]
    public void CrossSplit()
    {
        var ids = Selection.ToList();
        Commit(Loc.Get("Draw.What.Cross"), p =>
        {
            var n = new FaceService(_svc).CrossSplit(p, ids.Count > 0 ? ids : null);
            LastMessage = Loc.Get("Draw.CrossN", n);
            return n > 0;
        });
        RememberCommand("XS");
        Selection.Clear(); Redraw();
    }

    /// <summary>用线分割面：选中线切开所穿过的已有区域；材料/边界/荷载随新面走。画线不会自动切面。</summary>
    [RelayCommand]
    public void SplitFacesByLines()
    {
        if (Selection.Count == 0) { LastMessage = Loc.Get("Draw.NeedSplit"); return; }
        var ids = Selection.ToList();
        // 若已选面则只切这些面；未选面则切切割线穿过的全部区域（与旧行为一致）
        var faceIds = SelectedRegions.Count > 0 ? SelectedRegions.ToList() : null;
        Commit(Loc.Get("Draw.What.SplitF"), p =>
        {
            var r = new FaceService(_svc).SplitFacesByLines(p, ids, faceIds);
            LastFaceReport = new FaceBuildReport(r.NewFaces, 0, 0, r.SplitEdges, new(), r.NewRegionIds, r.Message);
            LastMessage = r.Message;
            return r.SplitRegions > 0;
        });
        RememberCommand("SF");
        Selection.Clear(); SelectedRegions.Clear(); Redraw();
    }

    // ================================================================ 内部
    private bool IsSelecting => Tool is DrawTool.Select or DrawTool.Face || (Tool is DrawTool.Move or DrawTool.Copy && _base == null && _stageSelect);
    private bool _stageSelect;

    /// <summary>
    /// Object snap (not disabled by Select/Face). Compact draw dialog PostClick/PreviewOverlay use this
    /// so pick and rubber-band preview snap to existing geometry (end first; mid/int/center/nearest).
    /// </summary>
    /// <param name="orthoFrom">Ortho anchor; null uses current draw anchor (Move/Copy base or last pick).</param>
    public (V2 P, SnapKind Kind) SnapWorld(V2 w, V2? orthoFrom = null)
    {
        V2? last = orthoFrom
            ?? ((Tool is DrawTool.Move or DrawTool.Copy) ? _base : (_pts.Count > 0 ? _pts[^1] : null));
        if (SnapEnabled)
        {
            var modes = (SnapEnd ? SnapModes.End : 0) | (SnapMid ? SnapModes.Mid : 0) | (SnapIntersection ? SnapModes.Intersection : 0)
                        | SnapModes.Center | SnapModes.Nearest;
            var s = Geom.Snap(w, Tol, Curves.Values.ToList(), modes, 0, Ints);
            if (s.Kind != SnapKind.None) return s;
        }
        var q = w;
        if (Ortho && last is V2 l) q = Geom.Ortho(l, q);
        if (SnapEnabled && SnapGrid && GridSpacing > 0)
        {
            var g = Geom.GridSnap(q, GridSpacing);
            if (Ortho && last is V2 l2) g = Geom.Ortho(l2, g);
            return (g, SnapKind.Grid);
        }
        return (q, SnapKind.None);
    }

    private (V2 P, SnapKind Kind) Resolve(V2 w)
    {
        if (IsSelecting || Tool is DrawTool.Trim or DrawTool.Extend) return (w, SnapKind.None);
        return SnapWorld(w);
    }

    private void Click(V2 p)
    {
        switch (Tool)
        {
            case DrawTool.Line:
                if (_pts.Count == 0) _pts.Add(p);
                else { AddSeg(new Curve(_pts[0], p)); _pts.Clear(); }
                break;
            case DrawTool.Polyline:
                if (_pts.Count > 0 && p.Dist(_pts[^1]) < 1e-9) break;
                if (_pts.Count > 0) AddSeg(new Curve(_pts[^1], p));
                _pts.Add(p);
                break;
            case DrawTool.Rect:
                if (_pts.Count == 0) _pts.Add(p);
                else
                {
                    var a = _pts[0];
                    if (Math.Abs(a.X - p.X) > 1e-9 && Math.Abs(a.Y - p.Y) > 1e-9) Commit(Loc.Get("Draw.What.Rect"), q => _svc.AddCurves(q, Geom.Rect(a, p), "draw", GeomGroups.Normalize(DrawGeomGroup)));
                    _pts.Clear();
                }
                break;
            case DrawTool.Circle:
                if (_pts.Count == 0) _pts.Add(p);
                else { var c = _pts[0]; var r = c.Dist(p); if (r > 1e-9) Commit(Loc.Get("Draw.What.Circle"), q => _svc.AddCurves(q, Geom.Circle(c, r), "draw", GeomGroups.Normalize(DrawGeomGroup))); _pts.Clear(); }
                break;
            case DrawTool.Arc3P:
                _pts.Add(p);
                if (_pts.Count == 3)
                {
                    var arc = Geom.Arc3P(_pts[0], _pts[1], _pts[2]);
                    if (arc != null) Commit(Loc.Get("Draw.What.Arc"), q => _svc.AddCurves(q, arc, "draw", GeomGroups.Normalize(DrawGeomGroup))); else LastMessage = Loc.Get("Draw.NoArc");
                    _pts.Clear();
                }
                break;
            case DrawTool.ArcCSE:
                _pts.Add(p);
                if (_pts.Count == 3)
                {
                    var arc = Geom.ArcCSE(_pts[0], _pts[1], _pts[2]);
                    if (arc != null) Commit(Loc.Get("Draw.What.Arc"), q => _svc.AddCurves(q, arc, "draw", GeomGroups.Normalize(DrawGeomGroup)));
                    _pts.Clear();
                }
                break;
            case DrawTool.Move:
            case DrawTool.Copy:
                if (_base == null) { _base = p; _stageSelect = false; }
                else
                {
                    var d = p - _base.Value;
                    var edges = Selection.ToList();
                    var points = SelectedPoints.ToList();
                    var regions = SelectedRegions.ToList();
                    if (!HasGeomSelection) { LastMessage = Loc.Get("Draw.NeedSel"); break; }
                    if (Tool == DrawTool.Move)
                    {
                        Commit(Loc.Get("Draw.What.Move"), q =>
                        {
                            var (ne, np, nr, sk) = _svc.MoveSelection(q, edges, points, regions, d);
                            LastMessage = Loc.Get("Draw.MoveGeom", ne, np, nr)
                                + (sk > 0 ? Loc.Get("Draw.MoveKept", sk) : "");
                            return ne + np + nr > 0;
                        });
                        Tool = DrawTool.Select;
                        return;
                    }
                    Commit(Loc.Get("Draw.What.Copy"), q =>
                    {
                        var (ne, np, nr) = _svc.CopySelection(q, edges, points, regions, d);
                        LastMessage = Loc.Get("Draw.CopyGeom", ne, np, nr);
                        return ne + np + nr > 0;
                    });
                }
                break;
            case DrawTool.Measure:
                if (_pts.Count == 0) { _pts.Add(p); _measureA = null; _measureB = null; }
                else
                {
                    var a0 = _pts[0];
                    var dist = a0.Dist(p);
                    var dx = p.X - a0.X; var dy = p.Y - a0.Y;
                    _measureA = a0; _measureB = p; _pts.Clear();
                    LastMessage = Loc.Get("Draw.Measure", dist, dx, dy);
                }
                break;
            case DrawTool.Break:
            {
                var prj = _project(); if (prj == null) break;
                if (LineEditService.Pick(prj, p, Tol) is long id)
                    Commit(Loc.Get("Draw.What.Break"), q => { var r = _svc.BreakAt(q, id, p); LastMessage = r == null ? Loc.Get("Draw.BreakEnd") : Loc.Get("Draw.BreakTo", id, string.Join(",", r.Select(x => "E" + x))); return r != null; });
                break;
            }
            case DrawTool.Trim:
            {
                var prj = _project(); if (prj == null) break;
                if (LineEditService.Pick(prj, p, Tol) is long id)
                    Commit(Loc.Get("Draw.What.Trim"), q => { var ok = _svc.Trim(q, id, p); LastMessage = ok ? Loc.Get("Draw.TrimOk", id) : Loc.Get("Draw.TrimFail"); return ok; });
                break;
            }
            case DrawTool.Extend:
            {
                var prj = _project(); if (prj == null) break;
                if (LineEditService.Pick(prj, p, Tol) is long id)
                    Commit(Loc.Get("Draw.What.Extend"), q => { var ok = _svc.Extend(q, id, p); LastMessage = ok ? Loc.Get("Draw.ExtOk", id) : Loc.Get("Draw.ExtFail"); return ok; });
                break;
            }
            case DrawTool.Embed:
            {
                var prj = _project(); if (prj == null) break;
                if (SelectedRegions.Count == 0)
                {
                    if (MeshControlService.RegionAt(prj, p) is long rid)
                    {
                        SelectedRegions.Clear(); SelectedRegions.Add(rid);
                        LastMessage = Loc.Get("Draw.EmbedPickLine", rid);
                    }
                    else LastMessage = Loc.Get("Draw.EmbedNoFace");
                    break;
                }
                var host = SelectedRegions.First();
                if (LineEditService.Pick(prj, p, Tol) is long eid)
                {
                    var ids = new List<long> { eid };
                    Commit(Loc.Get("Draw.What.Embed"), q =>
                    {
                        var (n, sk) = MeshControlService.EmbedInFace(q, host, ids, _svc);
                        LastMessage = Loc.Get("Draw.EmbedN", n) + (sk.Count > 0 ? Loc.Get("Draw.EmbedSkip", string.Join(Loc.Get("Common.ListSep"), sk)) : "");
                        if (n > 0) Selection.Remove(eid);
                        return n > 0;
                    });
                }
                else LastMessage = Loc.Get("Draw.EmbedPickLine", host);
                break;
            }
        }
        UpdatePrompt();
        Redraw();
    }

    private void AddSeg(Curve c)
    {
        if (c.A.Dist(c.B) < 1e-9) return;
        var layer = GeomGroups.Normalize(DrawGeomGroup);
        Commit(Loc.Get("Draw.What.Line"), q => { var id = _svc.AddCurve(q, c, "draw", layer); LastMessage = Loc.Get("Draw.NewEdge", id); });
    }

    private void Commit(string what, Action<ProjectData> act) => Commit(what, p => { act(p); return true; });

    private void Commit(string what, Func<ProjectData, bool> act)
    {
        var p = _project();
        if (p == null) { LastMessage = Loc.Get("Draw.NeedProject"); return; }
        if (!AllowEdit()) return;
        LastMessage = "";
        _beforeEdit?.Invoke();
        _svc.Checkpoint(p);
        bool ok;
        try { ok = act(p); }
        catch (Exception ex) { _svc.Undo(p); _svc.DropRedo(); LastMessage = ex.Message; Notify(what); NotifyUndoCanExecute(); return; }
        if (!ok) { _svc.DropCheckpoint(); NotifyUndoCanExecute(); return; }
        Notify(what);
        NotifyUndoCanExecute();
    }

    private void Notify(string what) { _curves = null; _ints = null; Invalidate(); _changed(what); }

    private void Finish()
    {
        if (Tool == DrawTool.Face && !FaceDeferGenerate && Selection.Count > 0) { FacesFromSelection(); return; }
        if (Tool is DrawTool.Move or DrawTool.Copy)
        {
            if (_stageSelect && HasGeomSelection) { _stageSelect = false; UpdatePrompt(); Redraw(); return; }
            if (_base != null || Tool == DrawTool.Copy) { Tool = DrawTool.Select; return; }
        }
        ResetState(); UpdatePrompt(); Redraw();
    }

    private void ResetState()
    {
        _pts.Clear(); _base = null; _down = null;
        _stageSelect = Tool is DrawTool.Move or DrawTool.Copy && !HasGeomSelection;
    }

    private void UpdatePrompt()
    {
        Prompt = Tool switch
        {
            DrawTool.Select => Loc.Get("Prompt.Select"),
            DrawTool.Line => Loc.Get(_pts.Count == 0 ? "Prompt.Line0" : "Prompt.Line1"),
            DrawTool.Polyline => Loc.Get(_pts.Count == 0 ? "Prompt.PL0" : "Prompt.PL1"),
            DrawTool.Rect => Loc.Get(_pts.Count == 0 ? "Prompt.Rect0" : "Prompt.Rect1"),
            DrawTool.Circle => Loc.Get(_pts.Count == 0 ? "Prompt.C0" : "Prompt.C1"),
            DrawTool.Arc3P => Loc.Get(_pts.Count switch { 0 => "Prompt.A0", 1 => "Prompt.A1", _ => "Prompt.A2" }),
            DrawTool.ArcCSE => Loc.Get(_pts.Count switch { 0 => "Prompt.AC0", 1 => "Prompt.AC1", _ => "Prompt.AC2" }),
            DrawTool.Move or DrawTool.Copy => _stageSelect
                ? Loc.Get(Tool == DrawTool.Move ? "Prompt.MoveSel" : "Prompt.CopySel", GeomSelectionCount)
                : Loc.Get(_base == null ? "Prompt.Base" : "Prompt.Dest"),
            DrawTool.Break => Loc.Get("Prompt.Break"),
            DrawTool.Trim => Loc.Get("Prompt.Trim"),
            DrawTool.Extend => Loc.Get("Prompt.Extend"),
            DrawTool.Face => Loc.Get("Prompt.Face", Selection.Count),
            DrawTool.Measure => Loc.Get(_pts.Count == 0 ? "Prompt.Measure0" : "Prompt.Measure1"),
            DrawTool.Embed => SelectedRegions.Count == 0
                ? Loc.Get("Prompt.EmbedFace")
                : Loc.Get("Prompt.EmbedLine", SelectedRegions.First()),
            _ => ""
        };
    }

    /// <summary>选择摘要（主视口与各工具窗口共享同一选择集）。</summary>
    public string SelectionSummary => Loc.Get("Sel.Summary", Selection.Count, SelectedRegions.Count, SelectedPoints.Count);

    /// <summary>语言切换后刷新提示与选择摘要。</summary>
    public void RefreshLanguage()
    {
        if (IsMeshGlobal(MeshElement)) MeshElement = Loc.Get("Mesh.Elem.Global");
        UpdatePrompt();
        OnPropertyChanged(nameof(SelectionSummary));
        OnPropertyChanged(nameof(MeshElementChoices));
        OnPropertyChanged(nameof(SelectionFilterLabel));
    }

    private void Redraw()
    {
        OnPropertyChanged(nameof(SelectionSummary));
        var o = new OverlayModel { PixelSize = PixelSize, Cursor = _cursor };
        var cs = Curves;
        foreach (var id in Selection) if (cs.TryGetValue(id, out var c)) o.Selected.Add(c.Tessellate().ToArray());
        if (_project() is { } pr)
        {
            foreach (var l in pr.Loops.Where(l => SelectedRegions.Contains(l.RegionId)))
            {
                var poly = GeometryService.TessellateLoop(pr, l, 24).Select(v => new V2(v.X, v.Y)).ToList();
                if (poly.Count > 1) { poly.Add(poly[0]); o.Selected.Add(poly.ToArray()); }
            }
            // 选中面半透明填充，与边框高亮叠加以一目了然
            foreach (var rid in SelectedRegions)
            {
                var outerLoop = pr.Loops.FirstOrDefault(l => l.RegionId == rid && l.Role == "outer");
                if (outerLoop == null) continue;
                var outerPts = GeometryService.TessellateLoop(pr, outerLoop, 48).Select(v => new V2(v.X, v.Y)).ToList();
                if (outerPts.Count < 3) continue;
                var holes = pr.Loops.Where(l => l.RegionId == rid && l.Role == "hole")
                    .Select(l => (IReadOnlyList<V2>)GeometryService.TessellateLoop(pr, l, 48).Select(v => new V2(v.X, v.Y)).ToList())
                    .ToList();
                var tris = PolygonFill.Triangulate(outerPts, holes, 0.18);
                for (int i = 0; i + 2 < tris.Count; i += 3)
                    o.SelectedFills.Add(new[]
                    {
                        new V2(tris[i].X, tris[i].Y),
                        new V2(tris[i + 1].X, tris[i + 1].Y),
                        new V2(tris[i + 2].X, tris[i + 2].Y)
                    });
            }
        }
        if (_project() is { } pp)
            foreach (var q in pp.Points.Where(q => SelectedPoints.Contains(q.Id)))
                o.SelectedPoints.Add(new V2(q.X, q.Y));
            var mesh = MeshProvider?.Invoke();
            if (mesh != null)
            {
                foreach (var ei in SelectedElements)
                {
                    var pts = ElementPoints(mesh, ei);
                    if (pts.Count < 3) continue;
                    for (int t = 1; t + 1 < pts.Count; t++)
                        o.SelectedFills.Add(new[] { pts[0], pts[t], pts[t + 1] });
                }
                foreach (var nid in SelectedMeshNodes)
                    if (mesh.Nodes.TryGetValue(nid, out var n))
                        o.SelectedPoints.Add(new V2(n.X, n.Y));
            }

        if (_down is V2 d && IsSelecting && d.Dist(_cursor) > 4 * PixelSize)
        {
            o.BoxA = d; o.BoxB = _cursor; o.Crossing = CrossingSelect;
            // 交叉选：对角线装饰，窗选不加，颜色由视图按 Crossing 区分
            if (CrossingSelect)
            {
                o.BoxDecor.Add(new[] { d, _cursor });
                o.BoxDecor.Add(new[] { new V2(d.X, _cursor.Y), new V2(_cursor.X, d.Y) });
            }
        }
        if (_measureA is V2 ma && _measureB is V2 mb)
        {
            o.Preview.Add(new[] { ma, mb });
            o.MeasureText = Loc.Get("Draw.MeasureShort", ma.Dist(mb));
            o.MeasureLabelAt = new V2((ma.X + mb.X) * 0.5, (ma.Y + mb.Y) * 0.5);
        }
        else if (Tool == DrawTool.Measure && _pts.Count == 1)
        {
            var (mp, _) = Resolve(_cursor);
            o.Preview.Add(new[] { _pts[0], mp });
            o.MeasureText = Loc.Get("Draw.MeasureShort", _pts[0].Dist(mp));
            o.MeasureLabelAt = new V2((_pts[0].X + mp.X) * 0.5, (_pts[0].Y + mp.Y) * 0.5);
        }

        if (!IsSelecting)
        {
            var (p, k) = Resolve(_cursor);
            if (k != SnapKind.None) { o.Snap = p; o.SnapKind = k; }
            void Seg(V2 a, V2 b) => o.Preview.Add(new[] { a, b });
            void Cs(IEnumerable<Curve>? l) { if (l != null) foreach (var c in l) o.Preview.Add(c.Tessellate().ToArray()); }
            switch (Tool)
            {
                case DrawTool.Line or DrawTool.Polyline when _pts.Count > 0: Seg(_pts[^1], p); break;
                case DrawTool.Rect when _pts.Count == 1: Cs(Geom.Rect(_pts[0], p)); break;
                case DrawTool.Circle when _pts.Count == 1 && _pts[0].Dist(p) > 1e-9: Cs(Geom.Circle(_pts[0], _pts[0].Dist(p))); Seg(_pts[0], p); break;
                case DrawTool.Arc3P when _pts.Count == 1: Seg(_pts[0], p); break;
                case DrawTool.Arc3P when _pts.Count == 2: Cs(Geom.Arc3P(_pts[0], _pts[1], p)); break;
                case DrawTool.ArcCSE when _pts.Count == 1: Seg(_pts[0], p); break;
                case DrawTool.ArcCSE when _pts.Count == 2: Seg(_pts[1], p); Cs(Geom.ArcCSE(_pts[0], _pts[1], p)); break;
                case DrawTool.Move or DrawTool.Copy when _base is V2 b:
                {
                    Seg(b, p);
                    var dlt = p - b;
                    var regEdges = new HashSet<long>();
                    if (_project() is { } mp)
                    {
                        foreach (var rid in SelectedRegions)
                            foreach (var eid in LineEditService.RegionEdgeIds(mp, rid))
                                regEdges.Add(eid);
                        foreach (var rid in SelectedRegions)
                            foreach (var l in mp.Loops.Where(l => l.RegionId == rid))
                            {
                                var poly = GeometryService.TessellateLoop(mp, l, 16)
                                    .Select(v => new V2(v.X + dlt.X, v.Y + dlt.Y)).ToList();
                                if (poly.Count > 1) { poly.Add(poly[0]); o.Preview.Add(poly.ToArray()); }
                            }
                        foreach (var q in mp.Points.Where(q => SelectedPoints.Contains(q.Id)))
                            o.SelectedPoints.Add(new V2(q.X + dlt.X, q.Y + dlt.Y));
                    }
                    Cs(Selection.Where(id => cs.ContainsKey(id) && !regEdges.Contains(id)).Select(id => cs[id].Move(dlt)));
                    Cs(regEdges.Where(cs.ContainsKey).Select(id => cs[id].Move(dlt)));
                    break;
                }
                case DrawTool.Trim or DrawTool.Extend or DrawTool.Break:
                    if (_project() is { } prj && LineEditService.Pick(prj, _cursor, Tol) is long hid && cs.TryGetValue(hid, out var hc))
                        o.Hover.Add(hc.Tessellate().ToArray());
                    break;
            }
        }
        if (PreviewOverlay != null)
        {
            // Resolve is off in Select; dialog rubber-band still snaps and shows marker.
            var (sp, sk) = SnapWorld(_cursor);
            if (sk != SnapKind.None) { o.Snap = sp; o.SnapKind = sk; }
            foreach (var poly in PreviewOverlay(sp))
                if (poly is { Length: > 1 }) o.Preview.Add(poly);
        }
        Overlay = o;
    }

    /// <summary>坐标对话框生成曲线，与视口画线共用撤销栈。</summary>
    public int AddCoordinateCurves(IReadOnlyList<Curve> curves, string? layer = null)
    {
        int n = 0;
        var g = string.IsNullOrWhiteSpace(layer) ? GeomGroups.Normalize(DrawGeomGroup) : layer.Trim();
        Commit(Loc.Get("Draw.What.Coord"), p =>
        {
            n = _svc.AddCurves(p, curves, "coord", g).Count;
            LastMessage = n > 0 ? Loc.Get("Draw.CoordN", n) : Loc.Get("Draw.CoordNone");
            return n > 0;
        });
        return n;
    }

    /// <summary>修改几何点坐标（共用该点的线一起移动）。</summary>
    public void UpdatePointCoordinates((long Id, double X, double Y)? a, (long Id, double X, double Y)? b)
    {
        if (a == null && b == null) { LastMessage = Loc.Get("Draw.NoPointEdit"); return; }
        Commit(Loc.Get("Draw.What.Pts"), p =>
        {
            void Set((long Id, double X, double Y) t)
            {
                var pt = p.Points.FirstOrDefault(q => q.Id == t.Id) ?? throw new InvalidOperationException(Loc.Get("Draw.NoPoint", t.Id));
                pt.X = t.X; pt.Y = t.Y;
            }
            if (a is { } aa) Set(aa);
            if (b is { } bb) Set(bb);
            LastMessage = Loc.Get("Geom.Msg.Updated");
            return true;
        });
    }
}
