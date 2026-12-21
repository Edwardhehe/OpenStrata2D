using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>一维侧限自重沉降。单层 u = ρ g H² / (2M)，M = E(1−ν)/((1+ν)(1−2ν))。</summary>
public class TheoryServiceTests
{
    static ProjectData Column(double h, double e = 30e6, double nu = 0.3, double rho = 1800)
    {
        var p = new ProjectData();
        p.Materials.Add(new MaterialModel { Id = 1, Name = "soil", Type = "ElasticIsotropic", E = e, Nu = nu, Rho = rho });
        p.Regions.Add(new RegionModel { Id = 1, Name = "col", MaterialId = 1, GeomType = "rectangle", X0 = 0, Y0 = -h, Width = 20, Height = h });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81 });
        return p;
    }

    static double ConfinedMm(double rho, double h, double e, double nu)
    {
        var m = e * (1 - nu) / ((1 + nu) * (1 - 2 * nu));
        return rho * 9.81 * h * h / (2 * m) * 1000.0;
    }

    [Fact]
    public void SingleLayer_Matches_Confined_Formula()
    {
        var mm = TheoryService.SurfaceSettlementMm(Column(10));
        Assert.NotNull(mm);
        Assert.Equal(ConfinedMm(1800, 10, 30e6, 0.3), mm!.Value, 6);
        Assert.Equal(21.862286, mm.Value, 4);
    }

    [Fact]
    public void TwoLayers_SameSoil_Equals_OneColumn()
    {
        var p = Column(10);
        p.Regions.Clear();
        p.Regions.Add(new RegionModel { Id = 1, Name = "lower", MaterialId = 1, GeomType = "rectangle", X0 = 0, Y0 = -10, Width = 20, Height = 5 });
        p.Regions.Add(new RegionModel { Id = 2, Name = "upper", MaterialId = 1, GeomType = "rectangle", X0 = 0, Y0 = -5, Width = 20, Height = 5 });
        var mm = TheoryService.SurfaceSettlementMm(p);
        Assert.Equal(ConfinedMm(1800, 10, 30e6, 0.3), mm!.Value, 6);
        p.Loads[0].Target = "R2";
        Assert.Equal(0.75 * mm.Value, TheoryService.SurfaceSettlementMm(p)!.Value, 6);
        p.Loads[0].Target = "R1";
        Assert.Equal(0.25 * mm.Value, TheoryService.SurfaceSettlementMm(p)!.Value, 6);
    }

    [Fact]
    public void GravityMagnitudeAndMissingLoads_AreReflectedInTheory()
    {
        var p = Column(10);
        p.Loads[0].Gy = -4.905;
        Assert.Equal(0.5 * ConfinedMm(1800, 10, 30e6, 0.3), TheoryService.SurfaceSettlementMm(p)!.Value, 6);
        p.Loads[0].Gy = 0;
        Assert.Null(TheoryService.SurfaceSettlementMm(p));
        p.Loads.Clear();
        Assert.Null(TheoryService.SurfaceSettlementMm(p));
    }

    [Theory]
    [InlineData("water")]
    [InlineData("surcharge")]
    [InlineData("spring")]
    [InlineData("plastic")]
    [InlineData("width")]
    [InlineData("gap")]
    [InlineData("empty")]
    public void Returns_Null_Outside_Confined_Elastic_Column(string why)
    {
        if (why == "empty")
        {
            Assert.Null(TheoryService.SurfaceSettlementMm(new ProjectData()));
            return;
        }
        var p = Column(10);
        switch (why)
        {
            case "water":
                p.Regions[0].WaterTableY = -2;
                break;
            case "surcharge":
                p.Loads.Add(new LoadModel { Id = 2, Name = "q", Type = "edge_pressure" });
                break;
            case "spring":
                p.Constraints.Add(new ConstraintModel { Id = 1, Name = "k", Type = "spring", Target = "E1" });
                break;
            case "plastic":
                p.Materials[0].Type = "MohrCoulomb";
                break;
            case "width":
                p.Regions.Add(new RegionModel { Id = 2, Name = "narrow", MaterialId = 1, GeomType = "rectangle", X0 = 2, Y0 = -5, Width = 10, Height = 5 });
                p.Regions[0].Height = 5;
                break;
            case "gap":
                p.Regions[0].Height = 4;
                p.Regions.Add(new RegionModel { Id = 2, Name = "upper", MaterialId = 1, GeomType = "rectangle", X0 = 0, Y0 = -5, Width = 20, Height = 5 });
                break;
        }
        Assert.Null(TheoryService.SurfaceSettlementMm(p));
    }
}
