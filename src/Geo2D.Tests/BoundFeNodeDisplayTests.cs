using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>边界落 FE 节点显示 + 默认边界组树勾选显隐。</summary>
public class BoundFeNodeDisplayTests
{
    static ProjectData RectWithMesh()
    {
        var p = new ProjectData();
        new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        // 合成网格：四角 + 边中点 + 中心
        var mesh = new MeshGeometryData();
        mesh.Nodes[1] = (0, 0, 0);
        mesh.Nodes[2] = (10, 0, 0);
        mesh.Nodes[3] = (10, 5, 0);
        mesh.Nodes[4] = (0, 5, 0);
        mesh.Nodes[5] = (5, 0, 0);
        mesh.Nodes[6] = (10, 2.5, 0);
        mesh.Nodes[7] = (5, 5, 0);
        mesh.Nodes[8] = (0, 2.5, 0);
        mesh.Nodes[9] = (5, 2.5, 0);
        // MeshMap: 底边 E? → nodes 1,5,2；左下点 → node 1
        var bottom = p.Edges.First(e =>
        {
            var a = p.Points.First(q => q.Id == e.StartId);
            var b = p.Points.First(q => q.Id == e.EndId);
            return Math.Abs(a.Y) < 1e-9 && Math.Abs(b.Y) < 1e-9;
        });
        var bl = p.Points.OrderBy(q => q.X + q.Y).First();
        p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = bottom.Id, NodeCount = 3, NodeIdsJson = "[1,5,2]" });
        p.MeshMap.Add(new GeoMeshMap { Dim = 0, GeoId = bl.Id, NodeCount = 1, NodeIdsJson = "[1]" });
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "box_fix", Target = "BOX", Type = "fixed",
            Group = BoundGroups.Default,
            BoxX0 = -0.1, BoxY0 = -0.1, BoxX1 = 0.1, BoxY1 = 0.1
        });
        p.Constraints.Add(new ConstraintModel
        {
            Id = 2, Name = "edge_fix", Target = $"E{bottom.Id}", Type = "fixed",
            Group = BoundGroups.Default
        });
        p.Constraints.Add(new ConstraintModel
        {
            Id = 3, Name = "pt_fix", Target = $"P{bl.Id}", Type = "fixed",
            Group = BoundGroups.Default
        });
        // stash mesh on a static via Build call
        _mesh = mesh;
        _bottomId = bottom.Id;
        _blId = bl.Id;
        return p;
    }

    static MeshGeometryData _mesh = null!;
    static long _bottomId, _blId;

    [Fact]
    public void SceneBuilder_BoxConstraint_Marks_FeNodes_Not_SelectionRect()
    {
        var p = RectWithMesh();
        var scene = new SceneBuilder().Build(p, _mesh, visibility: null);
        // 品红固定标记组：应落在 (0,0) 附近节点，不应出现选择框四角连线（如 (-0.1,-0.1)）
        var magenta = scene.LineGroups.Where(g =>
            g.Color.R == 0xFF && g.Color.G == 0x40 && g.Color.B == 0xFF).ToList();
        Assert.NotEmpty(magenta);
        var pts = magenta.SelectMany(g => g.Points).ToList();
        Assert.DoesNotContain(pts, q => Math.Abs(q.X + 0.1) < 1e-9 && Math.Abs(q.Y + 0.1) < 1e-9);
        // 至少有一段线段靠近 FE 节点 (0,0)
        Assert.Contains(pts, q => Math.Abs(q.X) < 0.5 && Math.Abs(q.Y) < 0.5);
    }

    [Fact]
    public void SceneBuilder_EdgeAndVertex_Use_MeshMap_Nodes()
    {
        var p = RectWithMesh();
        // 只留边/点约束，便于检查
        p.Constraints.RemoveAll(c => c.Target == "BOX");
        var scene = new SceneBuilder().Build(p, _mesh, visibility: null);
        var magenta = scene.LineGroups.Where(g =>
            g.Color.R == 0xFF && g.Color.G == 0x40 && g.Color.B == 0xFF).SelectMany(g => g.Points).ToList();
        Assert.NotEmpty(magenta);
        // 底边映射节点含 (5,0)
        Assert.Contains(magenta, q => Math.Abs(q.X - 5) < 0.6 && Math.Abs(q.Y) < 0.6);
        // 顶点映射到 (0,0)
        Assert.Contains(magenta, q => Math.Abs(q.X) < 0.6 && Math.Abs(q.Y) < 0.6);
    }

    [Fact]
    public void BoundGroups_EnsureAssigned_And_Default_In_Names()
    {
        var p = new ProjectData();
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "a", Target = "E1", Type = "fixed" });
        Assert.Equal(1, BoundGroups.EnsureAssigned(p));
        Assert.Equal(BoundGroups.Default, p.Constraints[0].Group);
        Assert.Contains(BoundGroups.Default, BoundGroups.Names(p));
        Assert.Equal(0, BoundGroups.EnsureAssigned(p));
    }

    /// <summary>未填渗流组时归入渗流组-1。</summary>
    [Fact]
    public void SeepageGroups_EnsureAssigned_BlankBecomesDefault()
    {
        var p = new ProjectData();
        p.SeepageBcs.Add(new SeepageBcModel { Id = 1, Name = "渗流-1", Kind = "nodal_head", Target = "E1", Value = 0 });
        Assert.Equal(1, SeepageGroups.EnsureAssigned(p));
        Assert.Equal(SeepageGroups.Default, p.SeepageBcs[0].Group);
        Assert.Contains(SeepageGroups.Default, SeepageGroups.Names(p));
        Assert.Equal(SeepageGroups.Default, AnalysisCaseService.SeepageKey(p.SeepageBcs[0]));
        Assert.Equal(0, SeepageGroups.EnsureAssigned(p));
    }

    [Fact]
    public void ModelTree_BoundGroup_Has_VisibilityCheckbox_And_Hides()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = new ProjectData();
                new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
                p.Constraints.Add(new ConstraintModel
                {
                    Id = 1, Name = "base", Target = $"E{p.Edges[0].Id}", Type = "fixed",
                    Group = BoundGroups.Default
                });
                var vm = new MainViewModel { Headless = true, Project = p };
                foreach (var c in p.Constraints) vm.Constraints.Add(c);
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                typeof(MainViewModel).GetMethod("RebuildTree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(vm, new object?[] { p, null });

                var root = Assert.Single(vm.TreeRoots, r => r.Category == "constraint");
                var gn = Assert.Single(root.Children, c => c.Payload as string == BoundGroups.Default);
                Assert.True(gn.ShowVisibilityCheck);
                Assert.True(gn.IsVisible);

                gn.IsVisible = false; // 触发 VisibilityCheckChanged
                Assert.False(vm.Visibility.IsConstraintVisible(1));

                gn.IsVisible = true;
                Assert.True(vm.Visibility.IsConstraintVisible(1));
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void AddBoundary_Assigns_Default_BoundGroup()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = new ProjectData();
                new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
                var vm = new MainViewModel { Headless = true, Project = p };
                typeof(MainViewModel).GetMethod("RefreshLists", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(vm, null);
                vm.AddBoundaryCommand.Execute("fixed");
                Assert.Equal(BoundGroups.Default, vm.SelectedConstraint!.Group);
                Assert.Contains(BoundGroups.Default, vm.ConstraintGroupNames);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    /// <summary>荷载组、渗流边界组勾选后符号消失，再勾选回来又出现。</summary>
    [Fact]
    public void LoadGroup_And_SeepageGroup_Checkbox_Hides_Glyphs()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = new ProjectData();
                new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
                var edge = p.Edges[0].Id;
                var point = p.Points[0].Id;
                p.Loads.Add(new LoadModel
                {
                    Id = 1, Name = "F", Type = "point_force", Target = "P" + point,
                    Fx = 0, Fy = -1000, Group = "荷载组-1"
                });
                p.SeepageBcs.Add(new SeepageBcModel
                {
                    Id = 1, Name = "H", Kind = "nodal_head", Target = "E" + edge,
                    Value = 2, Group = "渗流组-1"
                });
                var vm = new MainViewModel { Headless = true, Project = p };
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                typeof(MainViewModel).GetMethod("RebuildTree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(vm, new object?[] { p, null });

                var loadRoot = Assert.Single(vm.TreeRoots, r => r.Category == "load");
                var lg = Assert.Single(loadRoot.Children, c => c.Payload as string == "荷载组-1");
                Assert.True(lg.ShowVisibilityCheck);
                var seepRoot = Assert.Single(vm.TreeRoots, r => r.Category == "seepage_bc");
                var sg = Assert.Single(seepRoot.Children, c => c.Payload as string == "渗流组-1");
                Assert.True(sg.ShowVisibilityCheck);

                bool Has(byte r, byte g, byte b) =>
                    new SceneBuilder().Build(p, null, null, vm.Visibility).LineGroups.Any(x =>
                        x.Color.R == r && x.Color.G == g && x.Color.B == b && x.Points.Count > 0);
                Assert.True(Has(0xFF, 0x30, 0x30));
                Assert.True(Has(0x20, 0xB0, 0xFF));

                lg.IsVisible = false;
                sg.IsVisible = false;
                Assert.False(vm.Visibility.IsLoadVisible(1));
                Assert.False(vm.Visibility.IsSeepageVisible(1));
                Assert.False(Has(0xFF, 0x30, 0x30));
                Assert.False(Has(0x20, 0xB0, 0xFF));

                lg.IsVisible = true;
                sg.IsVisible = true;
                Assert.True(lg.IsVisible);
                Assert.True(sg.IsVisible);
                Assert.True(vm.Visibility.IsLoadTreeVisible(1));
                Assert.True(vm.Visibility.IsSeepageTreeVisible(1));
                Assert.True(Has(0xFF, 0x30, 0x30));
                Assert.True(Has(0x20, 0xB0, 0xFF));
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err?.ToString());
    }

    /// <summary>
    /// 粘滞施工阶段过滤（如初始地应力未激活荷载）时：树勾选取消仍只写 HiddenLoads；
    /// 再勾选为可见时须清除粘滞过滤，使 IsLoadVisible / SceneBuilder 真正画出符号。
    /// </summary>
    [Fact]
    public void LoadGroup_Checkbox_Roundtrip_WithStickyStageFilter()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = new ProjectData();
                new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
                var point = p.Points[0].Id;
                p.Loads.Add(new LoadModel
                {
                    Id = 1, Name = "F", Type = "point_force", Target = "P" + point,
                    Fx = 0, Fy = -1000, Group = LoadGroups.Default
                });
                var vm = new MainViewModel { Headless = true, Project = p };
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                // 粘滞阶段过滤：Loads 为空 → IsLoadVisible 恒 false（复现勾选后不画）
                vm.Visibility.SetStageFilter(new StageState(
                    new HashSet<long>(),
                    new HashSet<long>(),
                    new HashSet<long>(),
                    new HashSet<long>(),
                    null,
                    new Dictionary<long, double>()));
                Assert.True(vm.Visibility.HasStageFilter);
                Assert.False(vm.Visibility.IsLoadVisible(1));

                typeof(MainViewModel).GetMethod("RebuildTree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(vm, new object?[] { p, null });

                var loadRoot = Assert.Single(vm.TreeRoots, r => r.Category == "load");
                var lg = Assert.Single(loadRoot.Children, c => c.Payload as string == LoadGroups.Default);
                Assert.True(lg.ShowVisibilityCheck);
                Assert.True(lg.IsVisible); // 树勾选与阶段过滤解耦
                Assert.True(vm.Visibility.IsLoadTreeVisible(1));

                lg.IsVisible = false;
                Assert.False(lg.IsVisible);
                Assert.False(vm.Visibility.IsLoadTreeVisible(1));
                Assert.Contains(1L, vm.Visibility.HiddenLoads);

                lg.IsVisible = true;
                Assert.True(lg.IsVisible);
                Assert.True(vm.Visibility.IsLoadTreeVisible(1));
                Assert.DoesNotContain(1L, vm.Visibility.HiddenLoads);
                // 勾选可见 → 清粘滞过滤，SceneBuilder 可画
                Assert.False(vm.Visibility.HasStageFilter);
                Assert.True(vm.Visibility.IsLoadVisible(1));
                Assert.True(new SceneBuilder().Build(p, null, null, vm.Visibility).LineGroups.Any(x =>
                    x.Color.R == 0xFF && x.Color.G == 0x30 && x.Color.B == 0x30 && x.Points.Count > 0));
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err?.ToString());
    }

    /// <summary>
    /// JK01 复现：edge_pressure 在空 StageActiveLoads 粘滞过滤下勾选荷载组后必须画出红色箭头。
    /// </summary>
    [Fact]
    public void EdgePressure_Checkbox_ClearsStickyStageFilter_And_Draws()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = new ProjectData();
                new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
                var top = p.Edges.OrderByDescending(e =>
                {
                    var a = p.Points.First(q => q.Id == e.StartId);
                    var b = p.Points.First(q => q.Id == e.EndId);
                    return (a.Y + b.Y) * 0.5;
                }).First();
                p.Loads.Add(new LoadModel
                {
                    Id = 1, Name = "edge_pressure_1", Type = "edge_pressure",
                    Target = "E" + top.Id,
                    Q1 = 20000, Q2 = 20000, Direction = "normal", Group = LoadGroups.Default
                });
                var vm = new MainViewModel { Headless = true, Project = p };
                foreach (var l in p.Loads) vm.Loads.Add(l);
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                vm.Visibility.SetStageFilter(new StageState(
                    new HashSet<long>(), new HashSet<long>(), new HashSet<long>(),
                    new HashSet<long>(), null, new Dictionary<long, double>()));
                Assert.False(vm.Visibility.IsLoadVisible(1));
                Assert.False(new SceneBuilder().Build(p, null, null, vm.Visibility).LineGroups.Any(x =>
                    x.Color.R == 0xFF && x.Color.G == 0x30 && x.Color.B == 0x30 && x.Points.Count > 0));

                typeof(MainViewModel).GetMethod("RebuildTree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(vm, new object?[] { p, null });
                var loadRoot = Assert.Single(vm.TreeRoots, r => r.Category == "load");
                var lg = Assert.Single(loadRoot.Children, c => c.Payload as string == LoadGroups.Default);
                // 先藏再显，走 OnGroupVisibilityCheck 清过滤路径
                lg.IsVisible = false;
                lg.IsVisible = true;

                Assert.False(vm.Visibility.HasStageFilter);
                Assert.True(vm.Visibility.IsLoadVisible(1));
                var red = new SceneBuilder().Build(p, null, null, vm.Visibility).LineGroups
                    .Where(x => x.Color.R == 0xFF && x.Color.G == 0x30 && x.Color.B == 0x30 && x.Points.Count > 0)
                    .SelectMany(x => x.Points).ToList();
                Assert.NotEmpty(red);
                // 顶边附近应有箭头点
                Assert.Contains(red, q => q.Y > 4.0);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err?.ToString());
    }

    /// <summary>
    /// 选中非施工阶段树节点时应清除粘滞阶段过滤（约定：阶段过滤仅施工阶段编辑上下文；树选中负责清粘滞）。
    /// </summary>
    [Fact]
    public void Selecting_NonStage_Node_Clears_StickyStageFilter()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = new ProjectData();
                new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
                p.Loads.Add(new LoadModel
                {
                    Id = 1, Name = "F", Type = "point_force", Target = "P" + p.Points[0].Id,
                    Fx = 0, Fy = -1000, Group = LoadGroups.Default
                });
                var vm = new MainViewModel { Headless = true, Project = p };
                foreach (var l in p.Loads) vm.Loads.Add(l);
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                vm.Visibility.SetStageFilter(new StageState(
                    new HashSet<long>(), new HashSet<long>(), new HashSet<long>(),
                    new HashSet<long>(), null, new Dictionary<long, double>()));
                Assert.True(vm.Visibility.HasStageFilter);

                typeof(MainViewModel).GetMethod("RebuildTree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(vm, new object?[] { p, null });
                var loadRoot = Assert.Single(vm.TreeRoots, r => r.Category == "load");
                var lg = Assert.Single(loadRoot.Children, c => c.Payload as string == LoadGroups.Default);
                vm.SelectedNode = lg; // 选中荷载组 → 非阶段 → 清过滤
                Assert.False(vm.Visibility.HasStageFilter);
                Assert.True(vm.Visibility.IsLoadVisible(1));
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err?.ToString());
    }
}
