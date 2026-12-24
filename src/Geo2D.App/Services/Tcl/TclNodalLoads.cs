using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 边压 / 静水压 / 点力 / 集中力矩 → 等效节点力，对齐胖脚本 case_nodal_loads：
/// groups["esegs"]、单元外法向、2 点 Gauss 一致节点力、THICKNESS；
/// point_moment → 梁 ndf=3 节点 Mz（Magnitude，对齐 ScriptGenerator mz）；
/// surcharge → 边压别名；prestress → SyncPrestressToTemplates 写入构件（此处仅放行）。
/// </summary>
public static class TclNodalLoads
{
    /// <summary>默认 γw = ρw·g = 1000×9.81（与 SeepageCsharpSolve.GammaW / 胖脚本一致）。</summary>
    public const double DefaultGammaW = 9810.0;

    private static readonly Regex TargetTok =
        new(@"^\s*([A-Za-z*]+)\s*(\d*)\s*$", RegexOptions.Compiled);

    /// <summary>本步 C# Tcl 已支持的荷载类型（含原有自重/体力）。</summary>
    public static bool IsSupportedType(string? type)
    {
        var t = (type ?? "").Trim();
        if (t.Length == 0) return true;
        return t.Equals("gravity", StringComparison.OrdinalIgnoreCase)
               || t.Equals("body", StringComparison.OrdinalIgnoreCase)
               || t.Equals("edge_pressure", StringComparison.OrdinalIgnoreCase)
               || t.Equals("surcharge", StringComparison.OrdinalIgnoreCase) // 产品/示例别名 → 边压
               || t.Equals("hydrostatic", StringComparison.OrdinalIgnoreCase)
               || t.Equals("point_force", StringComparison.OrdinalIgnoreCase)
               || t.Equals("point_moment", StringComparison.OrdinalIgnoreCase)
               || t.Equals("prestress", StringComparison.OrdinalIgnoreCase); // SyncPrestressToTemplates → 构件
    }

    public static bool AreLoadsSupported(IEnumerable<LoadModel>? loads)
    {
        if (loads is null) return true;
        foreach (var ld in loads)
        {
            if (!IsSupportedType(ld.Type)) return false;
        }
        return true;
    }

    /// <summary>未知荷载类型显式抛错（禁止默默回落胖脚本）。</summary>
    public static void RequireLoadsSupported(IEnumerable<LoadModel>? loads)
    {
        if (loads is null) return;
        foreach (var ld in loads)
        {
            if (!IsSupportedType(ld.Type))
                throw new InvalidOperationException(
                    $"荷载类型不受 C# Tcl 支持：id={ld.Id} name={ld.Name} type={ld.Type}。"
                    + "请扩展 TclNodalLoads 发射，或改用已支持类型（gravity/body/edge_pressure/surcharge/hydrostatic/point_force/point_moment/prestress）。");
        }
    }

    /// <summary>静力和施工共用工程库的多目标语法，返回 null 代表全域，非法目标不得扩大到全域。</summary>
    internal static HashSet<long>? TargetRegions(LoadModel load)
    {
        var targets = ProjectDbService.ParseTargets(load.Target);
        if (targets.Count == 0 && string.IsNullOrWhiteSpace(load.Target)) return null;
        if (targets.Count == 0 || targets.Any(t => t.Kind is not ("all" or "region")))
            throw new InvalidOperationException(Loc.Get("Load.Err.Target", load.Name, load.Type, load.Target));
        if (targets.Any(t => t.Kind == "all")) return null;
        return targets.Select(t => t.Id!.Value).ToHashSet();
    }

