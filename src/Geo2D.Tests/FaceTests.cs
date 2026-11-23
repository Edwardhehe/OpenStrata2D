using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

public class FaceTests
{
    private static (ProjectData P, LineEditService L, FaceService F) New()
    {
        var p = new ProjectData(); var l = new LineEditService();
        return (p, l, new FaceService(l));
    }
    private static List<long> All(ProjectData p) => p.Edges.Select(e => e.Id).ToList();
    private static HashSet<long> OuterEdges(ProjectData p, long rid) =>
        GeometryService.ParseEdges(p.Loops.First(l => l.RegionId == rid && l.Role == "outer").EdgesJson).Select(Math.Abs).ToHashSet();

    [Fact]
    public void Rectangle_OneFace_NoAutoMaterial()
    {
        var (p, l, f) = New();
        l.AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        var r = f.FacesFromLines(p, All(p));
        Assert.Equal(1, r.Created); Assert.Empty(r.OpenEdges);
        Assert.Single(p.Regions);
        Assert.Null(p.Regions[0].MaterialId); // 面几何不挂材料
        Assert.Null(p.Regions[0].MeshGroup);
        Assert.Null(p.Regions[0].Layer);
        Assert.Equal(50, GeometryService.RegionArea(p, p.Regions[0].Id), 9);
        // 再次生成：重复跳过
        var r2 = f.FacesFromLines(p, All(p));
        Assert.Equal(0, r2.Created); Assert.Equal(1, r2.Skipped); Assert.Single(p.Regions);
    }

    [Fact]
    public void TwoLayers_ShareLine()
    {
        var (p, l, f) = New();
        l.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
        l.AddCurve(p, new Curve(new(0, -4), new(20, -4)));
        var r = f.FacesFromLines(p, All(p));
        Assert.Equal(2, r.Created); Assert.Empty(r.OpenEdges);
        var a = p.Regions.Select(x => GeometryService.RegionArea(p, x.Id)).OrderBy(x => x).ToList();
        Assert.Equal(80, a[0], 9); Assert.Equal(120, a[1], 9);
        var shared = OuterEdges(p, p.Regions[0].Id).Intersect(OuterEdges(p, p.Regions[1].Id)).ToList();
        Assert.Single(shared); // 共用同一条几何边 → 剖分共节点
    }

    [Fact]
    public void Rectangle_With_CircleHole()
    {
        var (p, l, f) = New();
        l.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
        l.AddCurves(p, Geom.Circle(new(10, -5), 2));
        var r = f.FacesFromLines(p, All(p));
        // 框选外+内：只生成带孔外面，不单独生成圆面
        Assert.Equal(1, r.Created); Assert.Equal(1, r.HolesAdded);
        Assert.Single(p.Regions);
        var ring = p.Regions[0];
        Assert.Single(p.Loops, q => q.RegionId == ring.Id && q.Role == "hole");
        Assert.Equal(200 - Math.PI * 4, GeometryService.RegionArea(p, ring.Id), 4);
        var holeEdges = GeometryService.ParseEdges(p.Loops.Single(q => q.Role == "hole").EdgesJson).Select(Math.Abs).ToHashSet();
        Assert.True(holeEdges.Count >= 1);
    }

    [Fact]
    public void Excavation_With_DanglingLines()
    {
        var (p, l, f) = New();
        l.AddCurves(p, Geom.Rect(new(0, -20), new(30, 0)));
        l.AddCurve(p, new Curve(new(10, 0), new(10, -8)));
        l.AddCurve(p, new Curve(new(10, -8), new(20, -8)));
        l.AddCurve(p, new Curve(new(20, 0), new(20, -12)));    // 右坑壁兼桩：坑底以下为悬挂段
        var free = l.AddCurve(p, new Curve(new(25, -3), new(28, -3))); // 孤立线
        var r = f.FacesFromLines(p, All(p));
        Assert.True(r.Created == 2, r.Message + string.Join(" | ", p.Edges.Select(e => e.Id + ":" + e.StartId + "-" + e.EndId)));
        Assert.Contains(free, r.OpenEdges);
        Assert.Equal(2, r.OpenEdges.Count); // 孤立线 + 桩下段
        var a = p.Regions.Select(x => GeometryService.RegionArea(p, x.Id)).OrderBy(x => x).ToList();
        Assert.Equal(80, a[0], 9); Assert.Equal(520, a[1], 9);
        Assert.Contains("未闭合", r.Message);
    }

