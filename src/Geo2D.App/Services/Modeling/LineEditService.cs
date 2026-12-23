using System.Text.Json;
using Geo2D.App.Geometry;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 线模型编辑（纯数据，无 UI）：geo_points/geo_edges 即“线”，每条 geo_edge 是一段直线或劣弧。
/// 提供 新增/删除/移动/复制/打断/修剪/延伸 与 撤销/重做（快照式，含点、边、环）。
/// 规则：被区域环引用的边可打断（环自动替换为分段序列），但不能删除/移动/修剪/延伸（需先删区域）。
/// </summary>
public sealed class LineEditService
{
    private readonly GeometryService _geo = new();

    /// <summary>工程级撤销栈（与 ApplyEdits 共用）；几何 Checkpoint 走此服务。</summary>
    public UndoService History { get; } = new();

    public const int MaxHistory = UndoService.MaxHistory;

    public bool CanUndo => History.CanUndo;
    public bool CanRedo => History.CanRedo;
    public void ClearHistory() => History.Clear();

    // ------------------------------------------------------------------ 撤销/重做（委托 UndoService 全量快照）
    /// <summary>编辑前调用：记录快照，清空重做栈。</summary>
    public void Checkpoint(ProjectData p) => History.Checkpoint(p);

    /// <summary>编辑失败/无变化时撤回刚才的快照。</summary>
    public void DropCheckpoint() => History.DropCheckpoint();

    /// <summary>出错回滚（Undo）后丢弃产生的重做项。</summary>
    public void DropRedo() => History.DropRedo();

    public bool Undo(ProjectData p) => History.Undo(p);

    public bool Redo(ProjectData p) => History.Redo(p);

    // ------------------------------------------------------------------ 查询
    public static Curve? CurveOf(ProjectData p, GeoEdge e)
    {
        var a = p.Points.FirstOrDefault(q => q.Id == e.StartId);
        var b = p.Points.FirstOrDefault(q => q.Id == e.EndId);
        if (a == null || b == null) return null;
        V2? c = e.Kind == "arc" && e.Cx is double cx && e.Cy is double cy ? new V2(cx, cy) : null;
        return new Curve(new V2(a.X, a.Y), new V2(b.X, b.Y), c);
    }

    public static Dictionary<long, Curve> Curves(ProjectData p)
    {
        var pts = p.Points.ToDictionary(q => q.Id);
        var d = new Dictionary<long, Curve>();
        foreach (var e in p.Edges)
        {
            if (!pts.TryGetValue(e.StartId, out var a) || !pts.TryGetValue(e.EndId, out var b)) continue;
            V2? c = e.Kind == "arc" && e.Cx is double cx && e.Cy is double cy ? new V2(cx, cy) : null;
            d[e.Id] = new Curve(new V2(a.X, a.Y), new V2(b.X, b.Y), c);
        }
        return d;
    }

    /// <summary>参与剖分的边（区域环 + 嵌入线），不含仅被结构构件引用的独立线。</summary>
    public static HashSet<long> LoopEdgeIdsNoMembers(ProjectData p) =>
        p.Loops.SelectMany(l => GeometryService.ParseEdges(l.EdgesJson)).Select(Math.Abs).Concat(p.EmbeddedLines.Select(e => e.EdgeId)).ToHashSet();

    public static HashSet<long> LoopEdgeIds(ProjectData p) =>
        p.Loops.SelectMany(l => GeometryService.ParseEdges(l.EdgesJson)).Select(Math.Abs)
            .Concat(p.EmbeddedLines.Select(e => e.EdgeId))
            .Concat(p.StructMembers.SelectMany(m => GeometryService.ParseEdges(m.EdgesJson).Concat(GeometryService.ParseEdges(m.BondEdgesJson))).Select(Math.Abs)).ToHashSet();