    /// <summary>自重 / 体力 → 等效节点力。默认按目标区域过滤，施工阶段另走单元体力。</summary>
    public static void ApplyGravity(
        IDictionary<int, double> loadsFx,
        IDictionary<int, double> loadsFy,
        IEnumerable<LoadModel>? loads,
        IReadOnlyList<(int Tag, IReadOnlyList<int> Conn, long RegionId)> cells,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        IReadOnlyDictionary<long, long> regionMaterialId,
        Func<long, double> materialRho,
        double thickness,
        double g,
        IReadOnlyCollection<int>? activeElementTags = null,
        bool honorLoadTargetRegions = true)
    {
        ArgumentNullException.ThrowIfNull(loadsFx);
        ArgumentNullException.ThrowIfNull(loadsFy);
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(regionMaterialId);
        ArgumentNullException.ThrowIfNull(materialRho);

        var ownerCells = activeElementTags is null
            ? cells
            : cells.Where(c => activeElementTags.Contains(c.Tag)).ToList();

        foreach (var ld in loads ?? Array.Empty<LoadModel>())
        {
            if (!string.Equals(ld.Type, "gravity", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(ld.Type, "body", StringComparison.OrdinalIgnoreCase))
                continue;

            var regionFilter = honorLoadTargetRegions ? TargetRegions(ld) : null;

            foreach (var (_, conn, rid) in ownerCells)
            {
                if (regionFilter != null && !regionFilter.Contains(rid)) continue;
                if (!regionMaterialId.TryGetValue(rid, out var mid)) continue;
                var rho = materialRho(mid);
                var pts = conn.Select(c => points[c]).ToList();
                double bx, by;
                if (string.Equals(ld.Type, "gravity", StringComparison.OrdinalIgnoreCase))
                {
                    bx = rho * (ld.Gx ?? 0.0);
                    by = rho * (ld.Gy ?? -g);
                }
                else
                {
                    var w = rho * g;
                    bx = (ld.Kh ?? 0) * w;
                    by = -(ld.Kv ?? 0) * w;
                }
                if (conn.Count == 4)
                {
                    var p0 = pts[0]; var p1 = pts[1]; var p2 = pts[2]; var p3 = pts[3];
                    var signedArea = 0.5 * (
                        (p0.X * p1.Y - p1.X * p0.Y) + (p1.X * p2.Y - p2.X * p1.Y)
                        + (p2.X * p3.Y - p3.X * p2.Y) + (p3.X * p0.Y - p0.X * p3.Y));
                    var sgn = signedArea >= 0 ? 1.0 : -1.0;
                    var absArea = Math.Abs(signedArea);
                    // 一致双线性四边形节点权：与 TclStageBody.AddBodyDelta 完全一致
                    static double Cross((double X, double Y) o, (double X, double Y) a, (double X, double Y) b)
                        => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
                    var w0 = (2.0 * absArea + sgn * Cross(p0, p1, p3)) / 12.0 * thickness;
                    var w1 = (2.0 * absArea + sgn * Cross(p1, p2, p0)) / 12.0 * thickness;
                    var w2 = (2.0 * absArea + sgn * Cross(p2, p3, p1)) / 12.0 * thickness;
                    var w3 = (2.0 * absArea + sgn * Cross(p3, p0, p2)) / 12.0 * thickness;
                    var ws = new[] { w0, w1, w2, w3 };
                    for (var i = 0; i < 4; i++)
                    {
                        var c = conn[i];
                        loadsFx.TryGetValue(c, out var curFx);
                        loadsFy.TryGetValue(c, out var curFy);
                        loadsFx[c] = curFx + bx * ws[i];
                        loadsFy[c] = curFy + by * ws[i];
                    }
                }
                else
                {
                    var vol = PolyArea(pts) * thickness;
                    var invN = 1.0 / conn.Count;
                    foreach (var c in conn)
                    {
                        loadsFx.TryGetValue(c, out var curFx);
                        loadsFy.TryGetValue(c, out var curFy);
                        loadsFx[c] = curFx + bx * vol * invN;
                        loadsFy[c] = curFy + by * vol * invN;
                    }
                }
            }
        }
    }

    /// <summary>多边形面积绝对值（重力体力用）。</summary>
    internal static double PolyArea(IReadOnlyList<(double X, double Y)> pts)
    {
        if (pts.Count < 3) return 0;
        double a = 0;
        for (var i = 0; i < pts.Count; i++)
        {
            var (x0, y0) = pts[i];
            var (x1, y1) = pts[(i + 1) % pts.Count];
            a += x0 * y1 - x1 * y0;
        }
        return Math.Abs(a) * 0.5;
    }

    /// <summary>
    /// 将 edge_pressure / surcharge / hydrostatic / point_force 累加到 loadsFx/Fy。
    /// <paramref name="activeElementTags"/> 非空时仅用激活单元建外法向主人图（阶段开挖面）。
    /// <paramref name="onlyLoadIds"/> 非空时仅处理所列荷载 Id（阶段 ActiveLoads）；空集合 = 不加边压类。
    /// </summary>
    public static void ApplyEdgeHydroPoint(
        IDictionary<int, double> loadsFx,
        IDictionary<int, double> loadsFy,
        ProjectData project,
        MeshTablesData mesh,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        IReadOnlyList<(int Tag, IReadOnlyList<int> Conn, long RegionId)> cells,
        double thickness,
        IReadOnlyCollection<int>? activeElementTags = null,
        IReadOnlyCollection<long>? onlyLoadIds = null)
    {
        ArgumentNullException.ThrowIfNull(loadsFx);
        ArgumentNullException.ThrowIfNull(loadsFy);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(cells);

        RequireLoadsSupported(project.Loads);

        if (onlyLoadIds is not null && onlyLoadIds.Count == 0)
            return;

        var ownerCells = activeElementTags is null
            ? cells
            : cells.Where(c => activeElementTags.Contains(c.Tag)).ToList();
        var owner = SegOwnerCentroids(ownerCells, points);

        var esegs = new Dictionary<long, List<(int A, int B)>>();
        foreach (var seg in mesh.EdgeSegs)
        {
            if (seg.GeoEdgeId is not long eid) continue;
            if (!esegs.TryGetValue(eid, out var list))
            {
                list = new List<(int, int)>();
                esegs[eid] = list;
            }
            list.Add((seg.N1, seg.N2));
        }

        var geoPts = project.Points.ToDictionary(p => p.Id);
        var geoEdges = project.Edges.ToDictionary(e => e.Id);

        foreach (var ld in project.Loads ?? Enumerable.Empty<LoadModel>())
        {
            if (onlyLoadIds is not null && !onlyLoadIds.Contains(ld.Id))
                continue;
            var typ = (ld.Type ?? "").Trim();
            if (typ.Equals("edge_pressure", StringComparison.OrdinalIgnoreCase)
                || typ.Equals("surcharge", StringComparison.OrdinalIgnoreCase)
                || typ.Equals("hydrostatic", StringComparison.OrdinalIgnoreCase))
            {
                // surcharge：与 edge_pressure 同路径（示例 name=surcharge；亦接受 type=surcharge）
                var edgeTyp = typ.Equals("surcharge", StringComparison.OrdinalIgnoreCase)
                    ? "edge_pressure" : typ;
                ApplyEdgeOrHydro(loadsFx, loadsFy, ld, edgeTyp, esegs, owner, points, geoPts, geoEdges, thickness);
            }
            else if (typ.Equals("point_force", StringComparison.OrdinalIgnoreCase))
            {
                ApplyPointForce(loadsFx, loadsFy, ld, project, mesh, points);
            }
        }
    }

    /// <summary>
    /// 将 point_moment（Magnitude→Mz）累加到梁力学节点 LoadsMz；需先 Build 结构 Plan（PtBeam）。
    /// <paramref name="activeStructIds"/> 非空时仅当梁节点属于激活构件时施加（对齐胖脚本 bnode）。
    /// </summary>
    public static void ApplyPointMoments(
        IDictionary<int, double> loadsMz,
        ProjectData project,
        MeshTablesData mesh,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        TclStructElems.Plan? plan,
        IReadOnlyCollection<long>? onlyLoadIds = null,
        IReadOnlyCollection<long>? activeStructIds = null)
    {
        ArgumentNullException.ThrowIfNull(loadsMz);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(points);
        if (plan is null || plan.PtBeam.Count == 0) return;
        if (onlyLoadIds is not null && onlyLoadIds.Count == 0) return;

        HashSet<int>? activeBeamNodes = null;
        if (activeStructIds is not null)
        {
            activeBeamNodes = new HashSet<int>();
            var wantTags = new HashSet<int>();
            foreach (var m in plan.Members)
            {
                if (!activeStructIds.Contains(m.Id)) continue;
                foreach (var tag in m.ElementTags) wantTags.Add(tag);
            }
            foreach (var b in plan.Beams)
            {
                if (!wantTags.Contains(b.Tag)) continue;
                activeBeamNodes.Add(b.I);
                activeBeamNodes.Add(b.J);
            }
        }

        foreach (var ld in project.Loads ?? Enumerable.Empty<LoadModel>())
        {
            if (onlyLoadIds is not null && !onlyLoadIds.Contains(ld.Id))
                continue;
            var typ = (ld.Type ?? "").Trim();
            if (!typ.Equals("point_moment", StringComparison.OrdinalIgnoreCase))
                continue;
            var mz = ld.Magnitude ?? 0.0;
            if (Math.Abs(mz) == 0) continue;

            var refs = ParseTargets(ld.Target);
            List<long> pids;
            if (refs.Any(r => r.Kind.Equals("BOX", StringComparison.OrdinalIgnoreCase)))
            {
                var ns = new HashSet<int>(BoxNodes(points, ld.BoxX0, ld.BoxY0, ld.BoxX1, ld.BoxY1));
                pids = new List<long>();
                foreach (var mm in project.MeshMap.Where(m => m.Dim == 0))
                {
                    try
                    {
                        var ids = JsonSerializer.Deserialize<List<int>>(mm.NodeIdsJson) ?? new List<int>();
                        if (ids.Count > 0 && ns.Contains(ids[0]))
                            pids.Add(mm.GeoId);
                    }
                    catch { /* ignore */ }
                }
            }
            else
            {
                pids = refs
                    .Where(r => r.Kind.Equals("P", StringComparison.OrdinalIgnoreCase) && r.Id is not null)
                    .Select(r => r.Id!.Value)
                    .ToList();
                foreach (var (kind, id) in refs)
                {
                    if (!kind.Equals("N", StringComparison.OrdinalIgnoreCase) || id is null) continue;
                    var nid = (int)id.Value;
                    int? bnode = plan.Twins.TryGetValue(nid, out var tw) ? tw
                        : plan.Beams.Any(b => b.I == nid || b.J == nid) ? nid : null;
                    if (bnode is int bn && (activeBeamNodes is null || activeBeamNodes.Contains(bn)))
                        Add(loadsMz, bn, mz);
                }
            }

            foreach (var pid in pids)
            {
                if (!plan.PtBeam.TryGetValue(pid, out var bnode))
                    continue;
                if (activeBeamNodes is not null && !activeBeamNodes.Contains(bnode))
                    continue;
                Add(loadsMz, bnode, mz);
            }
        }
    }

    /// <summary>
    /// 写出 load 行：有 Mz 的节点用 3 分量（ndf=3 梁），其余 2 分量（土体 ndf=2）。
    /// </summary>
    public static void AppendNodalLoadLines(
        StringBuilder sb,
        IReadOnlyDictionary<int, double> loadsFx,
        IReadOnlyDictionary<int, double> loadsFy,
        IReadOnlyDictionary<int, double>? loadsMz,
        CultureInfo inv,
        string indent = "  ")
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(loadsFx);
        ArgumentNullException.ThrowIfNull(loadsFy);
        ArgumentNullException.ThrowIfNull(inv);
        var nodes = loadsFx.Keys.Union(loadsFy.Keys);
        if (loadsMz is not null) nodes = nodes.Union(loadsMz.Keys);
        foreach (var n in nodes.OrderBy(x => x))
        {
            var fx = loadsFx.GetValueOrDefault(n);
            var fy = loadsFy.GetValueOrDefault(n);
            var mz = loadsMz is null ? 0.0 : loadsMz.GetValueOrDefault(n);
            if (Math.Abs(fx) == 0 && Math.Abs(fy) == 0 && Math.Abs(mz) == 0) continue;
            if (Math.Abs(mz) > 0)
                sb.AppendLine(string.Create(inv, $"{indent}load {n} {fx:G8} {fy:G8} {mz:G8}"));
            else
                sb.AppendLine(string.Create(inv, $"{indent}load {n} {fx:G8} {fy:G8}"));
        }
    }

