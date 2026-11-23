using System.IO;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>⑪ 工程级 Undo/Redo（Memento / UndoService）冒烟与覆盖。</summary>
public class UndoRedoTests
{
    private static ProjectData SeedGeom()
    {
        var p = new ProjectData();
        var geo = new GeometryService();
        geo.AddLoopRegion(p, "soil", 1, geo.BuildLoop(p, new[] { (0.0, 0.0), (10.0, 0.0), (10.0, 5.0), (0.0, 5.0) }));
        p.Materials.Add(new MaterialModel { Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800 });
        p.Regions[0].MaterialId = 1;
        p.MeshSettings.Add(new MeshSettingsModel { Id = 1, Lc = 1.0, ElementType = "quad" });
        p.Cases.Add(new LoadCaseModel { Id = 1, Name = "Case1", Stage = 1 });
        return p;
    }

    [Fact]
    public void UndoService_Geometry_UndoRedo()
    {
        var p = SeedGeom();
        var hist = new UndoService();
        var n0 = p.Edges.Count;
        hist.Checkpoint(p);
        new LineEditService().AddCurve(p, new Curve(new(0, 2), new(10, 2)));
        Assert.Equal(n0 + 1, p.Edges.Count);
        Assert.True(hist.CanUndo);
        Assert.True(hist.Undo(p));
        Assert.Equal(n0, p.Edges.Count);
        Assert.True(hist.CanRedo);
        Assert.True(hist.Redo(p));
        Assert.Equal(n0 + 1, p.Edges.Count);
    }

    [Fact]
    public void UndoService_Material_ViaCommitTransition()
    {
        var p = SeedGeom();
        var hist = new UndoService();
        var before = UndoService.Capture(p);
        p.Materials[0].E = 50e6;
        hist.CommitTransition(before, p);
        Assert.True(hist.CanUndo);
        Assert.True(hist.Undo(p));
        Assert.Equal(30e6, p.Materials[0].E);
        Assert.True(hist.Redo(p));
        Assert.Equal(50e6, p.Materials[0].E);
    }

