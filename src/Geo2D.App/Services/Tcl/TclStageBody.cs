namespace Geo2D.App.Services;

/// <summary>
/// 单元创建时的体力保留在 OpenSees 单元内。后续只将相对创建时的差值折成
/// 本阶段节点荷载总量，由阶段写出器统一求增量，避免重建单元丢失材料历史。
/// </summary>
internal sealed class TclStageBody
{
    private readonly Dictionary<int, (double X, double Y)> _birth = new();

    public void AddCorrections(
        IReadOnlyList<(int Tag, IReadOnlyList<int> Conn, long RegionId)> cells,
        IReadOnlyDictionary<int, (double X, double Y)> points, double thickness,
        IReadOnlySet<int> active, IReadOnlyDictionary<int, (double Bx, double By)> body,
        Dictionary<int, double> fx, Dictionary<int, double> fy)
    {
        foreach (var (tag, conn, _) in cells)
        {
            if (!active.Contains(tag))
            {
                _birth.Remove(tag);
                continue;
            }
            var target = body.GetValueOrDefault(tag);
            if (_birth.TryAdd(tag, target)) continue;
            var initial = _birth[tag];
            var dx = target.Bx - initial.X;
            var dy = target.By - initial.Y;
            if (dx == 0 && dy == 0) continue;

            var xy = conn.Select(n => points[n]).ToArray();
            var area = TclNodalLoads.PolyArea(xy);
            for (var i = 0; i < conn.Count; i++)
            {
                var weight = area / 3;
                if (conn.Count == 4)
                {
                    // 双线性四边形上积分 N_i |J|。畸变单元的四个节点分担面积不同。
                    var p = xy[i];
                    var a = xy[(i + 1) % 4];
                    var b = xy[(i + 3) % 4];
                    var jac = Math.Abs((a.X - p.X) * (b.Y - p.Y) - (a.Y - p.Y) * (b.X - p.X));
                    weight = (2 * area + jac) / 12;
                }
                var n = conn[i];
                if (dx != 0) fx[n] = fx.GetValueOrDefault(n) + dx * weight * thickness;
                if (dy != 0) fy[n] = fy.GetValueOrDefault(n) + dy * weight * thickness;
            }
        }
    }
}
