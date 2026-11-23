namespace Geo2D.App.Geometry;

/// <summary>平面图的一条输入边：Key = 外部 ID（geo_edge），U/V = 端点顶点 ID，Curve 方向 U→V。</summary>
public readonly record struct GraphEdge(long Key, long U, long V, Curve Curve);

/// <summary>有向边引用：Fwd=true 表示沿 Curve 方向（U→V）。</summary>
public readonly record struct DirEdge(long Key, bool Fwd)
{
    public long Signed => Fwd ? Key : -Key;
}

/// <summary>一个面：外环（逆时针）+ 孔（顺时针）。Area = 外环面积 - 孔面积。</summary>
public sealed class FoundFace
{
    public List<DirEdge> Outer { get; } = new();
    public List<List<DirEdge>> Holes { get; } = new();
    public double OuterArea { get; set; }
    public double Area { get; set; }
    /// <summary>外环所属连通分量编号。</summary>
    public int Component { get; set; }
}

public sealed class FaceResult
{
    public List<FoundFace> Faces { get; } = new();
    /// <summary>未闭合（悬挂 / 桥接）的边。</summary>
    public List<long> Open { get; } = new();
    /// <summary>未被任何新面收为孔的连通分量外边界（顺时针），供宿主挂到已有区域上作孔。</summary>
    public List<List<DirEdge>> FreeOuterBoundaries { get; } = new();
}

/// <summary>
/// 线生成面：平面图最小闭合环搜索（半边结构 + 每个顶点按出射切线角排序，左手面遍历）。
/// 输入边必须已在交点处打断（端点相接，内部不相交）。支持直线与劣弧（弧的出射方向用切线+曲率区分）。
/// 悬挂边与桥接边被剔除并报告；某连通分量完全位于另一分量的有界面内时，成为该面的孔（面套面挖孔）。
/// 已作为更大面孔的内闭合图案不再单独成面（矩形内圆 → 仅挖孔矩形面，不生成圆面）。
/// 纯函数，无 UI/数据库依赖。
/// </summary>
public static class FaceFinder
{
    public static FaceResult Find(IReadOnlyList<GraphEdge> input)
    {
        var res = new FaceResult();
        // 去掉自环/零长与重复边
        var edges = new List<GraphEdge>();
        foreach (var e in input)
        {
            if (e.U == e.V || e.Curve.Length < 1e-12) { res.Open.Add(e.Key); continue; }
            if (edges.Any(x => x.Key == e.Key)) continue;
            edges.Add(e);
        }

        while (true)
        {
            // 1) 迭代剔除度为 1 的悬挂边
            bool pruned;
            do
            {
                pruned = false;
                var deg = new Dictionary<long, int>();
                foreach (var e in edges) { deg[e.U] = deg.GetValueOrDefault(e.U) + 1; deg[e.V] = deg.GetValueOrDefault(e.V) + 1; }
                var dang = edges.Where(e => deg[e.U] == 1 || deg[e.V] == 1).ToList();
                if (dang.Count > 0) { pruned = true; foreach (var d in dang) { res.Open.Add(d.Key); edges.Remove(d); } }
            } while (pruned);

            var cycles = Trace(edges);
            // 2) 桥接边：同一个环中正反各走一次 → 剔除后重来
            var bridges = cycles.SelectMany(c => c.GroupBy(d => d.Key).Where(g => g.Count() > 1).Select(g => g.Key)).Distinct().ToList();
            if (bridges.Count > 0)
            {
                foreach (var b in bridges) { res.Open.Add(b); edges.RemoveAll(e => e.Key == b); }
                continue;
            }
            Build(edges, cycles, res);
            return res;
        }
    }

    // ------------------------------------------------------------------ 遍历
    private sealed record Half(GraphEdge E, bool Fwd, long From, long To, double Ang);

    private static List<List<DirEdge>> Trace(List<GraphEdge> edges)
    {
        var halves = new List<Half>();
        foreach (var e in edges)
        {
            halves.Add(new Half(e, true, e.U, e.V, OutAngle(e.Curve, true)));
            halves.Add(new Half(e, false, e.V, e.U, OutAngle(e.Curve, false)));
        }
        var outAt = halves.GroupBy(h => h.From).ToDictionary(g => g.Key, g => g.OrderBy(h => h.Ang).ToList());
        var used = new HashSet<(long, bool)>();
        var cycles = new List<List<DirEdge>>();
        foreach (var h0 in halves)
        {
            if (used.Contains((h0.E.Key, h0.Fwd))) continue;
            var cyc = new List<DirEdge>();
            var h = h0; int guard = 0;
            while (used.Add((h.E.Key, h.Fwd)))
            {
                cyc.Add(new DirEdge(h.E.Key, h.Fwd));
                var list = outAt[h.To];
                // 到达 v 后：取孪生半边在 v 处按角度排序的前一条（顺时针下一条）→ 面在左侧
                int i = list.FindIndex(x => x.E.Key == h.E.Key && x.Fwd != h.Fwd);
                h = list[(i - 1 + list.Count) % list.Count];
                if (++guard > 1_000_000) break;
            }
            if (cyc.Count > 0) cycles.Add(cyc);
        }
        return cycles;
    }

