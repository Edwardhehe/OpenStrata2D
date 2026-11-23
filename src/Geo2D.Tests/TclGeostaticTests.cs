using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>施工阶段初始地应力：K0 在材料写得进应力时采用；斜坡再平衡不平衡力。</summary>
public class TclGeostaticTests
{
    [Fact]
    public void Resolve_ElasticRequestsK0_FallsBackToGravity()
    {
        var c = TclGeostatic.Resolve("k0", soilsSupportK0: false, surfaceLevel: true);
        Assert.Equal(TclGeostatic.Kind.K0, c.Requested);
        Assert.Equal(TclGeostatic.Kind.Gravity, c.Effective);
        Assert.Equal("material", c.Fallback);
        Assert.Equal("gravity", c.TclName);
    }

    [Fact]
    public void Resolve_SlopedHs_KeepsK0AndRampsImbalance()
    {
        var c = TclGeostatic.Resolve("k0", soilsSupportK0: true, surfaceLevel: false);
        Assert.Equal(TclGeostatic.Kind.K0, c.Effective);
        Assert.Equal("slope", c.Fallback);
        Assert.True(c.NilStep);
    }

    [Fact]
    public void Resolve_LevelMc_KeepsK0()
    {
        var c = TclGeostatic.Resolve("k0", soilsSupportK0: true, surfaceLevel: true);
        Assert.Equal(TclGeostatic.Kind.K0, c.Effective);
        Assert.Equal("", c.Fallback);
    }

    [Fact]
    public void Surface_FlatIsLevel_SlopeIsNot()
    {
        var flat = new Dictionary<int, (double X, double Y)>
        {
            [1] = (0, 0), [2] = (2, 0), [3] = (2, 1), [4] = (0, 1),
        };
        Assert.True(TclGeostatic.SurfaceIsLevel(flat));
        var slope = new Dictionary<int, (double X, double Y)>
        {
            [1] = (0, 0), [2] = (2, 0), [3] = (2, 2), [4] = (0, 1),
        };
        Assert.False(TclGeostatic.SurfaceIsLevel(slope));
    }

    [Fact]
    public void Overburden_FlatQuad_MatchesRhoGDepth()
    {
        var points = new Dictionary<int, (double X, double Y)>
        {
            [1] = (0, 0), [2] = (1, 0), [3] = (1, 1), [4] = (0, 1),
        };
        var cells = new List<(int Tag, IReadOnlyList<int> Conn, long RegionId)>
        {
            (1, new[] { 1, 2, 3, 4 }, 1L),
        };
        var field = TclGeostatic.StressByElement(cells, points,
            (_, _) => (2000.0, 0.5, 0, 30, null), 9.81);
        Assert.Equal(2000 * 9.81 * 0.5, field[1].Syy, 3);
        Assert.Equal(0.5 * field[1].Syy, field[1].Sxx, 3);
    }

    [Fact]
    public void Clip_HighK0_StopsAtPassive()
    {
        double sigH = 4 * 1000;
        TclGeostatic.ClipHorizontal(ref sigH, 1000, c: 0, phiDeg: 30);
        Assert.Equal(3000, sigH, 6);
    }
}
