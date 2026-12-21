using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

public class LoadCombinationDefaultsTests
{
    [Fact]
    public void ImportedCombination_KeepsTargetAndFactors()
    {
        var p = new ProjectData();
        ExampleParamsImporter.Apply(p, """
            {"cases":[{"id":1},{"id":2}], "solve_target":"combo:3",
             "combos":[{"id":3,"name":"g","items":[[1,1.5],[2,-0.75]]}]}
            """);
        var factors = LoadTargetFactors.Resolve(p, p.SolveTarget);
        Assert.Equal(1.5, factors[1]);
        Assert.Equal(-0.75, factors[2]);
        Assert.Throws<System.Text.Json.JsonException>(() => ExampleParamsImporter.Apply(p,
            """{"cases":[{"id":1}],"combos":[{"id":3,"items":[[2,1]]}]}"""));
    }

    [Theory]
    [InlineData(1.5)]
    [InlineData(-0.5)]
    public void CombinationScalesDefaultGravityAndWaterLoads(double factor)
    {
        var p = new ProjectData();
        p.Materials.Add(new MaterialModel { Id = 1, Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800 });
        p.Regions.Add(new RegionModel { Id = 1, MaterialId = 1 });
        p.Cases.Add(new LoadCaseModel { Id = 1 });
        p.Combos.Add(new LoadComboModel { Id = 1, ItemsText = FormattableString.Invariant($"C1*{factor}") });
        p.Loads.Add(new LoadModel { Id = 1, Type = "gravity", CaseId = 1 });
        p.Loads.Add(new LoadModel { Id = 2, Type = "hydrostatic", CaseId = 1, Target = "E1", WaterY = 1 });
        var mesh = new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 1, Y = 0 },
                new MeshNodeRow { Id = 3, X = 0, Y = 1 }
            },
            Elements = { new MeshElementRow { Id = 1, ElemType = "tri", N1 = 1, N2 = 2, N3 = 3, RegionId = 1 } },
            EdgeSegs = { new MeshEdgeSegRow { Id = 1, N1 = 1, N2 = 3, GeoEdgeId = 1, Seq = 0 } }
        };
        var combo = SolveAllCasesCsharpSolve.CloneForTarget(p, "combo:1");
        var input = TclElasticStaticWriter.BuildFromProject(combo, mesh);
        Assert.Equal(0.5 * 9810 * factor, input.LoadsFx.Values.Sum(), 7);
        Assert.Equal(-0.5 * 1800 * 9.81 * factor, input.LoadsFy.Values.Sum(), 7);
        Assert.Null(p.Loads[0].Gy);
        Assert.Null(p.Loads[1].GammaW);
    }
}
