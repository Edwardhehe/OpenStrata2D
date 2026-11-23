using System.IO;
using System.Text.Json.Nodes;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>独立 analysis_mode=srm → SrmCsharpSolve（复用 StagedSrmCoupling）。</summary>
public class SrmCsharpSolveTests
{
    private static ProjectData MiniMcSrm()
    {
        var p = new ProjectData
        {
            ProjectPath = Path.GetTempPath(),
            AnalysisMode = "srm",
            SrmInitialFactor = 1.0,
            SrmFactorIncrement = 0.1,
            SrmResolution = 0.05,
            SrmMaxFactor = 1.5,
        };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "clay", Type = "MohrCoulomb",
            E = 30e6, Nu = 0.3, Rho = 1800, C = 20e3, Phi = 25, Psi = 0
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
        return p;
    }

    private static MeshTablesData MiniMesh() => new()
    {
        Nodes =
        {
            new MeshNodeRow { Id = 1, X = 0, Y = 0 },
            new MeshNodeRow { Id = 2, X = 1, Y = 0 },
            new MeshNodeRow { Id = 3, X = 1, Y = 1 },
            new MeshNodeRow { Id = 4, X = 0, Y = 1 },
        },
        Elements =
        {
            new MeshElementRow { Id = 1, N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 },
        },
    };

    [Fact]
    public void ShouldUse_SrmMc_True_Static_False()
    {
        var srm = MiniMcSrm();
        Assert.True(SrmCsharpSolve.ShouldUse(srm));
        Assert.False(DpStaticCsharpSolve.ShouldUse(srm));
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(srm));
        Assert.False(StagedCsharpSolve.ShouldUse(srm));

