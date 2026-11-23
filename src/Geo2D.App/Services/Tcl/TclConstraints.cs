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
/// 约束 type=fixed/hinge/no_rot/fix_ux/fix_uy/spring/line_spring/disp → Fix OR | Ground zeroLength | sp。
/// 旧边 spring（全 E）：影响长度 × kx/ky × 1，不乘工程厚度。点/框 spring：每节点 kx、ky。
/// line_spring：基床系数 kh、kv（N/m³）按 K=k·t·Li 集总成全球节点刚度，再与节点弹簧合并。
/// 第一期只写全球 -dir 1 / -dir 2，不写 -orient。仅线性边（两端各 L/2）。
/// </summary>
public static class TclConstraints
{
    /// <summary>对齐 struct_elems.GROUND_NODE_BASE。每土节点只用这一个地节点，不再另加偏移。</summary>
    public const int GroundNodeBase = 60_000_000;
    public const int MatTag0 = 900_000;
    /// <summary>材料号只增不回收；达到该值前拒绝继续分配。</summary>
    public const int MatTagLimit = 1_000_000;
    public const int EleTag0 = 50_000_000;
    /// <summary>旧边 type=spring 的厚度因子。接通工程厚度后仍固定为 1，不改旧语义。</summary>
    public const double LegacyEdgeSpringThickness = 1.0;

    private static readonly Regex TargetTok =
        new(@"^\s*([A-Za-z*]+)\s*(\d*)\s*$", RegexOptions.Compiled);

    public static bool IsSupportedType(string? type)
    {
        var t = (type ?? "").Trim();
        if (t.Length == 0) return true;
        return t.Equals("fixed", StringComparison.OrdinalIgnoreCase)
               || t.Equals("hinge", StringComparison.OrdinalIgnoreCase)
               || t.Equals("no_rot", StringComparison.OrdinalIgnoreCase)
               || t.Equals("fix_ux", StringComparison.OrdinalIgnoreCase)
               || t.Equals("fix_uy", StringComparison.OrdinalIgnoreCase)
               || t.Equals("spring", StringComparison.OrdinalIgnoreCase)
               || t.Equals("line_spring", StringComparison.OrdinalIgnoreCase)
               || t.Equals("disp", StringComparison.OrdinalIgnoreCase)
               || t.Equals("displacement", StringComparison.OrdinalIgnoreCase) // 产品别名 → disp
               || t.Equals("free", StringComparison.OrdinalIgnoreCase); // 两向都取消：不写 fix
    }

    public static bool AreConstraintsSupported(IEnumerable<ConstraintModel>? constraints)
    {
        if (constraints is null) return true;
        foreach (var c in constraints)
        {
            if (!IsSupportedType(c.Type)) return false;
        }
        return true;
    }

    /// <summary>未知约束类型显式抛错（禁止默默回落胖脚本）。</summary>
    public static void RequireConstraintsSupported(IEnumerable<ConstraintModel>? constraints)
    {
        if (constraints is null) return;
        foreach (var c in constraints)
        {
            if (!IsSupportedType(c.Type))
                throw new InvalidOperationException(
                    $"约束类型不受 C# Tcl 支持：id={c.Id} name={c.Name} type={c.Type}。"
                    + "请扩展 TclConstraints 发射，或改用已支持类型（fixed/hinge/no_rot/fix_ux/fix_uy/spring/line_spring/disp）。");
        }
    }

    /// <summary>
    /// 旧包围盒 <c>Boundaries</c>（bottom/top/left/right）按坐标容差并入 fix。
    /// 各力学 Writer 共用；不清除已有 Constraints。
    /// </summary>
    public static void ApplyBoxFixes(
        IDictionary<int, (int FixUx, int FixUy)> fix,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        IEnumerable<BoundaryModel>? boundaries)
    {
        ArgumentNullException.ThrowIfNull(fix);
        ArgumentNullException.ThrowIfNull(points);
        var list = boundaries?.ToList() ?? new List<BoundaryModel>();
        if (list.Count == 0 || points.Count == 0) return;

        var xs = points.Values.Select(p => p.X).ToList();
        var ys = points.Values.Select(p => p.Y).ToList();
        var x0 = xs.Min(); var x1 = xs.Max(); var y0 = ys.Min(); var y1 = ys.Max();
        var tol = 1e-6 * Math.Max(Math.Max(x1 - x0, y1 - y0), 1.0);

        bool On(string edge, double x, double y) => edge.ToLowerInvariant() switch
        {
            "bottom" => Math.Abs(y - y0) < tol,
            "top" => Math.Abs(y - y1) < tol,
            "left" => Math.Abs(x - x0) < tol,
            "right" => Math.Abs(x - x1) < tol,
            _ => false
        };

        foreach (var b in list)
        {
            foreach (var (n, (x, y)) in points)
            {
                if (!On(b.Edge, x, y)) continue;
                fix.TryGetValue(n, out var cur);
                fix[n] = (cur.FixUx | b.FixUx, cur.FixUy | b.FixUy);
            }
        }
    }

