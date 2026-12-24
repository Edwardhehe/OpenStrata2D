using System.Globalization;
using System.Text.Json;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 几何内核（纯数据，无 UI）：点/边/环/区域拓扑的建立、复用（同坐标共点、同端点共边）、旧工程迁移、离散化。
/// </summary>
public sealed class GeometryService
{
    public const double Tol = 1e-9;

    // ------------------------------------------------------------------ 基本操作
    public GeoPoint GetOrAddPoint(ProjectData p, double x, double y)
    {
        var tol = Tol * Math.Max(1.0, Math.Max(Math.Abs(x), Math.Abs(y))) * 1e3;
        var hit = p.Points.FirstOrDefault(q => Math.Abs(q.X - x) <= tol && Math.Abs(q.Y - y) <= tol);
        if (hit != null) return hit;
        var pt = new GeoPoint { Id = NextId(p.Points.Select(q => q.Id)), X = x, Y = y };
        p.Points.Add(pt);
        return pt;
    }

    /// <summary>返回有向边 ID（同端点同类型的已有边被复用，方向相反时返回负号）。</summary>
    public long GetOrAddEdge(ProjectData p, long a, long b, string kind = "line", double? cx = null, double? cy = null)
    {
        foreach (var e in p.Edges)
        {
            if (e.Kind != kind) continue;
            if (kind == "arc" && (!Near(e.Cx, cx) || !Near(e.Cy, cy))) continue;
            if (e.StartId == a && e.EndId == b) return e.Id;
            if (e.StartId == b && e.EndId == a) return -e.Id;
        }
        var ne = new GeoEdge { Id = NextId(p.Edges.Select(q => q.Id)), Kind = kind, StartId = a, EndId = b, Cx = cx, Cy = cy };
        p.Edges.Add(ne);
        return ne.Id;
    }

    /// <summary>由顶点序列（可含圆弧段）建立闭合环的有向边序列。segs[i] 为 vert[i]→vert[i+1] 的圆心（null=直线）。</summary>
    public List<long> BuildLoop(ProjectData p, IList<(double X, double Y)> verts, IList<(double Cx, double Cy)?>? arcCenters = null)
    {
        var ids = verts.Select(v => GetOrAddPoint(p, v.X, v.Y).Id).ToList();
        var edges = new List<long>();
        for (int i = 0; i < ids.Count; i++)
        {
            var a = ids[i]; var b = ids[(i + 1) % ids.Count];
            if (a == b) continue;
            var c = arcCenters != null && i < arcCenters.Count ? arcCenters[i] : null;
            edges.Add(c is { } cc ? GetOrAddEdge(p, a, b, "arc", cc.Cx, cc.Cy) : GetOrAddEdge(p, a, b));
        }
        return edges;
    }

