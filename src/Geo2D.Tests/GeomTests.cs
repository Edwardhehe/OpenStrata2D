using Geo2D.App.Geometry;
using Xunit;

namespace Geo2D.Tests;

public class GeomTests
{
    private const double T = 1e-9;
    private static void Near(V2 a, V2 b, double tol = 1e-9) => Assert.True(a.Dist(b) < tol, $"{a} != {b}");

    [Fact]
    public void LineLine_Intersection()
    {
        var a = new Curve(new(0, 0), new(10, 0));
        var b = new Curve(new(4, -3), new(4, 5));
        var x = Assert.Single(Geom.Intersect(a, b));
        Near(x.P, new(4, 0));
        Assert.Equal(0.4, x.Ta, 9);
        Assert.Equal(3.0 / 8, x.Tb, 9);
    }

    [Fact]
    public void LineLine_ParallelAndOutOfRange()
    {
        Assert.Empty(Geom.Intersect(new Curve(new(0, 0), new(1, 0)), new Curve(new(0, 1), new(1, 1))));
        Assert.Empty(Geom.Intersect(new Curve(new(0, 0), new(1, 0)), new Curve(new(2, -1), new(2, 1))));
    }

    [Fact]
    public void LineArc_Intersection()
    {
        // 圆心原点 r=5，第一象限 90° 弧（5,0)->(0,5)
        var arc = new Curve(new(5, 0), new(0, 5), new(0, 0));
        var l = new Curve(new(0, 3), new(10, 3));
        var x = Assert.Single(Geom.Intersect(l, arc));
        Near(x.P, new(4, 3));
        // 直线另一交点 (-4,3) 不在弧上
        var l2 = new Curve(new(-10, 3), new(10, 3));
        Assert.Single(Geom.Intersect(l2, arc));
    }

    [Fact]
    public void ArcArc_Intersection()
    {
        var a = new Curve(new(5, 0), new(0, 5), new(0, 0));      // r=5 at origin, Q1
        var b = new Curve(new(6, 5), new(1, 0), new(6, 0));      // r=5 at (6,0), 左上 90°
        var xs = Geom.Intersect(a, b);
        var x = Assert.Single(xs);
        Near(x.P, new(3, 4));
    }

    [Fact]
    public void Arc3P_SplitsIntoMinorArcs()
    {
        // 半圆：(-5,0) -> (0,5) -> (5,0)，顺时针 180° → 2 段 ≤90°
        var arc = Geom.Arc3P(new(-5, 0), new(0, 5), new(5, 0))!;
        Assert.Equal(2, arc.Count);
        Assert.All(arc, c => Assert.True(Math.Abs(c.Sweep) <= Math.PI / 2 + 1e-9));
        Near(arc[0].A, new(-5, 0)); Near(arc[^1].B, new(5, 0)); Near(arc[0].B, new(0, 5));
        // 270° 大弧 → 3 段
        var big = Geom.Arc3P(new(5, 0), new(-5, 0), new(0, -5))!;
        Assert.Equal(3, big.Count);
        Assert.Equal(1.5 * Math.PI * 5, big.Sum(c => c.Length), 6);
        Assert.Null(Geom.Arc3P(new(0, 0), new(1, 1), new(2, 2)));
    }

    [Fact]
    public void Circle_FourQuarterArcs()
    {
        var c = Geom.Circle(new(1, 2), 3);
        Assert.Equal(4, c.Count);
        Assert.Equal(2 * Math.PI * 3, c.Sum(x => x.Length), 9);
        Near(c[0].A, c[3].B);
    }

    [Fact]
    public void ArcCSE_CounterClockwise()
    {
        var a = Geom.ArcCSE(new(5, 0), new(0, 0), new(0, 10))!; // 90° 逆时针，终点只取方向
        var s = Assert.Single(a);
        Near(s.B, new(0, 5));
        Assert.True(s.Sweep > 0);
    }

