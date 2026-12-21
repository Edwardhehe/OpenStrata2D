using Geo2D.App.Geometry;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 网格控制（GTS 第④步，纯数据、无 UI）：面网格尺寸 / 单元类型 / 网格组、线上播种（段数或尺寸 + 偏置）、嵌入线。
/// 全部挂在几何（区域 / geo_edge）上：重剖不丢；打断线时播种随分段走（LineEditService.Replace）。
/// </summary>
public static class MeshControlService
{
    public static readonly string[] ElementTypes = { "quad", "tri", "mix" };

    /// <summary>
    /// Element type -&gt; Gmsh intent: quad=Algo8+Recombine; tri=Algo6; mix=Algo8 no forced Recombine
    /// (script gap until geo2d_model supports mix; non-tri currently treated as quad).
    /// </summary>
    public static string DescribeGmshMapping(string? element) =>
        (element ?? "").Trim().ToLowerInvariant() switch
        {
            "tri" => "Mesh.Algorithm=6 (triangles)",
            "quad" => "Mesh.Algorithm=8 + setRecombine (quads)",
            "mix" => "Mesh.Algorithm=8 without RecombineAll (mixed; script gap: treated as quad until geo2d_model supports mix)",
            "" => "use global mesh.element_type",
            _ => "unknown"
        };

    /// <summary>Normalize face element type; empty = follow global.</summary>
    public static string? NormalizeElementType(string? element)
    {
        if (string.IsNullOrWhiteSpace(element)) return null;
        var el = element.Trim().ToLowerInvariant();
        if (!ElementTypes.Contains(el)) throw new ArgumentException($"element type must be quad / tri / mix: {element}");
        return el;
    }


    /// <summary>设置面网格属性；参数为 null 表示不改，空字符串/≤0 表示清除（回到全局）。返回修改的面数。</summary>
    public static int SetFace(ProjectData p, IEnumerable<long> regionIds, double? lc, string? element, string? group)
    {
        int n = 0;
        foreach (var r in p.Regions.Where(r => regionIds.Contains(r.Id)))
        {
            if (lc != null) r.MeshLc = lc > 0 ? lc : null;
            if (element != null)
            {
                var el = element.Trim().ToLowerInvariant();
                if (el.Length > 0 && !ElementTypes.Contains(el)) throw new ArgumentException($"element type must be quad / tri / mix: {element}");
                r.MeshElement = el.Length == 0 ? null : el;
            }
            if (group != null) r.MeshGroup = string.IsNullOrWhiteSpace(group) ? null : group.Trim();
            n++;
        }
        return n;
    }    /// <summary>线上播种：count &gt; 0 按段数；否则 size &gt; 0 按尺寸；两者都空 = 清除。bias = 相邻段公比（1 = 均匀）。
    /// onlyIfNoSeed：为 true 时跳过已有播种/尺寸控制的边（生成网格(线)的全局播种仅作辅助，不盖掉尺寸控制）。</summary>
    public static int SetSeed(ProjectData p, IEnumerable<long> edgeIds, int? count, double? size, double? bias, bool onlyIfNoSeed = false)
    {
        if (bias is double b && b <= 0) throw new ArgumentException(Loc.Get("Mesh.Err.Bias"));
        int n = 0;
        foreach (var e in p.Edges.Where(e => edgeIds.Contains(e.Id)))
        {
            if (onlyIfNoSeed && e.HasSeed) continue;
            e.SeedCount = count is > 0 ? count : null;
            e.SeedSize = e.SeedCount == null && size is > 0 ? size : null;
            e.SeedBias = e.HasSeed && bias is double bb && Math.Abs(bb - 1) > 1e-12 ? bb : null;
            n++;
        }
        return n;
    }

    /// <summary>预期分段数（与生成脚本一致：count 优先；否则 ceil(L/size)）。</summary>
    public static int? ExpectedSegments(GeoEdge e, double length) =>
        e.SeedCount is int c and > 0 ? c : e.SeedSize is double s and > 0 ? Math.Max(1, (int)Math.Ceiling(length / s - 1e-9)) : null;

