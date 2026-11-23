using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Post;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>2026-11-12 剩余项：边界模式、两向都空、渗流目标、预应力间距、阶段组内移动、自由边界水头、结果树阶段。</summary>
public class RemainingFix20261112Tests
{
    static void Sta(Action body)
    {
        Exception? err = null;
        var th = new Thread(() => { try { body(); } catch (Exception ex) { err = ex; } });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpenStrata2D.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException(AppContext.BaseDirectory);
    }

    [Fact]
    public void ClosedBoundTool_Clears_Only_Its_Own_Mode()
    {
        Assert.True(MainViewModel.ClosedBoundToolOwnsMode("boundary", "constraint"));
        Assert.True(MainViewModel.ClosedBoundToolOwnsMode("bound-disp", "disp"));
        Assert.True(MainViewModel.ClosedBoundToolOwnsMode("bound-seepage-face", "seepage_face"));
        Assert.False(MainViewModel.ClosedBoundToolOwnsMode("boundary", "disp"));
        Assert.False(MainViewModel.ClosedBoundToolOwnsMode("bound-disp", "seepage_face"));
        Assert.False(MainViewModel.ClosedBoundToolOwnsMode("stage", "constraint"));
    }

    [Fact]
    public void Both_Dofs_Off_Is_Free_And_Not_Written_As_Fix() => Sta(() =>
    {
        var p = new ProjectData();
        var vm = new MainViewModel { Headless = true, Project = p };
        vm.AddBoundaryCommand.Execute("fixed");
        vm.BoundDofTx = false;
        vm.BoundDofTy = false;
        Assert.Equal("free", vm.SelectedConstraint!.Type);
        Assert.True(TclConstraints.IsSupportedType("free"));
        var bare = new ProjectData();
        bare.Constraints.Add(new ConstraintModel { Id = 9, Name = "none", Target = "N1", Type = "free" });
        var fix = new Dictionary<int, (int FixUx, int FixUy)>();
        TclConstraints.Apply(fix, new List<(int, double, double)>(), new Dictionary<(int, int), double>(),
            bare, new MeshTablesData(), new Dictionary<int, (double X, double Y)> { [1] = (0, 0) }, 1);
        Assert.Empty(fix);
    });

    [Fact]
    public void Seepage_Target_Kind_Writes_Back() => Sta(() =>
    {
        var p = new ProjectData();
        var vm = new MainViewModel { Headless = true, Project = p };
        vm.Drawing.AddCoordinateCurves(Geo2D.App.Geometry.Geom.Rect(new(0, 0), new(10, 5)), GeomGroups.Default);
        vm.BoundDialogMode = "nodal_head";
        vm.AddSeepageBcCommand.Execute("nodal_head");
        Assert.NotNull(vm.SelectedSeepageBc);
        vm.BoundTargetKind = "vertex";
        Assert.StartsWith("P", vm.SelectedSeepageBc!.Target);
        Assert.Null(vm.SelectedConstraint);
    });

    [Fact]
    public void Vertex_And_Region_Multi_Select_Writes_Every_Id() => Sta(() =>
    {
        var p = new ProjectData();
        var vm = new MainViewModel { Headless = true, Project = p };
        vm.Drawing.AddCoordinateCurves(Geo2D.App.Geometry.Geom.Rect(new(0, 0), new(10, 5)), GeomGroups.Default);
        if (p.Cases.Count == 0) p.Cases.Add(new LoadCaseModel { Id = 1, Name = "C1", Stage = 1 });
        foreach (var c in p.Cases) vm.Cases.Add(c);
        vm.AddLoadCommand.Execute("point_force");
        vm.LoadPickTargetCommand.Execute(null);
        vm.Drawing.SelectedPoints.Add(p.Points[0].Id);
        vm.Drawing.SelectedPoints.Add(p.Points[1].Id);
        vm.Drawing.GeomPicked?.Invoke();
        Assert.Equal($"P{p.Points[0].Id},P{p.Points[1].Id}", vm.SelectedLoad!.Target);

        vm.AddLoadCommand.Execute("body");
        vm.LoadTargetKind = "region";
        vm.LoadPickTargetCommand.Execute(null);
        vm.Drawing.SelectedRegions.Add(3);
        vm.Drawing.SelectedRegions.Add(1);
        vm.Drawing.GeomPicked?.Invoke();
        Assert.Equal("R1,R3", vm.SelectedLoad!.Target);
    });

