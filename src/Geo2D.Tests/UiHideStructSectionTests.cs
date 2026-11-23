using System.IO;
using System.Text.RegularExpressions;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// Cancel user-visible StructWindow entries (Analysis ribbon/menu/tree).
/// Backend Sections / StructTemplates remain; tree data may still show.
/// </summary>
public class UiHideStructSectionTests
{
    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "MainWindow.xaml")))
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
    public void MainWindow_AnalysisTab_Has_No_StructWindow_Button()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "MainWindow.xaml"));
        var iTab = xaml.IndexOf("Tab.Analysis", StringComparison.Ordinal);
        var iResult = xaml.IndexOf("Tab.Result", iTab, StringComparison.Ordinal);
        Assert.True(iTab >= 0 && iResult > iTab);
        var body = xaml.Substring(iTab, iResult - iTab);
        Assert.DoesNotContain("OpenStructWindowCommand", body);
        Assert.DoesNotContain("Rib.StructWindow", body);
        Assert.Contains("OpenStageWindowCommand", body);
        Assert.Contains("OpenAnalysisWindowCommand", body);
    }

    [Fact]
    public void MainWindow_AnalysisMenu_Has_No_StructWindow_Item()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "MainWindow.xaml"));
        var iMenu = xaml.IndexOf("DynamicResource Menu.Analysis}", StringComparison.Ordinal);
        var iTools = xaml.IndexOf("DynamicResource Menu.Tools}", iMenu, StringComparison.Ordinal);
        Assert.True(iMenu >= 0 && iTools > iMenu);
        var body = xaml.Substring(iMenu, iTools - iMenu);
        Assert.DoesNotContain("OpenStructWindowCommand", body);
        Assert.DoesNotContain("Menu.Analysis.StructWindow", body);
        Assert.Contains("OpenStageWindowCommand", body);
        Assert.Contains("OpenAnalysisWindowCommand", body);
    }

    [Fact]
    public void MainWindow_No_OpenStructWindowCommand_Anywhere()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "MainWindow.xaml"));
        Assert.DoesNotContain("OpenStructWindowCommand", xaml);
        Assert.DoesNotContain("Rib.StructWindow", xaml);
        Assert.DoesNotContain("Menu.Analysis.StructWindow", xaml);
    }

    [Fact]
    public void OpenStructWindowCommand_Is_NoOp_Does_Not_Show_Struct()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var shown = new List<string>();
                var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
                vm.ShowWindow = shown.Add;
                vm.OpenStructWindowCommand.Execute(null);
                Assert.DoesNotContain("struct", shown);
                Assert.Empty(shown);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void Tree_EditNode_Struct_And_Stemplate_Do_Not_Open_StructWindow()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var shown = new List<string>();
                var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
                vm.ShowWindow = shown.Add;

                var structNode = new TreeNodeViewModel("members", "struct");
                vm.EditNodeCommand.Execute(structNode);
                Assert.DoesNotContain("struct", shown);

                var tpl = new StructTemplate { Id = 1, Name = "pile-tpl", Type = "pile" };
                var tplNode = new TreeNodeViewModel("tpl", "stemplate", tpl);
                vm.EditNodeCommand.Execute(tplNode);
                Assert.DoesNotContain("struct", shown);
                Assert.Empty(shown);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void Tree_Still_Builds_Sections_And_Templates_Nodes()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = new ProjectData();
                p.Sections.Add(new StructSection
                {
                    Id = 1, Name = "sec1", Type = "rect", B = 0.5, H = 0.8, A = 0.4, I = 0.02
                });
                p.StructTemplates.Add(new StructTemplate
                {
                    Id = 1, Name = "tpl1", Type = "beam", SectionId = 1, A = 0.4, I = 0.02
                });
                var vm = new MainViewModel { Headless = true, Project = p };
                vm.Sections.Add(p.Sections[0]);
                vm.StructTemplates.Add(p.StructTemplates[0]);
                vm.SideTreeTabIndex = SideTreeLayers.Model;
                vm.ApplyEditsCommand.Execute(null);

                Assert.Contains(vm.TreeRoots, r => r.Category == "section");
                Assert.Contains(vm.TreeRoots, r => r.Category == "prop");
                var secRoot = Assert.Single(vm.TreeRoots, r => r.Category == "section");
                Assert.Contains(secRoot.Children, c => c.Payload is StructSection s && s.Name == "sec1");
                var propRoot = Assert.Single(vm.TreeRoots, r => r.Category == "prop");
                var tplRoot = Assert.Single(propRoot.Children, r => r.Category == "stemplate");
                Assert.Contains(tplRoot.Children, c => c.Payload is StructTemplate t && t.Name == "tpl1");
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void StructWindow_Removed_ShowTool_And_OpenStruct_Do_Not_Open()
    {
        var path = Path.Combine(FindRepoRoot(), "src", "Geo2D.App", "Views", "StructWindow.xaml");
        Assert.False(File.Exists(path), "StructWindow should be deleted");
        var mainCs = Read(Path.Combine("src", "Geo2D.App", "Views", "MainWindow.xaml.cs"));
        Assert.Contains("IsRemovedTool", mainCs);
        Assert.DoesNotContain("new StructWindow", mainCs);
        var main = Read(Path.Combine("src", "Geo2D.App", "Views", "MainWindow.xaml"));
        Assert.DoesNotContain("OpenStructWindowCommand", main);
        var vm = Read(Path.Combine("src", "Geo2D.App", "ViewModels", "ToolViewModels.cs"));
        Assert.Contains("public void OpenStructWindow()", vm);
        Assert.False(Regex.IsMatch(vm, @"ShowWindow\?\.Invoke\(""struct""\)"),
            "EditNode/OpenStruct must not Invoke ShowWindow(struct)");
        Assert.True(Regex.IsMatch(vm, @"OpenStructWindow\(\)\s*\{\s*// no-op", RegexOptions.Singleline));
    }

    [Fact]
    public void Analysis_Stage_And_AnalysisWindow_Still_Open()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var shown = new List<string>();
                var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
                vm.ShowWindow = shown.Add;
                vm.OpenStageWindowCommand.Execute(null);
                vm.OpenAnalysisWindowCommand.Execute(null);
                Assert.Contains("stage", shown);
                Assert.Contains("analysis", shown);
                Assert.DoesNotContain("struct", shown);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }
}