using System.IO;
using System.Text.RegularExpressions;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>边界约束窗：高级/自动、类型三选一、目标类型、边界组进分析树与适用同步。</summary>

public class UiBoundaryConstraintTests
{
    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "BoundaryWindow.xaml")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Geo2D repo root not found from " + AppContext.BaseDirectory);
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
        TestMesh.SeedMinimal(p);
        return p;
    }
    [Fact]
    public void BoundaryWindow_Has_Advanced_Auto_Tabs_Only()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "BoundaryWindow.xaml"));
        Assert.DoesNotContain("Bound.Tab.Basic", xaml);
        Assert.Contains("Bound.Tab.Advanced", xaml);
        Assert.Contains("Bound.Tab.Auto", xaml);
        Assert.Contains("ConstraintTypeChoices", xaml);
        Assert.Contains("BoundConstraintType", xaml);
        Assert.Contains("Bound.TargetKind", xaml);
        Assert.Contains("BoundTargetKindChoices", xaml);
        Assert.Contains("ConstraintGroupNames", xaml);
        Assert.Contains("Bound.Group", xaml);
        Assert.Contains("Bound.Dof", xaml);
        Assert.DoesNotContain("Bound.Symmetry", xaml);
        Assert.DoesNotContain("BoundSymXy", xaml);
        Assert.DoesNotContain("BoundManageGroupCommand", xaml);
        Assert.Contains("Bound.SelectTarget", xaml);
        Assert.Contains("BoundPickTargetCommand", xaml);
        Assert.Contains("ConfirmBoundaryCommand", xaml);
        Assert.Contains("CancelBoundaryCommand", xaml);
        Assert.Contains("Bound.Apply", xaml);
        Assert.Contains("ApplyEditsCommand", xaml);
        Assert.Contains("Width=\"380\"", xaml);
        Assert.DoesNotContain("ItemsSource=\"{Binding Constraints}\"", xaml);
        Assert.DoesNotContain("DynamicResource Bound.Add}", xaml);
    }
    [Fact]
    public void Strings_Bound_Dialog_Keys_In_Both_Cultures()
    {
        foreach (var file in new[]
                 {
                     Path.Combine("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"),
                     Path.Combine("src", "Geo2D.App", "Resources", "Strings.en-US.xaml"),
                 })
        {
            var txt = Read(file);
            foreach (var key in new[]
                     {
                         "Bound.Tab.Advanced", "Bound.Tab.Auto", "Bound.TargetKind",
                         "Bound.TargetKind.Vertex", "Bound.TargetKind.Node", "Bound.TargetKind.Line",
                         "Bound.Group", "Bound.Group.Tip", "Tree.Ungrouped",
                         "Bound.Dof", "Bound.SelectTarget", "Bound.Apply", "Bound.DefaultName",
                         "Bound.Type.Fixed", "Bound.Type.Hinge", "Bound.Type.NoRot", "Bound.Auto.Hint"
                     })
                Assert.Contains($"x:Key=\"{key}\"", txt);
        }
        var zh = Read(Path.Combine("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"));
        Assert.Contains(">高级<", zh);
        Assert.Contains(">自动<", zh);
        Assert.Contains(">顶点<", zh);
        Assert.Contains(">节点<", zh);
        Assert.Contains(">线<", zh);
        Assert.Contains(">自由度<", zh);
        Assert.Contains(">固定<", zh);
        Assert.Contains(">铰接<", zh);
        Assert.Contains(">无转动<", zh);
        Assert.Contains("底边约束 xy", zh);
        Assert.Contains("左右边仅约束 x", zh);
        Assert.Contains("x:Key=\"Bound.Tab.Auto\"", zh);
    }
    [Fact]
    public void TargetKind_Maps_Vertex_Node_Line()
    {
        Assert.Equal("vertex", BoundaryLoadService.InferTargetKind("P3"));
        Assert.Equal("node", BoundaryLoadService.InferTargetKind("BOX"));
        Assert.Equal("line", BoundaryLoadService.InferTargetKind("E2"));
        var p = RectProject();
        Assert.All(BoundaryLoadService.TargetsForKind(p, "vertex"), t => Assert.StartsWith("P", t));
        Assert.Equal(new[] { "BOX" }, BoundaryLoadService.TargetsForKind(p, "node"));
        Assert.All(BoundaryLoadService.TargetsForKind(p, "line"), t => Assert.StartsWith("E", t));
    }
    [Fact]
    public void ApplyEdits_Persists_Group_And_Tree_Shows_BoundGroups()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = RectProject();
                p.Constraints.Add(new ConstraintModel
                {
                    Id = 1, Name = "base", Target = $"E{p.Edges[0].Id}", Type = "fixed", Group = "bc_base"
                });
                p.Constraints.Add(new ConstraintModel
                {
                    Id = 2, Name = "side", Target = $"E{p.Edges[1].Id}", Type = "fix_ux", Group = "bc_side"
                });
                p.Constraints.Add(new ConstraintModel
                {
                    Id = 3, Name = "loose", Target = $"P{p.Points[0].Id}", Type = "fixed"
                });
                var dir = Path.Combine(Path.GetTempPath(), "geo2d_bc_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                var dbSvc = new ProjectDbService();
                var seeded = dbSvc.CreateNew(dir);
                seeded.Points = p.Points;
                seeded.Edges = p.Edges;
                seeded.Constraints = p.Constraints;
                dbSvc.Save(seeded);
                var loaded = dbSvc.Load(seeded.DbPath);
                Assert.Equal("bc_base", loaded.Constraints.First(c => c.Name == "base").Group);
                Assert.Equal("bc_side", loaded.Constraints.First(c => c.Name == "side").Group);
                Assert.True(string.IsNullOrEmpty(loaded.Constraints.First(c => c.Name == "loose").Group));
                var vm = new MainViewModel { Headless = true, Project = loaded };
                foreach (var c in loaded.Constraints) vm.Constraints.Add(c);
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                vm.ApplyEditsCommand.Execute(null);
                Assert.Contains(vm.ConstraintGroupNames, n => n == "bc_base");
                Assert.Contains(vm.ConstraintGroupNames, n => n == "bc_side");
                var root = vm.TreeRoots.FirstOrDefault(r => r.Category == "constraint");
                Assert.NotNull(root);
                Assert.Contains(root!.Children, n => n.Payload as string == "bc_base");
                Assert.Contains(root.Children, n => n.Payload as string == "bc_side");
                Assert.Equal(BoundGroups.Default, loaded.Constraints.First(c => c.Name == "loose").Group);
                Assert.Contains(root.Children, n => n.Payload as string == BoundGroups.Default
                    && n.ShowVisibilityCheck
                    && n.Children.Any(ch => ch.Payload is ConstraintModel cm && cm.Name == "loose"));
                vm.SelectedConstraint = vm.Constraints.First(c => c.Name == "loose");
                Assert.Equal("vertex", vm.BoundTargetKind);
                vm.BoundTargetKind = "line";
                Assert.StartsWith("E", vm.SelectedConstraint!.Target);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }
    [Fact]
    public void AddBoundary_Uses_Current_TargetKind()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = RectProject();
                var vm = new MainViewModel { Headless = true, Project = p };
                vm.BoundTargetKind = "vertex";
                vm.AddBoundaryCommand.Execute(null);
                Assert.NotNull(vm.SelectedConstraint);
                Assert.StartsWith("P", vm.SelectedConstraint!.Target);
                vm.BoundTargetKind = "node";
                vm.AddBoundaryCommand.Execute(null);
                Assert.Equal("BOX", vm.SelectedConstraint!.Target);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }
    [Fact]
    public void Advanced_Shows_Only_2D_Dofs_TX_TY_No_3D_No_Symmetry()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "BoundaryWindow.xaml"));
        Assert.Contains("Content=\"TX\"", xaml);
        Assert.Contains("Content=\"TY\"", xaml);
        Assert.DoesNotContain("Content=\"TZ\"", xaml);
        Assert.DoesNotContain("Content=\"RX\"", xaml);
        Assert.DoesNotContain("Content=\"RY\"", xaml);
        Assert.DoesNotContain("Content=\"RZ\"", xaml);
        Assert.Contains("BoundDofTx", xaml);
        Assert.Contains("BoundDofTy", xaml);
        Assert.DoesNotContain("BoundSymXy", xaml);
        Assert.DoesNotContain("BoundSymYz", xaml);
        Assert.DoesNotContain("BoundSymZx", xaml);
        Assert.DoesNotContain("BoundAntiSymmetric", xaml);
        Assert.DoesNotContain("Content=\"XY\"", xaml);
        Assert.DoesNotContain("Content=\"YZ\"", xaml);
        Assert.DoesNotContain("Content=\"ZX\"", xaml);
    }
    [Fact]
    public void Advanced_Controls_Name_Target_Group_BottomBar_Present()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "BoundaryWindow.xaml"));
        Assert.Contains("Common.Name", xaml);
        Assert.Contains("Bound.SelectTarget", xaml);
        Assert.Contains("BoundPickTargetCommand", xaml);
        Assert.Contains("Bound.Group", xaml);
        Assert.Contains("ConstraintGroupNames", xaml);
        Assert.DoesNotContain("BoundManageGroupCommand", xaml);
        Assert.Contains("BoundFocusTreeCommand", xaml);
        Assert.Contains("DeleteBoundaryCommand", xaml);
        Assert.Contains("ConfirmBoundaryCommand", xaml);
        Assert.Contains("CancelBoundaryCommand", xaml);
        Assert.Contains("Bound.Apply", xaml);
        Assert.Contains("ApplyEditsCommand", xaml);
        Assert.Contains("IsDefault=\"True\"", xaml);
        Assert.Contains("AddFrameSupportsCommand", xaml);
        Assert.Contains("SelectedIndex=\"0\"", xaml);
    }
    [Fact]
    public void Dof_Checkboxes_And_Dialog_Types_Map_To_Constraint()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = RectProject();
                var vm = new MainViewModel { Headless = true, Project = p };
                vm.BoundTargetKind = "line";
                // 显式建 fixed（旧数据/脚本路径）；下拉显示归到铰接档，数据仍为 fixed
                vm.AddBoundaryCommand.Execute("fixed");
                Assert.NotNull(vm.SelectedConstraint);
                Assert.True(vm.ShowBoundDofs);
                Assert.True(vm.BoundDofTx);
                Assert.True(vm.BoundDofTy);
                Assert.Equal("fixed", vm.SelectedConstraint!.Type);
                Assert.Equal("hinge", vm.BoundConstraintType); // 下拉已无「固定」
                vm.BoundDofTy = false;
                Assert.Equal("fix_ux", vm.SelectedConstraint.Type);
                Assert.Equal("hinge", vm.BoundConstraintType);
                vm.BoundDofTx = false;
                vm.BoundDofTy = true;
                Assert.Equal("fix_uy", vm.SelectedConstraint.Type);
                vm.BoundDofTx = true;
                Assert.Equal("fixed", vm.SelectedConstraint.Type); // 恢复双 DOF 仍写回 fixed
                Assert.Equal("hinge", vm.BoundConstraintType);
                // 下拉回写 hinge 不静默改写旧 fixed
                vm.BoundConstraintType = "hinge";
                Assert.Equal("fixed", vm.SelectedConstraint.Type);
                Assert.Equal("hinge", vm.BoundConstraintType);
                // 经无转动再选铰接：显式改成 hinge
                vm.BoundConstraintType = "no_rot";
                Assert.Equal("no_rot", vm.SelectedConstraint.Type);
                Assert.False(vm.ShowBoundDofs);
                vm.BoundConstraintType = "hinge";
                Assert.Equal("hinge", vm.SelectedConstraint.Type);
                Assert.True(vm.BoundDofTx);
                Assert.True(vm.BoundDofTy);
                Assert.True(vm.ShowBoundDofs);
                vm.BoundDofTx = true;
                vm.BoundDofTy = true;
                Assert.Equal("hinge", vm.SelectedConstraint.Type);
                Assert.Equal(new[] { "hinge", "no_rot" },
                    BoundaryLoadService.ConstraintDialogTypes);
                Assert.DoesNotContain(vm.ConstraintTypeChoices, c => c.Id == "fixed");
                Assert.True(vm.SelectedConstraint.Name.StartsWith("约束-") || vm.SelectedConstraint.Name.StartsWith("Constraint-"),
                    vm.SelectedConstraint.Name);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }
    [Fact]
    public void Apply_Then_Undo_Restores_Constraint()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var dir = Path.Combine(Path.GetTempPath(), "geo2d_bc_undo_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                var vm = new MainViewModel { Headless = true };
                vm.CreateRectGravityProject(dir);
                if (vm.Project != null) TestMesh.SeedMinimal(vm.Project);
                Assert.NotNull(vm.Project);
                var n0 = vm.Constraints.Count;
                Assert.False(vm.Drawing.CanUndo);
                vm.OpenBcDialogCommand.Execute("constraint");
                Assert.NotNull(vm.SelectedConstraint);
                vm.SelectedConstraint!.Group = "g_adv";
                vm.BoundDofTx = true;
                vm.BoundDofTy = true;
                Assert.Equal("hinge", vm.SelectedConstraint.Type); // OpenBcDialog default hinge
                vm.ApplyEditsCommand.Execute(null);
                Assert.True(vm.Constraints.Count >= n0 + 1);
                Assert.True(vm.Drawing.CanUndo);
                vm.Drawing.UndoCommand.Execute(null);
                vm.Drawing.UndoCommand.Execute(null);
                Assert.True(vm.Drawing.CanRedo);
                Assert.Equal(n0, vm.Constraints.Count);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }
    [Fact]
    public void Confirm_And_Cancel_Commands_Exist_And_Cancel_Does_Not_Require_Apply()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = RectProject();
                var vm = new MainViewModel { Headless = true, Project = p };
                Assert.NotNull(vm.ConfirmBoundaryCommand);
                Assert.NotNull(vm.CancelBoundaryCommand);
                Assert.NotNull(vm.BoundPickTargetCommand);
                Assert.NotNull(vm.BoundFocusTreeCommand);
                vm.AddBoundaryCommand.Execute("fixed");
                var closed = false;
                vm.BoundaryCloseRequested += () => closed = true;
                vm.CancelBoundaryCommand.Execute(null);
                Assert.True(closed);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }
    [Fact]
    public void ApplyEdits_Writes_Constraint_And_Rebuilds_Tree_While_Dialog_Open()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = RectProject();
                var vm = new MainViewModel { Headless = true, Project = p };
                foreach (var c in p.Constraints) vm.Constraints.Add(c);
                vm.OpenBcDialogCommand.Execute("constraint");
                Assert.Equal("constraint", vm.BoundDialogMode);
                Assert.NotNull(vm.SelectedConstraint);
                var id = vm.SelectedConstraint!.Id;
                vm.SelectedConstraint.Name = "apply_sync";
                vm.SelectedConstraint.Group = "g_apply";
                vm.BoundConstraintType = "hinge";
                vm.BoundTargetKind = "line";
                vm.ApplyEditsCommand.Execute(null);
                Assert.Equal("constraint", vm.BoundDialogMode);
                Assert.Contains(vm.Project!.Constraints, c => c.Id == id && c.Name == "apply_sync" && c.Type == "hinge");
                Assert.Contains(vm.Constraints, c => c.Id == id && c.Name == "apply_sync");
                Assert.Equal(SideTreeLayers.Analysis, vm.SideTreeTabIndex);
                var root = vm.TreeRoots.FirstOrDefault(r => r.Category == "constraint");
                Assert.NotNull(root);
                Assert.Contains(root!.Children, n => n.Payload as string == "g_apply"
                    && n.Children.Any(ch => ch.Payload is ConstraintModel cm && cm.Id == id && cm.Type == "hinge"));
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }
    [Fact]
    public void DisplacementWindow_Has_No_ManageGroup_Ellipsis()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "DisplacementWindow.xaml"));
        Assert.DoesNotContain("BoundManageGroupCommand", xaml);
        Assert.Contains("ConstraintGroupNames", xaml);
    }
    [Fact]
    public void EnsureFrameSupports_Bottom_Fixed_Sides_FixUx()
    {
        var p = RectProject();
        var n = new BoundaryLoadService().EnsureFrameSupports(p);
        Assert.True(n >= 3);
        Assert.Contains(p.Constraints, c => c.Type == "fixed" && (c.Notes ?? "").Contains("frame-supports"));
        Assert.Contains(p.Constraints, c => c.Type == "fix_ux" && (c.Name ?? "").StartsWith("left_roller"));
        Assert.Contains(p.Constraints, c => c.Type == "fix_ux" && (c.Name ?? "").StartsWith("right_roller"));
        Assert.Equal(0, new BoundaryLoadService().EnsureFrameSupports(p));
    }
}
