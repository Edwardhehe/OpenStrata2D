using System.IO;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>荷载窗：MIDAS 式基本/数值/工况；2D 分量；预应力仅桁架/梁；荷载组进模型树。</summary>
public class UiLoadMidasTests
{
    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "LoadWindow.xaml")))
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

    static ProjectData RectProject()
    {
        var p = new ProjectData();
        new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        return p;
    }

    [Fact]
    public void LoadWindow_Is_Compact_Midas_Tabs_No_3D_Dofs()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "LoadWindow.xaml"));
        Assert.Contains("Width=\"380\"", xaml);
        Assert.DoesNotContain("ItemsSource=\"{Binding Loads}\"", xaml);
        Assert.DoesNotContain("AddLoadCommand", xaml);
        Assert.Contains("Load.Tab.Basic", xaml);
        Assert.Contains("Load.Tab.Values", xaml);
        Assert.Contains("Load.Tab.Cases", xaml);
        Assert.Contains("LoadGroupNames", xaml);
        Assert.Contains("LoadTargetKindChoices", xaml);
        Assert.Contains("point_force", xaml);
        Assert.Contains("point_moment", xaml);
        Assert.Contains("prestress", xaml);
        Assert.Contains("Load.Mz", xaml);
        Assert.DoesNotContain(">uz<", xaml);
        Assert.DoesNotContain(">Fz<", xaml);
        Assert.DoesNotContain(">rx<", xaml);
        Assert.DoesNotContain(">ry<", xaml);
        Assert.DoesNotContain(">Mx<", xaml);
        Assert.DoesNotContain(">My<", xaml);
        Assert.Contains("Load.Prestress.Tip", xaml);
    }

    [Fact]
    public void Strings_Load_Midas_Keys_In_Both_Cultures()
    {
        foreach (var file in new[]
                 {
                     Path.Combine("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"),
                     Path.Combine("src", "Geo2D.App", "Resources", "Strings.en-US.xaml"),
                 })
        {
            var s = Read(file);
            foreach (var key in new[]
                     {
                         "Load.Tab.Basic", "Load.Tab.Values", "Load.Tab.Cases",
                         "Load.Group", "Load.Group.Tip", "Load.Hint",
                         "Load.Moment", "Load.Prestress", "Load.Mz",
                         "Load.TargetKind.Struct", "Load.Prestress.Tip", "Dlg.PrestressNeed",
                     })
                Assert.Contains($"x:Key=\"{key}\"", s);
        }
        var zh = Read(Path.Combine("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"));
        Assert.Contains(">基本<", zh);
        Assert.Contains(">数值<", zh);
        Assert.Contains("x:Key=\"Load.Group\">组<", zh);
        Assert.Contains("桁架", zh);
    }

    [Fact]
    public void LoadTypes_Include_Prestress_And_TargetKinds_2D()
    {
        Assert.Contains("prestress", BoundaryLoadService.LoadTypes);
        Assert.Equal(new[] { "vertex", "node" }, BoundaryLoadService.LoadTargetKindIds("point_force"));
        Assert.Equal(new[] { "vertex", "node" }, BoundaryLoadService.LoadTargetKindIds("point_moment"));
        Assert.Equal(new[] { "line" }, BoundaryLoadService.LoadTargetKindIds("edge_pressure"));
        Assert.Equal(new[] { "struct" }, BoundaryLoadService.LoadTargetKindIds("prestress"));
        Assert.True(BoundaryLoadService.IsPrestressableElement("truss"));
        Assert.True(BoundaryLoadService.IsPrestressableElement("beam"));
        Assert.True(BoundaryLoadService.IsPrestressableElement("truss_c"));
        Assert.False(BoundaryLoadService.IsPrestressableElement("spring"));
        Assert.Equal("struct", BoundaryLoadService.InferLoadTargetKind("prestress", "S2"));
        Assert.Equal("vertex", BoundaryLoadService.InferLoadTargetKind("point_force", "P1"));
    }

    [Fact]
    public void ParseTarget_Supports_Struct_S()
    {
        var (k, id) = ProjectDbService.ParseTarget("S12");
        Assert.Equal("struct", k);
        Assert.Equal(12, id);
    }

    [Fact]
    public void ApplyEdits_Persists_LoadGroup_Tree_And_Prestress_Sync()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = RectProject();
                p.Cases.Add(new LoadCaseModel { Id = 1, Name = "C1", Stage = 1 });
                p.StructTemplates.Add(new StructTemplate
                {
                    Id = 1, Name = "beam1", Type = "beam", Element = "beam", E = 2e11, A = 0.01, I = 1e-4
                });
                p.StructTemplates.Add(new StructTemplate
                {
                    Id = 2, Name = "truss1", Type = "strut", Element = "truss", E = 2e11, A = 0.005
                });
                p.StructMembers.Add(new StructMember { Id = 1, Name = "B1", TemplateId = 1, EdgesJson = "[]" });
                p.StructMembers.Add(new StructMember { Id = 2, Name = "T1", TemplateId = 2, EdgesJson = "[]" });

                p.Loads.Add(new LoadModel
                {
                    Id = 1, Name = "F1", Type = "point_force", Target = $"P{p.Points[0].Id}",
                    CaseId = 1, Fx = 0, Fy = -1e3, Group = "lg_surf"
                });
                p.Loads.Add(new LoadModel
                {
                    Id = 2, Name = "Q1", Type = "edge_pressure", Target = $"E{p.Edges[0].Id}",
                    CaseId = 1, Q1 = 50e3, Q2 = 50e3, Group = "lg_edge"
                });
                p.Loads.Add(new LoadModel
                {
                    Id = 3, Name = "PS1", Type = "prestress", Target = "S1",
                    CaseId = 1, Magnitude = 250e3, Group = "lg_pre"
                });
                p.Loads.Add(new LoadModel
                {
                    Id = 4, Name = "loose", Type = "point_force", Target = $"P{p.Points[1].Id}",
                    CaseId = 1, Fy = -100
                });

                var dir = Path.Combine(Path.GetTempPath(), "geo2d_ld_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                var dbSvc = new ProjectDbService();
                var seeded = dbSvc.CreateNew(dir);
                seeded.Points = p.Points;
                seeded.Edges = p.Edges;
                seeded.Cases = p.Cases;
                seeded.Loads = p.Loads;
                seeded.StructTemplates = p.StructTemplates;
                seeded.StructMembers = p.StructMembers;
                dbSvc.Save(seeded);

                var loaded = dbSvc.Load(seeded.DbPath);
                Assert.Equal("lg_surf", loaded.Loads.First(l => l.Name == "F1").Group);
                Assert.Equal("lg_pre", loaded.Loads.First(l => l.Name == "PS1").Group);
                Assert.Equal("prestress", loaded.Loads.First(l => l.Name == "PS1").Type);
                Assert.Equal(250e3, loaded.Loads.First(l => l.Name == "PS1").Magnitude);

                var vm = new MainViewModel { Headless = true, Project = loaded };
                foreach (var l in loaded.Loads) vm.Loads.Add(l);
                foreach (var c in loaded.Cases) vm.Cases.Add(c);
                foreach (var t in loaded.StructTemplates) vm.StructTemplates.Add(t);
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                vm.ApplyEditsCommand.Execute(null);

                Assert.Contains(vm.LoadGroupNames, n => n == "lg_surf");
                Assert.Contains(vm.LoadGroupNames, n => n == "lg_edge");
                Assert.Contains(vm.LoadGroupNames, n => n == "lg_pre");

                var root = vm.TreeRoots.FirstOrDefault(r => r.Category == "load" && r.Payload == null && r.Children.Count > 0
                    && r.Children.Any(ch => ch.Payload is string));
                Assert.NotNull(root);
                Assert.Contains(root!.Children, n => n.Payload as string == "lg_surf");
                Assert.Contains(root.Children, n => n.Payload as string == "lg_pre");
                Assert.Contains(root.Children, n =>
                    n.Title.Contains("未编组") || n.Title.Contains("Ungrouped")
                    || n.Children.Any(ch => ch.Payload is LoadModel lm && lm.Name == "loose"));

                // prestress synced to template
                Assert.Equal(250e3, loaded.StructTemplates.First(x => x.Id == 1).Prestress);

                // Add moment enabled
                vm.AddLoadCommand.Execute("point_moment");
                Assert.Contains(vm.Loads, l => l.Type == "point_moment" && l.Magnitude == 10e3);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }
    [Fact]
    public void ModelTree_Shows_LoadGroups_And_ConstraintGroups()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = RectProject();
                p.Cases.Add(new LoadCaseModel { Id = 1, Name = "C1", Stage = 1 });
                p.Constraints.Add(new ConstraintModel
                {
                    Id = 1, Name = "base", Target = $"E{p.Edges[0].Id}", Type = "fixed", Group = "bc_base"
                });
                p.Constraints.Add(new ConstraintModel
                {
                    Id = 2, Name = "loose_bc", Target = $"P{p.Points[0].Id}", Type = "fixed"
                });
                p.Loads.Add(new LoadModel
                {
                    Id = 1, Name = "F1", Type = "point_force", Target = $"P{p.Points[0].Id}",
                    CaseId = 1, Fy = -1e3, Group = "lg_a"
                });
                p.Loads.Add(new LoadModel
                {
                    Id = 2, Name = "loose_ld", Type = "point_force", Target = $"P{p.Points[1].Id}",
                    CaseId = 1, Fy = -100
                });

                var vm = new MainViewModel { Headless = true, Project = p };
                foreach (var c in p.Constraints) vm.Constraints.Add(c);
                foreach (var l in p.Loads) vm.Loads.Add(l);
                foreach (var c in p.Cases) vm.Cases.Add(c);
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                vm.ApplyEditsCommand.Execute(null);

                var cRoot = vm.TreeRoots.FirstOrDefault(r => r.Category == "constraint");
                Assert.NotNull(cRoot);
                Assert.Contains(cRoot!.Children, n => n.Payload as string == "bc_base");
                Assert.True(cRoot.Children.Any(n =>
                    (n.Title?.Contains("未编组") == true) || (n.Title?.Contains("Ungrouped") == true)
                    || n.Children.Any(ch => ch.Payload is ConstraintModel cm && cm.Name == "loose_bc")));

                var lRoot = vm.TreeRoots.FirstOrDefault(r => r.Category == "load" && r.Children.Any(ch => ch.Payload is string || ch.Payload is LoadModel));
                Assert.NotNull(lRoot);
                Assert.Contains(lRoot!.Children, n => n.Payload as string == "lg_a");
                Assert.True(lRoot.Children.Any(n =>
                    (n.Title?.Contains("未编组") == true) || (n.Title?.Contains("Ungrouped") == true)
                    || n.Children.Any(ch => ch.Payload is LoadModel lm && lm.Name == "loose_ld")));

                // Analysis worktab must Allow both categories
                Assert.True(SideTreeLayers.Show("constraint", SideTreeLayers.Analysis));
                Assert.True(SideTreeLayers.Show("load", SideTreeLayers.Analysis));
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

}
