using System.IO;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// ⑨ 边界页签全量可用性复核：8 按钮开窗、命令非空、页签/控件、Apply 进树、非模态、靠左；
/// 预应力无桁架/梁时不误开空窗。高级页仅 TX/TY（⑫ 已落地）。
/// </summary>
public class UiBoundaryTabAuditTests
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
        p.Cases.Add(new LoadCaseModel { Id = 1, Name = "C1", Stage = 1 });
        TestMesh.SeedMinimal(p);
        return p;
    }

    [Fact]
    public void MainWindow_BoundaryTab_Eight_Buttons_Bound_To_OpenDialogs()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "MainWindow.xaml"));
        var iTab = xaml.IndexOf("Tab.Boundary", StringComparison.Ordinal);
        var iAnalysis = xaml.IndexOf("Tab.Analysis", iTab, StringComparison.Ordinal);
        Assert.True(iTab >= 0 && iAnalysis > iTab);
        var body = xaml.Substring(iTab, iAnalysis - iTab);
        Assert.Contains("OpenBcDialogCommand", body);
        Assert.Contains("OpenLoadDialogCommand", body);
        Assert.DoesNotContain("OpenBoundaryPageCommand", body);
        foreach (var p in new[] { "constraint", "disp", "spring", "line_spring", "nodal_head", "seepage_face" })
            Assert.Contains($"CommandParameter=\"{p}\"", body);
        foreach (var p in new[]
                 {
                     "point_force", "point_moment",
                     "edge_pressure", "prestress", "gravity", "body"
                 })
            Assert.Contains($"CommandParameter=\"{p}\"", body);
        Assert.DoesNotContain("Command=\"{x:Null}\"", body);
        Assert.DoesNotContain("IsEnabled=\"False\"", body);
    }

    [Fact]
    public void ShowTool_Boundary_And_Load_Are_Modeless_And_Left_Placed()
    {
        var mw = Read(Path.Combine("src", "Geo2D.App", "Views", "MainWindow.xaml.cs"));
        Assert.Contains("\"boundary\" => new BoundaryWindow", mw);
        Assert.Contains("\"bound-disp\" => new DisplacementWindow", mw);
        Assert.Contains("\"bound-spring\" => new NodeSpringWindow", mw);
        Assert.Contains("\"bound-line-spring\" => new LineSpringWindow", mw);
        Assert.Contains("\"bound-nodal-head\" => new NodalHeadWindow", mw);
        Assert.Contains("\"bound-seepage-face\" => new SeepageFaceWindow", mw);
        Assert.Contains("\"load\" => new LoadWindow", mw);
        Assert.DoesNotContain("BoundaryConditionsWindow", mw);
        var iBound = mw.IndexOf("IsBoundToolKey(name)", StringComparison.Ordinal);
        var iRecent = mw.IndexOf("TryWindow", StringComparison.Ordinal);
        Assert.True(iBound >= 0 && iRecent > iBound);
        var iShowTool = mw.IndexOf("ShowTool(string name)", StringComparison.Ordinal);
        Assert.True(iShowTool >= 0);
        var iNext = mw.IndexOf("public Window? Tool", iShowTool, StringComparison.Ordinal);
        if (iNext < 0) iNext = mw.IndexOf("private bool? ShowNewProject", iShowTool, StringComparison.Ordinal);
        var body = mw.Substring(iShowTool, iNext - iShowTool);
        Assert.Contains("w.Show()", body);
        Assert.DoesNotContain("ShowDialog", body);
        Assert.Contains("IsBoundToolKey", mw);
        Assert.Contains("PlaceGeomLeft", mw);
        Assert.Contains("IsGeomSideTool", mw);
        var tools = Read(Path.Combine("src", "Geo2D.App", "ViewModels", "ToolViewModels.cs"));
        Assert.Contains("\"bound-spring\"", tools);
        Assert.Contains("\"bound-line-spring\"", tools);
        Assert.Contains("\"bound-seepage-face\"", tools);
    }

    [Fact]
    public void BoundaryWindow_Has_Advanced_Auto_Target_Apply_Delete()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "BoundaryWindow.xaml"));
        Assert.DoesNotContain("Bound.Tab.Basic", xaml);
        Assert.Contains("Bound.Tab.Advanced", xaml);
        Assert.Contains("Bound.Tab.Auto", xaml);
        Assert.Contains("ConstraintTypeChoices", xaml);
        Assert.Contains("BoundConstraintType", xaml);
        Assert.Contains("Bound.TargetKind", xaml);
        Assert.Contains("BoundPickTargetCommand", xaml);
        Assert.Contains("BoundSelectTargetText", xaml);
        Assert.Contains("ApplyEditsCommand", xaml);
        Assert.Contains("DeleteBoundaryCommand", xaml);
        Assert.Contains("BoundTypeEditable", xaml);
        Assert.DoesNotContain("BoundManageGroupCommand", xaml);
        Assert.DoesNotContain("Bound.Symmetry", xaml);
        // ux/uy 已迁至独立位移窗
        var dx = Read(Path.Combine("src", "Geo2D.App", "Views", "DisplacementWindow.xaml"));
        Assert.Contains("ux", dx);
        Assert.Contains("uy", dx);
        // 高级页 2D 自由度：TX/TY 可见；禁止 3D TZ/RX/RY/RZ
        Assert.Contains("Content=\"TX\"", xaml);
        Assert.Contains("Content=\"TY\"", xaml);
        Assert.DoesNotContain("Content=\"TZ\"", xaml);
        Assert.DoesNotContain("Content=\"RX\"", xaml);
        Assert.DoesNotContain("Content=\"RY\"", xaml);
        Assert.DoesNotContain("Content=\"RZ\"", xaml);
        Assert.DoesNotContain(">uz<", xaml);
        Assert.Contains("ConfirmBoundaryCommand", xaml);
        Assert.Contains("CancelBoundaryCommand", xaml);
        Assert.Contains("Bound.Apply", xaml);
    }

    [Fact]
    public void LoadWindow_Has_Basic_Values_Target_Apply_Delete_No_3D()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "LoadWindow.xaml"));
        Assert.Contains("Load.Tab.Basic", xaml);
        Assert.Contains("Load.Tab.Values", xaml);
        Assert.Contains("LoadTargetKindChoices", xaml);
        Assert.Contains("LoadPickTargetCommand", xaml);
        Assert.Contains("LoadSelectTargetText", xaml);
        Assert.Contains("ApplyEditsCommand", xaml);
        Assert.Contains("DeleteLoadCommand", xaml);
        Assert.Contains("LoadTypeEditable", xaml);
        foreach (var t in new[] { "point_force", "point_moment", "edge_pressure", "prestress", "gravity", "body" })
            Assert.Contains(t, xaml);
        Assert.DoesNotContain(">uz<", xaml);
        Assert.DoesNotContain(">Fz<", xaml);
        Assert.DoesNotContain(">Mx<", xaml);
        Assert.DoesNotContain(">My<", xaml);
    }

    [Fact]
    public void OpenBcDialog_Commands_NonNull_And_Modes_Open()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = RectProject();
                string? shown = null;
                var dir = Path.Combine(Path.GetTempPath(), "geo2d_bc_a_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                var db = new ProjectDbService();
                var seeded = db.CreateNew(dir);
                seeded.Points = p.Points; seeded.Edges = p.Edges; seeded.Cases = p.Cases;
                db.Save(seeded);
                var loaded = db.Load(seeded.DbPath);
                TestMesh.SeedMinimal(loaded);
                var vm = new MainViewModel { Headless = true, Project = loaded };
                foreach (var c in loaded.Cases) vm.Cases.Add(c);
                vm.ShowWindow = n => shown = n;

                Assert.NotNull(vm.OpenBcDialogCommand);
                Assert.NotNull(vm.OpenLoadDialogCommand);
                Assert.True(vm.OpenBcDialogCommand.CanExecute("constraint"));
                Assert.True(vm.OpenLoadDialogCommand.CanExecute("point_force"));

                shown = null;
                vm.OpenBcDialogCommand.Execute("constraint");
                Assert.Equal("boundary", shown);
                // 约束默认铰接（下拉已无「固定」）
                Assert.Equal("hinge", vm.SelectedConstraint!.Type);
                Assert.True(vm.BoundTypeEditable);

                shown = null;
                vm.OpenBcDialogCommand.Execute("disp");
                Assert.Equal("bound-disp", shown);
                Assert.Equal("disp", vm.SelectedConstraint!.Type);
                Assert.False(vm.BoundTypeEditable);

                shown = null;
                vm.OpenBcDialogCommand.Execute("nodal_head");
                Assert.Equal("bound-nodal-head", shown);
                Assert.Equal("nodal_head", vm.SelectedSeepageBc!.Kind);

                shown = null;
                vm.OpenBcDialogCommand.Execute("seepage_face");
                Assert.Equal("bound-seepage-face", shown);
                Assert.Equal("seepage_face", vm.SelectedSeepageBc!.Kind);

                shown = null;
                vm.OpenBcDialogCommand.Execute("spring");
                Assert.Equal("bound-spring", shown);
                Assert.Equal("spring", vm.SelectedConstraint!.Type);
                Assert.Equal(Loc.Get("Bound.NodeSpring.DefaultName", vm.Constraints.Count + 1), vm.SelectedConstraint.Name);

                shown = null;
                vm.OpenBcDialogCommand.Execute("line_spring");
                Assert.Equal("bound-line-spring", shown);
                Assert.Equal("line_spring", vm.SelectedConstraint!.Type);
                Assert.Equal(Loc.Get("Bound.LineSpring.DefaultName", vm.Constraints.Count + 1), vm.SelectedConstraint.Name);
                Assert.Equal(new[] { "line" }, vm.PageTargetKindChoices.Select(c => c.Id).ToArray());
                Assert.Equal(Loc.Get("Bound.TargetKind.Line"), vm.PageTargetKindChoices[0].Label);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void OpenLoadDialog_All_Six_Types_Open_And_Lock_Type()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = RectProject();
                p.StructTemplates.Add(new StructTemplate
                {
                    Id = 1, Name = "beam1", Type = "beam", Element = "beam", E = 2e11, A = 0.01, I = 1e-4
                });
                p.StructMembers.Add(new StructMember { Id = 1, Name = "B1", TemplateId = 1, EdgesJson = "[]" });

                string? shown = null;
                var dir = Path.Combine(Path.GetTempPath(), "geo2d_ld_a_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                var db = new ProjectDbService();
                var seeded = db.CreateNew(dir);
                seeded.Points = p.Points; seeded.Edges = p.Edges; seeded.Cases = p.Cases;
                seeded.StructTemplates = p.StructTemplates; seeded.StructMembers = p.StructMembers;
                db.Save(seeded);
                var loaded = db.Load(seeded.DbPath);
                TestMesh.SeedMinimal(loaded);
                var vm = new MainViewModel { Headless = true, Project = loaded };
                foreach (var c in loaded.Cases) vm.Cases.Add(c);
                foreach (var t in loaded.StructTemplates) vm.StructTemplates.Add(t);
                vm.ShowWindow = n => shown = n;

                foreach (var (param, expectType) in new[]
                         {
                             ("point_force", "point_force"),
                             ("point_moment", "point_moment"),
                             ("edge_pressure", "edge_pressure"),
                             ("prestress", "prestress"),
                             ("gravity", "gravity"),
                             ("body", "body"),
                         })
                {
                    shown = null;
                    vm.OpenLoadDialogCommand.Execute(param);
                    Assert.Equal("load", shown);
                    Assert.NotNull(vm.SelectedLoad);
                    Assert.Equal(expectType, vm.SelectedLoad!.Type);
                    Assert.False(vm.LoadTypeEditable);
                    Assert.Equal(param, vm.LoadDialogMode);
                }
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void OpenLoadDialog_Prestress_Without_Members_Does_Not_Show()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = RectProject();
                string? shown = null;
                var dir = Path.Combine(Path.GetTempPath(), "geo2d_ps_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                var db = new ProjectDbService();
                var seeded = db.CreateNew(dir);
                seeded.Points = p.Points; seeded.Edges = p.Edges; seeded.Cases = p.Cases;
                db.Save(seeded);
                var loaded = db.Load(seeded.DbPath);
                TestMesh.SeedMinimal(loaded);
                var vm = new MainViewModel { Headless = true, Project = loaded };
                foreach (var c in loaded.Cases) vm.Cases.Add(c);
                vm.ShowWindow = n => shown = n;

                var opened = false;
                vm.ShowWindow = n => { opened = true; shown = n; };
                shown = null;
                vm.OpenLoadDialogCommand.Execute("prestress");
                Assert.False(opened);
                Assert.Null(shown);
                Assert.Null(vm.LoadDialogMode);
                Assert.Null(vm.SelectedLoad);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void OpenDialogs_Apply_Puts_Constraint_And_Load_Groups_In_Tree()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = RectProject();
                string? shown = null;
                var dir = Path.Combine(Path.GetTempPath(), "geo2d_tree_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                var db = new ProjectDbService();
                var seeded = db.CreateNew(dir);
                seeded.Points = p.Points; seeded.Edges = p.Edges; seeded.Cases = p.Cases;
                db.Save(seeded);
                var loaded = db.Load(seeded.DbPath);
                TestMesh.SeedMinimal(loaded);
                var vm = new MainViewModel { Headless = true, Project = loaded };
                foreach (var c in loaded.Cases) vm.Cases.Add(c);
                vm.ShowWindow = n => shown = n;

                vm.OpenBcDialogCommand.Execute("constraint");
                vm.SelectedConstraint!.Group = "g_bc_audit";
                vm.SelectedConstraint.Target = $"E{loaded.Edges[0].Id}";
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                vm.ApplyEditsCommand.Execute(null);
                var bcRoot = vm.TreeRoots.FirstOrDefault(r => r.Category == "constraint");
                Assert.NotNull(bcRoot);
                Assert.Contains(bcRoot!.Children, n => n.Payload as string == "g_bc_audit");

                vm.OpenLoadDialogCommand.Execute("body");
                vm.SelectedLoad!.Group = "g_ld_audit";
                vm.ApplyEditsCommand.Execute(null);
                var ldRoot = vm.TreeRoots.FirstOrDefault(r =>
                    r.Category == "load" && r.Children.Any(ch => ch.Payload is string));
                Assert.NotNull(ldRoot);
                Assert.Contains(ldRoot!.Children, n => n.Payload as string == "g_ld_audit");
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }


    [Fact]
    public void DisplacementWindow_Units_NoCase_NoCornerButtons()
    {
        var dx = Read(Path.Combine("src", "Geo2D.App", "Views", "DisplacementWindow.xaml"));
        Assert.Contains("BoundDispLengthUnit", dx);
        Assert.Contains("NullableDoubleConverter", dx);
        Assert.Contains("ux", dx);
        Assert.Contains("uy", dx);
        Assert.DoesNotContain("Load.Cases", dx);
        Assert.DoesNotContain("CaseId", dx);
        Assert.DoesNotContain("BoundFocusTreeCommand", dx);
        Assert.DoesNotContain("DeleteBoundaryCommand", dx);
        Assert.Contains("ConfirmBoundaryCommand", dx);
        Assert.Contains("CancelBoundaryCommand", dx);
        Assert.Contains("ApplyEditsCommand", dx);
        var hintZh = Read(Path.Combine("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"));
        var hintEn = Read(Path.Combine("src", "Geo2D.App", "Resources", "Strings.en-US.xaml"));
        Assert.Contains("空=该向不限制", hintZh);
        Assert.Contains("leave empty to leave that DOF free", hintEn);
    }

    [Fact]
    public void Four_Bc_Entrances_Have_Distinct_Windows()
    {
        var mw = Read(Path.Combine("src", "Geo2D.App", "Views", "MainWindow.xaml.cs"));
        Assert.Contains("new BoundaryWindow", mw);
        Assert.Contains("new DisplacementWindow", mw);
        Assert.Contains("new NodalHeadWindow", mw);
        Assert.Contains("new SeepageFaceWindow", mw);
        Assert.Contains("BoundToolKey", Read(Path.Combine("src", "Geo2D.App", "ViewModels", "ToolViewModels.cs")));
        Assert.Contains("Win.Displacement", Read(Path.Combine("src", "Geo2D.App", "Views", "DisplacementWindow.xaml")));
        Assert.Contains("Win.NodalHead", Read(Path.Combine("src", "Geo2D.App", "Views", "NodalHeadWindow.xaml")));
        Assert.Contains("Win.SeepageFace", Read(Path.Combine("src", "Geo2D.App", "Views", "SeepageFaceWindow.xaml")));
        // 约束窗不再兼位移标签页
        var bx = Read(Path.Combine("src", "Geo2D.App", "Views", "BoundaryWindow.xaml"));
        Assert.DoesNotContain("Bound.Tab.Disp", bx);
    }

    [Fact]
    public void SelectTarget_Button_Uses_BoundSelectTargetText_On_All_Bc_Windows()
    {
        foreach (var name in new[] { "BoundaryWindow", "DisplacementWindow", "NodalHeadWindow", "SeepageFaceWindow" })
        {
            var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", name + ".xaml"));
            Assert.Contains("BoundSelectTargetText", xaml);
            Assert.Contains("ApplyEditsCommand", xaml);
            Assert.Contains("ConfirmBoundaryCommand", xaml);
        }
        var load = Read(Path.Combine("src", "Geo2D.App", "Views", "LoadWindow.xaml"));
        Assert.Contains("LoadSelectTargetText", load);
        Assert.Contains("ConfirmLoadCommand", load);
    }
}