    private static void ApplyEdgeOrHydro(
        IDictionary<int, double> loadsFx,
        IDictionary<int, double> loadsFy,
        LoadModel ld,
        string typ,
        Dictionary<long, List<(int A, int B)>> esegs,
        Dictionary<(int, int), (double Cx, double Cy)> owner,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        Dictionary<long, GeoPoint> geoPts,
        Dictionary<long, GeoEdge> geoEdges,
        double thickness)
    {
        var edgeIds = ParseEdgeTargets(ld.Target);
        if (edgeIds.Count == 0) return;

        foreach (var tid in edgeIds)
        {
            if (!esegs.TryGetValue(tid, out var segs) || segs.Count == 0)
                continue;

            foreach (var (a, b) in segs)
            {
                if (!points.TryGetValue(a, out var pa) || !points.TryGetValue(b, out var pb))
                    continue;
                var xa = pa.X; var ya = pa.Y;
                var xb = pb.X; var yb = pb.Y;
                var L = Math.Sqrt((xb - xa)*(xb - xa)+(yb - ya)*(yb - ya));
                if (L == 0) continue;

                var key = a < b ? (a, b) : (b, a);
                if (!owner.TryGetValue(key, out var oc))
                    continue; // 无主人单元（两侧皆空/未激活）→ 跳过
                var (cx, cy) = oc;

                var nx = (yb - ya) / L;
                var ny = -(xb - xa) / L;
                if (nx * ((xa + xb) * 0.5 - cx) + ny * ((ya + yb) * 0.5 - cy) < 0)
                {
                    nx = -nx;
                    ny = -ny;
                }

                Func<double, double, double> qf;
                IReadOnlyList<double> br;
                double dvx, dvy;

                if (typ.Equals("hydrostatic", StringComparison.OrdinalIgnoreCase))
                {
                    var wy = ld.WaterY ?? 0.0;
                    var gw = ld.GammaW ?? DefaultGammaW;
                    qf = (x, y) => gw * Math.Max(0.0, wy - y);
                    br = yb != ya
                        ? new[] { (wy - ya) / (yb - ya) }
                        : Array.Empty<double>();
                    dvx = -nx;
                    dvy = -ny;
                }
                else
                {
                    var q1 = ld.Q1 ?? 0.0;
                    var q2 = ld.Q2 ?? q1;
                    qf = (x, y) => q1 + (q2 - q1) * EdgeParam(tid, x, y, geoPts, geoEdges);
                    br = Array.Empty<double>();
                    if (string.Equals(ld.Direction ?? "normal", "normal", StringComparison.OrdinalIgnoreCase))
                    {
                        dvx = -nx;
                        dvy = -ny;
                    }
                    else
                    {
                        var dx = ld.Dx ?? 0.0;
                        var dy = ld.Dy ?? 0.0;
                        var nn = Math.Sqrt((dx)*(dx)+(dy)*(dy));
                        if (nn == 0) nn = 1.0;
                        dvx = dx / nn;
                        dvy = dy / nn;
                    }
                }

                var (ia, ib) = GaussSeg(xa, ya, xb, yb, qf, br);
                Add(loadsFx, a, ia * dvx * thickness);
                Add(loadsFy, a, ia * dvy * thickness);
                Add(loadsFx, b, ib * dvx * thickness);
                Add(loadsFy, b, ib * dvy * thickness);
            }
        }
    }

