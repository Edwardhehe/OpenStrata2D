using System.Collections.Generic;
using System.Linq;
using System;
using System.IO;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>前处理交互：网格组显隐、边界/荷载编组阶段、交叉分割、用线分割面。</summary>
public class PreprocessUiTests
{
        [Fact]
    public void MeshGroup_Visibility_OnlyAffectsMesh_NotGeometry()
    {
        var (p, _, _) = RectTwoLayers();
        p.Regions[0].MeshGroup = "soil";
        p.Regions[1].MeshGroup = "exc";
        var vis = new ViewportVisibility();
        Assert.True(vis.IsRegionVisible(p.Regions[1]));
        Assert.True(vis.IsMeshOfRegionVisible(p.Regions[1]));
        vis.ToggleMeshGroup("exc");
        Assert.False(vis.IsMeshGroupVisible("exc"));
        // 网格组隐藏：几何区域仍可见，仅网格侧不可见
        Assert.True(vis.IsRegionVisible(p.Regions[1]));
        Assert.False(vis.IsMeshOfRegionVisible(p.Regions[1]));
        Assert.True(vis.IsRegionVisible(p.Regions[0]));
        Assert.True(vis.IsMeshOfRegionVisible(p.Regions[0]));
        var scene = new SceneBuilder().Build(p, null, null, vis);
        // 无网格时场景仍画几何淡填/线框；网格组勾选不影响几何绘制
        Assert.True(scene.LineGroups.Count >= 1);
        Assert.True(vis.IsRegionVisible(p.Regions.First(r => r.MeshGroup == "exc")));
        Assert.False(vis.IsMeshOfRegionVisible(p.Regions.First(r => r.MeshGroup == "exc")));
    }

    [Fact]
    public void MeshGroup_Hide_KeepsSharedBoundaryEdgesOfVisibleGroup()
    {
        // 两相邻三角形共享边 (2,3)：藏 rock 后 soil 侧共享边仍应出现在 MeshLines
        var p = new ProjectData();
        p.Regions.Add(new RegionModel { Id = 1, Name = "A", MeshGroup = "soil" });
        p.Regions.Add(new RegionModel { Id = 2, Name = "B", MeshGroup = "rock" });
        var mesh = new MeshGeometryData();
        mesh.Nodes[1] = (0, 0, 0);
        mesh.Nodes[2] = (1, 0, 0);
        mesh.Nodes[3] = (0, 1, 0);
        mesh.Nodes[4] = (1, 1, 0);
        mesh.Elements.Add((1, 2, 3, null)); // soil
        mesh.Elements.Add((2, 4, 3, null)); // rock
        mesh.ElementEntities.Add(10);
        mesh.ElementEntities.Add(20);
        mesh.SurfaceRegion[10] = 1;
        mesh.SurfaceRegion[20] = 2;
        mesh.Edges.Add((1, 2));
        mesh.Edges.Add((2, 3)); // shared
        mesh.Edges.Add((3, 1));
        mesh.Edges.Add((2, 4));
        mesh.Edges.Add((4, 3));
        p.MeshMap.Add(new GeoMeshMap { Dim = 2, GeoId = 1, NodeCount = 3, NodeIdsJson = "[1,2,3]" });
        p.MeshMap.Add(new GeoMeshMap { Dim = 2, GeoId = 2, NodeCount = 3, NodeIdsJson = "[2,3,4]" });

        var vis = new ViewportVisibility();
        var all = new SceneBuilder().Build(p, mesh, null, vis);
        Assert.True(all.MeshLines.Count >= 10); // 5 edges * 2 points

        vis.SetMeshGroupVisible("rock", false);
        var hid = new SceneBuilder().Build(p, mesh, null, vis);
        // soil 三边仍在：含共享边 (2,3)；rock 专属边消失
        Assert.True(hid.MeshLines.Count >= 6);
        Assert.True(hid.MeshLines.Count < all.MeshLines.Count);
        bool HasSeg(double ax, double ay, double bx, double by)
        {
            for (int i = 0; i + 1 < hid.MeshLines.Count; i += 2)
            {
                var p0 = hid.MeshLines[i]; var p1 = hid.MeshLines[i + 1];
                bool same(double x0, double y0, double x1, double y1) =>
                    Math.Abs(p0.X - x0) < 1e-9 && Math.Abs(p0.Y - y0) < 1e-9 &&
                    Math.Abs(p1.X - x1) < 1e-9 && Math.Abs(p1.Y - y1) < 1e-9;
                if (same(ax, ay, bx, by) || same(bx, by, ax, ay)) return true;
            }
            return false;
        }
        Assert.True(HasSeg(1, 0, 0, 1), "shared edge (2,3) must remain for visible soil group");
        Assert.True(HasSeg(0, 0, 1, 0));
        Assert.True(HasSeg(0, 1, 0, 0));
        Assert.False(HasSeg(1, 0, 1, 1), "rock-only edge (2,4) must hide");
        Assert.False(HasSeg(1, 1, 0, 1), "rock-only edge (4,3) must hide");
    }

