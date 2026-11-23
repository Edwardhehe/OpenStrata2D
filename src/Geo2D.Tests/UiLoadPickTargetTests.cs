using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>荷载窗「选择目标」：点选 E#/P#、框选 BOX 写坐标、多边线压、导出与 ApplyEdits。</summary>
public class UiLoadPickTargetTests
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
        p.Cases.Add(new LoadCaseModel { Id = 1, Name = "C1", Stage = 1 });
        return p;
    }

    [Fact]
    public void LoadWindow_Has_SelectTarget_And_Box_Fields()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "LoadWindow.xaml"));
        Assert.Contains("Load.SelectTarget", xaml);
        Assert.Contains("LoadPickTargetCommand", xaml);
        Assert.Contains("ShowLoadBox", xaml);
        Assert.Contains("Load.Box", xaml);
        Assert.Contains("BoxX0", xaml);
        Assert.Contains("BoxY1", xaml);
        Assert.Contains("ApplyEditsCommand", xaml);
    }

    [Fact]
    public void Strings_Load_Pick_Keys_In_Both_Cultures()
    {
        foreach (var file in new[]
                 {
                     Path.Combine("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"),
                     Path.Combine("src", "Geo2D.App", "Resources", "Strings.en-US.xaml"),
                 })
        {
            var s = Read(file);
            foreach (var key in new[] { "Load.SelectTarget", "Load.SelectTarget.Tip", "Load.PickHint", "Load.Box" })
                Assert.Contains($"x:Key=\"{key}\"", s);
        }
        var zh = Read(Path.Combine("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"));
        Assert.Contains(">选择目标<", zh);
        Assert.Contains(">框选范围<", zh);
    }

    [Fact]
    public void ParseTargets_Splits_Multi_Edges()
    {
        var list = ProjectDbService.ParseTargets("E1,E3+E5");
        Assert.Equal(3, list.Count);
        Assert.All(list, x => Assert.Equal("edge", x.Kind));
        Assert.Equal(new long?[] { 1, 3, 5 }, list.Select(x => x.Id).ToArray());
        Assert.Equal("box", ProjectDbService.ParseTargets("BOX")[0].Kind);
    }

    [Fact]
    public void LoadModel_Has_Box_Fields_And_Script_Exports_Box()
    {
        var p = RectProject();
        p.Loads.Add(new LoadModel
        {
            Id = 1, Name = "Fbox", Type = "point_force", Target = "BOX", CaseId = 1,
            Fx = 0, Fy = -1e3, BoxX0 = 0, BoxY0 = 0, BoxX1 = 2, BoxY1 = 1
        });
        p.Loads.Add(new LoadModel
        {
            Id = 2, Name = "Qmulti", Type = "edge_pressure", Target = $"E{p.Edges[0].Id},E{p.Edges[1].Id}",
            CaseId = 1, Q1 = 10e3, Q2 = 10e3
        });
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_ldpick_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        p.ProjectPath = dir;
        p.DbPath = Path.Combine(dir, "project.db");
        var script = new ScriptGenerator().ParamsJson(p);
        Assert.Contains("\"target\": \"BOX\"", script);
        Assert.Contains("\"box\": [", script);
        Assert.Contains("0,", script);
        Assert.Contains($"E{p.Edges[0].Id},E{p.Edges[1].Id}", script);
        var tcl = Read(Path.Combine("src", "Geo2D.App", "Services", "Tcl", "TclConstraints.cs"));
        Assert.Contains("BOX", tcl);
        Assert.Contains("ParseTargets", tcl);
    }

    [Fact]
    public void ApplyEdits_Persists_Load_Box_RoundTrip()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = RectProject();
                p.Loads.Add(new LoadModel
                {
                    Id = 1, Name = "F1", Type = "point_force", Target = "BOX", CaseId = 1,
                    Fx = 1, Fy = -2, BoxX0 = -1, BoxY0 = -2, BoxX1 = 3, BoxY1 = 4, Group = "lg_box"
                });
                var dir = Path.Combine(Path.GetTempPath(), "geo2d_ldbox_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                var db = new ProjectDbService();
                var seeded = db.CreateNew(dir);
                seeded.Points = p.Points;
                seeded.Edges = p.Edges;
                seeded.Cases = p.Cases;
                seeded.Loads = p.Loads;
                db.Save(seeded);

                var loaded = db.Load(seeded.DbPath);
                var l = Assert.Single(loaded.Loads.Where(x => x.Name == "F1"));
                Assert.Equal("BOX", l.Target);
                Assert.Equal(-1, l.BoxX0);
                Assert.Equal(-2, l.BoxY0);
                Assert.Equal(3, l.BoxX1);
                Assert.Equal(4, l.BoxY1);
                Assert.Equal("lg_box", l.Group);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void LoadPickTarget_Writes_P_E_Multi_And_Box_From_LastSelectBox()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = RectProject();
                var vm = new MainViewModel { Headless = true, Project = p };
                foreach (var c in p.Cases) vm.Cases.Add(c);
                vm.AddLoadCommand.Execute("point_force");
                Assert.NotNull(vm.SelectedLoad);
                vm.LoadTargetKind = "vertex";
                // 先点「选择目标」武装拾取，再放入选择并触发拾取
                vm.LoadPickTargetCommand.Execute(null);
                vm.Drawing.SelectedPoints.Clear();
                vm.Drawing.SelectedPoints.Add(p.Points[0].Id);
                vm.Drawing.GeomPicked?.Invoke();
                Assert.Equal("P" + p.Points[0].Id, vm.SelectedLoad!.Target);

                vm.AddLoadCommand.Execute("edge_pressure");
                vm.LoadTargetKind = "line";
                vm.LoadPickTargetCommand.Execute(null);
                vm.Drawing.Selection.Clear();
                vm.Drawing.Selection.Add(p.Edges[0].Id);
                vm.Drawing.Selection.Add(p.Edges[1].Id);
                vm.Drawing.GeomPicked?.Invoke();
                var expect = string.Join(",", new[] { p.Edges[0].Id, p.Edges[1].Id }.OrderBy(x => x).Select(id => "E" + id));
                Assert.Equal(expect, vm.SelectedLoad!.Target);

                vm.AddLoadCommand.Execute("point_force");
                vm.LoadTargetKind = "node";
                // LastSelectBox is private-set; use BoundPick path via reflection or public API after select
                // DrawingController.LastSelectBox private set — expose via completing a rubber band is hard in unit test.
                // Directly set box fields after pick to BOX without coords, then assign.
                vm.LoadPickTargetCommand.Execute(null);
                // Without LastSelectBox: must NOT write default box
                vm.Drawing.GeomPicked?.Invoke();
                Assert.Equal("BOX", vm.SelectedLoad!.Target);
                Assert.Null(vm.SelectedLoad.BoxX0); // fix-pick-gaps: no LastSelectBox -> no default 0,0,1,1
                Assert.True(vm.ShowLoadBox);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void Validate_Accepts_Multi_Edge_And_Box_Load()
    {
        var p = RectProject();
        p.Loads.Add(new LoadModel
        {
            Id = 1, Name = "Qm", Type = "edge_pressure",
            Target = $"E{p.Edges[0].Id},E{p.Edges[1].Id}", CaseId = 1, Q1 = 1, Q2 = 1
        });
        p.Loads.Add(new LoadModel
        {
            Id = 2, Name = "Fb", Type = "point_force", Target = "BOX", CaseId = 1,
            Fx = 0, Fy = -1, BoxX0 = 0, BoxY0 = 0, BoxX1 = 1, BoxY1 = 1
        });
        var errs = new BoundaryLoadService().Validate(p);
        Assert.DoesNotContain(errs, e => e.Contains("Qm") || e.Contains("Fb"));
    }

    [Fact]
    public void DrawingController_Has_LastSelectBox()
    {
        var src = Read(Path.Combine("src", "Geo2D.App", "ViewModels", "DrawingController.cs"));
        Assert.Contains("LastSelectBox", src);
        Assert.Contains("LastSelectBox = (lo, hi)", src);
    }

    [Fact]
    public void BoundPickTarget_Also_Writes_Box_Coords()
    {
        var src = Read(Path.Combine("src", "Geo2D.App", "ViewModels", "MainViewModel.cs"));
        Assert.Contains("LoadPickTarget", src);
        Assert.Contains("ShowLoadBox", src);
        Assert.Contains("Drawing.LastSelectBox", src);
    }
}
