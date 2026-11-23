using System.IO;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 基坑可用性端到端：建半基坑剖面，逐项点开材料/属性/尺寸控制/网格/边界/荷载，并验证进树与 Undo。
/// </summary>
public class UsabilityPitE2ETests
{
    static ProjectData BuildPitGeometry()
    {
        var p = new ProjectData();
        var edit = new LineEditService();
        edit.AddCurves(p, Geom.Rect(new(0, -16), new(20, 0)));
        edit.AddCurve(p, new Curve(new(0, -2), new(5, -2)));
        edit.AddCurve(p, new Curve(new(0, -4), new(5, -4)));
        edit.AddCurve(p, new Curve(new(0, -6), new(20, -6)));
        edit.AddCurve(p, new Curve(new(5, 0), new(5, -10)));
        edit.BreakAtIntersections(p, p.Edges.Select(e => e.Id).ToList());
        new FaceService(edit).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        return p;
    }

    static (MainViewModel Vm, string Dir) ReadyVm()
    {
        var dir = Path.Combine(Path.GetTempPath(), "Geo2DTests", "pit_usability_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var geom = BuildPitGeometry();
        var db = new ProjectDbService();
        var seeded = db.CreateNew(dir);
        seeded.Points = geom.Points;
        seeded.Edges = geom.Edges;
        seeded.Regions = geom.Regions;
        seeded.Materials = geom.Materials;
        db.Save(seeded);
        var loaded = db.Load(seeded.DbPath);
        TestMesh.SeedMinimal(loaded);
                var vm = new MainViewModel { Headless = true, Project = loaded };
        foreach (var m in loaded.Materials) vm.Materials.Add(m);
        foreach (var c in loaded.Cases) vm.Cases.Add(c);
        foreach (var r in loaded.Regions) vm.Regions.Add(r);
        Assert.True(vm.IsProjectReady);
        Assert.True(loaded.Regions.Count >= 4, "regions=" + loaded.Regions.Count);
        return (vm, dir);
    }

    static void RunSta(Action body)
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        if (err != null) throw err;
    }