    /// <summary>
    /// 嵌入线：将选中线中「中点位于某面内」的登记为该面嵌入线（kind=embed）。
    /// 跨面长线可先按环边界交点打断再按段归属。返回 (嵌入数, 跳过说明)。
    /// </summary>
    public static (int Added, List<string> Skipped) Embed(ProjectData p, IEnumerable<long> edgeIds, LineEditService? lines = null)
    {
        edgeIds = ExpandForEmbed(p, edgeIds, lines);
        var skipped = new List<string>(); int n = 0;
        var loopEdges = LoopEdgeIds(p);
        var cs = LineEditService.Curves(p);
        foreach (var id in edgeIds.Distinct())
        {
            if (!cs.TryGetValue(id, out var c)) continue;
            if (loopEdges.Contains(id)) { skipped.Add(Loc.Get("Mesh.Skip.Boundary", id)); continue; }
            if (p.EmbeddedLines.Any(x => x.EdgeId == id)) { skipped.Add(Loc.Get("Mesh.Skip.Embedded", id)); continue; }
            var rid = RegionAt(p, c.Mid);
            if (rid == null) { skipped.Add(Loc.Get("Mesh.Skip.NoFace", id)); continue; }
            p.EmbeddedLines.Add(new GeoEmbeddedLine { Id = GeometryService.NextId(p.EmbeddedLines.Select(x => x.Id)), EdgeId = id, RegionId = rid, Kind = "embed" });
            n++;
        }
        return (n, skipped);
    }

    /// <summary>
    /// 将直线嵌入指定已生成面：中点须在该面内（外环内、非孔），且非面边界。
    /// 用于「先点面、再点面内直线」交互；可选打断跨环长线。
    /// </summary>
    public static (int Added, List<string> Skipped) EmbedInFace(ProjectData p, long regionId, IEnumerable<long> edgeIds, LineEditService? lines = null)
    {
        if (p.Regions.All(r => r.Id != regionId))
            return (0, new List<string> { Loc.Get("Mesh.Skip.RegionMissing", regionId) });
        edgeIds = ExpandForEmbed(p, edgeIds, lines);
        var skipped = new List<string>(); int n = 0;
        var loopEdges = LoopEdgeIds(p);
        var cs = LineEditService.Curves(p);
        foreach (var id in edgeIds.Distinct())
        {
            if (!cs.TryGetValue(id, out var c)) continue;
            if (loopEdges.Contains(id)) { skipped.Add(Loc.Get("Mesh.Skip.Boundary", id)); continue; }
            if (p.EmbeddedLines.Any(x => x.EdgeId == id)) { skipped.Add(Loc.Get("Mesh.Skip.Embedded", id)); continue; }
            if (!PointInRegion(p, regionId, c.Mid)) { skipped.Add(Loc.Get("Mesh.Skip.NotInRegion", id, regionId)); continue; }
            p.EmbeddedLines.Add(new GeoEmbeddedLine { Id = GeometryService.NextId(p.EmbeddedLines.Select(x => x.Id)), EdgeId = id, RegionId = regionId, Kind = "embed" });
            n++;
        }
        return (n, skipped);
    }

    public static int Unembed(ProjectData p, IEnumerable<long> edgeIds)
    {
        var s = edgeIds.ToHashSet();
        return p.EmbeddedLines.RemoveAll(x => s.Contains(x.EdgeId));
    }

