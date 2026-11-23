using Geo2D.App.Services;

namespace Geo2D.App.Geometry;

/// <summary>单元质量指标。ScaledJacobian：各角 sin(角)（三角形再除以 sin60°），≤0 表示翻转。</summary>
public sealed record ElementQuality(int Index, int Nodes, double Aspect, double MinAngle, double MaxAngle, double ScaledJacobian, string? Problem)
{
    public bool Bad => Problem != null;
}

/// <summary>网格质量 / 畸形检查（纯函数）。阈值：长宽比 &gt; 5；三角形最小角 &lt; 15°、四边形 &lt; 30°；最大角 &gt; 150°；缩放雅可比 &lt; 0.2（≤0 翻转）。</summary>
public static class MeshQuality
{
    public const double MaxAspect = 5, MinAngleTri = 15, MinAngleQuad = 30, MaxAngle = 150, MinJacobian = 0.2;

    public static ElementQuality Evaluate(int index, IReadOnlyList<V2> pts)
    {
        int n = pts.Count;
        // 统一逆时针
        double area = 0; for (int i = 0; i < n; i++) area += pts[i].Cross(pts[(i + 1) % n]);
        var q = area < 0 ? pts.Reverse().ToList() : pts.ToList();
        double lmin = double.MaxValue, lmax = 0, amin = 180, amax = 0, sj = double.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var a = q[i]; var b = q[(i + 1) % n]; var prev = q[(i - 1 + n) % n];
            var l = a.Dist(b); lmin = Math.Min(lmin, l); lmax = Math.Max(lmax, l);
            var e1 = b - a; var e2 = prev - a;
            var cr = e1.Cross(e2); var dt = e1.Dot(e2);
            var ang = Math.Atan2(cr, dt) * 180 / Math.PI; // 逆时针时内角为正
            if (ang < 0) ang += 360;
            amin = Math.Min(amin, ang); amax = Math.Max(amax, ang);
            var s = cr / Math.Max(e1.Len * e2.Len, 1e-300);
            sj = Math.Min(sj, s);
        }
        if (n == 3) sj /= Math.Sin(Math.PI / 3);
        if (Math.Abs(area) < 1e-300) sj = 0;
        var aspect = lmin <= 0 ? double.PositiveInfinity : lmax / lmin;
        string? prob = null;
        if (sj <= 0) prob = Loc.Get("Qual.Flip");
        else if (sj < MinJacobian) prob = Loc.Get("Qual.Jac", sj);
        else if (aspect > MaxAspect) prob = Loc.Get("Qual.Aspect", aspect);
        else if (amin < (n == 3 ? MinAngleTri : MinAngleQuad)) prob = Loc.Get("Qual.MinAng", amin);
        else if (amax > MaxAngle) prob = Loc.Get("Qual.MaxAng", amax);
        return new ElementQuality(index, n, aspect, amin, amax, sj, prob);
    }

    public static List<ElementQuality> EvaluateAll(IEnumerable<IReadOnlyList<V2>> elements) =>
        elements.Select((e, i) => Evaluate(i, e)).ToList();
}
