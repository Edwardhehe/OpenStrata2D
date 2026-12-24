using System.Globalization;

namespace Geo2D.App.Geometry;

/// <summary>二维向量 / 点（纯数学，无 UI 依赖）。</summary>
public readonly record struct V2(double X, double Y)
{
    public static V2 operator +(V2 a, V2 b) => new(a.X + b.X, a.Y + b.Y);
    public static V2 operator -(V2 a, V2 b) => new(a.X - b.X, a.Y - b.Y);
    public static V2 operator *(V2 a, double s) => new(a.X * s, a.Y * s);
    public static V2 operator *(double s, V2 a) => new(a.X * s, a.Y * s);
    public double Dot(V2 b) => X * b.X + Y * b.Y;
    public double Cross(V2 b) => X * b.Y - Y * b.X;
    public double Len => Math.Sqrt(X * X + Y * Y);
    public double Dist(V2 b) => (this - b).Len;
    public V2 Unit => Len < 1e-300 ? new V2(0, 0) : this * (1.0 / Len);
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"({X:G6},{Y:G6})");
}

/// <summary>
/// 曲线段：直线 A→B，或圆心 C 的劣弧 A→B（|扫角| &lt; 180°，方向取短弧）。与 geo_edges 一一对应。
/// 参数 t∈[0,1]：直线按长度线性，圆弧按角度线性。
/// </summary>
public sealed record Curve(V2 A, V2 B, V2? C = null)
{
    public bool IsArc => C.HasValue;
    public double R => IsArc ? A.Dist(C!.Value) : 0;
    public double T0 => IsArc ? Math.Atan2(A.Y - C!.Value.Y, A.X - C.Value.X) : 0;
    /// <summary>圆弧扫角（-π, π）。</summary>
    public double Sweep
    {
        get
        {
            if (!IsArc) return 0;
            var c = C!.Value;
            return Geom.Wrap(Math.Atan2(B.Y - c.Y, B.X - c.X) - T0);
        }
    }
    public double Length => IsArc ? Math.Abs(Sweep) * R : A.Dist(B);

    public V2 At(double t)
    {
        if (!IsArc) return A + (B - A) * t;
        if (t <= 0) return A;
        if (t >= 1) return B;
        var c = C!.Value; var a = T0 + Sweep * t;
        return new V2(c.X + R * Math.Cos(a), c.Y + R * Math.Sin(a));
    }
    public V2 Mid => At(0.5);

    /// <summary>点 p 的参数（不截断；圆弧上点按角度换算，弧外点可能 &lt;0 或 &gt;1）。</summary>
    public double ParamOf(V2 p)
    {
        if (!IsArc)
        {
            var d = B - A; var l2 = d.Dot(d);
            return l2 < 1e-300 ? 0 : (p - A).Dot(d) / l2;
        }
        var c = C!.Value; var sw = Sweep;
        if (Math.Abs(sw) < 1e-15) return 0;
        var rel = Geom.Wrap(Math.Atan2(p.Y - c.Y, p.X - c.X) - T0);
        // 让参数落在以弧中点为中心的 (-π,π] 范围，避免弧外点被映射到错误一侧
        var relMid = Geom.Wrap(rel - sw / 2) + sw / 2;
        return relMid / sw;
    }

    /// <summary>最近点参数（截断到 [0,1]）与距离。</summary>
    public (double T, double Dist) Project(V2 p)
    {
        var t = Math.Clamp(ParamOf(p), 0, 1);
        var d = At(t).Dist(p);
        var da = A.Dist(p); var db = B.Dist(p);
        if (da < d) { t = 0; d = da; }
        if (db < d) { t = 1; d = db; }
        return (t, d);
    }

    public Curve Sub(double t0, double t1) => new(At(t0), At(t1), C);
    public (Curve, Curve) Split(double t) => (Sub(0, t), Sub(t, 1));
    public Curve Move(V2 d) => new(A + d, B + d, C.HasValue ? C.Value + d : null);
    public Curve Reverse() => new(B, A, C);

    public List<V2> Tessellate(int nArc = 24)
    {
        if (!IsArc) return new() { A, B };
        var n = Math.Max(2, (int)Math.Ceiling(nArc * Math.Abs(Sweep) / Math.PI));
        var l = new List<V2>(n + 1);
        for (int k = 0; k <= n; k++) l.Add(At((double)k / n));
        return l;
    }
}

public enum SnapKind { None, End, Mid, Intersection, Center, Grid, Nearest }

[Flags]
public enum SnapModes { None = 0, End = 1, Mid = 2, Intersection = 4, Grid = 8, Center = 16, Nearest = 32, All = 63 }

