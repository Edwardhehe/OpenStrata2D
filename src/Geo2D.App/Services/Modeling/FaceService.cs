using System.Text.Json;
using Geo2D.App.Geometry;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>线生成面结果。</summary>
public sealed record FaceBuildReport(int Created, int Skipped, int HolesAdded, int SplitEdges, List<long> OpenEdges,
    List<long> NewRegionIds, string Message);

/// <summary>用线分割面结果。</summary>
public sealed record FaceSplitReport(int SplitRegions, int NewFaces, int SplitEdges, List<long> NewRegionIds, string Message);

/// <summary>
/// GTS 式“线生成面”（纯数据，无 UI）：
/// 1) 所选线彼此及与其它线/区域边在交点处打断（区域环自动更新，共点共边）；
/// 2) FaceFinder 搜索最小闭合环；面套面自动成孔；
/// 3) 与已有区域重复或位于已有区域内部的面跳过；独立的闭合分量若落在已有区域内，则给该区域挖孔；
/// 4) 新面 = loops 区域，边直接复用 geo_edges（相邻面共边 → 剖分共节点），不自动赋材料（材料经二维属性在网格流程挂接）。
/// 撤销由调用方在执行前 Checkpoint。
/// </summary>
public sealed class FaceService
{
    private readonly LineEditService _lines;
    private readonly GeometryService _geo = new();
    public FaceService(LineEditService lines) => _lines = lines;

