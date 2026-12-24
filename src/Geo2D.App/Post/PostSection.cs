using System.Globalization;
using System.IO;
using System.Text;

namespace Geo2D.App.Post;

/// <summary>剖面点：弧长 s、坐标、值（显示单位 mm / kPa）。</summary>
public sealed record SectionPoint(double S, double X, double Y, double Value);

/// <summary>剖面线：任意折线上按弧长等距取样，节点场在单元内线性插值（四边形拆两三角形）。</summary>
public static class PostSection
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>"x1,y1; x2,y2; ..." → 点列。</summary>
    public static List<(double X, double Y)> Parse(string? text)
    {
        var r = new List<(double, double)>();
        foreach (var part in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var xy = part.Split(',', StringSplitOptions.TrimEntries);
            if (xy.Length == 2 && double.TryParse(xy[0], NumberStyles.Float, Inv, out var x) && double.TryParse(xy[1], NumberStyles.Float, Inv, out var y))
                r.Add((x, y));
        }
        return r;
    }

    public static string Format(IEnumerable<(double X, double Y)> pts) =>
        string.Join("; ", pts.Select(p => p.X.ToString("0.###", Inv) + "," + p.Y.ToString("0.###", Inv)));

    /// <summary>点 (x,y) 处节点场的插值；不在网格内返回 false。</summary>
    public static bool Interp(PostData d, Dictionary<long, double> field, double x, double y, out double v)
    {
        v = 0;
        foreach (var (_, conn, _) in d.Cells)
        {
            double x0 = double.MaxValue, x1 = double.MinValue, y0 = double.MaxValue, y1 = double.MinValue;
            foreach (var n in conn) { var p = d.Nodes[n]; x0 = Math.Min(x0, p.X); x1 = Math.Max(x1, p.X); y0 = Math.Min(y0, p.Y); y1 = Math.Max(y1, p.Y); }
            var tol = 1e-9 * Math.Max(1, Math.Max(x1 - x0, y1 - y0));
            if (x < x0 - tol || x > x1 + tol || y < y0 - tol || y > y1 + tol) continue;
            for (int k = 1; k + 1 < conn.Length; k++)
            {
                var a = d.Nodes[conn[0]]; var b = d.Nodes[conn[k]]; var c = d.Nodes[conn[k + 1]];
                var det = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
                if (Math.Abs(det) < 1e-300) continue;
                var l1 = ((x - a.X) * (c.Y - a.Y) - (c.X - a.X) * (y - a.Y)) / det;
                var l2 = ((b.X - a.X) * (y - a.Y) - (x - a.X) * (b.Y - a.Y)) / det;
                var l0 = 1 - l1 - l2;
                if (l0 >= -1e-9 && l1 >= -1e-9 && l2 >= -1e-9)
                {
                    v = l0 * field.GetValueOrDefault(conn[0]) + l1 * field.GetValueOrDefault(conn[k]) + l2 * field.GetValueOrDefault(conn[k + 1]);
                    return true;
                }
            }
        }
        return false;
    }

    /// <summary>沿折线等距取 n 个样点（含端点与折点）；值乘以 unit（显示单位）。</summary>
    public static List<SectionPoint> Sample(PostData d, Dictionary<long, double> field, IReadOnlyList<(double X, double Y)> line, double unit, int n = 101)
    {
        var res = new List<SectionPoint>();
        if (line.Count < 2) return res;
        n = Math.Max(2, n);
        var seg = new List<double> { 0 };
        for (int i = 1; i < line.Count; i++) seg.Add(seg[^1] + Math.Sqrt(Math.Pow(line[i].X - line[i - 1].X, 2) + Math.Pow(line[i].Y - line[i - 1].Y, 2)));
        var total = seg[^1]; if (total <= 0) return res;
        var ss = Enumerable.Range(0, n).Select(k => total * k / (n - 1)).Concat(seg).Distinct().OrderBy(s => s).ToList();
        foreach (var s in ss)
        {
            int i = 1; while (i < seg.Count - 1 && seg[i] < s) i++;
            var t = seg[i] > seg[i - 1] ? (s - seg[i - 1]) / (seg[i] - seg[i - 1]) : 0;
            double x = line[i - 1].X + t * (line[i].X - line[i - 1].X), y = line[i - 1].Y + t * (line[i].Y - line[i - 1].Y);
            if (Interp(d, field, x, y, out var v)) res.Add(new SectionPoint(s, x, y, v * unit));
        }
        return res;
    }

    public static string Csv(IEnumerable<SectionPoint> pts, string column)
    {
        var sb = new StringBuilder();
        sb.Append("s_m,x_m,y_m,").Append(column).Append("\r\n");
        foreach (var p in pts)
            sb.Append(string.Join(",", new[] { p.S, p.X, p.Y, p.Value }.Select(v => v.ToString("R", Inv)))).Append("\r\n");
        return sb.ToString();
    }

    /// <summary>导出列名：物理量_单位，如 Syy_kPa / Uy_mm / TotalHead_m / DarcyVelocity_m_s。</summary>
    public static string Column(PostQuantity q) => q switch
    {
        PostQuantity.Ux or PostQuantity.Uy or PostQuantity.UMag => q + "_mm",
        PostQuantity.TotalHead or PostQuantity.PressureHead => q + "_m",
        PostQuantity.HydraulicGradient => q.ToString(),
        PostQuantity.DarcyVelocity => q + "_m_s",
        _ => q + "_kPa"
    };

    public static string Write(string projectDir, PostQuantity q, IEnumerable<SectionPoint> pts)
    {
        var dir = Path.Combine(projectDir, "export"); Directory.CreateDirectory(dir);
        var f = Path.Combine(dir, $"section_{q}.csv");
        File.WriteAllText(f, Csv(pts, Column(q)), new UTF8Encoding(true));
        return f;
    }
}
