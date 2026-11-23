using System.IO;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>尺寸控制（线）对话框：方法映射到 seed；落库走 mesh_controls。</summary>
public class SizeControlDialogTests
{
    [Fact]
    public void MapGradLength_Uniform_And_Gradient()
    {
        var u = MeshControlService.MapGradLength(10, 1, 1);
        Assert.Null(u.Count);
        Assert.Equal(1, u.Size);
        Assert.Null(u.Bias);

        var g = MeshControlService.MapGradLength(10, 0.5, 2.0);
        Assert.True(g.Count is >= 2);
        Assert.Null(g.Size);
        Assert.True(g.Bias is double r && r > 1);
        Assert.Equal(2.0 / 0.5, Math.Pow(g.Bias!.Value, g.Count!.Value - 1), 6);
    }

    [Fact]
    public void Editor_DivisionLength_And_Count_Export()
    {
        var ed = SizeControlEditorViewModel.Create();
        ed.SetTargets(new long[] { 1, 2 });
        ed.Method = SizeControlLineMethod.DivisionLength;
        ed.SizeText = "0.75";
        Assert.True(ed.TryExport(out var c, out var s, out var b, out _));
        Assert.Null(c);
        Assert.Equal(0.75, s);
        Assert.Equal(1, b);

        ed.Method = SizeControlLineMethod.Count;
        ed.CountText = "12";
        Assert.True(ed.TryExport(out c, out s, out b, out _));
        Assert.Equal(12, c);
        Assert.Null(s);
        Assert.Equal(1, b);
    }

    [Fact]
    public void Editor_GradRatio_And_Tanh_Export()
    {
        var ed = SizeControlEditorViewModel.Create();
        ed.SetTargets(new long[] { 3 });
        ed.Method = SizeControlLineMethod.LinearGradRatio;
        ed.CountText = "8";
        ed.RatioText = "1.25";
        Assert.True(ed.TryExport(out var c, out _, out var b, out _));
        Assert.Equal(8, c);
        Assert.Equal(1.25, b);

        ed.Method = SizeControlLineMethod.Tanh;
        ed.CountText = "6";
        ed.TanhCoefText = "3";
        Assert.True(ed.TryExport(out c, out _, out b, out _));
        Assert.Equal(6, c);
        Assert.Equal(1, b);
    }

    [Fact]
    public void OpenSizeControl_Apply_Persists_Seed_RoundTrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_sizectrl_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            var vm = new MainViewModel { Headless = true, Project = p };
            var id = vm.Drawing.Service.AddCurve(p, new Curve(new(0, 0), new(10, 0)));
            vm.Drawing.Selection.Add(id);

            vm.AskSizeControl = ed =>
            {
                ed.SetTargets(vm.Drawing.Selection.ToList());
                ed.Method = SizeControlLineMethod.Count;
                ed.CountText = "9";
                ed.Name = "SC-test";
                ed.AcceptCommand.Execute(null);
                return true;
            };
            vm.OpenSizeControlCommand.Execute(null);
            Assert.Equal(9, p.Edges.Single(e => e.Id == id).SeedCount);

            db.Save(p);
            var q = db.Load(p.DbPath);
            Assert.Equal(9, q.Edges.Single(e => e.Id == id).SeedCount);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ApplySeedGradLength_Writes_Count_And_Bias()
    {
        var p = new ProjectData();
        var l = new LineEditService();
        var id = l.AddCurve(p, new Curve(new(0, 0), new(10, 0)));
        var d = new DrawingController(l, () => p, _ => { });
        d.ApplySeedGradLength(new[] { id }, 0.5, 2.0);
        var e = p.Edges.Single();
        Assert.True(e.SeedCount is >= 2);
        Assert.True(e.SeedBias is > 1);
    }