    /// <summary>生成不与 <paramref name="existing"/> 冲突的名称（忽略大小写）；无冲突时原样返回。</summary>
    public static string UniqueName(string desired, IEnumerable<string?> existing)
    {
        var baseName = string.IsNullOrWhiteSpace(desired) ? "item" : desired.Trim();
        var used = new HashSet<string>(
            existing.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()),
            StringComparer.OrdinalIgnoreCase);
        if (!used.Contains(baseName)) return baseName;
        for (int k = 2; ; k++)
        {
            var cand = $"{baseName}_{k}";
            if (!used.Contains(cand)) return cand;
        }
    }

    public RegionModel AddLoopRegion(ProjectData p, string name, long? materialId, List<long> outer)
    {
        var uniq = UniqueName(name, p.Regions.Select(q => q.Name));
        var r = new RegionModel { Id = NextId(p.Regions.Select(q => q.Id)), Name = uniq, MaterialId = materialId, GeomType = "loops" };
        p.Regions.Add(r);
        SetLoop(p, r.Id, "outer", 0, outer);
        return r;
    }

    public void AddHole(ProjectData p, long regionId, List<long> loop)
    {
        var seq = p.Loops.Where(l => l.RegionId == regionId).Select(l => l.Seq).DefaultIfEmpty(0).Max() + 1;
        SetLoop(p, regionId, "hole", seq, loop);
    }

    /// <summary>圆孔：4 段 90° 圆弧。</summary>
    public List<long> CircleLoop(ProjectData p, double cx, double cy, double r)
    {
        var verts = new List<(double, double)> { (cx + r, cy), (cx, cy + r), (cx - r, cy), (cx, cy - r) };
        var centers = Enumerable.Repeat<(double, double)?>((cx, cy), 4).ToList();
        return BuildLoop(p, verts, centers);
    }

    private static void SetLoop(ProjectData p, long regionId, string role, int seq, List<long> edges)
    {
        p.Loops.RemoveAll(l => l.RegionId == regionId && l.Role == role && l.Seq == seq);
        p.Loops.Add(new GeoLoop
        {
            Id = NextId(p.Loops.Select(l => l.Id)), RegionId = regionId, Role = role, Seq = seq,
            EdgesJson = JsonSerializer.Serialize(edges)
        });
    }

    // ------------------------------------------------------------------ 迁移 / 同步
    /// <summary>
    /// 旧工程迁移 + 参数同步：rectangle/polygon 区域按其参数生成（或在参数变化时重建）外环；
    /// 删除失效区域的环，回收无引用的点和边。返回是否有改动。
    /// </summary>
    public bool EnsureTopology(ProjectData p)
    {
        bool changed = false;
        var regionIds = p.Regions.Select(r => r.Id).ToHashSet();
        changed |= p.Loops.RemoveAll(l => !regionIds.Contains(l.RegionId)) > 0;

        foreach (var r in p.Regions)
        {
            if (r.GeomType is not ("rectangle" or "polygon")) continue;
            var outline = SceneBuilder.Outline(r);
            if (outline.Count >= 2 && Dist(outline[0], outline[^1]) < 1e-12) outline.RemoveAt(outline.Count - 1);
            if (outline.Count < 3) continue;
            var outer = p.Loops.FirstOrDefault(l => l.RegionId == r.Id && l.Role == "outer");
            if (outer != null && SameVertices(LoopVertices(p, outer), outline)) continue;
            SetLoop(p, r.Id, "outer", 0, BuildLoop(p, outline));
            changed = true;
        }
        changed |= CollectGarbage(p);
        return changed;
    }

    public bool CollectGarbage(ProjectData p)
    {
        var usedEdges = p.Loops.SelectMany(l => ParseEdges(l.EdgesJson)).Select(Math.Abs)
            .Concat(p.EmbeddedLines.Select(e => e.EdgeId))
            .Concat(p.StructMembers.SelectMany(m => ParseEdges(m.EdgesJson).Concat(ParseEdges(m.BondEdgesJson))).Select(Math.Abs)).ToHashSet();
        // 独立线（绘制/DXF/编辑产生）不回收；仅回收区域参数自动生成且已无引用的边
        int n = p.Edges.RemoveAll(e => !usedEdges.Contains(e.Id) && (e.Source is null or "region"));
        var usedPts = p.Edges.SelectMany(e => new[] { e.StartId, e.EndId }).ToHashSet();
        n += p.Points.RemoveAll(q => !usedPts.Contains(q.Id));
        return n > 0;
    }

    // ------------------------------------------------------------------ 查询 / 离散
    public static List<long> ParseEdges(string json)
    {
        try { return JsonSerializer.Deserialize<List<long>>(json) ?? new(); } catch { return new(); }
    }

    /// <summary>环的顶点（各有向边起点）。</summary>
    public static List<(double X, double Y)> LoopVertices(ProjectData p, GeoLoop loop)
    {
        var pts = p.Points.ToDictionary(q => q.Id);
        var edges = p.Edges.ToDictionary(e => e.Id);
        var list = new List<(double, double)>();
        foreach (var se in ParseEdges(loop.EdgesJson))
        {
            if (!edges.TryGetValue(Math.Abs(se), out var e)) continue;
            var sid = se > 0 ? e.StartId : e.EndId;
            if (pts.TryGetValue(sid, out var q)) list.Add((q.X, q.Y));
        }
        return list;
    }

    /// <summary>环离散为折线（圆弧按 nArc 段）。</summary>
    public static List<(double X, double Y)> TessellateLoop(ProjectData p, GeoLoop loop, int nArc = 24)
    {
        var edges = p.Edges.ToDictionary(e => e.Id);
        var res = new List<(double, double)>();
        foreach (var se in ParseEdges(loop.EdgesJson))
        {
            if (!edges.TryGetValue(Math.Abs(se), out var e)) continue;
            var pts = TessellateEdge(p, e, nArc);
            if (se < 0) pts.Reverse();
            res.AddRange(pts.Take(pts.Count - 1));
        }
        return res;
    }

    public static List<(double X, double Y)> TessellateEdge(ProjectData p, GeoEdge e, int nArc = 24)
    {
        var a = p.Points.FirstOrDefault(q => q.Id == e.StartId);
        var b = p.Points.FirstOrDefault(q => q.Id == e.EndId);
        if (a == null || b == null) return new();
        if (e.Kind != "arc" || e.Cx is not double cx || e.Cy is not double cy)
            return new() { (a.X, a.Y), (b.X, b.Y) };
        double r = Math.Sqrt((a.X - cx) * (a.X - cx) + (a.Y - cy) * (a.Y - cy));
        double t0 = Math.Atan2(a.Y - cy, a.X - cx), t1 = Math.Atan2(b.Y - cy, b.X - cx);
        double d = t1 - t0;
        while (d > Math.PI) d -= 2 * Math.PI;
        while (d < -Math.PI) d += 2 * Math.PI;
        var list = new List<(double, double)>();
        for (int k = 0; k <= nArc; k++)
        {
            var t = t0 + d * k / nArc;
            list.Add((cx + r * Math.Cos(t), cy + r * Math.Sin(t)));
        }
        list[^1] = (b.X, b.Y);
        return list;
    }

    /// <summary>区域净面积（外环 - 孔，圆弧按精确弓形面积）。</summary>
    public static double RegionArea(ProjectData p, long regionId)
    {
        double a = 0;
        foreach (var l in p.Loops.Where(l => l.RegionId == regionId))
        {
            var s = Math.Abs(ShoelaceSigned(TessellateLoop(p, l, 2000)));
            a += l.Role == "outer" ? s : -s;
        }
        return a;
    }

    public static double ShoelaceSigned(IList<(double X, double Y)> pts)
    {
        double s = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            var (x1, y1) = pts[i]; var (x2, y2) = pts[(i + 1) % pts.Count];
            s += x1 * y2 - x2 * y1;
        }
        return s / 2;
    }

    /// <summary>草绘环语法："x,y; x,y; a cx,cy; x,y; ..."。"a cx,cy" 表示前一点到后一点为圆弧（圆心 cx,cy）。</summary>
    public static (List<(double X, double Y)> Verts, List<(double Cx, double Cy)?> Arcs) ParseSketch(string text)
    {
        var verts = new List<(double, double)>();
        var arcs = new List<(double, double)?>();
        (double, double)? pending = null;
        foreach (var raw in text.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var tok = raw.Trim();
            if (tok.Length == 0) continue;
            bool isArc = tok.StartsWith("a", StringComparison.OrdinalIgnoreCase);
            var nums = (isArc ? tok[1..] : tok).Split(',').Select(v => double.Parse(v.Trim(), CultureInfo.InvariantCulture)).ToArray();
            if (nums.Length != 2) throw new FormatException(Loc.Get("Geom.Err.ParseTok", tok));
            if (isArc) { if (verts.Count == 0) throw new FormatException(Loc.Get("Geom.Err.ArcNeedsStart")); pending = (nums[0], nums[1]); continue; }
            if (verts.Count > 0) arcs.Add(pending);
            pending = null;
            verts.Add((nums[0], nums[1]));
        }
        arcs.Add(pending); // 闭合段
        if (verts.Count < 2 || (verts.Count < 3 && arcs.All(a => a == null)))
            throw new FormatException(Loc.Get("Geom.Err.LoopMin"));
        return (verts, arcs);
    }

    public static long NextId(IEnumerable<long> ids) => ids.DefaultIfEmpty(0).Max() + 1;
    private static bool Near(double? a, double? b) => a is double x && b is double y ? Math.Abs(x - y) < 1e-9 * Math.Max(1, Math.Abs(x)) : a == b;
    private static double Dist((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    private static bool SameVertices(List<(double X, double Y)> a, List<(double X, double Y)> b) =>
        a.Count == b.Count && a.Zip(b).All(t => Dist(t.First, t.Second) < 1e-9);
}