    [Fact]
    public void SplitAt_Break()
    {
        var c = new Curve(new(0, 0), new(10, 0));
        var parts = Geom.SplitAt(c, new[] { 0.7, 0.3, 0.3, 0.0 });
        Assert.Equal(3, parts.Count);
        Near(parts[0].B, new(3, 0)); Near(parts[1].B, new(7, 0)); Near(parts[2].B, new(10, 0));
        var arc = new Curve(new(5, 0), new(0, 5), new(0, 0));
        var ap = Geom.SplitAt(arc, new[] { 0.5 });
        Near(ap[0].B, new(5 / Math.Sqrt(2), 5 / Math.Sqrt(2)));
        Assert.Equal(arc.Length, ap.Sum(x => x.Length), 9);
    }

    [Fact]
    public void Trim_RemovesPickedSegment()
    {
        var c = new Curve(new(0, 0), new(10, 0));
        var cutters = new[] { new Curve(new(3, -1), new(3, 1)), new Curve(new(7, -1), new(7, 1)) };
        var keep = Geom.Trim(c, new(5, 0.1), cutters)!;
        Assert.Equal(2, keep.Count);
        Near(keep[0].B, new(3, 0)); Near(keep[1].A, new(7, 0));
        var keep2 = Geom.Trim(c, new(9, 0), cutters)!;
        var k2 = Assert.Single(keep2);          // 剩余部分不在交点处被拆碎
        Near(k2.A, new(0, 0)); Near(k2.B, new(7, 0));
        Assert.Null(Geom.Trim(c, new(5, 0), new[] { new Curve(new(20, -1), new(20, 1)) }));
    }

    [Fact]
    public void Trim_ArcWithLine()
    {
        var arc = new Curve(new(5, 0), new(0, 5), new(0, 0));
        var keep = Geom.Trim(arc, new(4.9, 0.5), new[] { new Curve(new(0, 3), new(10, 3)) })!;
        var k = Assert.Single(keep);
        Near(k.A, new(4, 3)); Near(k.B, new(0, 5));
    }

    [Fact]
    public void Extend_LineToBoundary()
    {
        var c = new Curve(new(0, 0), new(4, 0));
        var b = new[] { new Curve(new(10, -5), new(10, 5)), new Curve(new(7, -5), new(7, 5)), new Curve(new(-3, -5), new(-3, 5)) };
        var r = Assert.Single(Geom.Extend(c, new(3.9, 0), b)!);
        Near(r.A, new(0, 0)); Near(r.B, new(7, 0));
        var r2 = Assert.Single(Geom.Extend(c, new(0.1, 0), b)!);
        Near(r2.A, new(-3, 0));
        Assert.Null(Geom.Extend(c, new(3.9, 0), new[] { new Curve(new(10, 1), new(10, 5)) }));
        // 延伸到圆弧
        var arc = new Curve(new(10, 0), new(0, 10), new(0, 0));
        var r3 = Assert.Single(Geom.Extend(new Curve(new(0, 1), new(2, 1)), new(2, 1), new[] { arc })!);
        Near(r3.B, new(Math.Sqrt(99), 1));
    }

    [Fact]
    public void Extend_Arc()
    {
        var arc = new Curve(new(5, 0), new(5 * Math.Cos(0.5), 5 * Math.Sin(0.5)), new(0, 0));
        var res = Geom.Extend(arc, arc.B, new[] { new Curve(new(-10, 4), new(10, 4)) })!;
        Near(res[^1].B, new(3, 4));
        Near(res[0].A, new(5, 0));
    }

    [Fact]
    public void MoveAndCopy_Translate()
    {
        var c = new Curve(new(1, 1), new(2, 3), null);
        var m = c.Move(new(10, -1));
        Near(m.A, new(11, 0)); Near(m.B, new(12, 2));
        var arc = new Curve(new(5, 0), new(0, 5), new(0, 0)).Move(new(1, 1));
        Near(arc.C!.Value, new(1, 1)); Assert.Equal(5, arc.R, 9);
    }