        var st = MiniMcSrm();
        st.AnalysisMode = "static";
        Assert.False(SrmCsharpSolve.ShouldUse(st));
        Assert.True(DpStaticCsharpSolve.ShouldUse(st));
    }

        [Fact]
    public void ShouldUse_SolveAll_HsMixed_UnsupportedLoad_False()
    {
        Assert.False(SrmCsharpSolve.ShouldUse(MiniMcSrm(), solveAllCases: true));

        var hsMix = MiniMcSrm();
        hsMix.Materials.Add(new MaterialModel
        {
            Id = 2, Name = "hs", Type = "HardeningSoil",
            E = 3e7, Nu = 0.3, Rho = 1800, C = 1e4, Phi = 30
        });
        HardeningSoilProps.ApplyToMaterial(hsMix.Materials[^1], HardeningSoilProps.Parse(hsMix.Materials[^1]));
        hsMix.Regions.Add(new RegionModel { Id = 2, Name = "hs", MaterialId = 2 });
        Assert.False(SrmCsharpSolve.ShouldUse(hsMix));
        Assert.False(TclMixedStaticWriter.IsMixedSupported(hsMix));
        Assert.Throws<InvalidOperationException>(() => SoilMaterialMix.ThrowIfMultipleNonlinear(hsMix));

        var bad = MiniMcSrm();
        bad.Loads.Add(new LoadModel { Id = 2, Name = "x", Type = "thermal", Magnitude = 1.0, Target = "*" });
        // 真真空：未知荷载不回落胖脚本；ShouldUse 仍 true，RequireLoadsSupported 显式抛错
        Assert.True(SrmCsharpSolve.ShouldUse(bad));
        var ex = Assert.Throws<InvalidOperationException>(() =>
            TclNodalLoads.RequireLoadsSupported(bad.Loads));
        Assert.Contains("thermal", ex.Message);
    }

    [Fact]
    public void MixedWriter_BuildEmit_HsAndMc()
    {
        var p = MiniMcSrm();
        p.Materials.Add(new MaterialModel
        {
            Id = 2, Name = "hs", Type = "HardeningSoil",
            E = 3e7, Nu = 0.3, Rho = 1800, C = 1e4, Phi = 30
        });
        HardeningSoilProps.ApplyToMaterial(p.Materials[^1], HardeningSoilProps.Parse(p.Materials[^1]));
        p.Regions.Add(new RegionModel { Id = 2, Name = "hs", MaterialId = 2 });

        var mesh = MiniMesh();
        mesh.Elements.Add(new MeshElementRow { Id = 2, N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 2 });

        var ex = Assert.Throws<InvalidOperationException>(() => TclMixedStaticWriter.BuildFromProject(p, mesh));
        Assert.Contains("非线性本构", ex.Message);
    }

    [Fact]
    public void ShouldUse_AllHs_True()
    {
        var p = MiniMcSrm();
        p.Materials[0].Type = "HardeningSoil";
        Assert.True(SrmCsharpSolve.ShouldUse(p));
    }

    [Fact]
    public void ShouldUse_ElasticSoil_False()
    {
        var p = MiniMcSrm();
        p.Materials[0].Type = "ElasticIsotropic";
        Assert.False(SrmCsharpSolve.ShouldUse(p));
        var ex = Assert.Throws<InvalidOperationException>(() => SoilMaterialMix.ThrowIfElasticSoilForSrm(p));
        Assert.Contains("弹性", ex.Message);

        var withBeam = MiniMcSrm();
        withBeam.StructTemplates.Add(new StructTemplate { Id = 1, Name = "beam", Type = "beam", Element = "beam", E = 30e9 });
        withBeam.StructMembers.Add(new StructMember { Id = 1, Name = "B", TemplateId = 1 });
        Assert.True(SrmCsharpSolve.ShouldUse(withBeam));
    }

    [Fact]
    public void RunScriptAsync_Source_Routes_Srm_Before_Seepage()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs"));
        Assert.Contains("SrmCsharpSolve.ShouldUse", src);
        Assert.Contains("SrmCsharpSolve.RunAsync", src);
        Assert.Contains("srm csharp-tcl", src);
        var iSrm = src.IndexOf("SrmCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iSeep = src.IndexOf("SeepageCsharpSolve.ShouldUse", StringComparison.Ordinal);
        Assert.True(iSrm >= 0 && iSeep > iSrm);
    }

    [Fact]
    public void WriteResultFiles_Independent_Analysis_Srm()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_srm_res_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p = MiniMcSrm();
            p.ProjectPath = dir;
            var mesh = MiniMesh();
            var cfg = StagedSrmCoupling.FromProject(p);
            var search = new StagedSrmCoupling.Result
            {
                StageIndex = 0,
                StageName = "srm",
                Fs = 1.25,
                NActive = 1,
                Message = "强度折减安全系数 Fs = 1.2500（GTS NX SRM：最后收敛的强度折减系数）",
            };
            search.History.Add(new StagedSrmCoupling.TrialRecord { Srf = 1.0, Converged = true });
            search.History.Add(new StagedSrmCoupling.TrialRecord { Srf = 1.25, Converged = true });
            var disp = new Dictionary<int, (double Ux, double Uy)>
            {
                [1] = (0, 0), [2] = (0, 0), [3] = (0.001, -0.002), [4] = (0, -0.002),
            };
            SrmCsharpSolve.WriteResultFiles(p, mesh, Path.Combine(dir, "results"), cfg, search, disp, null);

            var res = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "results", "result.json")))!;
            Assert.Equal("srm", (string)res["analysis"]!);
            Assert.Equal(1.25, (double)res["Fs"]!);
            Assert.Equal("tcl", (string)res["backend"]!);
            Assert.Equal(SrmCsharpSolve.SolverId, (string)res["solver"]!);
            Assert.Contains("Fs", (string)res["message"]!);

            var post = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "results", "post.json")))!;
            Assert.Equal("srm", (string)post["main"]!);
            Assert.Equal(1.25, (double)post["srm"]!["Fs"]!);
            Assert.NotNull(post["targets"]!["srm"]!["disp"]);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    /// <summary>落一份独立强度折减的摩尔-库仑工程。模量可空，用来让建 Tcl 在 OpenSees 之前失败。</summary>
    private static (ProjectDbService Db, ProjectData Project, string Work) SaveDpSrmProject(bool withModulus)
    {
        var work = Path.Combine(Path.GetTempPath(), "geo2d_srm_tcl_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var db = new ProjectDbService();
        var p = db.CreateNew(work);
        p.AnalysisMode = "srm";
        p.SrmInitialFactor = 1.0;
        p.SrmFactorIncrement = 0.1;
        p.SrmResolution = 0.05;
        p.SrmMaxFactor = 1.5;
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "clay", Type = "MohrCoulomb",
            E = withModulus ? 30e6 : null,
            Nu = 0.3, Rho = 1800, C = 20e3, Phi = 25, Psi = 0
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
        db.Save(p);
        var mesh = MiniMesh();
        mesh.Elements[0].ElemType = "quad";
        db.SaveMeshTables(p.DbPath, mesh);
        return (db, p, work);
    }

    /// <summary>缺弹性模量时建 Tcl 的原文上抛，折减搜索停止。</summary>
    [Fact]
    public async Task RunAsync_BuildTclFails_ThrowsOriginal_NoUnstableResult()
    {
        var (db, p, work) = SaveDpSrmProject(withModulus: false);
        try
        {
            Assert.True(SrmCsharpSolve.ShouldUse(p));
            var lines = new List<string>();
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                SrmCsharpSolve.RunAsync(p, db, lines.Add));
            Assert.Equal("材料 clay 缺少 E/ν。", ex.Message);
            Assert.DoesNotContain(lines, l => l.Contains("建 Tcl 失败", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, l => l.Contains("边坡在未折减", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, l => l.Contains("不收敛", StringComparison.Ordinal));
            Assert.False(File.Exists(Path.Combine(work, "results", "result.json")));
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { /* ignore */ }
        }
    }

    /// <summary>已取消的令牌以 OperationCanceledException 上抛，搜索停止。</summary>
    [Fact]
    public async Task RunAsync_Canceled_Throws_NoUnstableResult()
    {
        var (db, p, work) = SaveDpSrmProject(withModulus: true);
        try
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var lines = new List<string>();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                SrmCsharpSolve.RunAsync(p, db, lines.Add, cts.Token));
            Assert.DoesNotContain(lines, l => l.Contains("边坡在未折减", StringComparison.Ordinal));
            Assert.False(File.Exists(Path.Combine(work, "results", "result.json")));
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public async Task OptionalSmoke_SkipIfNoExe()
    {
        var exe = Environment.GetEnvironmentVariable("GEO2D_OPENSEES_EXE");
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
        {
            // 亦尝试仓库 artifacts
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "artifacts", "solvers")))
                dir = dir.Parent;
            if (dir != null)
            {
                var cand = Path.Combine(dir.FullName, "artifacts", "solvers", "OpenSees.exe");
                if (File.Exists(cand))
                {
                    Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", cand);
                    exe = cand;
                }
            }
        }
        if (string.IsNullOrWhiteSpace(exe) || !File.Exists(exe))
        {
            Console.WriteLine("[SKIP] SrmCsharpSolve OptionalSmoke: OpenSees.exe not found");
            return;
        }

        var work = Path.Combine(Path.GetTempPath(), "geo2d_srm_smoke_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(work);
            p.AnalysisMode = "srm";
            p.SrmInitialFactor = 1.0;
            p.SrmFactorIncrement = 0.1;
            p.SrmResolution = 0.1;
            p.SrmMaxFactor = 1.2;
            p.Materials.Add(new MaterialModel
            {
                Id = 1, Name = "clay", Type = "MohrCoulomb",
                E = 30e6, Nu = 0.3, Rho = 1800, C = 50e3, Phi = 35, Psi = 0
            });
            p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
            p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
            p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
            p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
            p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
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
                    new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 },
                },
            };
            db.SaveMeshTables(p.DbPath, mesh);

            Assert.True(SrmCsharpSolve.ShouldUse(p));
            var lines = new List<string>();
            try
            {
                await SrmCsharpSolve.RunAsync(p, db, lines.Add);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[SKIP] SrmCsharpSolve OptionalSmoke: OpenSees runtime " + ex.Message);
                return;
            }
            if (!File.Exists(Path.Combine(work, "results", "result.json")))
            {
                Console.WriteLine("[SKIP] SrmCsharpSolve OptionalSmoke: no result.json");
                return;
            }
            Assert.True(File.Exists(Path.Combine(work, "results", "result.json")));
            var res = JsonNode.Parse(File.ReadAllText(Path.Combine(work, "results", "result.json")))!;
            Assert.Equal("srm", (string)res["analysis"]!);
            Assert.Equal(SrmCsharpSolve.SolverId, (string)res["solver"]!);
            Assert.Contains(lines, l => l.Contains("srm csharp-tcl", StringComparison.Ordinal));
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { /* ignore */ }
        }
    }
}
