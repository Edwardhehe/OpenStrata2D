using System.Globalization;
using System.Text;

namespace Geo2D.App.Services;

/// <summary>
/// 施工阶段初始地应力。土体能写入初始应力时用 K0：σv 为上覆有效土重，σh = K0·σv，剪应力 0。
/// 水平地面这份应力已与自重平衡，位移保持为 0。地面倾斜时仍写入 K0，再把不平衡力逐步加上（NilStep）。
/// 弹性写不进初始应力，改为重力加载。
/// </summary>
public static class TclGeostatic
{
    /// <summary>Tcl 日志里的方法标记。</summary>
    public const string Banner = "GEOSTATIC";

    public enum Kind
    {
        /// <summary>初始阶段直接加自重，位移保留。</summary>
        None,
        /// <summary>写入 K0 应力，这一步的位移不进入后续阶段。</summary>
        K0,
        /// <summary>自重分析，后续阶段位移减去这一步。</summary>
        Gravity,
    }

    /// <summary>
    /// 第 0 步是否按初应力步处理接触摩擦。K0、重力，以及初始方法「无」都算。
    /// 勾选忽略摩擦时这一步不建接触，左右土继续平动捆绑。
    /// </summary>
    public static bool IsContactInitialStep(Kind kind) =>
        kind is Kind.K0 or Kind.Gravity or Kind.None;

    /// <summary>用户选择与实际采用的方法。回退原因：material、slope，或空。</summary>
    public sealed class Choice
    {
        public Kind Requested { get; init; }
        public Kind Effective { get; init; }
        public string Fallback { get; init; } = "";

        /// <summary>斜坡上的 K0：应力照写，阶段 0 把重力与已提交内力的差逐步加上。</summary>
        public bool NilStep { get; init; }

        /// <summary>写入 post.json 的名字。</summary>
        public string TclName => Effective switch
        {
            Kind.K0 => "k0",
            Kind.Gravity => "gravity",
            _ => "none",
        };
    }

    /// <summary>压缩为正的单元应力。写进结果文件时改为 OpenSees 拉正；硬化土材料行仍用此符号。</summary>
    public readonly record struct CellStress(double Sxx, double Syy, double Szz, double Sxy);

    /// <summary>解析 init_method。空与未知按 k0（与工程默认一致）。</summary>
    public static Kind Parse(string? method)
    {
        var t = (method ?? "").Trim();
        if (t.Equals("gravity", StringComparison.OrdinalIgnoreCase)) return Kind.Gravity;
        if (t.Equals("none", StringComparison.OrdinalIgnoreCase)) return Kind.None;
        return Kind.K0;
    }

    /// <summary>
    /// 用户选了 K0，但土体写不进初始应力时改重力加载。
    /// 地面不水平时仍用 K0，并由 <see cref="Choice.NilStep"/> 把不平衡力逐步加上。
    /// </summary>
    public static Choice Resolve(string? requestedMethod, bool soilsSupportK0, bool surfaceLevel)
    {
        var requested = Parse(requestedMethod);
        if (requested != Kind.K0)
            return new Choice { Requested = requested, Effective = requested };
        if (!soilsSupportK0)
            return new Choice { Requested = requested, Effective = Kind.Gravity, Fallback = "material" };
        if (!surfaceLevel)
            return new Choice { Requested = requested, Effective = Kind.K0, Fallback = "slope", NilStep = true };
        return new Choice { Requested = requested, Effective = Kind.K0 };
    }