    [Fact]
    public void GeomAndMeshGroup_Visibility_Independent()
    {
        var (p, _, _) = RectTwoLayers();
        p.Regions[0].MeshGroup = "soil";
        p.Regions[1].MeshGroup = "exc";
        var vis = new ViewportVisibility();
        // 只藏几何区域
        vis.SetRegionVisible(p.Regions[1].Id, false);
        Assert.False(vis.IsRegionVisible(p.Regions[1]));
        Assert.True(vis.IsMeshOfRegionVisible(p.Regions[1]));
        // 只藏网格组
        vis.SetRegionVisible(p.Regions[1].Id, true);
        vis.SetMeshGroupVisible("exc", false);
        Assert.True(vis.IsRegionVisible(p.Regions[1]));
        Assert.False(vis.IsMeshOfRegionVisible(p.Regions[1]));
        // 两者同时藏
        vis.SetRegionVisible(p.Regions[1].Id, false);
        Assert.False(vis.IsRegionVisible(p.Regions[1]));
        Assert.False(vis.IsMeshOfRegionVisible(p.Regions[1]));
    }

    [Fact]
    public void ConstraintLoad_Group_StageStates_Cumulative()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_pre_" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = StageTests.Build(dir);
            p.Constraints[0].Group = "bc_fix";
            p.Constraints[1].Group = "bc_temp";
            p.Loads.First(l => l.Type != "gravity").Group = "q_surf";
            Assert.Equal(2, StageService.ConstraintGroups(p).Count);
            Assert.Single(StageService.LoadGroups(p));

            p.Stages[2].Items.Add(new StageItemModel { StageId = 12, Kind = "constraint", TargetName = "bc_temp", Action = "deactivate" });
            p.Stages[1].Items.Add(new StageItemModel { StageId = 11, Kind = "load", TargetName = "q_surf", Action = "activate" });
            var st = StageService.States(p, p.Stages);
            Assert.Contains(p.Loads.First(l => l.Group == "q_surf").Id, st[1].Loads);
            Assert.DoesNotContain(p.Constraints.First(c => c.Group == "bc_temp").Id, st[2].Constraints);
            Assert.Contains(p.Constraints.First(c => c.Group == "bc_fix").Id, st[2].Constraints);

            var db = new ProjectDbService();
            db.Save(p);
            var q = db.Load(p.DbPath);
            Assert.Equal("bc_fix", q.Constraints.First(c => c.Name == "base").Group);
            Assert.Equal("q_surf", q.Loads.First(l => l.Name == "q").Group);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void CrossSplit_BreaksAtIntersection_OriginalGone()
    {
        var p = new ProjectData(); var l = new LineEditService(); var f = new FaceService(l);
        var a = l.AddCurve(p, new Curve(new(0, 0), new(10, 0)));
        var b = l.AddCurve(p, new Curve(new(5, -5), new(5, 5)));
        Assert.Equal(2, p.Edges.Count);
        var n = f.CrossSplit(p, new[] { a, b });
        Assert.Equal(2, n);
        Assert.Equal(4, p.Edges.Count); // 各断成两段
        Assert.DoesNotContain(p.Edges, e => e.Id == a && CurveLen(p, e) > 9); // 原连续长线不在
    }

