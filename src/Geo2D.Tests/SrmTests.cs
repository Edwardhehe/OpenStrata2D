using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>边坡稳定 SRM 第一期：参数入库、脚本 PARAMS、折减公式对齐 GTS NX。</summary>
public class SrmTests
{
    [Fact]
    public void Srm_Meta_RoundTrip_And_Script()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_srm_" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = StageTests.Build(dir);
            p.AnalysisMode = "srm";
            p.SrmInitialFactor = 1.0;
            p.SrmFactorIncrement = 0.05;
            p.SrmResolution = 0.01;
            p.SrmMaxFactor = 2.5;
            var soil = p.Materials.First(SoilMaterial.IsSoil);
            soil.Type = "MohrCoulomb";
            soil.C = 20e3; soil.Phi = 20; soil.Psi = 0;
            var db = new ProjectDbService();
            db.Save(p);
            var q = db.Load(p.DbPath);
            Assert.Equal("srm", q.AnalysisMode);
            Assert.Equal(1.0, q.SrmInitialFactor);
            Assert.Equal(0.05, q.SrmFactorIncrement);
            Assert.Equal(0.01, q.SrmResolution);
            Assert.Equal(2.5, q.SrmMaxFactor);
            Assert.True(ScriptGenerator.IsSrm(q));
            Assert.False(ScriptGenerator.IsStaged(q));
            var par = JsonNode.Parse(new ScriptGenerator().ParamsJson(q))!;
            Assert.Equal("srm", (string)par["analysis"]!);
            Assert.Equal(1.0, (double)par["srm"]!["initial_factor"]!);
            Assert.Equal(0.05, (double)par["srm"]!["factor_increment"]!);
            Assert.Equal(0.01, (double)par["srm"]!["resolution"]!);
            Assert.Equal(2.5, (double)par["srm"]!["max_factor"]!);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void SyncStages_Srm_Overrides_Staged()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_srm_" + Guid.NewGuid().ToString("N"));
        try
        {
            var vm = new MainViewModel();
            vm.Headless = true;
            vm.CreateRectGravityProject(dir);
            vm.SrmAnalysis = true;
            vm.StagedAnalysis = true; // mutual exclusion should clear SRM? OnStaged clears Srm
            Assert.False(vm.SrmAnalysis);
            vm.SrmAnalysis = true;
            Assert.False(vm.StagedAnalysis);
            vm.SrmInitialFactor = "1.2";
            vm.SrmFactorIncrement = "0.05";
            vm.SrmResolution = "0.005";
            vm.SrmMaxFactor = "2";
            // Sync via save path
            var mi = typeof(MainViewModel).GetMethod("SyncBack", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(mi);
            mi!.Invoke(vm, null);
            Assert.Equal("srm", vm.Project!.AnalysisMode);
            Assert.Equal(1.2, vm.Project.SrmInitialFactor);
            Assert.Equal(0.05, vm.Project.SrmFactorIncrement);
            Assert.Equal(0.005, vm.Project.SrmResolution);
            Assert.Equal(2.0, vm.Project.SrmMaxFactor);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>强度折减在 C#：折减 c 与 tanφ。</summary>
    [Fact]
    public void Csharp_Has_GtsAligned_Srm()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Solve", "StagedSrmCoupling.cs")))
            dir = dir.Parent;
        var tpl = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "Services", "Solve", "StagedSrmCoupling.cs"));
        Assert.Contains("ReduceStrength", tpl);
        Assert.Contains("srm_coupled_search", tpl);
        Assert.DoesNotContain("openseespy", tpl);
    }

    [Fact]
    public async Task DrawScript_Analysis_Srm()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_srm_" + Guid.NewGuid().ToString("N"));
        try
        {
            var vm = new MainViewModel();
            vm.Headless = true;
            vm.CreateRectGravityProject(dir);
            var script = Path.Combine(dir, "srm.txt");
            File.WriteAllText(script, "analysis srm\nsrm initial=0.8 increment=0.05 resolution=0.01 max=2.5\n");
            await vm.RunDrawScript(script);
            Assert.True(vm.SrmAnalysis);
            Assert.False(vm.StagedAnalysis);
            Assert.Equal("0.8", vm.SrmInitialFactor);
            Assert.Equal("0.05", vm.SrmFactorIncrement);
            Assert.Equal("0.01", vm.SrmResolution);
            Assert.Equal("2.5", vm.SrmMaxFactor);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }


    /// <summary>阶段末强度折减在 C# 求解结果里。</summary>
    [Fact]
    public void Csharp_Has_Coupled_Stage_Srm()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Solve", "StagedCsharpSolve.cs")))
            dir = dir.Parent;
        var solve = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "Services", "Solve", "StagedCsharpSolve.cs"));
        var srm = File.ReadAllText(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Solve", "StagedSrmCoupling.cs"));
        Assert.Contains("srm_coupled", solve);
        Assert.Contains("srm_coupled_search", srm);
    }

}