    [Fact]
    public void Snap_PriorityAndGrid()
    {
        var cs = new List<Curve> { new(new(0, 0), new(10, 0)), new(new(5, -5), new(5, 5)) };
        var s1 = Geom.Snap(new(0.2, 0.1), 0.5, cs, SnapModes.All, 1);
        Assert.Equal(SnapKind.End, s1.Kind); Near(s1.P, new(0, 0));
        var s2 = Geom.Snap(new(5.2, 0.2), 0.5, cs, SnapModes.All, 1);
        Assert.Equal(SnapKind.Intersection, s2.Kind); Near(s2.P, new(5, 0));
        var s3 = Geom.Snap(new(2.1, 0.1), 0.5, new List<Curve> { new(new(0, 0), new(4, 0)) }, SnapModes.All, 0);
        Assert.Equal(SnapKind.Mid, s3.Kind); Near(s3.P, new(2, 0));
    }

    [Fact]
    public void Snap_Nearest_AfterHigherPriority()
    {
        var cs = new List<Curve> { new(new(0, 0), new(10, 0)) };
        // Near segment body (not end/mid): nearest on curve
        var n = Geom.Snap(new(3.0, 0.2), 0.5, cs, SnapModes.All, 0);
        Assert.Equal(SnapKind.Nearest, n.Kind);
        Near(n.P, new(3, 0));
        // End still wins over nearest when both in tol
        var e = Geom.Snap(new(0.1, 0.1), 0.5, cs, SnapModes.All, 0);
        Assert.Equal(SnapKind.End, e.Kind);
        Near(e.P, new(0, 0));
    }

    [Fact]
    public void Snap_GridAndNone()
    {
        var cs = new List<Curve> { new(new(0, 0), new(10, 0)) };
        var g = Geom.Snap(new(3.1, 2.9), 0.2, cs, SnapModes.All, 1);
        Assert.Equal(SnapKind.Grid, g.Kind); Near(g.P, new(3, 3));
        var n = Geom.Snap(new(3.1, 2.9), 0.2, cs, SnapModes.End | SnapModes.Mid, 1);
        Assert.Equal(SnapKind.None, n.Kind);
    }

    [Theory]
    [InlineData("3,4", 3, 4)]
    [InlineData(" -1.5 , 2e1 ", -1.5, 20)]
    [InlineData("@2,-1", 12, 9)]
    [InlineData("@5<90", 10, 15)]
    [InlineData("@2<180", 8, 10)]
    [InlineData("10<0", 10, 0)]
    public void ParseCoord_AbsRelPolar(string s, double x, double y)
    {
        var p = Geom.ParseCoord(s, new V2(10, 10))!.Value;
        Near(p, new(x, y), 1e-9);
    }

    [Fact]
    public void ParseCoord_Invalid()
    {
        Assert.Null(Geom.ParseCoord("abc", null));
        Assert.Null(Geom.ParseCoord("@1,2", null));
        Assert.Null(Geom.ParseCoord("1,2,3", null));
    }

    [Fact]
    public void Ortho_KeepsDominantAxis()
    {
        Near(Geom.Ortho(new(0, 0), new(5, 1)), new(5, 0));
        Near(Geom.Ortho(new(0, 0), new(1, -5)), new(0, -5));
    }

    [Fact]
    public void BoxSelection_WindowVsCrossing()
    {
        var c = new Curve(new(0, 0), new(10, 0));
        Assert.False(Geom.InsideBox(c, new(-1, -1), new(5, 1)));
        Assert.True(Geom.CrossesBox(c, new(-1, -1), new(5, 1)));
        Assert.True(Geom.InsideBox(c, new(-1, -1), new(11, 1)));
        Assert.True(Geom.CrossesBox(c, new(4, -1), new(6, 1)));  // 框内无端点也算交叉
        Assert.False(Geom.CrossesBox(c, new(4, 1), new(6, 2)));
    }
}
