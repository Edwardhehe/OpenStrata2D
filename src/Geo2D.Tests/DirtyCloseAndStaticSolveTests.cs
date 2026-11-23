using System.IO;
using System.Linq;
using System.Reflection;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>未保存关闭提示；静力求解不因已有施工阶段而误切 staged。</summary>
public class DirtyCloseAndStaticSolveTests
{
    private static string Tmp() => Path.Combine(Path.GetTempPath(), "geo2d_dirty_" + Guid.NewGuid().ToString("N"));

    private static void Sync(MainViewModel vm) =>
        typeof(MainViewModel).GetMethod("SyncBack", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, null);

    [Fact]
    public void IsDirty_False_AfterLoad_True_AfterEdit_False_AfterSave()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            Assert.False(vm.IsDirty);

            vm.Materials[0].E = 31e6;
            Assert.True(vm.IsDirty);

            vm.SaveProjectCommand.Execute(null);
            Assert.False(vm.IsDirty);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ConfirmClose_Cancel_WhenDirty()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            vm.Materials[0].E = 32e6;
            Assert.True(vm.IsDirty);
            vm.AskUnsavedChanges = _ => UnsavedChoice.Cancel;
            Assert.False(vm.ConfirmClose());
            Assert.True(vm.IsDirty);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ConfirmClose_Save_PersistsAndClearsDirty()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            vm.Materials[0].E = 33e6;
            vm.AskUnsavedChanges = _ => UnsavedChoice.Save;
            Assert.True(vm.ConfirmClose());
            Assert.False(vm.IsDirty);

            var vm2 = new MainViewModel { Headless = true };
            vm2.OpenRecentCommand.Execute(Path.Combine(dir, "project.db"));
            // OpenRecent may ConfirmClose on empty - fine
            Assert.True(vm2.IsProjectReady);
            Assert.Equal(33e6, vm2.Materials[0].E);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ConfirmClose_Discard_AllowsProceedWhileLeavingMemoryDirtyUntilReload()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            var e0 = vm.Materials[0].E;
            vm.Materials[0].E = 34e6;
            vm.AskUnsavedChanges = _ => UnsavedChoice.Discard;
            Assert.True(vm.ConfirmClose());
            // Discard 只允许关闭路径继续；内存仍脏，直到重新加载/保存
            Assert.True(vm.IsDirty);
            Assert.NotEqual(e0, vm.Materials[0].E);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void StaticSolution_WithStages_StaysStatic_AndScriptIsStatic()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            // 模拟已有施工阶段数据，但用户在分析窗显式选静力
            vm.Stages.Add(new StageModel { Id = 1, Name = "S0", Seq = 0 });
            vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "static");
            Assert.False(vm.StagedAnalysis);
            Assert.Equal("static", vm.SolutionTypeChoice.Key);
            Sync(vm);
            Assert.Equal("static", vm.Project!.AnalysisMode);
            Assert.True(vm.Project.Stages.Count > 0);

            // 旧逻辑会在求解前强制 staged；现应保持 static
            Assert.False(StageService.EnsureStaged(vm.Project));
            Assert.Equal("static", vm.Project.AnalysisMode);

            var script = new ScriptGenerator().ParamsJson(vm.Project);
            Assert.Contains("\"analysis\": \"static\"", script);
            Assert.False(ScriptGenerator.IsStaged(vm.Project));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void RunScriptAsync_Source_NoLongerAutoStagesStatic()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs"));
        Assert.DoesNotContain("AppendLog(\"[solve] \" + Loc.Get(\"Status.AutoStaged\"))", src);
        Assert.Contains("勿自动改成 staged", src);
    }
}
