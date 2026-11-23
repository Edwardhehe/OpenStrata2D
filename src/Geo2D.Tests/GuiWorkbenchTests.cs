using System.Windows;
using Geo2D.App.Converters;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>GUI 打磨：工作步全显（不过滤）、空格重复命令、解散网格组、工具窗位置、类型表单转换器。</summary>
public class GuiWorkbenchTests
{
    static readonly string[] TreeCategories =
    [
        "meta", "material", "geom", "geomgroup", "region", "gpoint", "gedge", "embed", "meshctl", "meshgroup",
        "struct", "section", "stemplate", "constraint", "case", "load", "combo", "target",
        "refine", "mesh", "quality"
    ];

    [Fact]
    public void WorkTabLayers_TreeAndViewport_AlwaysShowAll()
    {
        // 工作步不再过滤树/视口：任意 tab 对任意类别均全显
        foreach (var tab in new[] { WorkTabLayers.Geom, WorkTabLayers.Mesh, WorkTabLayers.Bound, WorkTabLayers.Analysis, WorkTabLayers.Result })
        {
            foreach (var cat in TreeCategories)
                Assert.True(WorkTabLayers.ShowTree(cat, tab), $"ShowTree({cat}, {tab})");
            Assert.True(WorkTabLayers.ShowPoints(tab));
            Assert.True(WorkTabLayers.ShowMesh(tab));
            Assert.True(WorkTabLayers.ShowPost(tab));
            Assert.True(WorkTabLayers.ShowBcLoad(tab));
            Assert.True(WorkTabLayers.ShowSeed(tab));
            Assert.True(WorkTabLayers.ShowStruct(tab));
        }
    }

    [Fact]
    public void SceneBuilder_ShowsPointsOnAllWorkTabs()
    {
        var p = new ProjectData();
        var l = new LineEditService();
        l.AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        var vis = new ViewportVisibility { WorkTab = WorkTabLayers.Geom };
        var g = new SceneBuilder().Build(p, null, null, vis);
        Assert.Equal(4, g.GeoPoints.Count);
        vis.WorkTab = WorkTabLayers.Mesh;
        var m = new SceneBuilder().Build(p, null, null, vis);
        Assert.Equal(4, m.GeoPoints.Count);
        // 网格页仍有自由边线组（几何场景对象不藏）
        Assert.True(m.LineGroups.Count > 0);
        Assert.True(m.LineGroups.Sum(lg => lg.Points.Count) >= 8);
    }

    [Fact]
    public void SceneBuilder_MeshTab_KeepsGeometryAndWouldShowMesh()
    {
        var p = new ProjectData();
        new LineEditService().AddCurves(p, Geom.Rect(new(0, 0), new(4, 2)));
        var vis = new ViewportVisibility { WorkTab = WorkTabLayers.Mesh };
        var s = new SceneBuilder().Build(p, null, null, vis);
        Assert.Equal(4, s.GeoPoints.Count);
        Assert.True(s.LineGroups.Count > 0);
        Assert.True(s.LineGroups.Sum(lg => lg.Points.Count) >= 8);
        // ShowMesh 全显：门控为 true（有 mesh 时才会画 MeshLines）
        Assert.True(WorkTabLayers.ShowMesh(WorkTabLayers.Mesh));
        Assert.True(WorkTabLayers.ShowMesh(WorkTabLayers.Geom));
    }

    [Fact]
    public void LastCommand_SkipsSelectAndCoords_SpaceRepeats()
    {
        var p = new ProjectData();
        var c = new DrawingController(new LineEditService(), () => p, _ => { });
        c.SetTool("Line");
        Assert.Equal("Line", c.LastCommand);
        c.Submit("0,0");
        Assert.Equal("Line", c.LastCommand);
        c.SetTool("Select");
        Assert.Equal("Line", c.LastCommand);
        c.RepeatLast();
        Assert.Equal(DrawTool.Line, c.Tool);
    }

    [Fact]
    public void Enter_AbandonsInProgressPoint_BeforeRepeat()
    {
        var p = new ProjectData();
        var c = new DrawingController(new LineEditService(), () => p, _ => { });
        c.SetTool("Line");
        c.Submit("0,0");
        c.Enter();
        c.Submit("2,0");
        c.Submit("8,0");
        Assert.Single(p.Edges);
        var cr = LineEditService.Curves(p).Values.Single();
        Assert.Equal(2, cr.A.X, 6);
        Assert.Equal(8, cr.B.X, 6);
    }

    [Fact]
    public void RecentStore_TryWindow_IgnoresTiny()
    {
        RecentStore.Windows.Remove("__t");
        RecentStore.Windows["__t"] = new[] { 12d, 34, 400, 300 };
        Assert.True(RecentStore.TryWindow("__t", out var l, out var t, out var w, out var h));
        Assert.Equal(12, l);
        Assert.Equal(34, t);
        Assert.Equal(400, w);
        Assert.Equal(300, h);
        var n = RecentStore.Windows.Count;
        RecentStore.SaveWindow("bad", 0, 0, 10, 10);
        Assert.Equal(n, RecentStore.Windows.Count);
        RecentStore.Windows.Remove("__t");
        Assert.False(RecentStore.TryWindow("__t", out _, out _, out _, out _));
    }

    [Fact]
    public void StringEqualsToVis_MatchesType()
    {
        var c = new StringEqualsToVisConverter();
        Assert.Equal(Visibility.Visible, c.Convert("disp", typeof(Visibility), "disp", null!));
        Assert.Equal(Visibility.Visible, c.Convert("BOX", typeof(Visibility), "box", null!));
        Assert.Equal(Visibility.Collapsed, c.Convert("fixed", typeof(Visibility), "disp", null!));
    }
}
