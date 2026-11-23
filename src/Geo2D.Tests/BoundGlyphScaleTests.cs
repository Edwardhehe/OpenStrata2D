using System;
using System.Linq;
using System.Windows.Media;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>边界/荷载/水头视口标记：落在 FE 节点，且尺寸随典型网格边长。</summary>
public class BoundGlyphScaleTests
{
    static (ProjectData p, MeshGeometryData mesh, long bottomId, long topId) RectMesh()
    {
        var p = new ProjectData();
        new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        var mesh = new MeshGeometryData();
        // 粗网格：边长约 5
        mesh.Nodes[1] = (0, 0, 0);
        mesh.Nodes[2] = (10, 0, 0);
        mesh.Nodes[3] = (10, 5, 0);
        mesh.Nodes[4] = (0, 5, 0);
        mesh.Nodes[5] = (5, 0, 0);
        mesh.Nodes[6] = (10, 2.5, 0);
        mesh.Nodes[7] = (5, 5, 0);
        mesh.Nodes[8] = (0, 2.5, 0);
        mesh.Edges.Add((1, 5)); mesh.Edges.Add((5, 2));
        mesh.Edges.Add((2, 6)); mesh.Edges.Add((6, 3));
        mesh.Edges.Add((3, 7)); mesh.Edges.Add((7, 4));
        mesh.Edges.Add((4, 8)); mesh.Edges.Add((8, 1));
        mesh.Elements.Add((1, 5, 9, 8)); // will miss node 9 — use tri
        mesh.Elements.Clear();
        mesh.Elements.Add((1, 5, 8, null));
        mesh.Elements.Add((5, 2, 6, null));

        var bottom = p.Edges.First(e =>
        {
            var a = p.Points.First(q => q.Id == e.StartId);
            var b = p.Points.First(q => q.Id == e.EndId);
            return Math.Abs(a.Y) < 1e-9 && Math.Abs(b.Y) < 1e-9;
        });
        var top = p.Edges.First(e =>
        {
            var a = p.Points.First(q => q.Id == e.StartId);
            var b = p.Points.First(q => q.Id == e.EndId);
            return Math.Abs(a.Y - 5) < 1e-9 && Math.Abs(b.Y - 5) < 1e-9;
        });
        p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = bottom.Id, NodeCount = 3, NodeIdsJson = "[1,5,2]" });
        p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = top.Id, NodeCount = 3, NodeIdsJson = "[4,7,3]" });
        return (p, mesh, bottom.Id, top.Id);
    }

    static double MaxSegLen(SceneLineGroup g)
    {
        double m = 0;
        var pts = g.Points;
        for (int i = 0; i + 1 < pts.Count; i += 2)
        {
            var a = pts[i]; var b = pts[i + 1];
            var L = Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
            if (L > m) m = L;
        }
        return m;
    }

    [Fact]
    public void GlyphSize_Tracks_MeshEdge_Not_Only_ModelExtent()
    {
        var (p, mesh, bottomId, _) = RectMesh();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "fix", Target = $"E{bottomId}", Type = "fixed", Group = BoundGroups.Default
        });
        var scene = new SceneBuilder().Build(p, mesh, visibility: null);
        var magenta = scene.LineGroups.Where(g => g.Color.R == 0xFF && g.Color.G == 0x40 && g.Color.B == 0xFF).ToList();
        Assert.NotEmpty(magenta);
        var maxL = magenta.Max(MaxSegLen);
        // 典型边长 ~2.5–5；符号应约 0.4×边长量级，远小于模型跨度 10
        Assert.InRange(maxL, 0.4, 4.5);
        Assert.True(maxL < 8.0, $"glyph too large vs mesh: {maxL}");
    }

    [Fact]
    public void DispGlyph_OnFeNodes_DistinctColor_And_HasLabel()
    {
        var (p, mesh, _, topId) = RectMesh();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "disp_top", Target = $"E{topId}", Type = "disp",
            Ux = 0.01, Uy = -0.005, Group = BoundGroups.Default, CaseId = 1
        });
        var scene = new SceneBuilder().Build(p, mesh, visibility: null);
        var teal = scene.LineGroups.Where(g => g.Color.R == 0x00 && g.Color.G == 0xD4 && g.Color.B == 0xC8).ToList();
        Assert.NotEmpty(teal);
        var pts = teal.SelectMany(g => g.Points).ToList();
        Assert.Contains(pts, q => Math.Abs(q.Y - 5) < 0.8);
        Assert.DoesNotContain(pts, q => Math.Abs(q.Y) < 0.2); // 不在底边
        Assert.Contains(scene.Labels, lb => lb.Text.Contains("ux=") && lb.Text.Contains("uy="));
    }

    [Fact]
    public void NodalHead_And_SeepageFace_Glyphs_On_FeNodes()
    {
        var (p, mesh, bottomId, topId) = RectMesh();
        p.SeepageBcs.Add(new SeepageBcModel
        {
            Id = 1, Name = "h", Kind = "nodal_head", Target = $"E{topId}", Value = -2
        });
        p.SeepageBcs.Add(new SeepageBcModel
        {
            Id = 2, Name = "sf", Kind = "seepage_face", Target = $"E{bottomId}"
        });
        var scene = new SceneBuilder().Build(p, mesh, visibility: null);
        var head = scene.LineGroups.Where(g => g.Color.R == 0x20 && g.Color.G == 0xB0 && g.Color.B == 0xFF).ToList();
        var seep = scene.LineGroups.Where(g => g.Color.R == 0x40 && g.Color.G == 0xE0 && g.Color.B == 0xA0).ToList();
        Assert.NotEmpty(head);
        Assert.NotEmpty(seep);
        Assert.Contains(head.SelectMany(g => g.Points), q => Math.Abs(q.Y - 5) < 1.0);
        Assert.Contains(seep.SelectMany(g => g.Points), q => Math.Abs(q.Y) < 1.2);
        Assert.Contains(scene.Labels, lb => lb.Text.StartsWith("H="));
        Assert.Contains(scene.Labels, lb => lb.Text == "SF");
    }

    /// <summary>最长线段的 |Δx|,|Δy|：链杆杆身应明显长于铰圈/支座阴影。</summary>
    static (double AbsDx, double AbsDy, double Len) LongestSeg(SceneLineGroup g)
    {
        double best = 0, bdx = 0, bdy = 0;
        var pts = g.Points;
        for (int i = 0; i + 1 < pts.Count; i += 2)
        {
            var a = pts[i]; var b = pts[i + 1];
            double dx = Math.Abs(a.X - b.X), dy = Math.Abs(a.Y - b.Y);
            double L = Math.Sqrt(dx * dx + dy * dy);
            if (L > best) { best = L; bdx = dx; bdy = dy; }
        }
        return (bdx, bdy, best);
    }

    static (int Horiz, int Vert) CountAxisSegs(SceneLineGroup g, double minLen)
    {
        int h = 0, v = 0;
        var pts = g.Points;
        for (int i = 0; i + 1 < pts.Count; i += 2)
        {
            var a = pts[i]; var b = pts[i + 1];
            double dx = Math.Abs(a.X - b.X), dy = Math.Abs(a.Y - b.Y);
            double L = Math.Sqrt(dx * dx + dy * dy);
            if (L < minLen) continue;
            if (dx > dy * 1.5) h++;
            else if (dy > dx * 1.5) v++;
        }
        return (h, v);
    }

    static (double Dx, double Dy) DominantExtent(SceneLineGroup g)
    {
        double minX = double.PositiveInfinity, maxX = double.NegativeInfinity;
        double minY = double.PositiveInfinity, maxY = double.NegativeInfinity;
        foreach (var p in g.Points)
        {
            if (p.X < minX) minX = p.X; if (p.X > maxX) maxX = p.X;
            if (p.Y < minY) minY = p.Y; if (p.Y > maxY) maxY = p.Y;
        }
        return (maxX - minX, maxY - minY);
    }

    [Fact]
    public void FixUx_Draws_Horizontal_ChainRod()
    {
        var (p, mesh, bottomId, _) = RectMesh();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "roller_x", Target = $"E{bottomId}", Type = "fix_ux", Group = BoundGroups.Default
        });
        var scene = new SceneBuilder().Build(p, mesh, visibility: null);
        var magenta = scene.LineGroups.Where(g => g.Color.R == 0xFF && g.Color.G == 0x40 && g.Color.B == 0xFF).ToList();
        Assert.NotEmpty(magenta);
        var (adx, ady, _) = LongestSeg(magenta[0]);
        Assert.True(adx > ady * 2, $"fix_ux longest seg should be horizontal: dx={adx} dy={ady}");
    }

    [Fact]
    public void FixUy_Draws_Vertical_ChainRod()
    {
        var (p, mesh, bottomId, _) = RectMesh();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "roller_y", Target = $"E{bottomId}", Type = "fix_uy", Group = BoundGroups.Default
        });
        var scene = new SceneBuilder().Build(p, mesh, visibility: null);
        var magenta = scene.LineGroups.Where(g => g.Color.R == 0xFF && g.Color.G == 0x40 && g.Color.B == 0xFF).ToList();
        Assert.NotEmpty(magenta);
        var (adx, ady, _) = LongestSeg(magenta[0]);
        Assert.True(ady > adx * 2, $"fix_uy longest seg should be vertical: dx={adx} dy={ady}");
    }

    [Fact]
    public void Disp_OnlyUx_Horizontal_ChainRod_LabelUxOnly()
    {
        var (p, mesh, _, topId) = RectMesh();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "disp_x", Target = $"E{topId}", Type = "disp",
            Ux = 0.01, Uy = null, Group = BoundGroups.Default, CaseId = 1
        });
        var scene = new SceneBuilder().Build(p, mesh, visibility: null);
        var teal = scene.LineGroups.Where(g => g.Color.R == 0x00 && g.Color.G == 0xD4 && g.Color.B == 0xC8).ToList();
        Assert.NotEmpty(teal);
        var (adx, ady, _) = LongestSeg(teal[0]);
        Assert.True(adx > ady * 2, $"disp-only-UX longest seg horizontal: dx={adx} dy={ady}");
        Assert.Contains(scene.Labels, lb => lb.Text.Contains("ux=") && !lb.Text.Contains("uy="));
    }

    [Fact]
    public void Disp_OnlyUy_Vertical_ChainRod_LabelUyOnly()
    {
        var (p, mesh, _, topId) = RectMesh();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "disp_y", Target = $"E{topId}", Type = "disp",
            Ux = null, Uy = -0.005, Group = BoundGroups.Default, CaseId = 1
        });
        var scene = new SceneBuilder().Build(p, mesh, visibility: null);
        var teal = scene.LineGroups.Where(g => g.Color.R == 0x00 && g.Color.G == 0xD4 && g.Color.B == 0xC8).ToList();
        Assert.NotEmpty(teal);
        var (adx, ady, _) = LongestSeg(teal[0]);
        Assert.True(ady > adx * 2, $"disp-only-UY longest seg vertical: dx={adx} dy={ady}");
        Assert.Contains(scene.Labels, lb => lb.Text.Contains("uy=") && !lb.Text.Contains("ux="));
    }

    [Fact]
    public void Disp_BothEmpty_NoChainRod_NoLabel()
    {
        var (p, mesh, _, topId) = RectMesh();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "disp_empty", Target = $"E{topId}", Type = "disp",
            Ux = null, Uy = null, Group = BoundGroups.Default
        });
        var scene = new SceneBuilder().Build(p, mesh, visibility: null);
        var teal = scene.LineGroups.Where(g => g.Color.R == 0x00 && g.Color.G == 0xD4 && g.Color.B == 0xC8).ToList();
        Assert.True(teal.Count == 0 || teal.All(g => g.Points.Count == 0),
            "empty ux/uy must not draw constraint chain rods");
        Assert.DoesNotContain(scene.Labels, lb => lb.Text.Contains("ux=") || lb.Text.Contains("uy="));
    }

    [Fact]
    public void Fixed_Distinct_From_Single_ChainRod()
    {
        var (p, mesh, bottomId, _) = RectMesh();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "fix", Target = $"E{bottomId}", Type = "fixed", Group = BoundGroups.Default
        });
        var sceneFix = new SceneBuilder().Build(p, mesh, visibility: null);
        var magFix = sceneFix.LineGroups.First(g => g.Color.R == 0xFF && g.Color.G == 0x40 && g.Color.B == 0xFF);

        p.Constraints.Clear();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "rx", Target = $"E{bottomId}", Type = "fix_ux", Group = BoundGroups.Default
        });
        var sceneRod = new SceneBuilder().Build(p, mesh, visibility: null);
        var magRod = sceneRod.LineGroups.First(g => g.Color.R == 0xFF && g.Color.G == 0x40 && g.Color.B == 0xFF);

        Assert.True(magFix.Points.Count != magRod.Points.Count ||
                    Math.Abs(DominantExtent(magFix).Dx - DominantExtent(magRod).Dx) > 0.01 ||
                    Math.Abs(DominantExtent(magFix).Dy - DominantExtent(magRod).Dy) > 0.01,
            "fixed glyph must stay distinguishable from single chain rod");
        var (rdx, rdy) = DominantExtent(magRod);
        Assert.True(rdx > rdy * 1.2);
    }
    /// <summary>
    /// 外侧符号须并入场景 Bounds，否则 FitCamera 按网格 AABB 适配后三角/滚轴会落在视口外偶发「消失」。
    /// </summary>
    [Fact]
    public void BoundGlyphs_Expand_SceneBounds_Beyond_MeshAabb()
    {
        var (p, mesh, bottomId, _) = RectMesh();
        var scene0 = new SceneBuilder().Build(p, mesh, visibility: null);
        double h0 = scene0.BoundsHeight;
        double w0 = scene0.BoundsWidth;

        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "roller_y", Target = $"E{bottomId}", Type = "fix_uy", Group = BoundGroups.Default
        });
        var sceneY = new SceneBuilder().Build(p, mesh, visibility: null);
        Assert.True(sceneY.BoundsHeight > h0 + 0.05,
            $"fix_uy outward rod must expand height: before={h0} after={sceneY.BoundsHeight}");

        p.Constraints.Clear();
        // 左边竖边：E 对应 x=0
        var left = p.Edges.First(e =>
        {
            var a = p.Points.First(q => q.Id == e.StartId);
            var b = p.Points.First(q => q.Id == e.EndId);
            return Math.Abs(a.X) < 1e-9 && Math.Abs(b.X) < 1e-9;
        });
        p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = left.Id, NodeCount = 2, NodeIdsJson = "[1,8]" });
        p.Constraints.Add(new ConstraintModel
        {
            Id = 2, Name = "roller_x", Target = $"E{left.Id}", Type = "fix_ux", Group = BoundGroups.Default
        });
        var sceneX = new SceneBuilder().Build(p, mesh, visibility: null);
        Assert.True(sceneX.BoundsWidth > w0 + 0.05,
            $"fix_ux outward rod must expand width: before={w0} after={sceneX.BoundsWidth}");

        var magenta = sceneX.LineGroups.Where(g => g.Color.R == 0xFF && g.Color.G == 0x40 && g.Color.B == 0xFF).ToList();
        Assert.NotEmpty(magenta);
        double gminX = magenta.SelectMany(g => g.Points).Min(q => q.X);
        double gmaxX = magenta.SelectMany(g => g.Points).Max(q => q.X);
        double halfW = sceneX.BoundsWidth / 2;
        double cx = sceneX.Center!.Value.X;
        Assert.True(gminX >= cx - halfW - 1e-6 && gmaxX <= cx + halfW + 1e-6,
            "glyph AABB must lie inside scene fit bounds");
    }

    /// <summary>缩放适配用的 Extent 也须随外侧符号增大，避免仅宽或仅高被计入。</summary>
    [Fact]
    public void BoundGlyphs_Expand_Extent_Used_By_Fit()
    {
        var (p, mesh, bottomId, _) = RectMesh();
        var scene0 = new SceneBuilder().Build(p, mesh, visibility: null);
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "fixed_bot", Target = $"E{bottomId}", Type = "fixed", Group = BoundGroups.Default
        });
        var scene1 = new SceneBuilder().Build(p, mesh, visibility: null);
        Assert.True(scene1.Extent >= scene0.Extent);
        Assert.True(scene1.BoundsHeight > scene0.BoundsHeight || scene1.BoundsWidth > scene0.BoundsWidth);
    }

}
