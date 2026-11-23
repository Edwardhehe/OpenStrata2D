using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>④ 独立稳态渗流分析类型 + ②/③ 结果摘要（阶段末 SRM Fs、初始应力实现）。</summary>
public class SeepageAnalysisTypeTests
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

    private static string Tmp() => Path.Combine(Path.GetTempPath(), "geo2d_seepA_" + System.Guid.NewGuid().ToString("N"));

    [Fact]
    public void Choices_Include_Seepage_And_Selection_Is_Exclusive()
    {
        var dir = Tmp();
        try
        {
            var vm = NewVm(dir);
            var keys = vm.SolutionTypeChoices.Select(c => c.Key).ToArray();
            Assert.Equal(new[] { "static", "staged", "srm", "seepage", "eigen" }, keys);
            vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "srm");
            vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "seepage");
            Assert.True(vm.SeepageAnalysis); Assert.True(vm.IsSeepageSolution);
            Assert.False(vm.SrmAnalysis); Assert.False(vm.StagedAnalysis); Assert.False(vm.IsSrmSolution); Assert.False(vm.IsStagedSolution);
            Assert.Equal("seepage", vm.SolutionTypeChoice.Key);
            Sync(vm);
            Assert.Equal("seepage", vm.Project!.AnalysisMode);
            vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "staged");
            Assert.False(vm.SeepageAnalysis); Assert.True(vm.IsStagedSolution);
            vm.SrmAnalysis = true;
            Assert.False(vm.SeepageAnalysis);
            vm.SeepageAnalysis = true;
            Assert.False(vm.SrmAnalysis); Assert.False(vm.StagedAnalysis);
            vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "static");
            Assert.False(vm.SeepageAnalysis || vm.SrmAnalysis || vm.StagedAnalysis);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Seepage_Mode_RoundTrip_And_Script_Without_Stages()
    {
        var dir = Tmp();
        try
        {
            var p = StageTests.Build(dir);
            p.AnalysisMode = "seepage";
            p.Stages.Clear();
            var db = new ProjectDbService();
            db.Save(p);
            var q = db.Load(p.DbPath);
            Assert.Equal("seepage", q.AnalysisMode);
            Assert.True(ScriptGenerator.IsSeepage(q));
            Assert.False(ScriptGenerator.IsSrm(q));
            Assert.False(ScriptGenerator.IsStaged(q));
            var par = JsonNode.Parse(new ScriptGenerator().ParamsJson(q))!;
            Assert.Equal("seepage", (string)par["analysis"]!);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public async System.Threading.Tasks.Task DrawScript_Analysis_Seepage()
    {
        var dir = Tmp();
        try
        {
            var vm = NewVm(dir);
            var script = Path.Combine(dir, "seep.txt");
            File.WriteAllText(script, "analysis seepage\n");
            await vm.RunDrawScript(script);
            Assert.True(vm.SeepageAnalysis);
            Assert.False(vm.SrmAnalysis); Assert.False(vm.StagedAnalysis);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    private static string ReadResultText(MainViewModel vm, object result)
    {
        var res = Path.Combine(vm.Project!.ProjectPath, "results");
        Directory.CreateDirectory(res);
        File.WriteAllText(Path.Combine(res, "result.json"), JsonSerializer.Serialize(result));
        var mi = typeof(MainViewModel).GetMethod("ReadResult", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        mi.Invoke(vm, null);
        return vm.ResultText;
    }

    [Fact]
    public void ReadResult_Seepage_Summary()
    {
        var dir = Tmp();
        try
        {
            var vm = NewVm(dir);
            var txt = ReadResultText(vm, new { analysis = "seepage", converged = true, backend = "opensees", h_min_m = 4.0, h_max_m = 10.0, u_max_kpa = 196.2, grad_max = 0.3333, v_max_m_s = 3.33e-6 });
            Assert.Contains("10.000", txt);
            Assert.Contains("196.20", txt);
            Assert.Contains("OpenSees", txt);
            var bad = ReadResultText(vm, new { analysis = "seepage", converged = false, backend = "opensees", message = "no head" });
            Assert.Contains("no head", bad);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ReadResult_Staged_Shows_InitImpl_And_StageSrm_Fs()
    {
        var dir = Tmp();
        try
        {
            var vm = NewVm(dir);
            var txt = ReadResultText(vm, new
            {
                analysis = "staged", init_method = "k0", init_impl = "k0-initstrain", nnode = 10, nelem = 4,
                history = new[] { new { index = 0, name = "init", n_active = 4, max_disp = 0.0, members = new { } } },
                stages = new[] { new { index = 0 } },
                srm_coupled = new object[] { new { stage_name = "cut", Fs = 1.1875 }, new { stage_name = "bad", Fs = (double?)null } },
            });
            Assert.Contains("InitStrain", txt);
            Assert.Contains("1.1875", txt);
            Assert.Contains("cut", txt);
            Assert.Contains("bad", txt);
            var plain = ReadResultText(vm, new
            {
                analysis = "staged", nnode = 727, nelem = 671, uy_surface_mm = -87.97,
                stages = new[]
                {
                    new { index = 0, name = "初始地应力", n_active = 671, uy_surface_mm = -87.974 },
                    new { index = 1, name = "阶段1", n_active = 606, uy_surface_mm = -87.974 },
                },
            });
            Assert.Contains("初始地应力", plain);
            Assert.Contains("激活单元 606", plain);
            Assert.DoesNotContain("key was not present", plain);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>渗流、阶段末 SRM、HS 的 K0 都在 C# Tcl。</summary>
    [Fact]
    public void Csharp_Has_Srm_K0_Seepage_Paths()
    {
        var dir = new DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Tcl", "TclSeepageSteadyWriter.cs")))
            dir = dir.Parent;
        var services = Path.Combine(dir!.FullName, "src", "Geo2D.App", "Services");
        var seep = File.ReadAllText(Path.Combine(services, "Tcl", "TclSeepageSteadyWriter.cs"));
        var srm = File.ReadAllText(Path.Combine(services, "Solve", "StagedSrmCoupling.cs"));
        var hs = File.ReadAllText(Path.Combine(services, "Tcl", "TclHsStagedWriter.cs"));
        Assert.Contains("twoNodeLink", seep);
        Assert.Contains("ReduceStrength", srm);
        Assert.Contains("K0_EQUILIBRATED_LOADCONST", hs);
        Assert.DoesNotContain("openseespy", seep + srm + hs);
    }
}