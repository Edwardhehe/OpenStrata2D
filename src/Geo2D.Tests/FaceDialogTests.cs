using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>MIDAS「生成面」对话框：选择线路径、挖孔、误差、几何组、淡色填充三角化。</summary>
public class FaceDialogTests
{
    private static MainViewModel ReadyVm()
    {
        var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
        return vm;
    }

    [Fact]
    public void OpenFaceWindow_ShowsFaceDialog()
    {
        var vm = ReadyVm();
        string? shown = null;
        vm.ShowWindow = n => shown = n;
        vm.OpenFaceWindowCommand.Execute(null);
        Assert.Equal("face", shown);
        Assert.True(vm.Drawing.FaceDeferGenerate);
        Assert.Equal(Loc.Get("Face.Dlg.Method.SelectLines"), vm.FaceTool.Method.ToString());
    }

    [Fact]
    public void SelectLines_DefersGenerate_UntilApply()
    {
        var vm = ReadyVm();
        var p = vm.Project!;
        var lines = new LineEditService();
        // keep Drawing's service in sync: Drawing uses Main's LineEditService
        lines = vm.Drawing.Service;
        lines.AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        var ft = vm.FaceTool;
        ft.BeginInteractive();
        ft.SelectLinesCommand.Execute(null);
        Assert.Equal(DrawTool.Face, vm.Drawing.Tool);
        Assert.True(vm.Drawing.FaceDeferGenerate);

        foreach (var e in p.Edges) vm.Drawing.Selection.Add(e.Id);
        Assert.Equal(4, ft.SelectedLineCount);
        // box-select style: without Apply, no regions yet
        Assert.Empty(p.Regions);

        Assert.True(ft.ApplyCommand.CanExecute(null));
        ft.ApplyCommand.Execute(null);
        Assert.Single(p.Regions);
        Assert.Equal(50, GeometryService.RegionArea(p, p.Regions[0].Id), 9);
        Assert.Contains("生成面", ft.Message);
    }

    [Fact]
    public void Confirm_Closes_And_AssignsGeomGroup()
    {
        var vm = ReadyVm();
        var p = vm.Project!;
        vm.Drawing.Service.AddCurves(p, Geom.Rect(new(0, 0), new(4, 4)));
        var ft = vm.FaceTool;
        ft.BeginInteractive();
        ft.GeomGroup = "组-A";
        foreach (var e in p.Edges) vm.Drawing.Selection.Add(e.Id);
        bool closed = false;
        ft.RequestClose = () => closed = true;
        ft.ConfirmCommand.Execute(null);
        Assert.True(closed);
        Assert.Single(p.Regions);
        Assert.Equal("组-A", p.Regions[0].Layer);
    }

    [Fact]
    public void NestedRectInRect_BoxSelect_CreatesHole()
    {
        var vm = ReadyVm();
        var p = vm.Project!;
        var l = vm.Drawing.Service;
        l.AddCurves(p, Geom.Rect(new(0, 0), new(20, 10)));
        l.AddCurves(p, Geom.Rect(new(5, 3), new(8, 6)));
        foreach (var e in p.Edges) vm.Drawing.Selection.Add(e.Id);
        vm.Drawing.FaceDeferGenerate = true;
        vm.Drawing.FacesFromSelection();
        // 外矩形挖内矩形孔，不单独生成内面
        Assert.Single(p.Regions);
        Assert.Single(p.Loops, q => q.Role == "hole");
        Assert.Equal(20 * 10 - 3 * 3, GeometryService.RegionArea(p, p.Regions[0].Id), 9);
        Assert.Equal(1, vm.Drawing.LastFaceReport!.HolesAdded);
    }

    [Fact]
    public void NestedCircleInRect_CreatesHole()
    {
        var (p, l, f) = (new ProjectData(), new LineEditService(), (FaceService?)null);
        f = new FaceService(l);
        l.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
        l.AddCurves(p, Geom.Circle(new(10, -5), 2));
        var r = f.FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        Assert.Equal(1, r.Created);
        Assert.Equal(1, r.HolesAdded);
        Assert.Single(p.Regions);
        Assert.Single(p.Loops, q => q.Role == "hole");
    }