    private static void ApplyPointForce(
        IDictionary<int, double> loadsFx,
        IDictionary<int, double> loadsFy,
        LoadModel ld,
        ProjectData project,
        MeshTablesData mesh,
        IReadOnlyDictionary<int, (double X, double Y)> points)
    {
        var fx = ld.Fx ?? 0.0;
        var fy = ld.Fy ?? 0.0;
        var refs = ParseTargets(ld.Target);
        if (refs.Any(r => r.Kind.Equals("BOX", StringComparison.OrdinalIgnoreCase)))
        {
            var ns = BoxNodes(points, ld.BoxX0, ld.BoxY0, ld.BoxX1, ld.BoxY1);
            foreach (var n in ns)
            {
                Add(loadsFx, n, fx);
                Add(loadsFy, n, fy);
            }
            return;
        }

        foreach (var (kind, id) in refs)
        {
            if (!kind.Equals("N", StringComparison.OrdinalIgnoreCase) || id is null) continue;
            var n = (int)id.Value;
            if (!points.ContainsKey(n)) continue;
            Add(loadsFx, n, fx);
            Add(loadsFy, n, fy);
        }

        foreach (var (kind, id) in refs)
        {
            if (!kind.Equals("P", StringComparison.OrdinalIgnoreCase) || id is null) continue;
            var nids = MapNodeIds(project, 0, id.Value);
            if (nids.Count == 0)
            {
                // 回退：几何点坐标最近网格节点
                var gp = project.Points.FirstOrDefault(p => p.Id == id.Value);
                if (gp is null) continue;
                var best = -1;
                var bestD = double.MaxValue;
                foreach (var n in mesh.Nodes)
                {
                    var d = Math.Sqrt((n.X - gp.X)*(n.X - gp.X)+(n.Y - gp.Y)*(n.Y - gp.Y));
                    if (d < bestD) { bestD = d; best = n.Id; }
                }
                if (best < 0) continue;
                nids = new List<int> { best };
            }
            foreach (var n in nids)
            {
                if (!points.ContainsKey(n)) continue;
                Add(loadsFx, n, fx);
                Add(loadsFy, n, fy);
            }
        }
    }

