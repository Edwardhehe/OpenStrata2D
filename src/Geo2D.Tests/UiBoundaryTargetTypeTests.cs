using System.IO;
using System.Windows.Controls;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>边界/荷载目标类型语义：顶点=几何点 P#，节点=网格 BOX，线=几何边 E#；下拉稳定、节点无假选。</summary>

public class UiBoundaryTargetTypeTests
{
    static ProjectData RectProject()
    {
        var p = new ProjectData();
        new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        p.Cases.Add(new LoadCaseModel { Id = 1, Name = "C1", Stage = 1 });
        return p;
    }
    static void Sta(Action a)
    {
        Exception? err = null;
        var th = new Thread(() => { try { a(); } catch (Exception ex) { err = ex; } });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }
    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "BoundaryWindow.xaml")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("repo");
    }
    [Fact]
    public void Semantics_Vertex_Node_Line_Map()
    {
        Assert.Equal("vertex", BoundaryLoadService.InferTargetKind("P2"));
        Assert.Equal("node", BoundaryLoadService.InferTargetKind("BOX"));
        Assert.Equal("line", BoundaryLoadService.InferTargetKind("E4"));
        Assert.Equal(new[] { "vertex", "node" }, BoundaryLoadService.LoadTargetKindIds("point_force"));
        Assert.Equal(new[] { "vertex", "node" }, BoundaryLoadService.LoadTargetKindIds("point_moment"));
        Assert.Equal(new[] { "line" }, BoundaryLoadService.LoadTargetKindIds("edge_pressure"));
        Assert.Equal(new[] { "struct" }, BoundaryLoadService.LoadTargetKindIds("prestress"));
        Assert.Equal(new[] { "all", "region" }, BoundaryLoadService.LoadTargetKindIds("gravity"));
        Assert.Equal(new[] { "all", "region" }, BoundaryLoadService.LoadTargetKindIds("body"));
    }
    [Fact]
    public void Advanced_Tab_Has_Constraint_Type_Then_TargetKind()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Geo2D.App", "Views", "BoundaryWindow.xaml"));
        var adv = xaml.IndexOf("TabAdvanced", StringComparison.Ordinal);
        Assert.True(adv > 0);
        var slice = xaml.Substring(adv, Math.Min(2500, xaml.Length - adv));
        Assert.Contains("ConstraintTypeChoices", slice);
        Assert.Contains("BoundConstraintType", slice);
        Assert.Contains("Bound.TargetKind", slice);
        // Common.Type = 约束类型下拉；Bound.TargetKind = 目标种类
        var typeIdx = slice.IndexOf("Common.Type", StringComparison.Ordinal);
        var kindIdx = slice.IndexOf("Bound.TargetKind", StringComparison.Ordinal);
        Assert.True(typeIdx > 0);
        Assert.True(kindIdx > typeIdx);
    }
    [Fact]
    public void BoundTargetKindChoices_Stable_Instance() => Sta(() =>
    {
        var vm = new MainViewModel { Headless = true, Project = RectProject() };
        var a = vm.BoundTargetKindChoices;
        var b = vm.BoundTargetKindChoices;
        Assert.Same(a, b);
        Assert.Equal(new[] { "vertex", "node", "line" }, a.Select(c => c.Id).ToArray());
        Assert.Contains(a, c => c.Id == "vertex" && !string.IsNullOrWhiteSpace(c.Label));
        Assert.Contains(a, c => c.Id == "node" && !string.IsNullOrWhiteSpace(c.Label));
    });
    [Fact]
    public void BoundPick_Node_Uses_Box_Filter_Not_Point() => Sta(() =>
    {
        var p = RectProject();
        var vm = new MainViewModel { Headless = true, Project = p };
        vm.BoundTargetKind = "node";
        vm.AddBoundaryCommand.Execute("fixed");
        vm.BoundPickTargetCommand.Execute(null);
        Assert.Equal(SelectionFilterKind.Box, vm.Drawing.SelectionFilter);
        Assert.Empty(vm.Drawing.SelectedPoints);
        Assert.Empty(vm.Drawing.Selection);
    });
    [Fact]
    public void BoundPick_Vertex_And_Line_Filters() => Sta(() =>
    {
        var p = RectProject();
        var vm = new MainViewModel { Headless = true, Project = p };
        vm.BoundTargetKind = "vertex";
        vm.AddBoundaryCommand.Execute("fixed");
        vm.BoundPickTargetCommand.Execute(null);
        Assert.Equal(SelectionFilterKind.Point, vm.Drawing.SelectionFilter);
        vm.BoundTargetKind = "line";
        vm.BoundPickTargetCommand.Execute(null);
        Assert.Equal(SelectionFilterKind.Line, vm.Drawing.SelectionFilter);
    });
    [Fact]
    public void Changing_BoundTargetKind_Updates_Default_Target() => Sta(() =>
    {
        var p = RectProject();
        var vm = new MainViewModel { Headless = true, Project = p };
        vm.BoundTargetKind = "line";
        vm.AddBoundaryCommand.Execute("fixed");
        Assert.StartsWith("E", vm.SelectedConstraint!.Target);
        vm.BoundTargetKind = "vertex";
        Assert.StartsWith("P", vm.SelectedConstraint.Target);
        vm.BoundTargetKind = "node";
        Assert.Equal("BOX", vm.SelectedConstraint.Target);
    });
    [Fact]
    public void ApplyEdits_From_BoundDialog_Switches_Analysis_Tree() => Sta(() =>
    {
        var p = RectProject();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "base", Target = $"E{p.Edges[0].Id}", Type = "fixed", Group = "bc_tt"
        });
        var vm = new MainViewModel { Headless = true, Project = p };
        foreach (var c in p.Constraints) vm.Constraints.Add(c);
        vm.SideTreeTabIndex = SideTreeLayers.Model;
        vm.BoundDialogMode = "constraint";
        vm.SelectedConstraint = vm.Constraints[0];
        vm.ApplyEditsCommand.Execute(null);
        Assert.Equal(SideTreeLayers.Analysis, vm.SideTreeTabIndex);
        var root = vm.TreeRoots.FirstOrDefault(r => r.Category == "constraint");
        Assert.NotNull(root);
        Assert.Contains(root!.Children, ch => ch.Payload as string == "bc_tt");
    });
    [Fact]
    public void ClearLastPickBox_Clears_Stale_Box() => Sta(() =>
    {
        var d = new DrawingController(new LineEditService(), () => RectProject(), _ => { }) { PixelSize = 0.01 };
        d.LeftDown(new V2(0, 0));
        d.LeftUp(new V2(2, 2));
        Assert.NotNull(d.LastSelectBox);
        d.ClearLastPickBox();
        Assert.Null(d.LastSelectBox);
        Assert.Null(d.LastClickPoint);
    });
    [Fact]
    public void Load_Kinds_Per_Dialog_Type() => Sta(() =>
    {
        var p = RectProject();
        var vm = new MainViewModel { Headless = true, Project = p };
        foreach (var c in p.Cases) vm.Cases.Add(c);
        void Check(string type, string[] ids)
        {
            vm.AddLoadCommand.Execute(type);
            Assert.Equal(ids, vm.LoadTargetKindChoices.Select(x => x.Id).ToArray());
        }
        Check("point_force", new[] { "vertex", "node" });
        Check("point_moment", new[] { "vertex", "node" });
        Check("edge_pressure", new[] { "line" });
        // gravity uses AddGravity path via OpenLoadDialog; AddLoad still works for body
        Check("body", new[] { "all", "region" });
    });
}
