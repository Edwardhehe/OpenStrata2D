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
/// 施工阶段窗「组数据」：目录与 BoundGroups/LoadGroups.Names 对齐（含默认组），
/// 打开时完整列出；窗打开期间新增组后经 RefreshGroupCatalog 可见。
/// </summary>
public class StageGroupCatalogTests
{
    [Fact]
    public void DragTargets_Includes_Default_Bound_And_Load_Even_When_Group_Empty()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_stage_cat_" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = StageTests.Build(dir);
            Assert.All(p.Constraints, c => Assert.True(string.IsNullOrWhiteSpace(c.Group)));
            Assert.All(p.Loads, l => Assert.True(string.IsNullOrWhiteSpace(l.Group)));

            var drag = StageService.DragTargets(p);
            Assert.Contains(drag, t => t.Kind == "group" && t.Name == "exc");
            Assert.Contains(drag, t => t.Kind == "constraint" && t.Name == BoundGroups.Default);
            Assert.Contains(drag, t => t.Kind == "load" && t.Name == LoadGroups.Default);

            // 旧 ConstraintGroups/LoadGroups 不含默认/空组 —— 根因对照
            Assert.Empty(StageService.ConstraintGroups(p));
            Assert.Empty(StageService.LoadGroups(p));
            Assert.Equal(BoundGroups.Names(p).Count, drag.Count(t => t.Kind == "constraint"));
            Assert.Equal(LoadGroups.Names(p).Count, drag.Count(t => t.Kind == "load"));
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    [Fact]
    public void DragTargets_Lists_Named_Bound_And_Load_Groups_Alongside_Default()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_stage_cat_" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = StageTests.Build(dir);
            p.Constraints[0].Group = "bc_fix";
            p.Constraints[1].Group = "bc_temp";
            p.Loads.First(l => l.Type != "gravity").Group = "q_surf";

