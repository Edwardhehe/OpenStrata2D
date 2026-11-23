using System.Linq;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>删除/移动/复制：过滤器只限制可选类型；已选中的点/线/面均可操作；全部几何时可一次处理多种。</summary>
public class EditByFilterTests
{
    private static (DrawingController C, ProjectData P) Ctl()
    {
        var p = new ProjectData();
        var c = new DrawingController(new LineEditService(), () => p, _ => { }) { PixelSize = 0.01 };
        return (c, p);
    }

    private static void AddRect(LineEditService s, ProjectData p, double x0, double y0, double x1, double y1)
    {
        foreach (var c in Geom.Rect(new V2(x0, y0), new V2(x1, y1)))
            s.AddCurve(p, c);
    }

    [Fact]
    public void Delete_FaceOnly_RemovesRegion_KeepsBoundaryEdges()
    {
        var (c, p) = Ctl();
        var s = c.Service;
        AddRect(s, p, 0, 0, 4, 4);
        new FaceService(s).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList(), null);
        Assert.Single(p.Regions);
        var edgeCount = p.Edges.Count;

        c.Tool = DrawTool.Select;
        c.SelectionFilter = SelectionFilterKind.Face;
        c.SelectedRegions.Add(p.Regions[0].Id);
        c.DeleteSelected();

        Assert.Empty(p.Regions);
        Assert.Empty(p.Loops);
        Assert.Equal(edgeCount, p.Edges.Count); // 边界线保留
        Assert.Empty(c.SelectedRegions);
    }

    [Fact]
    public void Delete_PointFilter_DeletesIncidentFreeEdges()
    {
        var (c, p) = Ctl();
        c.Service.AddCurve(p, new Curve(new(0, 0), new(5, 0)));
        Assert.Equal(2, p.Points.Count);
        var pid = p.Points[0].Id;

        c.Tool = DrawTool.Select;
        c.SelectionFilter = SelectionFilterKind.Point;
        c.SelectedPoints.Add(pid);
        c.DeleteSelected();

        Assert.Empty(p.Edges);
        Assert.DoesNotContain(p.Points, q => q.Id == pid);
    }

    [Fact]
    public void Delete_AllFilter_DeletesMixedSelection()
    {
        var (c, p) = Ctl();
        var s = c.Service;
        AddRect(s, p, 0, 0, 4, 4);
        new FaceService(s).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList(), null);
        var free = s.AddCurve(p, new Curve(new(10, 0), new(12, 0))); // 独立线

        c.SelectionFilter = SelectionFilterKind.All;
        c.SelectedRegions.Add(p.Regions[0].Id);
        c.Selection.Add(free);
        // 再选一个独立线端点（删线后会一起清）
        c.DeleteSelected();

        Assert.Empty(p.Regions);
        Assert.DoesNotContain(p.Edges, e => e.Id == free);
        // 矩形四边仍在（面删后边界保留）
        Assert.Equal(4, p.Edges.Count);
    }

    [Fact]
    public void Delete_KeyboardDel_SameAsCommand()
    {
        var (c, p) = Ctl();
        c.Service.AddCurve(p, new Curve(new(0, 0), new(1, 0)));
        c.Selection.Add(p.Edges[0].Id);
        c.Submit("DEL");
        Assert.Empty(p.Edges);
    }

    [Fact]
    public void Move_Face_TranslatesRegionPoints()
    {
        var (c, p) = Ctl();
        var s = c.Service;
        AddRect(s, p, 0, 0, 4, 4);
        new FaceService(s).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList(), null);
        var rid = p.Regions[0].Id;
        var before = LineEditService.RegionPointIds(p, rid).Select(id => p.Points.First(q => q.Id == id))
            .Select(q => (q.Id, q.X, q.Y)).ToList();

        c.SelectionFilter = SelectionFilterKind.Face;
        c.SelectedRegions.Add(rid);
        c.Tool = DrawTool.Move;
        c.Submit("0,0");
        c.Submit("@2,3");

        foreach (var (id, x, y) in before)
        {
            var q = p.Points.First(pt => pt.Id == id);
            Assert.Equal(x + 2, q.X, 9);
            Assert.Equal(y + 3, q.Y, 9);
        }
        Assert.Single(p.Regions);
    }

    [Fact]
    public void Move_Point_TranslatesVertex()
    {
        var (c, p) = Ctl();
        c.Service.AddCurve(p, new Curve(new(0, 0), new(5, 0)));
        var pid = p.Points.First(q => q.X == 0).Id;

        c.SelectionFilter = SelectionFilterKind.Point;
        c.SelectedPoints.Add(pid);
        c.Tool = DrawTool.Move;
        c.Submit("0,0");
        c.Submit("@1,2");

        var q = p.Points.First(pt => pt.Id == pid);
        Assert.Equal(1, q.X, 9);
        Assert.Equal(2, q.Y, 9);
        var c0 = LineEditService.Curves(p).Values.First();
        Assert.Equal(new V2(1, 2), c0.A);
    }

    [Fact]
    public void Copy_Face_CreatesNewRegion()
    {
        var (c, p) = Ctl();
        var s = c.Service;
        AddRect(s, p, 0, 0, 4, 4);
        new FaceService(s).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList(), null);
        Assert.Single(p.Regions);
        var edgesBefore = p.Edges.Count;

        c.SelectionFilter = SelectionFilterKind.Face;
        c.SelectedRegions.Add(p.Regions[0].Id);
        c.Tool = DrawTool.Copy;
        c.Submit("0,0");
        c.Submit("@10,0");

        Assert.Equal(2, p.Regions.Count);
        Assert.True(p.Edges.Count > edgesBefore);
        Assert.Contains(p.Points, q => q.X > 9); // 平移后的点
    }

    [Fact]
    public void Copy_All_CopiesLineAndFaceTogether()
    {
        var (c, p) = Ctl();
        var s = c.Service;
        AddRect(s, p, 0, 0, 2, 2);
        new FaceService(s).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList(), null);
        var free = s.AddCurve(p, new Curve(new(5, 0), new(6, 0)));

        c.SelectionFilter = SelectionFilterKind.All;
        c.SelectAll();
        Assert.True(c.Selection.Count >= 5);
        Assert.Single(c.SelectedRegions);

        c.Tool = DrawTool.Copy;
        c.Submit("0,0");
        c.Submit("@0,10");

        Assert.Equal(2, p.Regions.Count);
        // 原独立线 + 复制线
        Assert.Contains(p.Edges, e => e.Id != free && LineEditService.Curves(p)[e.Id].A.Y >= 9);
    }

    [Fact]
    public void Move_All_MovesLinesPointsAndFace()
    {
        var (c, p) = Ctl();
        var s = c.Service;
        AddRect(s, p, 0, 0, 2, 2);
        new FaceService(s).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList(), null);
        s.AddCurve(p, new Curve(new(8, 0), new(9, 0)));

        c.SelectionFilter = SelectionFilterKind.All;
        c.SelectAll();
        c.Tool = DrawTool.Move;
        c.Submit("0,0");
        c.Submit("@1,0");

        Assert.All(p.Points, q => Assert.True(q.X >= 1 - 1e-9));
    }

    [Fact]
    public void Delete_EmptySelection_ShowsNeedSel()
    {
        var (c, _) = Ctl();
        c.DeleteSelected();
        Assert.False(string.IsNullOrWhiteSpace(c.LastMessage));
        Assert.DoesNotContain("NeedLine", c.LastMessage);
    }
}
