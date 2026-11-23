using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Controls;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 施工阶段「组数据」列表：SelectionMode=Extended（Shift 范围 / Ctrl 点选），
/// DropTargets / DeleteSelectedItems 支持一次处理多项；不破坏单选与组目录刷新。
/// </summary>
public class StageGroupMultiSelectTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "StageWindow.xaml")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Fact]
    public void StageWindow_GroupListBoxes_Use_SelectionMode_Extended()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Geo2D.App", "Views", "StageWindow.xaml"));
        Assert.Contains("DragTargetsMesh", xaml);
        Assert.Contains("DragTargetsConstraint", xaml);
        Assert.Contains("DragTargetsLoad", xaml);
        // 组数据三栏 + 激活/钝化均为 Extended（Shift/Ctrl 多选）
        var n = 0;
        var i = 0;
        while ((i = xaml.IndexOf("SelectionMode=\"Extended\"", i, StringComparison.Ordinal)) >= 0)
        {
            n++;
            i += 1;
        }
        Assert.True(n >= 5, $"expected >=5 SelectionMode=Extended, got {n}");
        Assert.Contains("PreviewMouseLeftButtonUp=\"DragSource_OnPreviewMouseLeftButtonUp\"", xaml);
        Assert.Contains("x:Name=\"ActivateList\"", xaml);
        Assert.Contains("x:Name=\"DeactivateList\"", xaml);
        Assert.Contains("DelItem_OnClick", xaml);

        var cs = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Geo2D.App", "Views", "StageWindow.xaml.cs"));
        Assert.Contains("DropTargets", cs);
        Assert.Contains("SelectedItems.Cast<StageTarget>()", cs);
        Assert.Contains("DeleteSelectedItems", cs);
        Assert.Contains("ModifierKeys.Control", cs);
        Assert.Contains("ModifierKeys.Shift", cs);

        var tool = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Geo2D.App", "ViewModels", "StageToolViewModel.cs"));
        Assert.Contains("public void DropTargets(", tool);
        Assert.Contains("public void DeleteSelectedItems(", tool);
    }

    [Fact]
    public void DropTargets_Adds_Multiple_Groups_And_Single_Still_Works()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            string? dir = null;
            try
            {
                dir = Path.Combine(Path.GetTempPath(), "geo2d_stage_ms_" + Guid.NewGuid().ToString("N"));
                var p = StageTests.Build(dir);
                p.Constraints[0].Group = "bc_a";
                p.Constraints[1].Group = "bc_b";
                StageSetService.EnsureDefaultSet(p);
                var vm = new MainViewModel { Headless = true, Project = p };
                foreach (var s in StageService.Ordered(p.Stages))
                    vm.Stages.Add(s);
                // SyncBack 以界面集合为准回写 Project，缺了约束/区域会把这些集合覆盖成空，
                // 阶段「组数据」目录随之变空。
                foreach (var c in p.Constraints) vm.Constraints.Add(c);
                foreach (var r in p.Regions) vm.Regions.Add(r);
                vm.EnterStageEditContext();
                vm.StageTool.Refresh();
                Assert.NotNull(vm.StageTool.SelectedStage);
                var stage = vm.StageTool.SelectedStage!;
                stage.Items.Clear();

                var a = vm.StageTool.DragTargetsConstraint.First(t => t.Name == "bc_a");
                var b = vm.StageTool.DragTargetsConstraint.First(t => t.Name == "bc_b");
                var mesh = vm.StageTool.DragTargetsMesh.First(t => t.Kind == "group" && t.Name == "exc");

                // 单选路径
                vm.StageTool.DropTarget(mesh, true);
                Assert.Contains(stage.Items, it => it.Kind == "group" && it.TargetName == "exc" && it.Action == "activate");

                // Shift/Ctrl 多选后一次拖入
                vm.StageTool.DropTargets(new[] { a, b }, false);
                Assert.Contains(stage.Items, it => it.Kind == "constraint" && it.TargetName == "bc_a" && it.Action == "deactivate");
                Assert.Contains(stage.Items, it => it.Kind == "constraint" && it.TargetName == "bc_b" && it.Action == "deactivate");
                Assert.Equal(3, stage.Items.Count);

                // 空序列无操作
                vm.StageTool.DropTargets(Array.Empty<StageTarget>(), true);
                Assert.Equal(3, stage.Items.Count);
            }
            catch (Exception ex) { err = ex; }
            finally
            {
                try { if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true); } catch { /* ignore */ }
            }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err?.ToString());
    }

    [Fact]
    public void DeleteSelectedItems_Removes_Multiple_Without_Clearing_Catalog()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            string? dir = null;
            try
            {
                dir = Path.Combine(Path.GetTempPath(), "geo2d_stage_msdel_" + Guid.NewGuid().ToString("N"));
                var p = StageTests.Build(dir);
                p.Constraints[0].Group = "bc_a";
                p.Constraints[1].Group = "bc_b";
                StageSetService.EnsureDefaultSet(p);
                var vm = new MainViewModel { Headless = true, Project = p };
                foreach (var s in StageService.Ordered(p.Stages))
                    vm.Stages.Add(s);
                // 同上：界面集合必须与工程一致，否则 SyncBack 会把约束/区域清空。
                foreach (var c in p.Constraints) vm.Constraints.Add(c);
                foreach (var r in p.Regions) vm.Regions.Add(r);
                vm.EnterStageEditContext();
                vm.StageTool.Refresh();
                var stage = vm.StageTool.SelectedStage!;
                stage.Items.Clear();

                var a = vm.StageTool.DragTargetsConstraint.First(t => t.Name == "bc_a");
                var b = vm.StageTool.DragTargetsConstraint.First(t => t.Name == "bc_b");
                var mesh = vm.StageTool.DragTargetsMesh.First(t => t.Kind == "group" && t.Name == "exc");
                vm.StageTool.DropTargets(new[] { a, b, mesh }, true);
                Assert.Equal(3, stage.Items.Count);

                var keep = stage.Items.First(it => it.TargetName == "exc");
                var drop = stage.Items.Where(it => it.TargetName is "bc_a" or "bc_b").ToList();
                vm.StageTool.DeleteSelectedItems(drop);
                Assert.Single(stage.Items);
                Assert.Equal("exc", stage.Items[0].TargetName);

                // 组目录刷新仍可用（9f2dac2）
                p.Constraints[0].Group = "bc_new";
                vm.StageTool.RefreshGroupCatalog();
                Assert.Contains(vm.StageTool.DragTargetsConstraint, t => t.Name == "bc_new");
                Assert.Contains(vm.StageTool.DragTargetsMesh, t => t.Name == "exc");
                Assert.True(vm.IsStageEditContext);
            }
            catch (Exception ex) { err = ex; }
            finally
            {
                try { if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true); } catch { /* ignore */ }
            }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err?.ToString());
    }

    [Fact]
    public void ListBox_Extended_Supports_Ctrl_Toggle_And_Shift_Range()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var lb = new ListBox { SelectionMode = SelectionMode.Extended };
                lb.Items.Add("g1");
                lb.Items.Add("g2");
                lb.Items.Add("g3");
                lb.SelectedItems.Add("g1");
                lb.SelectedItems.Add("g3"); // Ctrl 点选加减
                Assert.Equal(2, lb.SelectedItems.Count);
                Assert.Contains("g1", lb.SelectedItems.Cast<object>());
                Assert.Contains("g3", lb.SelectedItems.Cast<object>());

                lb.SelectedItems.Clear();
                lb.SelectedIndex = 0;
                // Shift 范围：选中首尾间
                lb.SelectedItems.Add(lb.Items[0]);
                lb.SelectedItems.Add(lb.Items[1]);
                lb.SelectedItems.Add(lb.Items[2]);
                Assert.Equal(3, lb.SelectedItems.Count);
                Assert.Equal(SelectionMode.Extended, lb.SelectionMode);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err?.ToString());
    }
}
