using System;
using System.IO;
using System.Linq;
using System.Threading;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 约定：StageActive* 过滤仅在施工阶段编辑上下文生效；离开 ClearStageFilter；
/// 树选中阶段/其它页只受 Hidden* 勾选控制。
/// </summary>
public class StageEditFilterScopeTests
{
    static MainViewModel MakeVmWithStages(out ProjectData p, out string dir)
    {
        dir = Path.Combine(Path.GetTempPath(), "geo2d_stage_scope_" + Guid.NewGuid().ToString("N"));
        p = StageTests.Build(dir);
        StageSetService.EnsureDefaultSet(p);
        var vm = new MainViewModel { Headless = true, Project = p };
        foreach (var s in StageService.Ordered(p.Stages))
            vm.Stages.Add(s);
        foreach (var g in p.StageSets.OrderBy(x => x.Seq))
            vm.StageSets.Add(g);
        // 界面集合要与工程一致：SyncBack 以界面集合为准回写 Project，
        // 缺了区域就会把 p.Regions 覆盖成空，阶段过滤自然筛不出任何区域。
        foreach (var r in p.Regions) vm.Regions.Add(r);
        vm.SelectedStageSetId = p.SelectedStageSetId;
        return vm;
    }

    [Fact]
    public void ApplyPreview_OutsideEditContext_DoesNotSetFilter()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            string? dir = null;
            try
            {
                var vm = MakeVmWithStages(out var p, out dir);
                Assert.False(vm.IsStageEditContext);
                var stage = vm.Stages.Last(); // 开挖：exc 已 deactivate
                vm.ApplyStageViewportPreview(stage);
                Assert.False(vm.Visibility.HasStageFilter);
                // 无过滤时两组区域网格都可见（仅 Hidden* 控制）
                var exc = p.Regions.First(r => (r.MeshGroup ?? "") == "exc");
                Assert.True(vm.Visibility.IsMeshOfRegionVisible(exc));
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
    public void EnterEditContext_AppliesFilter_Leave_Clears()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            string? dir = null;
            try
            {
                var vm = MakeVmWithStages(out var p, out dir);
                var exc = p.Regions.First(r => (r.MeshGroup ?? "") == "exc");
                var soil = p.Regions.First(r => (r.MeshGroup ?? "") != "exc");
                if (string.IsNullOrEmpty(soil.MeshGroup)) soil.MeshGroup = "soil";

                vm.EnterStageEditContext();
                Assert.True(vm.IsStageEditContext);
                // OpenStageWindow 路径：Refresh 选中阶段并 Apply
                vm.StageTool.Refresh(vm.Stages.Last());
                Assert.True(vm.Visibility.HasStageFilter);
                Assert.False(vm.Visibility.IsMeshOfRegionVisible(exc));
                Assert.True(vm.Visibility.IsMeshOfRegionVisible(soil));

                vm.LeaveStageEditContext();
                Assert.False(vm.IsStageEditContext);
                Assert.False(vm.Visibility.HasStageFilter);
                Assert.True(vm.Visibility.IsMeshOfRegionVisible(exc));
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
    public void Selecting_Stage_TreeNode_DoesNot_Apply_Filter()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            string? dir = null;
            try
            {
                var vm = MakeVmWithStages(out var p, out dir);
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                typeof(MainViewModel).GetMethod("RebuildTree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(vm, new object?[] { p, null });

                // 找施工阶段树节点
                TreeNodeViewModel? stageNode = null;
                void Walk(TreeNodeViewModel n)
                {
                    if (n.Payload is StageSetModel) { stageNode = n; return; }
                    foreach (var c in n.Children) Walk(c);
                }
                foreach (var r in vm.TreeRoots) Walk(r);
                Assert.NotNull(stageNode);

                vm.SelectedNode = stageNode;
                Assert.False(vm.IsStageEditContext);
                Assert.False(vm.Visibility.HasStageFilter);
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
    public void OpenStageWindow_Headless_EntersContext_And_Applies()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            string? dir = null;
            try
            {
                var vm = MakeVmWithStages(out var p, out dir);
                // Headless：ShowWindow 为空，仍应 Enter + Refresh 写入过滤
                vm.OpenStageWindowCommand.Execute(null);
                Assert.True(vm.IsStageEditContext);
                Assert.True(vm.Visibility.HasStageFilter);

                vm.LeaveStageEditContext();
                Assert.False(vm.Visibility.HasStageFilter);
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
    public void Tree_HiddenMesh_StillWorks_Without_StageFilter()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            string? dir = null;
            try
            {
                var vm = MakeVmWithStages(out var p, out dir);
                Assert.False(vm.Visibility.HasStageFilter);
                var exc = p.Regions.First(r => (r.MeshGroup ?? "") == "exc");
                Assert.True(vm.Visibility.IsMeshOfRegionVisible(exc));
                vm.Visibility.SetMeshGroupVisible("exc", false);
                Assert.False(vm.Visibility.IsMeshOfRegionVisible(exc));
                Assert.False(vm.Visibility.HasStageFilter);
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
}
