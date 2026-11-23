using System.Globalization;
using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

public class MixedStaticCsharpSolveTests
{
    private static ProjectData MiniMixed()
    {
        var p = new ProjectData { ProjectPath = Path.GetTempPath(), AnalysisMode = "static" };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "hs", Type = "HardeningSoil", Rho = 1800, Nu = 0.2,
            PropsJson = "{\"E50\":3e7,\"Eur\":9e7,\"nu\":0.2}"
        });
        p.Materials.Add(new MaterialModel
        {
            Id = 2, Name = "el", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "R1", MaterialId = 1 });
        p.Regions.Add(new RegionModel { Id = 2, Name = "R2", MaterialId = 2 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
        return p;
    }

    [Fact]
    public void ShouldUse_MixedStatic_True_Others_False()
    {
        var p = MiniMixed();
        Assert.True(TclMixedStaticWriter.IsMixedSupported(p));
        Assert.True(MixedStaticCsharpSolve.ShouldUse(p));
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(p));
        Assert.False(DpStaticCsharpSolve.ShouldUse(p));
        Assert.False(HsOpenseesCsharpSolve.ShouldUse(p));
        Assert.False(MixedStaticCsharpSolve.ShouldUse(p, solveAllCases: true));
    }

    [Fact]
    public void ShouldUse_AllHs_Or_NoHs_False()
    {
        var allHs = MiniMixed();
        allHs.Materials[1].Type = "HardeningSoil";
        allHs.Materials[1].PropsJson = "{\"E50\":3e7,\"Eur\":9e7,\"nu\":0.2}";
        Assert.False(MixedStaticCsharpSolve.ShouldUse(allHs));

        var noHs = MiniMixed();
        noHs.Materials[0].Type = "MohrCoulomb";
        noHs.Materials[0].E = 30e6;
        noHs.Materials[0].C = 1e4;
        noHs.Materials[0].Phi = 30;
        Assert.False(MixedStaticCsharpSolve.ShouldUse(noHs));
    }

    [Fact]
    public void SolveAllCases_PickRunner_Prefers_Mixed()
    {
        var p = MiniMixed();
        Assert.True(MixedStaticCsharpSolve.ShouldUse(p, solveAllCases: false));
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(p, solveAllCases: false));
        Assert.False(DpStaticCsharpSolve.ShouldUse(p, solveAllCases: false));
        Assert.False(HsOpenseesCsharpSolve.ShouldUse(p, solveAllCases: false));
        Assert.NotNull(SolveAllCasesCsharpSolve.PickRunner(p));
        Assert.True(SolveAllCasesCsharpSolve.ShouldUse(p, solveAllCases: true));
    }

    /// <summary>
    /// Eur = 6e7 Pa、ν = 0.3、不开小应变。G17 写出后，从 Tcl 字符串解析的 G0 不得低于 Gur。
    /// </summary>
    [Fact]
    public void Write_HsProps_G17_ParsedG0NotBelowGur()
    {
        var p = MiniMixed();
        p.Materials[0].E = null;
        p.Materials[0].Nu = 0.3;
        p.Materials[0].PropsJson =
            "{\"Eur\":6.0e7,\"nu\":0.3,\"useSmallStrain\":false,\"E50\":2.0e7}";
        var mesh = new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 1, Y = 0 },
                new MeshNodeRow { Id = 3, X = 1, Y = 1 },
                new MeshNodeRow { Id = 4, X = 0, Y = 1 },
                new MeshNodeRow { Id = 5, X = 2, Y = 0 },
                new MeshNodeRow { Id = 6, X = 2, Y = 1 },
            },
            Elements =
            {
                new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 },
                new MeshElementRow { Id = 2, ElemType = "quad", N1 = 2, N2 = 5, N3 = 6, N4 = 3, RegionId = 2 },
            }
        };
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_mx_g17_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var input = TclMixedStaticWriter.BuildFromProject(p, mesh);
            var path = Path.Combine(dir, TclMixedStaticWriter.ScriptFileName);
            new TclMixedStaticWriter().Write(input, path);
            AssertHsG0AtLeastGur(File.ReadAllText(path));
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    /// <summary>从写出的 HardeningSoil 行解析 Eur、ν、G0，断言 G0 ≥ Eur/(2(1+ν))。</summary>
    private static void AssertHsG0AtLeastGur(string tcl)
    {
        var inv = CultureInfo.InvariantCulture;
        var found = false;
        foreach (var raw in tcl.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("nDMaterial HardeningSoil ", StringComparison.Ordinal))
                continue;
            var tok = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.True(tok.Length >= 20, line);
            var eur = double.Parse(tok[5], inv);
            var nu = double.Parse(tok[10], inv);
            var g0 = double.Parse(tok[18], inv);
            var gur = eur / (2.0 * (1.0 + nu));
            Assert.True(g0 >= gur, $"G0 {g0.ToString("R", inv)} < Gur {gur.ToString("R", inv)} :: {line}");
            found = true;
        }
        Assert.True(found, "脚本里没有 nDMaterial HardeningSoil");
    }
}