    [Fact]
    public void CrossingLines_SplitAutomatically()
    {
        var (p, l, f) = New();
        l.AddCurves(p, Geom.Rect(new(0, 0), new(10, 10)));
        l.AddCurves(p, Geom.Rect(new(5, 5), new(15, 15)));
        l.AddCurve(p, new Curve(new(-2, 2), new(12, 2))); // 穿出外框的线：中段把面一分为二，两端外段悬挂
        var r = f.FacesFromLines(p, All(p));
        Assert.True(r.SplitEdges > 0);
        var a = p.Regions.Select(x => GeometryService.RegionArea(p, x.Id)).OrderBy(x => x).ToList();
        Assert.Equal(4, r.Created);
        Assert.Equal(new[] { 25.0, 75.0, 75.0 }.Sum(), a.Sum(), 9);
        Assert.Equal(2, r.OpenEdges.Count);
    }

    [Fact]
    public void ArcBoundary_FaceArea()
    {
        var (p, l, f) = New();
        l.AddCurve(p, new Curve(new(-5, 0), new(5, 0)));
        l.AddCurves(p, Geom.Arc3P(new(5, 0), new(0, 5), new(-5, 0))!);
        f.FacesFromLines(p, All(p));
        Assert.Single(p.Regions);
        Assert.Equal(Math.PI * 25 / 2, GeometryService.RegionArea(p, p.Regions[0].Id), 4);
    }

    /// <summary>
    /// 工具栏直接点「生成面」（未经对话框）时，新面应归入当前几何组，
    /// 不能把 regions.layer 留成 NULL。
    /// </summary>
    [Fact]
    public void FacesFromSelection_WithoutDialog_WritesGeomGroup()
    {
        var (p, l, _) = New();
        var d = new DrawingController(l, () => p, _ => { });
        l.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)), "draw", GeomGroups.Default);
        foreach (var id in All(p)) d.Selection.Add(id);
        Assert.Null(d.FaceGeomGroup);                 // 未走对话框
        d.FacesFromSelection();

        var r = Assert.Single(p.Regions);
        Assert.Equal(GeomGroups.Default, r.Layer);
        // 与同组的面/边一致
        Assert.All(p.Edges, e => Assert.Equal(GeomGroups.Default, e.Layer));
    }

    [Fact]
    public void ExistingRegion_GetsHole_And_UndoRedo()
    {
        var (p, l, f) = New();
        var d = new DrawingController(l, () => p, _ => { });
        l.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
        foreach (var id in All(p)) d.Selection.Add(id);
        d.FacesFromSelection();
        Assert.Single(p.Regions);
        l.AddCurves(p, Geom.Circle(new(10, -5), 2));
        foreach (var id in All(p)) d.Selection.Add(id);
        d.FacesFromSelection();
        // 已有外面后再框选全部：只挖孔，不生成圆面
        Assert.Single(p.Regions);
        Assert.Single(p.Loops, q => q.Role == "hole");
        d.Undo();
        Assert.Single(p.Regions); Assert.DoesNotContain(p.Loops, q => q.Role == "hole");
        d.Redo();
        Assert.Single(p.Regions);
        Assert.Single(p.Loops, q => q.Role == "hole");
        d.Undo(); d.Undo();
        Assert.Empty(p.Regions);
    }
}