    public FaceBuildReport FacesFromLines(ProjectData p, IEnumerable<long> selection, long? materialId = null,
        double tolerance = 1e-9, string? geomGroup = null)
    {
        var sel = selection.Distinct().Where(id => p.Edges.Any(e => e.Id == id)).ToHashSet();
        if (sel.Count == 0) return new(0, 0, 0, 0, new(), new(), Loc.Get("Face.NoSel"));
        var tol = Math.Max(1e-12, tolerance);

        // ---------------------------------------------------------------- 0) 误差内端点合并（选择线路径：将近接点并到同一顶点，便于成环）
        MergeCloseEndpoints(p, sel, tol);

        // ---------------------------------------------------------------- 1) 交点打断
        var cs = LineEditService.Curves(p);
        var cuts = cs.Keys.ToDictionary(k => k, _ => new List<double>());
        var selList = sel.ToList(); var all = cs.Keys.ToList();
        for (int i = 0; i < selList.Count; i++)
            foreach (var o in all)
            {
                var a = selList[i];
                if (o == a || (sel.Contains(o) && all.IndexOf(o) < all.IndexOf(a))) continue;
                foreach (var x in Geom.Intersect(cs[a], cs[o], tol)) { cuts[a].Add(x.Ta); cuts[o].Add(x.Tb); }
            }
        int split = 0;
        foreach (var (id, ts) in cuts)
        {
            var pieces = Geom.SplitAt(cs[id], ts);
            if (pieces.Count < 2) continue;
            var ids = _lines.Replace(p, id, pieces);
            if (sel.Contains(id)) foreach (var n in ids) sel.Add(n);
            split++;
        }

        // ---------------------------------------------------------------- 2) 找面
        cs = LineEditService.Curves(p);
        var ge = p.Edges.Where(e => sel.Contains(e.Id) && cs.ContainsKey(e.Id))
            .Select(e => new GraphEdge(e.Id, e.StartId, e.EndId, cs[e.Id])).ToList();
        var fr = FaceFinder.Find(ge);

        // ---------------------------------------------------------------- 3) 与已有区域比较
        List<(RegionModel R, List<GeoLoop> Outer, List<GeoLoop> Holes)> Existing() => p.Regions.Select(r => (R: r, Outer: p.Loops.Where(l => l.RegionId == r.Id && l.Role == "outer").ToList(),
            Holes: p.Loops.Where(l => l.RegionId == r.Id && l.Role == "hole").ToList())).ToList();
        var existing = Existing();
        List<V2> Poly(GeoLoop l) => GeometryService.TessellateLoop(p, l, 48).Select(v => new V2(v.X, v.Y)).ToList();
        bool InRegion(V2 q, (RegionModel R, List<GeoLoop> Outer, List<GeoLoop> Holes) x) =>
            x.Outer.Any(o => FaceFinder.PointInPolygon(q, Poly(o))) && !x.Holes.Any(h => FaceFinder.PointInPolygon(q, Poly(h)));
        HashSet<long> Abs(IEnumerable<long> s) => s.Select(Math.Abs).ToHashSet();

        long? mat = materialId; // 面几何不挂材料；材料经二维属性在网格流程赋给面
        int created = 0, skipped = 0, holes = 0; var newIds = new List<long>(); var msgs = new List<string>();
        // 独立闭合分量落在已有区域内 → 给已有区域挖孔
        foreach (var b in fr.FreeOuterBoundaries)
        {
            var q = cs[b[0].Key].Mid;
            var host = existing.Where(x => x.Outer.Any(o => FaceFinder.PointInPolygon(q, Poly(o)))).FirstOrDefault();
            if (host.R == null) continue;
            var key = Abs(b.Select(d => d.Signed));
            if (host.Holes.Any(h => Abs(GeometryService.ParseEdges(h.EdgesJson)).SetEquals(key))) continue;
            if (host.Outer.Any(o => Abs(GeometryService.ParseEdges(o.EdgesJson)).Overlaps(key))) continue;
            _geo.AddHole(p, host.R.Id, b.Select(d => d.Signed).ToList()); holes++;
            if (host.R.GeomType is "rectangle" or "polygon") host.R.GeomType = "loops";
            msgs.Add(Loc.Get("Face.AddHole", host.R.Name));
        }
        existing = Existing();
        // 已作为孔的边集（本批识别 + 已有区域孔）不再单独生成内面
        var holeEdgeSets = fr.Faces.SelectMany(f => f.Holes).Select(h => Abs(h.Select(d => d.Signed)))
            .Concat(existing.SelectMany(x => x.Holes.Select(h => Abs(GeometryService.ParseEdges(h.EdgesJson)))))
            .ToList();
        foreach (var f in fr.Faces.OrderByDescending(f => f.OuterArea))
        {
            var key = Abs(f.Outer.Select(d => d.Signed));
            if (holeEdgeSets.Any(hk => hk.SetEquals(key))) continue;
            var dup = existing.FirstOrDefault(x => x.Outer.Any(o => Abs(GeometryService.ParseEdges(o.EdgesJson)).SetEquals(key)));
            if (dup.R != null)
            {
                // 重复面：若新识别出孔而原区域没有，则给原区域补孔
                foreach (var h in f.Holes)
                {
                    var hk = Abs(h.Select(d => d.Signed));
                    if (dup.Holes.Any(x => Abs(GeometryService.ParseEdges(x.EdgesJson)).SetEquals(hk))) continue;
                    _geo.AddHole(p, dup.R.Id, h.Select(d => d.Signed).ToList()); holes++;
                    if (dup.R.GeomType is "rectangle" or "polygon") dup.R.GeomType = "loops";
                    msgs.Add(Loc.Get("Face.AddHole", dup.R.Name));
                }
                if (f.Holes.Count > 0) existing = Existing();
                skipped++; msgs.Add(Loc.Get("Face.Dup", dup.R.Name)); continue;
            }
            var ip = FaceFinder.InteriorPoint(f.Outer, cs);
            var host = existing.FirstOrDefault(x => InRegion(ip, x));
            if (host.R != null) { skipped++; msgs.Add(Loc.Get("Face.Inside", host.R.Name)); continue; }
            var r = _geo.AddLoopRegion(p, $"face_{GeometryService.NextId(p.Regions.Select(q => q.Id))}", mat, f.Outer.Select(d => d.Signed).ToList());
            if (!string.IsNullOrWhiteSpace(geomGroup)) r.Layer = geomGroup.Trim(); // 几何组≠网格组
            foreach (var h in f.Holes) { _geo.AddHole(p, r.Id, h.Select(d => d.Signed).ToList()); holes++; }
            newIds.Add(r.Id); created++;
        }
        var open = fr.Open.Distinct().OrderBy(x => x).ToList();
        var msg = Loc.Get("Face.Created", created)
                  + (holes > 0 ? Loc.Get("Face.Holes", holes) : "")
                  + (skipped > 0 ? Loc.Get("Face.Skip", skipped, string.Join(Loc.Get("Common.SemiSep"), msgs.Distinct())) : "")
                  + (split > 0 ? Loc.Get("Face.SplitN", split) : "")
                  + (open.Count > 0 ? Loc.Get("Common.SemiSep") + Loc.Get("Face.Open", open.Count, string.Join(",", open.Select(x => "E" + x))) : "");
        if (created == 0 && holes == 0 && fr.Faces.Count == 0) msg = Loc.Get("Face.NoLoop") + (open.Count > 0 ? Loc.Get("Face.OpenShort", string.Join(",", open.Select(x => "E" + x))) : "");
        return new(created, skipped, holes, split, open, newIds, msg);
    }

