using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>体力按单元出生时的值和存活期间的节点补偿共同计入。</summary>
public class StagedBodyLifecycleTests
{
    [Fact]
    public void Trapezoid_CorrectionPreservesResultantAndFirstMoments()
    {
        var body = new TclStageBody();
        var xy = new Dictionary<int, (double X, double Y)>
        {
            [1] = (0, 0), [2] = (2, 0), [3] = (1, 1), [4] = (0, 1)
        };
        var fx = new Dictionary<int, double>();
        var fy = new Dictionary<int, double>();
        foreach (var bx in new[] { 0d, 6d })
            body.AddCorrections([(1, new[] { 1, 2, 3, 4 }, 1L)], xy, 2,
                new HashSet<int> { 1 }, new Dictionary<int, (double, double)> { [1] = (bx, 0) }, fx, fy);
        Assert.Equal(18, fx.Values.Sum(), 10);
        Assert.Equal(14, fx.Sum(p => xy[p.Key].X * p.Value), 10);
        Assert.Equal(8, fx.Sum(p => xy[p.Key].Y * p.Value), 10);
    }

    private sealed record State(Dictionary<int, (double Bx, double By)> Body,
        Dictionary<int, double> Fx, Dictionary<int, double> Fy);

    /// <summary>左侧单位正方形与右侧半平方米三角形共边，厚度 2 m，总体积 3 m³。</summary>
    private static State[] Build(bool hs, params StageModel[] stages) =>
        BuildWithLoads(hs, "*", "*", false, stages);

