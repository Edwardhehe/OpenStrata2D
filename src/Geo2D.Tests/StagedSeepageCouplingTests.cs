using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

public class StagedSeepageCouplingTests
{
    [Fact]
    public void Gates_SteadyAndTransientCoupled_NothingStillExcluded()
    {
        var steady = new StageModel { Seepage = true };
        Assert.True(StagedSeepageCoupling.IsCoupledSeepage(steady));
        Assert.False(StagedSeepageCoupling.IsStillExcluded(steady));

        var sub = new StageModel { SubType = StageSubTypes.SeepageSteady };
        Assert.True(StagedSeepageCoupling.IsCoupledSeepage(sub));

        var tr = new StageModel { SubType = StageSubTypes.SeepageTransient };
        Assert.True(StagedSeepageCoupling.IsTransientSeepage(tr));
        Assert.True(StagedSeepageCoupling.IsCoupledSeepage(tr));
        Assert.False(StagedSeepageCoupling.IsStillExcluded(tr));

        var srm = new StageModel { Srm = true };
        Assert.False(StagedSeepageCoupling.IsStillExcluded(srm));
        Assert.True(StagedSrmCoupling.IsStageEndSrm(srm));
    }

    [Fact]
    public void ApplyHalfCoupling_Buoyancy_LiftsWetCells()
    {
        var points = new Dictionary<int, (double X, double Y)>
        {
            [1] = (0, 0), [2] = (1, 0), [3] = (1, 1), [4] = (0, 1)
        };
        var cells = new List<(int Tag, IReadOnlyList<int> Conn, long RegionId)>
        {
            (1, new[] { 1, 2, 3, 4 }, 1)
        };
        var active = new HashSet<int> { 1 };
        var fx = new Dictionary<int, double>();
        var fy = new Dictionary<int, double>
        {
            [1] = -1800 * 9.81 / 4,
            [2] = -1800 * 9.81 / 4,
            [3] = -1800 * 9.81 / 4,
            [4] = -1800 * 9.81 / 4,
        };
        var before = fy.Values.Sum();
        var wreg = new Dictionary<long, RegionWater> { [1] = new RegionWater(0.8, null) };
        StagedSeepageCoupling.ApplyHalfCoupling(
            points, cells, active, fx, fy, wreg, seepHeads: null, thickness: 1.0, g: 9.81);
        var after = fy.Values.Sum();
        Assert.True(after > before);
        Assert.Equal(1000 * 9.81, after - before, 3);
    }
}