    /// <summary>
    /// 将 Constraints 累加进 fix / springs / disps（不清除已有 Boundaries 的 Fix）。
    /// </summary>
    /// <param name="onlyIds">非空时只累加这些约束；null 表示全部。包围盒不在此列。</param>
    /// <param name="warnings">与 fix 同向被跳过的弹簧说明；可空。</param>
    public static void Apply(
        IDictionary<int, (int FixUx, int FixUy)> fix,
        ICollection<(int Node, double Kx, double Ky)> springs,
        IDictionary<(int Node, int Dof), double> disps,
        ProjectData project,
        MeshTablesData mesh,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        double thickness,
        IReadOnlySet<long>? onlyIds = null,
        ICollection<string>? warnings = null)
    {
        ArgumentNullException.ThrowIfNull(fix);
        ArgumentNullException.ThrowIfNull(springs);
        ArgumentNullException.ThrowIfNull(disps);
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(points);

        var esegs = BuildEsegs(mesh);
        var th = thickness <= 0 ? 1.0 : thickness;

        RequireConstraintsSupported(project.Constraints);

        var rows = (project.Constraints ?? Enumerable.Empty<ConstraintModel>())
            .Where(c => onlyIds == null || onlyIds.Contains(c.Id))
            .ToList();

        // 先写完全部 fix，弹簧才能看见同向约束（与条目顺序无关）。
        foreach (var c in rows)
        {
            var typ = (c.Type ?? "").Trim();
            if (typ.Length == 0
                || typ.Equals("no_rot", StringComparison.OrdinalIgnoreCase)
                || typ.Equals("free", StringComparison.OrdinalIgnoreCase))
                continue;
            if (!IsFixType(typ)) continue;
            var (fx, fy) = FixPair(typ);
            foreach (var n in NodesOf(c, project, mesh, points, esegs))
            {
                fix.TryGetValue(n, out var cur);
                fix[n] = (cur.FixUx | fx, cur.FixUy | fy);
            }
        }

        foreach (var c in rows)
        {
            var typ = (c.Type ?? "").Trim();
            if (typ.Length == 0
                || typ.Equals("no_rot", StringComparison.OrdinalIgnoreCase)
                || typ.Equals("free", StringComparison.OrdinalIgnoreCase)
                || IsFixType(typ))
                continue;

            if (typ.Equals("disp", StringComparison.OrdinalIgnoreCase)
                || typ.Equals("displacement", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var n in NodesOf(c, project, mesh, points, esegs))
                {
                    if (c.Ux is double ux)
                        AddDisp(disps, n, 1, ux);
                    if (c.Uy is double uy)
                        AddDisp(disps, n, 2, uy);
                }
            }
            else if (typ.Equals("spring", StringComparison.OrdinalIgnoreCase))
            {
                ApplyNodeOrLegacyEdgeSpring(c, springs, fix, project, mesh, points, esegs, warnings);
            }
            else if (typ.Equals("line_spring", StringComparison.OrdinalIgnoreCase))
            {
                // 仅线性边：两端各 L/2。第一期不做高阶中边节点，也不写 -orient。
                ApplyLineSpring(c, springs, fix, points, esegs, th, warnings);
            }
            else
                throw new InvalidOperationException(
                    $"约束类型不受 C# Tcl 支持：type={typ}（id={c.Id}）。");
        }
    }