    [Fact]
    public void ShouldCommit_Requires_Accepted()
    {
        var ed = SizeControlEditorViewModel.Create();
        ed.SetTargets(new long[] { 1 });
        ed.Method = SizeControlLineMethod.Count;
        ed.CountText = "4";
        Assert.False(SizeControlEditorViewModel.ShouldCommit(true, ed));
        ed.AcceptCommand.Execute(null);
        Assert.True(SizeControlEditorViewModel.ShouldCommit(true, ed));
        Assert.False(SizeControlEditorViewModel.ShouldCommit(false, ed));
    }
    [Fact]
    public void Pick_Sets_Select_Tool_And_Line_Filter()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_sizectrl_pick_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            var vm = new MainViewModel { Headless = true, Project = p };
            SizeControlEditorViewModel? captured = null;
            vm.AskSizeControl = ed =>
            {
                captured = ed;
                ed.PickCommand.Execute(null);
                return null;
            };
            vm.OpenSizeControlCommand.Execute(null);
            Assert.NotNull(captured);
            Assert.Equal(DrawTool.Select, vm.Drawing.Tool);
            Assert.Equal(SelectionFilterKind.Line, vm.Drawing.SelectionFilter);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Accept_Syncs_Viewport_Selection_When_Targets_Empty()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_sizectrl_sync_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            var vm = new MainViewModel { Headless = true, Project = p };
            var id = vm.Drawing.Service.AddCurve(p, new Curve(new(0, 0), new(10, 0)));
            vm.AskSizeControl = ed =>
            {
                Assert.Empty(ed.TargetEdgeIds);
                vm.Drawing.Selection.Add(id);
                ed.Method = SizeControlLineMethod.Count;
                ed.CountText = "7";
                ed.AcceptCommand.Execute(null);
                return true;
            };
            vm.OpenSizeControlCommand.Execute(null);
            Assert.Equal(7, p.Edges.Single(e => e.Id == id).SeedCount);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Apply_Syncs_MultiLine_Selection()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_sizectrl_multi_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            var vm = new MainViewModel { Headless = true, Project = p };
            var a = vm.Drawing.Service.AddCurve(p, new Curve(new(0, 0), new(10, 0)));
            var b = vm.Drawing.Service.AddCurve(p, new Curve(new(0, 1), new(10, 1)));
            vm.AskSizeControl = ed =>
            {
                vm.Drawing.Selection.Clear();
                vm.Drawing.Selection.Add(a);
                vm.Drawing.Selection.Add(b);
                ed.Method = SizeControlLineMethod.DivisionLength;
                ed.SizeText = "2";
                ed.ApplyCommand.Execute(null);
                return null;
            };
            vm.OpenSizeControlCommand.Execute(null);
            Assert.Equal(2, p.Edges.Single(e => e.Id == a).SeedSize);
            Assert.Equal(2, p.Edges.Single(e => e.Id == b).SeedSize);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void GeomPicked_Updates_TargetText_While_Open()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_sizectrl_geom_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            var vm = new MainViewModel { Headless = true, Project = p };
            var id = vm.Drawing.Service.AddCurve(p, new Curve(new(0, 0), new(5, 0)));
            SizeControlEditorViewModel? captured = null;
            vm.AskSizeControl = ed =>
            {
                captured = ed;
                Assert.Empty(ed.TargetEdgeIds);
                vm.Drawing.Selection.Add(id);
                vm.Drawing.GeomPicked?.Invoke();
                Assert.Single(ed.TargetEdgeIds);
                Assert.Equal(id, ed.TargetEdgeIds[0]);
                return null;
            };
            vm.OpenSizeControlCommand.Execute(null);
            Assert.NotNull(captured);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Editor_Method_Visibility_Flags_For_All_Five()
    {
        var ed = SizeControlEditorViewModel.Create();
        ed.Method = SizeControlLineMethod.DivisionLength;
        Assert.True(ed.ShowSize);
        Assert.False(ed.ShowCount);
        Assert.False(ed.ShowGradLength);
        Assert.False(ed.ShowRatio);
        Assert.False(ed.ShowTanh);

        ed.Method = SizeControlLineMethod.Count;
        Assert.False(ed.ShowSize);
        Assert.True(ed.ShowCount);
        Assert.False(ed.ShowGradLength);

        ed.Method = SizeControlLineMethod.LinearGradLength;
        Assert.True(ed.ShowGradLength);
        Assert.False(ed.ShowSize);
        Assert.False(ed.ShowCount);
        Assert.False(ed.ShowRatio);

        ed.Method = SizeControlLineMethod.LinearGradRatio;
        Assert.True(ed.ShowCount);
        Assert.True(ed.ShowRatio);
        Assert.False(ed.ShowGradLength);
        Assert.False(ed.ShowTanh);

        ed.Method = SizeControlLineMethod.Tanh;
        Assert.True(ed.ShowCount);
        Assert.True(ed.ShowTanh);
        Assert.False(ed.ShowRatio);
        Assert.False(ed.ShowSize);
    }

    [Fact]
    public void Editor_Export_Validation_Fails_Without_Target_Or_Bad_Params()
    {
        var ed = SizeControlEditorViewModel.Create();
        Assert.False(ed.TryExport(out _, out _, out _, out var err));
        Assert.False(string.IsNullOrWhiteSpace(err));

        ed.SetTargets(new long[] { 1 });
        ed.Method = SizeControlLineMethod.DivisionLength;
        ed.SizeText = "0";
        Assert.False(ed.TryExport(out _, out _, out _, out err));

        ed.Method = SizeControlLineMethod.Count;
        ed.CountText = "0";
        Assert.False(ed.TryExport(out _, out _, out _, out err));

        ed.Method = SizeControlLineMethod.LinearGradRatio;
        ed.CountText = "4";
        ed.RatioText = "-1";
        Assert.False(ed.TryExport(out _, out _, out _, out err));

        ed.Method = SizeControlLineMethod.LinearGradLength;
        ed.StartSizeText = "0";
        ed.EndSizeText = "1";
        Assert.False(ed.TryExportGradLength(out _, out _, out err));
    }