    [Fact]
    public void UndoService_Constraint_And_Load()
    {
        var p = SeedGeom();
        var hist = new UndoService();

        var b0 = UndoService.Capture(p);
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "fix", Target = "E1", Type = "fixed" });
        hist.CommitTransition(b0, p);
        Assert.Single(p.Constraints);

        var b1 = UndoService.Capture(p);
        p.Loads.Add(new LoadModel { Id = 1, Name = "gravity", Type = "gravity", Gx = 0, Gy = -9.81, Target = "*", CaseId = 1 });
        hist.CommitTransition(b1, p);
        Assert.Single(p.Loads);

        Assert.True(hist.Undo(p));
        Assert.Empty(p.Loads);
        Assert.Single(p.Constraints);
        Assert.True(hist.Undo(p));
        Assert.Empty(p.Constraints);
        Assert.True(hist.Redo(p));
        Assert.Single(p.Constraints);
    }

    [Fact]
    public void UndoService_MeshSettings()
    {
        var p = SeedGeom();
        var hist = new UndoService();
        var before = UndoService.Capture(p);
        p.MeshSettings[0].Lc = 0.25;
        p.Regions[0].MeshLc = 0.5;
        p.Regions[0].MeshGroup = "g1";
        hist.CommitTransition(before, p);
        Assert.True(hist.Undo(p));
        Assert.Equal(1.0, p.MeshSettings[0].Lc);
        Assert.Null(p.Regions[0].MeshLc);
        Assert.Null(p.Regions[0].MeshGroup);
        Assert.True(hist.Redo(p));
        Assert.Equal(0.25, p.MeshSettings[0].Lc);
        Assert.Equal(0.5, p.Regions[0].MeshLc);
    }

    [Fact]
    public void UndoService_StackDepth_Trimmed()
    {
        var p = SeedGeom();
        var hist = new UndoService();
        for (int i = 0; i < UndoService.MaxHistory + 20; i++)
        {
            var before = UndoService.Capture(p);
            p.Materials[0].E = 30e6 + i;
            hist.CommitTransition(before, p);
        }
        Assert.Equal(UndoService.MaxHistory, hist.UndoCount);
        Assert.Equal(0, hist.RedoCount);
    }

    [Fact]
    public void UndoService_Clear_OnNewHistory()
    {
        var p = SeedGeom();
        var hist = new UndoService();
        var before = UndoService.Capture(p);
        p.Materials[0].Name = "changed";
        hist.CommitTransition(before, p);
        Assert.True(hist.CanUndo);
        hist.Clear();
        Assert.False(hist.CanUndo);
        Assert.False(hist.CanRedo);
    }

    [Fact]
    public void LineEditService_DelegatesTo_UndoService()
    {
        var p = SeedGeom();
        var lines = new LineEditService();
        Assert.Same(lines.History, lines.History);
        lines.Checkpoint(p);
        lines.AddCurve(p, new Curve(new(1, 1), new(2, 2)));
        Assert.True(lines.CanUndo);
        Assert.True(lines.History.CanUndo);
        Assert.True(lines.Undo(p));
        Assert.True(lines.CanRedo);
    }

    [Fact]
    public void DrawingController_UndoRedo_Commands_Smoke()
    {
        var p = SeedGeom();
        var lines = new LineEditService();
        var d = new DrawingController(lines, () => p, _ => { });
        Assert.False(d.CanUndo);
        Assert.False(d.CanRedo);
        lines.Checkpoint(p);
        lines.AddCurve(p, new Curve(new(0, 1), new(1, 1)));
        d.NotifyUndoCanExecute();
        Assert.True(d.CanUndo);
        d.UndoCommand.Execute(null);
        Assert.True(d.CanRedo);
        d.RedoCommand.Execute(null);
        Assert.True(d.CanUndo);
    }

    [Fact]
    public void MainViewModel_ApplyEdits_RecordsHistory_And_OpenClears()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_undo_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            Assert.NotNull(vm.Project);
            Assert.False(vm.Drawing.CanUndo);

            // 改材料并 ApplyEdits → 应可撤销
            Assert.NotEmpty(vm.Materials);
            vm.Materials[0].E = 99e6;
            vm.ApplyEditsCommand.Execute(null);
            Assert.True(vm.Drawing.CanUndo);
            var eAfter = vm.Materials[0].E;
            Assert.Equal(99e6, eAfter);

            vm.Drawing.UndoCommand.Execute(null);
            Assert.Equal(30e6, vm.Materials[0].E);
            Assert.True(vm.Drawing.CanRedo);

            // 打开/重建工程清空历史
            var dir2 = Path.Combine(Path.GetTempPath(), "geo2d_undo2_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir2);
            try
            {
                vm.CreateRectGravityProject(dir2);
                Assert.False(vm.Drawing.CanUndo);
                Assert.False(vm.Drawing.CanRedo);
            }
            finally
            {
                try { Directory.Delete(dir2, true); } catch { /* ignore */ }
            }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void MainWindow_KeyBindings_UndoRedo_Wired()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "MainWindow.xaml")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var xaml = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "Views", "MainWindow.xaml"));
        Assert.Contains(@"Key=""Z"" Modifiers=""Control"" Command=""{Binding Drawing.UndoCommand}""", xaml);
        Assert.Contains(@"Key=""Y"" Modifiers=""Control"" Command=""{Binding Drawing.RedoCommand}""", xaml);
        Assert.Contains(@"Key=""Z"" Modifiers=""Control+Shift"" Command=""{Binding Drawing.RedoCommand}""", xaml);
        Assert.Contains(@"Command=""{Binding UndoCommand}""", xaml);
        Assert.Contains(@"Command=""{Binding RedoCommand}""", xaml);
    }

    [Fact]
    public void MainViewModel_Toolbar_UndoRedo_Forwards_To_Drawing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_undo_tb_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            Assert.False(vm.CanUndo);
            Assert.False(vm.UndoCommand.CanExecute(null));
            vm.Materials[0].E = 77e6;
            vm.ApplyEditsCommand.Execute(null);
            Assert.True(vm.CanUndo);
            Assert.True(vm.UndoCommand.CanExecute(null));
            vm.UndoCommand.Execute(null);
            Assert.Equal(30e6, vm.Materials[0].E);
            Assert.True(vm.CanRedo);
            Assert.True(vm.RedoCommand.CanExecute(null));
            vm.RedoCommand.Execute(null);
            Assert.Equal(77e6, vm.Materials[0].E);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Capture_Excludes_MeshMap()
    {
        var p = SeedGeom();
        p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = 99, NodeCount = 3, NodeIdsJson = "[1,2,3]" });
        var json = UndoService.Capture(p);
        Assert.DoesNotContain("MeshMap", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"GeoId\":99", json.Replace(" ", ""));
        Assert.Contains("Points", json); // 几何仍在快照中
    }

    [Fact]
    public void Undo_DoesNot_Restore_Or_Clear_MeshMap()
    {
        var p = SeedGeom();
        p.MeshMap.Add(new GeoMeshMap { Dim = 0, GeoId = 1, NodeCount = 1, NodeIdsJson = "[1]" });
        var hist = new UndoService();
        hist.Checkpoint(p);

        // 模拟重剖：映射更新 + 几何编辑
        p.MeshMap.Clear();
        p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = 10, NodeCount = 2, NodeIdsJson = "[5,6]" });
        new LineEditService().AddCurve(p, new Curve(new(0, 2), new(10, 2)));
        Assert.Single(p.MeshMap);
        Assert.Equal(10, p.MeshMap[0].GeoId);

        Assert.True(hist.Undo(p));
        // 几何回滚，但 MeshMap 保持 DB/当前网格（撤销前的映射），不被 Undo 清空或恢复
        Assert.Single(p.MeshMap);
        Assert.Equal(10, p.MeshMap[0].GeoId);
        Assert.Equal(2, p.MeshMap[0].NodeCount);

        Assert.True(hist.Redo(p));
        Assert.Single(p.MeshMap);
        Assert.Equal(10, p.MeshMap[0].GeoId);
    }

    [Fact]
    public void Undo_Geometry_Leaves_MeshTables_Intact()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_undomesh_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            // 内存几何（不必整库 Save，避免材料等 FK）；网格直接写三表 + geo_mesh_map
            var geo = new GeometryService();
            geo.AddLoopRegion(p, "soil", null, geo.BuildLoop(p, new[] { (0.0, 0.0), (4.0, 0.0), (4.0, 2.0), (0.0, 2.0) }));

            db.SaveMeshTables(p.DbPath, new MeshTablesData
            {
                Nodes =
                {
                    new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                    new MeshNodeRow { Id = 2, X = 1, Y = 0 },
                    new MeshNodeRow { Id = 3, X = 0, Y = 1 },
                },
                Elements =
                {
                    new MeshElementRow { Id = 1, ElemType = "tri", N1 = 1, N2 = 2, N3 = 3 }
                },
                EdgeSegs =
                {
                    new MeshEdgeSegRow { Id = 1, N1 = 1, N2 = 2, GeoEdgeId = 1, Seq = 0 }
                }
            });
            p.MeshMap.Add(new GeoMeshMap { Dim = 2, GeoId = 7, NodeCount = 3, NodeIdsJson = "[1,2,3]" });
            db.SaveMeshMap(p);

            var hist = new UndoService();
            var nEdges = p.Edges.Count;
            hist.Checkpoint(p);
            new LineEditService().AddCurve(p, new Curve(new(0, 1), new(4, 1)));
            Assert.Equal(nEdges + 1, p.Edges.Count);

            Assert.True(hist.Undo(p));
            Assert.Equal(nEdges, p.Edges.Count);

            // 三表不以 Undo 回滚；内存 MeshMap 也不被 Undo 清空
            var tables = db.LoadMeshTables(p.DbPath);
            Assert.Equal(3, tables.Nodes.Count);
            Assert.Single(tables.Elements);
            Assert.Single(tables.EdgeSegs);
            Assert.Equal(1, tables.EdgeSegs[0].GeoEdgeId);
            Assert.Single(p.MeshMap);
            Assert.Equal(2, p.MeshMap[0].Dim);

            // 再读库：网格三表与 geo_mesh_map 仍在（Undo 不写这些表）
            Assert.Equal(3, db.LoadMeshTables(p.DbPath).Nodes.Count);
            var re = db.Load(p.DbPath);
            Assert.Contains(re.MeshMap, m => m.Dim == 2 && m.GeoId == 7 && m.NodeCount == 3);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void CommitTransition_Ignores_MeshMap_Only_Change()
    {
        var p = SeedGeom();
        var hist = new UndoService();
        var before = UndoService.Capture(p);
        p.MeshMap.Add(new GeoMeshMap { Dim = 0, GeoId = 1, NodeCount = 1, NodeIdsJson = "[1]" });
        hist.CommitTransition(before, p);
        Assert.False(hist.CanUndo); // 仅 MeshMap 变化不应入撤销栈
    }


}
