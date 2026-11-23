using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>主界面弹窗瘦身 / GTS 网格流程（Headless）。</summary>
public class UiGtsDialogsTests
{
    static MainViewModel SeedVm(ProjectData p)
    {
        var vm = new MainViewModel { Headless = true, Project = p };
        foreach (var m in p.Materials)
            if (vm.Materials.All(x => x.Id != m.Id)) vm.Materials.Add(m);
        foreach (var r in p.Regions)
            if (vm.Regions.All(x => x.Id != r.Id)) vm.Regions.Add(r);
        foreach (var f in p.FaceProps)
            if (vm.FaceProps.All(x => x.Id != f.Id)) vm.FaceProps.Add(f);
        foreach (var t in p.StructTemplates)
            if (vm.StructTemplates.All(x => x.Id != t.Id)) vm.StructTemplates.Add(t);
        foreach (var s in p.Sections)
            if (vm.Sections.All(x => x.Id != s.Id)) vm.Sections.Add(s);
        return vm;
    }

    [Fact]
    public void MeshTool_ModeSwitch_And_2DAssignProps()
    {
        var p = new ProjectData();
        var lines = new LineEditService();
        var faces = new FaceService(lines);
        lines.AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        faces.FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        Assert.Single(p.Regions);

        var mat = new MaterialModel { Id = 1, Name = "soil", Type = "elastic", E = 20e6, Nu = 0.3, Rho = 1800 };
        p.Materials.Add(mat);
        p.Regions[0].MaterialId = mat.Id;
        p.FaceProps.Add(new FaceProp { Id = 1, Name = "粘土", MaterialId = mat.Id });

        var vm = SeedVm(p);
        var mesh = vm.MeshTool;
        mesh.Mode = "2d";
        mesh.Refresh();
        Assert.True(mesh.Is2D);
        Assert.False(mesh.Is1D);
        mesh.SelectedFaceProp = vm.FaceProps.First();
        vm.Drawing.SelectedRegions.Add(p.Regions[0].Id);
        vm.Drawing.MeshLcText = "1.5";
        vm.Drawing.MeshElement = "quad";
        vm.Drawing.MeshGroupText = "soilA";
        mesh.Apply2DPropsCommand.Execute(null);
        Assert.Equal(mat.Id, p.Regions[0].MaterialId);
        Assert.Equal(1.5, p.Regions[0].MeshLc);
        Assert.Equal("soilA", p.Regions[0].MeshGroup);

        mesh.Mode = "1d";
        Assert.True(mesh.Is1D);
        mesh.PrepareSelectCommand.Execute(null);
        Assert.Equal(SelectionFilterKind.Line, vm.Drawing.SelectionFilter);
    }

    [Fact]
    public void MeshTool_1D_Extract_UsesTemplate()
    {
        var p = new ProjectData();
        var lines = new LineEditService();
        var eId = lines.AddCurve(p, new Curve(new(0, 0), new(0, -8)));
        var mat = new MaterialModel { Id = 1, Name = "C30", Type = "elastic", E = 30e9, Nu = 0.2, Rho = 2500 };
        p.Materials.Add(mat);
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "墙梁", Type = "beam", Element = "beam",
            MaterialId = mat.Id, A = 0.5, I = 0.01, Spacing = 1, E = 30e9
        });

        var vm = SeedVm(p);
        var mesh = vm.MeshTool;
        mesh.Mode = "1d";
        mesh.Refresh();
        Assert.NotEmpty(mesh.LineProps);
        mesh.SelectedLineProp = mesh.LineProps.First(x => x.Id == 1);
        vm.Drawing.Selection.Add(eId);
        mesh.Run1DExtractCommand.Execute(null);
        Assert.NotEmpty(p.StructMembers);
    }

    [Fact]
    public void OpenCommands_InvokeShowWindow_Keys()
    {
        var shown = new List<string>();
        var project = new ProjectData();
        TestMesh.SeedMinimal(project);
        var vm = new MainViewModel { Headless = true, Project = project };
        vm.ShowWindow = shown.Add;
        vm.OpenMeshWindowCommand.Execute(null);
        vm.OpenBoundaryWindowCommand.Execute(null);
        vm.OpenLoadWindowCommand.Execute(null);
        vm.OpenAnalysisWindowCommand.Execute(null);
        vm.OpenStructWindowCommand.Execute(null); // UI entry cancelled: must not open StructWindow
        Assert.Contains("mesh", shown);
        Assert.Contains("boundary", shown);
        Assert.DoesNotContain("boundary-page", shown);
        Assert.Contains("load", shown);
        Assert.Contains("analysis", shown);
        Assert.DoesNotContain("struct", shown);
    }
}