    [Fact]
    public void Cancel_Closes_Without_Accepted_Or_Apply()
    {
        var ed = SizeControlEditorViewModel.Create();
        ed.SetTargets(new long[] { 1 });
        ed.Method = SizeControlLineMethod.Count;
        ed.CountText = "5";
        bool? closeOk = null;
        var applied = false;
        ed.CloseRequested += ok => closeOk = ok;
        ed.ApplyRequested += () => applied = true;
        ed.CancelCommand.Execute(null);
        Assert.False(closeOk);
        Assert.False(ed.Accepted);
        Assert.False(applied);
        Assert.False(SizeControlEditorViewModel.ShouldCommit(false, ed));
    }

    [Fact]
    public void Apply_Does_Not_Set_Accepted_Or_Close()
    {
        var ed = SizeControlEditorViewModel.Create();
        ed.SetTargets(new long[] { 2 });
        ed.Method = SizeControlLineMethod.DivisionLength;
        ed.SizeText = "1.5";
        bool? closeOk = null;
        var applied = false;
        ed.CloseRequested += ok => closeOk = ok;
        ed.ApplyRequested += () => applied = true;
        ed.ApplyCommand.Execute(null);
        Assert.True(applied);
        Assert.False(ed.Accepted);
        Assert.Null(closeOk);
    }

    [Fact]
    public void Accept_Sets_Accepted_And_Close_True()
    {
        var ed = SizeControlEditorViewModel.Create();
        ed.SetTargets(new long[] { 3 });
        ed.Method = SizeControlLineMethod.Count;
        ed.CountText = "8";
        bool? closeOk = null;
        ed.CloseRequested += ok => closeOk = ok;
        ed.AcceptCommand.Execute(null);
        Assert.True(ed.Accepted);
        Assert.True(closeOk);
    }

    [Fact]
    public void Methods_List_Has_Five_Choices()
    {
        var ed = SizeControlEditorViewModel.Create();
        Assert.Equal(5, ed.Methods.Count);
        Assert.Contains(ed.Methods, m => m.Id == SizeControlLineMethod.DivisionLength);
        Assert.Contains(ed.Methods, m => m.Id == SizeControlLineMethod.Count);
        Assert.Contains(ed.Methods, m => m.Id == SizeControlLineMethod.LinearGradLength);
        Assert.Contains(ed.Methods, m => m.Id == SizeControlLineMethod.LinearGradRatio);
        Assert.Contains(ed.Methods, m => m.Id == SizeControlLineMethod.Tanh);
        Assert.False(string.IsNullOrWhiteSpace(ed.Name));
    }

    [Fact]
    public void OpenSizeControl_Cancel_Does_Not_Persist_Seed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_sizectrl_cancel_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            var vm = new MainViewModel { Headless = true, Project = p };
            var id = vm.Drawing.Service.AddCurve(p, new Curve(new(0, 0), new(10, 0)));
            vm.Drawing.Selection.Add(id);
            vm.AskSizeControl = ed =>
            {
                ed.SetTargets(vm.Drawing.Selection.ToList());
                ed.Method = SizeControlLineMethod.Count;
                ed.CountText = "11";
                ed.CancelCommand.Execute(null);
                return false;
            };
            vm.OpenSizeControlCommand.Execute(null);
            Assert.Null(p.Edges.Single(e => e.Id == id).SeedCount);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void OpenSizeControl_Apply_Then_Accept_GradLength()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_sizectrl_grad_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            var vm = new MainViewModel { Headless = true, Project = p };
            var id = vm.Drawing.Service.AddCurve(p, new Curve(new(0, 0), new(10, 0)));
            vm.AskSizeControl = ed =>
            {
                ed.SetTargets(new[] { id });
                ed.Method = SizeControlLineMethod.LinearGradLength;
                ed.StartSizeText = "0.5";
                ed.EndSizeText = "2";
                ed.ApplyCommand.Execute(null);
                Assert.True(p.Edges.Single(e => e.Id == id).SeedCount is >= 2);
                ed.AcceptCommand.Execute(null);
                return true;
            };
            vm.OpenSizeControlCommand.Execute(null);
            Assert.True(p.Edges.Single(e => e.Id == id).SeedBias is > 1);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

}
