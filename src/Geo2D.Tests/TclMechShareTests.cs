using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>不同本构 Writer 共用网格 / 边界 / 荷载组装。</summary>
public class TclMechShareTests
{
    [Fact]
    public void ElasticAndDp_ShareNodesAndBoxFixes()
    {
        var mesh = MiniMesh();
        var elastic = TclElasticStaticWriter.BuildFromProject(MiniProject("ElasticIsotropic"), mesh);
        var dp = TclDpStaticWriter.BuildFromProject(MiniProject("MohrCoulomb"), mesh);

        Assert.Equal(elastic.Points.Keys.OrderBy(x => x), dp.Points.Keys.OrderBy(x => x));
        Assert.Equal(elastic.Cells.Count, dp.Cells.Count);
        for (var i = 0; i < elastic.Cells.Count; i++)
        {
            Assert.Equal(elastic.Cells[i].Tag, dp.Cells[i].Tag);
            Assert.Equal(elastic.Cells[i].RegionId, dp.Cells[i].RegionId);
            Assert.Equal(elastic.Cells[i].Conn, dp.Cells[i].Conn);
        }
        Assert.Equal(elastic.Fix.OrderBy(kv => kv.Key).ToList(), dp.Fix.OrderBy(kv => kv.Key).ToList());
    }

    [Fact]
    public void ApplyBoxFixes_BottomAndSides()
    {
        var points = new Dictionary<int, (double X, double Y)>
        {
            [1] = (0, 0), [2] = (2, 0), [3] = (2, 1), [4] = (0, 1)
        };
        var fix = new Dictionary<int, (int FixUx, int FixUy)>();
        TclConstraints.ApplyBoxFixes(fix, points, new[]
        {
            new BoundaryModel { Edge = "bottom", FixUx = 1, FixUy = 1 },
            new BoundaryModel { Edge = "left", FixUx = 1, FixUy = 0 },
        });
        Assert.Equal((1, 1), fix[1]);
        Assert.Equal((1, 1), fix[2]);
        Assert.Equal((1, 0), fix[4]);
        Assert.False(fix.ContainsKey(3));
    }

    private static ProjectData MiniProject(string matType)
    {
        var p = new ProjectData();
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = matType, E = 30e6, Nu = 0.3, Rho = 1800,
            C = 1e4, Phi = 30, Psi = 0
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gx = 0, Gy = -9.81, Target = "*" });
        return p;
    }

    private static MeshTablesData MiniMesh() => new()
    {
        Nodes =
        {
            new MeshNodeRow { Id = 1, X = 0, Y = 0 },
            new MeshNodeRow { Id = 2, X = 2, Y = 0 },
            new MeshNodeRow { Id = 3, X = 2, Y = 1 },
            new MeshNodeRow { Id = 4, X = 0, Y = 1 },
        },
        Elements =
        {
            new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 }
        }
    };
}