    public static (double Ia, double Ib) GaussSeg(
        double xa, double ya, double xb, double yb,
        Func<double, double, double> qfun,
        IReadOnlyList<double> breaks)
    {
        var L = Math.Sqrt((xb - xa)*(xb - xa)+(yb - ya)*(yb - ya));
        var ts = new SortedSet<double> { 0.0, 1.0 };
        foreach (var t in breaks)
        {
            if (t > 0.0 && t < 1.0) ts.Add(t);
        }
        double ia = 0, ib = 0;
        var g = 0.5 / Math.Sqrt(3.0);
        var arr = ts.ToArray();
        for (var i = 0; i < arr.Length - 1; i++)
        {
            var t0 = arr[i];
            var t1 = arr[i + 1];
            foreach (var gp in new[] { 0.5 - g, 0.5 + g })
            {
                var t = t0 + (t1 - t0) * gp;
                var q = qfun(xa + (xb - xa) * t, ya + (yb - ya) * t);
                var w = 0.5 * (t1 - t0) * L;
                ia += w * (1 - t) * q;
                ib += w * t * q;
            }
        }
        return (ia, ib);
    }

    internal static double EdgeParam(
        long eid, double x, double y,
        Dictionary<long, GeoPoint> geoPts,
        Dictionary<long, GeoEdge> geoEdges)
    {
        if (!geoEdges.TryGetValue(eid, out var e)) return 0.0;
        if (!geoPts.TryGetValue(e.StartId, out var a) || !geoPts.TryGetValue(e.EndId, out var b))
            return 0.0;
        if (string.Equals(e.Kind, "arc", StringComparison.OrdinalIgnoreCase)
            && e.Cx is double cx && e.Cy is double cy)
        {
            var t0 = Math.Atan2(a.Y - cy, a.X - cx);
            var d = Math.Atan2(b.Y - cy, b.X - cx) - t0;
            while (d > Math.PI) d -= 2 * Math.PI;
            while (d < -Math.PI) d += 2 * Math.PI;
            var t = Math.Atan2(y - cy, x - cx) - t0;
            while (t - d / 2 > Math.PI) t -= 2 * Math.PI;
            while (t - d / 2 < -Math.PI) t += 2 * Math.PI;
            return d == 0 ? 0.0 : Math.Clamp(t / d, 0.0, 1.0);
        }
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var L2 = dx * dx + dy * dy;
        if (L2 == 0) return 0.0;
        return Math.Clamp(((x - a.X) * dx + (y - a.Y) * dy) / L2, 0.0, 1.0);
    }

