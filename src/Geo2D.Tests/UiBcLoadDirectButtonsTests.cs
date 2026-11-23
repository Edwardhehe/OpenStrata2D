using System.IO;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>边界页签：独立按钮 → 参数小窗 → Apply 进模型树（无列表为主流程）。</summary>
public class UiBcLoadDirectButtonsTests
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

    static ProjectData RectProject()
    {
        var p = new ProjectData();
        new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        p.Cases.Add(new LoadCaseModel { Id = 1, Name = "C1", Stage = 1 });
        TestMesh.SeedMinimal(p);
        return p;
    }

    [Fact]
    public void MainWindow_BoundaryTab_Has_Direct_Type_Buttons()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "MainWindow.xaml"));
        var iTab = xaml.IndexOf("Tab.Boundary", StringComparison.Ordinal);
        var iAnalysis = xaml.IndexOf("Tab.Analysis", iTab, StringComparison.Ordinal);
        Assert.True(iTab >= 0 && iAnalysis > iTab);
        var body = xaml.Substring(iTab, iAnalysis - iTab);
        Assert.Contains("OpenBcDialogCommand", body);
        Assert.Contains("Rib.Bc.Constraint", body);
        Assert.Contains("Rib.Bc.LineSpring", body);
        Assert.Contains("CommandParameter=\"line_spring\"", body);
        Assert.Contains("CommandParameter=\"spring\"", body);
        Assert.DoesNotContain("OpenBoundaryPageCommand", body);
        Assert.DoesNotContain("Rib.Boundary\"", body);
        Assert.Contains("OpenLoadDialogCommand", body);
        Assert.Contains("CommandParameter=\"point_force\"", body);
        Assert.Contains("CommandParameter=\"point_moment\"", body);
        Assert.Contains("CommandParameter=\"edge_pressure\"", body);
        Assert.Contains("CommandParameter=\"prestress\"", body);
        Assert.Contains("CommandParameter=\"gravity\"", body);
        Assert.Contains("CommandParameter=\"body\"", body);
        Assert.Contains("Rib.Bc.Constraint", body);
        Assert.Contains("Rib.Bc.Spring", body);
        Assert.Contains("Rib.Bc.LineSpring", body);
        Assert.Contains("Rib.Ld.Force", body);
        // legacy single list-window buttons removed from Boundary tab
        Assert.DoesNotContain("OpenBoundaryWindowCommand", body);
        Assert.DoesNotContain("OpenLoadWindowCommand", body);
    }

    [Fact]
    public void MeshTab_Keeps_Independent_Material_Prop_Size_And_1D2D_Buttons()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "MainWindow.xaml"));
        var iMesh = xaml.IndexOf("Tab.Mesh", StringComparison.Ordinal);
        var iBound = xaml.IndexOf("Tab.Boundary", iMesh, StringComparison.Ordinal);
        var body = xaml.Substring(iMesh, iBound - iMesh);
        Assert.Contains("OpenMaterialWindowCommand", body);
        Assert.Contains("OpenPropertyWindowCommand", body);
        Assert.Contains("OpenSizeControlCommand", body);
        Assert.Contains("OpenMeshDialogCommand", body);
        Assert.Contains("CommandParameter=\"1d\"", body);
        Assert.Contains("CommandParameter=\"2d\"", body);
        Assert.DoesNotContain("OpenMeshWindowCommand", body);
    }

    [Fact]
    public void Strings_Direct_Button_Keys_In_Both_Cultures()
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
                         "Rib.Bc.Constraint", "Rib.Bc.Disp", "Rib.Bc.Spring", "Rib.Bc.LineSpring",
                         "Rib.Bc.NodalHead", "Rib.Bc.SeepageFace",
                         "Bound.NodeSpring.DefaultName", "Bound.Disp.DefaultName", "Win.LineSpring", "Win.NodeSpring",
                         "Rib.Ld.Force", "Rib.Ld.Moment", "Rib.Ld.Pressure",
                         "Rib.Ld.Prestress", "Rib.Ld.Gravity", "Rib.Ld.Body",
                     })
                Assert.Contains($"x:Key=\"{key}\"", s);
        }
        var zh = Read(Path.Combine("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"));
        Assert.Contains(">约束<", zh);
        Assert.Contains(">强制位移<", zh);
        Assert.Contains(">节点弹簧<", zh);
        Assert.Contains(">线弹性边界<", zh);
        Assert.Contains(">集中力<", zh);
        Assert.Contains(">弯矩<", zh);
        Assert.Contains(">压力<", zh);
        Assert.Contains(">预应力<", zh);
    }

    [Fact]
    public void OpenBcDialog_Creates_Draft_Apply_Puts_Tree_Node()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = RectProject();
                var dir = Path.Combine(Path.GetTempPath(), "geo2d_bcbtn_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                var db = new ProjectDbService();
                var seeded = db.CreateNew(dir);
                seeded.Points = p.Points;
                seeded.Edges = p.Edges;
                seeded.Cases = p.Cases;
                db.Save(seeded);
                var loaded = db.Load(seeded.DbPath);

                TestMesh.SeedMinimal(loaded);
                var vm = new MainViewModel { Headless = true, Project = loaded };
                foreach (var c in loaded.Cases) vm.Cases.Add(c);
                string? shown = null;
                vm.ShowWindow = n => shown = n;

                vm.OpenBcDialogCommand.Execute("constraint");
                Assert.Equal("boundary", shown);
                Assert.NotNull(vm.SelectedConstraint);
                // 开窗只建游离草稿：集合/工程条数不变，选中项有值
                Assert.Empty(vm.Constraints);
                Assert.Empty(loaded.Constraints);
                // 约束下拉已去掉「固定」，对话框默认铰接；fixed 仍可由旧入口/脚本显式指定。
                Assert.Equal("hinge", vm.SelectedConstraint!.Type);
                vm.SelectedConstraint.Group = "bc_btn";
                vm.SelectedConstraint.Target = $"E{loaded.Edges[0].Id}";
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                vm.ApplyEditsCommand.Execute(null);

                var root = vm.TreeRoots.FirstOrDefault(r => r.Category == "constraint");
                Assert.NotNull(root);
                Assert.Contains(root!.Children, n => n.Payload as string == "bc_btn");

                shown = null;
                vm.OpenBcDialogCommand.Execute("disp");
                Assert.Equal("bound-disp", shown);
                Assert.Equal("disp", vm.SelectedConstraint!.Type);
                Assert.False(vm.BoundTypeEditable);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void OpenLoadDialog_Creates_Draft_Apply_Puts_Tree_Node()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = RectProject();
                var dir = Path.Combine(Path.GetTempPath(), "geo2d_ldbtn_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                var db = new ProjectDbService();
                var seeded = db.CreateNew(dir);
                seeded.Points = p.Points;
                seeded.Edges = p.Edges;
                seeded.Cases = p.Cases;
                db.Save(seeded);
                var loaded = db.Load(seeded.DbPath);

                TestMesh.SeedMinimal(loaded);
                var vm = new MainViewModel { Headless = true, Project = loaded };
                foreach (var c in loaded.Cases) vm.Cases.Add(c);
                string? shown = null;
                vm.ShowWindow = n => shown = n;

                vm.OpenLoadDialogCommand.Execute("point_force");
                Assert.Equal("load", shown);
                Assert.NotNull(vm.SelectedLoad);
                Assert.Equal("point_force", vm.SelectedLoad!.Type);
                Assert.False(vm.LoadTypeEditable);
                // 开窗只建游离草稿：集合条数不变
                Assert.Empty(vm.Loads);
                Assert.Empty(loaded.Loads);
                vm.SelectedLoad.Group = "lg_btn";
                vm.SelectedLoad.Fy = -5e3;
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                vm.ApplyEditsCommand.Execute(null);

                var root = vm.TreeRoots.FirstOrDefault(r =>
                    r.Category == "load" && r.Children.Any(ch => ch.Payload is string));
                Assert.NotNull(root);
                Assert.Contains(root!.Children, n => n.Payload as string == "lg_btn");

                shown = null;
                vm.OpenLoadDialogCommand.Execute("point_moment");
                Assert.Equal("load", shown);
                Assert.Equal("point_moment", vm.SelectedLoad!.Type);
                Assert.Equal(10e3, vm.SelectedLoad.Magnitude);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }
}
