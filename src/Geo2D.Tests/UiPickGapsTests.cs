using System.IO;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>fix-pick-gaps：「写着能选、实际不能」清单 1–10 回归。</summary>

public class UiPickGapsTests
{
    static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "LoadWindow.xaml"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException();
    }
    static string Read(params string[] rel) => File.ReadAllText(Path.Combine(new[] { Root() }.Concat(rel).ToArray()));
    static void Sta(Action a)
    {
        Exception? err = null;
        var th = new Thread(() => { try { a(); } catch (Exception ex) { err = ex; } });
        th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
        Assert.Null(err);
    }
    static (MainViewModel vm, ProjectData p) RectVm(bool face = false)
    {
        var p = new ProjectData();
        var vm = new MainViewModel { Headless = true, Project = p };
        vm.Drawing.AddCoordinateCurves(Geom.Rect(new(0, 0), new(10, 5)), GeomGroups.Default);
        if (face)
        {
            foreach (var e in p.Edges) vm.Drawing.Selection.Add(e.Id);
            vm.Drawing.FacesFromSelection();
            vm.Drawing.Selection.Clear(); vm.Drawing.SelectedRegions.Clear();
        }
        if (p.Cases.Count == 0) p.Cases.Add(new LoadCaseModel { Id = 1, Name = "C1", Stage = 1 });
        foreach (var c in p.Cases) vm.Cases.Add(c);
        vm.Drawing.PixelSize = 0.05;
        return (vm, p);
    }
    static void AddBeams(ProjectData p, params long[] edgeIds)
    {
        long id = 1;
        foreach (var e in edgeIds)
        {
            p.StructTemplates.Add(new StructTemplate { Id = id, Name = "b" + id, Type = "beam", Element = "beam", E = 3e10, A = 0.1, I = 1e-3 });
            p.StructMembers.Add(new StructMember { Id = id, Name = "m" + id, TemplateId = id, EdgesJson = $"[{e}]" });
            id++;
        }
    }
    static MeshGeometryData NodeMesh()
    {
        var m = new MeshGeometryData();
        m.Nodes[1] = (0, 0, 0);
        m.Nodes[2] = (4, 0, 0);
        m.Nodes[3] = (4, 4, 0);
        return m;
    }
    static void Click(DrawingController d, double x, double y) { d.LeftDown(new V2(x, y)); d.LeftUp(new V2(x, y)); }
    static void Box(DrawingController d, double x0, double y0, double x1, double y1) { d.LeftDown(new V2(x0, y0)); d.LeftUp(new V2(x1, y1)); }
    // ---- 1 预应力 struct 分支
    [Fact]
    public void T01_Prestress_Pick_Lines_Maps_To_Members_Multi() => Sta(() =>
    {
        var (vm, p) = RectVm();
        AddBeams(p, p.Edges[0].Id, p.Edges[1].Id);
        foreach (var t in p.StructTemplates) vm.StructTemplates.Add(t);
        vm.AddLoadCommand.Execute("prestress");
        Assert.NotNull(vm.SelectedLoad);
        Assert.Equal("struct", vm.LoadTargetKind);
        vm.LoadPickTargetCommand.Execute(null);
        Assert.Equal(SelectionFilterKind.Line, vm.Drawing.SelectionFilter);
        vm.Drawing.Selection.Add(p.Edges[0].Id);
        vm.Drawing.Selection.Add(p.Edges[1].Id);
        vm.Drawing.GeomPicked?.Invoke();
        Assert.Equal("S1,S2", vm.SelectedLoad!.Target);
        vm.SelectedLoad.Magnitude = 123;
        if (!p.Loads.Contains(vm.SelectedLoad)) p.Loads.Add(vm.SelectedLoad);
        Assert.Equal(2, BoundaryLoadService.SyncPrestressToTemplates(p));
        Assert.All(p.StructTemplates, t => Assert.Equal(123, t.Prestress));
        Assert.DoesNotContain(new BoundaryLoadService().Validate(p), e => e.Contains(vm.SelectedLoad.Name));
    });
    [Fact]
    public void T01b_Prestress_Pick_Line_Without_Member_Keeps_Target() => Sta(() =>
    {
        var (vm, p) = RectVm();
        AddBeams(p, p.Edges[0].Id);
        vm.AddLoadCommand.Execute("prestress");
        var before = vm.SelectedLoad!.Target;
        vm.LoadPickTargetCommand.Execute(null);
        vm.Drawing.Selection.Add(p.Edges[2].Id);
        vm.Drawing.GeomPicked?.Invoke();
        Assert.Equal(before, vm.SelectedLoad.Target);
        Assert.Equal(Loc.Get("Load.NeedMember"), vm.StatusText);
    });
    // ---- 2 节点模式：无框选不落默认框；框选写 BOX；点选取节点邻域
    [Fact]
    public void T02_Bound_Node_No_Box_Does_Not_Default() => Sta(() =>
    {
        var (vm, p) = RectVm();
        vm.BoundTargetKind = "node";
        vm.AddBoundaryCommand.Execute("fixed");
        var c = vm.SelectedConstraint!;
        Assert.Null(c.BoxX0);
        vm.BoundPickTargetCommand.Execute(null);
        vm.Drawing.GeomPicked?.Invoke();
        Assert.Null(c.BoxX0);
        Assert.Equal(Loc.Get("Pick.NeedBox"), vm.StatusText);
        vm.ApplyEditsCommand.Execute(null);
        Assert.Contains(new BoundaryLoadService().Validate(p), e => e.Contains(c.Name) && e.Contains("BOX"));
    });
    [Fact]
    public void T02b_Bound_Node_Box_And_Click() => Sta(() =>
    {
        var (vm, _) = RectVm();
        vm.BoundTargetKind = "node";
        vm.AddBoundaryCommand.Execute("fixed");
        var c = vm.SelectedConstraint!;
        vm.Drawing.MeshProvider = () => NodeMesh();
        vm.BoundPickTargetCommand.Execute(null);
        Box(vm.Drawing, -0.5, -0.5, 4.5, 0.5);
        Assert.Equal("N1,N2", c.Target);
        Assert.Null(c.BoxX0);
        Assert.Equal(2, vm.Drawing.SelectedMeshNodes.Count);
        vm.Drawing.LeftDown(new V2(4, 4), ctrl: true);
        vm.Drawing.LeftUp(new V2(4, 4), ctrl: true);
        Assert.Equal("N1,N2,N3", c.Target);
        Assert.Equal(3, vm.Drawing.SelectedMeshNodes.Count);
    });
    [Fact]
    public void T02c_Load_Node_No_Box_Then_Box() => Sta(() =>
    {
        var (vm, _) = RectVm();
        vm.AddLoadCommand.Execute("point_force");
        vm.LoadTargetKind = "node";
        var l = vm.SelectedLoad!;
        Assert.Null(l.BoxX0);
        vm.Drawing.MeshProvider = () => NodeMesh();
        vm.LoadPickTargetCommand.Execute(null);
        vm.Drawing.GeomPicked?.Invoke();
        Assert.Null(l.BoxX0);
        Box(vm.Drawing, -0.5, -0.5, 4.5, 0.5);
        Assert.Equal("N1,N2", l.Target);
        Assert.Null(l.BoxX0);
        Assert.Equal(2, vm.Drawing.SelectedMeshNodes.Count);
    });
    [Fact]
    public void T02d_Repeated_Pick_Does_Not_Nest_Handlers() => Sta(() =>
    {
        var (vm, p) = RectVm();
        vm.AddLoadCommand.Execute("edge_pressure");
        int calls = 0;
        vm.Drawing.GeomPicked = () => calls++;
        vm.LoadPickTargetCommand.Execute(null);
        vm.LoadPickTargetCommand.Execute(null);
        vm.LoadPickTargetCommand.Execute(null);
        vm.Drawing.Selection.Add(p.Edges[0].Id);
        vm.Drawing.GeomPicked?.Invoke();
        Assert.Equal(1, calls);
    });
    // ---- 3 边界线多边
    [Fact]
    public void T03_Bound_Line_Multi_Edges_Model_Validate_Save() => Sta(() =>
    {
        var (vm, p) = RectVm();
        vm.BoundTargetKind = "line";
        vm.AddBoundaryCommand.Execute("fixed");
        vm.BoundPickTargetCommand.Execute(null);
        vm.Drawing.Selection.Add(p.Edges[2].Id);
        vm.Drawing.Selection.Add(p.Edges[0].Id);
        vm.Drawing.GeomPicked?.Invoke();
        var ids = new[] { p.Edges[0].Id, p.Edges[2].Id }.OrderBy(x => x);
        Assert.Equal(string.Join(",", ids.Select(i => "E" + i)), vm.SelectedConstraint!.Target);
        vm.ApplyEditsCommand.Execute(null);
        Assert.DoesNotContain(new BoundaryLoadService().Validate(p), e => e.Contains(vm.SelectedConstraint.Name));
        Assert.Equal("line", BoundaryLoadService.InferTargetKind("E1,E3"));
        Assert.Equal("vertex", BoundaryLoadService.InferTargetKind("P1,P2"));
    });
    [Fact]
    public void T03b_Validate_Rejects_Bad_Multi_And_Box_Mix()
    {
        var p = new ProjectData();
        new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "cbad", Target = "E1,E999", Type = "fixed" });
        p.Constraints.Add(new ConstraintModel { Id = 2, Name = "cmix", Target = "BOX,E1", Type = "fixed" });
        p.Constraints.Add(new ConstraintModel { Id = 3, Name = "cok", Target = "E1,E2", Type = "fixed" });
        var errs = new BoundaryLoadService().Validate(p);
        Assert.Contains(errs, e => e.Contains("cbad"));
        Assert.Contains(errs, e => e.Contains("cmix"));
        Assert.DoesNotContain(errs, e => e.Contains("cok"));
    }
    [Fact]
    public void T03c_Solver_Template_Constraints_Accept_Multi_Targets()
    {
        var py = Read("src", "Geo2D.App", "Services", "Tcl", "TclConstraints.cs");
        Assert.Contains("ParseTargets", py);
        Assert.Contains("Distinct", py);
    }
    // ---- 4 基本页选择目标
    [Fact]
    public void T04_Boundary_Advanced_Tab_Has_Pick_Button()
    {
        var x = Read("src", "Geo2D.App", "Views", "BoundaryWindow.xaml");
        Assert.DoesNotContain("Bound.Tab.Basic", x);
        var adv = x.Substring(x.IndexOf("Bound.Tab.Advanced", StringComparison.Ordinal));
        adv = adv.Substring(0, adv.IndexOf("Bound.Tab.Auto", StringComparison.Ordinal));
        Assert.Contains("BoundPickTargetCommand", adv);
        Assert.Contains("ConstraintTypeChoices", adv);
    }
    // ---- 5 重力/体力
    [Fact]
    public void T05_Gravity_All_Disables_Pick_Region_Writes_R() => Sta(() =>
    {
        var (vm, p) = RectVm(face: true);
        Assert.NotEmpty(p.Regions);
        vm.AddLoadCommand.Execute("gravity");
        vm.LoadTargetKind = "all";
        Assert.False(vm.CanLoadPick);
        var t0 = vm.SelectedLoad!.Target;
        vm.LoadPickTargetCommand.Execute(null);
        Assert.Equal(t0, vm.SelectedLoad.Target);
        Assert.Equal(Loc.Get("Load.PickAllDisabled"), vm.StatusText);
        vm.LoadTargetKind = "region";
        Assert.True(vm.CanLoadPick);
        vm.LoadPickTargetCommand.Execute(null);
        Assert.Equal(SelectionFilterKind.Face, vm.Drawing.SelectionFilter);
        Click(vm.Drawing, 5, 2.5);
        Assert.Equal("R" + p.Regions[0].Id, vm.SelectedLoad.Target);
        Assert.Contains("CanLoadPick", Read("src", "Geo2D.App", "Views", "LoadWindow.xaml"));
    });
    // ---- 6 材料无赋给所选；属性窗亦已去掉赋给所选 ----
    [Fact]
    public void T06_MaterialWindow_No_Assign_Faces_Button() => Sta(() =>
    {
        Assert.DoesNotContain("PickAssignMaterialCommand", Read("src", "Geo2D.App", "Views", "MaterialWindow.xaml"));
        Assert.DoesNotContain("MatAssignBtn", Read("src", "Geo2D.App", "Views", "MaterialWindow.xaml"));
        // 属性窗「赋给所选」已移除；网格仍可通过 Mesh.Gts.ApplyProps 赋 2D
        Assert.DoesNotContain("PickAssignPropCommand", Read("src", "Geo2D.App", "Views", "PropertyWindow.xaml"));
    });
    [Fact]
    public void T06b_Windows_No_Assign_Buttons_Tips_Present()
    {
        Assert.DoesNotContain("PickAssignMaterialCommand", Read("src", "Geo2D.App", "Views", "MaterialWindow.xaml"));
        Assert.DoesNotContain("PickAssignPropCommand", Read("src", "Geo2D.App", "Views", "PropertyWindow.xaml"));
        foreach (var f in new[] { "Strings.zh-CN.xaml", "Strings.en-US.xaml" })
        {
            var s = Read("src", "Geo2D.App", "Resources", f);
            foreach (var k in new[] { "Pick.NodeHint", "Pick.NeedBox", "Pick.FaceHint", "Pick.LineHint", "Load.NeedMember",
                         "Load.PickStructHint", "Load.PickAllDisabled", "Bound.Type.Hinge", "Bound.Type.NoRot", "Struct.PickGeom", "Struct.PickGeom.Tip", "Struct.PickHint" })
                Assert.Contains($"x:Key=\"{k}\"", s);
        }
    }
    // ---- 7 死代码
    [Fact]
    public void T07_AddBox_Dead_Code_Removed()
    {
        Assert.DoesNotContain("AddBoxConstraint", Read("src", "Geo2D.App", "ViewModels", "MainViewModel.cs"));
        Assert.DoesNotContain("Bound.AddBox", Read("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"));
        Assert.DoesNotContain("Bound.AddBox", Read("src", "Geo2D.App", "Resources", "Strings.en-US.xaml"));
    }
    // ---- 9 结构析取引导
    [Fact]
    public void T09_Struct_Pick_Geometry_Button() => Sta(() =>
    {
        Assert.Contains("void PickStructLines()", Read("src", "Geo2D.App", "ViewModels", "DrawingController.cs"));
        var (vm, _) = RectVm();
        vm.Drawing.SelectionFilter = SelectionFilterKind.Face;
        vm.Drawing.PickStructLinesCommand.Execute(null);
        Assert.Equal(SelectionFilterKind.Line, vm.Drawing.SelectionFilter);
        Assert.Equal(Loc.Get("Struct.PickHint"), vm.Drawing.LastMessage);
    });
    // ---- 10 约束对话框类型
    [Fact]
    public void T10_Dialog_Types_Map_To_Constraint_And_Keep_Hinge() => Sta(() =>
    {
        var (vm, _) = RectVm();
        vm.BoundTargetKind = "line";
        vm.AddBoundaryCommand.Execute("fixed");
        var c = vm.SelectedConstraint!;
        Assert.Equal("fixed", c.Type);
        // 下拉显示 hinge，回写不静默改写 fixed
        vm.BoundConstraintType = "hinge";
        Assert.Equal("fixed", c.Type);
        Assert.Equal("hinge", vm.BoundConstraintType);
        // 经 no_rot 再选铰接才显式写成 hinge
        vm.BoundConstraintType = "no_rot";
        Assert.Equal("no_rot", c.Type);
        vm.BoundConstraintType = "hinge";
        Assert.Equal("hinge", c.Type);
        Assert.True(vm.BoundDofTx);
        Assert.True(vm.BoundDofTy);
        vm.BoundDofTy = false;
        Assert.Equal("fix_ux", c.Type);
        vm.BoundConstraintType = "no_rot";
        Assert.Equal("no_rot", c.Type);
        Assert.False(vm.ShowBoundDofs);
        Assert.Equal(new[] { "hinge", "no_rot" }, BoundaryLoadService.ConstraintDialogTypes);
    });
}