    internal static Dictionary<(int, int), (double Cx, double Cy)> SegOwnerCentroids(
        IReadOnlyList<(int Tag, IReadOnlyList<int> Conn, long RegionId)> cells,
        IReadOnlyDictionary<int, (double X, double Y)> points)
    {
        var m = new Dictionary<(int, int), (double, double)>();
        foreach (var (_, conn, _) in cells)
        {
            if (conn.Count == 0) continue;
            double sx = 0, sy = 0;
            foreach (var c in conn)
            {
                if (!points.TryGetValue(c, out var p)) continue;
                sx += p.X; sy += p.Y;
            }
            var inv = 1.0 / conn.Count;
            var cx = sx * inv;
            var cy = sy * inv;
            for (var k = 0; k < conn.Count; k++)
            {
                var n1 = conn[k];
                var n2 = conn[(k + 1) % conn.Count];
                var key = n1 < n2 ? (n1, n2) : (n2, n1);
                m.TryAdd(key, (cx, cy));
            }
        }
        return m;
    }

    private static List<long> ParseEdgeTargets(string? target)
    {
        var ids = new List<long>();
        foreach (var (kind, id) in ParseTargets(target))
        {
            if (kind.Equals("E", StringComparison.OrdinalIgnoreCase) && id is long eid)
                ids.Add(eid);
        }
        return ids;
    }