    [Fact]
    public void SplitFacesByLines_CopiesMaterial_AndBcLoads()
    {
        var (p, lines, face) = RectTwoLayers();
        // 只用下层大矩形：先删掉上层分割线相关，改用单区域
        p = new ProjectData();
        lines = new LineEditService();
        face = new FaceService(lines);
        lines.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
        face.FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        Assert.Single(p.Regions);
        p.Regions[0].MaterialId = FaceService.EnsureDefaultMaterial(p);
        p.Regions[0].MeshGroup = "soil";
        p.Materials[0].E = 40e6;
        // 底边约束 + 顶边荷载
        var bottom = p.Edges.OrderBy(e => LineEditService.CurveOf(p, e)!.Mid.Y).First();
        var top = p.Edges.OrderByDescending(e => LineEditService.CurveOf(p, e)!.Mid.Y).First();
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "base", Target = $"E{bottom.Id}", Type = "fixed", Group = "bc" });
        p.Cases.Add(new LoadCaseModel { Id = 1, Name = "c1" });
        p.Loads.Add(new LoadModel { Id = 1, Name = "q", Type = "edge_pressure", CaseId = 1, Target = $"E{top.Id}", Q1 = 10e3, Q2 = 10e3, Group = "q" });

        var cut = lines.AddCurve(p, new Curve(new(0, -5), new(20, -5)));
        // 画线不自动切面
        Assert.Single(p.Regions);
        var r = face.SplitFacesByLines(p, new[] { cut });
        Assert.Equal(1, r.SplitRegions);
        Assert.Equal(2, r.NewFaces);
        Assert.Equal(2, p.Regions.Count);
        Assert.All(p.Regions, rg => Assert.Equal("soil", rg.MeshGroup));
        Assert.All(p.Regions, rg => Assert.Equal(p.Materials[0].Id, rg.MaterialId));
        // 底边约束仍在（可能已分段复制）
        Assert.Contains(p.Constraints, c => c.Type == "fixed");
        Assert.Contains(p.Loads, l => l.Type == "edge_pressure");
    }

    [Fact]
    public void DrawLine_DoesNotAutoSplitFace()
    {
        var p = new ProjectData(); var l = new LineEditService(); var f = new FaceService(l);
        l.AddCurves(p, Geom.Rect(new(0, 0), new(10, 10)));
        f.FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        Assert.Single(p.Regions);
        l.AddCurve(p, new Curve(new(0, 5), new(10, 5)));
        Assert.Single(p.Regions); // 画线不切面
    }

    [Fact]
    public void EdgeAndPoint_Visibility_RemovesThemFromScene()
    {
        var p = new ProjectData();
        var lines = new LineEditService();
        var id = lines.AddCurve(p, new Curve(new(0, 0), new(8, 0)));
        var vis = new ViewportVisibility();
        var shown = new SceneBuilder().Build(p, null, null, vis);
        int nShown = shown.LineGroups.Sum(g => g.Points.Count) + shown.GeoPoints.Count;
        vis.ToggleEdge(id);
        vis.TogglePoint(p.Points[0].Id);
        var hidden = new SceneBuilder().Build(p, null, null, vis);
        int nHidden = hidden.LineGroups.Sum(g => g.Points.Count) + hidden.GeoPoints.Count;
        Assert.False(vis.IsEdgeVisible(id));
        Assert.True(nShown > nHidden);
        Assert.DoesNotContain(hidden.GeoPoints, g => Math.Abs(g.X) < 1e-9 && Math.Abs(g.Y) < 1e-9);
    }

    private static (ProjectData P, LineEditService L, FaceService F) RectTwoLayers()
    {
        var p = new ProjectData(); var l = new LineEditService(); var f = new FaceService(l);
        l.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
        l.AddCurve(p, new Curve(new(0, -3), new(20, -3)));
        f.FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        return (p, l, f);
    }

    private static double CurveLen(ProjectData p, GeoEdge e) => LineEditService.CurveOf(p, e)?.Length ?? 0;
    [Fact]
    public void StageFilter_HidesInactiveRegionMesh_IntersectsTreeHide()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_stage_vis_" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = StageTests.Build(dir);
            // stage0 全区域+约束；stage2 停用 group "exc"
            var st = StageService.States(p, p.Stages);
            Assert.True(st.Count >= 3);
            var vis = new ViewportVisibility();
            var exc = p.Regions.First(r => (r.MeshGroup ?? "") == "exc");
            var soil = p.Regions.First(r => (r.MeshGroup ?? "") != "exc");
            if (string.IsNullOrEmpty(soil.MeshGroup)) soil.MeshGroup = "soil";
            // 无阶段过滤：两组网格都可见
            Assert.True(vis.IsMeshOfRegionVisible(exc));
            Assert.True(vis.IsMeshOfRegionVisible(soil));
            // 切到 stage2（累计已 deactivate exc）
            vis.SetStageFilter(st[2]);
            Assert.True(vis.HasStageFilter);
            Assert.False(vis.IsMeshOfRegionVisible(exc));
            Assert.True(vis.IsMeshOfRegionVisible(soil));
            // 与树隐藏取交集：再隐藏 soil 组 → 两边都不画
            vis.SetMeshGroupVisible(soil.MeshGroup!, false);
            Assert.False(vis.IsMeshOfRegionVisible(soil));
            Assert.False(vis.IsMeshOfRegionVisible(exc));
            // 边界：stage2 停用了 temp 约束
            var temp = p.Constraints.First(c => c.Id == 2);
            Assert.False(vis.IsConstraintVisible(temp.Id));
            var keep = p.Constraints.First(c => c.Id != temp.Id);
            Assert.True(vis.IsConstraintVisible(keep.Id));
            vis.ClearStageFilter();
            Assert.False(vis.HasStageFilter);
            Assert.True(vis.IsMeshOfRegionVisible(exc)); // 树未隐藏 exc
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void SceneBuilder_StageFilter_FiltersMeshLinesWithoutTreeHide()
    {
        // 无 HiddenMeshGroups 时，仅阶段过滤也必须裁剪 MeshLines（修复原先只看 HiddenMeshGroups.Count 的漏洞）
        var p = new ProjectData();
        p.Regions.Add(new RegionModel { Id = 1, Name = "keep", MeshGroup = "soil" });
        p.Regions.Add(new RegionModel { Id = 2, Name = "gone", MeshGroup = "exc" });
        var mesh = new MeshGeometryData();
        mesh.Nodes[1] = (0, 0, 0);
        mesh.Nodes[2] = (1, 0, 0);
        mesh.Nodes[3] = (0, 1, 0);
        mesh.Nodes[4] = (1, 1, 0);
        mesh.Elements.Add((1, 2, 3, null));
        mesh.Elements.Add((2, 4, 3, null));
        mesh.ElementEntities.Add(10);
        mesh.ElementEntities.Add(20);
        mesh.SurfaceRegion[10] = 1;
        mesh.SurfaceRegion[20] = 2;
        mesh.Edges.Add((1, 2));
        mesh.Edges.Add((2, 3));
        mesh.Edges.Add((3, 1));
        mesh.Edges.Add((2, 4));
        mesh.Edges.Add((4, 3));

        var vis = new ViewportVisibility();
        var all = new SceneBuilder().Build(p, mesh, null, vis);
        Assert.True(all.MeshLines.Count >= 10);

        // 仅阶段：只激活 region 1
        vis.SetStageFilter(new StageState(
            new HashSet<long> { 1 },
            new HashSet<long>(),
            new HashSet<long>(),
            new HashSet<long>(),
            null,
            new Dictionary<long, double>()));
        Assert.True(vis.HasStageFilter);
        Assert.Empty(vis.HiddenMeshGroups);
        var filtered = new SceneBuilder().Build(p, mesh, null, vis);
        Assert.True(filtered.MeshLines.Count < all.MeshLines.Count);
        Assert.True(filtered.MeshLines.Count >= 6); // keep 三角形三边
        bool HasSeg(System.Collections.Generic.IList<System.Windows.Media.Media3D.Point3D> lines, double ax, double ay, double bx, double by)
        {
            for (int i = 0; i + 1 < lines.Count; i += 2)
            {
                var p0 = lines[i]; var p1 = lines[i + 1];
                bool same(double x0, double y0, double x1, double y1) =>
                    Math.Abs(p0.X - x0) < 1e-9 && Math.Abs(p0.Y - y0) < 1e-9 &&
                    Math.Abs(p1.X - x1) < 1e-9 && Math.Abs(p1.Y - y1) < 1e-9;
                if (same(ax, ay, bx, by) || same(bx, by, ax, ay)) return true;
            }
            return false;
        }
        Assert.True(HasSeg(filtered.MeshLines, 0, 0, 1, 0));
        Assert.False(HasSeg(filtered.MeshLines, 1, 0, 1, 1), "exc-only edge must hide under stage filter");
        Assert.False(HasSeg(filtered.MeshLines, 1, 1, 0, 1), "exc-only edge must hide under stage filter");
    }


}
