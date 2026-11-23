using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>Eigenvalue analysis type: dropdown, exclusivity, script PARAMS, result summary.</summary>
public class EigenAnalysisTypeTests
{
    private static MainViewModel NewVm(string dir)
    {
        var vm = new MainViewModel { Headless = true };
        vm.CreateRectGravityProject(dir);
        return vm;
    }

    private static void Sync(MainViewModel vm)
    {
        var mi = typeof(MainViewModel).GetMethod("SyncBack", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        mi.Invoke(vm, null);
    }

    private static string Tmp() => Path.Combine(Path.GetTempPath(), "geo2d_eigenA_" + System.Guid.NewGuid().ToString("N"));

    [Fact]
    public void Choices_Include_Eigen_And_Selection_Is_Exclusive()
    {
        var dir = Tmp();
        try
        {
            var vm = NewVm(dir);
            Assert.Contains(vm.SolutionTypeChoices, c => c.Key == "eigen");
            vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "eigen");
            Assert.True(vm.EigenAnalysis);
            Assert.True(vm.IsEigenSolution);
            Assert.False(vm.SeepageAnalysis || vm.SrmAnalysis || vm.StagedAnalysis);
            Assert.Equal("eigen", vm.SolutionTypeChoice.Key);
            Sync(vm);
            Assert.Equal("eigen", vm.Project!.AnalysisMode);
            Assert.Equal(5, vm.Project.EigenNumModes);
            Assert.Equal("consistent", vm.Project.EigenMassModel);
            vm.EigenNumModes = "3";
            Sync(vm);
            Assert.Equal(3, vm.Project.EigenNumModes);
            vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "static");
            Assert.False(vm.EigenAnalysis);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Eigen_Mode_RoundTrip_And_Script_Params()
    {
        var dir = Tmp();
        try
        {
            var p = StageTests.Build(dir);
            p.AnalysisMode = "eigen";
            p.EigenNumModes = 4;
            p.Stages.Clear();
            var db = new ProjectDbService();
            db.Save(p);
            var q = db.Load(p.DbPath);
            Assert.Equal("eigen", q.AnalysisMode);
            Assert.Equal(4, q.EigenNumModes);
            Assert.True(ScriptGenerator.IsEigen(q));
            Assert.False(ScriptGenerator.IsSeepage(q));
            var par = JsonNode.Parse(new ScriptGenerator().ParamsJson(q))!;
            Assert.Equal("eigen", (string)par["analysis"]!);
            Assert.Equal(4, (int)par["eigen"]!["num_modes"]!);
            Assert.Equal("consistent", (string)par["eigen"]!["mass_model"]!);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ReadEigenResult_Fills_Summary()
    {
        var dir = Tmp();
        try
        {
            var vm = NewVm(dir);
            var resDir = Path.Combine(vm.Project!.ProjectPath, "results");
            Directory.CreateDirectory(resDir);
            var json = """
            {"analysis":"eigen","converged":true,"num_modes":2,"mass_model":"material_rho_consistent",
             "modes":[{"mode":1,"lambda":39.5,"omega":6.28,"freq_hz":1.0,"period_s":1.0},
                      {"mode":2,"lambda":158,"omega":12.57,"freq_hz":2.0,"period_s":0.5}],
             "nnode":10,"nelem":4,"vtu":"model.vtu","message":"ok"}
            """;
            File.WriteAllText(Path.Combine(resDir, "result.json"), json);
            var mi = typeof(MainViewModel).GetMethod("ReadResult", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            mi.Invoke(vm, null);
            Assert.Contains("f=1", vm.ResultText);
            Assert.Contains("f=2", vm.ResultText);
            Assert.True(vm.ResultText.Contains("模态") || vm.ResultText.Contains("modal", System.StringComparison.OrdinalIgnoreCase)
                || vm.StatusText.Contains("特征值") || vm.StatusText.Contains("Eigen", System.StringComparison.OrdinalIgnoreCase));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
