using System.Linq;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 框选「全部几何」时的选择语义：选择必须跟随用户框到的线，
/// 不能因为共用的端点被一起选中而连带删除/移动未选中的线。
/// </summary>
public class DrawingSelectionScopeTests
{
    /// <summary>水平线 (0,0)-(10,0) 与竖线 (10,0)-(10,5)，共端点 (10,0)。</summary>
    private static (ProjectData P, DrawingController C, long H, long V) TwoLines()
    {
        var p = new ProjectData();
        var c = new DrawingController(new LineEditService(), () => p, _ => { }) { PixelSize = 0.01 };
        var h = c.Service.AddCurve(p, new Curve(new(0, 0), new(10, 0)));
        var v = c.Service.AddCurve(p, new Curve(new(10, 0), new(10, 5)));
        return (p, c, h, v);
    }

    /// <summary>用左右键模拟一次窗选（完全包含），框只罩住水平线。</summary>
    private static void BoxAroundHorizontal(DrawingController c)
    {
        c.CrossingSelect = false;   // 窗选：交叉选会把跨过框的竖线也算进来
        c.LeftDown(new V2(-1, -0.6));
        c.LeftUp(new V2(11, 0.6));
    }

    [Fact]
    public void BoxSelect_DoesNotPullInSharedEndpointOfUnselectedEdge()
    {
        var (p, c, h, v) = TwoLines();
        BoxAroundHorizontal(c);

        Assert.Contains(h, c.Selection);
        Assert.DoesNotContain(v, c.Selection);
        // 共端点 (10,0) 同时属于未选中的竖线，不应进点选择集。
        var shared = p.Points.Single(q => Math.Abs(q.X - 10) < 1e-9 && Math.Abs(q.Y) < 1e-9);
        Assert.DoesNotContain(shared.Id, c.SelectedPoints);
    }

    [Fact]
    public void Delete_AfterBoxSelect_KeepsUnselectedCoplanarEdge()
    {
        var (p, c, _, v) = TwoLines();
        BoxAroundHorizontal(c);
        c.DeleteSelected();

        var left = Assert.Single(p.Edges);
        Assert.Equal(v, left.Id);
        // 竖线两端仍在，未被 CleanPoints 收走。
        Assert.Contains(p.Points, q => Math.Abs(q.X - 10) < 1e-9 && Math.Abs(q.Y) < 1e-9);
        Assert.Contains(p.Points, q => Math.Abs(q.X - 10) < 1e-9 && Math.Abs(q.Y - 5) < 1e-9);
    }

    [Fact]
    public void Move_AfterBoxSelect_KeepsUnselectedEdgeEndpoints()
    {
        var (p, c, _, v) = TwoLines();
        BoxAroundHorizontal(c);
        c.SetTool("move");
        c.LeftDown(new V2(0, 0));       // 基点
        c.LeftUp(new V2(0, 0));
        c.LeftDown(new V2(0, 2));       // 目标：上移 2
        c.LeftUp(new V2(0, 2));

        // 水平线移到 y=2；竖线保持 (10,0)-(10,5)。
        var vert = p.Edges.Single(e => e.Id == v);
        var a = p.Points.Single(q => q.Id == vert.StartId);
        var b = p.Points.Single(q => q.Id == vert.EndId);
        Assert.Equal(0, Math.Min(a.Y, b.Y), 9);
        Assert.Equal(5, Math.Max(a.Y, b.Y), 9);
        Assert.All(new[] { a, b }, q => Assert.Equal(10, q.X, 9));
    }

    [Fact]
    public void BoxSelect_WholeSelection_StillSelectsEndpoints()
    {
        // 两条线都在框内时，端点应正常进入点选择集（不误伤正常框选）。
        var (p, c, h, v) = TwoLines();
        c.CrossingSelect = false;
        c.LeftDown(new V2(-1, -1));
        c.LeftUp(new V2(11, 6));
        Assert.Contains(h, c.Selection);
        Assert.Contains(v, c.Selection);
        Assert.Equal(p.Points.Count, c.SelectedPoints.Count);
    }
}
