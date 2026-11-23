using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>MIDAS 紧凑绘制窗：视口橡皮筋预览（点数不足→Overlay.Preview）。</summary>
public class RubberPreviewTests
{
    private static MainViewModel ReadyVm() => new() { Headless = true, Project = new ProjectData() };

    [Fact]
    public void Line_AfterFirstPick_MouseMove_ShowsRubberSegment()
    {
        var vm = ReadyVm();
        var g = vm.GeometryTool;
        g.Prepare("line", null);
        g.BeginInteractive();
        Assert.NotNull(vm.Drawing.PreviewOverlay);

        g.AcceptPick(new V2(0, 0));
        vm.Drawing.MouseMove(new V2(10, 5));
        Assert.NotEmpty(vm.Drawing.Overlay.Preview);
        var seg = vm.Drawing.Overlay.Preview[0];
        Assert.Equal(2, seg.Length);
        Assert.Equal(0, seg[0].X, 6);
        Assert.Equal(10, seg[1].X, 6);

        g.EndInteractive();
        Assert.Null(vm.Drawing.PreviewOverlay);
    }

    [Fact]
    public void Circle_AfterCenter_ShowsPreview()
    {
        var vm = ReadyVm();
        var g = vm.GeometryTool;
        g.Prepare("circle", null);
        g.BeginInteractive();
        g.AcceptPick(new V2(0, 0));
        vm.Drawing.MouseMove(new V2(3, 0));
        Assert.True(vm.Drawing.Overlay.Preview.Count >= 1);
        g.EndInteractive();
    }

    [Fact]
    public void Rect_AfterCorner_ShowsFourSides()
    {
        var vm = ReadyVm();
        var g = vm.GeometryTool;
        g.Prepare("rect", null);
        g.BeginInteractive();
        g.AcceptPick(new V2(0, 0));
        vm.Drawing.MouseMove(new V2(4, 3));
        Assert.Equal(4, vm.Drawing.Overlay.Preview.Count);
        g.EndInteractive();
    }

    [Fact]
    public void Polyline_AfterTwoPicks_ShowsCommittedAndRubber()
    {
        var vm = ReadyVm();
        var g = vm.GeometryTool;
        g.Prepare("polyline", null);
        g.BeginInteractive();
        g.AcceptPick(new V2(0, 0));
        g.AcceptPick(new V2(5, 0));
        vm.Drawing.MouseMove(new V2(5, 4));
        // 已画段 + 橡皮筋 ≥ 2
        Assert.True(vm.Drawing.Overlay.Preview.Count >= 2);
        g.EndInteractive();
    }

    [Fact]
    public void Dialog_LeftDown_SnapsToExistingEndpoint()
    {
        var vm = ReadyVm();
        var svc = new LineEditService();
        svc.AddCurve(vm.Project!, new Curve(new(0, 0), new(10, 0)));
        vm.Drawing.Invalidate();
        vm.Drawing.PixelSize = 0.01; // Tol = 8 * 0.01 = 0.08

        var g = vm.GeometryTool;
        g.Prepare("line", null);
        g.BeginInteractive();
        Assert.Equal(DrawTool.Select, vm.Drawing.Tool);

        // 靠近已有端点 (10,0)：PostClick 路径必须捕捉
        vm.Drawing.LeftDown(new V2(10.05, 0.04));
        Assert.Equal("10", g.X1);
        Assert.Equal("0", g.Y1);

        vm.Drawing.MouseMove(new V2(10.04, 0.03));
        Assert.NotNull(vm.Drawing.Overlay.Snap);
        Assert.Equal(SnapKind.End, vm.Drawing.Overlay.SnapKind);
        Assert.True(vm.Drawing.Overlay.Snap!.Value.Dist(new V2(10, 0)) < 1e-9);

        g.EndInteractive();
    }

    [Fact]
    public void Dialog_RubberPreview_SnapsCursorToMid()
    {
        var vm = ReadyVm();
        var svc = new LineEditService();
        svc.AddCurve(vm.Project!, new Curve(new(0, 0), new(10, 0)));
        vm.Drawing.Invalidate();
        vm.Drawing.PixelSize = 0.01;

        var g = vm.GeometryTool;
        g.Prepare("line", null);
        g.BeginInteractive();
        g.AcceptPick(new V2(0, 5));
        // 光标靠近已有边中点 (5,0)
        vm.Drawing.MouseMove(new V2(5.02, 0.03));
        Assert.Equal(SnapKind.Mid, vm.Drawing.Overlay.SnapKind);
        var seg = vm.Drawing.Overlay.Preview[0];
        Assert.True(seg[1].Dist(new V2(5, 0)) < 1e-9);
        g.EndInteractive();
    }
}