    /// <summary>出射方向角：直线取方向；圆弧取切线并加入微小曲率偏移（区分与直线相切的情况）。</summary>
    private static double OutAngle(Curve c, bool fwd)
    {
        var cc = fwd ? c : c.Reverse();
        if (!cc.IsArc) { var d = cc.B - cc.A; return Math.Atan2(d.Y, d.X); }
        var r = cc.A - cc.C!.Value; var s = Math.Sign(cc.Sweep);
        var tan = new V2(-r.Y * s, r.X * s);
        var ang = Math.Atan2(tan.Y, tan.X);
        // 逆时针弧向左弯：角度略大；顺时针弧略小
        return ang + s * 1e-7;
    }

    // ------------------------------------------------------------------ 面积 / 包含
    public static double SignedArea(IReadOnlyList<DirEdge> cyc, IReadOnlyDictionary<long, Curve> cs)
    {
        double a = 0;
        foreach (var d in cyc)
        {
            var c = d.Fwd ? cs[d.Key] : cs[d.Key].Reverse();
            a += 0.5 * c.A.Cross(c.B);
            if (c.IsArc) { var sw = c.Sweep; a += 0.5 * c.R * c.R * (sw - Math.Sin(sw)); }
        }
        return a;
    }

    public static List<V2> Polygon(IReadOnlyList<DirEdge> cyc, IReadOnlyDictionary<long, Curve> cs, int nArc = 48)
    {
        var pts = new List<V2>();
        foreach (var d in cyc)
        {
            var c = d.Fwd ? cs[d.Key] : cs[d.Key].Reverse();
            var t = c.Tessellate(nArc);
            pts.AddRange(t.Take(t.Count - 1));
        }
        return pts;
    }

    public static bool PointInPolygon(V2 p, IReadOnlyList<V2> poly)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
        {
            var a = poly[i]; var b = poly[j];
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }

    /// <summary>环内部一点：首边中点向左偏移一个小量（逆时针环左侧为内部）。</summary>
    public static V2 InteriorPoint(IReadOnlyList<DirEdge> cyc, IReadOnlyDictionary<long, Curve> cs)
    {
        var poly = Polygon(cyc, cs);
        double scale = 0; foreach (var q in poly) scale = Math.Max(scale, Math.Max(Math.Abs(q.X), Math.Abs(q.Y)));
        foreach (var d in cyc)
        {
            var c = d.Fwd ? cs[d.Key] : cs[d.Key].Reverse();
            var m = c.Mid; var t = (c.At(0.5001) - c.At(0.4999)).Unit;
            var left = new V2(-t.Y, t.X);
            foreach (var eps in new[] { 1e-6, 1e-4, 1e-3 })
            {
                var q = m + left * (eps * Math.Max(1, Math.Min(scale, c.Length * 1e3)));
                if (PointInPolygon(q, poly)) return q;
            }
        }
        return poly[0];
    }

    private static void Build(List<GraphEdge> edges, List<List<DirEdge>> cycles, FaceResult res)
    {
        var cs = edges.ToDictionary(e => e.Key, e => e.Curve);
        // 连通分量
        var comp = new Dictionary<long, int>(); int nc = 0;
        var adj = new Dictionary<long, List<long>>();
        foreach (var e in edges) { (adj.TryGetValue(e.U, out var a) ? a : adj[e.U] = new()).Add(e.V); (adj.TryGetValue(e.V, out var b) ? b : adj[e.V] = new()).Add(e.U); }
        foreach (var v in adj.Keys)
        {
            if (comp.ContainsKey(v)) continue;
            var st = new Stack<long>(); st.Push(v); comp[v] = nc;
            while (st.Count > 0) foreach (var w in adj[st.Pop()]) if (comp.TryAdd(w, nc)) st.Push(w);
            nc++;
        }
        var edgeComp = edges.ToDictionary(e => e.Key, e => comp[e.U]);

        var faces = new List<(FoundFace F, List<V2> Poly)>();
        var outers = new List<(List<DirEdge> C, int Comp, V2 P)>();
        foreach (var c in cycles)
        {
            var a = SignedArea(c, cs);
            int k = edgeComp[c[0].Key];
            if (a > 1e-12)
            {
                var f = new FoundFace { OuterArea = a, Area = a, Component = k };
                f.Outer.AddRange(c);
                faces.Add((f, Polygon(c, cs)));
            }
            else outers.Add((c, k, cs[c[0].Key].Mid));
        }
        // 面套面：分量外边界落在别的分量的有界面内 → 最小的那个面挖孔
        foreach (var (c, k, p) in outers)
        {
            var host = faces.Where(f => f.F.Component != k && PointInPolygon(p, f.Poly)).OrderBy(f => f.F.OuterArea).FirstOrDefault();
            if (host.F != null)
            {
                host.F.Holes.Add(c);
                host.F.Area += SignedArea(c, cs); // 顺时针为负
            }
            else res.FreeOuterBoundaries.Add(c);
        }
        // 内图案只作孔：外环边集已等于某更大面孔边集时，丢弃该面（框选外+内线只生成带孔外面）
        var holeKeys = faces.SelectMany(f => f.F.Holes)
            .Select(h => h.Select(d => d.Key).ToHashSet())
            .ToList();
        if (holeKeys.Count > 0)
        {
            faces.RemoveAll(f =>
            {
                var ok = f.F.Outer.Select(d => d.Key).ToHashSet();
                return holeKeys.Any(hk => hk.SetEquals(ok));
            });
        }
        res.Faces.AddRange(faces.Select(f => f.F));
    }
}
