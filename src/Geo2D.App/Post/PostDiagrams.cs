using System.Globalization;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.Post;

public enum DiagramKind { None, M, V, N }

/// <summary>结构内力图：沿桩/墙画 M/V/N，支撑/锚杆轴力，每构件最大值标注。</summary>
public static class PostDiagrams
{
    public static string Label(DiagramKind k) => k switch
    {
        DiagramKind.M => Loc.Get("Post.D.M"), DiagramKind.V => Loc.Get("Post.D.V"), DiagramKind.N => Loc.Get("Post.D.N"), _ => Loc.Get("Post.D.None")
    };

    public static string Symbol(DiagramKind k) => k.ToString();

    public static double Value((double N, double V, double M) f, DiagramKind k) => k switch
    {
        DiagramKind.M => f.M, DiagramKind.V => f.V, DiagramKind.N => f.N, _ => 0
    };

    /// <summary>该内力图是否适用于构件（M/V 仅梁；N 所有构件）。</summary>
    public static bool Applies(MemberResult m, DiagramKind k) => k == DiagramKind.N || (k != DiagramKind.None && m.IsBeam);

    /// <summary>构件端点内力序列：(x, y, 值[N 或 N·m])，沿单元顺序 i→j 端。</summary>
    public static List<(double X, double Y, double V)> Ends(MemberResult m, DiagramKind k)
    {
        var r = new List<(double, double, double)>();
        foreach (var e in m.Elements)
        {
            r.Add((e.Xi, e.Yi, Value(e.AtI, k)));
            r.Add((e.Xj, e.Yj, Value(e.AtJ, k)));
        }
        return r;
    }

    public static double MaxAbs(PostTarget t, DiagramKind k) =>
        t.Members.Where(m => Applies(m, k)).SelectMany(m => Ends(m, k)).Select(p => Math.Abs(p.V)).DefaultIfEmpty(0).Max();

    /// <summary>自动比例：最大值画成模型尺寸的 8%。</summary>
    public static double AutoScale(PostData d, PostTarget t, DiagramKind k)
    {
        var mx = MaxAbs(t, k);
        if (mx <= 0 || d.Nodes.Count == 0) return 0;
        var xs = d.Nodes.Values.Select(p => p.X).ToList(); var ys = d.Nodes.Values.Select(p => p.Y).ToList();
        var ext = Math.Max(xs.Max() - xs.Min(), ys.Max() - ys.Min());
        return 0.08 * ext / mx;
    }

    public static void Draw(SceneModel scene, PostData d, PostTarget t, DiagramKind k, double scale, bool labels)
    {
        if (k == DiagramKind.None || scale <= 0) return;
        var outline = new SceneLineGroup { Color = Color.FromRgb(0x10, 0x10, 0x10), Thickness = 1.6 };
        var pos = new SceneFillGroup { Color = Color.FromArgb(0xB0, 0xE0, 0x40, 0x30) };
        var neg = new SceneFillGroup { Color = Color.FromArgb(0xB0, 0x30, 0x60, 0xE0) };
        double unit = 1e-3;
        foreach (var m in t.Members.Where(m => Applies(m, k)))
        {
            foreach (var e in m.Elements)
            {
                var L = e.Length; if (L <= 0) continue;
                double nx = -(e.Yj - e.Yi) / L, ny = (e.Xj - e.Xi) / L;
                double vi = Value(e.AtI, k), vj = Value(e.AtJ, k);
                var a = new Point3D(e.Xi, e.Yi, 0.02); var b = new Point3D(e.Xj, e.Yj, 0.02);
                var ai = new Point3D(e.Xi + nx * vi * scale, e.Yi + ny * vi * scale, 0.02);
                var bj = new Point3D(e.Xj + nx * vj * scale, e.Yj + ny * vj * scale, 0.02);
                outline.Points.Add(ai); outline.Points.Add(bj);
                outline.Points.Add(a); outline.Points.Add(ai);
                outline.Points.Add(b); outline.Points.Add(bj);
                // 填充（符号变化时在零点拆分）
                if (vi * vj >= 0)
                {
                    var g = (vi + vj) >= 0 ? pos : neg;
                    g.Triangles.Add(a); g.Triangles.Add(b); g.Triangles.Add(bj);
                    g.Triangles.Add(a); g.Triangles.Add(bj); g.Triangles.Add(ai);
                }
                else
                {
                    var s = vi / (vi - vj);
                    var z = new Point3D(e.Xi + s * (e.Xj - e.Xi), e.Yi + s * (e.Yj - e.Yi), 0.02);
                    var gi = vi > 0 ? pos : neg; var gj = vj > 0 ? pos : neg;
                    gi.Triangles.Add(a); gi.Triangles.Add(z); gi.Triangles.Add(ai);
                    gj.Triangles.Add(z); gj.Triangles.Add(b); gj.Triangles.Add(bj);
                }
            }
            if (labels)
            {
                var ends = Ends(m, k);
                if (ends.Count == 0) continue;
                var mx = ends.MaxBy(p => Math.Abs(p.V));
                var e0 = m.Elements[0]; var L0 = Math.Max(e0.Length, 1e-12);
                double nx = -(e0.Yj - e0.Yi) / L0, ny = (e0.Xj - e0.Xi) / L0;
                var txt = $"{m.Name} {Symbol(k)}max={(mx.V * unit).ToString("0.##", CultureInfo.InvariantCulture)}";
                scene.Labels.Add(new SceneLabel(mx.X + nx * mx.V * scale, mx.Y + ny * mx.V * scale, txt, Color.FromRgb(0xFF, 0xFF, 0x60)));
            }
        }
        if (pos.Triangles.Count > 0) scene.PostFills.Add(pos);
        if (neg.Triangles.Count > 0) scene.PostFills.Add(neg);
        if (outline.Points.Count > 0) scene.LineGroups.Add(outline);
    }
}