    [Fact]
    public void Prestress_Per_Metre_Times_Spacing_Before_Template()
    {
        var p = new ProjectData();
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "strut", Type = "strut", Element = "truss", E = 206e9, A = 0.03, Spacing = 6
        });
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 2, Name = "beam", Type = "beam", Element = "beam", E = 30e9, A = 0.1, I = 1e-3, Spacing = 6
        });
        p.StructMembers.Add(new StructMember { Id = 1, TemplateId = 1 });
        p.StructMembers.Add(new StructMember { Id = 2, TemplateId = 2 });
        p.Loads.Add(new LoadModel { Id = 1, Type = "prestress", Target = "S1", Magnitude = 100000 });
        p.Loads.Add(new LoadModel { Id = 2, Type = "prestress", Target = "S2", Magnitude = 100000 });
        Assert.Equal(2, BoundaryLoadService.SyncPrestressToTemplates(p));
        Assert.Equal(600000, p.StructTemplates[0].Prestress);
        Assert.Equal(600000, p.StructTemplates[1].Prestress);
        Assert.Equal(-100000, StructService.Equivalent(p.StructTemplates[0]).Prestress, 6);
        Assert.Equal(100000, StructService.Equivalent(p.StructTemplates[1]).Prestress, 6);
        var pile = StructService.Equivalent(new StructTemplate { Type = "pile", E = 30e9, D = 0.8, Spacing = 6, Prestress = 600000 });
        Assert.Equal(0, pile.Prestress);
    }

    [Fact]
    public void Stage_Move_Stays_Inside_The_Visible_Set() => Sta(() =>
    {
        var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
        var a0 = new StageModel { Id = 1, Name = "A0", Seq = 0, StageSetId = 1 };
        var b0 = new StageModel { Id = 2, Name = "B0", Seq = 0, StageSetId = 2 };
        var a1 = new StageModel { Id = 3, Name = "A1", Seq = 1, StageSetId = 1 };
        vm.Stages.Add(a0);
        vm.Stages.Add(b0);
        vm.Stages.Add(a1);
        vm.SelectedStageSetId = 1;
        vm.StageTool.Refresh();
        vm.StageTool.SelectedStage = a0;
        vm.StageTool.MoveDownCommand.Execute(null);
        Assert.Equal(new long[] { 3, 1 }, vm.StageTool.VisibleStages.Select(s => s.Id).ToArray());
        Assert.Equal(0, b0.Seq);
        Assert.DoesNotContain(vm.Stages.Where(s => s.StageSetId == 2), s => s.Seq != 0);
    });

    [Fact]
    public void Stage_Window_Close_Commits_Before_Leaving()
    {
        var src = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Geo2D.App", "Views", "MainWindow.xaml.cs"));
        var commit = src.IndexOf("stageVm.CommitStageEdits()", StringComparison.Ordinal);
        var leave = src.IndexOf("stageVm.LeaveStageEditContext()", StringComparison.Ordinal);
        Assert.True(commit >= 0 && leave > commit);
    }

    [Fact]
    public void Steady_Free_Boundary_Uses_Piezometric_Line()
    {
        var input = new TclSeepageSteadyWriter.Input();
        input.Points[1] = (0, -1);
        input.Points[2] = (10, -1);
        input.Points[3] = (10, -5);
        input.Points[4] = (0, -5);
        input.Cells.Add((1, new[] { 1, 2, 3, 4 }, 1L));
        var lined = new ProjectData();
        lined.Regions.Add(new RegionModel { Id = 1, WaterTableY = 99, WaterLineJson = "[[0,10],[10,0]]" });
        var heads = TclSeepageSteadyWriter.BuildFreeBoundaryHeads(input, lined);
        Assert.Equal(10, heads[1]);
        Assert.Equal(0, heads[2]);
        Assert.Equal(0, heads[3]);
        Assert.Equal(10, heads[4]);

        var lineOnly = new ProjectData();
        lineOnly.Regions.Add(new RegionModel { Id = 1, WaterTableY = null, WaterLineJson = "[[0,10],[10,0]]" });
        var heads2 = TclSeepageSteadyWriter.BuildFreeBoundaryHeads(input, lineOnly);
        Assert.Equal(10, heads2[1]);
        Assert.Equal(0, heads2[2]);
    }

    [Fact]
    public void Result_Tree_Stage_Node_Selects_Post_Stage() => Sta(() =>
    {
        var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
        var stage = new StageInfo(1, 1, "开挖", "exc");
        vm.Post.StageList.Add(new StageInfo(0, 0, "初始", "ini"));
        vm.Post.StageList.Add(stage);
        vm.SelectedNode = new TreeNodeViewModel { Payload = stage, Category = "result", Title = "开挖" };
        Assert.Equal(stage, vm.Post.SelectedStage);
        Assert.Equal("exc", vm.Post.SelectedStage!.Target);
    });

    [Fact]
    public void Node_Target_Parses_And_Validates()
    {
        var (kind, id) = ProjectDbService.ParseTarget("N12");
        Assert.Equal("node", kind);
        Assert.Equal(12, id);
        Assert.Equal("node", BoundaryLoadService.InferTargetKind("N12"));
        var p = new ProjectData();
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "n", Target = "N1,N2", Type = "fixed" });
        Assert.DoesNotContain(new BoundaryLoadService().Validate(p), e => e.Contains("N1"));
    }
}
