using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>渗流边界（GTS 节点水头/渗流面）：存库、导出、树与力学约束分离。</summary>
public class SeepageBcTests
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
        throw new DirectoryNotFoundException("repo root");
    }

    static string Read(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { FindRepoRoot() }.Concat(parts).ToArray()));

    static string Tmp() => Path.Combine(Path.GetTempPath(), "geo2d_seep_bc_" + System.Guid.NewGuid().ToString("N"));

    static ProjectData RectProject(string dir)
    {
        var db = new ProjectDbService();
        var p = db.CreateNew(dir);
        new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        db.Save(p);
        return db.Load(dir);
    }

    [Fact]
    public void Model_And_Db_RoundTrip_SeepageBcs()
    {
        var dir = Tmp();
        try
        {
            var p = RectProject(dir);
            p.SeepageBcs.Add(new SeepageBcModel
            {
                Id = 1, Name = "H-left", Kind = "nodal_head", Target = "E1",
                Value = 20, HeadType = "total", Group = "seep-g1", QZeroWhenBelow = true
            });
            p.SeepageBcs.Add(new SeepageBcModel
            {
                Id = 2, Name = "Face", Kind = "seepage_face", Target = "E2", Group = "seep-g1"
            });
            new ProjectDbService().Save(p);
            var q = new ProjectDbService().Load(dir);
            Assert.Equal(2, q.SeepageBcs.Count);
            Assert.Equal("nodal_head", q.SeepageBcs[0].Kind);
            Assert.Equal(20, q.SeepageBcs[0].Value);
            Assert.Equal("total", q.SeepageBcs[0].HeadType);
            Assert.True(q.SeepageBcs[0].QZeroWhenBelow);
            Assert.Equal("seep-g1", q.SeepageBcs[0].Group);
            Assert.Equal("seepage_face", q.SeepageBcs[1].Kind);
            Assert.Empty(q.Constraints);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ScriptGenerator_Exports_SeepageBcs_Separate_From_Constraints()
    {
        var dir = Tmp();
        try
        {
            var p = RectProject(dir);
            p.Constraints.Add(new ConstraintModel { Id = 1, Name = "fix", Target = "E1", Type = "fixed", Group = "bc-g1" });
            p.SeepageBcs.Add(new SeepageBcModel
            {
                Id = 1, Name = "H", Kind = "nodal_head", Target = "E2", Value = 8, HeadType = "pressure", Group = "seep-g1"
            });
            var par = JsonNode.Parse(new ScriptGenerator().ParamsJson(p))!.AsObject();
            Assert.True(par.ContainsKey("constraints"));
            Assert.True(par.ContainsKey("seepage_bcs"));
            Assert.Equal(1, par["constraints"]!.AsArray().Count);
            Assert.Equal(1, par["seepage_bcs"]!.AsArray().Count);
            Assert.Equal("nodal_head", par["seepage_bcs"]![0]!["kind"]!.GetValue<string>());
            Assert.Equal("pressure", par["seepage_bcs"]![0]!["head_type"]!.GetValue<string>());
            Assert.Equal(8, par["seepage_bcs"]![0]!["value"]!.GetValue<double>());
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Validate_Requires_Value_For_NodalHead()
    {
        var dir = Tmp();
        try
        {
            var p = RectProject(dir);
            p.SeepageBcs.Add(new SeepageBcModel { Id = 1, Name = "bad", Kind = "nodal_head", Target = "E1", Value = null });
            var errs = new BoundaryLoadService().Validate(p);
            Assert.Contains(errs, e => e.Contains("bad", System.StringComparison.Ordinal));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void NodalHead_And_SeepageFace_Windows_Have_Seepage_Fields()
    {
        // 渗流已从 BoundaryWindow 拆到独立窗，不再断言 Bound.Tab.Seepage
        var nh = Read("src", "Geo2D.App", "Views", "NodalHeadWindow.xaml");
        Assert.Contains("SelectedSeepageBc", nh);
        Assert.Contains("Bound.Seepage.HeadType", nh);
        Assert.Contains("ApplyEditsCommand", nh);
        var sf = Read("src", "Geo2D.App", "Views", "SeepageFaceWindow.xaml");
        Assert.Contains("SelectedSeepageBc", sf);
        Assert.Contains("Bound.Seepage.FaceHint", sf);
        Assert.Contains("ApplyEditsCommand", sf);
        var bx = Read("src", "Geo2D.App", "Views", "BoundaryWindow.xaml");
        Assert.DoesNotContain("Bound.Tab.Seepage", bx);
    }

    [Fact]
    public void MainWindow_BoundaryTab_Has_Seepage_Buttons()
    {
        var xaml = Read("src", "Geo2D.App", "Views", "MainWindow.xaml");
        var iTab = xaml.IndexOf("Tab.Boundary", System.StringComparison.Ordinal);
        var iAnalysis = xaml.IndexOf("Tab.Analysis", iTab, System.StringComparison.Ordinal);
        var body = xaml.Substring(iTab, iAnalysis - iTab);
        Assert.Contains("OpenBcDialogCommand", body);
        Assert.Contains("CommandParameter=\"nodal_head\"", body);
        Assert.Contains("CommandParameter=\"seepage_face\"", body);
        Assert.Contains("Rib.Bc.NodalHead", body);
        Assert.Contains("Rib.Bc.SeepageFace", body);
        Assert.DoesNotContain("OpenBoundaryPageCommand", body);
    }

    [Fact]
    public void OpenBcDialog_NodalHead_Creates_Draft_SeepageBc_Not_Constraint()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            if (vm.Project != null) TestMesh.SeedMinimal(vm.Project);
            Assert.Empty(vm.SeepageBcs);
                vm.OpenBcDialogCommand.Execute("nodal_head");
                // 开窗只建游离草稿：集合仍空，但 SelectedSeepageBc 有值
                Assert.Empty(vm.SeepageBcs);
                Assert.Empty(vm.Project!.SeepageBcs);
                Assert.NotNull(vm.SelectedSeepageBc);
                Assert.Equal("nodal_head", vm.SelectedSeepageBc!.Kind);
                Assert.Equal("nodal_head", vm.BoundDialogMode);
                // 适用之后才有一条，且不进 Constraints
                vm.ApplyEditsCommand.Execute(null);
                Assert.Single(vm.SeepageBcs);
                Assert.Equal("nodal_head", vm.SeepageBcs[0].Kind);
                Assert.DoesNotContain(vm.Constraints, c => c.Type is "nodal_head" or "seepage_face");

            vm.OpenBcDialogCommand.Execute("seepage_face");
            Assert.Single(vm.SeepageBcs); // 开窗不新增
            Assert.Equal("seepage_face", vm.SelectedSeepageBc!.Kind);
            vm.ApplyEditsCommand.Execute(null);
            Assert.Equal(2, vm.SeepageBcs.Count);
            Assert.Equal("seepage_face", vm.SeepageBcs[1].Kind);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Tree_Category_SeepageBc_Separate_From_Constraint()
    {
        var vmSrc = Read("src", "Geo2D.App", "ViewModels", "MainViewModel.cs");
        Assert.Contains("Tree.SeepageBcs", vmSrc);
        Assert.Contains("\"seepage_bc\"", vmSrc);
        Assert.Contains("SeepageGroups", vmSrc);
    }

    [Fact]
    public void Strings_Seepage_Keys_Both_Cultures()
    {
        foreach (var f in new[] { "Strings.zh-CN.xaml", "Strings.en-US.xaml" })
        {
            var s = Read("src", "Geo2D.App", "Resources", f);
            foreach (var k in new[] { "Bound.Tab.Seepage", "Rib.Bc.NodalHead", "Rib.Bc.SeepageFace", "Tree.SeepageBcs", "Bound.Seepage.HeadTotal", "Bound.Seepage.HeadPressure" })
                Assert.Contains($"x:Key=\"{k}\"", s);
        }
    }

    [Fact]
    public void SeepageSteady_Accepts_ExplicitBc_Kwarg()
    {
        var py = Read("src", "Geo2D.App", "Services", "Tcl", "TclSeepageSteadyWriter.cs");
        Assert.Contains("SeepageBcs", py);
        Assert.Contains("HeadType", py);
        Assert.Contains("twoNodeLink", py);
    }
}
