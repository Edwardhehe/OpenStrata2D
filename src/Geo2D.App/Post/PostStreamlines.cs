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
        return t.Velocity.TryGetValue(cell.Value.Tag, out var v) ? v : (0.0, 0.0);
    }

    private sealed class CellGrid
    {
        private readonly PostData _d;
        private readonly double _x0, _y0, _invDx, _invDy;
        private readonly int _nx, _ny;
        private readonly List<int>[] _buckets;

        public CellGrid(PostData d, double xmin, double xmax, double ymin, double ymax)
        {
            _d = d;
            _x0 = xmin;
            _y0 = ymin;
            int nCells = Math.Max(1, d.Cells.Count);
            int side = Math.Clamp((int)Math.Ceiling(Math.Sqrt(nCells)), 4, 64);
            _nx = side;
            _ny = side;
            double dx = Math.Max(xmax - xmin, 1e-12) / _nx;
            double dy = Math.Max(ymax - ymin, 1e-12) / _ny;
            _invDx = 1.0 / dx;
            _invDy = 1.0 / dy;
            _buckets = new List<int>[_nx * _ny];
            for (int ci = 0; ci < d.Cells.Count; ci++)
            {
                var conn = d.Cells[ci].Conn;
                double cx0 = double.MaxValue, cx1 = double.MinValue, cy0 = double.MaxValue, cy1 = double.MinValue;
                foreach (var nid in conn)
                {
                    if (!d.Nodes.TryGetValue(nid, out var p)) continue;
                    if (p.X < cx0) cx0 = p.X;
                    if (p.X > cx1) cx1 = p.X;
                    if (p.Y < cy0) cy0 = p.Y;
                    if (p.Y > cy1) cy1 = p.Y;
                }
                if (cx0 > cx1) continue;
                int ix0 = Math.Clamp((int)Math.Floor((cx0 - _x0) * _invDx), 0, _nx - 1);
                int ix1 = Math.Clamp((int)Math.Floor((cx1 - _x0) * _invDx), 0, _nx - 1);
                int iy0 = Math.Clamp((int)Math.Floor((cy0 - _y0) * _invDy), 0, _ny - 1);
                int iy1 = Math.Clamp((int)Math.Floor((cy1 - _y0) * _invDy), 0, _ny - 1);
                for (int iy = iy0; iy <= iy1; iy++)
                {
                    int row = iy * _nx;
                    for (int ix = ix0; ix <= ix1; ix++)
                    {
                        var b = _buckets[row + ix] ??= new List<int>();
                        b.Add(ci);
                    }
                }
            }
        }

        private bool Contains(int cellIndex, double x, double y)
        {
            var conn = _d.Cells[cellIndex].Conn;
            bool inside = false;
            for (int i = 0, j = conn.Length - 1; i < conn.Length; j = i++)
            {
                var a = _d.Nodes[conn[i]];
                var b = _d.Nodes[conn[j]];
                if ((a.Y > y) != (b.Y > y) && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X)
                    inside = !inside;
            }
            return inside;
        }

        public int FindCellIndex(double x, double y, int hintIndex)
        {
            if (hintIndex >= 0 && hintIndex < _d.Cells.Count && Contains(hintIndex, x, y))
                return hintIndex;
            int ix = (int)Math.Floor((x - _x0) * _invDx);
            int iy = (int)Math.Floor((y - _y0) * _invDy);
            if (ix < 0 || ix >= _nx || iy < 0 || iy >= _ny) return -1;
            var bucket = _buckets[iy * _nx + ix];
            if (bucket == null) return -1;
            foreach (var ci in bucket)
            {
                if (ci != hintIndex && Contains(ci, x, y)) return ci;
            }
            return -1;
        }
    }

    /// <summary>
    /// 生成流线折线（世界坐标）。种子：沿模型 x 范围与 y 范围的规则网格；
    /// 每条种子双向积分，步长 ≈ 模型尺寸/80，|v| 过小或出域停止。
    /// </summary>
    public static List<List<(double X, double Y)>> Trace(PostData d, PostTarget t, int seedN = 8, int maxSteps = 200)
    {
        var lines = new List<List<(double X, double Y)>>();
        var vel = t.Velocity;
        if (d.Nodes.Count == 0 || d.Cells.Count == 0 || vel.Count == 0) return lines;
        double xmin = d.Nodes.Values.Min(p => p.X), xmax = d.Nodes.Values.Max(p => p.X);
        double ymin = d.Nodes.Values.Min(p => p.Y), ymax = d.Nodes.Values.Max(p => p.Y);
        double span = Math.Max(xmax - xmin, ymax - ymin);
        if (span < 1e-12) return lines;
        double ds = span / 80.0;
        double vCut = vel.Values.Select(v => Math.Sqrt((v.Vx)*(v.Vx)+(v.Vy)*(v.Vy))).DefaultIfEmpty(0).Max() * 1e-4;
        var grid = new CellGrid(d, xmin, xmax, ymin, ymax);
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
            int seedCell = grid.FindCellIndex(sx, sy, -1);
            if (seedCell < 0) continue;
            var fwd = Integrate(d, vel, grid, seedCell, sx, sy, ds, maxSteps, vCut);
            var bak = Integrate(d, vel, grid, seedCell, sx, sy, -ds, maxSteps, vCut);
            bak.Reverse();
            if (bak.Count > 0 && fwd.Count > 0) bak.RemoveAt(bak.Count - 1); // 去掉重复种子点
            var poly = bak.Concat(fwd).ToList();
            if (poly.Count >= 2) lines.Add(poly);
        }
        return lines;
    }

    static List<(double X, double Y)> Integrate(
        PostData d,
        Dictionary<long, (double Vx, double Vy)> vel,
        CellGrid grid,
        int cellIndex,
        double x0,
        double y0,
        double ds,
        int maxSteps,
        double vCut)
    {
        var pts = new List<(double X, double Y)> { (x0, y0) };
        double x = x0, y = y0;
        int cur = cellIndex;
        for (int i = 0; i < maxSteps; i++)
        {
            if (cur < 0) break;
            var tag = d.Cells[cur].Tag;
            var (vx, vy) = vel.TryGetValue(tag, out var v) ? v : (0.0, 0.0);
            double mag = Math.Sqrt(vx * vx + vy * vy);
            if (mag <= vCut) break;
            // 流线切向单位方向 × 步长（符号由 ds 正负决定）
            x += ds * vx / mag;
            y += ds * vy / mag;
            cur = grid.FindCellIndex(x, y, cur);
            if (cur < 0) break;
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
