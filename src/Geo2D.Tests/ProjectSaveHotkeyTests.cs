using System.IO;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>Ctrl+S 工程保存：主窗/视口 KeyBinding 与全局 PreviewKeyDown 挂钩。</summary>
public class ProjectSaveHotkeyTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "MainWindow.xaml")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Fact]
    public void MainWindow_KeyBindings_Save_Wired()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Geo2D.App", "Views", "MainWindow.xaml"));
        Assert.Contains(@"Key=""S"" Modifiers=""Control"" Command=""{Binding SaveProjectCommand}""", xaml);
        Assert.Contains("InputGestureText=\"Ctrl+S\"", xaml);
    }

    [Fact]
    public void ViewportHost_KeyBindings_Save_Wired()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Geo2D.App", "Views", "ViewportHost.xaml"));
        Assert.Contains(@"Key=""S"" Modifiers=""Control"" Command=""{Binding SaveProjectCommand}""", xaml);
    }

    [Fact]
    public void App_Registers_ProjectSaveHotkey()
    {
        var cs = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Geo2D.App", "App.xaml.cs"));
        Assert.Contains("ProjectSaveHotkey.Register()", cs);
        var hotkey = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Geo2D.App", "Services", "Storage", "ProjectSaveHotkey.cs"));
        Assert.Contains("RegisterClassHandler", hotkey);
        Assert.Contains("PreviewKeyDownEvent", hotkey);
        Assert.Contains("SaveProjectCommand", hotkey);
        var mainCs = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Geo2D.App", "Views", "MainWindow.xaml.cs"));
        Assert.Contains("ProjectSaveHotkey.IsSaveGesture", mainCs);
        Assert.Contains("ProjectSaveHotkey.TrySave", mainCs);
    }

    [Fact]
    public void SaveProjectCommand_Persists_Like_Menu()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_save_hotkey_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var vm = new MainViewModel { Headless = true };
            Assert.False(vm.IsProjectReady);

            vm.CreateRectGravityProject(dir);
            Assert.True(vm.IsProjectReady);
            Assert.True(vm.SaveProjectCommand.CanExecute(null));

            vm.Materials[0].E = 42e6;
            vm.ApplyEditsCommand.Execute(null);
            vm.SaveProjectCommand.Execute(null);

            var vm2 = new MainViewModel { Headless = true };
            vm2.TryAutoOpenDefaultProject(dir);
            Assert.True(vm2.IsProjectReady);
            Assert.Equal(42e6, vm2.Materials[0].E);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }
}
