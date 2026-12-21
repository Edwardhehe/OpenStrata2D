using System.IO;
using System.Text.Json.Nodes;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>solveAllCases/--all → C# Tcl 编排（不再回落胖脚本 --all）。</summary>
public class SolveAllCasesCsharpSolveTests
{
    private static ProjectData MiniElasticTwoCases()
    {
        var p = new ProjectData { ProjectPath = Path.GetTempPath(), AnalysisMode = "static" };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Cases.Add(new LoadCaseModel { Id = 1, Name = "G" });
        p.Cases.Add(new LoadCaseModel { Id = 2, Name = "Q" });
        p.Combos.Add(new LoadComboModel { Id = 1, Name = "G+Q", ItemsText = "C1*1.0 + C2*1.5" });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*", CaseId = 1 });
        p.Loads.Add(new LoadModel
        {
            Id = 2, Name = "q", Type = "edge_pressure", Q1 = -20e3, Q2 = -20e3, Target = "E1", CaseId = 2
        });
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "fix", Type = "fixed", Target = "E1" });
        p.Constraints.Add(new ConstraintModel
        {
            Id = 2, Name = "u", Type = "disp", Target = "P1", Ux = 0.01, Uy = 0, CaseId = 2
        });
        return p;
    }

    [Fact]
    public void ShouldUse_Only_When_SolveAll_And_RunnerExists()
    {
        var p = MiniElasticTwoCases();
        Assert.False(SolveAllCasesCsharpSolve.ShouldUse(p, solveAllCases: false));
        Assert.True(SolveAllCasesCsharpSolve.ShouldUse(p, solveAllCases: true));
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(p, solveAllCases: false));
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(p, solveAllCases: true));
    }

    [Fact]
    public void EnumerateTargets_CasesThenCombos()
    {
        var t = SolveAllCasesCsharpSolve.EnumerateTargets(MiniElasticTwoCases());
        Assert.Equal(new[] { "case:1", "case:2", "combo:1" }, t);
    }

    [Fact]
    public void Resolve_Case_Combo_All()
    {
        var p = MiniElasticTwoCases();
        var all = LoadTargetFactors.Resolve(p, "all");
        Assert.Equal(1.0, all[1]);
        Assert.Equal(1.0, all[2]);

        var c1 = LoadTargetFactors.Resolve(p, "case:1");
        Assert.Single(c1);
        Assert.Equal(1.0, c1[1]);

        var cb = LoadTargetFactors.Resolve(p, "combo:1");
        Assert.Equal(1.0, cb[1]);
        Assert.Equal(1.5, cb[2]);
    }

    [Fact]
    public void CloneForTarget_ScalesLoadsAndDisp_KeepsFixed()
    {
        var p = MiniElasticTwoCases();
        var c2 = SolveAllCasesCsharpSolve.CloneForTarget(p, "case:2");
        Assert.Equal("case:2", c2.SolveTarget);
        Assert.DoesNotContain(c2.Loads, l => l.CaseId == 1);
        Assert.Contains(c2.Loads, l => l.CaseId == 2 && l.Q1 == -20e3);
        Assert.Contains(c2.Constraints, c => c.Type == "fixed");
        Assert.Contains(c2.Constraints, c => c.Type == "disp" && c.Ux == 0.01);

        var cb = SolveAllCasesCsharpSolve.CloneForTarget(p, "combo:1");
        Assert.Equal("combo:1", cb.SolveTarget);
        var q = cb.Loads.Single(l => l.CaseId == 2);
        Assert.Equal(-30e3, q.Q1); // 20e3 * 1.5
        var g = cb.Loads.Single(l => l.CaseId == 1);
        Assert.Equal(-9.81, g.Gy);
        var d = cb.Constraints.Single(c => c.Type == "disp");
        Assert.Equal(0.015, d.Ux); // 0.01 * 1.5
    }

    [Fact]
    public void PickRunner_Elastic_Static()
    {
        var p = MiniElasticTwoCases();
        Assert.NotNull(SolveAllCasesCsharpSolve.PickRunner(p));
    }

    [Fact]
    public void MainViewModel_Routes_SolveAll_To_Csharp_Not_FatAll()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs"));
        Assert.Contains("SolveAllCasesCsharpSolve.ShouldUse", src);
        Assert.Contains("SolveAllCasesCsharpSolve.RunAsync", src);
        Assert.Contains("all-cases csharp-tcl", src);
        // 禁止再向胖脚本显式传 --all
        Assert.DoesNotContain("runArgs = SolveAllCases ? \"--all\"", src);
        Assert.DoesNotContain("runArgs = SolveAllCases ? \"--all\" : \"\"", src);
    }
}