    /// <summary>
    /// 旧 spring。全 E 目标按影响长度分配，厚度因子固定为 <see cref="LegacyEdgeSpringThickness"/>；
    /// 点或框为每节点刚度，不乘长度、不乘厚度。与 fix 同向则丢掉该向并写入 <paramref name="warnings"/>。
    /// </summary>
    private static void ApplyNodeOrLegacyEdgeSpring(
        ConstraintModel c,
        ICollection<(int Node, double Kx, double Ky)> springs,
        IDictionary<int, (int FixUx, int FixUy)> fix,
        ProjectData project,
        MeshTablesData mesh,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        Dictionary<long, List<(int A, int B)>> esegs,
        ICollection<string>? warnings)
    {
        var kx = c.Kx ?? 0.0;
        var ky = c.Ky ?? 0.0;
        var refs = ParseTargets(c.Target);
        var allE = refs.Count > 0
                   && refs.All(r => r.Kind.Equals("E", StringComparison.OrdinalIgnoreCase) && r.Id is not null);
        if (allE)
        {
            var trib = TributaryLengths(refs, esegs, points, requireSegs: false, c);
            foreach (var (n, len) in trib.OrderBy(kv => kv.Key))
            {
                var (sx, sy) = DropFixedDirection(n, kx * len * LegacyEdgeSpringThickness, ky * len * LegacyEdgeSpringThickness, fix, warnings, c);
                if (Math.Abs(sx) > 0 || Math.Abs(sy) > 0)
                    springs.Add((n, sx, sy));
            }
        }
        else
        {
            foreach (var n in NodesOf(c, project, mesh, points, esegs))
            {
                var (sx, sy) = DropFixedDirection(n, kx, ky, fix, warnings, c);
                if (Math.Abs(sx) > 0 || Math.Abs(sy) > 0)
                    springs.Add((n, sx, sy));
            }
        }
    }

    /// <summary>
    /// 线弹性边界：kh、kv 存在 kx、ky（N/m³），K=k·t·Li，Li 为线性边影响长度。
    /// 目标必须全是 E*。缺 mesh_edge_segs 时在本分支报错，不走 MeshMap 回退。
    /// </summary>
    private static void ApplyLineSpring(
        ConstraintModel c,
        ICollection<(int Node, double Kx, double Ky)> springs,
        IDictionary<int, (int FixUx, int FixUy)> fix,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        Dictionary<long, List<(int A, int B)>> esegs,
        double thickness,
        ICollection<string>? warnings)
    {
        var refs = ParseTargets(c.Target);
        if (refs.Count == 0
            || refs.Any(r => !r.Kind.Equals("E", StringComparison.OrdinalIgnoreCase) || r.Id is null))
            throw new InvalidOperationException(
                $"线弹性边界只允许几何边 E*：id={c.Id} name={c.Name} target={c.Target}。");
        var kh = c.Kx ?? 0.0;
        var kv = c.Ky ?? 0.0;
        var trib = TributaryLengths(refs, esegs, points, requireSegs: true, c);
        foreach (var (n, len) in trib.OrderBy(kv => kv.Key))
        {
            var (sx, sy) = DropFixedDirection(n, kh * thickness * len, kv * thickness * len, fix, warnings, c);
            if (Math.Abs(sx) > 0 || Math.Abs(sy) > 0)
                springs.Add((n, sx, sy));
        }
    }

    /// <summary>线性边两端各记 L/2。requireSegs 时缺边段直接抛错。</summary>
    private static Dictionary<int, double> TributaryLengths(
        List<(string Kind, long? Id)> refs,
        Dictionary<long, List<(int A, int B)>> esegs,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        bool requireSegs,
        ConstraintModel c)
    {
        var trib = new Dictionary<int, double>();
        foreach (var (_, id) in refs)
        {
            if (id is null) continue;
            if (!esegs.TryGetValue(id.Value, out var segs) || segs.Count == 0)
            {
                if (requireSegs)
                    throw new InvalidOperationException(
                        $"线弹性边界 E{id.Value} 没有网格边段 mesh_edge_segs，不能按影响长度集总（id={c.Id} name={c.Name}）。");
                continue;
            }
            foreach (var (a, b) in segs)
            {
                if (!points.TryGetValue(a, out var pa) || !points.TryGetValue(b, out var pb))
                    continue;
                var len = Math.Sqrt((pb.X - pa.X) * (pb.X - pa.X) + (pb.Y - pa.Y) * (pb.Y - pa.Y));
                trib.TryGetValue(a, out var ta);
                trib[a] = ta + len * 0.5;
                trib.TryGetValue(b, out var tb);
                trib[b] = tb + len * 0.5;
            }
        }
        return trib;
    }

    /// <summary>已固定的方向不加弹簧，并记一条警告。刚度单位保持调用方传入的值。</summary>
    private static (double Kx, double Ky) DropFixedDirection(
        int node,
        double kx,
        double ky,
        IDictionary<int, (int FixUx, int FixUy)> fix,
        ICollection<string>? warnings,
        ConstraintModel c)
    {
        fix.TryGetValue(node, out var f);
        if (f.FixUx != 0 && Math.Abs(kx) > 0)
        {
            warnings?.Add($"节点 {node} 已约束 UX，跳过该向弹簧（id={c.Id} name={c.Name}）。");
            kx = 0;
        }
        if (f.FixUy != 0 && Math.Abs(ky) > 0)
        {
            warnings?.Add($"节点 {node} 已约束 UY，跳过该向弹簧（id={c.Id} name={c.Name}）。");
            ky = 0;
        }
        return (kx, ky);
    }

