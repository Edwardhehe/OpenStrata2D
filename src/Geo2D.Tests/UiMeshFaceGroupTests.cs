using System.IO;
using System.Text.RegularExpressions;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>生成网格(面)：可选 FaceProp、网格组写入/新建、模型树「网格组」刷新。</summary>
public class UiMeshFaceGroupTests
{
    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "MeshWindow.xaml")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Geo2D repo root not found from " + AppContext.BaseDirectory);
    }

    static string Read(string relative)
    {
        var path = Path.Combine(FindRepoRoot(), relative);
        Assert.True(File.Exists(path), "missing " + path);
        return File.ReadAllText(path);
    }

    static MainViewModel SeedVm(ProjectData p)
    {
        var vm = new MainViewModel { Headless = true, Project = p };
        foreach (var m in p.Materials)
            if (vm.Materials.All(x => x.Id != m.Id)) vm.Materials.Add(m);
        foreach (var r in p.Regions)
            if (vm.Regions.All(x => x.Id != r.Id)) vm.Regions.Add(r);
        foreach (var f in p.FaceProps)
            if (vm.FaceProps.All(x => x.Id != f.Id)) vm.FaceProps.Add(f);
        return vm;
    }

    static ProjectData OneFaceWithSoil()
    {
        var p = new ProjectData();
        var lines = new LineEditService();
        lines.AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        new FaceService(lines).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        var mat = new MaterialModel { Id = 1, Name = "soil", Type = "elastic", E = 20e6, Nu = 0.3, Rho = 1800 };
        p.Materials.Add(mat);
        p.Regions[0].MaterialId = mat.Id;
        return p;
    }

    [Fact]
    public void MeshWindow_FaceProp_Uses_Optional_Choices()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "MeshWindow.xaml"));
        Assert.Contains("FacePropChoices", xaml);
        Assert.Contains("SelectedValuePath=\"Prop\"", xaml);
        Assert.Contains("SelectedValue=\"{Binding SelectedFaceProp}\"", xaml);
        Assert.Contains("Mesh.Group", xaml);
        Assert.Contains("Run2DMeshCommand", xaml);
    }

    [Fact]
    public void Strings_Optional_FaceProp_And_Group_In_Both_Cultures()
    {
        foreach (var file in new[]
                 {
                     Path.Combine("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"),
                     Path.Combine("src", "Geo2D.App", "Resources", "Strings.en-US.xaml"),
                 })
        {
            var t = Read(file);
            foreach (var key in new[]
                     {
                         "Mesh.Gts.FaceProp", "Mesh.Gts.FacePropNone", "Mesh.Gts.FaceProp.Tip",
                         "Mesh.Group", "Tree.MeshGroups", "Mesh.Gts.Flow2D", "Mesh.Gts.Hint2D"
                     })
                Assert.Contains($"x:Key=\"{key}\"", t);
        }
        var zh = Read(Path.Combine("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"));
        var tip = Regex.Match(zh, @"x:Key=""Mesh\.Gts\.FaceProp\.Tip"">(.*?)</sys:String>").Groups[1].Value;
        Assert.Contains("可选", tip);
        var flow = Regex.Match(zh, @"x:Key=""Mesh\.Gts\.Flow2D"">(.*?)</sys:String>").Groups[1].Value;
        // Flow2D 只讲选面→尺寸→划分（GTS 分批）；材料经 网格组→属性→材料，不在此文案提 FaceProp
        Assert.Contains("GTS", flow);
        Assert.Contains("选面", flow);
    }

    [Fact]
    public void Apply2D_Without_FaceProp_Writes_Group_And_Tree()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = OneFaceWithSoil();
                var priorMat = p.Regions[0].MaterialId;
                var vm = SeedVm(p);
                var mesh = vm.MeshTool;
                mesh.Mode = "2d";
                mesh.Refresh();
                Assert.Null(mesh.SelectedFaceProp);
                Assert.Contains(mesh.FacePropChoices, c => c.Prop == null);

                vm.Drawing.SelectedRegions.Add(p.Regions[0].Id);
                vm.Drawing.MeshLcText = "0.8";
                mesh.SelectedElemType = "tri";
                vm.Drawing.MeshGroupText = "newSoil";

                mesh.Apply2DPropsCommand.Execute(null);

                Assert.Equal(priorMat, p.Regions[0].MaterialId);
                Assert.Equal(0.8, p.Regions[0].MeshLc);
                Assert.Equal("tri", p.Regions[0].MeshElement);
                Assert.Equal("newSoil", p.Regions[0].MeshGroup);

                var groups = MeshControlService.Groups(p);
                Assert.Contains(groups, g => g.Name == "newSoil");
                Assert.Contains(vm.Drawing.MeshGroupChoices, n => n == "newSoil");
                Assert.Contains(vm.MeshGroupNames, n => n == "newSoil");

                var gRoot = Assert.Single(vm.TreeRoots, r => r.Category == "meshgroup");
                Assert.Contains(gRoot.Children, c => c.Payload as string == "newSoil");
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err?.ToString());
    }

    [Fact]
    public void Apply2D_With_FaceProp_Binds_Material_And_Creates_Group()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = OneFaceWithSoil();
                var mat2 = new MaterialModel { Id = 2, Name = "clay", Type = "elastic", E = 10e6, Nu = 0.3, Rho = 1700 };
                p.Materials.Add(mat2);
                p.FaceProps.Add(new FaceProp { Id = 1, Name = "粘土面", MaterialId = mat2.Id });

                var vm = SeedVm(p);
                var mesh = vm.MeshTool;
                mesh.Refresh();
                mesh.SelectedFaceProp = vm.FaceProps.First();
                vm.Drawing.SelectedRegions.Add(p.Regions[0].Id);
                vm.Drawing.MeshLcText = "1.2";
                mesh.SelectedElemType = "quad";
                vm.Drawing.MeshGroupText = "clayG";

                mesh.Apply2DPropsCommand.Execute(null);

                Assert.Equal(mat2.Id, p.Regions[0].MaterialId);
                Assert.Equal(1L, p.Regions[0].FacePropId);
                Assert.Equal("clayG", p.Regions[0].MeshGroup);
                Assert.Contains(vm.TreeRoots, r => r.Category == "meshgroup"
                    && r.Children.Any(c => c.Payload as string == "clayG"));
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err?.ToString());
    }

    [Fact]
    public void ToolViewModel_Apply2D_Optional_FaceProp_Wired()
    {
        var vm = Read(Path.Combine("src", "Geo2D.App", "ViewModels", "ToolViewModels.cs"));
        Assert.Contains("FacePropChoices", vm);
        Assert.Contains("record FacePropChoice", vm);
        Assert.Contains("NotifyMeshGroupsChanged", vm);
        Assert.Contains("SelectedFaceProp != null", vm);
        Assert.DoesNotContain("SelectedFaceProp ??= FaceProps.FirstOrDefault()", vm);
    }
}