    private static State[] BuildWithLoads(bool hs, string gravity, string body, bool combo, params StageModel[] stages)
    {
        var p = new ProjectData { AnalysisMode = "staged" };
        p.Meta.Add(new MetaEntry { Key = "thickness", Value = "2" });
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = hs ? "HardeningSoil" : "ElasticIsotropic",
            E = 30e6, Nu = 0.3, Rho = 1800,
            PropsJson = """{"E50":3.0e7,"Eoed":3.0e7,"Eur":9.0e7,"m":0.5,"c":1000,"phi":30,"psi":0,"nu":0.2,"pref":1.0e5}"""
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "keep", MaterialId = 1 });
        p.Regions.Add(new RegionModel { Id = 2, Name = "exc", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Type = "gravity", Target = gravity, CaseId = 1, Gy = -9.81 });
        p.Loads.Add(new LoadModel { Id = 2, Type = "body", Target = body, CaseId = 2, Kh = 0.01, Kv = 0.02 });
        foreach (var stage in stages) p.Stages.Add(stage);
        if (combo)
        {
            p.Cases.Add(new LoadCaseModel { Id = 1 });
            p.Cases.Add(new LoadCaseModel { Id = 2 });
            p.Combos.Add(new LoadComboModel { Id = 1, ItemsText = "C1*1.5 + C2*0.5" });
            p = SolveAllCasesCsharpSolve.CloneForTarget(p, "combo:1");
        }
        var mesh = new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 1, Y = 0 },
                new MeshNodeRow { Id = 3, X = 1, Y = 1 },
                new MeshNodeRow { Id = 4, X = 0, Y = 1 },
                new MeshNodeRow { Id = 5, X = 2, Y = 0 }
            },
            Elements =
            {
                new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 },
                new MeshElementRow { Id = 2, ElemType = "tri", N1 = 2, N2 = 5, N3 = 3, RegionId = 2 }
            }
        };
        return hs
            ? TclHsStagedWriter.BuildFromProject(p, mesh).Stages.Select(s => new State(s.Body, s.LoadsFx, s.LoadsFy)).ToArray()
            : TclStagedWriter.BuildFromProject(p, mesh).Stages.Select(s => new State(s.Body, s.LoadsFx, s.LoadsFy)).ToArray();
    }

    private static StageModel Stage(int seq, string? kind = null, bool on = true, double? water = null)
    {
        var s = new StageModel { Id = seq + 1, Seq = seq, Name = $"S{seq}", WaterY = water };
        if (kind != null)
            s.Items.Add(new StageItemModel
            {
                StageId = s.Id, Kind = kind, TargetId = 2, Action = on ? "activate" : "deactivate"
            });
        return s;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TargetedCombination_GravityAndActivatedCaseStayInOwnRegions(bool hs)
    {
        var s = BuildWithLoads(hs, "r1", "R2", true, Stage(0), Stage(1, "case"),
            Stage(2, "region", false), Stage(3, "region"), Stage(4, "case", false));
        foreach (var stage in s)
        {
            Assert.Equal(0, stage.Body[1].Bx);
            Assert.Equal(-17658 * 1.5, stage.Body[1].By, 7);
            Assert.False(stage.Fx.ContainsKey(1));
        }
        Assert.False(s[0].Body.ContainsKey(2));
        Assert.Equal(176.58 * 0.5, s[1].Body[2].Bx, 7);
        Assert.Equal(-353.16 * 0.5, s[1].Body[2].By, 7);
        Assert.Equal(176.58 * 0.5, s[1].Fx.Values.Sum(), 7);
        Assert.False(s[2].Body.ContainsKey(2));
        Assert.Empty(s[2].Fx);
        Assert.Equal(s[1].Body[2], s[3].Body[2]);
        Assert.Empty(s[3].Fx);
        Assert.False(s[4].Body.ContainsKey(2));
        Assert.Equal(-176.58 * 0.5, s[4].Fx.Values.Sum(), 7);
        Assert.Equal(353.16 * 0.5, s[4].Fy.Values.Sum(), 7);
    }

    [Fact]
    public void StaticMultiTarget_PlusSeparatorDoesNotExpandToAllRegions()
    {
        var fx = new Dictionary<int, double>();
        var fy = new Dictionary<int, double>();
        TclNodalLoads.ApplyGravity(fx, fy,
            [new LoadModel { Type = "gravity", Target = "R1+r2", Gy = -10 }],
            [(1, new[] { 1, 2, 3 }, 1L), (2, new[] { 2, 4, 3 }, 2L), (3, new[] { 2, 5, 4 }, 3L)],
            new Dictionary<int, (double, double)>
            {
                [1] = (0, 0), [2] = (1, 0), [3] = (0, 1), [4] = (1, 1), [5] = (2, 0)
            },
            new Dictionary<long, long> { [1] = 1, [2] = 1, [3] = 1 }, _ => 1800, 2, 9.81);
        Assert.Equal(-36000d, fy.Values.Sum(), 7);
        Assert.False(fy.ContainsKey(5));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MultiTarget_UsesProjectSyntaxAndCountsEachRegionOnce(bool hs)
    {
        var s = BuildWithLoads(hs, "R1+R1", "R2;r2", false, Stage(0, "load"));
        Assert.Equal((0d, -17658d), s[0].Body[1]);
        Assert.Equal(176.58, s[0].Body[2].Bx, 7);
        Assert.Equal(-353.16, s[0].Body[2].By, 7);
        Assert.Throws<InvalidOperationException>(() =>
            BuildWithLoads(hs, "*", "E2", false, Stage(0, "load")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Body_OnlyActiveStagesCarryLoad_WithoutAccumulation(bool hs)
    {
        var states = Build(hs, Stage(0), Stage(1, "load"), Stage(2), Stage(3, "load", false), Stage(4, "load"));
        foreach (var i in new[] { 0, 3 })
        {
            Assert.Equal(0d, states[i].Body[1].Bx);
            Assert.Equal(-17658d, states[i].Body[2].By, 7);
            Assert.Equal(0d, states[i].Fx.Values.Sum(), 7);
            Assert.Equal(0d, states[i].Fy.Values.Sum(), 7);
        }
        foreach (var i in new[] { 1, 2, 4 })
        {
            var s = states[i];
            Assert.Equal(176.58, s.Body[2].Bx, 7);
            Assert.Equal(-18011.16, s.Body[1].By, 7);
            Assert.Equal(3 * 176.58, s.Fx.Values.Sum(), 7);
            Assert.Equal(-3 * 353.16, s.Fy.Values.Sum(), 7);
            Assert.Equal(176.58 * (0.5 + 1.0 / 3), s.Fx[2], 7);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Water_RiseAndFall_ChangesBuoyancyOnce(bool hs)
    {
        var states = Build(hs, Stage(0, water: -1), Stage(1, water: 2), Stage(2), Stage(3, water: -1));
        foreach (var i in new[] { 1, 2 })
        {
            Assert.Equal(-7848d, states[i].Body[1].By, 7);
            Assert.Equal(3 * 9810d, states[i].Fy.Values.Sum(), 7);
        }
        Assert.Equal(-17658d, states[3].Body[1].By, 7);
        Assert.Equal(0d, states[3].Fy.Values.Sum(), 7);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Excavation_RebirthResetsReference_UnloadingCancelsEmbeddedBody(bool hs)
    {
        var s = Build(hs, Stage(0), Stage(1, "load"), Stage(2, "region", false),
            Stage(3, "region"), Stage(4, "load", false));
        Assert.False(s[2].Body.ContainsKey(2));
        Assert.False(s[2].Fx.ContainsKey(5));
        Assert.Equal(2 * 176.58, s[2].Fx.Values.Sum(), 7);
        Assert.Equal(176.58, s[3].Body[2].Bx, 7);
        Assert.Equal(2 * 176.58, s[3].Fx.Values.Sum(), 7);
        Assert.Equal(-176.58, s[4].Fx.Values.Sum(), 7);
        Assert.Equal(353.16, s[4].Fy.Values.Sum(), 7);
    }
}
