using System.IO;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>统一选择工作流 + 荷载组：目标类型↔过滤器、已选择文案、适用/确定、荷载组默认。</summary>
public class UiBcSelectWorkflowTests
{
    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "MainWindow.xaml")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("repo");
    }

    static string Read(string relative)
    {
        var path = Path.Combine(FindRepoRoot(), relative);
        Assert.True(File.Exists(path), "missing " + path);
        return File.ReadAllText(path);
    }

    static ProjectData RectProject()
    {
        var p = new ProjectData();
        new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        p.Cases.Add(new LoadCaseModel { Id = 1, Name = "C1", Stage = 1 });
        TestMesh.SeedMinimal(p);
        return p;
    }

    static void Sta(Action a)
    {
        Exception? err = null;
        var th = new Thread(() => { try { a(); } catch (Exception ex) { err = ex; } });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void Strings_Have_Selected_Target_And_Load_Group_Default()
    {
        var zh = Read(Path.Combine("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"));
        Assert.Contains("Bound.SelectTarget.Selected", zh);
        Assert.Contains("Load.SelectTarget.Selected", zh);
        Assert.Contains("已选择 {0} 个目标", zh);
        Assert.Contains("Load.Group.Default", zh);
        Assert.Contains("荷载组-1", zh);
    }

    [Fact]
    public void OpenBcDialog_Does_Not_Enter_Pick_Or_Change_Filter()
    {
        Sta(() =>
        {
            var vm = new MainViewModel { Headless = true, Project = RectProject() };
            vm.Drawing.SelectionFilter = SelectionFilterKind.Face;
            // 开窗前已有视口选中，须自动取消
            vm.Drawing.Selection.Add(vm.Project!.Edges[0].Id);
            vm.Drawing.SelectedPoints.Add(vm.Project.Points[0].Id);
            string? shown = null;
            vm.ShowWindow = n => shown = n;
            vm.OpenBcDialogCommand.Execute("constraint");
            Assert.Equal("boundary", shown);
            Assert.False(vm.IsTargetPickArmed);
            // 开窗恢复全部几何、取消已选，且不武装拾取
            Assert.Equal(SelectionFilterKind.All, vm.Drawing.SelectionFilter);
            Assert.Empty(vm.Drawing.Selection);
            Assert.Empty(vm.Drawing.SelectedPoints);
            vm.OpenBcDialogCommand.Execute("disp");
            Assert.Equal("bound-disp", shown);
            Assert.False(vm.IsTargetPickArmed);
            Assert.Equal(SelectionFilterKind.All, vm.Drawing.SelectionFilter);
            vm.OpenBcDialogCommand.Execute("nodal_head");
            Assert.Equal("bound-nodal-head", shown);
            Assert.False(vm.IsTargetPickArmed);
            vm.OpenBcDialogCommand.Execute("seepage_face");
            Assert.Equal("bound-seepage-face", shown);
            Assert.False(vm.IsTargetPickArmed);
            Assert.Equal(SelectionFilterKind.All, vm.Drawing.SelectionFilter);
        });
    }

    [Fact]
    public void BoundPickTarget_Arms_Pick_And_Sets_Filter()
    {
        Sta(() =>
        {
            var vm = new MainViewModel { Headless = true, Project = RectProject() };
            vm.ShowWindow = _ => { };
            vm.OpenBcDialogCommand.Execute("constraint");
            Assert.False(vm.IsTargetPickArmed);
            Assert.Equal(SelectionFilterKind.All, vm.Drawing.SelectionFilter);
            vm.BoundTargetKind = "line";
            vm.BoundPickTargetCommand.Execute(null);
            Assert.True(vm.IsTargetPickArmed);
            Assert.Equal(SelectionFilterKind.Line, vm.Drawing.SelectionFilter);
            vm.EndPick();
            Assert.False(vm.IsTargetPickArmed);
            vm.BoundTargetKind = "vertex";
            vm.BoundPickTargetCommand.Execute(null);
            Assert.True(vm.IsTargetPickArmed);
            Assert.Equal(SelectionFilterKind.Point, vm.Drawing.SelectionFilter);
            vm.EndPick();
            vm.BoundTargetKind = "node";
            vm.BoundPickTargetCommand.Execute(null);
            Assert.True(vm.IsTargetPickArmed);
            Assert.Equal(SelectionFilterKind.Box, vm.Drawing.SelectionFilter);
        });
    }

    [Fact]
    public void BoundTargetKind_Does_Not_Sync_Filter_Until_Pick_Armed()
    {
        Sta(() =>
        {
            var vm = new MainViewModel { Headless = true, Project = RectProject() };
            string? shown = null;
            vm.ShowWindow = n => shown = n;
            vm.OpenBcDialogCommand.Execute("constraint");
            Assert.Equal("boundary", shown);
            // 未武装「选择目标」：改目标类型不动过滤器，保持 All
            Assert.Equal(SelectionFilterKind.All, vm.Drawing.SelectionFilter);
            vm.BoundTargetKind = "vertex";
            Assert.Equal(SelectionFilterKind.All, vm.Drawing.SelectionFilter);
            vm.BoundTargetKind = "line";
            Assert.Equal(SelectionFilterKind.All, vm.Drawing.SelectionFilter);
            Assert.False(vm.IsTargetPickArmed); // 点类型只改类型，不武装拾取
            // 武装后再改类型才跟着切过滤器
            vm.BoundPickTargetCommand.Execute(null);
            Assert.Equal(SelectionFilterKind.Line, vm.Drawing.SelectionFilter);
            vm.BoundTargetKind = "vertex";
            Assert.Equal(SelectionFilterKind.Point, vm.Drawing.SelectionFilter);
            vm.BoundTargetKind = "node";
            Assert.Equal(SelectionFilterKind.Box, vm.Drawing.SelectionFilter);
        });
    }

    [Fact]
    public void OpenLoadDialog_Does_Not_Enter_Pick_Or_Change_Filter()
    {
        Sta(() =>
        {
            var vm = new MainViewModel { Headless = true, Project = RectProject() };
            vm.Drawing.SelectionFilter = SelectionFilterKind.Face;
            vm.Drawing.Selection.Add(vm.Project!.Edges[0].Id);
            vm.Drawing.SelectedPoints.Add(vm.Project.Points[0].Id);
            string? shown = null;
            vm.ShowWindow = n => shown = n;
            vm.OpenLoadDialogCommand.Execute("point_force");
            Assert.Equal("load", shown);
            Assert.False(vm.IsTargetPickArmed);
            Assert.Equal(SelectionFilterKind.All, vm.Drawing.SelectionFilter);
            Assert.Empty(vm.Drawing.Selection);
            Assert.Empty(vm.Drawing.SelectedPoints);
        });
    }

    [Fact]
    public void OpenLoadDialog_EdgePressure_Clears_Selection_And_Pick_Sets_Line_Filter()
    {
        Sta(() =>
        {
            var vm = new MainViewModel { Headless = true, Project = RectProject() };
            vm.Drawing.Selection.Add(vm.Project!.Edges[0].Id);
            vm.ShowWindow = _ => { };
            vm.OpenLoadDialogCommand.Execute("edge_pressure");
            Assert.False(vm.IsTargetPickArmed);
            Assert.Empty(vm.Drawing.Selection);
            Assert.Equal(SelectionFilterKind.All, vm.Drawing.SelectionFilter);
            vm.LoadPickTargetCommand.Execute(null);
            Assert.True(vm.IsTargetPickArmed);
            Assert.Equal(SelectionFilterKind.Line, vm.Drawing.SelectionFilter);
        });
    }

    [Fact]
    public void OpenBcDialog_Clears_Prior_Selection_All_Modes()
    {
        Sta(() =>
        {
            var vm = new MainViewModel { Headless = true, Project = RectProject() };
            vm.ShowWindow = _ => { };
            foreach (var mode in new[] { "constraint", "disp", "nodal_head", "seepage_face" })
            {
                vm.Drawing.Selection.Add(vm.Project!.Edges[0].Id);
                vm.Drawing.SelectedPoints.Add(vm.Project.Points[0].Id);
                vm.OpenBcDialogCommand.Execute(mode);
                Assert.False(vm.IsTargetPickArmed);
                Assert.Empty(vm.Drawing.Selection);
                Assert.Empty(vm.Drawing.SelectedPoints);
                Assert.Equal(SelectionFilterKind.All, vm.Drawing.SelectionFilter);
                vm.EndPick();
            }
        });
    }

    [Fact]
    public void LoadPickTarget_Arms_Pick_And_Sets_Filter()
    {
        Sta(() =>
        {
            var vm = new MainViewModel { Headless = true, Project = RectProject() };
            vm.ShowWindow = _ => { };
            // 线压：仅 line 目标
            vm.OpenLoadDialogCommand.Execute("edge_pressure");
            Assert.False(vm.IsTargetPickArmed);
            vm.LoadPickTargetCommand.Execute(null);
            Assert.True(vm.IsTargetPickArmed);
            Assert.Equal(SelectionFilterKind.Line, vm.Drawing.SelectionFilter);
            vm.EndPick();
            // 点力：vertex / node
            vm.OpenLoadDialogCommand.Execute("point_force");
            Assert.False(vm.IsTargetPickArmed);
            vm.LoadTargetKind = "vertex";
            vm.LoadPickTargetCommand.Execute(null);
            Assert.True(vm.IsTargetPickArmed);
            Assert.Equal(SelectionFilterKind.Point, vm.Drawing.SelectionFilter);
            vm.EndPick();
            vm.LoadTargetKind = "node";
            vm.LoadPickTargetCommand.Execute(null);
            Assert.True(vm.IsTargetPickArmed);
            Assert.Equal(SelectionFilterKind.Box, vm.Drawing.SelectionFilter);
        });
    }

    [Fact]
    public void LoadTargetKind_Does_Not_Sync_Filter_Until_Pick_Armed()
    {
        Sta(() =>
        {
            var vm = new MainViewModel { Headless = true, Project = RectProject() };
            string? shown = null;
            vm.ShowWindow = n => shown = n;
            vm.OpenLoadDialogCommand.Execute("point_force");
            Assert.Equal("load", shown);
            // 未武装「选择目标」：改目标类型不动过滤器，保持 All
            Assert.Equal(SelectionFilterKind.All, vm.Drawing.SelectionFilter);
            vm.LoadTargetKind = "node";
            Assert.Equal(SelectionFilterKind.All, vm.Drawing.SelectionFilter);
            vm.LoadTargetKind = "vertex";
            Assert.Equal(SelectionFilterKind.All, vm.Drawing.SelectionFilter);
            Assert.False(vm.IsTargetPickArmed);
            // 武装后再改类型才跟着切过滤器
            vm.LoadPickTargetCommand.Execute(null);
            Assert.Equal(SelectionFilterKind.Point, vm.Drawing.SelectionFilter);
            vm.LoadTargetKind = "node";
            Assert.Equal(SelectionFilterKind.Box, vm.Drawing.SelectionFilter);
        });
    }

    [Fact]
    public void BoundSelectTargetText_Shows_Selected_Count_Only_When_Armed()
    {
        Sta(() =>
        {
            Loc.Initialize();
            Loc.SetCulture("zh-CN");
            var vm = new MainViewModel { Headless = true, Project = RectProject() };
            vm.ShowWindow = _ => { };
            vm.OpenBcDialogCommand.Execute("constraint");
            vm.BoundTargetKind = "line";
            // 未武装：即使视口已有选中也仍是「选择目标」
            vm.Drawing.Selection.Add(vm.Project!.Edges[0].Id);
            vm.RefreshSelectTargetLabels();
            Assert.Equal(Loc.Get("Bound.SelectTarget"), vm.BoundSelectTargetText);
            // 武装后选中才变成「已选择 x 个目标」
            vm.BoundPickTargetCommand.Execute(null);
            vm.Drawing.Selection.Add(vm.Project.Edges[1].Id);
            vm.RefreshSelectTargetLabels();
            Assert.Contains("1", vm.BoundSelectTargetText);
            Assert.Contains("已选择", vm.BoundSelectTargetText);
        });
    }

    [Fact]
    public void ConfirmBoundary_Raises_Close_After_Apply_ApplyEdits_Does_Not()
    {
        Sta(() =>
        {
            var vm = new MainViewModel { Headless = true, Project = RectProject() };
            vm.ShowWindow = _ => { };
            vm.OpenBcDialogCommand.Execute("constraint");
            int closes = 0;
            vm.BoundaryCloseRequested += () => closes++;
            vm.ApplyEditsCommand.Execute(null);
            Assert.Equal(0, closes);
            vm.ConfirmBoundaryCommand.Execute(null);
            Assert.Equal(1, closes);
        });
    }

    [Fact]
    public void ConfirmLoad_Raises_Close_Apply_Does_Not()
    {
        Sta(() =>
        {
            var vm = new MainViewModel { Headless = true, Project = RectProject() };
            vm.ShowWindow = _ => { };
            vm.OpenLoadDialogCommand.Execute("point_force");
            int closes = 0;
            vm.LoadCloseRequested += () => closes++;
            vm.ApplyEditsCommand.Execute(null);
            Assert.Equal(0, closes);
            vm.ConfirmLoadCommand.Execute(null);
            Assert.Equal(1, closes);
        });
    }

    [Fact]
    public void LoadGroups_Default_Assign_And_Names()
    {
        var p = RectProject();
        p.Loads.Add(new LoadModel { Id = 1, Name = "F1", Type = "point_force", Target = "P1", Group = "" });
        Assert.Equal(1, LoadGroups.EnsureAssigned(p));
        Assert.Equal(LoadGroups.Default, p.Loads[0].Group);
        Assert.Contains(LoadGroups.Default, LoadGroups.Names(p));
    }

    [Fact]
    public void OpenBcDialog_Four_Modes_Open_Distinct_Tool_Keys()
    {
        Sta(() =>
        {
            var vm = new MainViewModel { Headless = true, Project = RectProject() };
            string? shown = null;
            vm.ShowWindow = n => shown = n;
            vm.OpenBcDialogCommand.Execute("constraint");
            Assert.Equal("boundary", shown);
            vm.OpenBcDialogCommand.Execute("disp");
            Assert.Equal("bound-disp", shown);
            vm.OpenBcDialogCommand.Execute("nodal_head");
            Assert.Equal("bound-nodal-head", shown);
            vm.OpenBcDialogCommand.Execute("seepage_face");
            Assert.Equal("bound-seepage-face", shown);
        });
    }

    [Fact]
    public void New_Constraint_Seepage_Load_Use_Default_Group_Even_If_Dropdown_Has_Earlier_Name()
    {
        Sta(() =>
        {
            var p = RectProject();
            // 库里已有排在默认组名之前的组名（Ordinal 排序 "A组" < "边界组-1"）
            var seededC = new ConstraintModel { Id = 90, Name = "old", Target = "E1", Type = "fixed", Group = "A-约束组" };
            var seededS = new SeepageBcModel { Id = 90, Name = "oldH", Kind = "nodal_head", Target = "E1", Value = 1, Group = "A-渗流组" };
            var seededL = new LoadModel { Id = 90, Name = "oldQ", Type = "edge_pressure", Target = "E1", Group = "A-荷载组" };
            p.Constraints.Add(seededC);
            p.SeepageBcs.Add(seededS);
            p.Loads.Add(seededL);
            var vm = new MainViewModel { Headless = true, Project = p };
            // 界面集合与工程同步（SyncBack 会用界面集合覆盖 Project）
            vm.Constraints.Add(seededC);
            vm.SeepageBcs.Add(seededS);
            vm.Loads.Add(seededL);
            typeof(MainViewModel).GetMethod("RefreshLists", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(vm, null);
            vm.ShowWindow = _ => { };

            // 脚本/测试用的「添加即提交」命令：组名必须是 Default
            vm.AddBoundaryCommand.Execute("fixed");
            Assert.Equal(BoundGroups.Default, vm.SelectedConstraint!.Group);
            vm.AddSeepageBcCommand.Execute("nodal_head");
            Assert.Equal(SeepageGroups.Default, vm.SelectedSeepageBc!.Group);
            vm.AddLoadCommand.Execute("edge_pressure");
            Assert.Equal(LoadGroups.Default, vm.SelectedLoad!.Group);
            vm.AddGravityCommand.Execute(null);
            Assert.Equal(LoadGroups.Default, vm.Loads.First(l => l.Type == "gravity").Group);

            // 对话框新建的草稿同样落在 Default，而不是下拉第一项
            Assert.Contains("A-约束组", vm.ConstraintGroupNames);
            Assert.Equal("A-约束组", vm.ConstraintGroupNames[0]);
            vm.OpenBcDialogCommand.Execute("constraint");
            Assert.Equal(BoundGroups.Default, vm.SelectedConstraint!.Group);
            vm.OpenBcDialogCommand.Execute("nodal_head");
            Assert.Equal(SeepageGroups.Default, vm.SelectedSeepageBc!.Group);
            vm.OpenLoadDialogCommand.Execute("point_moment");
            Assert.Equal(LoadGroups.Default, vm.SelectedLoad!.Group);
        });
    }

    [Fact]
    public void Disk_Close_Discards_Session_For_Matching_Tool_Key_Only()
    {
        Sta(() =>
        {
            var p = RectProject();
            var applied = new ConstraintModel { Id = 5, Name = "applied", Target = "E1", Type = "fixed", Group = "g0" };
            p.Constraints.Add(applied);
            var vm = new MainViewModel { Headless = true, Project = p };
            vm.Constraints.Add(applied);
            vm.ShowWindow = _ => { };

            // 开约束窗：只建草稿
            vm.OpenBcDialogCommand.Execute("constraint");
            Assert.Single(vm.Constraints);
            vm.SelectedConstraint!.Name = "draft";
            Assert.NotEqual(5, vm.SelectedConstraint.Id);
            // 关窗（点 X）：丢弃工作副本，已入库那条仍在（新建草稿没有可指回的已入库行 → 空）
            vm.DiscardDialogSessionOnClose("boundary");
            Assert.Single(vm.Constraints);
            Assert.Equal("applied", vm.Constraints[0].Name);
            Assert.Null(vm.SelectedConstraint);
            Assert.False(vm.IsTargetPickArmed);

            // 工具键对不上（刚换了窗）：不能动新会话
            vm.OpenBcDialogCommand.Execute("disp");
            var draftId = vm.SelectedConstraint!.Id;
            vm.DiscardDialogSessionOnClose("boundary");
            Assert.Equal(draftId, vm.SelectedConstraint?.Id);
            Assert.Equal("disp", vm.SelectedConstraint?.Type);

            // 树上双击固定约束进约束窗。关掉别的边界键不动会话；关掉 boundary 才丢弃。
            vm.EditNodeCommand.Execute(new TreeNodeViewModel("c", "constraint", applied));
            Assert.NotSame(applied, vm.SelectedConstraint);
            vm.SelectedConstraint!.Ux = 7.0;
            vm.DiscardDialogSessionOnClose("bound-line-spring");
            Assert.Equal(7.0, vm.SelectedConstraint?.Ux);
            vm.DiscardDialogSessionOnClose("boundary");
            Assert.Equal(5, vm.SelectedConstraint?.Id);
            Assert.Same(applied, vm.SelectedConstraint);
            Assert.Null(applied.Ux);
        });
    }

    [Fact]
    public void Edit_Existing_Constraint_Clones_Row_And_Keeps_Applied_On_Cancel()
    {
        Sta(() =>
        {
            var p = RectProject();
            var applied = new ConstraintModel { Id = 5, Name = "applied", Target = "E1", Type = "fixed", Group = "g0", Ux = 1.0 };
            p.Constraints.Add(applied);
            var vm = new MainViewModel { Headless = true, Project = p };
            vm.Constraints.Add(applied);
            vm.ShowWindow = _ => { };
            vm.Drawing.SelectionFilter = SelectionFilterKind.Face;
            vm.Drawing.Selection.Add(p.Edges[0].Id);

            vm.EditNodeCommand.Execute(new TreeNodeViewModel("c", "constraint", applied));
            // 克隆编辑：集合里的对象未被改写，拾取解除、过滤器回 All
            Assert.Same(applied, vm.Constraints[0]);
            Assert.NotSame(applied, vm.SelectedConstraint);
            Assert.Equal(5, vm.SelectedConstraint!.Id);
            Assert.False(vm.IsTargetPickArmed);
            Assert.Equal(SelectionFilterKind.All, vm.Drawing.SelectionFilter);
            Assert.Empty(vm.Drawing.Selection);
            vm.SelectedConstraint.Ux = 9.0;
            vm.CancelBoundaryCommand.Execute(null);
            Assert.Equal(1.0, vm.Constraints[0].Ux);
            Assert.Equal(1.0, vm.SelectedConstraint?.Ux);
        });
    }

    [Fact]
    public void Dialog_Open_Does_Not_Change_Project_Row_Count_And_Cancel_Keeps_Applied_Values()
    {
        Sta(() =>
        {
            var p = RectProject();
            var vm = new MainViewModel { Headless = true, Project = p };
            vm.ShowWindow = _ => { };
            int n0 = p.Constraints.Count;

            // 开窗后 Project 条数不变（草稿不进 Constraints/Project）
            vm.OpenBcDialogCommand.Execute("constraint");
            Assert.Equal(n0, p.Constraints.Count);
            Assert.Equal(n0, vm.Constraints.Count);
            Assert.NotNull(vm.SelectedConstraint);

            // 改数字后「取消」：从未适用 → 条数不变，草稿丢弃
            vm.SelectedConstraint!.Ux = 1.5;
            vm.CancelBoundaryCommand.Execute(null);
            Assert.Equal(n0, p.Constraints.Count);
            Assert.Equal(n0, vm.Constraints.Count);

            // 适用一次后改数字再取消：已适用的值还在
            vm.OpenBcDialogCommand.Execute("constraint");
            vm.SelectedConstraint!.Name = "bc_keep";
            vm.SelectedConstraint.Ux = 2.5;
            vm.ApplyEditsCommand.Execute(null);
            Assert.Equal(n0 + 1, vm.Constraints.Count);
            Assert.Contains(vm.Constraints, c => c.Name == "bc_keep" && c.Ux == 2.5);
            vm.SelectedConstraint!.Ux = 99.0;
            vm.CancelBoundaryCommand.Execute(null);
            Assert.Equal(n0 + 1, vm.Constraints.Count);
            Assert.Contains(vm.Constraints, c => c.Name == "bc_keep" && c.Ux == 2.5);
        });
    }

    [Fact]
    public void Load_Dialog_Open_Cancel_Keeps_Applied_Values()
    {
        Sta(() =>
        {
            var p = RectProject();
            var vm = new MainViewModel { Headless = true, Project = p };
            vm.ShowWindow = _ => { };
            int n0 = p.Loads.Count;

            vm.OpenLoadDialogCommand.Execute("point_force");
            Assert.Equal(n0, p.Loads.Count);
            Assert.Equal(n0, vm.Loads.Count);

            vm.SelectedLoad!.Fy = -1234;
            vm.ApplyEditsCommand.Execute(null);
            Assert.Equal(n0 + 1, vm.Loads.Count);
            Assert.Contains(vm.Loads, l => l.Type == "point_force" && l.Fy == -1234);

            vm.SelectedLoad!.Fy = -9999;
            vm.CancelLoadCommand.Execute(null);
            Assert.Equal(n0 + 1, vm.Loads.Count);
            Assert.Contains(vm.Loads, l => l.Type == "point_force" && l.Fy == -1234);
        });
    }

    [Fact]
    public void Apply_Clears_Viewport_Selection_Filter_Back_To_All_And_Disarms_Pick()
    {
        Sta(() =>
        {
            var vm = new MainViewModel { Headless = true, Project = RectProject() };
            vm.ShowWindow = _ => { };
            vm.OpenBcDialogCommand.Execute("constraint");
            vm.BoundTargetKind = "line";
            vm.BoundPickTargetCommand.Execute(null);
            vm.Drawing.Selection.Add(vm.Project!.Edges[0].Id);
            Assert.True(vm.IsTargetPickArmed);
            vm.ApplyEditsCommand.Execute(null);
            Assert.False(vm.IsTargetPickArmed);
            Assert.Equal(SelectionFilterKind.All, vm.Drawing.SelectionFilter);
            Assert.Empty(vm.Drawing.Selection);
            Assert.Equal(Loc.Get("Bound.SelectTarget"), vm.BoundSelectTargetText);
            // 已写入工程，且再选必须重新点「选择目标」
            vm.RefreshSelectTargetLabels();
            Assert.Equal(Loc.Get("Bound.SelectTarget"), vm.BoundSelectTargetText);
        });
    }
}
