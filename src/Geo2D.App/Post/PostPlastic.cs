using System.Windows.Media;
using System.Windows.Media.Media3D;
using Geo2D.App.Models;

namespace Geo2D.App.Post;

/// <summary>塑性区：积分点屈服函数 f ≥ −1e−3（摩尔-库仑与硬化土由应力和 c、φ）。</summary>
public static class PostPlastic
{
    public static bool HasDp(PostTarget t) =>
        t.Gauss.Any(kv => !t.Inactive.Contains(kv.Key) && kv.Value.Any(p => p.Yield != null));

    /// <summary>单元屈服积分点比例（仅含可判断屈服的激活单元积分点）。</summary>
    public static Dictionary<long, double> Fractions(PostTarget t) =>
        t.Gauss.Where(kv => !t.Inactive.Contains(kv.Key) && kv.Value.Count > 0 && kv.Value.Any(p => p.Yield != null))
               .ToDictionary(kv => kv.Key, kv => kv.Value.Count(p => p.Yielded) / (double)kv.Value.Count);

    public static (int Elements, int Points, int DpPoints) Count(PostTarget t)
    {
        var f = Fractions(t);
        var active = t.Gauss.Where(kv => !t.Inactive.Contains(kv.Key));
        return (f.Values.Count(v => v > 0), active.Sum(kv => kv.Value.Count(p => p.Yielded)), active.Sum(kv => kv.Value.Count(p => p.Yield != null)));
    }

    public static void Draw(SceneModel scene, PostData d, PostTarget t, Func<long, (double X, double Y)> pos)
    {
        var fr = Fractions(t);
        var fill = new SceneFillGroup { Color = Color.FromRgb(0xFF, 0x00, 0xC0) };
        var edge = new SceneLineGroup { Color = Color.FromRgb(0xFF, 0x00, 0xC0), Thickness = 1.4 };
        foreach (var (tag, conn, _) in d.Cells)
        {
            if (!fr.TryGetValue(tag, out var f) || f <= 0) continue;
            for (int k = 1; k + 1 < conn.Length; k++)
                foreach (var n in new[] { conn[0], conn[k], conn[k + 1] }) { var p = pos(n); fill.Triangles.Add(new Point3D(p.X, p.Y, 0.01)); }
            for (int k = 0; k < conn.Length; k++)
            {
                var a = pos(conn[k]); var b = pos(conn[(k + 1) % conn.Length]);
                edge.Points.Add(new Point3D(a.X, a.Y, 0.012)); edge.Points.Add(new Point3D(b.X, b.Y, 0.012));
            }
        }
        // 屈服积分点：白色叉（原始坐标，排除已开挖失效单元）
        var gp = new SceneLineGroup { Color = Colors.White, Thickness = 1.2 };
        var tick = 0.003 * Math.Max(1, scene.Extent);
        foreach (var (etag, pts) in t.Gauss)
        {
            if (t.Inactive.Contains(etag)) continue;
            foreach (var g in pts)
            {
                if (!g.Yielded) continue;
                gp.Points.Add(new Point3D(g.X - tick, g.Y - tick, 0.015)); gp.Points.Add(new Point3D(g.X + tick, g.Y + tick, 0.015));
                gp.Points.Add(new Point3D(g.X - tick, g.Y + tick, 0.015)); gp.Points.Add(new Point3D(g.X + tick, g.Y - tick, 0.015));
            }
        }
        if (fill.Triangles.Count > 0) scene.PostFills.Add(fill);
        if (edge.Points.Count > 0) scene.LineGroups.Add(edge);
        if (gp.Points.Count > 0) scene.LineGroups.Add(gp);
    }
}
