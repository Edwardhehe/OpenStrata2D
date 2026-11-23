using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

public class EditTests
{
    private static ProjectData NewP() => new();

    [Fact]
    public void AddBreakTrimExtend_OnProject()
    {
        var p = NewP(); var s = new LineEditService();
        var h = s.AddCurve(p, new Curve(new(0, 0), new(10, 0)));
        var v = s.AddCurve(p, new Curve(new(4, -2), new(4, 2)));
        Assert.Equal(2, p.Edges.Count); Assert.Equal(4, p.Points.Count);
        Assert.Equal(2, s.BreakAtIntersections(p));
        Assert.Equal(4, p.Edges.Count);
        Assert.Contains(p.Edges, e => e.Id == h); // 首段保留原 ID
        Assert.Equal(5, p.Points.Count);           // 交点共点
        var all = LineEditService.Curves(p);
        Assert.Equal(14, all.Values.Sum(c => c.Length), 9);
    }

    /// <summary>
    /// 只选一条线时，它仍应在与未选中线的交点处断开；未选中的那条保持不变。
    /// </summary>
    [Fact]
    public void BreakAtIntersections_SelectedOnly_CutsSelectedKeepsOther()
    {
        var p = NewP(); var s = new LineEditService();
        var h = s.AddCurve(p, new Curve(new(0, 0), new(10, 0)));
        var v = s.AddCurve(p, new Curve(new(5, -2), new(5, 2)));

        Assert.Equal(1, s.BreakAtIntersections(p, new[] { h }));
        Assert.Equal(3, p.Edges.Count);            // 水平线断成两段，竖线完整
        var vert = LineEditService.Curves(p)[v];
        Assert.Equal(4, vert.Length, 9);           // 竖线长度不变，未被切
        // 交点 (5,0) 已共点
        Assert.Contains(p.Points, q => Math.Abs(q.X - 5) < 1e-9 && Math.Abs(q.Y) < 1e-9);
        var totalLen = LineEditService.Curves(p).Values.Sum(c => c.Length);
        Assert.Equal(14, totalLen, 9);             // 10 + 4
    }

    [Fact]
    public void Trim_And_Extend()
    {
        var p = NewP(); var s = new LineEditService();
        var h = s.AddCurve(p, new Curve(new(0, 0), new(10, 0)));
        s.AddCurve(p, new Curve(new(4, -2), new(4, 2)));
        Assert.True(s.Trim(p, h, new(8, 0)));
        var c = LineEditService.Curves(p)[h];
        Assert.Equal(4, c.Length, 9);
        var g = s.AddCurve(p, new Curve(new(0, 5), new(2, 5)));
        s.AddCurve(p, new Curve(new(6, 0), new(6, 10)));
        Assert.True(s.Extend(p, g, new(1.9, 5)));
        Assert.Equal(6, LineEditService.Curves(p)[g].Length, 9);
    }

    [Fact]
    public void MoveCopyDelete_UndoRedo()
    {
        var p = NewP(); var s = new LineEditService();
        s.Checkpoint(p); var a = s.AddCurve(p, new Curve(new(0, 0), new(1, 0)));
        s.Checkpoint(p); s.Move(p, new[] { a }, new(5, 5));
        Assert.Equal(new V2(5, 5), LineEditService.Curves(p)[a].A);
        Assert.Equal(2, p.Points.Count);
        s.Checkpoint(p); var cp = s.Copy(p, new[] { a }, new(0, 1));
        Assert.Equal(2, p.Edges.Count);
        s.Checkpoint(p); s.Delete(p, cp);
        Assert.Single(p.Edges);
        Assert.True(s.Undo(p)); Assert.Equal(2, p.Edges.Count);
        Assert.True(s.Undo(p)); Assert.Single(p.Edges);
        Assert.True(s.Undo(p)); Assert.Equal(new V2(0, 0), LineEditService.Curves(p)[a].A);
        Assert.True(s.Redo(p)); Assert.Equal(new V2(5, 5), LineEditService.Curves(p)[a].A);
        Assert.True(s.Undo(p)); Assert.True(s.Undo(p)); Assert.Empty(p.Edges);
        Assert.False(s.Undo(p));
    }

    [Fact]
    public void Break_RegionEdge_UpdatesLoop_AndProtectsDelete()
    {
        var p = NewP(); var geo = new GeometryService(); var s = new LineEditService();
        var loop = geo.BuildLoop(p, new List<(double, double)> { (0, 0), (10, 0), (10, 5), (0, 5) });
        geo.AddLoopRegion(p, "r", null, loop);
        var bottom = loop[0];
        var ids = s.BreakAt(p, bottom, new(4, 0))!;
        Assert.Equal(2, ids.Count);
        var seq = GeometryService.ParseEdges(p.Loops[0].EdgesJson);
        Assert.Equal(5, seq.Count);
        Assert.Equal(50, GeometryService.RegionArea(p, p.Regions[0].Id), 6);
        var (d, sk) = s.Delete(p, new[] { ids[0] });
        Assert.Equal(0, d); Assert.Equal(1, sk);
        Assert.Throws<InvalidOperationException>(() => s.Trim(p, ids[0], new(1, 0)));
        // 独立线不被 EnsureTopology 回收
        s.AddCurve(p, new Curve(new(0, 2), new(10, 2)));
        geo.EnsureTopology(p);
        Assert.Contains(p.Edges, e => e.Source == "draw");
    }