/// <summary>几何运算：交点、打断、延伸、修剪、圆弧构造、坐标解析、捕捉。全部纯函数，可单元测试。</summary>
public static class Geom
{
    public const double Eps = 1e-9;
    /// <summary>单段圆弧最大扫角（内核要求 &lt;180°，这里取 ≤90° 以利剖分）。</summary>
    public const double MaxArcSweep = Math.PI / 2 + 1e-9;

    public static double Wrap(double a)
    {
        if (!double.IsFinite(a)) return 0;
        var r = Math.IEEERemainder(a, 2 * Math.PI);
        if (r <= -Math.PI) r += 2 * Math.PI;
        else if (r > Math.PI) r -= 2 * Math.PI;
        return r;
    }

    private static double WrapPositive(double a, double minPos = 0.0)
    {
        if (!double.IsFinite(a)) return 2 * Math.PI;
        const double twoPi = 2 * Math.PI;
        var r = a % twoPi;
        if (r <= minPos) r += twoPi;
        return r;
    }

    // ------------------------------------------------------------------ 交点
    /// <summary>两曲线交点（含端点接触），返回 (ta, tb, 点)。共线重叠不计交点。</summary>
    public static List<(double Ta, double Tb, V2 P)> Intersect(Curve a, Curve b, double tol = 1e-9)
    {
        var res = new List<(double, double, V2)>();
        foreach (var p in IntersectCarriers(a, b))
        {
            var ta = a.ParamOf(p); var tb = b.ParamOf(p);
            var sa = tol / Math.Max(a.Length, 1e-300); var sb = tol / Math.Max(b.Length, 1e-300);
            if (ta < -sa - 1e-12 || ta > 1 + sa + 1e-12 || tb < -sb - 1e-12 || tb > 1 + sb + 1e-12) continue;
            ta = Math.Clamp(ta, 0, 1); tb = Math.Clamp(tb, 0, 1);
            if (res.Any(r => r.Item3.Dist(p) < tol * 10)) continue;
            res.Add((ta, tb, p));
        }
        return res;
    }

    /// <summary>承载几何（无限直线 / 整圆）的交点。</summary>
    public static List<V2> IntersectCarriers(Curve a, Curve b)
    {
        if (!a.IsArc && !b.IsArc) return LineLine(a.A, a.B, b.A, b.B) is V2 p ? new() { p } : new();
        if (a.IsArc && b.IsArc) return CircleCircle(a.C!.Value, a.R, b.C!.Value, b.R);
        var (l, c) = a.IsArc ? (b, a) : (a, b);
        return LineCircle(l.A, l.B, c.C!.Value, c.R);
    }

    public static V2? LineLine(V2 p1, V2 p2, V2 q1, V2 q2)
    {
        var r = p2 - p1; var s = q2 - q1;
        var den = r.Cross(s);
        if (Math.Abs(den) < 1e-14 * Math.Max(1, r.Len * s.Len)) return null;
        var t = (q1 - p1).Cross(s) / den;
        return p1 + r * t;
    }

    public static List<V2> LineCircle(V2 p1, V2 p2, V2 c, double rad)
    {
        var d = p2 - p1; var f = p1 - c;
        double A = d.Dot(d), B = 2 * f.Dot(d), Cc = f.Dot(f) - rad * rad;
        var disc = B * B - 4 * A * Cc;
        if (A < 1e-300) return new();
        if (disc < -1e-12 * Math.Max(1, B * B)) return new();
        if (disc < 0) disc = 0;
        var sq = Math.Sqrt(disc);
        var t1 = (-B - sq) / (2 * A); var t2 = (-B + sq) / (2 * A);
        var l = new List<V2> { p1 + d * t1 };
        if (sq > 1e-12 * Math.Max(1, Math.Abs(B))) l.Add(p1 + d * t2);
        return l;
    }

    public static List<V2> CircleCircle(V2 c1, double r1, V2 c2, double r2)
    {
        var d = c1.Dist(c2);
        if (d < 1e-12 || d > r1 + r2 + 1e-12 || d < Math.Abs(r1 - r2) - 1e-12) return new();
        var a = (r1 * r1 - r2 * r2 + d * d) / (2 * d);
        var h2 = r1 * r1 - a * a; var h = h2 > 0 ? Math.Sqrt(h2) : 0;
        var u = (c2 - c1) * (1 / d); var m = c1 + u * a; var n = new V2(-u.Y, u.X);
        return h < 1e-12 ? new() { m } : new() { m + n * h, m - n * h };
    }