    [Fact]
    public void Pit_Geometry_Materials_SizeCtrl_Mesh_Boundary_Load_AllUsable()
    {
        RunSta(() =>
        {
            var (vm, dir) = ReadyVm();
            try
            {
                var p = vm.Project!;
                Assert.True(p.Edges.Count >= 8);
                Assert.True(p.Regions.Count >= 4);

                // 1) 材料窗：新建弹性土体 Apply 进列表
                vm.AskMaterial = ed =>
                {
                    ed.Name = "填土-可用性";
                    ed.Modulus = "20000";
                    ed.Poisson = "0.3";
                    ed.UnitWeight = "1800";
                    ed.K0 = "0.5";
                    ed.AcceptCommand.Execute(null);
                    return true;
                };
                vm.AddElasticMaterialCommand.Execute(null);
                Assert.Contains(vm.Materials, m => m.Name == "填土-可用性");

                // 2) 属性窗命令可执行
                Assert.NotNull(vm.OpenPropertyWindowCommand);
                vm.ShowWindow = _ => { };
                vm.OpenPropertyWindowCommand.Execute(null);

                // 3) 尺寸控制：地连墙竖线加密
                var wall = p.Edges.Where(e =>
                {
                    var a = p.Points.First(q => q.Id == e.StartId);
                    var b = p.Points.First(q => q.Id == e.EndId);
                    return Math.Abs(a.X - 5) < 1e-6 && Math.Abs(b.X - 5) < 1e-6;
                }).Select(e => e.Id).ToList();
                Assert.True(wall.Count >= 1, "wall edges");
                vm.Drawing.Selection.Clear();
                foreach (var id in wall) vm.Drawing.Selection.Add(id);
                vm.AskSizeControl = ed =>
                {
                    ed.SetTargets(vm.Drawing.Selection.ToList());
                    ed.Method = SizeControlLineMethod.Count;
                    ed.CountText = "10";
                    ed.Name = "墙加密";
                    ed.AcceptCommand.Execute(null);
                    return true;
                };
                vm.OpenSizeControlCommand.Execute(null);
                Assert.Contains(p.Edges, e => wall.Contains(e.Id) && e.SeedCount == 10);

                // 4) 1D/2D 网格窗入口 + 面网格参数
                string? meshShown = null;
                vm.ShowWindow = n => meshShown = n;
                vm.OpenMeshDialogCommand.Execute("1d");
                Assert.Equal("mesh", meshShown);
                vm.OpenMeshDialogCommand.Execute("2d");
                Assert.Equal("mesh", meshShown);
                var rid = p.Regions[0].Id;
                vm.Drawing.SelectedRegions.Clear();
                vm.Drawing.SelectedRegions.Add(rid);
                vm.Drawing.MeshLcText = "0.8";
                vm.Drawing.MeshElement = "quad";
                vm.Drawing.MeshGroupText = "soil";
                vm.Drawing.ApplyFaceMesh();
                Assert.Equal(0.8, p.Regions.First(r => r.Id == rid).MeshLc);

                // 5) 边界：基本 fixed + 高级 fix_ux/fix_uy，适用进树，Undo
                String? shown = null;
                vm.ShowWindow = n => shown = n;
                var beforeBc = vm.Constraints.Count;
                TestMesh.SeedMinimal(p);
                vm.NotifyFeTargetCommandsCanExecute();
                vm.OpenBcDialogCommand.Execute("fixed");
                Assert.Equal("boundary", shown);
                // 开窗只建游离草稿；适用后才进集合
                Assert.Equal(beforeBc, vm.Constraints.Count);
                Assert.Equal("fixed", vm.SelectedConstraint!.Type);
                vm.SelectedConstraint.Group = "pit_bc";
                vm.SelectedConstraint.Target = $"E{p.Edges[0].Id}";
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                vm.ApplyEditsCommand.Execute(null);
                Assert.True(vm.Constraints.Count > beforeBc);
                var root = vm.TreeRoots.FirstOrDefault(r => r.Category == "constraint");
                Assert.NotNull(root);

                vm.OpenBcDialogCommand.Execute("fix_ux");
                Assert.Equal("fix_ux", vm.SelectedConstraint!.Type);
                vm.OpenBcDialogCommand.Execute("fix_uy");
                Assert.Equal("fix_uy", vm.SelectedConstraint!.Type);
                Assert.True(vm.CanUndo);
                vm.UndoCommand.Execute(null);
                Assert.True(vm.CanRedo);
                vm.RedoCommand.Execute(null);

                // 6) 荷载：各直达类型
                foreach (var t in new[] { "point_force", "point_moment", "edge_pressure", "body", "gravity" })
                {
                    shown = null;
                    vm.OpenLoadDialogCommand.Execute(t);
                    Assert.Equal("load", shown);
                    Assert.NotNull(vm.SelectedLoad);
                    if (vm.SelectedLoad != null)
                    {
                        vm.SelectedLoad.Group = "pit_ld";
                        vm.ApplyEditsCommand.Execute(null);
                    }
                }
                // prestress 无构件：不崩、不误开
                shown = null;
                vm.OpenLoadDialogCommand.Execute("prestress");
                Assert.Null(shown);

                // 7) 横切：门禁、结构窗入口 no-op（语言切换见 LocTests，避免污染并行用例）
                Assert.True(vm.IsProjectReady);
                Assert.False(vm.ShowNeedProjectBanner);
                vm.OpenStructWindowCommand.Execute(null); // 产品已隐藏入口，调用应为 no-op

                // 几何删除 + Undo
                var nonWall = p.Edges.FirstOrDefault(e => !wall.Contains(e.Id));
                if (nonWall != null)
                {
                    var ec = p.Edges.Count;
                    vm.Drawing.Selection.Clear();
                    vm.Drawing.Selection.Add(nonWall.Id);
                    vm.Drawing.DeleteSelected();
                    Assert.True(p.Edges.Count <= ec);
                    if (vm.CanUndo) vm.UndoCommand.Execute(null);
                }

                new ProjectDbService().Save(p);
                Assert.True(File.Exists(Path.Combine(dir, "project.db")));
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { /* ignore */ }
            }
        });
    }

    [Fact]
    public void Pit_SizeControl_Cancel_And_Pick_Wired()
    {
        RunSta(() =>
        {
            var (vm, dir) = ReadyVm();
            try
            {
                var e = vm.Project!.Edges[0];
                vm.Drawing.Selection.Add(e.Id);
                var before = e.SeedCount;
                vm.AskSizeControl = ed =>
                {
                    ed.SetTargets(new[] { e.Id });
                    ed.Method = SizeControlLineMethod.Count;
                    ed.CountText = "99";
                    ed.CancelCommand.Execute(null);
                    return false;
                };
                vm.OpenSizeControlCommand.Execute(null);
                Assert.Equal(before, e.SeedCount);

                var pickFired = false;
                vm.AskSizeControl = ed =>
                {
                    ed.PickCommand.Execute(null);
                    pickFired = true;
                    return false;
                };
                vm.OpenSizeControlCommand.Execute(null);
                Assert.True(pickFired);
                Assert.Equal(DrawTool.Select, vm.Drawing.Tool);
                Assert.Equal(SelectionFilterKind.Line, vm.Drawing.SelectionFilter);
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { /* ignore */ }
            }
        });
    }
}