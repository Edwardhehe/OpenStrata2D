using System.Linq;
using System.Windows.Media;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>视口栅格与原点（零点）：栅格默认开、原点默认关，可分别开关，不计入包围盒。</summary>
public class ViewportGridOriginTests
{
    [Fact]
    public void Defaults_ShowGridOn_OriginOff()
    {
        var vis = new ViewportVisibility();
        Assert.True(vis.ShowGrid);
        Assert.False(vis.ShowOrigin);
    }

    [Fact]
    public void SceneBuilder_Default_DrawsGrid_NotOrigin()
    {
        var p = new ProjectData();
        new LineEditService().AddCurve(p, new Curve(new(0, 0), new(10, 0)));
        var sc = new SceneBuilder().Build(p, null, null, new ViewportVisibility());
        Assert.DoesNotContain(sc.Labels, l => l.Text == "X" || l.Text == "Y" || l.Text == "O");
        Assert.DoesNotContain(sc.LineGroups, IsOriginXAxis);
        Assert.DoesNotContain(sc.LineGroups, IsOriginYAxis);
        Assert.True(sc.LineGroups.Count >= 1); // grid still present
        Assert.Contains(sc.LineGroups, g => g.Thickness < 1.0); // minor/major grid
    }

    [Fact]
    public void SceneBuilder_ShowOrigin_DrawsAxesAndO()
    {
        var p = new ProjectData();
        new LineEditService().AddCurve(p, new Curve(new(0, 0), new(10, 0)));
        var sc = new SceneBuilder().Build(p, null, null, new ViewportVisibility { ShowOrigin = true });
        Assert.Contains(sc.Labels, l => l.Text == "X");
        Assert.Contains(sc.Labels, l => l.Text == "Y");
        Assert.Contains(sc.Labels, l => l.Text == "O");
        Assert.Contains(sc.LineGroups, IsOriginXAxis);
        Assert.Contains(sc.LineGroups, IsOriginYAxis);
    }

    [Fact]
    public void SceneBuilder_CanDisableGridAndOrigin_Independently()
    {
        var p = new ProjectData();
        new LineEditService().AddCurve(p, new Curve(new(1, 1), new(5, 1)));

        var noGrid = new ViewportVisibility { ShowGrid = false, ShowOrigin = true };
        var sc1 = new SceneBuilder().Build(p, null, null, noGrid);
        Assert.Contains(sc1.Labels, l => l.Text == "O");
        Assert.DoesNotContain(sc1.LineGroups, g => g.Thickness < 1.0);

        var noOrigin = new ViewportVisibility { ShowGrid = true, ShowOrigin = false };
        var sc2 = new SceneBuilder().Build(p, null, null, noOrigin);
        Assert.DoesNotContain(sc2.Labels, l => l.Text == "O" || l.Text == "X" || l.Text == "Y");
        Assert.True(sc2.LineGroups.Count >= 1);

        var none = new ViewportVisibility { ShowGrid = false, ShowOrigin = false };
        var sc3 = new SceneBuilder().Build(p, null, null, none);
        Assert.DoesNotContain(sc3.Labels, l => l.Text == "O");
        Assert.True(sc3.LineGroups.Count >= 1);
        Assert.DoesNotContain(sc3.LineGroups, IsOriginXAxis);
        Assert.DoesNotContain(sc3.LineGroups, IsOriginYAxis);
    }

    [Fact]
    public void SceneBuilder_Guides_DoNotInflateBounds()
    {
        var p = new ProjectData();
        new LineEditService().AddCurve(p, new Curve(new(0, 0), new(4, 0)));
        var with = new SceneBuilder().Build(p, null, null, new ViewportVisibility { ShowGrid = true, ShowOrigin = true });
        var without = new SceneBuilder().Build(p, null, null, new ViewportVisibility { ShowGrid = false, ShowOrigin = false });
        Assert.Equal(without.BoundsWidth, with.BoundsWidth, 6);
        Assert.Equal(without.BoundsHeight, with.BoundsHeight, 6);
        Assert.Equal(without.Center!.Value.X, with.Center!.Value.X, 6);
        Assert.Equal(without.Center!.Value.Y, with.Center!.Value.Y, 6);
    }

    [Fact]
    public void SceneBuilder_NullVisibility_ShowsGrid_NotOrigin()
    {
        var p = new ProjectData();
        var sc = new SceneBuilder().Build(p, null);
        Assert.DoesNotContain(sc.Labels, l => l.Text == "O" || l.Text == "X" || l.Text == "Y");
        Assert.True(sc.LineGroups.Count >= 1); // grid default on when vis null
        Assert.Contains(sc.LineGroups, g => g.Thickness < 1.0);
    }

    /// <summary>原点轴：高红或高绿，且蓝通道低。几何浅蓝（高蓝）不算轴。</summary>
    static bool IsOriginXAxis(SceneLineGroup g) => g.Color.R > 0xC0 && g.Color.G < 0x80 && g.Color.B < 0x80;

    /// <summary>原点 Y 轴：高绿、低红、低蓝。</summary>
    static bool IsOriginYAxis(SceneLineGroup g) => g.Color.G > 0xA0 && g.Color.R < 0x80 && g.Color.B < 0x90;

    [Fact]
    public void Clear_KeepsGridOriginPrefs()
    {
        var vis = new ViewportVisibility { ShowGrid = false, ShowOrigin = false };
        vis.HiddenEdges.Add(1);
        vis.Clear();
        Assert.Empty(vis.HiddenEdges);
        Assert.False(vis.ShowGrid);
        Assert.False(vis.ShowOrigin);
    }
}