    /// <summary>跨环长线按与所有环边界交点打断（可选），并同步打断环边以保证共点。</summary>
    static IEnumerable<long> ExpandForEmbed(ProjectData p, IEnumerable<long> edgeIds, LineEditService? lines)
    {
        if (lines == null) return edgeIds;
        var ids0 = edgeIds.Distinct().ToList();
        var loopIds = LoopEdgeIds(p);
        var expanded = new List<long>();
        foreach (var id in ids0)
        {
            var cs0 = LineEditService.Curves(p);
            if (!cs0.TryGetValue(id, out var c0) || loopIds.Contains(id)) { expanded.Add(id); continue; }
            var ts = new List<double>();
            foreach (var lid in loopIds)
                if (cs0.TryGetValue(lid, out var lc0))
                    foreach (var x in Geom.Intersect(c0, lc0)) ts.Add(x.Ta);
            var pieces = Geom.SplitAt(c0, ts);
            foreach (var lid in loopIds.ToList())
            {
                var csn = LineEditService.Curves(p);
                if (!csn.TryGetValue(lid, out var lc1)) continue;
                var tb = Geom.Intersect(lc1, c0).Select(x => x.Ta).ToList();
                var lp = Geom.SplitAt(lc1, tb);
                if (lp.Count > 1) lines.Replace(p, lid, lp);
            }
            expanded.AddRange(pieces.Count > 1 ? lines.Replace(p, id, pieces) : new List<long> { id });
        }
        return expanded;
    }

    static HashSet<long> LoopEdgeIds(ProjectData p) =>
        p.Loops.SelectMany(l => GeometryService.ParseEdges(l.EdgesJson)).Select(Math.Abs).ToHashSet();

    /// <summary>点是否在指定面内（外环内、非孔洞）。</summary>
    public static bool PointInRegion(ProjectData p, long regionId, V2 q)
    {
        var loops = p.Loops.Where(l => l.RegionId == regionId).ToList();
        var outer = loops.FirstOrDefault(l => l.Role == "outer");
        if (outer == null) return false;
        List<V2> Poly(GeoLoop l) => GeometryService.TessellateLoop(p, l, 32).Select(v => new V2(v.X, v.Y)).ToList();
        if (!FaceFinder.PointInPolygon(q, Poly(outer))) return false;
        if (loops.Where(l => l.Role == "hole").Any(h => FaceFinder.PointInPolygon(q, Poly(h)))) return false;
        return true;
    }

    /// <summary>点所在面（外环内、非孔；重叠时取面积最小者）。</summary>
    public static long? RegionAt(ProjectData p, V2 q)
    {
        long? best = null; double ba = double.MaxValue;
        foreach (var r in p.Regions)
        {
            if (!PointInRegion(p, r.Id, q)) continue;
            var outer = p.Loops.First(l => l.RegionId == r.Id && l.Role == "outer");
            var a = Math.Abs(GeometryService.ShoelaceSigned(GeometryService.TessellateLoop(p, outer, 8)));
            if (a < ba) { ba = a; best = r.Id; }
        }
        return best;
    }

