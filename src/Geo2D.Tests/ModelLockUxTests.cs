using System.IO;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>求解中锁模型 / 结果态解锁隐藏后处理 / 锁定回结果查看。</summary>
public class ModelLockUxTests
{
    private static string Tmp() => Path.Combine(Path.GetTempPath(), "geo2d_mlock_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void FreshProject_Editable_NoPostUi_NoLockUi()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            Assert.True(vm.IsModelEditable);
            Assert.False(vm.IsResultsLocked);
            Assert.False(vm.HasResultSession);
            Assert.False(vm.ShowPostUi);
            Assert.False(vm.ShowModelLockUi);
            Assert.False(vm.IsBusy);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Busy_LocksModel_HidesPostAndLockUi()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            vm.TestEnterResultsLocked(activatePost: false);
            Assert.True(vm.IsResultsLocked);
            Assert.True(vm.ShowPostUi);
            Assert.True(vm.ShowModelLockUi);
            Assert.False(vm.IsModelEditable);

            vm.IsBusy = true;
            Assert.False(vm.IsModelEditable);
            Assert.False(vm.ShowPostUi);
            Assert.False(vm.ShowModelLockUi);
            Assert.True(vm.CancelSolveCommand.CanExecute(null));

            vm.IsBusy = false;
            Assert.False(vm.IsModelEditable); // still results-locked
            Assert.True(vm.ShowPostUi);
            Assert.True(vm.ShowModelLockUi);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void EnterResultsLocked_SwitchesTabs_AndGatesEdit()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            vm.WorkTabIndex = WorkTabLayers.Geom;
            vm.SideTreeTabIndex = SideTreeLayers.Model;

            vm.TestEnterResultsLocked(activatePost: false);

            Assert.True(vm.HasResultSession);
            Assert.True(vm.IsResultsLocked);
            Assert.Equal(WorkTabLayers.Result, vm.WorkTabIndex);
            Assert.Equal(SideTreeLayers.Results, vm.SideTreeTabIndex);
            Assert.False(vm.IsModelEditable);
            Assert.True(vm.ShowPostUi);
            Assert.True(vm.ShowModelLockUi);
            Assert.True(vm.UnlockModelCommand.CanExecute(null));
            Assert.False(vm.LockModelCommand.CanExecute(null));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void EndSolve_Unlocks_WithOrWithoutResults()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            vm.Post.Active = true;

            vm.IsBusy = true;
            vm.CancelSolveCommand.Execute(null);
            vm.IsBusy = false;
            Assert.False(vm.IsResultsLocked);
            Assert.True(vm.IsModelEditable);
            Assert.False(vm.Post.Active);
            Assert.False(vm.ShowPostUi);

            vm.TestEnterResultsLocked(activatePost: false);
            vm.Post.Active = true;
            Assert.True(vm.HasResultSession);
            vm.IsBusy = true;
            vm.CancelSolveCommand.Execute(null);
            vm.IsBusy = false;
            Assert.False(vm.IsResultsLocked);
            Assert.True(vm.IsModelEditable);
            Assert.False(vm.Post.Active);
            Assert.False(vm.ShowPostUi);
            Assert.True(vm.HasResultSession);
            Assert.True(vm.LockModelCommand.CanExecute(null));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Unlock_AllowsEdit_HidesPost_LockRestores()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            vm.TestEnterResultsLocked(activatePost: false);
            // 模拟后处理激活
            vm.Post.Active = true;

            Assert.True(vm.UnlockModelCommand.CanExecute(null));
            vm.UnlockModelCommand.Execute(null);

            Assert.False(vm.IsResultsLocked);
            Assert.True(vm.IsModelEditable);
            Assert.False(vm.ShowPostUi);
            Assert.True(vm.ShowModelLockUi); // 仍有结果会话，显示锁定按钮
            Assert.False(vm.Post.Active);
            Assert.Equal(SideTreeLayers.Model, vm.SideTreeTabIndex);
            Assert.NotEqual(WorkTabLayers.Result, vm.WorkTabIndex);
            Assert.False(vm.UnlockModelCommand.CanExecute(null));
            Assert.True(vm.LockModelCommand.CanExecute(null));

            vm.LockModelCommand.Execute(null);
            Assert.True(vm.IsResultsLocked);
            Assert.False(vm.IsModelEditable);
            Assert.True(vm.ShowPostUi);
            Assert.Equal(WorkTabLayers.Result, vm.WorkTabIndex);
            Assert.Equal(SideTreeLayers.Results, vm.SideTreeTabIndex);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ResultTab_WithPostJson_ShowsRibbon()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            Directory.CreateDirectory(Path.Combine(dir, "results"));
            File.WriteAllText(Path.Combine(dir, "results", "post.json"), """
                {
                  "main": "static",
                  "nodes": {"1": [0, 0], "2": [1, 0], "3": [1, 1], "4": [0, 1]},
                  "cells": [[1, [1, 2, 3, 4], 1]],
                  "water": {"1": null},
                  "targets": {
                    "static": {
                      "disp": {"1": [0, -0.001], "2": [0, -0.001], "3": [0, 0], "4": [0, 0]},
                      "gp": {"1": [[0.5, 0.5, -1000, -2000, 0, null]]}
                    }
                  }
                }
                """);
            vm.WorkTabIndex = WorkTabLayers.Geom;
            vm.WorkTabIndex = WorkTabLayers.Result;
            Assert.True(vm.HasResultSession);
            Assert.True(vm.IsResultsLocked);
            Assert.True(vm.ShowPostUi);
            Assert.True(vm.ShowModelLockUi);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void SourceFiles_ContainModelLockWiring()
    {
        // 从测试程序集位置上溯到仓库 src/
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        string? root = null;
        for (var i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            var cand = Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "MainWindow.xaml");
            if (File.Exists(cand)) { root = dir.FullName; break; }
        }
        Assert.False(string.IsNullOrEmpty(root), "找不到仓库根（含 src/Geo2D.App）");
        var mw = File.ReadAllText(Path.Combine(root!, "src", "Geo2D.App", "Views", "MainWindow.xaml"));
        Assert.Contains("UnlockModelCommand", mw);
        Assert.Contains("LockModelCommand", mw);
        Assert.Contains("ShowModelLockUi", mw);
        Assert.Contains("ShowPostUi", mw);
        Assert.Contains("IsModelEditable", mw);
        var prog = Path.Combine(root!, "src", "Geo2D.App", "Views", "SolveProgressWindow.xaml");
        Assert.True(File.Exists(prog), prog);
        Assert.Contains("CancelSolveCommand", File.ReadAllText(prog));
        Assert.Contains("Solve.End", File.ReadAllText(prog));
    }

    [Fact]
    public void LocKeys_ModelLock_Present()
    {
        Assert.False(string.IsNullOrWhiteSpace(Loc.Get("Rib.ModelUnlock")));
        Assert.False(string.IsNullOrWhiteSpace(Loc.Get("Rib.ModelLock")));
        Assert.False(string.IsNullOrWhiteSpace(Loc.Get("Solve.End")));
        Assert.False(string.IsNullOrWhiteSpace(Loc.Get("Status.SolveCancelled")));
        Assert.False(string.IsNullOrWhiteSpace(Loc.Get("Win.SolveProgress")));
    }

    [Fact]
    public void MeshCommand_SolveCommand_Disabled_WhenResultsLocked()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            Assert.True(vm.MeshCommand.CanExecute(null));
            Assert.True(vm.SolveCommand.CanExecute(null));
            vm.TestEnterResultsLocked(activatePost: false);
            Assert.False(vm.IsModelEditable);
            Assert.False(vm.MeshCommand.CanExecute(null));
            Assert.False(vm.SolveCommand.CanExecute(null));
            vm.UnlockModelCommand.Execute(null);
            Assert.True(vm.MeshCommand.CanExecute(null));
            Assert.True(vm.SolveCommand.CanExecute(null));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
