using System.Windows.Media;
using Geo2D.App.Services;

namespace Geo2D.App.Post;

/// <summary>云图物理量。</summary>
public enum PostQuantity { Ux, Uy, UMag, Sxx, Syy, Txy, S1, S3, SxxTotal, SyyTotal, PorePressure, TotalHead, PressureHead, HydraulicGradient, DarcyVelocity }

/// <summary>后处理纯计算（无 UI）：物理量、节点平均、主应力、孔压/有效应力、色阶。</summary>
public static class PostService
{
    public static string Label(PostQuantity q, bool water) => q switch
    {
        PostQuantity.Ux => Loc.Get("Post.Q.Ux"), PostQuantity.Uy => Loc.Get("Post.Q.Uy"), PostQuantity.UMag => Loc.Get("Post.Q.UMag"),
        PostQuantity.Sxx => water ? Loc.Get("Post.Q.SxxW") : Loc.Get("Post.Q.Sxx"), PostQuantity.Syy => water ? Loc.Get("Post.Q.SyyW") : Loc.Get("Post.Q.Syy"),
        PostQuantity.Txy => Loc.Get("Post.Q.Txy"), PostQuantity.S1 => water ? Loc.Get("Post.Q.S1W") : Loc.Get("Post.Q.S1"), PostQuantity.S3 => water ? Loc.Get("Post.Q.S3W") : Loc.Get("Post.Q.S3"),
        PostQuantity.SxxTotal => Loc.Get("Post.Q.SxxT"), PostQuantity.SyyTotal => Loc.Get("Post.Q.SyyT"), PostQuantity.PorePressure => Loc.Get("Post.Q.U"), PostQuantity.TotalHead => Loc.Get("Post.Q.TotalHead"), PostQuantity.PressureHead => Loc.Get("Post.Q.PressureHead"), PostQuantity.HydraulicGradient => Loc.Get("Post.Q.Grad"), PostQuantity.DarcyVelocity => Loc.Get("Post.Q.DarcyV"), _ => q.ToString()
    };

    /// <summary>渗流结果只给渗流量；力学结果给位移/应力（有水位时含孔压/总应力），不含渗流专用量。</summary>
    public static IReadOnlyList<PostQuantity> Available(PostData d) => Available(d, null);

    /// <summary>按当前目标（优先）或数据集类型返回可用物理量列表。</summary>
    public static IReadOnlyList<PostQuantity> Available(PostData d, PostTarget? t)
    {
        var isSeepage = t?.IsSeepage ?? d.IsSeepage;
        if (isSeepage)
            return new[] { PostQuantity.TotalHead, PostQuantity.PressureHead, PostQuantity.PorePressure, PostQuantity.HydraulicGradient, PostQuantity.DarcyVelocity };
        var all = Enum.GetValues<PostQuantity>().Where(q => q is not (PostQuantity.TotalHead or PostQuantity.PressureHead or PostQuantity.HydraulicGradient or PostQuantity.DarcyVelocity));
        return d.HasWater ? all.ToList() : all.Where(q => q is not (PostQuantity.SxxTotal or PostQuantity.SyyTotal or PostQuantity.PorePressure)).ToList();
    }

    public static bool IsNodal(PostQuantity q) => q is PostQuantity.Ux or PostQuantity.Uy or PostQuantity.UMag or PostQuantity.TotalHead or PostQuantity.PressureHead;
    /// <summary>显示单位换算：位移 m→mm，应力 Pa→kPa。</summary>
    public static double Unit(PostQuantity q) => q switch
    {
        PostQuantity.Ux or PostQuantity.Uy or PostQuantity.UMag => 1000.0, // m → mm
        PostQuantity.TotalHead or PostQuantity.PressureHead => 1.0,        // m
        PostQuantity.HydraulicGradient => 1.0,                              // —
        PostQuantity.DarcyVelocity => 1.0,                                  // m/s
        _ => 1e-3                                                           // Pa → kPa
    };

    /// <summary>主应力（平面内，拉为正）：σ1 = (σx+σy)/2 + R，σ3 = (σx+σy)/2 − R。</summary>
    public static (double S1, double S3) Principal(double sx, double sy, double txy)
    {
        var c = (sx + sy) / 2; var r = Math.Sqrt((sx - sy) * (sx - sy) / 4 + txy * txy);
        return (c + r, c - r);
    }

    /// <summary>静水孔压 u = γw·max(0, h(x) − y)（压为正，Pa）；h = 当前阶段该区域水头（分区水位 / 测压线），否则区域静态水位。</summary>
    public static double Pore(PostData d, long region, double x, double y) =>
        d.HeadAt(region, x) is double h ? d.GammaW * Math.Max(0, h - y) : 0;

    public static double Pore(PostData d, long region, double y) => Pore(d, region, 0.0, y);

    /// <summary>积分点上的物理量（SI）。脚本应力按浮重度计算 = 有效应力；总应力 = σ' − u。</summary>
    public static double AtGauss(PostData d, long region, GaussPoint g, PostQuantity q) => q switch
    {
        PostQuantity.Sxx => g.Sxx, PostQuantity.Syy => g.Syy, PostQuantity.Txy => g.Txy,
        PostQuantity.S1 => Principal(g.Sxx, g.Syy, g.Txy).S1, PostQuantity.S3 => Principal(g.Sxx, g.Syy, g.Txy).S3,
        PostQuantity.SxxTotal => g.Sxx - Pore(d, region, g.X, g.Y), PostQuantity.SyyTotal => g.Syy - Pore(d, region, g.X, g.Y),
        PostQuantity.PorePressure => Pore(d, region, g.X, g.Y), _ => 0
    };

