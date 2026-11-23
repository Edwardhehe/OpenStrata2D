using System.IO;
using System.Text.RegularExpressions;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>Divide mesh: 1D/2D direct compact dialogs (no list-first MeshWindow).</summary>
public class UiMeshGen1d2dTests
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

    [Fact]
    public void MeshWindow_Is_Compact_And_Has_1D_2D_Fields()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "MeshWindow.xaml"));
        Assert.Contains("Width=\"420\"", xaml);
        Assert.Contains("MinWidth=\"380\"", xaml);
        Assert.Contains("SizeToContent=\"Height\"", xaml);
        Assert.DoesNotContain("DataGrid", xaml);
        Assert.Contains("Mesh.Gts.Target", xaml);
        Assert.Contains("PrepareSelectCommand", xaml);
        Assert.Contains("Mesh.Gts.FaceProp", xaml);
        Assert.Contains("FacePropChoices", xaml);
        Assert.Contains("Mesh.Size", xaml);
        Assert.Contains("Mesh.ElemType", xaml);
        Assert.Contains("ElemTypeChoices", xaml);
        Assert.Contains("SelectedElemType", xaml);
        Assert.Contains("Mesh.Group", xaml);
        Assert.Contains("Run2DMeshCommand", xaml);
        Assert.Contains("Mesh.Gts.SeedMethod", xaml);
        Assert.Contains("Mesh.Gts.SeedBySize", xaml);
        Assert.Contains("Mesh.Gts.SeedByCount", xaml);
        Assert.Contains("Mesh.Gts.Beta", xaml);
        Assert.Contains("Mesh.Gts.LineProp", xaml);
        Assert.Contains("LinePropChoices", xaml);
        Assert.Contains("MeshGroup1DText", xaml);
        Assert.Contains("Run1DExtractCommand", xaml);
        Assert.DoesNotContain("GapHint", xaml);
        Assert.Contains("{Binding Hint}", xaml);
        Assert.Contains("ShowModePicker", xaml);
        Assert.Contains("WindowTitle", xaml);
    }

    [Fact]
    public void Strings_Present_In_Both_Cultures()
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
                         "Mesh.Gts.Target", "Mesh.Gts.SeedMethod", "Mesh.Gts.SeedBySize", "Mesh.Gts.SeedByCount",
                         "Mesh.Gts.Beta", "Mesh.Elem.Quad", "Mesh.Elem.Tri", "Mesh.Elem.Mix",
                         "Mesh.Gts.Gap.Mix", "Mesh.Gts.Gap.Group1D", "Mesh.Gts.Mode1D", "Mesh.Gts.Mode2D",
                         "Rib.Mesh.1D", "Rib.Mesh.2D", "Win.Mesh.1D", "Win.Mesh.2D"
                     })
                Assert.Contains($"x:Key=\"{key}\"", t);
        }
    }

    [Fact]
    public void ToolViewModel_Wires_Seed_ElemType_Lock_And_Gaps()
    {
        var vm = Read(Path.Combine("src", "Geo2D.App", "ViewModels", "ToolViewModels.cs"));
        Assert.Contains("class MeshToolViewModel", vm);
        Assert.Contains("SelectedElemType", vm);
        Assert.Contains("SeedMethod", vm);
        Assert.Contains("SeedBySize", vm);
        Assert.Contains("ApplySeedAuxiliary", vm);
        Assert.Contains("AssignTemplate", vm);
        Assert.Contains("Mesh.Gts.Gap.Mix", vm);
        Assert.Contains("LinePropChoices", vm);
        Assert.Contains("record MeshElemTypeChoice", vm);
        Assert.Contains("ModeLocked", vm);
        Assert.Contains("ShowModePicker", vm);
        Assert.Contains("PrepareOpen", vm);
        Assert.Contains("OpenMeshDialog", vm);
    }

    [Fact]
    public void OpenMeshDialog_Locks_Mode()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
                string? shown = null;
                vm.ShowWindow = n => shown = n;
                vm.OpenMeshDialogCommand.Execute("1d");
                Assert.Equal("mesh", shown);
                Assert.True(vm.MeshTool.ModeLocked);
                Assert.Equal("1d", vm.MeshTool.Mode);
                Assert.False(vm.MeshTool.ShowModePicker);
                shown = null;
                vm.OpenMeshDialogCommand.Execute("2d");
                Assert.Equal("mesh", shown);
                Assert.True(vm.MeshTool.ModeLocked);
                Assert.Equal("2d", vm.MeshTool.Mode);
                vm.OpenMeshWindowCommand.Execute(null);
                Assert.False(vm.MeshTool.ModeLocked);
                Assert.True(vm.MeshTool.ShowModePicker);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void MeshControl_Mix_Maps_And_Normalizes()
    {
        Assert.Equal("mix", MeshControlService.NormalizeElementType("mix"));
        Assert.Contains("script gap", MeshControlService.DescribeGmshMapping("mix"));
        Assert.Contains("Algorithm=6", MeshControlService.DescribeGmshMapping("tri"));
        Assert.Contains("setRecombine", MeshControlService.DescribeGmshMapping("quad"));
    }

    [Fact]
    public void FlowStrings_Mention_Divide_Fields()
    {
        var zh = Read(Path.Combine("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"));
        var flow2d = Regex.Match(zh, @"x:Key=""Mesh\.Gts\.Flow2D"">(.*?)</sys:String>").Groups[1].Value;
        Assert.Contains("2D", flow2d);
        Assert.Contains("划分", flow2d);
        Assert.Contains("选面", flow2d);
        var flow1d = Regex.Match(zh, @"x:Key=""Mesh\.Gts\.Flow1D"">(.*?)</sys:String>").Groups[1].Value;
        Assert.Contains("1D", flow1d);
        Assert.True(flow1d.Length > 20, flow1d);
    }

    [Fact]
    public void MeshWindow_1D_Mode_Opens_And_Width_420()
    {
        // XAML contract (WPF Width is compile-time attribute; headless open checks mode lock).
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "MeshWindow.xaml"));
        Assert.Contains("Width=\"420\"", xaml);
        Assert.Contains("MinWidth=\"380\"", xaml);
        Assert.Contains("Is1D", xaml);
        Assert.Contains("Run1DExtractCommand", xaml);
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
                string? shown = null;
                vm.ShowWindow = n => shown = n;
                vm.OpenMeshDialogCommand.Execute("1d");
                Assert.Equal("mesh", shown);
                Assert.Equal("1d", vm.MeshTool.Mode);
                Assert.True(vm.MeshTool.Is1D);
                Assert.True(vm.MeshTool.ModeLocked);
                Assert.False(vm.MeshTool.ShowModePicker);
                Assert.False(string.IsNullOrEmpty(vm.MeshTool.Hint));
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void MeshWindow_2D_Mode_Opens_And_Width_420()
    {
        // Shared MeshWindow: 2D ribbon open uses same Width=420/MinWidth=380; Hint2D short, no GapHint.
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "MeshWindow.xaml"));
        Assert.Contains("Width=\"420\"", xaml);
        Assert.Contains("MinWidth=\"380\"", xaml);
        Assert.Contains("Is2D", xaml);
        Assert.Contains("Run2DMeshCommand", xaml);
        Assert.Contains("Mesh.Gts.FaceProp", xaml);
        Assert.DoesNotContain("GapHint", xaml);
        var zh = Read(Path.Combine("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"));
        var en = Read(Path.Combine("src", "Geo2D.App", "Resources", "Strings.en-US.xaml"));
        var hintZh = Regex.Match(zh, @"x:Key=""Mesh\.Gts\.Hint2D"">(.*?)</sys:String>").Groups[1].Value;
        var hintEn = Regex.Match(en, @"x:Key=""Mesh\.Gts\.Hint2D"">(.*?)</sys:String>").Groups[1].Value;
        Assert.Contains("划分", hintZh);
        Assert.Contains("未选", hintZh);
        Assert.True(hintZh.Length > 8 && hintZh.Length <= 160, "Hint2D zh len=" + hintZh.Length);
        Assert.Contains("Divide", hintEn);
        Assert.True(hintEn.Length > 8 && hintEn.Length <= 240, "Hint2D en len=" + hintEn.Length);
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
                string? shown = null;
                vm.ShowWindow = n => shown = n;
                vm.OpenMeshDialogCommand.Execute("2d");
                Assert.Equal("mesh", shown);
                Assert.Equal("2d", vm.MeshTool.Mode);
                Assert.True(vm.MeshTool.Is2D);
                Assert.True(vm.MeshTool.ModeLocked);
                Assert.False(vm.MeshTool.ShowModePicker);
                Assert.False(string.IsNullOrEmpty(vm.MeshTool.Hint));
                Assert.False(string.IsNullOrWhiteSpace(vm.MeshTool.WindowTitle));
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }


}
