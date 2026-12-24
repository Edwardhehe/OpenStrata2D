using System.Globalization;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 施工阶段半耦合渗流：对齐胖脚本 resolve_seepage → steady_seepage → F_target（浮重度 + 孔压跳跃）。
/// 稳态/瞬态子类型均走 <see cref="TclSeepageSteadyWriter"/> + OpenSees.exe（胖脚本对 transient 亦仅调 steady_seepage）。
/// 默认不加渗流体力（与 SEEPAGE_BODY_FORCE=false / MIDAS GTS 半耦合一致）。
/// </summary>
public static class StagedSeepageCoupling
{
    /// <summary>水密度 kg/m³（浮重度 ρ′ = ρ − RhoW）。</summary>
    public const double RhoW = 1000.0;

    /// <summary>γ_w = ρ_w · g₀（孔压跳跃用，g₀=9.81）。</summary>
    public const double GammaW = RhoW * 9.81;

    public static bool IsCoupledSeepage(StageModel s)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.Seepage) return true;
        return string.Equals(s.SubType, StageSubTypes.SeepageSteady, StringComparison.OrdinalIgnoreCase)
            || IsTransientSeepage(s);
    }

    public static bool IsTransientSeepage(StageModel s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return string.Equals(s.SubType, StageSubTypes.SeepageTransient, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 渗流总水头交给本阶段及之后的应力阶段，直到下一渗流阶段给出新场。
    /// <paramref name="fresh"/> 非空时替换；否则沿用 <paramref name="previous"/>。
    /// </summary>
    public static Dictionary<int, double>? CarryHeads(
        Dictionary<int, double>? previous,
        IReadOnlyDictionary<int, double>? fresh)
    {
        if (fresh is { Count: > 0 })
            return fresh.ToDictionary(kv => kv.Key, kv => kv.Value);
        if (previous is { Count: > 0 })
            return new Dictionary<int, double>(previous);
        return null;
    }

    /// <summary>暂无排除项（瞬态渗流已对齐胖脚本稳态半耦合迁入 C# Tcl）。保留钩子供后续扩展。</summary>
    public static bool IsStillExcluded(StageModel s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return false;
    }

    public static string HeadOutName(int stageIndex) =>
        string.Create(CultureInfo.InvariantCulture, $"stage_{stageIndex}_seepage_head.out");

    public static string SeepageScriptName(int stageIndex) =>
        string.Create(CultureInfo.InvariantCulture, $"stage_{stageIndex}_seepage.tcl");

    /// <summary>
    /// 从全网稳态 Build 结果筛激活单元，并用阶段 WaterReg 重建自由边界水头；
    /// Heads &lt; 2 返回 null（无法稳态求解，调用方跳过该阶段渗流）。
    /// 收敛三元组取自 <see cref="TclConvergence.Read"/>，与稳态渗流写出器一致。
    /// </summary>
    public static TclSeepageSteadyWriter.Input? TryBuildSeepageInput(
        ProjectData project,
        MeshTablesData mesh,
        HashSet<int> activeElements,
        IReadOnlyDictionary<long, RegionWater> waterReg)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(activeElements);
        if (activeElements.Count == 0) return null;

        var full = TclSeepageSteadyWriter.BuildFromProject(project, mesh);
        var input = new TclSeepageSteadyWriter.Input
        {
            UsedDefaultK = full.UsedDefaultK
        };
        (input.ConvTest, input.ConvTol, input.ConvIter) = TclConvergence.Read(project);
        foreach (var (rid, k) in full.RegionK)
            input.RegionK[rid] = k;

        var activeNodes = new HashSet<int>();
        foreach (var cell in full.Cells)
        {
            if (!activeElements.Contains(cell.Tag)) continue;
            input.Cells.Add(cell);
            foreach (var n in cell.Conn) activeNodes.Add(n);
        }
        if (input.Cells.Count == 0) return null;

        // 仅保留本阶段激活单元引用的节点，避免 ParseHead 校验已开挖的孤立节点
        foreach (var n in activeNodes)
        {
            if (full.Points.TryGetValue(n, out var pt))
                input.Points[n] = pt;
        }

        // 阶段水位自由边界（覆盖全网区域水位）
        foreach (var (n, h) in BuildFreeBoundaryHeads(input, waterReg ?? new Dictionary<long, RegionWater>()))
            input.Heads[n] = h;

        // 显式渗流 BC：单独在全网节点上解析（避免已开挖边误报缺边段），仅将显式 BC 覆盖到本阶段激活节点，
        // 不把初始阶段的自由边水头写回覆盖当前阶段的 waterReg。
        if (project.SeepageBcs.Count > 0)
        {
            var explicitOnly = new TclSeepageSteadyWriter.Input();
            foreach (var (n, pt) in full.Points)
                explicitOnly.Points[n] = pt;
            TclSeepageSteadyWriter.ApplyExplicitBcs(explicitOnly, project, mesh, project.SeepageBcs);
            foreach (var (n, h) in explicitOnly.Heads)
            {
                if (activeNodes.Contains(n))
                    input.Heads[n] = h;
            }
        }

        return input.Heads.Count >= 2 ? input : null;
    }

    /// <summary>对齐 TclSeepageSteadyWriter.BuildFreeBoundaryHeads，水位源为阶段 WaterReg。</summary>
    public static Dictionary<int, double> BuildFreeBoundaryHeads(
        TclSeepageSteadyWriter.Input input,
        IReadOnlyDictionary<long, RegionWater> waterReg)
    {
        ArgumentNullException.ThrowIfNull(input);
        waterReg ??= new Dictionary<long, RegionWater>();
        if (!waterReg.Values.Any(w => w.Level is not null || w.Line is { Count: >= 2 }))
            return new Dictionary<int, double>();

        var active = input.Cells.Select(c => c.Tag).ToHashSet();
        var allEdge = new Dictionary<(int A, int B), List<(int E, long Rid, bool On)>>();
        var edgeOwn = new Dictionary<(int A, int B), List<(int E, long Rid)>>();

        foreach (var (e, conn, rid) in input.Cells)
        {
            for (var k = 0; k < conn.Count; k++)
            {
                var a = conn[k];
                var b = conn[(k + 1) % conn.Count];
                var key = a < b ? (a, b) : (b, a);
                if (!allEdge.TryGetValue(key, out var all))
                    allEdge[key] = all = new List<(int, long, bool)>();
                all.Add((e, rid, active.Contains(e)));
                if (active.Contains(e))
                {
                    if (!edgeOwn.TryGetValue(key, out var list))
                        edgeOwn[key] = list = new List<(int, long)>();
                    list.Add((e, rid));
                }
            }
        }

        var bc = new Dictionary<int, double>();
        foreach (var (key, owners) in edgeOwn)
        {
            var others = allEdge[key];
            if (others.Count(o => o.On) > 1) continue; // 内边
            long? ridPick = null;
            foreach (var (_, rid2, on) in others)
            {
                if (on) continue;
                if (waterReg.TryGetValue(rid2, out var wOff)
                    && (wOff.Level is not null || wOff.Line is { Count: >= 2 }))
                {
                    ridPick = rid2;
                    break;
                }
            }
            ridPick ??= owners[0].Rid;
            if (ridPick is not long rid0 || !waterReg.TryGetValue(rid0, out var rw)) continue;
            if (rw.HeadAt(input.Points[key.A].X) is double h0)
                bc[key.A] = h0;
            if (rw.HeadAt(input.Points[key.B].X) is double h1)
                bc[key.B] = h1;
        }
        return bc;
    }

    /// <summary>
    /// 在已施加干重度的 LoadsFx/Fy 上叠加半耦合：湿区浮重度修正 + 区域水位孔压跳跃。
    /// seepHeads 非空时按渗流总水头判湿；否则用 waterReg（静水退化，无渗流场亦可）。
    /// </summary>
    public static void ApplyHalfCoupling(
        IReadOnlyDictionary<int, (double X, double Y)> points,
        IReadOnlyList<(int Tag, IReadOnlyList<int> Conn, long RegionId)> allCells,
        HashSet<int> activeElements,
        Dictionary<int, double> loadsFx,
        Dictionary<int, double> loadsFy,
        IReadOnlyDictionary<long, RegionWater> waterReg,
        IReadOnlyDictionary<int, double>? seepHeads,
        double thickness,
        double g)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(allCells);
        ArgumentNullException.ThrowIfNull(activeElements);
        ArgumentNullException.ThrowIfNull(loadsFx);
        ArgumentNullException.ThrowIfNull(loadsFy);
        waterReg ??= new Dictionary<long, RegionWater>();

        var activeCells = allCells.Where(c => activeElements.Contains(c.Tag)).ToList();
        foreach (var (_, conn, rid) in activeCells)
        {
            var pts = conn.Select(c => points[c]).ToList();
            var area = PolyArea(pts) * thickness;
            if (area <= 0) continue;
            var xc = pts.Average(p => p.X);
            var yc = pts.Average(p => p.Y);
            var wet = false;
            if (seepHeads is { Count: > 0 })
            {
                if (InterpHead(seepHeads, points, activeCells, xc, yc) is double hv && hv > yc)
                    wet = true;
            }
            else if (HeadOf(waterReg, rid, xc) is double wt && yc < wt)
            {
                wet = true;
            }

            if (!wet) continue;
            // fy_dry=ρ·A·gy；fy_wet=(ρ−ρw)·A·gy；gy=-g → 每节点 +ρw·A·g/n
            var dfy = RhoW * area * g / conn.Count;
            foreach (var c in conn)
                loadsFy[c] = loadsFy.GetValueOrDefault(c) + dfy;
        }

        ApplyWaterJumps(points, allCells, activeElements, loadsFx, loadsFy, waterReg, thickness);
    }

    /// <summary>对齐 model_template.water_jumps（区域水位差 → 边界一致节点力）。</summary>
    public static void ApplyWaterJumps(
        IReadOnlyDictionary<int, (double X, double Y)> points,
        IReadOnlyList<(int Tag, IReadOnlyList<int> Conn, long RegionId)> allCells,
        HashSet<int> activeElements,
        Dictionary<int, double> loadsFx,
        Dictionary<int, double> loadsFy,
        IReadOnlyDictionary<long, RegionWater> waterReg,
        double thickness)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(allCells);
        ArgumentNullException.ThrowIfNull(activeElements);
        ArgumentNullException.ThrowIfNull(loadsFx);
        ArgumentNullException.ThrowIfNull(loadsFy);
        waterReg ??= new Dictionary<long, RegionWater>();
        if (!waterReg.Values.Any(w => w.Level is not null || w.Line is { Count: >= 2 }))
            return;

        var cellMap = allCells.ToDictionary(c => c.Tag);
        var edgeCells = new Dictionary<(int A, int B), List<(int E, long Rid)>>();
        foreach (var (e, conn, rid) in allCells)
        {
            for (var k = 0; k < conn.Count; k++)
            {
                var a = conn[k];
                var b = conn[(k + 1) % conn.Count];
                var key = a < b ? (a, b) : (b, a);
                if (!edgeCells.TryGetValue(key, out var list))
                    edgeCells[key] = list = new List<(int, long)>();
                list.Add((e, rid));
            }
        }

        var seen = new HashSet<(int A, int B)>();
        foreach (var (e, conn, rid) in allCells)
        {
            if (!activeElements.Contains(e)) continue;
            var pts = conn.Select(c => points[c]).ToList();
            var sgn = PolyAreaSigned(pts) > 0 ? 1.0 : -1.0;
            for (var k = 0; k < conn.Count; k++)
            {
                var ca = conn[k];
                var cb = conn[(k + 1) % conn.Count];
                var key = ca < cb ? (ca, cb) : (cb, ca);
                if (!edgeCells.TryGetValue(key, out var owners)) continue;

                var oth = owners.Where(o => o.E != e).ToList();
                long? ridF = null;
                var bothActive = false;
                if (oth.Count > 0)
                {
                    var o = oth[0];
                    ridF = o.Rid;
                    bothActive = activeElements.Contains(o.E);
                    if (bothActive && o.E < e) continue; // 两侧激活：每边只算一次
                    if (bothActive && ridF == rid) continue;
                }
                else
                {
                    // 外边界：跳过（无对侧孔压差）
                    continue;
                }

                if (!seen.Add(key)) continue;

                var xa = points[ca].X; var ya = points[ca].Y;
                var xb = points[cb].X; var yb = points[cb].Y;
                var dx = xb - xa; var dy = yb - ya;
                var L = Math.Sqrt(dx * dx + dy * dy);
                if (L < 1e-18) continue;
                var nx = sgn * dy / L;
                var ny = -sgn * dx / L;
                var xm = 0.5 * (xa + xb);
                var ym = 0.5 * (ya + yb);

                var h1 = HeadOf(waterReg, rid, xm);
                var h2 = ridF is long r2 ? HeadOf(waterReg, r2, xm) : null;
                // 开挖侧（对侧未激活）：对侧孔压按干（总水头=面高程）
                if (!bothActive)
                    h2 = ym;
                if (h1 is null && h2 is null) continue;
                h1 ??= ym;
                h2 ??= ym;
                if (Math.Abs(h1.Value - h2.Value) < 1e-12) continue;

                var u1 = GammaW * Math.Max(0.0, h1.Value - ym);
                var u2 = GammaW * Math.Max(0.0, h2.Value - ym);
                var du = (u1 - u2) * thickness;
                var fx = du * nx * L * 0.5;
                var fy = du * ny * L * 0.5;
                loadsFx[ca] = loadsFx.GetValueOrDefault(ca) + fx;
                loadsFy[ca] = loadsFy.GetValueOrDefault(ca) + fy;
                loadsFx[cb] = loadsFx.GetValueOrDefault(cb) + fx;
                loadsFy[cb] = loadsFy.GetValueOrDefault(cb) + fy;
            }
        }
    }

    public static double? HeadOf(IReadOnlyDictionary<long, RegionWater> wreg, long rid, double x)
        => wreg.TryGetValue(rid, out var w) ? w.HeadAt(x) : null;

    /// <summary>
    /// 单个激活单元的浮力折减后体重度（N/m³，正值为重量密度）：浸水单元返回 −ρw·g，
    /// 干单元返回 0。体力法把该值直接加到单元 <c>b2</c> 上，替代节点力版
    /// <see cref="ApplyHalfCoupling"/> 里的“每节点 +ρw·A·g/n”。
    /// </summary>
    /// <param name="points">网格节点坐标。</param>
    /// <param name="conn">单元连接（逆时针）。</param>
    /// <param name="rid">单元所属区域。</param>
    /// <param name="seepHeads">本阶段渗流总水头；空则退回静水水位。</param>
    /// <param name="waterReg">区域水位。</param>
    /// <param name="activeCells">本阶段激活单元（渗流插值用整组激活单元建面）。</param>
    /// <param name="g">重力加速度。</param>
    /// <returns>体力修正量（N/m³），应叠加到自身体力 <c>−ρg</c> 上。</returns>
    /// <exception cref="ArgumentNullException">必需参数为空。</exception>
    public static double BuoyancyBodyAdjust(
        IReadOnlyDictionary<int, (double X, double Y)> points,
        IReadOnlyList<int> conn,
        long rid,
        IReadOnlyDictionary<int, double>? seepHeads,
        IReadOnlyDictionary<long, RegionWater> waterReg,
        IReadOnlyList<(int Tag, IReadOnlyList<int> Conn, long RegionId)> activeCells,
        double g)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(conn);
        ArgumentNullException.ThrowIfNull(waterReg);
        ArgumentNullException.ThrowIfNull(activeCells);
        if (conn.Count < 3) return 0.0;

        var xc = 0.0;
        var yc = 0.0;
        foreach (var c in conn)
        {
            if (!points.TryGetValue(c, out var p)) return 0.0;
            xc += p.X;
            yc += p.Y;
        }
        var inv = 1.0 / conn.Count;
        xc *= inv;
        yc *= inv;

        var wet = false;
        if (seepHeads is { Count: > 0 })
        {
            double? hv = null;
            if (conn.All(seepHeads.ContainsKey))
            {
                double sumH = 0.0;
                foreach (var c in conn) sumH += seepHeads[c];
                hv = sumH * inv;
            }
            else
            {
                hv = InterpHead(seepHeads, points, activeCells, xc, yc);
            }
            if (hv is double hVal && hVal > yc)
                wet = true;
        }
        else if (HeadOf(waterReg, rid, xc) is double wt && yc < wt)
        {
            wet = true;
        }

        // 干重 ρ·g 变成浮重 (ρ − ρw)·g → 体力 b2 = −ρg 需加上 +ρw·g（更不负 = 更轻）。
        return wet ? RhoW * g : 0.0;
    }

    public static double? InterpHead(
        IReadOnlyDictionary<int, double> seepHeads,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        IReadOnlyList<(int Tag, IReadOnlyList<int> Conn, long RegionId)> cells,
        double x, double y)
    {
        static bool TryTri(
            IReadOnlyDictionary<int, double> heads,
            IReadOnlyDictionary<int, (double X, double Y)> pts,
            int n0, int n1, int n2, double x, double y, out double val)
        {
            val = 0;
            var (x1, y1) = pts[n0];
            var (x2, y2) = pts[n1];
            var (x3, y3) = pts[n2];
            var den = (y2 - y3) * (x1 - x3) + (x3 - x2) * (y1 - y3);
            if (Math.Abs(den) < 1e-18) return false;
            var l1 = ((y2 - y3) * (x - x3) + (x3 - x2) * (y - y3)) / den;
            var l2 = ((y3 - y1) * (x - x3) + (x1 - x3) * (y - y3)) / den;
            var l3 = 1 - l1 - l2;
            if (l1 < -1e-8 || l2 < -1e-8 || l3 < -1e-8) return false;
            val = l1 * heads[n0] + l2 * heads[n1] + l3 * heads[n2];
            return true;
        }

        foreach (var (_, conn, _) in cells)
        {
            if (conn.Count < 3) continue;
            if (conn.Any(c => !seepHeads.ContainsKey(c) || !points.ContainsKey(c))) continue;
            if (conn.Count >= 4)
            {
                // 四边形两个子三角形都检查，避免忽略第 4 节点 conn[3]；若点落在对角线上取两三角形均值或任一命中
                var hit1 = TryTri(seepHeads, points, conn[0], conn[1], conn[2], x, y, out var v1);
                var hit2 = TryTri(seepHeads, points, conn[0], conn[2], conn[3], x, y, out var v2);
                if (hit1 && hit2)
                {
                    // 质心/对角线附近：四节点双线性平均更对称（尤其是矩形质心）
                    var hit3 = TryTri(seepHeads, points, conn[1], conn[2], conn[3], x, y, out var v3);
                    var hit4 = TryTri(seepHeads, points, conn[0], conn[1], conn[3], x, y, out var v4);
                    if (hit3 && hit4) return 0.25 * (v1 + v2 + v3 + v4);
                    return 0.5 * (v1 + v2);
                }
                if (hit1) return v1;
                if (hit2) return v2;
            }
            else if (TryTri(seepHeads, points, conn[0], conn[1], conn[2], x, y, out var v))
            {
                return v;
            }
        }

        double? best = null;
        var bestD = double.MaxValue;
        foreach (var (n, h) in seepHeads)
        {
            if (!points.TryGetValue(n, out var p)) continue;
            var d = (p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y);
            if (d < bestD) { bestD = d; best = h; }
        }
        return best;
    }

    public static double PolyArea(IReadOnlyList<(double X, double Y)> pts)
    {
        double a = 0;
        for (var i = 0; i < pts.Count; i++)
        {
            var (x0, y0) = pts[i];
            var (x1, y1) = pts[(i + 1) % pts.Count];
            a += x0 * y1 - x1 * y0;
        }
        return Math.Abs(a) * 0.5;
    }

    public static double PolyAreaSigned(IReadOnlyList<(double X, double Y)> pts)
    {
        double a = 0;
        for (var i = 0; i < pts.Count; i++)
        {
            var (x0, y0) = pts[i];
            var (x1, y1) = pts[(i + 1) % pts.Count];
            a += x0 * y1 - x1 * y0;
        }
        return 0.5 * a;
    }
}
