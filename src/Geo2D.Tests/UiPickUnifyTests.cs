using System.IO;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 拾取语义统一（荷载/边界以外）：顶点=几何 P#，节点=网格 BOX，线=几何 E#；
/// 主视口过滤器文案与 Bound.TargetKind 对齐；Box 无假选几何顶点；EndPick 恢复过滤器。
/// </summary>
public class UiPickUnifyTests
{
    static ProjectData RectProject()
    {
        var p = new ProjectData();
        new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        p.Cases.Add(new LoadCaseModel { Id = 1, Name = "C1", Stage = 1 });
        return p;
    }

    static MainViewModel SeedVm(ProjectData p)
    {
        var vm = new MainViewModel { Headless = true, Project = p };
        foreach (var m in p.Materials)
            if (vm.Materials.All(x => x.Id != m.Id)) vm.Materials.Add(m);
        foreach (var f in p.FaceProps)
            if (vm.FaceProps.All(x => x.Id != f.Id)) vm.FaceProps.Add(f);
        foreach (var t in p.StructTemplates)
            if (vm.StructTemplates.All(x => x.Id != t.Id)) vm.StructTemplates.Add(t);
        return vm;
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
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("repo");
    }

    static string Res(string file, string key)
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Geo2D.App", "Resources", file));
        var m = System.Text.RegularExpressions.Regex.Match(
            text, $@"<sys:String\s+x:Key=""{System.Text.RegularExpressions.Regex.Escape(key)}"">([^<]*)</sys:String>");
        Assert.True(m.Success, key);
        return m.Groups[1].Value;
    }

    [Fact]
    public void Filter_Labels_Match_Vertex_Line_Semantics_Zh()
    {
        Assert.Equal("顶点", Res("Strings.zh-CN.xaml", "Sel.Filter.Point"));
        Assert.Equal("顶点", Res("Strings.zh-CN.xaml", "Bound.TargetKind.Vertex"));
        Assert.Equal("线", Res("Strings.zh-CN.xaml", "Sel.Filter.Line"));
        Assert.Equal("线", Res("Strings.zh-CN.xaml", "Bound.TargetKind.Line"));
        Assert.Equal("节点", Res("Strings.zh-CN.xaml", "Bound.TargetKind.Node"));
        Assert.Contains("顶点", Res("Strings.zh-CN.xaml", "Sel.Summary"));
        Assert.Contains("顶点", Res("Strings.zh-CN.xaml", "Draw.SelPoint"));
        Assert.DoesNotContain("网格节点链", Res("Strings.zh-CN.xaml", "Struct.OrChain"));
        Assert.Contains("坐标链", Res("Strings.zh-CN.xaml", "Struct.OrChain"));
        Assert.Contains("坐标链", Res("Strings.zh-CN.xaml", "Prop.Chain"));
    }

    [Fact]
    public void Filter_Labels_Match_Vertex_Line_Semantics_En()
    {
        Assert.Equal("Vertices", Res("Strings.en-US.xaml", "Sel.Filter.Point"));
        Assert.Equal("Lines", Res("Strings.en-US.xaml", "Sel.Filter.Line"));
        Assert.Equal("Vertex", Res("Strings.en-US.xaml", "Bound.TargetKind.Vertex"));
        Assert.Equal("Line", Res("Strings.en-US.xaml", "Bound.TargetKind.Line"));
        Assert.Equal("Node", Res("Strings.en-US.xaml", "Bound.TargetKind.Node"));
        Assert.Contains("vertices", Res("Strings.en-US.xaml", "Sel.Summary"));
        Assert.Contains("lines", Res("Strings.en-US.xaml", "Sel.Summary"));
        Assert.DoesNotContain("edges", Res("Strings.en-US.xaml", "Sel.Summary"));
        Assert.Contains("coordinate chain", Res("Strings.en-US.xaml", "Struct.OrChain"));
    }

    [Fact]
    public void Box_Filter_BoxSelect_Does_Not_Select_Geometry_Vertices() => Sta(() =>
    {
        var p = RectProject();
        var d = new DrawingController(new LineEditService(), () => p, _ => { }) { PixelSize = 0.01 };
        d.SetTool("Select");
        d.SelectionFilter = SelectionFilterKind.Box;
        d.LeftDown(new V2(-1, -1));
        d.LeftUp(new V2(11, 6));
        Assert.Empty(d.SelectedPoints);
        Assert.Empty(d.Selection);
        Assert.Empty(d.SelectedRegions);
        Assert.NotNull(d.LastSelectBox);
        Assert.Contains("BOX", d.LastMessage, StringComparison.OrdinalIgnoreCase);
    });

    [Fact]
    public void Box_Filter_Click_Does_Not_Fake_Select_Vertex() => Sta(() =>
    {
        var p = RectProject();
        var d = new DrawingController(new LineEditService(), () => p, _ => { }) { PixelSize = 0.01 };
        d.SetTool("Select");
        d.SelectionFilter = SelectionFilterKind.Box;
        d.LeftDown(new V2(0, 0));
        d.LeftUp(new V2(0, 0));
        Assert.Empty(d.SelectedPoints);
        Assert.NotNull(d.LastClickPoint);
    });

    [Fact]
    public void Point_Filter_Selects_Geometric_Vertex_Only() => Sta(() =>
    {
        var p = RectProject();
        var d = new DrawingController(new LineEditService(), () => p, _ => { }) { PixelSize = 0.01 };
        d.SetTool("Select");
        d.SelectionFilter = SelectionFilterKind.Point;
        d.LeftDown(new V2(0, 0));
        d.LeftUp(new V2(0, 0));
        Assert.NotEmpty(d.SelectedPoints);
        Assert.Empty(d.Selection);
        Assert.Empty(d.SelectedRegions);
    });

    [Fact]
    public void Line_Filter_Selects_Edges_Only() => Sta(() =>
    {
        var p = RectProject();
        var d = new DrawingController(new LineEditService(), () => p, _ => { }) { PixelSize = 0.01 };
        d.SetTool("Select");
        d.SelectionFilter = SelectionFilterKind.Line;
        d.LeftDown(new V2(-1, -1));
        d.LeftUp(new V2(11, 6));
        Assert.True(d.Selection.Count >= 1);
        Assert.Empty(d.SelectedPoints);
        Assert.Empty(d.SelectedRegions);
    });

    [Fact]
    public void EndPick_Restores_Box_Filter_To_All() => Sta(() =>
    {
        var p = RectProject();
        var vm = SeedVm(p);
        vm.BoundTargetKind = "node";
        vm.AddBoundaryCommand.Execute("fixed");
        vm.BoundPickTargetCommand.Execute(null);
        Assert.Equal(SelectionFilterKind.Box, vm.Drawing.SelectionFilter);
        vm.EndPick();
        Assert.Equal(SelectionFilterKind.All, vm.Drawing.SelectionFilter);
    });

    [Fact]
    public void Mesh_PrepareSelect_Uses_Line_Or_Face_Not_Node() => Sta(() =>
    {
        var p = RectProject();
        var vm = SeedVm(p);
        var mesh = vm.MeshTool;
        mesh.Mode = "1d";
        mesh.PrepareSelectCommand.Execute(null);
        Assert.Equal(SelectionFilterKind.Line, vm.Drawing.SelectionFilter);
        mesh.Mode = "2d";
        mesh.PrepareSelectCommand.Execute(null);
        Assert.Equal(SelectionFilterKind.Face, vm.Drawing.SelectionFilter);
    });

    [Fact]
    public void Struct_PickStructLines_Uses_Line_Filter() => Sta(() =>
    {
        var p = RectProject();
        var d = new DrawingController(new LineEditService(), () => p, _ => { }) { PixelSize = 0.01 };
        d.PickStructLinesCommand.Execute(null);
        Assert.Equal(SelectionFilterKind.Line, d.SelectionFilter);
        Assert.Equal(DrawTool.Select, d.Tool);
    });

    [Fact]
    public void Prop_Assign_Buttons_And_Commands_Removed()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Geo2D.App", "Views", "PropertyWindow.xaml"));
        Assert.DoesNotContain("PickAssignPropCommand", xaml);
        Assert.DoesNotContain("Prop.Assign", xaml);
        Assert.DoesNotContain("Prop.Renumber", xaml);
        Assert.DoesNotContain("RenumberPropsCommand", xaml);
        var propsCs = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Geo2D.App", "ViewModels", "MainViewModel.Props.cs"));
        Assert.DoesNotContain("RenumberProps", propsCs);
        Assert.DoesNotContain("void AssignProp", propsCs);
        var mainCs = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Geo2D.App", "ViewModels", "MainViewModel.cs"));
        Assert.DoesNotContain("PickAssignProp", mainCs);
    }


    [Fact]
    public void SelectionFilterChoices_Include_Mesh_MeshGroup_Node_And_Labels() => Sta(() =>
    {
        var d = new DrawingController(new LineEditService(), () => RectProject(), _ => { });
        Assert.Contains(SelectionFilterKind.Mesh, d.SelectionFilterChoices);
        Assert.Contains(SelectionFilterKind.MeshGroup, d.SelectionFilterChoices);
        Assert.Contains(SelectionFilterKind.Box, d.SelectionFilterChoices); // 节点=网格节点
        d.SelectionFilter = SelectionFilterKind.Mesh;
        Assert.Equal(Loc.Get("Sel.Filter.Mesh"), d.SelectionFilterLabel);
        d.SelectionFilter = SelectionFilterKind.MeshGroup;
        Assert.Equal(Loc.Get("Sel.Filter.MeshGroup"), d.SelectionFilterLabel);
        d.SelectionFilter = SelectionFilterKind.Box;
        Assert.Equal(Loc.Get("Sel.Filter.Node"), d.SelectionFilterLabel);
    });

    [Fact]
    public void Stage_AddFromSelection_Uses_Regions_And_Member_Lines() => Sta(() =>
    {
        var p = RectProject();
        new FaceService(new LineEditService()).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        var st = new StageModel { Id = 1, Name = "S1", Seq = 0 };
        p.Stages.Add(st);
        var vm = SeedVm(p);
        foreach (var r in p.Regions)
            if (vm.Regions.All(x => x.Id != r.Id)) vm.Regions.Add(r);
        if (vm.Stages.All(x => x.Id != st.Id)) vm.Stages.Add(st);
        var stageTool = vm.StageTool;
        stageTool.Refresh(st);
        Assert.NotNull(stageTool.SelectedStage);
        vm.Drawing.SelectionFilter = SelectionFilterKind.Face;
        vm.Drawing.SelectedRegions.Clear();
        vm.Drawing.SelectedRegions.Add(p.Regions[0].Id);
        stageTool.AddFromSelectionCommand.Execute(null);
        Assert.Contains("1", stageTool.Message); // AddedN
        Assert.DoesNotContain("BOX", stageTool.Message);
    });
}
