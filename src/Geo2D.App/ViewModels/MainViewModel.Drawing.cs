using System.Globalization;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>画线 / 编辑工具与 MainViewModel 的衔接（线模型 = geo_points + geo_edges）。</summary>
public partial class MainViewModel
{
    private readonly LineEditService _lines = new();
    private DrawingController? _drawing;

    public DrawingController Drawing => _drawing ??= CreateDrawing();

    private DrawingController CreateDrawing()
    {
        var d = new DrawingController(_lines, () => Project, OnLinesChanged, SyncBack) { DefaultMaterial = () => SoilMaterial.PreferredId(Materials, SelectedMaterial), MeshProvider = () => _mesh, CanEdit = () => IsModelEditable };
        d.GeomPicked = ShowGeomPickProperties;
        d.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(DrawingController.LastMessage) && !string.IsNullOrEmpty(d.LastMessage))
                AppendLog("[draw] " + d.LastMessage);
            // 视口选中变化 → 边界/荷载窗「选择目标」文案「已选择 x 个目标」
            if (e.PropertyName is null or nameof(DrawingController.SelectionSummary)
                or nameof(DrawingController.SelectionFilterLabel))
                RefreshSelectTargetLabels();
        };
        _lines.History.Changed += () => d.NotifyUndoCanExecute();
        return d;
    }

    private void OnLinesChanged(string what)
    {
        if (Project == null) return;
        // 撤销/重做或几何提交后：界面集合与 ProjectData 对齐（材料/边界/荷载/网格设置等全覆盖）
        SyncUiFromProject();
        CommitProject();
        RememberHistoryBaseline();
    }

    /// <summary>从 ProjectData 重建可观察集合（Undo/Redo 恢复后调用）。</summary>
    private void SyncUiFromProject()
    {
        if (Project == null) return;
        Reset(Materials, Project.Materials);
        Reset(Regions, Project.Regions);
        Reset(Boundaries, Project.Boundaries);
        Reset(Loads, Project.Loads);
        Reset(Constraints, Project.Constraints);
        Reset(SeepageBcs, Project.SeepageBcs);
        Reset(Cases, Project.Cases);
        Reset(Combos, Project.Combos);
        Reset(Sections, Project.Sections);
        Reset(StructTemplates, Project.StructTemplates);
        Reset(FaceProps, Project.FaceProps);
        Reset(Refinements, Project.Refinements);
        if (Project.MeshSettings.Count == 0)
            Project.MeshSettings.Add(new MeshSettingsModel { Id = 1 });
        MeshSettings = Project.MeshSettings[0];
        SolveTarget = Project.SolveTarget;
        RefreshSoilMaterials();
        LoadStages(Project);
    }

    // ================================================================ 网格质量（第 4 步）
    private List<ElementQuality>? _quality;
    private HashSet<int>? _badElements;

    /// <summary>剖分后自动执行；也可从工具条“质量检查”手动执行。畸形单元写入命令行并在视口红框高亮。</summary>
    [RelayCommand]
    public void CheckQuality()
    {
        if (_mesh == null || _mesh.Elements.Count == 0) { AppendLog(Loc.Get("Mesh.Quality.None")); return; }
        var els = new List<IReadOnlyList<V2>>();
        foreach (var el in _mesh.Elements)
        {
            var ids = el.D is int d ? new[] { el.A, el.B, el.C, d } : new[] { el.A, el.B, el.C };
            els.Add(ids.Select(i => _mesh.Nodes.TryGetValue(i, out var n) ? new V2(n.X, n.Y) : new V2(0, 0)).ToList());
        }
        _quality = MeshQuality.EvaluateAll(els);
        if (_quality.Count == 0) { AppendLog(Loc.Get("Mesh.Quality.None")); return; }
        var bad = _quality.Where(q => q.Bad).ToList();
        _badElements = bad.Select(q => q.Index).ToHashSet();
        int nq = _quality.Count(q => q.Nodes == 4), nt = _quality.Count - nq;
        AppendLog(Loc.Get("Mesh.Quality.Summary", _quality.Count, nq, nt,
                      _quality.Max(q => q.Aspect), _quality.Min(q => q.MinAngle),
                      _quality.Min(q => q.ScaledJacobian), bad.Count)
                  + Loc.Get("Mesh.Quality.Thresh", MeshQuality.MaxAspect, MeshQuality.MinAngleTri,
                      MeshQuality.MinAngleQuad, MeshQuality.MaxAngle, MeshQuality.MinJacobian));
        foreach (var q in bad.Take(20))
        {
            var el = _mesh.Elements[q.Index];
            var ids = el.D is int d ? new[] { el.A, el.B, el.C, d } : new[] { el.A, el.B, el.C };
            var c = ids.Where(_mesh.Nodes.ContainsKey).Select(i => _mesh.Nodes[i]).ToList();
            double cx = c.Count > 0 ? c.Average(v => v.X) : 0, cy = c.Count > 0 ? c.Average(v => v.Y) : 0;
            AppendLog(Loc.Get("Mesh.Quality.Warn", q.Index + 1, q.Problem, cx, cy));
        }
        if (bad.Count > 20) AppendLog(Loc.Get("Mesh.Quality.More", bad.Count - 20));
        if (Project != null) { RefreshScene(fit: false); RebuildTree(Project, _mesh); }
    }

    private void ResetDrawing()
    {
        _quality = null; _badElements = null;
        _lines.ClearHistory();
        RememberHistoryBaseline();
        EndPick();
        Drawing.ClearSelection();
        Drawing.ClearLastPickBox();
        Drawing.Tool = DrawTool.Select;
        Drawing.Invalidate();
        Drawing.NotifyUndoCanExecute();
    }

    /// <summary>模型树/分析树单击：几何、网格、边界、荷载在视口里高亮对应图素。其它类别不改当前选定。</summary>
    private enum TreeHighlightKind { Geom, Mesh, Target }

    /// <summary>模型树与分析树里会驱动视口高亮的类别。</summary>
    static bool TryTreeHighlightKind(string? category, out TreeHighlightKind kind)
    {
        switch (category)
        {
            case "geom" or "geomgroup" or "gpoint" or "gedge" or "region" or "loop" or "embed":
                kind = TreeHighlightKind.Geom;
                return true;
            case "mesh" or "meshgroup" or "meshctl" or "quality" or "struct":
                kind = TreeHighlightKind.Mesh;
                return true;
            case "constraint" or "seepage_bc" or "load" or "case":
                kind = TreeHighlightKind.Target;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    /// <summary>工程树单击：把该节点及其子节点对应的点、线、面、单元或边界/荷载目标写入视口选定。</summary>
    private void SelectEdgeFromTree(TreeNodeViewModel? node)
    {
        if (_drawing == null || node == null || Project == null) return;
        if (!TryTreeHighlightKind(node.Category, out var kind)) return;

        var edges = new HashSet<long>();
        var points = new HashSet<long>();
        var regions = new HashSet<long>();
        var elements = new HashSet<int>();
        var meshNodes = new HashSet<int>();
        Collect(node);
        ClearGeomPick();
        foreach (var id in edges) _drawing.Selection.Add(id);
        foreach (var id in points) _drawing.SelectedPoints.Add(id);
        foreach (var id in regions) _drawing.SelectedRegions.Add(id);
        foreach (var i in elements) _drawing.SelectedElements.Add(i);
        foreach (var n in meshNodes) _drawing.SelectedMeshNodes.Add(n);
        _drawing.Invalidate();

        void Collect(TreeNodeViewModel n)
        {
            switch (n.Payload)
            {
                case GeoPoint q:
                    points.Add(q.Id);
                    break;
                case GeoEdge e:
                    edges.Add(e.Id);
                    if (kind == TreeHighlightKind.Mesh) AddEdgeNodes(e.Id);
                    break;
                case RegionModel r:
                    regions.Add(r.Id);
                    if (kind == TreeHighlightKind.Mesh) AddRegionMesh(r.Id);
                    break;
                case GeoLoop lp:
                    regions.Add(lp.RegionId);
                    break;
                case GeoEmbeddedLine em:
                    edges.Add(em.EdgeId);
                    break;
                case ElementQuality q:
                    if (q.Index >= 0) elements.Add(q.Index);
                    break;
                case MeshGeometryData mesh:
                    for (int i = 0; i < mesh.Elements.Count; i++) elements.Add(i);
                    break;
                case StructMember m:
                    foreach (var eid in StructService.Edges(m.EdgesJson).Concat(StructService.Edges(m.BondEdgesJson)))
                    {
                        edges.Add(eid);
                        AddEdgeNodes(eid);
                    }
                    break;
                case ConstraintModel c:
                    AddTarget(c.Target, c.BoxX0, c.BoxY0, c.BoxX1, c.BoxY1);
                    break;
                case SeepageBcModel s:
                    AddTarget(s.Target, s.BoxX0, s.BoxY0, s.BoxX1, s.BoxY1);
                    break;
                case LoadModel l:
                    AddTarget(l.Target, l.BoxX0, l.BoxY0, l.BoxX1, l.BoxY1);
                    break;
                case LoadCaseModel cs:
                    foreach (var l in Project.Loads.Where(x => x.CaseId == cs.Id))
                        AddTarget(l.Target, l.BoxX0, l.BoxY0, l.BoxX1, l.BoxY1);
                    break;
            }
            foreach (var child in n.Children) Collect(child);
        }

        void AddTarget(string? target, double? x0, double? y0, double? x1, double? y1)
        {
            foreach (var (tk, id) in ProjectDbService.ParseTargets(target))
            {
                switch (tk)
                {
                    case "edge" when id is long eid:
                        edges.Add(eid);
                        break;
                    case "point" when id is long pid:
                        points.Add(pid);
                        break;
                    case "region" when id is long rid:
                        regions.Add(rid);
                        AddRegionMesh(rid);
                        break;
                    case "struct" when id is long sid && Project.StructMembers.FirstOrDefault(m => m.Id == sid) is { } mem:
                        foreach (var eid in StructService.Edges(mem.EdgesJson).Concat(StructService.Edges(mem.BondEdgesJson)))
                            edges.Add(eid);
                        break;
                    case "all":
                        foreach (var r in Project.Regions)
                        {
                            regions.Add(r.Id);
                            AddRegionMesh(r.Id);
                        }
                        break;
                    case "node" when id is long meshId:
                        meshNodes.Add((int)meshId);
                        break;
                    case "box":
                        AddBoxNodes(x0, y0, x1, y1);
                        break;
                }
            }
        }

        void AddRegionMesh(long regionId)
        {
            if (_mesh == null) return;
            for (int k = 0; k < _mesh.Elements.Count; k++)
            {
                var ent = k < _mesh.ElementEntities.Count ? _mesh.ElementEntities[k] : 0;
                if (_mesh.SurfaceRegion.TryGetValue(ent, out var rid) && rid == regionId)
                    elements.Add(k);
            }
        }

        void AddEdgeNodes(long edgeId)
        {
            var map = Project.MeshMap.FirstOrDefault(m => m.Dim == 1 && m.GeoId == edgeId);
            if (string.IsNullOrWhiteSpace(map?.NodeIdsJson)) return;
            var ids = JsonSerializer.Deserialize<List<int>>(map.NodeIdsJson);
            if (ids == null) return;
            foreach (var n in ids) meshNodes.Add(n);
        }

        void AddBoxNodes(double? x0, double? y0, double? x1, double? y1)
        {
            if (_mesh == null || x0 is not double a || y0 is not double b || x1 is not double c || y1 is not double d) return;
            var loX = Math.Min(a, c); var hiX = Math.Max(a, c);
            var loY = Math.Min(b, d); var hiY = Math.Max(b, d);
            foreach (var (nid, n) in _mesh.Nodes)
                if (n.X >= loX && n.X <= hiX && n.Y >= loY && n.Y <= hiY)
                    meshNodes.Add(nid);
        }
    }

    /// <summary>视口点选或框选：只有一个对象时显示完整属性，多个对象只显示数量。</summary>
    private void ShowGeomPickProperties()
    {
        if (Project == null) return;
        var points = Project.Points.Where(q => Drawing.SelectedPoints.Contains(q.Id)).OrderBy(q => q.Id).ToList();
        var edges = Project.Edges.Where(e => Drawing.Selection.Contains(e.Id)).OrderBy(e => e.Id).ToList();
        var faces = Project.Regions.Where(r => Drawing.SelectedRegions.Contains(r.Id)).OrderBy(r => r.Id).ToList();
        var n = points.Count + edges.Count + faces.Count;
        var nMesh = Drawing.SelectedElements.Count + Drawing.SelectedMeshGroups.Count + Drawing.SelectedMeshNodes.Count;
        if (n == 1 && nMesh == 0)
        {
            object one = points.Count == 1 ? points[0] : edges.Count == 1 ? edges[0] : faces[0];
            RebuildProperties(new TreeNodeViewModel("", "", one));
            return;
        }
        Properties.Clear();
        _propertyTarget = null;
        if (n == 0 && nMesh == 0)
            Properties.Add(new PropertyItemViewModel(Loc.Get("Prop.Pick"), Loc.Get("Prop.PickNone")));
        else if (nMesh > 0 && n == 0)
            Properties.Add(new PropertyItemViewModel(Loc.Get("Prop.Pick"),
                Loc.Get("Prop.PickMeshCount", Drawing.SelectedMeshNodes.Count, Drawing.SelectedElements.Count, Drawing.SelectedMeshGroups.Count)));
        else
            Properties.Add(new PropertyItemViewModel(
                Loc.Get("Prop.Pick"),
                Loc.Get("Prop.PickCount", points.Count, edges.Count, faces.Count)));
    }

    /// <summary>清掉视口里的点、线、面选定，供树单击换成当前一条。</summary>
    private void ClearGeomPick()
    {
        _drawing!.Selection.Clear();
        _drawing.SelectedPoints.Clear();
        _drawing.SelectedRegions.Clear();
        _drawing.SelectedElements.Clear();
        _drawing.SelectedMeshGroups.Clear();
        _drawing.SelectedMeshNodes.Clear();
    }

    /// <summary>DXF 中用途为“线(可编辑)”的图层导入为独立线（可撤销）。返回导入段数。</summary>
    private int ApplyDxfLines(IReadOnlyDictionary<string, string> roles)
    {
        if (Project == null) return 0;
        var curves = _dxf.ExtractCurves(roles);
        if (curves.Count == 0) return 0;
        _lines.Checkpoint(Project);
        foreach (var (c, layer) in curves)
            if (c.A.Dist(c.B) > 1e-9) _lines.AddCurve(Project, c, "dxf", layer);
        AppendLog(Loc.Get("Dxf.Info.Imported", curves.Count));
        OnLinesChanged("dxf");
        Drawing.Invalidate();
        return curves.Count;
    }

    /// <summary>
    /// DXF 几何写入后，对全部线做交点打断（与未选择时的 BRI 相同）。
    /// 区域环会随分段更新。无交点则不改模型。打断并入本次导入的撤销步。
    /// </summary>
    private void BreakImportedAtIntersections()
    {
        if (Project == null) return;
        _geo.EnsureTopology(Project);
        var n = _lines.BreakAtIntersections(Project);
        if (n <= 0) return;
        AppendLog(Loc.Get("Dxf.Info.Broken", n));
        OnLinesChanged("dxf-break");
        Drawing.Invalidate();
    }

    /// <summary>命令行：导入 DXF 并把全部图层作为可编辑线，然后自动交点打断。</summary>
    public void ImportDxfAsLines(string path)
    {
        LoadDxf(path);
        foreach (var l in DxfLayers) l.Role = DxfImportService.RoleLines;
        ApplyDxfLines(DxfLayers.ToDictionary(l => l.Name, l => l.Role));
        BreakImportedAtIntersections();
    }

    public void CreateEmptyProject(string folder) => Guard(() => ApplyProject(_db.CreateNew(folder)));

    /// <summary>交互启动：未命名空工程（不打开仓库或 exe 旁的 project.db）。</summary>
    public void CreateUntitledProject()
    {
        var folder = Path.Combine(Path.GetTempPath(), "Geo2D", "untitled");
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
        catch (IOException) { /* 占用时交给 CreateNew 覆盖 project.db */ }
        CreateEmptyProject(folder);
        _untitled = true;
        WindowTitle = MakeWindowTitle(Loc.Get("Main.Untitled"));
        StatusText = Loc.Get("Status.Untitled");
        AppendLog("[new] " + Loc.Get("Status.Untitled"));
    }

    [RelayCommand]
    private void ZoomExtentsDraw() => RefreshScene(fit: true);

    // ================================================================ 脚本驱动（自动化验收）
    /// <summary>
    /// 执行画线脚本（每行一条，# 注释）：
    ///   tool Line|Polyline|Rect|Circle|Arc3P|ArcCSE|Select|Move|Copy|Break|Trim|Extend
    ///   click x,y | dbl x,y | move x,y | box x0,y0 x1,y1 | right | enter | esc
    ///   text &lt;命令行内容&gt;（坐标 / @dx,dy / @L&lt;a / 工具别名 / 半径）
    ///   ortho on|off | snap on|off | grid &lt;间距&gt; | pixel &lt;世界单位/像素&gt;
    ///   undo | redo | delete | bri | save | verify-reopen | expect-lines N | log &lt;文字&gt;
    /// </summary>
    public async Task RunDrawScript(string path)
    {
        if (!File.Exists(path)) { AppendLog(Loc.Get("Err.ScriptMissing", path)); return; }
        var d = Drawing;
        V2 P(string s) => Geom.ParseCoord(s, null) ?? throw new FormatException(Loc.Get("Err.CoordFmt", s));
        int ln = 0;
        foreach (var raw in File.ReadAllLines(path))
        {
            ln++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var sp = line.IndexOf(' ');
            var cmd = (sp < 0 ? line : line[..sp]).ToLowerInvariant();
            var arg = sp < 0 ? "" : line[(sp + 1)..].Trim();
            try
            {
                if (await RunScriptExtAsync(cmd, arg)) continue;
                switch (cmd)
                {
                    case "tool": d.SetTool(arg); break;
                    case "click": { var p = P(arg); d.MouseMove(p); d.LeftDown(p); d.LeftUp(p); break; }
                    case "ctrlclick": { var p = P(arg); d.MouseMove(p); d.LeftDown(p, true); d.LeftUp(p, true); break; }
                    case "dbl": d.DoubleClick(P(arg)); break;
                    case "move": d.MouseMove(P(arg)); break;
                    case "box": { var parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries); var a = P(parts[0]); var b = P(parts[1]); d.MouseMove(a); d.LeftDown(a); d.MouseMove(b); d.LeftUp(b); break; }
                    case "boxhold": { var parts = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries); var a = P(parts[0]); var b = P(parts[1]); d.MouseMove(a); d.LeftDown(a); d.MouseMove(b); break; }
                    case "right": d.RightClick(); break;
                    case "enter": d.Enter(); break;
                    case "esc": d.Escape(); break;
                    case "text": d.Submit(arg); break;
                    case "ortho": d.Ortho = arg == "on"; break;
                    case "snap": d.SnapEnabled = arg == "on"; break;
                    case "grid": d.GridSpacing = double.Parse(arg, CultureInfo.InvariantCulture); d.SnapGrid = true; break;
                    case "pixel": d.PixelSize = double.Parse(arg, CultureInfo.InvariantCulture); break;
                    case "undo": d.Undo(); break;
                    case "redo": d.Redo(); break;
                    case "delete": d.DeleteSelected(); break;
                    case "bri": d.BreakIntersections(); break;
                    case "xs": case "xsplit": d.CrossSplit(); break;
                    case "sf": case "splitface":
                        if (d.Selection.Count == 0) OpenSplitFaceWindow();
                        else d.SplitFacesByLines();
                        break;
                    case "faces": d.FacesFromSelection(); break;
                    case "faceat":
                    {   // faceat x,y [add]：选择包含该点的面
                        var a3 = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (a3.Length < 2) { d.Selection.Clear(); d.SelectedRegions.Clear(); }
                        if (MeshControlService.RegionAt(Project!, P(a3[0])) is long rid) d.SelectedRegions.Add(rid); else throw new InvalidOperationException(Loc.Get("Draw.Err.NotInFace"));
                        d.Invalidate(); break;
                    }
                    case "meshface":
                    {   // meshface <尺寸|-> <quad|tri|-> [组名]
                        var a3 = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        d.MeshLcText = a3[0] == "-" ? "" : a3[0];
                        d.MeshElement = a3.Length > 1 && a3[1] != "-" ? a3[1] : Loc.Get("Mesh.Elem.Global");
                        d.MeshGroupText = a3.Length > 2 ? a3[2] : "";
                        d.ApplyFaceMesh(); break;
                    }
                    case "assignmat":
                    {   // assignmat <材料ID|名称>：给当前所选面赋土材料
                        SyncBack();
                        var mat = SoilMaterial.Resolve(Materials, arg) ?? throw new InvalidOperationException(Loc.Get("Err.MatMissing", arg));
                        if (!d.AssignSoilToSelection(mat.Id)) throw new InvalidOperationException(d.LastMessage);
                        break;
                    }
                    case "assigngroup":
                    {   // assigngroup <组名|->：所选面加入组（- 或空 = 退出组）
                        d.MeshGroupText = string.IsNullOrWhiteSpace(arg) || arg.Trim() == "-" ? "" : arg.Trim();
                        d.AssignMeshGroup();
                        break;
                    }
                    case "expect-group":
                    {   // expect-group <组名> <面数>
                        var a2 = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        SyncBack();
                        var g = MeshControlService.Groups(Project!).FirstOrDefault(x => x.Name == a2[0]);
                        var n = g.Name == null ? 0 : g.Regions.Count;
                        var want = int.Parse(a2[1]);
                        var ok = n == want;
                        AppendLog($"[draw-check] 网格组 {a2[0]} 面数 {n}，期望 {want}：{(ok ? "PASS" : "FAIL")}");
                        if (!ok) AppendLog("[error] 网格组面数不符");
                        break;
                    }
                    case "seed":
                    {   // seed <段数|-> [尺寸|-] [偏置]：对当前所选线
                        var a3 = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        d.SeedCountText = a3[0] == "-" ? "" : a3[0];
                        d.SeedSizeText = a3.Length > 1 && a3[1] != "-" ? a3[1] : "";
                        d.SeedBiasText = a3.Length > 2 ? a3[2] : "1";
                        d.ApplySeed(); break;
                    }
                    case "struct":
                    {   // struct <模板名|类型> [组] [起端] [末端]：对当前所选线析取结构构件
                        var a3 = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        StructService.EnsureTemplates(Project!);
                        var t = Project!.StructTemplates.FirstOrDefault(x => x.Name == a3[0]) ?? Project.StructTemplates.First(x => x.Type == a3[0]);
                        d.StructTemplate = t.Name;
                        d.StructGroupText = a3.Length > 1 && a3[1] != "-" ? a3[1] : "";
                        d.StructFixStart = a3.Length > 2 && a3[2] != "-" ? a3[2] : "free";
                        d.StructFixEnd = a3.Length > 3 && a3[3] != "-" ? a3[3] : "free";
                        d.ExtractStruct(); break;
                    }
                    case "expect-structs":
                    {
                        var n = int.Parse(arg);
                        var ok = Project!.StructMembers.Count == n;
                        AppendLog($"[draw-check] 结构构件数 {Project.StructMembers.Count}，期望 {n}：{(ok ? "PASS" : "FAIL")}");
                        if (!ok) AppendLog("[error] 结构构件数不符");
                        break;
                    }
                    case "embed": d.EmbedLines(); break;
                    case "unembed": d.UnembedLines(); break;
                    case "expect-embed":
                    {
                        // expect-embed <条数>  或 expect-embed <edgeId> @ <regionId>
                        SyncBack();
                        var a = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (a.Length >= 3 && a[1] == "@")
                        {
                            var eid = long.Parse(a[0]); var rid = long.Parse(a[2]);
                            var ok = Project!.EmbeddedLines.Any(x => x.EdgeId == eid && x.RegionId == rid && x.Kind == "embed");
                            AppendLog($"[draw-check] 嵌入 E{eid}@R{rid} {(ok ? "PASS" : "FAIL")}");
                            if (!ok) AppendLog("[error] 嵌入线断言失败");
                        }
                        else
                        {
                            var want = int.Parse(a[0]);
                            var n = Project!.EmbeddedLines.Count;
                            var ok = n == want;
                            AppendLog($"[draw-check] 嵌入线数 {n}（期望 {want}）{(ok ? "PASS" : "FAIL")}");
                            if (!ok) AppendLog("[error] 嵌入线数不符");
                        }
                        break;
                    }
                    case "tool-embed":
                        d.Tool = DrawTool.Embed; break;
                    case "quality": CheckQuality(); break;
                    case "bbox-supports":
                    {   // 包围盒边界（底固定、左右水平滚动）按几何边挂约束
                        SyncBack();
                        var proj = Project ?? throw new InvalidOperationException(Loc.Get("Dlg.NeedProject"));
                        var n = new BoundaryLoadService().EnsureFrameSupports(proj);
                        Reset(Constraints, proj.Constraints);
                        AppendLog($"[draw-script] 包围盒约束新增 {n} 条，现共 {proj.Constraints.Count}");
                        CommitProject();
                        break;
                    }
                    case "selectall": d.Selection.Clear(); foreach (var e in Project!.Edges) d.Selection.Add(e.Id); break;
                    case "expect-regions":
                    {
                        var n = int.Parse(arg);
                        var ok = Project!.Regions.Count == n;
                        AppendLog($"[draw-check] 区域数 {Project.Regions.Count}，期望 {n}：{(ok ? "PASS" : "FAIL")}");
                        if (!ok) AppendLog("[error] 区域数不符");
                        break;
                    }
                    case "material":
                    {   // material <x,y> <材料ID|名称>
                        var a2 = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        SyncBack();
                        var pt = P(a2[0]);
                        var rid = MeshControlService.RegionAt(Project!, pt) ?? throw new InvalidOperationException(Loc.Get("Draw.Err.NotInFace"));
                        var reg = Project!.Regions.First(r => r.Id == rid);
                        var mat = SoilMaterial.Resolve(Materials, a2[1]) ?? throw new InvalidOperationException(Loc.Get("Err.MatMissing", a2[1]));
                        reg.MaterialId = mat.Id;
                        AppendLog($"[draw-script] 区域 {reg.Name} 材料 = {mat.Id} {mat.Name}");
                        Reset(Regions, Project.Regions);
                        CommitProject();
                        break;
                    }
                    case "expect-analysis":
                    {
                        var got = StagedAnalysis ? "staged" : "static";
                        var ok = string.Equals(got, arg.Trim(), StringComparison.OrdinalIgnoreCase);
                        AppendLog($"[draw-check] 分析模式 {got}，期望 {arg}：{(ok ? "PASS" : "FAIL")}");
                        if (!ok) AppendLog("[error] 分析模式不符");
                        break;
                    }
                    case "expect-soil":
                    {
                        SyncBack();
                        var bad = SoilMaterial.FacesMissingSoil(Project!);
                        var ok = bad.Count == 0;
                        AppendLog($"[draw-check] 未赋土材料的面 {bad.Count}：{(ok ? "PASS" : "FAIL " + string.Join(",", bad))}");
                        if (!ok) AppendLog("[error] 存在未赋土材料的面");
                        break;
                    }
                    case "expect-soil-fail":
                    {
                        // 反向断言：赋料前应能检出未赋土材料的面（守卫用例）。
                        // 检出时记 PASS 且不写 [error]，避免 --exit 把预期失败当成全局失败。
                        SyncBack();
                        var bad = SoilMaterial.FacesMissingSoil(Project!);
                        var ok = bad.Count > 0;
                        AppendLog($"[draw-check] 未赋土材料的面 {bad.Count}（预期检出）：{(ok ? "PASS" : "FAIL 未检出")}");
                        if (!ok) AppendLog("[error] 未检出未赋土材料的面");
                        break;
                    }
                    case "save": SaveProjectCommand.Execute(null); break;
                    case "zoom": RefreshScene(fit: true); break;
                    case "verify-reopen": VerifyReopen(); break;
                    case "expect-lines":
                    {
                        var n = int.Parse(arg);
                        var ok = Project!.Edges.Count == n;
                        AppendLog($"[draw-check] 线数 {Project.Edges.Count}，期望 {n}：{(ok ? "PASS" : "FAIL")}");
                        if (!ok) AppendLog("[error] 线数不符");
                        break;
                    }
                    case "log": AppendLog("[draw-script] " + arg); break;
                    case "sidetree":
                    {   // sidetree model|analysis|results  — 切换侧树页签并重建
                        var tab = (arg ?? "").Trim().ToLowerInvariant() switch
                        {
                            "analysis" or "1" => SideTreeLayers.Analysis,
                            "results" or "result" or "2" => SideTreeLayers.Results,
                            _ => SideTreeLayers.Model,
                        };
                        SideTreeTabIndex = tab;
                        if (Project != null) RebuildTree(Project, _mesh);
                        AppendLog($"[draw-script] sidetree={tab}");
                        break;
                    }
                    case "log-tree":
                        AppendLog("[draw-script] tree=" + string.Join(",", TreeRoots.Select(r => r.Category)));
                        break;
                    case "expect-tree-has":
                    {
                        // expect-tree-has gpoint,gedge,material — 当前侧树页签的工程树应含这些类别
                        var want = arg.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        var haveSet = TreeRoots.Select(r => r.Category).ToHashSet(StringComparer.Ordinal);
                        var have = TreeRoots.Select(r => r.Category).OrderBy(c => c, StringComparer.Ordinal).ToList();
                        var missing = want.Where(w => !haveSet.Contains(w)).ToList();
                        var ok = missing.Count == 0;
                        AppendLog($"[draw-check] tree-has [{string.Join(",", have)}] want [{string.Join(",", want)}] {(ok ? "PASS" : "FAIL missing=" + string.Join(",", missing))}");
                        if (!ok) AppendLog($"[error] 工程树缺少类别：{string.Join(",", missing)}；现有 {string.Join(",", have)}");
                        break;
                    }
                    default: throw new FormatException($"未知指令 {cmd}");
                }
            }
            catch (Exception ex)
            {
                AppendLog($"[error] 脚本第 {ln} 行 \"{line}\"：{ex.Message}");
                if (cmd is "mesh" or "solve") throw;
            }
        }
        AppendLog($"[draw-script] 完成：点 {Project?.Points.Count}，线 {Project?.Edges.Count}，选中 {d.Selection.Count}");
    }

    /// <summary>存盘后从磁盘重新读取，比较点/线/环与内存一致，然后以磁盘版本重新打开。</summary>
    public void VerifyReopen()
    {
        if (Project == null) return;
        SyncBack();
        _db.Save(Project);
        static string Sig(ProjectData p) => JsonSerializer.Serialize(new
        {
            P = p.Points.OrderBy(q => q.Id).Select(q => new { q.Id, X = Math.Round(q.X, 9), Y = Math.Round(q.Y, 9) }),
            E = p.Edges.OrderBy(e => e.Id).Select(e => new { e.Id, e.Kind, e.StartId, e.EndId, Cx = e.Cx is double cx ? Math.Round(cx, 9) : (double?)null, Cy = e.Cy is double cy ? Math.Round(cy, 9) : (double?)null, e.Source, e.Layer }),
            L = p.Loops.OrderBy(l => l.Id).Select(l => new { l.Id, l.RegionId, l.EdgesJson })
        });
        var before = Sig(Project);
        var sel = Drawing.Selection.ToList();
        var reread = _db.Load(Project.DbPath);
        var after = Sig(reread);
        bool ok = before == after;
        AppendLog($"[draw-check] 存盘重开一致性（点 {reread.Points.Count} / 线 {reread.Edges.Count} / 环 {reread.Loops.Count}）：{(ok ? "PASS" : "FAIL")}");
        if (!ok) AppendLog("[error] 重开后几何不一致");
        ApplyProject(reread);
        foreach (var id in sel) Drawing.Selection.Add(id);
        Drawing.Invalidate();
    }
}
