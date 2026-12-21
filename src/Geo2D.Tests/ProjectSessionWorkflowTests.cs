using System.IO;
using System.Text.Json;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>从主窗口命令到项目库、剖分和结果会话的边界检查。</summary>
public sealed class ProjectSessionWorkflowTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("geo2d_session_").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); }
        catch (IOException) { }
    }

    [Fact]
    public void BusyProject_DoesNotSwitchOrSaveWhileSolverUsesIt()
    {
        var vm = new MainViewModel { Headless = true };
        vm.CreateRectGravityProject(Path.Combine(_dir, "first"));
        var first = vm.Project;
        var other = new ProjectDbService().CreateNew(Path.Combine(_dir, "second"));
        vm.IsBusy = true;
        Assert.False(vm.ConfirmClose());
        Assert.False(vm.OpenProjectCommand.CanExecute(null));
        Assert.False(vm.OpenRecentCommand.CanExecute(other.DbPath));
        Assert.False(vm.NewProjectCommand.CanExecute(null));
        Assert.False(vm.NewRectGravityProjectCommand.CanExecute(null));
        Assert.False(vm.SaveProjectCommand.CanExecute(null));
        vm.OpenRecentCommand.Execute(other.DbPath);
        Assert.Same(first, vm.Project);
        vm.IsBusy = false;
        Assert.True(vm.OpenRecentCommand.CanExecute(other.DbPath));
        Assert.True(vm.SaveProjectCommand.CanExecute(null));
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e500")]
    public void NonFiniteAnalysisInputs_AreRejectedBeforeSaving(string text)
    {
        var editor = new AnalysisCaseEditorViewModel(new ProjectData(), null)
        {
            TitleText = "stages", SolutionKey = "staged", SrmResolutionText = "0.01"
        };
        Assert.True(editor.Validate());
        editor.SrmResolutionText = text;
        Assert.False(editor.Validate());
        editor.SrmResolutionText = "0.01";
        editor.ConvTol = double.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        Assert.False(editor.Validate());
        Assert.NotNull(StageToolViewModel.ParseWater(text, "").Error);
        Assert.NotNull(StageToolViewModel.ParseWater("", $"0,1;2,{text}").Error);
        Assert.Null(WaterService.ParseLine($"[[0,1],[{text},2]]"));
    }

    [Fact]
    public void NewRectangle_CanCancelAndDoesNotCarrySelectionToSameIds()
    {
        var vm = new MainViewModel { Headless = true };
        vm.CreateRectGravityProject(Path.Combine(_dir, "first"));
        var first = vm.Project;
        vm.Drawing.SelectedRegions.Add(1);
        vm.Drawing.SelectedPoints.Add(1);
        vm.Drawing.SelectedMeshNodes.Add(1);
        vm.Materials[0].E = 40e6;
        vm.AskNewFolderPath = _ => Path.Combine(_dir, "second");
        vm.AskUnsavedChanges = _ => UnsavedChoice.Cancel;
        vm.NewRectGravityProjectCommand.Execute(null);
        Assert.Same(first, vm.Project);
        Assert.False(Directory.Exists(Path.Combine(_dir, "second")));
        vm.AskUnsavedChanges = _ => UnsavedChoice.Discard;
        vm.NewRectGravityProjectCommand.Execute(null);
        Assert.NotSame(first, vm.Project);
        Assert.Empty(vm.Drawing.SelectedRegions);
        Assert.Empty(vm.Drawing.SelectedPoints);
        Assert.Empty(vm.Drawing.SelectedMeshNodes);
    }

    [Fact]
    public void UndoSeepageBoundary_UpdatesCollectionAndSavedDatabase()
    {
        var vm = new MainViewModel { Headless = true };
        vm.CreateRectGravityProject(_dir);
        vm.SeepageBcs.Add(new SeepageBcModel { Id = 1, Name = "head", Kind = "nodal_head", Target = "E1", Value = 10 });
        vm.ApplyEditsCommand.Execute(null);
        var db = new ProjectDbService();
        Assert.Single(db.Load(_dir).SeepageBcs);
        vm.Drawing.UndoCommand.Execute(null);
        Assert.Empty(vm.SeepageBcs);
        Assert.Empty(db.Load(_dir).SeepageBcs);
        vm.Drawing.RedoCommand.Execute(null);
        Assert.Single(vm.SeepageBcs);
        Assert.Single(db.Load(_dir).SeepageBcs);
    }

    [Fact]
    public async Task FailedMesh_StopsCommandLineAndDrawScript()
    {
        var vm = new MainViewModel { Headless = true };
        await Assert.ThrowsAsync<InvalidOperationException>(() => vm.RunRequestedAnalysisAsync(true, true));
        var file = Path.Combine(_dir, "draw.txt");
        File.WriteAllText(file, "mesh\nlog MUST_NOT_CONTINUE\nsolve");
        await Assert.ThrowsAsync<InvalidOperationException>(() => vm.RunDrawScript(file));
        Assert.DoesNotContain("MUST_NOT_CONTINUE", vm.Log);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    public void Query_TracksTargetAndReload_AndClearsAfterMalformedPost()
    {
        var post = new PostViewModel(() => { });
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(_dir, "results")).FullName, "post.json");
        const string json = """
        {"main":"first","nodes":{"1":[0,0],"2":[1,0],"3":[0,1]},"cells":[[1,[1,2,3],1]],"water":{},
         "targets":{"first":{"disp":{"1":[0,0]},"gp":{}},"second":{"disp":{"1":[0.001,0]},"gp":{}}}}
        """;
        File.WriteAllText(path, json);
        post.Load(_dir);
        post.Query(0.1, 0.1);
        var first = post.QueryText;
        post.Target = "second";
        Assert.NotEqual(first, post.QueryText);
        var second = post.QueryText;
        File.WriteAllText(path, json.Replace("0.001", "0.02"));
        post.Load(_dir);
        Assert.Equal("second", post.Target);
        Assert.NotEqual(second, post.QueryText);
        post.StartQuery();
        post.CutText = "0,0 0.1,0.1";
        post.ContactRows.Add("previous");
        File.WriteAllText(path, "{");
        Assert.ThrowsAny<JsonException>(() => post.Load(_dir));
        Assert.Null(post.QueryPoint);
        Assert.Null(post.Current);
        Assert.False(post.Active);
        Assert.Empty(post.ContactRows);
        Assert.Empty(post.CutText);
        Assert.Equal(PostPick.None, post.Pick);
    }
}
