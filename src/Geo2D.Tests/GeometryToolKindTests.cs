using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>工具栏几何入口：Kind 参数预选曲线类并打开紧凑绘制窗；无参不打开已移除的综合窗。</summary>
public class GeometryToolKindTests
{
    private static MainViewModel NewVm() => new() { Headless = true, Project = new ProjectData() };

    [Theory]
    [InlineData("line", "line", false)]
    [InlineData("polyline", "polyline", false)]
    [InlineData("circle", "circle", false)]
    [InlineData("arc3p", "arc3p", false)]
    [InlineData("rect", "rect", false)]
    [InlineData("LINE", "line", false)] // 大小写不敏感
    public void OpenGeometry_WithKind_OpensDrawDialog(string param, string expectKey, bool regions)
    {
        var vm = NewVm();
        string? shown = null;
        vm.ShowWindow = n => shown = n;

        vm.OpenGeometryCommand.Execute(param);

        Assert.Equal("draw-geom", shown);
        Assert.Equal(expectKey, vm.GeometryTool.Kind.Key);
        Assert.Equal(regions, vm.GeometryTool.ShowRegionEditor);
        Assert.False(vm.GeometryTool.ShowEditPoints);
        Assert.True(vm.GeometryTool.IsDrawDialog);
        Assert.False(string.IsNullOrEmpty(vm.GeometryTool.WindowTitle));
        Assert.False(string.IsNullOrEmpty(vm.GeometryTool.StepPrompt));
    }

    [Fact]
    public void OpenGeometry_WithoutKind_DoesNotOpenFullRegionEditor()
    {
        var vm = NewVm();
        string? shown = null;
        vm.ShowWindow = n => shown = n;
        vm.OpenGeometryCommand.Execute(null);

        Assert.Null(shown);
        Assert.False(string.IsNullOrWhiteSpace(vm.StatusText));
    }

    [Fact]
    public void Prepare_SwitchesKinds_UpdatesVisibilityFlags()
    {
        var vm = NewVm();
        var g = vm.GeometryTool;

        g.Prepare("circle", null);
        Assert.Equal("circle", g.Kind.Key);
        Assert.True(g.ShowRadius);
        Assert.False(g.ShowEnds);
        Assert.False(g.ShowPolyline);

        g.Prepare("polyline", null);
        Assert.Equal("polyline", g.Kind.Key);
        Assert.True(g.ShowPolyline);
        Assert.False(g.ShowRadius);
        Assert.False(g.ShowEnds);

        g.Prepare("rect", null);
        Assert.True(g.ShowEnds);
        Assert.False(g.ShowThird);

        g.Prepare("arc3p", null);
        Assert.True(g.ShowEnds);
        Assert.True(g.ShowThird);

        g.ShowRegionEditor = true;
        g.Prepare(null, null);
        Assert.False(g.ShowRegionEditor);
        Assert.True(g.IsDrawDialog);
    }

    [Fact]
    public void Prepare_SameKindAgain_StillCoordMode()
    {
        var vm = NewVm();
        var g = vm.GeometryTool;
        g.Prepare("circle", null);
        g.ShowRegionEditor = true; // 模拟曾开综合窗
        g.Prepare("circle", null);
        Assert.False(g.ShowRegionEditor);
        Assert.Equal("circle", g.Kind.Key);
    }
}

/// <summary>MIDAS 紧凑绘制：视口点选写入坐标、适用连续画、确认关闭。</summary>
public class DrawGeomDialogTests
{
    private static MainViewModel ReadyVm()
    {
        var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
        return vm;
    }

    [Fact]
    public void Line_TwoPicks_AutoApply_KeepsDialogReady()
    {
        var vm = ReadyVm();
        var g = vm.GeometryTool;
        g.Prepare("line", null);
        g.BeginInteractive();

        Assert.Equal(0, g.StepIndex);
        Assert.True(g.HighlightStep0);

        Assert.True(vm.Drawing.PostClick!(new Geo2D.App.Geometry.V2(0, 0)));
        Assert.Equal(1, g.StepIndex);
        Assert.True(g.HighlightStep1);
        Assert.Equal("0", g.X1);
        Assert.Equal("0", g.Y1);

        Assert.True(vm.Drawing.PostClick!(new Geo2D.App.Geometry.V2(10, 5)));
        // 满步自动适用并重置
        Assert.Equal(0, g.StepIndex);
        Assert.Single(vm.Project!.Edges);
        Assert.Equal("几何组-1", vm.Project.Edges[0].Layer);

        g.EndInteractive();
        Assert.Null(vm.Drawing.PostClick);
    }

    [Fact]
    public void Circle_CenterAndRadiusPoint_CreatesEdge()
    {
        var vm = ReadyVm();
        var g = vm.GeometryTool;
        g.Prepare("circle", null);
        g.BeginInteractive();
        g.AcceptPick(new Geo2D.App.Geometry.V2(1, 2));
        g.AcceptPick(new Geo2D.App.Geometry.V2(1, 5)); // r=3
        Assert.True(vm.Project!.Edges.Count >= 1);
        Assert.Equal(0, g.StepIndex);
        g.EndInteractive();
    }

    [Fact]
    public void Rect_TypedCoords_ApplyThenConfirmCloses()
    {
        var vm = ReadyVm();
        var g = vm.GeometryTool;
        g.Prepare("rect", null);
        g.X1 = "0"; g.Y1 = "0"; g.X2 = "4"; g.Y2 = "3";
        Assert.True(g.ApplyCommand.CanExecute(null));
        g.ApplyCommand.Execute(null);
        Assert.Equal(4, vm.Project!.Edges.Count); // 矩形 4 边

        bool closed = false;
        g.RequestClose = () => closed = true;
        g.X1 = "10"; g.Y1 = "10"; g.X2 = "12"; g.Y2 = "11";
        g.ConfirmCommand.Execute(null);
        Assert.True(closed);
        Assert.Equal(8, vm.Project.Edges.Count);
    }

    [Fact]
    public void Cancel_RequestsClose_WithoutCreating()
    {
        var vm = ReadyVm();
        var g = vm.GeometryTool;
        g.Prepare("line", null);
        bool closed = false;
        g.RequestClose = () => closed = true;
        g.CancelCommand.Execute(null);
        Assert.True(closed);
        Assert.Empty(vm.Project!.Edges);
    }

    [Fact]
    public void Polyline_Picks_FinishOnPostFinish()
    {
        var vm = ReadyVm();
        var g = vm.GeometryTool;
        g.Prepare("polyline", null);
        g.BeginInteractive();
        g.AcceptPick(new Geo2D.App.Geometry.V2(0, 0));
        g.AcceptPick(new Geo2D.App.Geometry.V2(5, 0));
        g.AcceptPick(new Geo2D.App.Geometry.V2(5, 5));
        Assert.Empty(vm.Project!.Edges); // 未结束前不创建
        Assert.True(vm.Drawing.PostFinish!());
        Assert.Equal(2, vm.Project.Edges.Count);
        g.EndInteractive();
    }

    [Fact]
    public void StepPrompt_UpdatesPerKindAndStep()
    {
        var vm = ReadyVm();
        var g = vm.GeometryTool;
        g.Prepare("line", null);
        Assert.Contains("起始", g.StepPrompt);
        g.StepIndex = 1;
        Assert.Contains("结束", g.StepPrompt);
        g.Prepare("circle", null);
        Assert.Contains("中心", g.StepPrompt);
    }
}
