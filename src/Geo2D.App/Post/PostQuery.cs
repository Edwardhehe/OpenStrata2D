using System.Globalization;
using System.Text;
using Geo2D.App.Services;

namespace Geo2D.App.Post;

/// <summary>结果查询：点击位置 → 最近节点 + 所在单元；场的极值位置。</summary>
public static class PostQuery
{
    public static long NearestNode(PostData d, double x, double y) =>
        d.Nodes.MinBy(kv => (kv.Value.X - x) * (kv.Value.X - x) + (kv.Value.Y - y) * (kv.Value.Y - y)).Key;

    /// <summary>查询和光标仅使用当前目标有结果的节点，排除开挖移除的单元和缺失数据。</summary>
    internal static long? NearestResultNode(PostData d, PostTarget t, double x, double y)
    {
        var live = t.Inactive.Count == 0 ? null : d.Cells.SelectMany(c => c.Conn).ToHashSet();
        long? nearest = null;
        var best = double.PositiveInfinity;
        foreach (var (n, p) in d.Nodes)
        {
            if (live != null && !live.Contains(n)) continue;
            if (t.IsSeepage ? !t.Head.ContainsKey(n) : !t.Disp.ContainsKey(n)) continue;
            var distance = (p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y);
            if (distance >= best) continue;
            nearest = n;
            best = distance;
        }
        return nearest;
    }

    /// <summary>包含 (x,y) 的单元（tag, region），无则 null。</summary>
    public static (long Tag, long Region)? FindCell(PostData d, double x, double y)
    {
        foreach (var (tag, conn, reg) in d.Cells)
        {
            bool inside = false;
            for (int i = 0, j = conn.Length - 1; i < conn.Length; j = i++)
            {
                var a = d.Nodes[conn[i]]; var b = d.Nodes[conn[j]];
                if ((a.Y > y) != (b.Y > y) && x < (b.X - a.X) * (y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
            }
            if (inside) return (tag, reg);
        }
        return null;
    }

    public static string Describe(PostData d, PostTarget t, double x, double y, PostQuantity q, bool water)
    {
        if (t.IsSeepage) return DescribeSeepage(d, t, x, y, q);
        var sb = new StringBuilder();
        if (NearestResultNode(d, t, x, y) is not long n) return Loc.Get("Post.Query.Miss");
        var p = d.Nodes[n];
        var u = t.Disp[n];
        sb.AppendLine(Loc.Get("Post.Query.Click", x, y, t.Name));
        sb.AppendLine(Loc.Get("Post.Query.Node",
            n, p.X, p.Y, u.Ux * 1000, u.Uy * 1000, Math.Sqrt(u.Ux * u.Ux + u.Uy * u.Uy) * 1000));
        if (!PostService.IsNodal(q))
            sb.AppendLine(Loc.Get("Post.Query.Nodal", n, PostService.Label(q, water), PostService.NodalField(d, t, q).GetValueOrDefault(n) * 1e-3));
        if (FindCell(d, x, y) is { } cell)
        {
            var (tag, reg) = cell;
            double V(PostQuantity k) => PostService.ElementValue(d, t, tag, reg, k) * 1e-3;
            sb.AppendLine(Loc.Get("Post.Query.Elem",
                tag, reg, V(PostQuantity.Sxx), V(PostQuantity.Syy), V(PostQuantity.Txy), V(PostQuantity.S1), V(PostQuantity.S3)));
            if (water) sb.AppendLine(Loc.Get("Post.Query.Pore", V(PostQuantity.PorePressure), V(PostQuantity.SyyTotal)));
            if (t.Gauss.TryGetValue(tag, out var gs) && gs.Any(g => g.Yield != null))
                sb.AppendLine(Loc.Get("Post.Query.Yield", gs.Count(g => g.Yielded), gs.Count, gs.Max(g => g.Yield ?? -1)));
        }
        else sb.AppendLine(Loc.Get("Post.Query.Miss"));
        AppendContact(sb, d, t, x, y, n);
        return sb.ToString().TrimEnd();
    }

    /// <summary>拾取点靠近接触样本时写出接触力，不只靠重合节点。</summary>
    private static void AppendContact(StringBuilder sb, PostData d, PostTarget t, double x, double y, long node)
    {
        if (t.Contacts.Count == 0) return;
        ContactSample? best = null;
        var bestD = double.MaxValue;
        foreach (var c in t.Contacts)
        {
            var d2 = (c.X - x) * (c.X - x) + (c.Y - y) * (c.Y - y);
            if (d2 < bestD) { bestD = d2; best = c; }
        }
        if (best == null || !d.Nodes.TryGetValue(node, out var p)) return;
        var nodeD = (p.X - x) * (p.X - x) + (p.Y - y) * (p.Y - y);
        if (bestD > nodeD + 1e-8 && bestD > 0.05 * 0.05) return;
        sb.AppendLine(Loc.Get("Post.Contact.Query",
            best.Tag,
            ContactPost.FnPerMetre(best).ToString("G4", CultureInfo.InvariantCulture),
            ContactPost.FtPerMetre(best).ToString("G4", CultureInfo.InvariantCulture),
            ContactPost.OpeningMm(best).ToString("G4", CultureInfo.InvariantCulture)));
    }


    /// <summary>渗流拾取：节点总水头/压力水头/孔压 + 所在单元梯度与 Darcy 流速。</summary>
    public static string DescribeSeepage(PostData d, PostTarget t, double x, double y, PostQuantity q)
    {
        var sb = new StringBuilder();
        if (NearestResultNode(d, t, x, y) is not long n) return Loc.Get("Post.Query.Miss");
        var p = d.Nodes[n];
        var h = t.Head[n];
        var hp = t.PressureHead.TryGetValue(n, out var hp0) ? hp0 : Math.Max(0, h - p.Y);
        var u = t.PoreSeep.GetValueOrDefault(n);
        sb.AppendLine(Loc.Get("Post.Query.Click", x, y, t.Name));
        sb.AppendLine(Loc.Get("Post.Query.SeepNode", n, p.X, p.Y, h, hp, u * 1e-3));
        var field = PostService.NodalField(d, t, q);
        sb.AppendLine(Loc.Get("Post.Query.Nodal", n, PostService.Label(q, false), field.GetValueOrDefault(n) * PostService.Unit(q)));
        if (FindCell(d, x, y) is { } cell)
        {
            var (tag, reg) = cell;
            var g = t.Grad.GetValueOrDefault(tag);
            var v = t.Velocity.GetValueOrDefault(tag);
            sb.AppendLine(Loc.Get("Post.Query.SeepElem", tag, reg,
                Math.Sqrt((g.Ix)*(g.Ix)+(g.Iy)*(g.Iy)), g.Ix, g.Iy,
                Math.Sqrt((v.Vx)*(v.Vx)+(v.Vy)*(v.Vy)), v.Vx, v.Vy));
        }
        else sb.AppendLine(Loc.Get("Post.Query.Miss"));
        return sb.ToString().TrimEnd();
    }

    /// <summary>节点场的极值节点：(minNode, minValue, maxNode, maxValue)，SI。</summary>
    public static (long MinNode, double Min, long MaxNode, double Max)? Extremes(Dictionary<long, double> field)
    {
        if (field.Count == 0) return null;
        var mn = field.MinBy(kv => kv.Value); var mx = field.MaxBy(kv => kv.Value);
        return (mn.Key, mn.Value, mx.Key, mx.Value);
    }
}