    /// <summary>
    /// 地表是否水平。按 x 分列取每列最高节点，高差超过模型高度的 0.2%（至少 0.1 mm）视为倾斜。
    /// </summary>
    public static bool SurfaceIsLevel(IReadOnlyDictionary<int, (double X, double Y)> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (points.Count == 0) return true;
        var ys = points.Values.Select(p => p.Y).ToList();
        var height = ys.Max() - ys.Min();
        var tol = Math.Max(1e-4, 0.002 * Math.Max(height, 1.0));
        var x0 = points.Values.Min(p => p.X);
        var span = Math.Max(points.Values.Max(p => p.X) - x0, 1.0);
        var binW = Math.Max(span / 40.0, 1e-6);
        var tops = new Dictionary<long, double>();
        foreach (var p in points.Values)
        {
            var key = (long)Math.Round((p.X - x0) / binW);
            if (!tops.TryGetValue(key, out var y) || p.Y > y)
                tops[key] = p.Y;
        }
        if (tops.Count <= 1) return true;
        return tops.Values.Max() - tops.Values.Min() <= tol;
    }

    /// <summary>K0：手填优先；否则有 φ 用 Jaky，再否则用 ν/(1−ν)。</summary>
    public static double ResolveK0(double? userK0, double? phiDeg, double? nu)
    {
        if (userK0 is >= 0) return userK0.Value;
        if (phiDeg is double phi)
            return HardeningSoilProps.JakyK0nc(phi);
        if (nu is double n && n < 0.5)
            return n / (1.0 - n);
        return 0.5;
    }

