using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>录屏发现：荷载窗「应用」后自重/线压目标被改写为 E1（目标类型组合框清空选项时回写 null）。</summary>
public class UiLoadKindResetTests
{
    static MainViewModel Vm()
    {
        var p = new ProjectData();
        new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        p.Cases.Add(new LoadCaseModel { Id = 1, Name = "C1", Stage = 1 });
        TestMesh.SeedMinimal(p);
        var vm = new MainViewModel { Headless = true, Project = p };
        // 模拟 WPF 组合框：ItemsSource 被清空时把 SelectedValue（LoadTargetKind）回写为 null
        vm.LoadTargetKindChoices.CollectionChanged += (_, e) =>
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) vm.LoadTargetKind = null!;
        };
        return vm;
    }

    [Fact]
    public void Gravity_Target_Survives_ApplyEdits()
    {
        var vm = Vm();
        vm.OpenLoadDialog("gravity");
        var g = vm.SelectedLoad!;
        Assert.Equal("*", g.Target);
        vm.ApplyEditsCommand.Execute(null);
        Assert.Equal("*", g.Target);
        Assert.Equal("all", vm.LoadTargetKind);
    }

    [Fact]
    public void EdgePressure_Picked_Target_Survives_ApplyEdits()
    {
        var vm = Vm();
        vm.OpenLoadDialog("edge_pressure");
        var l = vm.SelectedLoad!;
        l.Target = "E3";
        vm.ApplyEditsCommand.Execute(null);
        Assert.Equal("E3", l.Target);
        Assert.Equal("line", vm.LoadTargetKind);
    }

    [Fact]
    public void Empty_Kind_Does_Not_Reset_Target()
    {
        var vm = Vm();
        vm.OpenLoadDialog("gravity");
        vm.LoadTargetKind = "";
        Assert.Equal("*", vm.SelectedLoad!.Target);
    }

    [Fact]
    public void Real_Kind_Change_Still_Resets_Target()
    {
        var vm = Vm();
        vm.OpenLoadDialog("gravity");
        vm.LoadTargetKind = "region";
        Assert.StartsWith("R", vm.SelectedLoad!.Target);
    }

    [Fact]
    public void EndPick_Uninstalls_Viewport_Pick_Handler()
    {
        var vm = Vm();
        vm.OpenLoadDialog("edge_pressure");
        var l = vm.SelectedLoad!;
        l.Target = "E2";
        vm.LoadPickTargetCommand.Execute(null);
        vm.EndPick();
        vm.Drawing.Selection.Clear(); vm.Drawing.Selection.Add(4);
        vm.Drawing.GeomPicked?.Invoke();
        Assert.Equal("E2", l.Target);
        // 对照：未 EndPick 时同一次点选会写入 E4（武装拾取会先清空选择，故选择放在武装之后）
        vm.LoadPickTargetCommand.Execute(null);
        vm.Drawing.Selection.Clear(); vm.Drawing.Selection.Add(4);
        vm.Drawing.GeomPicked?.Invoke();
        Assert.Equal("E4", l.Target);
    
    }

    [Fact]
    public void Picked_Line_Target_Survives_Editable_Combo_Reset()
    {
        var vm = Vm();
        vm.OpenLoadDialog("edge_pressure");
        var l = vm.SelectedLoad!;
        // 模拟可编辑组合框：目标列表被清空时 Text 回写为空
        vm.LoadTargets.CollectionChanged += (_, e) =>
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset) l.Target = "";
        };
        vm.LoadPickTargetCommand.Execute(null);
        vm.Drawing.Selection.Clear(); vm.Drawing.Selection.Add(3);
        vm.Drawing.GeomPicked?.Invoke();
        Assert.Equal("E3", l.Target);
        vm.ApplyEditsCommand.Execute(null);
        Assert.Equal("E3", l.Target);
    }
}
