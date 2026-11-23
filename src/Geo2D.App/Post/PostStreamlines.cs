using System.Windows.Media;
using System.Windows.Media.Media3D;
using Geo2D.App.Models;

namespace Geo2D.App.Post;

/// <summary>Darcy 流速场流线：单元常速度、双向积分；可开关绘制。</summary>
public static class PostStreamlines
{
    /// <summary>单元速度（m/s）；无速度场则空。</summary>
    public static Dictionary<long, (double Vx, double Vy)> CellVelocity(PostTarget t)
    {
        if (t.Velocity.Count > 0) return new Dictionary<long, (double, double)>(t.Velocity);
        return new Dictionary<long, (double, double)>();
    }

    /// <summary>点所在单元的 Darcy 速度；域外 null。</summary>
    public static (double Vx, double Vy)? VelocityAt(PostData d, PostTarget t, double x, double y)
    {
        var cell = PostQuery.FindCell(d, x, y);
        if (cell == null) return null;
        var vel = CellVelocity(t);
        return vel.TryGetValue(cell.Value.Tag, out var v) ? v : (0.0, 0.0);
    }

    /// <summary>
    /// 生成流线折线（世界坐标）。种子：沿模型 x 范围与 y 范围的规则网格；
    /// 每条种子双向积分，步长 ≈ 模型尺寸/80，|v| 过小或出域停止。
    /// </summary>
    public static List<List<(double X, double Y)>> Trace(PostData d, PostTarget t, int seedN = 8, int maxSteps = 200)
    {
        var lines = new List<List<(double X, double Y)>>();
        var vel = CellVelocity(t);
        if (d.Nodes.Count == 0 || vel.Count == 0) return lines;
        double xmin = d.Nodes.Values.Min(p => p.X), xmax = d.Nodes.Values.Max(p => p.X);
        double ymin = d.Nodes.Values.Min(p => p.Y), ymax = d.Nodes.Values.Max(p => p.Y);
        double span = Math.Max(xmax - xmin, ymax - ymin);
        if (span < 1e-12) return lines;
        double ds = span / 80.0;
        double vCut = vel.Values.Select(v => Math.Sqrt((v.Vx)*(v.Vx)+(v.Vy)*(v.Vy))).DefaultIfEmpty(0).Max() * 1e-4;
        seedN = Math.Clamp(seedN, 2, 32);
        var seeds = new List<(double X, double Y)>();
        for (int i = 0; i < seedN; i++)
        {
            double fy = (i + 0.5) / seedN;
            double y = ymin + fy * (ymax - ymin);
            for (int j = 0; j < seedN; j++)
            {
                double fx = (j + 0.5) / seedN;
                seeds.Add((xmin + fx * (xmax - xmin), y));
            }
        }
        // 上游边界多布一列种子（左缘）
        for (int i = 0; i < seedN; i++)
        {
            double fy = (i + 0.5) / seedN;
            seeds.Add((xmin + 0.02 * (xmax - xmin), ymin + fy * (ymax - ymin)));
        }

        foreach (var (sx, sy) in seeds)
        {
            var fwd = Integrate(d, t, sx, sy, ds, maxSteps, vCut);
            var bak = Integrate(d, t, sx, sy, -ds, maxSteps, vCut);
            bak.Reverse();
            if (bak.Count > 0 && fwd.Count > 0) bak.RemoveAt(bak.Count - 1); // 去掉重复种子点
            var poly = bak.Concat(fwd).ToList();
            if (poly.Count >= 2) lines.Add(poly);
        }
        return lines;
    }

    static List<(double X, double Y)> Integrate(PostData d, PostTarget t, double x0, double y0, double ds, int maxSteps, double vCut)
    {
        var pts = new List<(double X, double Y)> { (x0, y0) };
        double x = x0, y = y0;
        for (int i = 0; i < maxSteps; i++)
        {
            var v = VelocityAt(d, t, x, y);
            if (v == null) break;
            var (vx, vy) = v.Value;
            double mag = Math.Sqrt((vx)*(vx)+(vy)*(vy));
            if (mag <= vCut) break;
            // 流线切向单位方向 × 步长（符号由 ds 正负决定）
            double step = ds;
            x += step * vx / mag;
            y += step * vy / mag;
            if (PostQuery.FindCell(d, x, y) == null) break;
            pts.Add((x, y));
        }
        return pts;
    }

    public static void Draw(SceneModel scene, PostData d, PostTarget t, bool show)
    {
        if (!show) return;
        var lines = Trace(d, t);
        if (lines.Count == 0) return;
        var g = new SceneLineGroup { Color = Color.FromRgb(0x10, 0x60, 0xC0), Thickness = 1.4 };
        foreach (var poly in lines)
        {
            for (int i = 1; i < poly.Count; i++)
            {
                g.Points.Add(new Point3D(poly[i - 1].X, poly[i - 1].Y, 0.02));
                g.Points.Add(new Point3D(poly[i].X, poly[i].Y, 0.02));
            }
        }
        if (g.Points.Count > 0) scene.LineGroups.Add(g);
        scene.Legend.Add(new SceneLegendItem
        {
            Name = Geo2D.App.Services.Loc.Get("Post.Legend.Streamlines"),
            Brush = new SolidColorBrush(Color.FromRgb(0x10, 0x60, 0xC0))
        });
    }
}
