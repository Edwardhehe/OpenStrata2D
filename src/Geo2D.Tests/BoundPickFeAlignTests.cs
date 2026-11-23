using System;
using System.Linq;
using System.Threading;
using System.Windows.Media;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>Bound pick Target must match viewport selection; glyphs must land on that edge/vertex FE nodes.</summary>
public class BoundPickFeAlignTests
{
    static void Sta(Action a)
    {
        Exception? err = null;
        var th = new Thread(() => { try { a(); } catch (Exception ex) { err = ex; } });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    static (ProjectData p, MeshGeometryData mesh, long bottomId, long topId, long blId) RectMesh()
    {
        var p = new ProjectData();
        new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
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
        long Bottom(GeoEdge e)
        {
            var a = p.Points.First(q => q.Id == e.StartId);
            var b = p.Points.First(q => q.Id == e.EndId);
            return Math.Abs(a.Y) < 1e-9 && Math.Abs(b.Y) < 1e-9 ? 1 : 0;
        }
        long Top(GeoEdge e)
        {
            var a = p.Points.First(q => q.Id == e.StartId);
            var b = p.Points.First(q => q.Id == e.EndId);
            return Math.Abs(a.Y - 5) < 1e-9 && Math.Abs(b.Y - 5) < 1e-9 ? 1 : 0;
        }
        var bottom = p.Edges.First(e => Bottom(e) == 1);
        var top = p.Edges.First(e => Top(e) == 1);
        var bl = p.Points.OrderBy(q => q.X + q.Y).First();
        p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = bottom.Id, NodeCount = 3, NodeIdsJson = "[1,5,2]" });
        p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = top.Id, NodeCount = 3, NodeIdsJson = "[4,7,3]" });
        p.MeshMap.Add(new GeoMeshMap { Dim = 0, GeoId = bl.Id, NodeCount = 1, NodeIdsJson = "[1]" });
        return (p, mesh, bottom.Id, top.Id, bl.Id);
    }

    [Fact]
    public void BoundPick_SelectedLine_WritesTarget_NotDefaultFirstEdge() => Sta(() =>
    {
        var (p, _, bottomId, topId, _) = RectMesh();
        var vm = new MainViewModel { Headless = true, Project = p };
        typeof(MainViewModel).GetMethod("RefreshLists", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(vm, null);
        vm.BoundTargetKind = "line";
        vm.AddBoundaryCommand.Execute("fixed");
        Assert.StartsWith("E", vm.SelectedConstraint!.Target);
        var defaultTarget = vm.SelectedConstraint.Target;

        // 先点「选择目标」武装拾取（会清空视口选择），再选中 TOP 边并触发拾取
        vm.BoundPickTargetCommand.Execute(null);
        vm.Drawing.Selection.Clear();
        vm.Drawing.Selection.Add(topId);
        vm.Drawing.GeomPicked?.Invoke();

        Assert.Equal($"E{topId}", vm.SelectedConstraint.Target);
        Assert.NotEqual($"E{bottomId}", vm.SelectedConstraint.Target);
        // Default was first edge in list; after pick must follow selection
        Assert.Equal($"E{topId}", vm.SelectedConstraint.Target);
        Assert.True(defaultTarget == $"E{topId}" || vm.SelectedConstraint.Target != defaultTarget
            || p.Edges[0].Id == topId);
    });

    [Fact]
    public void Scene_AfterPickTop_GlyphsOnTopFeNodes_NotBottom() => Sta(() =>
    {
        var (p, mesh, bottomId, topId, _) = RectMesh();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "top_fix", Target = $"E{topId}", Type = "fixed",
            Group = BoundGroups.Default
        });
        var scene = new SceneBuilder().Build(p, mesh, visibility: null);
        var magenta = scene.LineGroups.Where(g =>
            g.Color.R == 0xFF && g.Color.G == 0x40 && g.Color.B == 0xFF).SelectMany(g => g.Points).ToList();
        Assert.NotEmpty(magenta);
        // Top FE nodes at y=5: (0,5),(5,5),(10,5)
        Assert.Contains(magenta, q => Math.Abs(q.Y - 5) < 0.8);
        // Must not only sit on bottom (y=0) ? at least one glyph root near y=5
        Assert.Contains(magenta, q => Math.Abs(q.X - 5) < 0.8 && Math.Abs(q.Y - 5) < 0.8);
        Assert.DoesNotContain(magenta, q => Math.Abs(q.Y) < 0.3 && Math.Abs(q.X - 5) < 0.8);
    });

    [Fact]
    public void BoundPick_VertexSelection_WritesP() => Sta(() =>
    {
        var (p, _, _, _, blId) = RectMesh();
        var vm = new MainViewModel { Headless = true, Project = p };
        typeof(MainViewModel).GetMethod("RefreshLists", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(vm, null);
        vm.BoundTargetKind = "vertex";
        vm.AddBoundaryCommand.Execute("fixed");
        // 先武装拾取，再放入选择并触发拾取
        vm.BoundPickTargetCommand.Execute(null);
        vm.Drawing.SelectedPoints.Clear();
        vm.Drawing.SelectedPoints.Add(blId);
        vm.Drawing.GeomPicked?.Invoke();
        Assert.Equal($"P{blId}", vm.SelectedConstraint!.Target);
    });

    [Fact]
    public void BoundPick_NodeClick_WritesN1() => Sta(() =>
    {
        var (p, mesh, _, _, _) = RectMesh();
        var vm = new MainViewModel { Headless = true, Project = p };
        // stash mesh via reflection field _mesh
        typeof(MainViewModel).GetField("_mesh", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(vm, mesh);
        typeof(MainViewModel).GetMethod("RefreshLists", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(vm, null);
        vm.BoundTargetKind = "node";
        vm.AddBoundaryCommand.Execute("fixed");
        vm.BoundPickTargetCommand.Execute(null);
        Assert.Equal(SelectionFilterKind.Box, vm.Drawing.SelectionFilter);
        // Simulate click near node (0,0)
        vm.Drawing.ClearLastPickBox();
        vm.Drawing.LeftDown(new V2(0.05, 0.05));
        vm.Drawing.LeftUp(new V2(0.05, 0.05));
        Assert.Equal("N1", vm.SelectedConstraint!.Target);
        Assert.Null(vm.SelectedConstraint.BoxX0);
        Assert.Null(vm.SelectedConstraint.BoxY0);
        Assert.Null(vm.SelectedConstraint.BoxX1);
        Assert.Null(vm.SelectedConstraint.BoxY1);
    });
}
