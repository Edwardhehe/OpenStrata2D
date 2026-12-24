using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using Geo2D.App.Models;
using Geo2D.App.Post;

namespace Geo2D.App.Services;

/// <summary>
/// 后处理 post.json 补全：塑性屈服（gp 第 6 列）、构件历史、阶段水位。
/// 云图/查询/塑性区/历史曲线读这些字段，不新增界面物理量。
/// </summary>
public static class PostResultFill
{
    /// <summary>
    /// 平面应变 Mohr-Coulomb 归一化屈服函数（拉为正）。
    /// f = [(σ1−σ3)/2 + ((σ1+σ3)/2) sinφ − c cosφ] / max(c cosφ, 1 Pa)；破坏时 ≈ 0，与 <see cref="GaussPoint.Yielded"/> 阈值 −1e−3 对齐。
    /// </summary>
    public static double McYield(double sxx, double syy, double sxy, double c, double phiDeg)
    {
        var (s1, s3) = PostService.Principal(sxx, syy, sxy);
        var phi = phiDeg * Math.PI / 180.0;
        var sp = Math.Sin(phi);
        var cp = Math.Cos(phi);
        var f = (s1 - s3) / 2.0 + (s1 + s3) / 2.0 * sp - c * cp;
        var den = Math.Max(Math.Abs(c * cp), 1.0);
        return f / den;
    }

    /// <summary>MC/HS 取粘聚力（Pa）与内摩擦角（°）；弹性与已移除的 Drucker-Prager 返回 false。</summary>
    public static bool TryCohesionPhi(MaterialModel m, out double c, out double phiDeg)
    {
        c = 0;
        phiDeg = 0;
        if (m is null) return false;
        if (TclDpStaticWriter.IsElastic(m)) return false;
        if (RemovedDruckerPrager.IsType(m.Type)) return false;
        if (HardeningSoilProps.IsHs(m.Type))
        {
            var arr = HardeningSoilProps.Props16(m);
            c = arr.Length > 4 ? arr[4] : m.C ?? 0;
            phiDeg = arr.Length > 5 ? arr[5] : m.Phi ?? 0;
            return true;
        }
        if (TclDpStaticWriter.IsDpOrMc(m))
        {
            c = m.C ?? 0;
            phiDeg = m.Phi ?? 30;
            return true;
        }
        return false;
    }