    // ------------------------------------------------------------------ 构造
    /// <summary>按扫角拆成若干段 ≤ MaxArcSweep 的劣弧。sweep 可正可负，|sweep| ≤ 2π。</summary>
    public static List<Curve> ArcPieces(V2 center, double r, double a0, double sweep)
    {
        int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / MaxArcSweep - 1e-9));
        var list = new List<Curve>();
        V2 P(double a) => new(center.X + r * Math.Cos(a), center.Y + r * Math.Sin(a));
        for (int k = 0; k < n; k++)
            list.Add(new Curve(P(a0 + sweep * k / n), P(a0 + sweep * (k + 1) / n), center));
        return list;
    }

    public static V2? Circumcenter(V2 p1, V2 p2, V2 p3)
    {
        var d = 2 * (p1.X * (p2.Y - p3.Y) + p2.X * (p3.Y - p1.Y) + p3.X * (p1.Y - p2.Y));
        if (Math.Abs(d) < 1e-12 * Math.Max(1, p1.Dist(p3) * p1.Dist(p3))) return null;
        double s1 = p1.Dot(p1), s2 = p2.Dot(p2), s3 = p3.Dot(p3);
        return new V2((s1 * (p2.Y - p3.Y) + s2 * (p3.Y - p1.Y) + s3 * (p1.Y - p2.Y)) / d,
                      (s1 * (p3.X - p2.X) + s2 * (p1.X - p3.X) + s3 * (p2.X - p1.X)) / d);
    }

    /// <summary>三点圆弧（起点-中间点-终点），自动拆为劣弧段。共线返回 null。</summary>
    public static List<Curve>? Arc3P(V2 p1, V2 p2, V2 p3)
    {
        if (Circumcenter(p1, p2, p3) is not V2 c) return null;
        var r = p1.Dist(c);
        double a1 = Math.Atan2(p1.Y - c.Y, p1.X - c.X), a2 = Math.Atan2(p2.Y - c.Y, p2.X - c.X), a3 = Math.Atan2(p3.Y - c.Y, p3.X - c.X);
        bool ccw = (p2 - p1).Cross(p3 - p2) > 0;
        double Ccw(double from, double to) => WrapPositive(to - from);
        var sweep = ccw ? Ccw(a1, a3) : -Ccw(a3, a1);
        _ = a2;
        var pieces = ArcPieces(c, r, a1, sweep);
        pieces[^1] = pieces[^1] with { B = p3 };
        pieces[0] = pieces[0] with { A = p1 };
        return pieces;
    }

    /// <summary>起点-圆心-终点圆弧（逆时针，终点只取方向，半径由起点决定）。</summary>
    public static List<Curve>? ArcCSE(V2 start, V2 center, V2 end, bool ccw = true)
    {
        var r = start.Dist(center);
        if (r < Eps || end.Dist(center) < Eps) return null;
        double a1 = Math.Atan2(start.Y - center.Y, start.X - center.X), a3 = Math.Atan2(end.Y - center.Y, end.X - center.X);
        var d = WrapPositive(a3 - a1, 1e-12);
        var pieces = ArcPieces(center, r, a1, ccw ? d : -(2 * Math.PI - d));
        pieces[0] = pieces[0] with { A = start };
        return pieces;
    }

    public static List<Curve> Circle(V2 c, double r) => ArcPieces(c, r, 0, 2 * Math.PI);

    public static List<Curve> Rect(V2 p1, V2 p2)
    {
        var q1 = new V2(p2.X, p1.Y); var q2 = new V2(p1.X, p2.Y);
        return new() { new(p1, q1), new(q1, p2), new(p2, q2), new(q2, p1) };
    }

    // ------------------------------------------------------------------ 编辑运算
    /// <summary>在参数 ts（自动排序去重、去掉端点）处把曲线切成若干段，按原方向顺序返回。</summary>
    public static List<Curve> SplitAt(Curve c, IEnumerable<double> ts, double tol = 1e-9)
    {
        var st = tol / Math.Max(c.Length, 1e-300);
        var list = ts.Where(t => t > st && t < 1 - st).OrderBy(t => t).ToList();
        var dedup = new List<double>();
        foreach (var t in list) if (dedup.Count == 0 || t - dedup[^1] > st) dedup.Add(t);
        var res = new List<Curve>();
        double prev = 0;
        foreach (var t in dedup.Append(1.0)) { res.Add(c.Sub(prev, t)); prev = t; }
        res[0] = res[0] with { A = c.A };
        res[^1] = res[^1] with { B = c.B };
        return res;
    }

    /// <summary>
    /// 修剪：以 cutters 与 c 的交点把 c 分段，删除包含拾取点的那一段；返回保留段。无交点返回 null（不修剪）。
    /// </summary>
    public static List<Curve>? Trim(Curve c, V2 pick, IEnumerable<Curve> cutters, double tol = 1e-9)
    {
        var st = tol / Math.Max(c.Length, 1e-300);
        var ts = cutters.SelectMany(k => Intersect(c, k, tol)).Select(i => i.Ta).Where(t => t > st && t < 1 - st)
            .OrderBy(t => t).ToList();
        if (ts.Count == 0) return null;
        var tp = c.Project(pick).T;
        // 只删除拾取点所在的那一段 [lo, hi]，其余部分保持为（至多）两段完整曲线
        double lo = 0, hi = 1;
        foreach (var t in ts) { if (t <= tp) lo = t; else { hi = t; break; } }
        var keep = new List<Curve>();
        if (lo > st) keep.Add(c.Sub(0, lo) with { A = c.A });
        if (hi < 1 - st) keep.Add(c.Sub(hi, 1) with { B = c.B });
        return keep;
    }

    /// <summary>
    /// 延伸：把靠近 pick 的端点沿直线方向（圆弧沿圆周）延伸到最近的边界。
    /// 返回替换原曲线的曲线序列（圆弧超过单段上限时自动拆分）；找不到边界返回 null。
    /// </summary>
    public static List<Curve>? Extend(Curve c, V2 pick, IEnumerable<Curve> boundaries, double tol = 1e-9)
    {
        bool atEnd = pick.Dist(c.B) <= pick.Dist(c.A);
        var bnd = boundaries.ToList();
        if (!c.IsArc)
        {
            var from = atEnd ? c.B : c.A; var dir = (atEnd ? c.B - c.A : c.A - c.B).Unit;
            double best = double.MaxValue; V2? hit = null;
            var far = from + dir * 1.0;
            foreach (var b in bnd)
                foreach (var p in IntersectCarriers(new Curve(from, far), b))
                {
                    var tb = b.ParamOf(p); var sb = tol / Math.Max(b.Length, 1e-300);
                    if (tb < -sb || tb > 1 + sb) continue;
                    var s = (p - from).Dot(dir);
                    if (s > tol && s < best) { best = s; hit = p; }
                }
            if (hit is not V2 h) return null;
            return new() { atEnd ? new Curve(c.A, h) : new Curve(h, c.B) };
        }
        else
        {
            var cen = c.C!.Value; var r = c.R; var sw = c.Sweep; var sgn = Math.Sign(sw);
            var full = new Curve(c.A, c.B, cen);
            double best = double.MaxValue;
            foreach (var b in bnd)
                foreach (var p in IntersectCarriers(full, b))
                {
                    var tb = b.ParamOf(p); var sb = tol / Math.Max(b.Length, 1e-300);
                    if (tb < -sb || tb > 1 + sb) continue;
                    var ang = Math.Atan2(p.Y - cen.Y, p.X - cen.X);
                    double extra;
                    if (atEnd) { var aB = Math.Atan2(c.B.Y - cen.Y, c.B.X - cen.X); extra = Pos(sgn * (ang - aB)); }
                    else { var aA = c.T0; extra = Pos(-sgn * (ang - aA)); }
                    if (extra > tol / r && extra + Math.Abs(sw) < 2 * Math.PI - 1e-9 && extra < best) best = extra;
                }
            if (best == double.MaxValue) return null;
            var a0 = atEnd ? c.T0 : c.T0 - sgn * best;
            return ArcPieces(cen, r, a0, sw + sgn * best);
        }
        static double Pos(double a) => WrapPositive(a);
    }

    // ------------------------------------------------------------------ 坐标输入
    /// <summary>
    /// 解析键盘坐标：绝对 "x,y"；相对 "@dx,dy"；相对极坐标 "@L&lt;角度"（度，逆时针，自 +x 轴）。
    /// 相对坐标需要 last（上一点）；无法解析返回 null。
    /// </summary>
    public static V2? ParseCoord(string? text, V2? last)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var s = text.Trim().Replace('，', ',').Replace(" ", "");
        bool rel = s.StartsWith('@');
        if (rel) { s = s[1..]; if (last is null) return null; }
        var ci = CultureInfo.InvariantCulture;
        if (s.Contains('<'))
        {
            var parts = s.Split('<');
            if (parts.Length != 2 || !double.TryParse(parts[0], NumberStyles.Float, ci, out var L) || !double.TryParse(parts[1], NumberStyles.Float, ci, out var deg)) return null;
            var o = rel ? last!.Value : new V2(0, 0);
            var a = deg * Math.PI / 180;
            return new V2(o.X + L * Math.Cos(a), o.Y + L * Math.Sin(a));
        }
        var xy = s.Split(',');
        if (xy.Length != 2 || !double.TryParse(xy[0], NumberStyles.Float, ci, out var x) || !double.TryParse(xy[1], NumberStyles.Float, ci, out var y)) return null;
        return rel ? new V2(last!.Value.X + x, last.Value.Y + y) : new V2(x, y);
    }

    /// <summary>正交约束：相对 last 只保留水平或竖直分量（取较大者）。</summary>
    public static V2 Ortho(V2 last, V2 p) =>
        Math.Abs(p.X - last.X) >= Math.Abs(p.Y - last.Y) ? new V2(p.X, last.Y) : new V2(last.X, p.Y);

    public static V2 GridSnap(V2 p, double spacing) =>
        spacing <= 0 ? p : new V2(Math.Round(p.X / spacing) * spacing, Math.Round(p.Y / spacing) * spacing);

    /// <summary>所有曲线两两交点（不含仅在公共端点相接的情况）。</summary>
    public static List<V2> AllIntersections(IReadOnlyList<Curve> cs, double tol = 1e-9)
    {
        var res = new List<V2>();
        for (int i = 0; i < cs.Count; i++)
            for (int j = i + 1; j < cs.Count; j++)
                foreach (var x in Intersect(cs[i], cs[j], tol))
                {
                    bool endpointTouch = (x.Ta < 1e-9 || x.Ta > 1 - 1e-9) && (x.Tb < 1e-9 || x.Tb > 1 - 1e-9);
                    if (!endpointTouch) res.Add(x.P);
                }
        return res;
    }

    /// <summary>
    /// 捕捉：在 tol（世界单位）内按优先级 端点 &gt; 交点 &gt; 中点 &gt; 圆心 &gt; 最近点 &gt; 网格 取最近候选。
    /// intersections 可传入预计算结果（null 时现算）。
    /// </summary>
    public static (V2 P, SnapKind Kind) Snap(V2 p, double tol, IReadOnlyList<Curve> curves, SnapModes modes,
        double grid = 0, IReadOnlyList<V2>? intersections = null)
    {
        (V2, SnapKind)? Best(IEnumerable<V2> cands, SnapKind k)
        {
            V2? b = null; double bd = tol;
            foreach (var c in cands) { var d = c.Dist(p); if (d <= bd) { bd = d; b = c; } }
            return b is V2 v ? (v, k) : null;
        }
        if (modes.HasFlag(SnapModes.End) && Best(curves.SelectMany(c => new[] { c.A, c.B }), SnapKind.End) is { } e) return e;
        if (modes.HasFlag(SnapModes.Intersection) && Best(intersections ?? AllIntersections(curves), SnapKind.Intersection) is { } x) return x;
        if (modes.HasFlag(SnapModes.Mid) && Best(curves.Select(c => c.Mid), SnapKind.Mid) is { } m) return m;
        if (modes.HasFlag(SnapModes.Center) && Best(curves.Where(c => c.IsArc).Select(c => c.C!.Value), SnapKind.Center) is { } cc) return cc;
        if (modes.HasFlag(SnapModes.Nearest))
        {
            V2? nb = null; double nd = tol;
            foreach (var c in curves)
            {
                var pr = c.Project(p);
                if (pr.Dist <= nd) { nd = pr.Dist; nb = c.At(pr.T); }
            }
            if (nb is V2 np) return (np, SnapKind.Nearest);
        }
        if (modes.HasFlag(SnapModes.Grid) && grid > 0)
        {
            var g = GridSnap(p, grid);
            if (g.Dist(p) <= Math.Max(tol, grid * 0.25)) return (g, SnapKind.Grid);
        }
        return (p, SnapKind.None);
    }

    // ------------------------------------------------------------------ 选择
    /// <summary>窗选（完全在框内）。</summary>
    public static bool InsideBox(Curve c, V2 lo, V2 hi) => c.Tessellate(16).All(p => p.X >= lo.X && p.X <= hi.X && p.Y >= lo.Y && p.Y <= hi.Y);

    /// <summary>交叉选（与框相交或在框内）。</summary>
    public static bool CrossesBox(Curve c, V2 lo, V2 hi)
    {
        var pts = c.Tessellate(32);
        if (pts.Any(p => p.X >= lo.X && p.X <= hi.X && p.Y >= lo.Y && p.Y <= hi.Y)) return true;
        var box = Rect(lo, hi);
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            var s = new Curve(pts[i], pts[i + 1]);
            if (box.Any(b => Intersect(s, b).Count > 0)) return true;
        }
        return false;
    }
}