    /// <summary>保证存在土体默认材料；跳过 Notes=struct 的桩/墙钢模板，避免新面误绑 C30。</summary>
    /// <summary>
    /// 将所选边端点中距离 ≤ tol 的点合并到保留点（改写边 StartId/EndId，删除孤儿点）。
    /// 使「误差」对话框参数能把近接但不共点的线连成环。
    /// </summary>
    public static int MergeCloseEndpoints(ProjectData p, IEnumerable<long> edgeIds, double tol)
    {
        var ids = edgeIds.ToHashSet();
        var used = p.Edges.Where(e => ids.Contains(e.Id))
            .SelectMany(e => new[] { e.StartId, e.EndId }).Distinct().ToList();
        if (used.Count < 2) return 0;
        var pts = p.Points.Where(q => used.Contains(q.Id)).ToDictionary(q => q.Id);
        // union-find by proximity
        var parent = used.ToDictionary(id => id);
        long Find(long x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        void Union(long a, long b) { a = Find(a); b = Find(b); if (a != b) parent[a] = b; }
        for (int i = 0; i < used.Count; i++)
            for (int j = i + 1; j < used.Count; j++)
            {
                var a = pts[used[i]]; var b = pts[used[j]];
                var dx = a.X - b.X; var dy = a.Y - b.Y;
                if (dx * dx + dy * dy <= tol * tol) Union(used[i], used[j]);
            }
        var map = used.ToDictionary(id => id, id => Find(id));
        int n = 0;
        foreach (var e in p.Edges)
        {
            if (!ids.Contains(e.Id)) continue;
            var ns = map.GetValueOrDefault(e.StartId, e.StartId);
            var ne = map.GetValueOrDefault(e.EndId, e.EndId);
            if (ns != e.StartId || ne != e.EndId) { e.StartId = ns; e.EndId = ne; n++; }
        }
        // drop unused points that were merged away
        var still = p.Edges.SelectMany(e => new[] { e.StartId, e.EndId }).ToHashSet();
        n += p.Points.RemoveAll(q => used.Contains(q.Id) && !still.Contains(q.Id));
        return n;
    }

    public static long EnsureDefaultMaterial(ProjectData p)
    {
        var soil = SoilMaterial.First(p.Materials);
        if (soil != null) return soil.Id;
        var m = new MaterialModel
        {
            Id = GeometryService.NextId(p.Materials.Select(x => x.Id)),
            Name = "soil_default",
            Type = "ElasticIsotropic",
            E = 30e6,
            Nu = 0.3,
            Rho = 1800
        };
        p.Materials.Add(m);
        return m.Id;
    }

    /// <summary>
    /// 交叉分割：所选线彼此及与其它线在交点处断开，原线被分段替换（不保留原连续实体）。
    /// ids 为空 = 全部线。返回被打断的线数。
    /// </summary>
    public int CrossSplit(ProjectData p, IEnumerable<long>? ids = null)
    {
        var cs = LineEditService.Curves(p);
        var sel = (ids?.ToList() is { Count: > 0 } l ? l : cs.Keys.ToList()).Where(cs.ContainsKey).Distinct().ToList();
        var all = cs.Keys.ToList();
        var cuts = sel.ToDictionary(i => i, _ => new List<double>());
        for (int i = 0; i < sel.Count; i++)
            foreach (var o in all)
            {
                var a = sel[i];
                if (o == a) continue;
                // 两条都在选中集时只算一次（i &lt; j）
                if (sel.Contains(o) && all.IndexOf(o) < all.IndexOf(a)) continue;
                foreach (var x in Geom.Intersect(cs[a], cs[o], 1e-9))
                {
                    cuts[a].Add(x.Ta);
                    if (sel.Contains(o)) cuts[o].Add(x.Tb);
                    else
                    {
                        // 非选中线也在交点断开，保证拓扑共点
                        if (!cuts.ContainsKey(o)) cuts[o] = new List<double>();
                        cuts[o].Add(x.Tb);
                    }
                }
            }
        int n = 0;
        foreach (var (id, ts) in cuts)
        {
            if (!cs.ContainsKey(id)) continue;
            var pieces = Geom.SplitAt(cs[id], ts);
            if (pieces.Count < 2) continue;
            _lines.Replace(p, id, pieces);
            n++;
        }
        return n;
    }

    /// <summary>
    /// 用线分割面：选中的线切开它所穿过的已有区域；材料/网格控制/水位随新面复制；
    /// 边上下的边界与荷载随打断传播；区域目标荷载复制到各新面。画线本身不会调用本方法。
    /// </summary>
    public FaceSplitReport SplitFacesByLines(ProjectData p, IEnumerable<long> selection, IEnumerable<long>? regionIds = null)
    {
        var sel = selection.Distinct().Where(id => p.Edges.Any(e => e.Id == id)).ToHashSet();
        if (sel.Count == 0) return new(0, 0, 0, new(), Loc.Get("Face.NoSel"));
        if (p.Regions.Count == 0) return new(0, 0, 0, new(), Loc.Get("Face.NoRegion"));
        HashSet<long>? regionFilter = regionIds?.Where(id => p.Regions.Any(r => r.Id == id)).ToHashSet();
        if (regionFilter is { Count: 0 }) regionFilter = null;

        // 1) 选中线与全部线交点打断，并扩展选中集为各新分段
        var cs = LineEditService.Curves(p);
        var cuts = cs.Keys.ToDictionary(k => k, _ => new List<double>());
        var selList = sel.ToList(); var all = cs.Keys.ToList();
        for (int i = 0; i < selList.Count; i++)
            foreach (var o in all)
            {
                var a = selList[i];
                if (o == a || (sel.Contains(o) && all.IndexOf(o) < all.IndexOf(a))) continue;
                foreach (var x in Geom.Intersect(cs[a], cs[o], 1e-9)) { cuts[a].Add(x.Ta); cuts[o].Add(x.Tb); }
            }
        int split = 0;
        foreach (var (id, ts) in cuts)
        {
            var pieces = Geom.SplitAt(cs[id], ts);
            if (pieces.Count < 2) continue;
            var ids = _lines.Replace(p, id, pieces);
            if (sel.Contains(id)) foreach (var n in ids) sel.Add(n);
            split++;
        }

        // 2) 图 = 全部区域环边 + 选中切割边
        cs = LineEditService.Curves(p);
        var loopEdges = LineEditService.LoopEdgeIds(p);
        var edgeIds = loopEdges.Concat(sel).Distinct().Where(cs.ContainsKey).ToList();
        var ge = p.Edges.Where(e => edgeIds.Contains(e.Id)).Select(e => new GraphEdge(e.Id, e.StartId, e.EndId, cs[e.Id])).ToList();
        var fr = FaceFinder.Find(ge);

        List<(RegionModel R, List<GeoLoop> Outer, List<GeoLoop> Holes)> Existing() =>
            p.Regions.Select(r => (R: r, Outer: p.Loops.Where(l => l.RegionId == r.Id && l.Role == "outer").ToList(),
                Holes: p.Loops.Where(l => l.RegionId == r.Id && l.Role == "hole").ToList())).ToList();
        List<V2> Poly(GeoLoop l) => GeometryService.TessellateLoop(p, l, 48).Select(v => new V2(v.X, v.Y)).ToList();
        bool InRegion(V2 q, (RegionModel R, List<GeoLoop> Outer, List<GeoLoop> Holes) x) =>
            x.Outer.Any(o => FaceFinder.PointInPolygon(q, Poly(o))) && !x.Holes.Any(h => FaceFinder.PointInPolygon(q, Poly(h)));
        HashSet<long> Abs(IEnumerable<long> s) => s.Select(Math.Abs).ToHashSet();

        var existing = Existing();
        // 按宿主区域归类新面（与宿主外环不完全相同的面视为分割结果）
        var byHost = new Dictionary<long, List<FoundFace>>();
        foreach (var f in fr.Faces)
        {
            var ip = FaceFinder.InteriorPoint(f.Outer, cs);
            var host = existing.FirstOrDefault(x => InRegion(ip, x));
            if (host.R == null) continue;
            if (regionFilter != null && !regionFilter.Contains(host.R.Id)) continue;
            var key = Abs(f.Outer.Select(d => d.Signed));
            if (host.Outer.Any(o => Abs(GeometryService.ParseEdges(o.EdgesJson)).SetEquals(key))) continue; // 与原外环相同
            if (!byHost.TryGetValue(host.R.Id, out var list)) byHost[host.R.Id] = list = new();
            list.Add(f);
        }

        int splitRegs = 0, newFaces = 0; var newIds = new List<long>();
        foreach (var (hostId, faces) in byHost.ToList())
        {
            if (faces.Count < 2) continue; // 至少切成两块才算分割
            var host = p.Regions.First(r => r.Id == hostId);
            var hostLoads = p.Loads.Where(l =>
            {
                var (k, id) = ProjectDbService.ParseTarget(l.Target);
                return k == "region" && id == hostId;
            }).ToList();
            var hostEmbed = p.EmbeddedLines.Where(e => e.RegionId == hostId).ToList();
            var stageHits = p.Stages.SelectMany(s => s.Items.Where(i => IsRegionTargetKind(i.Kind) && i.TargetId == hostId).Select(i => (s, i))).ToList();

            // 删除宿主
            p.Loops.RemoveAll(l => l.RegionId == hostId);
            p.Regions.Remove(host);
            p.EmbeddedLines.RemoveAll(e => e.RegionId == hostId);
            foreach (var (s, it) in stageHits) s.Items.Remove(it);

            int k = 0;
            var created = new List<RegionModel>();
            foreach (var f in faces.OrderByDescending(x => x.OuterArea))
            {
                var name = faces.Count == 1
                    ? host.Name
                    : NameUtil.UniqueName($"{host.Name}_{++k}", p.Regions.Select(q => q.Name));
                var r = _geo.AddLoopRegion(p, name, host.MaterialId, f.Outer.Select(d => d.Signed).ToList());
                r.MeshLc = host.MeshLc; r.MeshElement = host.MeshElement; r.MeshGroup = host.MeshGroup; r.Layer = host.Layer; r.FacePropId = host.FacePropId; r.MaterialId = host.MaterialId;
                r.WaterTableY = host.WaterTableY; r.WaterLineJson = host.WaterLineJson; r.Notes = host.Notes;
                foreach (var h in f.Holes) _geo.AddHole(p, r.Id, h.Select(d => d.Signed).ToList());
                created.Add(r); newIds.Add(r.Id); newFaces++;
            }
            // 区域目标荷载 → 每个新面一份
            foreach (var src in hostLoads)
                foreach (var r in created)
                {
                    var n = System.Text.Json.JsonSerializer.Deserialize<LoadModel>(System.Text.Json.JsonSerializer.Serialize(src))!;
                    n.Id = GeometryService.NextId(p.Loads.Select(x => x.Id));
                    n.Target = $"R{r.Id}";
                    n.RegionId = r.Id;
                    n.Name = NameUtil.UniqueName(created.Count == 1 ? src.Name : $"{src.Name}@{r.Name}", p.Loads.Select(x => x.Name));
                    p.Loads.Add(n);
                }
            p.Loads.RemoveAll(l => hostLoads.Contains(l));
            // 嵌入线：按中点落入的新面重挂
            foreach (var em in hostEmbed)
            {
                if (!cs.TryGetValue(em.EdgeId, out var c)) continue;
                var rid = created.FirstOrDefault(r =>
                {
                    var outer = p.Loops.First(l => l.RegionId == r.Id && l.Role == "outer");
                    return FaceFinder.PointInPolygon(c.Mid, Poly(outer));
                })?.Id;
                if (rid == null) continue;
                p.EmbeddedLines.Add(new GeoEmbeddedLine
                {
                    Id = GeometryService.NextId(p.EmbeddedLines.Select(x => x.Id)), EdgeId = em.EdgeId, RegionId = rid.Value, Kind = em.Kind, PropsJson = em.PropsJson
                });
            }
            // 阶段 region 项：扩展为各新面
            foreach (var (s, it) in stageHits)
                foreach (var r in created)
                    s.Items.Add(new StageItemModel { StageId = s.Id, Kind = it.Kind, TargetId = r.Id, TargetName = r.Name, Action = it.Action, Value = it.Value, Data = it.Data });
            splitRegs++;
        }

        var msg = splitRegs == 0
            ? Loc.Get("Face.NoCut")
            : Loc.Get("Face.SplitOk", splitRegs, newFaces) + (split > 0 ? Loc.Get("Face.SplitN", split) : "");
        return new(splitRegs, newFaces, split, newIds, msg);
    }

    /// <summary>施工阶段里以区域为对象的条目。</summary>
    internal static bool IsRegionTargetKind(string? kind) =>
        kind is "region" or "water" or "change_mat" or "mat";
}