    // -------------------------------------------------------------- 交互状态机
    private static (DrawingController C, ProjectData P) Ctl()
    {
        var p = NewP();
        var c = new DrawingController(new LineEditService(), () => p, _ => { }) { PixelSize = 0.01 };
        return (c, p);
    }

    [Fact]
    public void Controller_PolylineAndKeyboard()
    {
        var (c, p) = Ctl();
        c.Tool = DrawTool.Polyline;
        c.LeftDown(new(0, 0));
        c.Submit("@10,0");
        c.Submit("@5<90");
        c.Submit("C");
        Assert.Equal(3, p.Edges.Count);
        c.Undo(); Assert.Equal(2, p.Edges.Count);
        c.Redo(); Assert.Equal(3, p.Edges.Count);
    }

    [Fact]
    public void Controller_SnapToEndpoint_AndOrtho()
    {
        var (c, p) = Ctl();
        c.Tool = DrawTool.Line;
        c.LeftDown(new(0, 0)); c.LeftDown(new(10, 0));
        c.LeftDown(new(10.03, 0.02)); // 捕捉到端点 (10,0)
        c.Ortho = true;
        c.LeftDown(new(10.5, 7));     // 正交 → (10,7)
        Assert.Equal(3, p.Points.Count);
        var cs = LineEditService.Curves(p).Values.ToList();
        Assert.Contains(cs, k => k.A == new V2(10, 0) && k.B == new V2(10, 7));
    }

    [Fact]
    public void Controller_RectCircleArc_SelectMove()
    {
        var (c, p) = Ctl();
        c.SnapEnabled = false;
        c.Tool = DrawTool.Rect; c.Submit("0,0"); c.Submit("20,10");
        c.Tool = DrawTool.Circle; c.Submit("10,5"); c.Submit("2");
        c.Tool = DrawTool.Arc3P; c.Submit("0,12"); c.Submit("5,14"); c.Submit("10,12");
        Assert.Equal(4 + 4 + 1, p.Edges.Count); // 三点弧扫角 87° → 1 段
        c.Tool = DrawTool.Select;
        c.CrossingSelect = false;
        c.LeftDown(new(7, 2)); c.LeftUp(new(13, 8)); // 窗选：圆
        Assert.Equal(4, c.Selection.Count);
        c.Tool = DrawTool.Move; c.Submit("10,5"); c.Submit("@1,0");
        var cs = LineEditService.Curves(p);
        Assert.All(c.Selection, id => Assert.Equal(new V2(11, 5).X, cs[id].C!.Value.X, 9));
        c.Tool = DrawTool.Select;
        c.CrossingSelect = true;
        c.LeftDown(new(13, 8)); c.LeftUp(new(9.5, 4)); // 交叉选（工具栏开关）
        Assert.True(c.Selection.Count >= 2);
    }

    [Fact]
    public void Controller_TrimBreakExtend()
    {
        var (c, p) = Ctl();
        c.SnapEnabled = false;
        c.Tool = DrawTool.Line; c.Submit("0,0"); c.Submit("10,0");
        c.Submit("5,-3"); c.Submit("5,6");
        c.Submit("0,5"); c.Submit("2,5");
        c.Tool = DrawTool.Trim; c.LeftDown(new(8, 0));
        Assert.Equal(5, LineEditService.Curves(p).Values.Where(k => k.A.Y == 0 && k.B.Y == 0).Sum(k => k.Length), 9);
        c.Tool = DrawTool.Extend; c.LeftDown(new(1.9, 5));
        Assert.Contains(LineEditService.Curves(p).Values, k => k.A == new V2(0, 5) && k.B == new V2(5, 5));
        c.Tool = DrawTool.Break; c.LeftDown(new(5, -1.5));
        Assert.Equal(4, p.Edges.Count);
    }
}

public class BreakPropagationTests
{
    [Fact]
    public void Break_CopiesConstraints_AndSplitsTrapezoidLoad()
    {
        var p = new ProjectData(); var geo = new GeometryService(); var s = new LineEditService();
        var loop = geo.BuildLoop(p, new List<(double, double)> { (0, 0), (10, 0), (10, 5), (0, 5) });
        geo.AddLoopRegion(p, "r", null, loop);
        var bottom = loop[0]; var top = Math.Abs(loop[2]);
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "fix", Target = $"E{bottom}", Type = "fixed" });
        p.Loads.Add(new LoadModel { Id = 1, Name = "q", Type = "edge_pressure", Target = $"E{top}", Q1 = 0, Q2 = 100 });
        s.Checkpoint(p);
        s.BreakAt(p, bottom, new(4, 0));
        var ids = s.BreakAt(p, top, new(2.5, 5))!; // top 方向 (10,5)->(0,5)：t=0.75
        Assert.Equal(2, p.Constraints.Count);
        Assert.Equal(2, p.Loads.Count);
        // 合力 = Σ (q1+q2)/2 * L 不变 = 50 * 10
        var cs = LineEditService.Curves(p);
        double F = p.Loads.Sum(l => (l.Q1!.Value + l.Q2!.Value) / 2 * cs[long.Parse(l.Target[1..])].Length);
        Assert.Equal(500, F, 9);
        Assert.True(s.Undo(p));
        Assert.Single(p.Constraints); Assert.Single(p.Loads);
    }
}
