using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

public class StagedSrmCouplingTests
{
    [Fact]
    public void ReduceStrength_Mc_Scales_C_And_PhiTan()
    {
        var m = new MaterialModel
        {
            Id = 1, Name = "mc", Type = "MohrCoulomb",
            E = 3e7, Nu = 0.3, Rho = 2000,
            C = 20e3, Phi = 30, Psi = 0,
        };
        var r = StagedSrmCoupling.ReduceStrength(m, 2.0);
        Assert.Equal(10e3, r.C!.Value, 3);
        var phi0 = 30.0 * Math.PI / 180.0;
        var expect = Math.Atan(Math.Tan(phi0) / 2.0) * 180.0 / Math.PI;
        Assert.Equal(expect, r.Phi!.Value, 6);
        Assert.Equal(m.E, r.E); // 弹性不折减
    }

    [Fact]
    public void ReduceStrength_Elastic_Unchanged()
    {
        var m = new MaterialModel
        {
            Id = 1, Name = "el", Type = "Elastic",
            E = 1e8, Nu = 0.25, Rho = 1800, C = 1, Phi = 10,
        };
        var r = StagedSrmCoupling.ReduceStrength(m, 2.0);
        Assert.Equal(1.0, r.C);
        Assert.Equal(10.0, r.Phi);
    }

    [Fact]
    public void Search_Binary_Finds_Fs_Between_Ok_And_Fail()
    {
        var cfg = new StagedSrmCoupling.Cfg
        {
            InitialFactor = 1.0,
            FactorIncrement = 0.2,
            Resolution = 0.05,
            MaxFactor = 2.0,
        };
        // 收敛当且仅当 srf <= 1.35
        var r = StagedSrmCoupling.Search(cfg, srf => srf <= 1.35 + 1e-12, 0, "cut", 4);
        Assert.NotNull(r.Fs);
        Assert.InRange(r.Fs!.Value, 1.30, 1.40);
        Assert.Contains("Fs", r.Message);
        Assert.True(r.History.Count >= 3);
        Assert.Equal("tcl", r.Backend);
    }

    [Fact]
    public void Search_NeverConverges_ReturnsNullFs()
    {
        var cfg = new StagedSrmCoupling.Cfg
        {
            InitialFactor = 1.0,
            FactorIncrement = 0.1,
            Resolution = 0.05,
            MaxFactor = 1.5,
        };
        var r = StagedSrmCoupling.Search(cfg, _ => false, 1, "bad", 0);
        Assert.Null(r.Fs);
        Assert.Contains("未求得", r.Message);
    }

    [Fact]
    public void ToJson_Has_Srm_Coupled_Fields()
    {
        var cfg = StagedSrmCoupling.FromProject(new ProjectData
        {
            SrmInitialFactor = 1.1,
            SrmFactorIncrement = 0.05,
            SrmResolution = 0.01,
            SrmMaxFactor = 2.5,
        });
        var r = new StagedSrmCoupling.Result
        {
            StageIndex = 1,
            StageName = "cut",
            Fs = 1.25,
            NActive = 8,
            Message = "ok",
        };
        r.History.Add(new StagedSrmCoupling.TrialRecord { Srf = 1.1, Converged = true });
        var j = StagedSrmCoupling.ToJson(r, cfg);
        Assert.Equal("srm_coupled", j["analysis"]!.GetValue<string>());
        Assert.Equal(1.25, j["Fs"]!.GetValue<double>());
        Assert.Equal("tcl", j["backend"]!.GetValue<string>());
        Assert.Equal(1.1, j["srm"]!["initial_factor"]!.GetValue<double>());
    }
}