    /// <summary>单元值（积分点平均，SI；主应力 = 平均应力的主值）。</summary>
    public static double ElementValue(PostData d, PostTarget t, long etag, long region, PostQuantity q)
    {
        if (q == PostQuantity.HydraulicGradient)
            return t.Grad.TryGetValue(etag, out var g) ? Math.Sqrt((g.Ix)*(g.Ix)+(g.Iy)*(g.Iy)) : 0;
        if (q == PostQuantity.DarcyVelocity)
            return t.Velocity.TryGetValue(etag, out var v) ? Math.Sqrt((v.Vx)*(v.Vx)+(v.Vy)*(v.Vy)) : 0;
        if (!t.Gauss.TryGetValue(etag, out var gs) || gs.Count == 0) return 0;
        if (q is PostQuantity.S1 or PostQuantity.S3)
        {   // 主应力取积分点平均应力的主值（与 VTU sigma_1/sigma_3 一致）
            var p = Principal(gs.Average(g => g.Sxx), gs.Average(g => g.Syy), gs.Average(g => g.Txy));
            return q == PostQuantity.S1 ? p.S1 : p.S3;
        }
        return gs.Average(g => AtGauss(d, region, g, q));
    }

    /// <summary>节点值（SI）：位移直接取；应力 = 相邻单元值的平均。</summary>
    public static Dictionary<long, double> NodalField(PostData d, PostTarget t, PostQuantity q)
    {
        var res = new Dictionary<long, double>();
        // 渗流节点场：总水头 / 压力水头 / 孔压（直接取脚本写出的节点量）
        if (t.IsSeepage && q is PostQuantity.TotalHead or PostQuantity.PressureHead or PostQuantity.PorePressure)
        {
            var src = q == PostQuantity.TotalHead ? t.Head
                : q == PostQuantity.PressureHead ? t.PressureHead
                : t.PoreSeep;
            foreach (var (n, v) in src) res[n] = v;
            // 压力水头缺失时由 h−y 补算
            if (q == PostQuantity.PressureHead && res.Count == 0 && t.Head.Count > 0)
                foreach (var (n, h) in t.Head)
                    if (d.Nodes.TryGetValue(n, out var xy)) res[n] = Math.Max(0, h - xy.Y);
            return res;
        }
        if (IsNodal(q))
        {
            // 施工阶段：只取激活单元上的节点（已开挖土体的孤立节点不参与云图/极值）
            var live = t.Inactive.Count > 0 ? d.Cells.SelectMany(c => c.Conn).ToHashSet() : null;
            foreach (var (n, (ux, uy)) in t.Disp)
                if (d.Nodes.ContainsKey(n) && (live == null || live.Contains(n)))
                    res[n] = q == PostQuantity.Ux ? ux : q == PostQuantity.Uy ? uy : Math.Sqrt(ux * ux + uy * uy);
            return res;
        }
        // 单元量 → 节点平均：应力 / 渗流水力梯度 / Darcy 流速
        var cnt = new Dictionary<long, int>();
        foreach (var (tag, conn, reg) in d.Cells)
        {
            var v = ElementValue(d, t, tag, reg, q);
            foreach (var n in conn) { res[n] = res.GetValueOrDefault(n) + v; cnt[n] = cnt.GetValueOrDefault(n) + 1; }
        }
        foreach (var n in cnt.Keys) res[n] /= cnt[n];
        return res;
    }

    /// <summary>：levels 个等分区间（≥2），蓝→青→绿→黄→红。</summary>
    public static List<Color> LevelColors(int levels)
    {
        levels = Math.Clamp(levels, 2, 64);
        var list = new List<Color>();
        for (int i = 0; i < levels; i++)
        {
            var t = levels == 1 ? 0 : (double)i / (levels - 1);
            list.Add(Jet(t));
        }
        return list;
    }

    public static Color Jet(double t)
    {
        t = Math.Clamp(t, 0, 1);
        double r = Math.Clamp(1.5 - Math.Abs(4 * t - 3), 0, 1), g = Math.Clamp(1.5 - Math.Abs(4 * t - 2), 0, 1), b = Math.Clamp(1.5 - Math.Abs(4 * t - 1), 0, 1);
        return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
    }

    /// <summary>值 → 色阶参数 u∈[0,1]（超出范围截断）。</summary>
    public static double ToU(double v, double min, double max) => max > min ? Math.Clamp((v - min) / (max - min), 0.0005, 0.9995) : 0.5;

    /// <summary>值所在色阶区间号。</summary>
    public static int LevelOf(double v, double min, double max, int levels) => Math.Min(levels - 1, (int)Math.Floor(ToU(v, min, max) * levels));

    /// <summary>自动变形放大系数：最大位移显示为模型尺寸的 5%。</summary>
    public static double AutoScale(PostData d, PostTarget t)
    {
        if (d.Nodes.Count == 0) return 1;
        var span = Math.Max(d.Nodes.Values.Max(p => p.X) - d.Nodes.Values.Min(p => p.X), d.Nodes.Values.Max(p => p.Y) - d.Nodes.Values.Min(p => p.Y));
        var um = t.Disp.Values.Select(u => Math.Sqrt(u.Ux * u.Ux + u.Uy * u.Uy)).DefaultIfEmpty(0).Max();
        return um > 1e-15 ? 0.05 * span / um : 1;
    }
}