    [Fact]
    public void Tolerance_MergesNearEndpoints_ThenFaces()
    {
        var p = new ProjectData();
        var l = new LineEditService();
        var f = new FaceService(l);
        // 近接但不共点的矩形：右下角缺口 1e-5
        l.AddCurve(p, new Curve(new(0, 0), new(10, 0)));
        l.AddCurve(p, new Curve(new(10, 0), new(10, 5)));
        l.AddCurve(p, new Curve(new(10, 5), new(0, 5)));
        l.AddCurve(p, new Curve(new(0, 5), new(0, 1e-5))); // 距 (0,0) 仅 1e-5
        var fail = f.FacesFromLines(p, p.Edges.Select(e => e.Id).ToList(), null, 1e-9);
        Assert.True(fail.Created == 0 || fail.OpenEdges.Count > 0 || p.Regions.Count == 0);
        // 用较大误差应成环
        p = new ProjectData();
        l = new LineEditService();
        f = new FaceService(l);
        l.AddCurve(p, new Curve(new(0, 0), new(10, 0)));
        l.AddCurve(p, new Curve(new(10, 0), new(10, 5)));
        l.AddCurve(p, new Curve(new(10, 5), new(0, 5)));
        l.AddCurve(p, new Curve(new(0, 5), new(0, 1e-5)));
        var ok = f.FacesFromLines(p, p.Edges.Select(e => e.Id).ToList(), null, 1e-4);
        Assert.Equal(1, ok.Created);
        Assert.Single(p.Regions);
    }

    [Fact]
    public void SceneBuilder_FillsGeneratedFaces_BeforeMesh()
    {
        var p = new ProjectData();
        var l = new LineEditService();
        var ids = l.AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        new FaceService(l).FacesFromLines(p, ids);
        Assert.Single(p.Regions);
        var scene = new SceneBuilder().Build(p, null);
        Assert.NotEmpty(scene.FillGroups);
        Assert.True(scene.FillGroups.Sum(g => g.Triangles.Count) >= 3);
    }


    [Fact]
    public void PolygonFill_CircleHole_NoDeepIntrusion_AreaClose()
    {
        // 外环耳切 + 孔向细分：质心不入孔，且无明显锯齿深侵入；面积贴近外-孔
        var outer = new[] { new V2(0, 0), new V2(20, 0), new V2(20, 20), new V2(0, 20) };
        var c = new V2(10, 10);
        const double r = 3;
        const int n = 48;
        var hole = Enumerable.Range(0, n)
            .Select(i => new V2(c.X + r * Math.Cos(2 * Math.PI * i / n), c.Y + r * Math.Sin(2 * Math.PI * i / n)))
            .ToList();
        var tris = PolygonFill.Triangulate(outer, new[] { hole });
        Assert.True(tris.Count >= 3);

        double fillArea = 0;
        double maxIntrusion = 0; // 顶点深入孔内的最大深度（相对半径）
        for (int i = 0; i + 2 < tris.Count; i += 3)
        {
            var a = new V2(tris[i].X, tris[i].Y);
            var b = new V2(tris[i + 1].X, tris[i + 1].Y);
            var cc = new V2(tris[i + 2].X, tris[i + 2].Y);
            fillArea += Math.Abs((b - a).Cross(cc - a)) * 0.5;
            var cx = (a.X + b.X + cc.X) / 3;
            var cy = (a.Y + b.Y + cc.Y) / 3;
            Assert.False(FaceFinder.PointInPolygon(new V2(cx, cy), hole));
            foreach (var p in new[] { a, b, cc })
            {
                double d = p.Dist(c);
                if (d < r) maxIntrusion = Math.Max(maxIntrusion, r - d);
            }
        }
        // 细分叶子边长远小于半径：侵入应 < 5% r（粗网格时常 > 20% r）
        Assert.True(maxIntrusion < 0.05 * r, $"intrusion {maxIntrusion} too large for r={r}");
        double expected = 20 * 20 - Math.PI * r * r;
        Assert.InRange(fillArea, expected * 0.92, expected * 1.05);
    }

    [Fact]
    public void PolygonFill_OuterWithHole_DropsInnerTriangles()
    {
        var outer = new[] { new V2(0, 0), new V2(10, 0), new V2(10, 10), new V2(0, 10) };
        var hole = new[] { new V2(3, 3), new V2(7, 3), new V2(7, 7), new V2(3, 7) };
        var tris = PolygonFill.Triangulate(outer, new[] { hole });
        Assert.True(tris.Count >= 3);
        // no triangle centroid inside hole
        for (int i = 0; i + 2 < tris.Count; i += 3)
        {
            var cx = (tris[i].X + tris[i + 1].X + tris[i + 2].X) / 3;
            var cy = (tris[i].Y + tris[i + 1].Y + tris[i + 2].Y) / 3;
            Assert.False(FaceFinder.PointInPolygon(new V2(cx, cy), hole));
        }
    }
}