    /// <summary>拾取：距 pt 最近且在 tol 内的线。</summary>
    public static long? Pick(ProjectData p, V2 pt, double tol)
    {
        long? best = null; double bd = tol;
        foreach (var (id, c) in Curves(p))
        {
            var d = c.Project(pt).Dist;
            if (d <= bd) { bd = d; best = id; }
        }
        return best;
    }

    /// <summary>框选：crossing=false 窗选（完全包含），true 交叉选。</summary>
    public static List<long> BoxSelect(ProjectData p, V2 a, V2 b, bool crossing)
    {
        var lo = new V2(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y));
        var hi = new V2(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y));
        return Curves(p).Where(kv => crossing ? Geom.CrossesBox(kv.Value, lo, hi) : Geom.InsideBox(kv.Value, lo, hi))
            .Select(kv => kv.Key).ToList();
    }

    // ------------------------------------------------------------------ 新增
    /// <summary>新增一段线（同端点同几何的已有边被复用）。返回边 ID。</summary>
    /// <summary>消除浮点噪声（如 3.7e-16 → 0），保留 10 位小数。</summary>
    public static Curve Clean(Curve c)
    {
        static V2 R(V2 v) => new(Math.Round(v.X, 10) + 0.0, Math.Round(v.Y, 10) + 0.0);
        return new Curve(R(c.A), R(c.B), c.C is V2 cc ? R(cc) : null);
    }

    public long AddCurve(ProjectData p, Curve c, string source = "draw", string? layer = null)
    {
        c = Clean(c);
        if (c.A.Dist(c.B) < 1e-9) throw new ArgumentException(Loc.Get("Line.Err.ZeroLen"));
        if (c.IsArc && Math.Abs(c.Sweep) > Math.PI - 1e-6) throw new ArgumentException(Loc.Get("Line.Err.ArcSweep"));
        var a = _geo.GetOrAddPoint(p, c.A.X, c.A.Y).Id;
        var b = _geo.GetOrAddPoint(p, c.B.X, c.B.Y).Id;
        var before = p.Edges.Count;
        var id = Math.Abs(c.IsArc ? _geo.GetOrAddEdge(p, a, b, "arc", c.C!.Value.X, c.C.Value.Y) : _geo.GetOrAddEdge(p, a, b));
        if (p.Edges.Count > before)
        {
            var e = p.Edges[^1];
            e.Source = source; e.Layer = layer;
        }
        return id;
    }

    public List<long> AddCurves(ProjectData p, IEnumerable<Curve> cs, string source = "draw", string? layer = null) =>
        cs.Where(c => c.A.Dist(c.B) >= 1e-9).Select(c => AddCurve(p, c, source, layer)).ToList();

    // ------------------------------------------------------------------ 删除 / 移动 / 复制
    /// <summary>删除线；被区域引用的跳过。返回 (删除数, 跳过数)。</summary>
    public (int Deleted, int Skipped) Delete(ProjectData p, IEnumerable<long> ids)
    {
        var used = LoopEdgeIds(p); int del = 0, skip = 0;
        foreach (var id in ids.Distinct().ToList())
        {
            if (used.Contains(id)) { skip++; continue; }
            del += p.Edges.RemoveAll(e => e.Id == id);
        }
        CleanPoints(p);
        return (del, skip);
    }

    /// <summary>平移线（保持边 ID）；被区域引用的跳过。</summary>
    public (int Moved, int Skipped) Move(ProjectData p, IEnumerable<long> ids, V2 d)
    {
        var used = LoopEdgeIds(p); var cs = Curves(p); int n = 0, skip = 0;
        var targets = ids.Distinct().Where(id => cs.ContainsKey(id)).ToList();
        // 先算新坐标再改，避免共点被多次平移
        var moved = targets.Where(id => !used.Contains(id)).Select(id => (id, c: cs[id].Move(d))).ToList();
        skip = targets.Count - moved.Count;
        foreach (var (id, c) in moved)
        {
            var e = p.Edges.First(x => x.Id == id);
            e.StartId = -1; e.EndId = -1;
        }
        CleanPoints(p);
        foreach (var (id, c) in moved)
        {
            var e = p.Edges.First(x => x.Id == id);
            e.StartId = _geo.GetOrAddPoint(p, c.A.X, c.A.Y).Id;
            e.EndId = _geo.GetOrAddPoint(p, c.B.X, c.B.Y).Id;
            if (c.IsArc) { e.Cx = c.C!.Value.X; e.Cy = c.C.Value.Y; }
            n++;
        }
        CleanPoints(p);
        return (n, skip);
    }

    /// <summary>复制线（平移 d），返回新边 ID（来源/图层沿用原线）。</summary>
    public List<long> Copy(ProjectData p, IEnumerable<long> ids, V2 d)
    {
        var cs = Curves(p); var res = new List<long>();
        foreach (var id in ids.Distinct().ToList())
        {
            if (!cs.TryGetValue(id, out var c)) continue;
            var src = p.Edges.First(e => e.Id == id);
            res.Add(AddCurve(p, c.Move(d), src.Source is null or "region" ? "edit" : src.Source, src.Layer));
        }
        return res;
    }

    // ------------------------------------------------------------------ 打断 / 修剪 / 延伸
    /// <summary>
    /// 用若干段替换一条边：首段沿用原 ID（稳定），其余新 ID；pieces 须按原方向首尾相接（打断）。
    /// 引用该边的环自动替换为分段序列。返回新的 ID 序列。
    /// </summary>
    public List<long> Replace(ProjectData p, long id, IReadOnlyList<Curve> pieces, bool contiguous = true)
    {
        var e = p.Edges.First(x => x.Id == id);
        var src = e.Source; var layer = e.Layer; var name = e.Name;
        if (pieces.Count == 0)
        {
            p.Edges.Remove(e); CleanPoints(p); return new();
        }
        var ids = new List<long>();
        for (int i = 0; i < pieces.Count; i++)
        {
            var c = Clean(pieces[i]);
            var a = _geo.GetOrAddPoint(p, c.A.X, c.A.Y).Id;
            var b = _geo.GetOrAddPoint(p, c.B.X, c.B.Y).Id;
            GeoEdge t;
            if (i == 0) t = e;
            else
            {
                t = new GeoEdge { Id = GeometryService.NextId(p.Edges.Select(q => q.Id)), Source = src ?? "region", Layer = layer, Name = name };
                p.Edges.Add(t);
            }
            t.StartId = a; t.EndId = b;
            t.Kind = c.IsArc ? "arc" : "line";
            t.Cx = c.IsArc ? c.C!.Value.X : null; t.Cy = c.IsArc ? c.C!.Value.Y : null;
            ids.Add(t.Id);
        }
        if (ids.Count > 1) PropagateSeeds(p, ids, pieces);
        if (contiguous && ids.Count > 1)
            foreach (var m in p.StructMembers)
            {
                string Sub(string json)
                {
                    var seq = GeometryService.ParseEdges(json);
                    if (!seq.Any(v => Math.Abs(v) == id)) return json;
                    var ns = new List<long>();
                    foreach (var v in seq)
                        if (v == id) ns.AddRange(ids); else if (v == -id) ns.AddRange(Enumerable.Reverse(ids).Select(x => -x)); else ns.Add(v);
                    return JsonSerializer.Serialize(ns);
                }
                m.EdgesJson = Sub(m.EdgesJson); m.BondEdgesJson = Sub(m.BondEdgesJson);
            }
        if (contiguous && ids.Count > 1)
            foreach (var em in p.EmbeddedLines.Where(x => x.EdgeId == id).ToList())
                foreach (var nid in ids.Skip(1))
                    p.EmbeddedLines.Add(new GeoEmbeddedLine { Id = GeometryService.NextId(p.EmbeddedLines.Select(x => x.Id)), EdgeId = nid, RegionId = em.RegionId, Kind = em.Kind, PropsJson = em.PropsJson });
        if (contiguous && ids.Count > 1) PropagateBcLoads(p, id, ids, pieces);
        if (contiguous && ids.Count > 1)
            foreach (var l in p.Loops)
            {
                var seq = GeometryService.ParseEdges(l.EdgesJson);
                if (!seq.Any(v => Math.Abs(v) == id)) continue;
                var ns = new List<long>();
                foreach (var v in seq)
                {
                    if (v == id) ns.AddRange(ids);
                    else if (v == -id) ns.AddRange(Enumerable.Reverse(ids).Select(x => -x));
                    else ns.Add(v);
                }
                l.EdgesJson = JsonSerializer.Serialize(ns);
                // 参数化区域（矩形/多边形）的边被打断后改为按环定义，避免被参数重建覆盖
                foreach (var r in p.Regions.Where(r => r.Id == l.RegionId && r.GeomType is ("rectangle" or "polygon")))
                    r.GeomType = "loops";
            }
        CleanPoints(p);
        return ids;
    }

    /// <summary>播种随分段走：尺寸/偏置照抄；分段数按各段长度比例分配（每段 ≥1）。</summary>
    private static void PropagateSeeds(ProjectData p, List<long> ids, IReadOnlyList<Curve> pieces)
    {
        var first = p.Edges.First(x => x.Id == ids[0]);
        if (!first.HasSeed) return;
        var total = pieces.Sum(c => c.Length);
        var n0 = first.SeedCount;
        for (int i = 0; i < ids.Count; i++)
        {
            var t = p.Edges.First(x => x.Id == ids[i]);
            t.SeedSize = first.SeedSize; t.SeedBias = first.SeedBias;
            t.SeedCount = n0 is int n ? Math.Max(1, (int)Math.Round(n * pieces[i].Length / Math.Max(total, 1e-300))) : null;
        }
    }

    /// <summary>
    /// 打断后边界/荷载随边走：挂在原边 E{id} 上的约束、荷载复制到各新分段；
    /// 梯形分布荷载 q1→q2 按分段弧长位置线性插值（保证合力不变）。
    /// </summary>
    private static void PropagateBcLoads(ProjectData p, long id, List<long> ids, IReadOnlyList<Curve> pieces)
    {
        var tgt = $"E{id}";
        var total = pieces.Sum(c => c.Length);
        var s = new List<double> { 0 };
        foreach (var c in pieces) s.Add(s[^1] + c.Length / Math.Max(total, 1e-300));
        static T Clone<T>(T x) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(x))!;
        foreach (var c in p.Constraints.Where(c => string.Equals(c.Target?.Trim(), tgt, StringComparison.OrdinalIgnoreCase)).ToList())
            for (int k = 1; k < ids.Count; k++)
            {
                var n = Clone(c);
                n.Id = GeometryService.NextId(p.Constraints.Select(x => x.Id)); n.Target = $"E{ids[k]}";
                n.Name = NameUtil.UniqueName($"{c.Name}#{k + 1}", p.Constraints.Select(x => x.Name));
                p.Constraints.Add(n);
            }
        foreach (var l in p.Loads.Where(l => string.Equals(l.Target?.Trim(), tgt, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            double? q1 = l.Q1, q2 = l.Q2 ?? l.Q1;
            double? Q(double t) => q1 is double a && q2 is double b ? a + (b - a) * t : null;
            for (int k = 1; k < ids.Count; k++)
            {
                var n = Clone(l);
                n.Id = GeometryService.NextId(p.Loads.Select(x => x.Id)); n.Target = $"E{ids[k]}";
                n.Name = NameUtil.UniqueName($"{l.Name}#{k + 1}", p.Loads.Select(x => x.Name));
                if (q1 != null) { n.Q1 = Q(s[k]); n.Q2 = Q(s[k + 1]); }
                p.Loads.Add(n);
            }
            if (q1 != null) { l.Q1 = Q(0); l.Q2 = Q(s[1]); }
        }
    }

    /// <summary>在点 at（投影到线上）处打断。返回新 ID 序列；点在端点附近则不打断返回 null。</summary>
    public List<long>? BreakAt(ProjectData p, long id, V2 at, double tol = 1e-6)
    {
        var c = CurveOf(p, p.Edges.First(e => e.Id == id))!;
        var t = c.Project(at).T;
        if (c.At(t).Dist(c.A) < tol || c.At(t).Dist(c.B) < tol) return null;
        return Replace(p, id, Geom.SplitAt(c, new[] { t }));
    }

    /// <summary>
    /// 在交点处打断。ids 为空 = 全部线。
    /// 非空时按「选中的线」为主：与<b>全部</b>线求交，但只切选中的线，
    /// 未选线保持原样（只选一条相交线时也能在该交点断开）。
    /// 返回被打断的线数。
    /// </summary>
    public int BreakAtIntersections(ProjectData p, IEnumerable<long>? ids = null)
    {
        var cs = Curves(p);
        var explicitSel = ids?.ToList() is { Count: > 0 } l ? l : null;
        var sel = (explicitSel ?? cs.Keys.ToList()).Where(cs.ContainsKey).Distinct().ToList();
        var cuts = sel.ToDictionary(i => i, _ => new List<double>());
        if (explicitSel == null)
        {
            // 全部线：选择集内部两两求交，每个交点只加一次
            for (int i = 0; i < sel.Count; i++)
                for (int j = i + 1; j < sel.Count; j++)
                    foreach (var x in Geom.Intersect(cs[sel[i]], cs[sel[j]], 1e-9))
                    {
                        cuts[sel[i]].Add(x.Ta); cuts[sel[j]].Add(x.Tb);
                    }
        }
        else
        {
            // 指定选择：选中线与全部线（含未选中的）求交，只累加选中线一侧的参数，
            // 未选线不被切割。
            foreach (var a in sel)
                foreach (var (o, c) in cs)
                {
                    if (o == a) continue;
                    foreach (var x in Geom.Intersect(cs[a], c, 1e-9))
                        cuts[a].Add(x.Ta);
                }
        }
        int n = 0;
        foreach (var (id, ts) in cuts)
        {
            var pieces = Geom.SplitAt(cs[id], ts);
            if (pieces.Count < 2) continue;
            Replace(p, id, pieces); n++;
        }
        return n;
    }

    /// <summary>修剪：删除 id 线上包含 pick 的那一段（以其它全部线为剪切边）。返回是否修剪。</summary>
    public bool Trim(ProjectData p, long id, V2 pick, IEnumerable<long>? cutters = null)
    {
        if (LoopEdgeIds(p).Contains(id)) throw new InvalidOperationException(Loc.Get("Line.Err.TrimBoundary", id));
        var cs = Curves(p);
        var cut = (cutters ?? cs.Keys).Where(k => k != id && cs.ContainsKey(k)).Select(k => cs[k]);
        var keep = Geom.Trim(cs[id], pick, cut);
        if (keep == null) return false;
        Replace(p, id, keep, contiguous: false);
        return true;
    }

    /// <summary>延伸：把靠近 pick 的端点延伸到最近边界（其它全部线）。返回是否延伸。</summary>
    public bool Extend(ProjectData p, long id, V2 pick, IEnumerable<long>? boundaries = null)
    {
        if (LoopEdgeIds(p).Contains(id)) throw new InvalidOperationException(Loc.Get("Line.Err.ExtendBoundary", id));
        var cs = Curves(p);
        var bnd = (boundaries ?? cs.Keys).Where(k => k != id && cs.ContainsKey(k)).Select(k => cs[k]);
        var res = Geom.Extend(cs[id], pick, bnd);
        if (res == null) return false;
        Replace(p, id, res, contiguous: false);
        return true;
    }


    // ------------------------------------------------------------------ 按选择：点/线/面
    /// <summary>删除面：去掉环、嵌入线、区域目标荷载与施工步条目；边界线保留。</summary>
    public int DeleteRegions(ProjectData p, IEnumerable<long> regionIds)
    {
        int n = 0;
        foreach (var rid in regionIds.Distinct().ToList())
        {
            if (p.Regions.All(r => r.Id != rid)) continue;
            p.Loops.RemoveAll(l => l.RegionId == rid);
            p.EmbeddedLines.RemoveAll(e => e.RegionId == rid);
            p.Loads.RemoveAll(l =>
            {
                if (l.RegionId == rid) return true;
                var (k, id) = ProjectDbService.ParseTarget(l.Target);
                return k == "region" && id == rid;
            });
            foreach (var s in p.Stages)
                s.Items.RemoveAll(i => FaceService.IsRegionTargetKind(i.Kind) && i.TargetId == rid);
            p.Regions.RemoveAll(r => r.Id == rid);
            n++;
        }
        return n;
    }

    /// <summary>删除点：先删仍引用该点的非环边，再删点；仍被区域环占用的点跳过。</summary>
    public (int Deleted, int Skipped) DeletePoints(ProjectData p, IEnumerable<long> pointIds)
    {
        var want = pointIds.Distinct().Where(id => p.Points.Any(q => q.Id == id)).ToHashSet();
        if (want.Count == 0) return (0, 0);
        var loop = LoopEdgeIds(p);
        // 先删引用这些点的非环边，使点可释放
        var incident = p.Edges.Where(e => !loop.Contains(e.Id) && (want.Contains(e.StartId) || want.Contains(e.EndId)))
            .Select(e => e.Id).ToList();
        if (incident.Count > 0) Delete(p, incident);
        int del = 0, skip = 0;
        var stillUsed = p.Edges.SelectMany(e => new[] { e.StartId, e.EndId }).ToHashSet();
        foreach (var id in want.ToList())
        {
            if (stillUsed.Contains(id)) { skip++; continue; }
            del += p.Points.RemoveAll(q => q.Id == id);
        }
        return (del, skip);
    }

    /// <summary>
    /// 按当前选择删除：先删面（解锁环边），再删线，再删点。过滤器不参与，只看已选集合。
    /// </summary>
    public (int Edges, int Points, int Regions, int SkippedEdges, int SkippedPoints) DeleteSelection(
        ProjectData p, IEnumerable<long> edgeIds, IEnumerable<long> pointIds, IEnumerable<long> regionIds)
    {
        var regions = DeleteRegions(p, regionIds);
        var (de, se) = Delete(p, edgeIds);
        var (dp, sp) = DeletePoints(p, pointIds);
        return (de, dp, regions, se, sp);
    }

    /// <summary>区域环上的点 ID。</summary>
    public static HashSet<long> RegionPointIds(ProjectData p, long regionId)
    {
        var edgeIds = p.Loops.Where(l => l.RegionId == regionId)
            .SelectMany(l => GeometryService.ParseEdges(l.EdgesJson)).Select(Math.Abs).ToHashSet();
        return p.Edges.Where(e => edgeIds.Contains(e.Id))
            .SelectMany(e => new[] { e.StartId, e.EndId }).ToHashSet();
    }

    /// <summary>区域环上的边 ID。</summary>
    public static HashSet<long> RegionEdgeIds(ProjectData p, long regionId) =>
        p.Loops.Where(l => l.RegionId == regionId)
            .SelectMany(l => GeometryService.ParseEdges(l.EdgesJson)).Select(Math.Abs).ToHashSet();

    /// <summary>
    /// 按选择移动：选中面的环顶点就地平移（并改 GeomType=loops）；选中点就地平移；
    /// 其余选中独立线沿用 Move（所属面未选的环边跳过）。
    /// </summary>
    public (int Edges, int Points, int Regions, int Skipped) MoveSelection(
        ProjectData p, IEnumerable<long> edgeIds, IEnumerable<long> pointIds, IEnumerable<long> regionIds, V2 d)
    {
        if (Math.Abs(d.X) < 1e-15 && Math.Abs(d.Y) < 1e-15) return (0, 0, 0, 0);
        var rids = regionIds.Distinct().Where(id => p.Regions.Any(r => r.Id == id)).ToHashSet();
        var pts = new HashSet<long>();
        var regionEdge = new HashSet<long>();
        foreach (var rid in rids)
        {
            regionEdge.UnionWith(RegionEdgeIds(p, rid));
            pts.UnionWith(RegionPointIds(p, rid));
            var r = p.Regions.First(x => x.Id == rid);
            if (r.GeomType is "rectangle" or "polygon") r.GeomType = "loops";
        }
        pts.UnionWith(pointIds.Distinct().Where(id => p.Points.Any(q => q.Id == id)));

        // 未选中面的环边及其顶点受保护，不能被点选拖歪
        var protectedEdges = LoopEdgeIds(p);
        protectedEdges.ExceptWith(regionEdge);
        var protectedPts = p.Edges.Where(e => protectedEdges.Contains(e.Id))
            .SelectMany(e => new[] { e.StartId, e.EndId }).ToHashSet();
        pts.ExceptWith(protectedPts);

        int movedPts = 0;
        foreach (var q in p.Points.Where(q => pts.Contains(q.Id)))
        {
            q.X += d.X; q.Y += d.Y;
            movedPts++;
        }
        // 圆弧圆心：环边，或两端点均已平移的选中独立线
        var freeEdgeSet = edgeIds.Distinct().Where(id => !regionEdge.Contains(id)).ToHashSet();
        foreach (var e in p.Edges.Where(e => e.Cx != null && e.Cy != null
                     && (regionEdge.Contains(e.Id) || (freeEdgeSet.Contains(e.Id) && pts.Contains(e.StartId) && pts.Contains(e.EndId)))))
        {
            e.Cx += d.X; e.Cy += d.Y;
        }

        // 独立线：若端点已就地平移则不再 Move（避免「全部几何」时点+线双重位移）；否则沿用旧 Move（拆点平移）
        var needMove = new List<long>();
        int already = 0;
        foreach (var id in freeEdgeSet)
        {
            var e = p.Edges.FirstOrDefault(x => x.Id == id);
            if (e == null) continue;
            if (pts.Contains(e.StartId) && pts.Contains(e.EndId)) already++;
            else needMove.Add(id);
        }
        var (me, sk) = needMove.Count > 0 ? Move(p, needMove, d) : (0, 0);
        return (me + already + regionEdge.Count, movedPts, rids.Count, sk);
    }

    /// <summary>
    /// 按选择复制：独立线 Copy；面复制为新点/边/环/区域；孤立点复制为新点（暂不 Clean，以保留）。
    /// </summary>
    public (int Edges, int Points, int Regions) CopySelection(
        ProjectData p, IEnumerable<long> edgeIds, IEnumerable<long> pointIds, IEnumerable<long> regionIds, V2 d)
    {
        var rids = regionIds.Distinct().Where(id => p.Regions.Any(r => r.Id == id)).ToList();
        var coveredEdges = new HashSet<long>();
        int nReg = 0, nEdge = 0, nPt = 0;
        foreach (var rid in rids)
        {
            var (ne, _) = CopyRegion(p, rid, d);
            coveredEdges.UnionWith(RegionEdgeIds(p, rid));
            nEdge += ne; nReg++;
        }
        var free = edgeIds.Distinct().Where(id => !coveredEdges.Contains(id)).ToList();
        var copied = Copy(p, free, d);
        nEdge += copied.Count;

        var skipPts = RegionPointIdsAcross(p, rids);
        foreach (var eid in free)
        {
            var e = p.Edges.FirstOrDefault(x => x.Id == eid);
            if (e != null) { skipPts.Add(e.StartId); skipPts.Add(e.EndId); }
        }
        // 仅复制「未随线/面复制」的选中点
        foreach (var id in pointIds.Distinct())
        {
            var src = p.Points.FirstOrDefault(q => q.Id == id);
            if (src == null) continue;
            if (skipPts.Contains(id)) continue;
            var np = new GeoPoint
            {
                Id = GeometryService.NextId(p.Points.Select(q => q.Id)),
                X = src.X + d.X,
                Y = src.Y + d.Y,
                Name = src.Name
            };
            p.Points.Add(np);
            nPt++;
        }
        return (nEdge, nPt, nReg);
    }

    static HashSet<long> RegionPointIdsAcross(ProjectData p, IEnumerable<long> rids)
    {
        var s = new HashSet<long>();
        foreach (var rid in rids) s.UnionWith(RegionPointIds(p, rid));
        return s;
    }

    /// <summary>复制一个面：新点、新边、新环、新区域（GeomType=loops）。返回 (新边数, 新区域Id)。</summary>
    public (int Edges, long RegionId) CopyRegion(ProjectData p, long regionId, V2 d)
    {
        var host = p.Regions.First(r => r.Id == regionId);
        var loops = p.Loops.Where(l => l.RegionId == regionId).OrderBy(l => l.Seq).ToList();
        var oldEdges = loops.SelectMany(l => GeometryService.ParseEdges(l.EdgesJson)).Select(Math.Abs).Distinct().ToList();
        var ptMap = new Dictionary<long, long>();
        long MapPt(long oid)
        {
            if (ptMap.TryGetValue(oid, out var nid)) return nid;
            var s = p.Points.First(q => q.Id == oid);
            var n = _geo.GetOrAddPoint(p, s.X + d.X, s.Y + d.Y);
            return ptMap[oid] = n.Id;
        }
        var edgeMap = new Dictionary<long, long>();
        foreach (var oid in oldEdges)
        {
            var e = p.Edges.First(x => x.Id == oid);
            var a = MapPt(e.StartId); var b = MapPt(e.EndId);
            double? cx = e.Cx, cy = e.Cy;
            if (cx != null && cy != null) { cx += d.X; cy += d.Y; }
            long signed;
            if (e.Kind == "arc" && cx != null && cy != null)
                signed = _geo.GetOrAddEdge(p, a, b, "arc", cx, cy);
            else
                signed = _geo.GetOrAddEdge(p, a, b);
            var ne = p.Edges.First(x => x.Id == Math.Abs(signed));
            if (ne.Source is null or "region") ne.Source = "edit";
            if (ne.Layer == null) ne.Layer = e.Layer;
            edgeMap[oid] = signed;
        }
        List<long> Remap(IEnumerable<long> signed) =>
            signed.Select(s => Math.Sign(s) * edgeMap[Math.Abs(s)]).ToList();

        var outer = loops.FirstOrDefault(l => l.Role == "outer");
        if (outer == null) return (0, 0);
        var r = _geo.AddLoopRegion(p, host.Name + "_copy", host.MaterialId, Remap(GeometryService.ParseEdges(outer.EdgesJson)));
        r.MeshLc = host.MeshLc; r.MeshElement = host.MeshElement; r.MeshGroup = host.MeshGroup; r.Layer = host.Layer; r.FacePropId = host.FacePropId;
        r.WaterTableY = host.WaterTableY; r.WaterLineJson = host.WaterLineJson; r.Notes = host.Notes;
        foreach (var h in loops.Where(l => l.Role == "hole"))
            _geo.AddHole(p, r.Id, Remap(GeometryService.ParseEdges(h.EdgesJson)));
        return (edgeMap.Count, r.Id);
    }


    /// <summary>回收无引用的点。</summary>
    public static void CleanPoints(ProjectData p)
    {
        var used = p.Edges.SelectMany(e => new[] { e.StartId, e.EndId }).ToHashSet();
        p.Points.RemoveAll(q => !used.Contains(q.Id));
    }
}