    private static bool IsFixType(string typ) =>
        typ.Equals("fixed", StringComparison.OrdinalIgnoreCase)
        || typ.Equals("hinge", StringComparison.OrdinalIgnoreCase)
        || typ.Equals("fix_ux", StringComparison.OrdinalIgnoreCase)
        || typ.Equals("fix_uy", StringComparison.OrdinalIgnoreCase);

    private static (int Fx, int Fy) FixPair(string typ)
    {
        if (typ.Equals("fix_ux", StringComparison.OrdinalIgnoreCase)) return (1, 0);
        if (typ.Equals("fix_uy", StringComparison.OrdinalIgnoreCase)) return (0, 1);
        return (1, 1);
    }

    /// <summary>
    /// 写出地节点 + uniaxialMaterial Elastic + zeroLength。
    /// 同一土节点合并为一条全球 zeroLength（-dir 1 / -dir 2），刚度并联相加。
    /// 地节点坐标用调用方传入的参考坐标（初始网格），并 fix 在 0。不写 setNodeDisp，也不写 -orient。
    /// 材料号从 <see cref="MatTag0"/> 只增不回收，接近 <see cref="MatTagLimit"/> 时抛错。
    /// </summary>
    public static (int MatTag, int EleTag) EmitGroundSprings(
        StringBuilder sb,
        IEnumerable<(int Node, double Kx, double Ky)> springs,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        int matTag0 = MatTag0,
        int eleTag0 = EleTag0)
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(points);
        var merged = new Dictionary<int, (double Kx, double Ky)>();
        foreach (var (n, kx, ky) in springs)
        {
            merged.TryGetValue(n, out var cur);
            merged[n] = (cur.Kx + kx, cur.Ky + ky);
        }
        var inv = CultureInfo.InvariantCulture;
        var mt = matTag0;
        var et = eleTag0;
        foreach (var (n, (kx, ky)) in merged.OrderBy(kv => kv.Key))
        {
            var gn = GroundNodeBase + n;
            if (points.TryGetValue(n, out var p))
                sb.AppendLine(string.Create(inv, $"node {gn} {p.X:G8} {p.Y:G8}"));
            else
                sb.AppendLine($"node {gn} 0.0 0.0");
            sb.AppendLine($"fix {gn} 1 1");
            var mats = new List<int>();
            var dirs = new List<int>();
            if (Math.Abs(kx) > 0)
            {
                RequireMatTag(mt);
                sb.AppendLine(string.Create(inv, $"uniaxialMaterial Elastic {mt} {kx:G8}"));
                mats.Add(mt);
                dirs.Add(1);
                mt++;
            }
            if (Math.Abs(ky) > 0)
            {
                RequireMatTag(mt);
                sb.AppendLine(string.Create(inv, $"uniaxialMaterial Elastic {mt} {ky:G8}"));
                mats.Add(mt);
                dirs.Add(2);
                mt++;
            }
            if (mats.Count > 0)
            {
                sb.AppendLine($"element zeroLength {et} {gn} {n} -mat {string.Join(" ", mats)} -dir {string.Join(" ", dirs)}");
                et++;
            }
        }
        return (mt, et);
    }

    /// <summary>下一个材料号已经贴近上限时拒绝分配。</summary>
    public static void RequireMatTag(int matTag)
    {
        if (matTag >= MatTagLimit - 8)
            throw new InvalidOperationException(
                $"地面弹簧材料号 {matTag} 已接近 {MatTagLimit}，停止分配。");
    }

    /// <summary>把边界警告写成求解日志里可见的 puts。文案不含引号。</summary>
    public static void EmitWarnings(StringBuilder sb, IEnumerable<string>? warnings)
    {
        ArgumentNullException.ThrowIfNull(sb);
        if (warnings == null) return;
        foreach (var w in warnings)
        {
            if (string.IsNullOrWhiteSpace(w)) continue;
            var line = w.Replace("\"", "'", StringComparison.Ordinal);
            sb.AppendLine($"puts \"WARNING: {line}\"");
        }
    }

    /// <summary>写出 sp（宜放在 load pattern 花括号内；对齐 emit_imposed_disp）。</summary>
    public static void EmitImposedDisp(
        StringBuilder sb,
        IReadOnlyDictionary<(int Node, int Dof), double> disps,
        string indent = "  ")
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(disps);
        var inv = CultureInfo.InvariantCulture;
        foreach (var ((n, d), v) in disps.OrderBy(kv => kv.Key.Node).ThenBy(kv => kv.Key.Dof))
            sb.AppendLine(string.Create(inv, $"{indent}sp {n} {d} {v:G8}"));
    }

    public static bool HasSpringsOrDisps(
        ICollection<(int Node, double Kx, double Ky)>? springs,
        IDictionary<(int Node, int Dof), double>? disps) =>
        (springs is { Count: > 0 }) || (disps is { Count: > 0 });

    /// <summary>
    /// 把 type=no_rot 的约束映射为梁孪生节点的转角固定（加入 <paramref name="plan"/>.RotFix）。
    /// 土体 ndf=2 无转角自由度，纯土节点上的 no_rot 仍按 <see cref="Apply"/> 的约定跳过；
    /// 目标节点存在梁孪生（bonded 梁）时锁孪生 rz——梁端之外的转角固定此前没有任何生效路径。
    /// </summary>
    public static void ApplyNoRotToPlan(
        ProjectData project,
        MeshTablesData mesh,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        TclStructElems.Plan? plan)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(points);
        if (plan is not { HasMembers: true }) return;
        var esegs = BuildEsegs(mesh);
        foreach (var c in project.Constraints ?? Enumerable.Empty<ConstraintModel>())
        {
            if (!string.Equals((c.Type ?? "").Trim(), "no_rot", StringComparison.OrdinalIgnoreCase))
                continue;
            foreach (var n in NodesOf(c, project, mesh, points, esegs))
            {
                if (plan.Twins.TryGetValue(n, out var twin))
                    plan.RotFix.Add(twin);
            }
        }
    }

    private static void AddDisp(IDictionary<(int Node, int Dof), double> disps, int n, int dof, double v)
    {
        var key = (n, dof);
        disps.TryGetValue(key, out var prev);
        disps[key] = prev + v;
    }

    private static Dictionary<long, List<(int A, int B)>> BuildEsegs(MeshTablesData mesh)
    {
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
        return esegs;
    }

    private static List<int> NodesOf(
        ConstraintModel c,
        ProjectData project,
        MeshTablesData mesh,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        Dictionary<long, List<(int A, int B)>> esegs)
    {
        var refs = ParseTargets(c.Target);
        if (refs.Count == 0) return new List<int>();

        var outNodes = new List<int>();
        foreach (var (kind, id) in refs)
        {
            if (kind.Equals("BOX", StringComparison.OrdinalIgnoreCase))
            {
                outNodes.AddRange(BoxNodes(points, c.BoxX0, c.BoxY0, c.BoxX1, c.BoxY1));
            }
            else if (kind.Equals("E", StringComparison.OrdinalIgnoreCase) && id is long eid)
            {
                if (esegs.TryGetValue(eid, out var segs))
                {
                    foreach (var (a, b) in segs)
                    {
                        outNodes.Add(a);
                        outNodes.Add(b);
                    }
                }
                else
                {
                    // MeshMap dim=1 回退
                    outNodes.AddRange(MapNodeIds(project, 1, eid));
                }
            }
            else if (kind.Equals("N", StringComparison.OrdinalIgnoreCase) && id is long nid)
            {
                outNodes.Add((int)nid);
            }
            else if (kind.Equals("P", StringComparison.OrdinalIgnoreCase) && id is long pid)
            {
                var nids = MapNodeIds(project, 0, pid);
                if (nids.Count == 0)
                {
                    var gp = project.Points.FirstOrDefault(p => p.Id == pid);
                    if (gp is not null)
                    {
                        var best = -1;
                        var bestD = double.MaxValue;
                        foreach (var n in mesh.Nodes)
                        {
                            var d = Math.Sqrt((n.X - gp.X) * (n.X - gp.X) + (n.Y - gp.Y) * (n.Y - gp.Y));
                            if (d < bestD) { bestD = d; best = n.Id; }
                        }
                        if (best >= 0) nids = new List<int> { best };
                    }
                }
                outNodes.AddRange(nids);
            }
        }
        // 去重保序。不在当前网格里的节点不写 fix，避免激活组裁掉单元后引用已删除节点。
        return outNodes.Where(points.ContainsKey).Distinct().ToList();
    }

    private static List<(string Kind, long? Id)> ParseTargets(string? target)
    {
        var list = new List<(string, long?)>();
        if (string.IsNullOrWhiteSpace(target)) return list;
        foreach (var part in Regex.Split(target.Trim(), @"[,+;\s]+"))
        {
            if (string.IsNullOrWhiteSpace(part)) continue;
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
            .OrderBy(n => n)
            .ToList();
    }
}
