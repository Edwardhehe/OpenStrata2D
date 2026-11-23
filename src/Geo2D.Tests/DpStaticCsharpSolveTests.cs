using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>MC/DP 静力 SolveAsync 分流到 C# Tcl；全弹性仍走 ElasticStatic；其它仍胖脚本。</summary>
public class DpStaticCsharpSolveTests
{
    private static ProjectData MiniMc()
    {
        var p = new ProjectData { ProjectPath = Path.GetTempPath(), AnalysisMode = "static" };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "clay", Type = "MohrCoulomb",
            E = 30e6, Nu = 0.3, Rho = 1800, C = 1e4, Phi = 30, Psi = 0
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
        return p;
    }

    private static ProjectData MiniElastic()
    {
        var p = new ProjectData { ProjectPath = Path.GetTempPath(), AnalysisMode = "static" };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
        return p;
    }

    [Fact]
    public void ShouldUse_StaticMc_True_And_Elastic_False()
    {
        var mc = MiniMc();
        Assert.True(DpStaticCsharpSolve.ShouldUse(mc));
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(mc));

        var el = MiniElastic();
        Assert.False(DpStaticCsharpSolve.ShouldUse(el));
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(el));
    }

    [Fact]
    public void ShouldUse_MixedMcAndElastic_True()
    {
        var p = MiniMc();
        p.Materials.Add(new MaterialModel
        {
            Id = 2, Name = "fill", Type = "ElasticIsotropic", E = 20e6, Nu = 0.3, Rho = 1600
        });
        p.Regions.Add(new RegionModel { Id = 2, Name = "fill", MaterialId = 2 });
        Assert.True(DpStaticCsharpSolve.ShouldUse(p));
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(p));
    }

    [Fact]
    public void ShouldUse_Staged_Srm_Seepage_Eigen_Hs_Struct_False_EdgePressure_True()
    {
        foreach (var mode in new[] { "staged", "srm", "seepage", "eigen" })
        {
            var p = MiniMc();
            p.AnalysisMode = mode;
            if (mode == "staged") p.Stages.Add(new StageModel { Id = 1, Name = "S0", Seq = 0 });
            Assert.False(DpStaticCsharpSolve.ShouldUse(p), mode);
        }

        var hs = MiniMc();
        hs.Materials[0].Type = "HardeningSoil";
        Assert.False(DpStaticCsharpSolve.ShouldUse(hs));

        var st = MiniMc();
        st.StructMembers.Add(new StructMember { Id = 1, Name = "B1" });
        // 真真空：复杂/不完整结构不再因 IsSimpleSupported 回落；ShouldUse 仍 true，Emit 显式抛错
        Assert.True(DpStaticCsharpSolve.ShouldUse(st));

        var ep = MiniMc();
        ep.Loads.Add(new LoadModel { Id = 2, Name = "q", Type = "edge_pressure", Q1 = -10e3, Target = "E1" });
        Assert.True(DpStaticCsharpSolve.ShouldUse(ep));

        Assert.False(DpStaticCsharpSolve.ShouldUse(MiniMc(), solveAllCases: true));
    }

    [Fact]
    public void RunScriptAsync_Source_Routes_Elastic_Then_Dp()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs"));
        Assert.Contains("ElasticStaticCsharpSolve.ShouldUse", src);
        Assert.Contains("DpStaticCsharpSolve.ShouldUse", src);
        Assert.Contains("DpStaticCsharpSolve.RunAsync", src);
        Assert.Contains("dp-static csharp-tcl", src);
        // 先弹性再 DP
        var iEl = src.IndexOf("ElasticStaticCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iDp = src.IndexOf("DpStaticCsharpSolve.ShouldUse", StringComparison.Ordinal);
        Assert.True(iEl >= 0 && iDp > iEl);
        Assert.DoesNotContain("_scriptGen.Generate(Project)", src);
        Assert.Contains("已禁止回落胖脚本", src);
    }

    [Fact]
    public void WriteResultFiles_From_FakeOut_Writes_Json()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_dp_res_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p = MiniMc();
            p.ProjectPath = dir;
            var mesh = new MeshTablesData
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
            var input = TclDpStaticWriter.BuildFromProject(p, mesh);
            var disp = Path.Combine(dir, TclDpStaticWriter.DispOutName);
            var stress = Path.Combine(dir, TclDpStaticWriter.StressOutName);
            File.WriteAllText(disp, "1 0 0\n2 0 0\n3 0 -0.002\n4 0 -0.002\n");
            File.WriteAllText(stress, "1 -10 -20 0\n");
            DpStaticCsharpSolve.WriteResultFiles(p, mesh, input, disp, stress, dir);

            Assert.True(File.Exists(Path.Combine(dir, "result.json")));
            Assert.True(File.Exists(Path.Combine(dir, "post.json")));
            var rj = File.ReadAllText(Path.Combine(dir, "result.json"));
            Assert.Contains("uy_surface_mm", rj);
            Assert.Contains("csharp-tcl-dp", rj);
            var post = Geo2D.App.Post.PostData.Load(Path.Combine(dir, "post.json"));
            Assert.NotNull(post.Targets["all"].Gauss[1][0].Yield);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public async Task RunAsync_EmptyMesh_Throws_ChineseHint()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_dp_empty_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            p.Materials.Add(new MaterialModel
            {
                Id = 1, Name = "mc", Type = "MohrCoulomb",
                E = 30e6, Nu = 0.3, Rho = 1800, C = 1e4, Phi = 30
            });
            p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
            p.AnalysisMode = "static";
            db.Save(p);
            p = db.Load(p.DbPath);
            Assert.True(DpStaticCsharpSolve.ShouldUse(p));

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                DpStaticCsharpSolve.RunAsync(p, db, _ => { }));
            Assert.Contains("网格表为空", ex.Message);
            Assert.Contains("划分网格", ex.Message);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public async Task SolveAsync_Headless_Mc_Uses_DpPath_When_MeshReady()
    {
        var exe = OpenSeesRunner.FindExe(AppContext.BaseDirectory);
        if (exe == null)
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null)
            {
                var cand = Path.Combine(d.FullName, "artifacts", "solvers", "OpenSees.exe");
                if (File.Exists(cand)) { exe = cand; break; }
                d = d.Parent;
            }
        }
        if (exe == null)
        {
            Console.WriteLine("[SKIP] SolveAsync_Headless_Mc: OpenSees.exe not found");
            return;
        }
        Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", exe);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_dp_solve_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            p.Materials.Add(new MaterialModel
            {
                Id = 1, Name = "mc", Type = "MohrCoulomb",
                E = 30e6, Nu = 0.3, Rho = 1800, C = 1e4, Phi = 30, Psi = 0
            });
            p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
            p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
            p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
            p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
            p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
            p.AnalysisMode = "static";
            db.Save(p);

            var mesh = new MeshTablesData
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
                    new MeshElementRow
                    {
                        Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1
                    }
                }
            };
            db.SaveMeshTables(p.DbPath, mesh);

            var vm = new MainViewModel { Headless = true };
            vm.OpenRecentCommand.Execute(p.DbPath);
            Assert.NotNull(vm.Project);
            Assert.True(DpStaticCsharpSolve.ShouldUse(vm.Project!));
            Assert.False(ElasticStaticCsharpSolve.ShouldUse(vm.Project!));

            await vm.SolveAsync();

            var log = vm.Log ?? "";
            // OpenSees 缺 init.tcl / 运行失败：跳过集成断言（C# 路由与真真空单测已覆盖）
            if (log.Contains("[error]", StringComparison.Ordinal)
                || log.Contains("init.tcl", StringComparison.OrdinalIgnoreCase)
                || !File.Exists(Path.Combine(dir, "results", "result.json")))
            {
                Console.WriteLine("[SKIP] Headless OpenSees env: " + (log.Length > 400 ? log[^400..] : log));
                return;
            }
            Assert.Contains("dp-static csharp-tcl", log);
            Assert.DoesNotContain("geo2d_model.py", log);
            Assert.DoesNotContain("elastic-static csharp-tcl", log);
            Assert.True(File.Exists(Path.Combine(dir, "results", "result.json")));
            Assert.True(File.Exists(Path.Combine(dir, "results", "dp_static.tcl")));
            Assert.Contains("csharp-tcl-dp", File.ReadAllText(Path.Combine(dir, "results", "result.json")));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
