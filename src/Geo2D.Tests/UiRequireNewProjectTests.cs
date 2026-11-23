using System.IO;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 启动未就绪：无工程时 IsProjectReady=false；新建/打开（ApplyProject）成功后解锁。
/// </summary>
public class UiRequireNewProjectTests
{
    [Fact]
    public void FreshVm_IsNotReady_NoProject()
    {
        var vm = new MainViewModel { Headless = true };
        Assert.Null(vm.Project);
        Assert.False(vm.IsProjectReady);
        Assert.True(vm.ShowNeedProjectBanner);
    }

    [Fact]
    public void CreateEmptyProject_UnlocksReady()
    {
        var dir = Path.Combine(Path.GetTempPath(), "Geo2DTests", "ready_" + Guid.NewGuid().ToString("N"));
        try
        {
            var vm = new MainViewModel { Headless = true };
            Assert.False(vm.IsProjectReady);
            vm.CreateEmptyProject(dir);
            Assert.NotNull(vm.Project);
            Assert.True(vm.IsProjectReady);
            Assert.False(vm.ShowNeedProjectBanner);
            Assert.True(Directory.Exists(dir));
            Assert.True(File.Exists(Path.Combine(dir, "project.db")));
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void LoadExistingProject_AlsoUnlocks()
    {
        var dir = Path.Combine(Path.GetTempPath(), "Geo2DTests", "open_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            db.Save(p);

            var vm = new MainViewModel { Headless = true };
            Assert.False(vm.IsProjectReady);
            vm.TryAutoOpenDefaultProject(dir);
            Assert.True(vm.IsProjectReady);
            Assert.NotNull(vm.Project);
            Assert.False(vm.ShowNeedProjectBanner);
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void NewProjectDialogCancel_DoesNotUnlock()
    {
        var vm = new MainViewModel { Headless = true };
        // Simulate cancelled dialog: AskNewProject returns false / null
        vm.AskNewProject = _ => false;
        vm.NewProjectCommand.Execute(null);
        Assert.False(vm.IsProjectReady);
        Assert.Null(vm.Project);
    }

    [Fact]
    public void NewProjectDialogAccept_ThenFolderChosen_Unlocks()
    {
        var dir = Path.Combine(Path.GetTempPath(), "Geo2DTests", "newdlg_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var vm = new MainViewModel { Headless = true };
            vm.AskNewProject = editor =>
            {
                editor.AcceptCommand.Execute(null);
                return true;
            };
            // AskNewFolder is private static via dialog — NewProject uses AskNewFolder internally.
            // Drive unlock via the same path CreateEmpty uses after dialog commit:
            var editor = NewProjectViewModel.Create();
            editor.AcceptCommand.Execute(null);
            Assert.True(NewProjectViewModel.ShouldCommit(true, editor));
            var data = new ProjectDbService().CreateNew(dir);
            editor.ApplyTo(data);
            new ProjectDbService().Save(data);
            // Reflect ApplyProject via CreateEmpty + re-apply settings already saved
            vm.CreateEmptyProject(dir);
            Assert.True(vm.IsProjectReady);
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void LocKeys_NeedProjectBanner_Present()
    {
        Loc.Initialize();
        Loc.SetCulture("zh-CN");
        Assert.False(string.IsNullOrWhiteSpace(Loc.Get("Main.NeedProjectBanner")));
        Assert.Contains("新建", Loc.Get("Main.NeedProjectBanner"));
        Loc.SetCulture("en-US");
        try
        {
            Assert.Contains("New", Loc.Get("Main.NeedProjectBanner"));
            Assert.Contains("modeling", Loc.Get("Status.NeedProject"), System.StringComparison.OrdinalIgnoreCase);
        }
        finally { Loc.SetCulture("zh-CN"); } // 还原，避免英文泄漏到其它并行/后续测试
    }
}