    /// <summary>
    /// 塑性文件：<c>etag g sxx syy sxy I1 ns</c> → 单元平均 I1、‖s‖。
    /// </summary>
    public static Dictionary<int, (double I1, double Ns)> ParsePlastic(string path)
    {
        var sum = new Dictionary<int, (double I1, double Ns, int N)>();
        if (!File.Exists(path)) return new Dictionary<int, (double, double)>();
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            string[] parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 7) continue;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var tag)) continue;
            if (!double.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var i1) || !double.IsFinite(i1)) continue;
            if (!double.TryParse(parts[6], NumberStyles.Float, CultureInfo.InvariantCulture, out var ns) || !double.IsFinite(ns)) continue;
            if (sum.TryGetValue(tag, out var acc))
                sum[tag] = (acc.I1 + i1, acc.Ns + ns, acc.N + 1);
            else
                sum[tag] = (i1, ns, 1);
        }
        var d = new Dictionary<int, (double I1, double Ns)>();
        foreach (var (tag, acc) in sum)
        {
            var n = Math.Max(acc.N, 1);
            d[tag] = (acc.I1 / n, acc.Ns / n);
        }
        return d;
    }

    /// <summary>
    /// 单元屈服：摩尔-库仑与硬化土用应力和 c、φ。弹性与已移除的 Drucker-Prager 不写入，高斯点屈服列为 null。
    /// </summary>
    public static Dictionary<int, double?> YieldMap(
        ProjectData project,
        IEnumerable<(int Tag, long RegionId)> cells,
        IReadOnlyDictionary<int, (double Sxx, double Syy, double Sxy)> stress,
        IReadOnlyDictionary<int, (double I1, double Ns)>? dpState = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(stress);

        var mats = project.Materials.ToDictionary(m => m.Id);
        var regions = project.Regions.ToDictionary(r => r.Id);
        var map = new Dictionary<int, double?>();
        foreach (var (tag, rid) in cells)
        {
            if (!stress.TryGetValue(tag, out var s)) continue;
            if (!regions.TryGetValue(rid, out var reg) || reg.MaterialId is not long mid)
                continue;
            if (!mats.TryGetValue(mid, out var mat)) continue;
            if (TclDpStaticWriter.IsElastic(mat)) continue;

            var i1 = 0.0;
            var ns = 0.0;
            if (dpState != null && dpState.TryGetValue(tag, out var st))
            {
                i1 = st.I1;
                ns = st.Ns;
            }
            if (YieldAt(mat, s.Sxx, s.Syy, s.Sxy, i1, ns) is double y)
                map[tag] = y;
        }
        return map;
    }

    /// <summary>
    /// 单个积分点的屈服指示。弹性或已移除的 Drucker-Prager 为 null。
    /// 摩尔-库仑与硬化土用应力和 c、φ。
    /// </summary>
    public static double? YieldAt(
        MaterialModel? mat, double sxx, double syy, double sxy, double i1 = 0, double ns = 0)
    {
        if (mat is null || TclDpStaticWriter.IsElastic(mat)) return null;
        if (RemovedDruckerPrager.IsType(mat.Type)) return null;
        if (TryCohesionPhi(mat, out var c, out var phi))
            return McYield(sxx, syy, sxy, c, phi);
        return null;
    }

    /// <summary>塑性文件一行：<c>etag g sxx syy sxy I1 ns</c>。</summary>
    public readonly record struct PlasticGp(
        int Tag, int G, double Sxx, double Syy, double Sxy, double I1, double Ns);

    /// <summary>读出每个积分点，不在单元内平均。摩尔-库仑塑性区按这些应力逐点判断。</summary>
    public static List<PlasticGp> ParsePlasticPoints(string path)
    {
        var list = new List<PlasticGp>();
        if (!File.Exists(path)) return list;
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 7) continue;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var tag)) continue;
            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var g)) continue;
            if (!double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var sxx) || !double.IsFinite(sxx)) continue;
            if (!double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var syy) || !double.IsFinite(syy)) continue;
            if (!double.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var sxy) || !double.IsFinite(sxy)) continue;
            if (!double.TryParse(parts[5], NumberStyles.Float, CultureInfo.InvariantCulture, out var i1) || !double.IsFinite(i1)) continue;
            if (!double.TryParse(parts[6], NumberStyles.Float, CultureInfo.InvariantCulture, out var ns) || !double.IsFinite(ns)) continue;
            list.Add(new PlasticGp(tag, g, sxx, syy, sxy, i1, ns));
        }
        return list;
    }

    /// <summary>
    /// 四节点单元 2×2 高斯点（OpenSees quad：ξ,η = ±1/√3，顺序 (−,−)(+,−)(+,+)(−,+)）。
    /// 节点为逆时针，第 1 点对应 ξ=η=−1。
    /// </summary>
    public static (double X, double Y)[] QuadGaussLocations(
        IReadOnlyList<int> conn,
        IReadOnlyDictionary<int, (double X, double Y)> points)
    {
        ArgumentNullException.ThrowIfNull(conn);
        ArgumentNullException.ThrowIfNull(points);
        var xy = new (double X, double Y)[4];
        for (var i = 0; i < 4; i++)
        {
            if (!points.TryGetValue(conn[i], out xy[i]))
                return new[] { (0.0, 0.0), (0.0, 0.0), (0.0, 0.0), (0.0, 0.0) };
        }
        var a = 1.0 / Math.Sqrt(3.0);
        (double Xi, double Eta)[] nat =
        {
            (-a, -a), (a, -a), (a, a), (-a, a),
        };
        var loc = new (double X, double Y)[4];
        for (var k = 0; k < 4; k++)
        {
            var (xi, eta) = nat[k];
            var n0 = 0.25 * (1 - xi) * (1 - eta);
            var n1 = 0.25 * (1 + xi) * (1 - eta);
            var n2 = 0.25 * (1 + xi) * (1 + eta);
            var n3 = 0.25 * (1 - xi) * (1 + eta);
            loc[k] = (
                n0 * xy[0].X + n1 * xy[1].X + n2 * xy[2].X + n3 * xy[3].X,
                n0 * xy[0].Y + n1 * xy[1].Y + n2 * xy[2].Y + n3 * xy[3].Y);
        }
        return loc;
    }

    /// <summary>
    /// 拼 post.json 的 gp。有塑性文件时按积分点写摩尔-库仑/DP 屈服；没有则退回单元平均应力的一个形心点。
    /// </summary>
    public static JsonObject BuildSoilGp(
        ProjectData project,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        IEnumerable<(int Tag, IReadOnlyList<int> Conn, long RegionId)> cells,
        IReadOnlyDictionary<int, (double Sxx, double Syy, double Sxy)> stress,
        IReadOnlyList<PlasticGp>? plastic)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(stress);

        var mats = project.Materials.ToDictionary(m => m.Id);
        var regions = project.Regions.ToDictionary(r => r.Id);
        var byTag = new Dictionary<int, List<PlasticGp>>();
        if (plastic != null)
        {
            foreach (var p in plastic)
            {
                if (!byTag.TryGetValue(p.Tag, out var list))
                    byTag[p.Tag] = list = new List<PlasticGp>();
                list.Add(p);
            }
            foreach (var list in byTag.Values)
                list.Sort((a, b) => a.G.CompareTo(b.G));
        }

        (double X, double Y)[]? quad = null;
        var gp = new JsonObject();
        foreach (var (tag, conn, rid) in cells.OrderBy(c => c.Tag))
        {
            MaterialModel? mat = null;
            if (regions.TryGetValue(rid, out var reg) && reg.MaterialId is long mid)
                mats.TryGetValue(mid, out mat);

            if (byTag.TryGetValue(tag, out var pts) && pts.Count > 0)
            {
                quad = conn.Count >= 4 ? QuadGaussLocations(conn, points) : null;
                var (cx, cy) = PostJsonHelpers.CellCentroid(conn, points);
                var arr = new JsonArray();
                foreach (var p in pts)
                {
                    var loc = cx;
                    var loy = cy;
                    if (quad != null && p.G >= 1 && p.G <= 4)
                        (loc, loy) = quad[p.G - 1];
                    var yld = YieldAt(mat, p.Sxx, p.Syy, p.Sxy, p.I1, p.Ns);
                    arr.Add(PostJsonHelpers.GpPoint(loc, loy, p.Sxx, p.Syy, p.Sxy, yld));
                }
                gp[tag.ToString(CultureInfo.InvariantCulture)] = arr;
            }
            else if (stress.TryGetValue(tag, out var s))
            {
                var (cx, cy) = PostJsonHelpers.CellCentroid(conn, points);
                var yld = YieldAt(mat, s.Sxx, s.Syy, s.Sxy);
                gp[tag.ToString(CultureInfo.InvariantCulture)] = PostJsonHelpers.GpListAt(cx, cy, s.Sxx, s.Syy, s.Sxy, yld);
            }
        }
        return gp;
    }

    /// <summary>阶段目标上的分区水位（非干才写，供孔压/总应力云图）。</summary>
    public static JsonObject? WaterObject(IReadOnlyDictionary<long, RegionWater> waterReg)
    {
        ArgumentNullException.ThrowIfNull(waterReg);
        var o = new JsonObject();
        foreach (var (rid, w) in waterReg.OrderBy(kv => kv.Key))
        {
            if (w.IsDry) continue;
            var wo = new JsonObject();
            if (w.Level is double lv)
                wo["level"] = JsonValue.Create(lv);
            if (w.Line is { Count: >= 2 } line)
            {
                var arr = new JsonArray();
                foreach (var (x, y) in line)
                    arr.Add(new JsonArray(JsonValue.Create(x), JsonValue.Create(y)));
                wo["line"] = arr;
            }
            if (wo.Count > 0)
                o[rid.ToString(CultureInfo.InvariantCulture)] = wo;
        }
        return o.Count > 0 ? o : null;
    }

    /// <summary>有水位时挂到 target.water。</summary>
    public static void AttachWater(JsonObject target, IReadOnlyDictionary<long, RegionWater>? waterReg)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (waterReg is null) return;
        var w = WaterObject(waterReg);
        if (w != null) target["water"] = w;
    }

    /// <summary>
    /// 静力求解：全部构件写入 structs（有 plan 时含 post_elements）。
    /// </summary>
    public static JsonArray StructsForStatic(
        ProjectData project,
        TclStructElems.Plan? plan,
        IReadOnlyDictionary<int, double[]>? forces,
        IReadOnlyDictionary<int, (double X, double Y)> points)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (project.StructMembers.Count == 0) return new JsonArray();
        return StagedCsharpSolve.ActiveStructHeaders(
            project, project.StructMembers.Select(m => m.Id), plan, forces, points);
    }

    /// <summary>
    /// history.members：轴力范围、|M|max、墙/桩顶位移、最大水平位移。
    /// N/M 与 <see cref="MemberElement.AtI"/> / AtJ 同号（拉为正）。
    /// </summary>
    public static JsonObject HistoryMembers(
        JsonArray structs,
        IReadOnlyDictionary<int, (double Ux, double Uy)> disp)
    {
        ArgumentNullException.ThrowIfNull(structs);
        ArgumentNullException.ThrowIfNull(disp);
        var members = new JsonObject();
        foreach (var node in structs)
        {
            if (node is not JsonObject o) continue;
            var id = AsLong(o["id"]);
            if (id == 0) continue;
            var name = o["name"]?.GetValue<string>() ?? "";
            var type = o["type"]?.GetValue<string>() ?? "";
            double nMin = 0, nMax = 0, mAbs = 0;
            var anyN = false;
            int? headNode = null;
            var headY = double.NegativeInfinity;
            double? maxUx = null;

            if (o["post_elements"] is JsonArray pe)
            {
                foreach (var e in pe)
                {
                    if (e is not JsonObject el) continue;
                    var loc = Locals(el["local"]);
                    var (n1, n2, m1, m2) = EndForces(loc);
                    if (!anyN)
                    {
                        nMin = Math.Min(n1, n2);
                        nMax = Math.Max(n1, n2);
                        anyN = true;
                    }
                    else
                    {
                        nMin = Math.Min(nMin, Math.Min(n1, n2));
                        nMax = Math.Max(nMax, Math.Max(n1, n2));
                    }
                    mAbs = Math.Max(mAbs, Math.Max(Math.Abs(m1), Math.Abs(m2)));

                    ConsiderEnd(AsInt(el["i"]), AsDouble(el["yi"]));
                    ConsiderEnd(AsInt(el["j"]), AsDouble(el["yj"]));
                }
            }

            var rec = new JsonObject
            {
                ["name"] = name,
                ["type"] = type,
                ["N_min"] = JsonValue.Create(nMin),
                ["N_max"] = JsonValue.Create(nMax),
                ["M_absmax"] = JsonValue.Create(mAbs),
            };
            if (headNode is int hn && TryDisp(disp, hn, out var hu))
            {
                rec["head_ux"] = JsonValue.Create(hu.Ux);
                rec["head_uy"] = JsonValue.Create(hu.Uy);
            }
            if (maxUx is double mx)
                rec["max_ux"] = JsonValue.Create(mx);
            members[id.ToString(CultureInfo.InvariantCulture)] = rec;

            void ConsiderEnd(int nid, double y)
            {
                if (nid == 0) return;
                if (TryDisp(disp, nid, out var u))
                {
                    if (maxUx is null || Math.Abs(u.Ux) > Math.Abs(maxUx.Value))
                        maxUx = u.Ux;
                }
                if (y >= headY)
                {
                    headY = y;
                    headNode = nid;
                }
            }
        }
        return members;
    }

    /// <summary>单阶段 history 条目（points 暂空：工程无独立监测点表）。</summary>
    public static JsonObject HistoryStage(
        int index,
        int seq,
        string name,
        int nActive,
        IReadOnlyDictionary<int, (double Ux, double Uy)> disp,
        JsonArray structs)
    {
        ArgumentNullException.ThrowIfNull(disp);
        ArgumentNullException.ThrowIfNull(structs);
        var maxU = disp.Values
            .Select(d => Math.Sqrt(d.Ux * d.Ux + d.Uy * d.Uy))
            .DefaultIfEmpty(0)
            .Max();
        return new JsonObject
        {
            ["index"] = index,
            ["seq"] = seq,
            ["name"] = name,
            ["points"] = new JsonObject(),
            ["members"] = HistoryMembers(structs, disp),
            ["max_disp"] = JsonValue.Create(maxU),
            ["n_active"] = nActive,
        };
    }

    /// <summary>
    /// 孪生/GEN 节点位移：先自身；孪生分量为 0 时再落到土体节点
    /// （equalDOF 未写入或该步未收敛时孪生 recorder 常为 0）。
    /// </summary>
    public static bool TryDisp(
        IReadOnlyDictionary<int, (double Ux, double Uy)> disp,
        int nid,
        out (double Ux, double Uy) u)
    {
        var has = disp.TryGetValue(nid, out u);
        if (nid >= TclStructElems.StructNodeBase && nid < TclStructElems.GenNodeBase)
        {
            var soil = nid - TclStructElems.StructNodeBase;
            if (disp.TryGetValue(soil, out var us))
            {
                if (!has || (u.Ux == 0 && u.Uy == 0 && (us.Ux != 0 || us.Uy != 0)))
                {
                    u = us;
                    return true;
                }
            }
        }
        return has;
    }

    private static (double N1, double N2, double M1, double M2) EndForces(double[] loc)
    {
        if (loc.Length >= 6)
            return (-loc[0], loc[3], -loc[2], loc[5]);
        if (loc.Length >= 2)
            return (-loc[0], loc[1], 0, 0);
        if (loc.Length == 1)
            return (-loc[0], -loc[0], 0, 0);
        return (0, 0, 0, 0);
    }

    private static double[] Locals(JsonNode? n)
    {
        if (n is not JsonArray a) return Array.Empty<double>();
        var xs = new double[a.Count];
        for (var i = 0; i < a.Count; i++)
            xs[i] = AsDouble(a[i]);
        return xs;
    }

    private static long AsLong(JsonNode? n)
    {
        if (n is JsonValue v)
        {
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<double>(out var d)) return (long)d;
        }
        return 0;
    }

    private static int AsInt(JsonNode? n) => (int)AsLong(n);

    private static double AsDouble(JsonNode? n)
    {
        if (n is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<long>(out var l)) return l;
        }
        return 0;
    }
}