    private static List<(string Kind, long? Id)> ParseTargets(string? target)
    {
        var list = new List<(string, long?)>();
        if (string.IsNullOrWhiteSpace(target)) return list;
        foreach (var part in Regex.Split(target.Trim(), @"[,+;\s]+"))
        {
            if (part.Length == 0) continue;
            var m = TargetTok.Match(part);
            if (!m.Success) continue;
            var kind = m.Groups[1].Value;
            long? id = null;
            if (m.Groups[2].Success && m.Groups[2].Value.Length > 0
                && long.TryParse(m.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
                id = v;
            list.Add((kind, id));
        }
        return list;
    }

    private static List<int> MapNodeIds(ProjectData proj, int dim, long geoId)
    {
        var mm = proj.MeshMap.FirstOrDefault(m => m.Dim == dim && m.GeoId == geoId);
        if (mm is null) return new List<int>();
        try
        {
            return JsonSerializer.Deserialize<List<int>>(mm.NodeIdsJson) ?? new List<int>();
        }
        catch
        {
            return new List<int>();
        }
    }

    private static List<int> BoxNodes(
        IReadOnlyDictionary<int, (double X, double Y)> points,
        double? x0, double? y0, double? x1, double? y1)
    {
        if (x0 is null || y0 is null || x1 is null || y1 is null) return new List<int>();
        var xa = Math.Min(x0.Value, x1.Value);
        var xb = Math.Max(x0.Value, x1.Value);
        var ya = Math.Min(y0.Value, y1.Value);
        var yb = Math.Max(y0.Value, y1.Value);
        var e = 1e-9 * Math.Max(Math.Max(xb - xa, yb - ya), 1.0);
        return points
            .Where(kv => kv.Value.X >= xa - e && kv.Value.X <= xb + e
                         && kv.Value.Y >= ya - e && kv.Value.Y <= yb + e)
            .Select(kv => kv.Key)
            .ToList();
    }

    private static void Add(IDictionary<int, double> d, int n, double v)
    {
        if (Math.Abs(v) < 1e-30) return;
        d[n] = d.TryGetValue(n, out var cur) ? cur + v : v;
    }
}