    /// <summary>
    /// 各单元形心处的 K0 应力（压缩为正）。σv 为该点以上土柱的有效重度积分；水位以下用浮重度。
    /// 有 c、φ 时把 σh 削到摩尔-库仑屈服面内。
    /// </summary>
    public static Dictionary<int, CellStress> StressByElement(
        IReadOnlyList<(int Tag, IReadOnlyList<int> Conn, long RegionId)> cells,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        Func<long, double, (double Rho, double K0, double C, double PhiDeg, double? WaterY)> soilAt,
        double g)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(soilAt);
        var field = new Dictionary<int, CellStress>();
        foreach (var (tag, conn, rid) in cells)
        {
            var (cx, cy) = Centroid(conn, points);
            var sigV = ColumnEffective(cx, cy, cells, points, soilAt, g);
            var soil = soilAt(rid, cx);
            var sigH = soil.K0 * sigV;
            ClipHorizontal(ref sigH, sigV, soil.C, soil.PhiDeg);
            field[tag] = new CellStress(sigH, sigV, sigH, 0.0);
        }
        return field;
    }

    /// <summary>拉正约定（真摩尔-库仑、弹性）：压缩改为负。</summary>
    public static (double Sxx, double Syy, double Szz, double Sxy) TensionPositive(CellStress s) =>
        (-s.Sxx, -s.Syy, -s.Szz, -s.Sxy);

    /// <summary>阶段 0 位移文件全 0，并记下形成节点力用的单元力。</summary>
    public static void EmitClearDisp(StringBuilder sb, string dispFile, string stressFile,
        IReadOnlyDictionary<int, (double Sxx, double Syy, double Sxy)> stress)
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(stress);
        sb.AppendLine("foreach e [getEleTags] { if {![catch {set _tf [eleForce $e]}]} { set _k0f($e) $_tf } }");
        sb.AppendLine($"set fp [open \"{dispFile}\" w]");
        sb.AppendLine("foreach n [getNodeTags] { puts $fp \"$n 0.0 0.0\" }");
        sb.AppendLine("close $fp");
        sb.AppendLine("puts DISP_FILE_OK");
        sb.AppendLine($"set fs [open \"{stressFile}\" w]");
        foreach (var (etag, s) in stress.OrderBy(kv => kv.Key))
        {
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
                $"puts $fs \"{etag} {s.Sxx:G8} {s.Syy:G8} {s.Sxy:G8}\""));
        }
        sb.AppendLine("close $fs");
        sb.AppendLine("puts STRESS_FILE_OK");
        sb.AppendLine("reset");
        sb.AppendLine("puts {K0_PRESCRIBED}");
    }

    private static (double X, double Y) Centroid(
        IReadOnlyList<int> conn, IReadOnlyDictionary<int, (double X, double Y)> points)
    {
        double x = 0, y = 0;
        foreach (var n in conn)
        {
            var p = points[n];
            x += p.X;
            y += p.Y;
        }
        var inv = 1.0 / conn.Count;
        return (x * inv, y * inv);
    }

    /// <summary>点 (x,y) 以上土柱的有效竖向应力。</summary>
    private static double ColumnEffective(
        double x, double y,
        IReadOnlyList<(int Tag, IReadOnlyList<int> Conn, long RegionId)> cells,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        Func<long, double, (double Rho, double K0, double C, double PhiDeg, double? WaterY)> soilAt,
        double g)
    {
        double sig = 0;
        foreach (var (_, conn, rid) in cells)
        {
            var poly = conn.Select(n => points[n]).ToList();
            foreach (var (y0, y1) in SegmentsAbove(poly, x, y))
            {
                var soil = soilAt(rid, x);
                sig += EffectiveWeight(y0, y1, soil.Rho, soil.WaterY, g);
            }
        }
        return sig;
    }

    private static double EffectiveWeight(double y0, double y1, double rho, double? waterY, double g)
    {
        if (y1 < y0) (y0, y1) = (y1, y0);
        if (waterY is not double wy)
            return rho * g * (y1 - y0);
        var buoyant = Math.Max(rho - StagedSeepageCoupling.RhoW, 0.0);
        double acc = 0;
        if (y1 > wy)
            acc += rho * g * (y1 - Math.Max(y0, wy));
        if (y0 < wy)
            acc += buoyant * g * (Math.Min(y1, wy) - y0);
        return acc;
    }

    /// <summary>竖直线 x 与多边形相交、且位于 y 之上的内部段。</summary>
    private static List<(double Y0, double Y1)> SegmentsAbove(
        IReadOnlyList<(double X, double Y)> poly, double x, double y)
    {
        var hits = new List<double>();
        var n = poly.Count;
        for (var i = 0; i < n; i++)
        {
            var a = poly[i];
            var b = poly[(i + 1) % n];
            if (Math.Abs(b.X - a.X) < 1e-12) continue;
            // 半开区间：共享竖缝只被一侧单元计入，避免上覆积分加倍。
            var straddles = (a.X <= x && x < b.X) || (b.X <= x && x < a.X);
            if (!straddles) continue;
            var t = (x - a.X) / (b.X - a.X);
            hits.Add(a.Y + t * (b.Y - a.Y));
        }
        hits.Sort();
        var uniq = new List<double>();
        foreach (var h in hits)
        {
            if (uniq.Count == 0 || Math.Abs(h - uniq[^1]) > 1e-8)
                uniq.Add(h);
        }
        var segs = new List<(double, double)>();
        for (var i = 0; i + 1 < uniq.Count; i += 2)
        {
            var lo = uniq[i];
            var hi = uniq[i + 1];
            var bot = Math.Max(lo, y);
            if (hi > bot + 1e-12)
                segs.Add((bot, hi));
        }
        return segs;
    }

    /// <summary>σh 超出摩尔-库仑时削到主动或被动极限。c、φ 都无效则不动。</summary>
    public static void ClipHorizontal(ref double sigH, double sigV, double c, double phiDeg)
    {
        if (sigV <= 0 || (c <= 0 && phiDeg <= 0)) return;
        var phi = phiDeg * Math.PI / 180.0;
        var s = Math.Sin(phi);
        if (s >= 0.999) return;
        var co = Math.Cos(phi);
        var ka = (1.0 - s) / (1.0 + s);
        var kp = (1.0 + s) / (1.0 - s);
        var sigA = sigV * ka - 2.0 * c * co / (1.0 + s);
        var sigP = sigV * kp + 2.0 * c * co / (1.0 - s);
        if (sigH < sigA) sigH = Math.Max(sigA, 0.0);
        else if (sigH > sigP) sigH = sigP;
    }
}