            var drag = StageService.DragTargets(p);
            Assert.Contains(drag, t => t.Kind == "constraint" && t.Name == BoundGroups.Default);
            Assert.Contains(drag, t => t.Kind == "constraint" && t.Name == "bc_fix");
            Assert.Contains(drag, t => t.Kind == "constraint" && t.Name == "bc_temp");
            Assert.Contains(drag, t => t.Kind == "load" && t.Name == LoadGroups.Default);
            Assert.Contains(drag, t => t.Kind == "load" && t.Name == "q_surf");
            Assert.Contains(drag, t => t.Kind == "group" && t.Name == "exc");
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    [Fact]
    public void StageTool_RefreshGroupCatalog_Shows_Groups_Added_While_Open()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            string? dir = null;
            try
            {
                dir = Path.Combine(Path.GetTempPath(), "geo2d_stage_cat_" + Guid.NewGuid().ToString("N"));
                var p = StageTests.Build(dir);
                StageSetService.EnsureDefaultSet(p);
                var vm = new MainViewModel { Headless = true, Project = p };
                foreach (var s in StageService.Ordered(p.Stages))
                    vm.Stages.Add(s);
                // 界面集合要与工程一致，否则 SyncBack 会把约束/区域/荷载清空，组目录随之变空。
                foreach (var c in p.Constraints) vm.Constraints.Add(c);
                foreach (var r in p.Regions) vm.Regions.Add(r);
                foreach (var l in p.Loads) vm.Loads.Add(l);

                // 模拟打开施工阶段窗：Enter + Refresh 拉齐组目录
                vm.EnterStageEditContext();
                vm.StageTool.Refresh();
                Assert.Contains(vm.StageTool.DragTargetsMesh, t => t.Kind == "group" && t.Name == "exc");
                Assert.Contains(vm.StageTool.DragTargetsConstraint, t => t.Name == BoundGroups.Default);
                Assert.Contains(vm.StageTool.DragTargetsLoad, t => t.Name == LoadGroups.Default);
                Assert.DoesNotContain(vm.StageTool.DragTargetsMesh, t => t.Name == "soil_new");
                Assert.DoesNotContain(vm.StageTool.DragTargetsConstraint, t => t.Name == "bc_new");
                Assert.DoesNotContain(vm.StageTool.DragTargetsLoad, t => t.Name == "q_new");

                // 窗仍打开：新增网格组 / 边界组 / 荷载组
                var soil = p.Regions.First(r => (r.MeshGroup ?? "") != "exc");
                soil.MeshGroup = "soil_new";
                p.Constraints[0].Group = "bc_new";
                p.Loads.First(l => l.Type != "gravity").Group = "q_new";

                // 与 MainViewModel 钩子一致：网格走 NotifyMeshGroupsChanged；边界/荷载走组名刷新
                vm.NotifyMeshGroupsChanged();
                Assert.Contains(vm.StageTool.DragTargetsMesh, t => t.Name == "soil_new");

                // 直接验证 RefreshGroupCatalog（Refresh*GroupNames 私有，经 Apply/Sync 也会调到）
                vm.StageTool.RefreshGroupCatalog();
                Assert.Contains(vm.StageTool.DragTargetsConstraint, t => t.Name == "bc_new");
                Assert.Contains(vm.StageTool.DragTargetsLoad, t => t.Name == "q_new");
                // 默认组仍在；阶段编辑上下文与选中不被清掉
                Assert.Contains(vm.StageTool.DragTargetsConstraint, t => t.Name == BoundGroups.Default);
                Assert.True(vm.IsStageEditContext);
                Assert.NotNull(vm.StageTool.SelectedStage);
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
    public void MainViewModel_Hooks_RefreshGroupCatalog_On_Group_Name_Changes()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var main = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs"));
        var tool = File.ReadAllText(Path.Combine(dir.FullName, "src", "Geo2D.App", "ViewModels", "StageToolViewModel.cs"));
        var svc = File.ReadAllText(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Modeling", "StageService.cs"));
        Assert.Contains("RefreshGroupCatalog", tool);
        Assert.Contains("_stageTool?.RefreshGroupCatalog()", main);
        Assert.Contains("BoundGroups.Names(p)", svc);
        Assert.Contains("LoadGroups.Names(p)", svc);
        // 组目录不再走仅「已命名」的 ConstraintGroups/LoadGroups 快照
        var dragBody = svc.Substring(svc.IndexOf("DragTargets(ProjectData", StringComparison.Ordinal));
        dragBody = dragBody.Substring(0, dragBody.IndexOf("MembersOnEdges", StringComparison.Ordinal));
        Assert.DoesNotContain("ConstraintGroups(p)", dragBody);
        Assert.DoesNotContain("StageService.LoadGroups(p)", dragBody);
    }
    /// <summary>
    /// 根因：阶段窗 Targets("group") 曾只扫 Region.MeshGroup，漏掉仅挂在 StructMember.Group 的支护类。
    /// 目录必须与模型树一致（面组 ∪ 结构组，排除 "-"）。
    /// </summary>
    [Fact]
    public void DragTargets_Includes_StructOnly_MeshGroup_Like_Tree()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_stage_cat_zhichi_" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = StageTests.Build(dir);
            // 面网格组：不开挖 / 开挖；结构组：支护（无对应面）
            foreach (var r in p.Regions)
                r.MeshGroup = null;
            var soil = p.Regions.OrderBy(r => r.Id).ToList();
            Assert.True(soil.Count >= 2);
            soil[0].MeshGroup = "不开挖";
            soil[1].MeshGroup = "开挖";
            p.StructMembers[0].Group = "支护";
            p.StructMembers[0].Name = "墙1";

            var catalog = MeshControlService.CatalogNames(p);
            Assert.Equal(new[] { "不开挖", "开挖", "支护" }.OrderBy(x => x, StringComparer.Ordinal).ToArray(),
                catalog.OrderBy(x => x, StringComparer.Ordinal).ToArray());
            // 与树合并规则一致：面组 + 仅结构组
            Assert.Contains("支护", catalog);
            Assert.DoesNotContain("-", catalog);

            var drag = StageService.DragTargets(p);
            Assert.Contains(drag, t => t.Kind == "group" && t.Name == "不开挖");
            Assert.Contains(drag, t => t.Kind == "group" && t.Name == "开挖");
            Assert.Contains(drag, t => t.Kind == "group" && t.Name == "支护");
            Assert.Equal(catalog.Count, drag.Count(t => t.Kind == "group"));

            // 解析 / 校验：支护可作为 group 目标
            Assert.Equal("支护", StageService.Resolve(p, "group", "支护").Name);
            p.Stages[1].Items.Add(new StageItemModel
            {
                StageId = p.Stages[1].Id, Kind = "group", TargetName = "支护", Action = "activate"
            });
            Assert.DoesNotContain(StageService.Validate(p, p.Stages), e => e.Contains("支护", StringComparison.Ordinal));
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    [Fact]
    public void Group_Activate_Toggles_StructMembers_In_Named_Group()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_stage_cat_act_" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = StageTests.Build(dir);
            p.StructMembers[0].Group = "支护";
            // 仅用 group 激活，不再写 kind=struct
            p.Stages[1].Items.Clear();
            p.Stages[1].Items.Add(new StageItemModel
            {
                StageId = 11, Kind = "group", TargetName = "支护", Action = "activate"
            });
            var st = StageService.States(p, p.Stages);
            Assert.Contains(1L, st[1].Structs);
            // 下一阶段钝化支护组
            p.Stages[2].Items.Insert(0, new StageItemModel
            {
                StageId = 12, Kind = "group", TargetName = "支护", Action = "deactivate"
            });
            st = StageService.States(p, p.Stages);
            Assert.DoesNotContain(1L, st[2].Structs);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    [Fact]
    public void StageTool_RefreshGroupCatalog_Shows_StructOnly_Group_Added_While_Open()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            string? dir = null;
            try
            {
                dir = Path.Combine(Path.GetTempPath(), "geo2d_stage_cat_open_zhichi_" + Guid.NewGuid().ToString("N"));
                var p = StageTests.Build(dir);
                StageSetService.EnsureDefaultSet(p);
                var vm = new MainViewModel { Headless = true, Project = p };
                foreach (var s in StageService.Ordered(p.Stages))
                    vm.Stages.Add(s);

                vm.EnterStageEditContext();
                vm.StageTool.Refresh();
                Assert.DoesNotContain(vm.StageTool.DragTargetsMesh, t => t.Name == "支护");

                p.StructMembers[0].Group = "支护";
                vm.NotifyMeshGroupsChanged();
                Assert.Contains(vm.StageTool.DragTargetsMesh, t => t.Kind == "group" && t.Name == "支护");
                Assert.Contains(vm.MeshGroupNames, n => n == "支护");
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
    public void MainViewModel_Hooks_CatalogNames_For_Stage_Mesh_Groups()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var main = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs"));
        var svc = File.ReadAllText(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Modeling", "StageService.cs"));
        var mesh = File.ReadAllText(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Mesh", "MeshControlService.cs"));
        Assert.Contains("CatalogNames", mesh);
        Assert.Contains("MeshControlService.CatalogNames(p)", svc);
        Assert.Contains("MeshControlService.CatalogNames(Project)", main);
        Assert.Contains("StructService.Groups(p)", mesh.Substring(mesh.IndexOf("CatalogNames", StringComparison.Ordinal)));
    }
}