    /// <summary>网格组：组名（排序）→ 区域 ID 列表。组序号 = 列表位置 + 1（geo_mesh_map dim=3）。</summary>
    public static List<(string Name, List<long> Regions)> Groups(ProjectData p) =>
        p.Regions.Where(r => !string.IsNullOrWhiteSpace(r.MeshGroup)).GroupBy(r => r.MeshGroup!)
            .OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => (g.Key, g.Select(r => r.Id).ToList())).ToList();

    /// <summary>
    /// 模型树 / 阶段窗共用的网格组名目录：面 MeshGroup ∪ 结构构件 Group（排除 "-"），顺序与树一致。
    /// 支护等仅挂在 StructMember.Group 上的组也必须出现，否则阶段激活列表会漏项。
    /// </summary>
    public static List<string> CatalogNames(ProjectData p)
    {
        var names = Groups(p).Select(g => g.Name).ToList();
        foreach (var (n, _) in StructService.Groups(p))
            if (n != "-" && names.All(x => x != n))
                names.Add(n);
        return names;
    }

    /// <summary>
    /// 下一个默认网格组名。按当前界面语言从「网格组-1」或 “Mesh group-1” 起，跳过目录中已有的同名组。
    /// </summary>
    public static string NextDefaultGroupName(ProjectData p)
    {
        var used = new HashSet<string>(CatalogNames(p), StringComparer.Ordinal);
        for (var n = 1; n < 10000; n++)
        {
            var name = Loc.Get("Mesh.Group.Auto", n);
            if (!used.Contains(name)) return name;
        }
        return Loc.Get("Mesh.Group.Auto", used.Count + 1);
    }

    /// <summary>把所选面加入网格组（空名 = 从组移除）。返回修改的面数。</summary>
    public static int AssignGroup(ProjectData p, IEnumerable<long> regionIds, string? group) =>
        SetFace(p, regionIds, null, null, group ?? "");

    /// <summary>把所选面从各自网格组移除。</summary>
    public static int RemoveFromGroup(ProjectData p, IEnumerable<long> regionIds) => AssignGroup(p, regionIds, "");

    /// <summary>解散整个网格组：面退出 MeshGroup，结构构件 Group 清空（不删构件/网格）。返回修改项数。</summary>
    public static int DissolveGroup(ProjectData p, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return 0;
        var n = name.Trim();
        var ids = p.Regions.Where(r => (r.MeshGroup ?? "") == n).Select(r => r.Id).ToList();
        int count = ids.Count == 0 ? 0 : AssignGroup(p, ids, "");
        foreach (var m in p.StructMembers.Where(m => (m.Group ?? "") == n))
        {
            m.Group = null;
            count++;
        }
        return count;
    }

    /// <summary>
    /// 引用该网格组名的施工阶段（Kind 为 group / water / change_mat / mat 且 TargetName 匹配）。
    /// 用于删除前拦截，避免静默无效或留下悬空激活项。
    /// </summary>
    public static List<string> StagesReferencingGroup(ProjectData p, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return new List<string>();
        var n = name.Trim();
        return p.Stages
            .Where(st => st.Items.Any(it =>
                it.TargetName == n && it.Kind is "group" or "water" or "change_mat" or "mat"))
            .Select(st => string.IsNullOrWhiteSpace(st.Name) ? ("#" + st.Id) : st.Name)
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// 删除网格组（产品语义：删组并去掉组内网格归属，不是仅解散组名）。
    /// 清面 MeshGroup、删除组内 StructMember、清除对应 dim=2 MeshMap 并重建 dim=3、移除组色。
    /// 不删几何面/线。FE 三表（mesh_elements/nodes）由调用方按 RegionIds 清理。
    /// </summary>
    public static (int RegionsCleared, int MembersDeleted, List<long> RegionIds) DeleteGroup(ProjectData p, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return (0, 0, new List<long>());
        var n = name.Trim();
        var regionIds = p.Regions.Where(r => (r.MeshGroup ?? "") == n).Select(r => r.Id).ToList();
        foreach (var r in p.Regions.Where(r => regionIds.Contains(r.Id)))
            r.MeshGroup = null;
        var memberIds = p.StructMembers.Where(m => (m.Group ?? "") == n).Select(m => m.Id).ToList();
        var membersDeleted = memberIds.Count == 0 ? 0 : StructService.Delete(p, memberIds);
        if (regionIds.Count > 0)
            p.MeshMap.RemoveAll(m => m.Dim == 2 && regionIds.Contains(m.GeoId));
        BuildGroupMap(p);
        ColorAssign.RemoveMeshGroupColor(p, n);
        return (regionIds.Count, membersDeleted, regionIds);
    }


    /// <summary>重命名网格组：更新 Region.MeshGroup、StructMember.Group、施工阶段 group/water/change_mat 的 TargetName；冲突返回 Error。</summary>
    public static (bool Ok, string? Error, int Count) RenameGroup(ProjectData p, string? oldName, string? newName)
    {
        if (string.IsNullOrWhiteSpace(oldName))
            return (false, "Tree.Rename.Empty", 0);
        if (string.IsNullOrWhiteSpace(newName))
            return (false, "Tree.Rename.Empty", 0);
        var oldN = oldName.Trim();
        var newN = newName.Trim();
        if (newN == oldN) return (true, null, 0);
        var existing = new HashSet<string>(Groups(p).Select(g => g.Name), StringComparer.Ordinal);
        foreach (var (gn, _) in StructService.Groups(p))
            if (gn != "-") existing.Add(gn);
        if (existing.Contains(newN))
            return (false, "Tree.Rename.Conflict", 0);
        int count = 0;
        foreach (var r in p.Regions)
        {
            if ((r.MeshGroup ?? "") != oldN) continue;
            r.MeshGroup = newN;
            count++;
        }
        foreach (var m in p.StructMembers)
        {
            if ((m.Group ?? "") != oldN) continue;
            m.Group = newN;
            count++;
        }
        foreach (var st in p.Stages)
        {
            foreach (var it in st.Items)
            {
                if (it.TargetName != oldN) continue;
                if (it.Kind is not ("group" or "water" or "change_mat" or "mat")) continue;
                it.TargetName = newN;
            }
        }
        ColorAssign.RenameMeshGroupColor(p, oldN, newN);
        return (true, null, count);
    }

    /// <summary>由区域节点映射（dim=2）生成网格组映射（dim=3）。</summary>
    /// <summary>
    /// 线性梯度(长度)→段数+公比：使首段≈startSize、末段≈endSize（几何 Progression，近似线性端点尺寸）。
    /// 均匀时退化为 SeedSize=startSize。返回 (count, size, bias)。
    /// </summary>
    public static (int? Count, double? Size, double? Bias) MapGradLength(double length, double startSize, double endSize)
    {
        if (length <= 0 || startSize <= 0 || endSize <= 0)
            throw new ArgumentException(Loc.Get("Mesh.Err.Sizes"));
        if (Math.Abs(startSize - endSize) <= 1e-12 * Math.Max(startSize, endSize))
            return (null, startSize, null);
        var n = Math.Max(2, (int)Math.Round(2.0 * length / (startSize + endSize)));
        var ratio = Math.Pow(endSize / startSize, 1.0 / (n - 1));
        return (n, null, ratio);
    }

    /// <summary>按边长对多条边施加线性梯度(长度)播种。</summary>
    public static int SetSeedGradLength(ProjectData p, IEnumerable<long> edgeIds, double startSize, double endSize, Func<long, double> edgeLength)
    {
        int n = 0;
        foreach (var id in edgeIds.Distinct())
        {
            var e = p.Edges.FirstOrDefault(x => x.Id == id);
            if (e == null) continue;
            var (c, s, b) = MapGradLength(edgeLength(id), startSize, endSize);
            SetSeed(p, new[] { id }, c, s, b ?? 1);
            n++;
        }
        return n;
    }

    /// <summary>
    /// GTS 分批剖分目标面：有选中时 = 选中 ∪ 已有 dim=2 网格映射的面（保留已剖分面，整批重剖以保证共享边共节点）；
    /// 无选中时返回 null，表示「全部一次剖分」便利入口。
    /// </summary>
    public static List<long>? ResolveMeshRegionIds(ProjectData p, IEnumerable<long>? selected)
    {
        var sel = (selected ?? Array.Empty<long>())
            .Distinct()
            .Where(id => p.Regions.Any(r => r.Id == id))
            .ToList();
        if (sel.Count == 0) return null;
        var prev = p.MeshMap.Where(m => m.Dim == 2).Select(m => m.GeoId);
        return sel.Concat(prev).Distinct().OrderBy(id => id).ToList();
    }

    public static void BuildGroupMap(ProjectData p) => BuildGroupMap(p, p.MeshMap);

    /// <summary>在指定的映射集合中构建网格组，以便剖分导入先构建再提交。</summary>
    internal static void BuildGroupMap(ProjectData p, List<GeoMeshMap> map)
    {
        map.RemoveAll(m => m.Dim == 3);
        var gs = Groups(p);
        for (int i = 0; i < gs.Count; i++)
        {
            var nodes = new SortedSet<int>();
            foreach (var rid in gs[i].Regions)
                if (map.FirstOrDefault(m => m.Dim == 2 && m.GeoId == rid) is { } m)
                    foreach (var v in System.Text.Json.JsonSerializer.Deserialize<List<int>>(m.NodeIdsJson) ?? new()) nodes.Add(v);
            map.Add(new GeoMeshMap { Dim = 3, GeoId = i + 1, NodeCount = nodes.Count, NodeIdsJson = System.Text.Json.JsonSerializer.Serialize(nodes) });
        }
    }
}
