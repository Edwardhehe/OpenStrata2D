using System.IO;
using System.Text.RegularExpressions;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>生成网格(线): optional LineProp, mesh group write/create, size-control priority.</summary>
public class UiMeshLineGroupTests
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
        foreach (var t in p.StructTemplates)
            if (vm.StructTemplates.All(x => x.Id != t.Id)) vm.StructTemplates.Add(t);
        return vm;
    }

    static ProjectData OneLineWithTemplate()
    {
        var p = new ProjectData();
        var lines = new LineEditService();
        lines.AddCurve(p, new Curve(new(0, 0), new(10, 0)));
        lines.AddCurve(p, new Curve(new(0, 1), new(10, 1)));
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "beam1", Type = "beam", Element = "beam",
            A = 0.01, I = 1e-6, E = 30e9, Spacing = 1
        });
        p.Materials.Add(new MaterialModel { Id = 1, Name = "steel", Type = "elastic", E = 30e9, Nu = 0.2, Rho = 7800 });
        p.StructTemplates[0].MaterialId = 1;
        return p;
    }

    [Fact]
    public void MeshWindow_LineProp_Uses_Optional_Choices()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "MeshWindow.xaml"));
        Assert.Contains("LinePropChoices", xaml);
        Assert.Contains("SelectedValuePath=\"Prop\"", xaml);
        Assert.Contains("SelectedValue=\"{Binding SelectedLineProp}\"", xaml);
        Assert.Contains("MeshGroup1DText", xaml);
        Assert.Contains("Run1DExtractCommand", xaml);
    }

    [Fact]
    public void Strings_Optional_LineProp_And_Group_In_Both_Cultures()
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
                         "Mesh.Gts.LineProp", "Mesh.Gts.LinePropNone", "Mesh.Gts.LineProp.Tip",
                         "Mesh.Group", "Tree.MeshGroups", "Mesh.Gts.Flow1D", "Mesh.Gts.Hint1D",
                         "Mesh.Gts.SeedOnlyDone", "Mesh.Gts.NeedSeedOrProp"
                     })
                Assert.Contains($"x:Key=\"{key}\"", t);
        }
        var zh = Read(Path.Combine("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"));
        var tip = Regex.Match(zh, @"x:Key=""Mesh\.Gts\.LineProp\.Tip"">(.*?)</sys:String>").Groups[1].Value;
        Assert.Contains("可选", tip);
        var hint = Regex.Match(zh, @"x:Key=""Mesh\.Gts\.Hint1D"">(.*?)</sys:String>").Groups[1].Value;
        Assert.True(hint.Contains("布种") || hint.Contains("网格组"), hint);
    }

    [Fact]
    public void SetSeed_OnlyIfNoSeed_Preserves_SizeControl()
    {
        var p = new ProjectData();
        var lines = new LineEditService();
        var controlled = lines.AddCurve(p, new Curve(new(0, 0), new(10, 0)));
        var plain = lines.AddCurve(p, new Curve(new(0, 1), new(10, 1)));
        MeshControlService.SetSeed(p, new[] { controlled }, 8, null, 1.2);
        Assert.Equal(8, p.Edges.First(e => e.Id == controlled).SeedCount);
        Assert.Equal(1.2, p.Edges.First(e => e.Id == controlled).SeedBias);

        var n = MeshControlService.SetSeed(p, new[] { controlled, plain }, null, 0.5, 1.0, onlyIfNoSeed: true);
        Assert.Equal(1, n);
        var ec = p.Edges.First(e => e.Id == controlled);
        Assert.Equal(8, ec.SeedCount);
        Assert.Equal(1.2, ec.SeedBias);
        var ep = p.Edges.First(e => e.Id == plain);
        Assert.Null(ep.SeedCount);
        Assert.Equal(0.5, ep.SeedSize);
    }

    [Fact]
    public void Run1D_With_LineProp_Writes_Group_And_Tree()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = OneLineWithTemplate();
                var edgeId = p.Edges[0].Id;
                var vm = SeedVm(p);
                vm.RefreshPropItems();
                var mesh = vm.MeshTool;
                mesh.Mode = "1d";
                mesh.Refresh();
                Assert.Null(mesh.SelectedLineProp);
                Assert.Contains(mesh.LinePropChoices, c => c.Prop == null);

                var prop = Assert.Single(mesh.LineProps);
                mesh.SelectedLineProp = prop;
                vm.Drawing.Selection.Add(edgeId);
                mesh.MeshGroup1DText = "newLineG";
                vm.Drawing.SeedSizeText = "0.8";
                mesh.SeedMethod = "size";

                mesh.Run1DExtractCommand.Execute(null);

                var m = Assert.Single(p.StructMembers);
                Assert.Equal("newLineG", m.Group);
                Assert.Contains(vm.Drawing.MeshGroupChoices, n => n == "newLineG");

                var gRoot = Assert.Single(vm.TreeRoots, r => r.Category == "meshgroup");
                Assert.Contains(gRoot.Children, c => c.Payload as string == "newLineG");
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err?.ToString());
    }

    [Fact]
    public void Run1D_AuxiliarySeed_Skips_Existing_SizeControl()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = OneLineWithTemplate();
                var controlled = p.Edges[0].Id;
                var plain = p.Edges[1].Id;
                MeshControlService.SetSeed(p, new[] { controlled }, 12, null, 1.5);

                var vm = SeedVm(p);
                var mesh = vm.MeshTool;
                mesh.Mode = "1d";
                mesh.Refresh();
                mesh.SelectedLineProp = null;
                vm.Drawing.Selection.Add(controlled);
                vm.Drawing.Selection.Add(plain);
                mesh.SeedMethod = "size";
                vm.Drawing.SeedSizeText = "0.25";

                mesh.Run1DExtractCommand.Execute(null);

                var ec = p.Edges.First(e => e.Id == controlled);
                Assert.Equal(12, ec.SeedCount);
                Assert.Equal(1.5, ec.SeedBias);
                var ep = p.Edges.First(e => e.Id == plain);
                Assert.Equal(0.25, ep.SeedSize);
                Assert.Empty(p.StructMembers);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err?.ToString());
    }

    [Fact]
    public void ToolViewModel_Apply1D_Optional_LineProp_Wired()
    {
        var vm = Read(Path.Combine("src", "Geo2D.App", "ViewModels", "ToolViewModels.cs"));
        Assert.Contains("LinePropChoices", vm);
        Assert.Contains("record LinePropChoice", vm);
        Assert.Contains("ApplySeedAuxiliary", vm);
        Assert.Contains("NotifyMeshGroupsChanged", vm);
        Assert.Contains("SelectedLineProp != null", vm);
        Assert.DoesNotContain("SelectedLineProp ??= LineProps.FirstOrDefault()", vm);
    }
}
