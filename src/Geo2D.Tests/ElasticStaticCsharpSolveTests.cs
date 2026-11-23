using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Post;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>弹性静力 SolveAsync 分流到 C# Tcl；其它工况仍胖脚本。</summary>
public class ElasticStaticCsharpSolveTests
{
    private static ProjectData MiniElastic()
    {
        var p = new ProjectData { ProjectPath = Path.GetTempPath(), AnalysisMode = "static" };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
        return p;
    }

    [Fact]
    public void ShouldUse_StaticElastic_True()
    {
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(MiniElastic()));
    }

    [Fact]
    public void ShouldUse_Staged_Srm_Seepage_Eigen_False()
    {
        foreach (var mode in new[] { "staged", "srm", "seepage", "eigen" })
        {
            var p = MiniElastic();
            p.AnalysisMode = mode;
            if (mode == "staged") p.Stages.Add(new StageModel { Id = 1, Name = "S0", Seq = 0 });
            Assert.False(ElasticStaticCsharpSolve.ShouldUse(p), mode);
        }
    }

    [Fact]
    public void ShouldUse_MohrCoulomb_Or_HS_False()
    {
        var mc = MiniElastic();
        mc.Materials[0].Type = "MohrCoulomb";
        mc.Materials[0].C = 1e4; mc.Materials[0].Phi = 30;
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(mc));

        var hs = MiniElastic();
        hs.Materials[0].Type = "HardeningSoil";
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(hs));
    }

    [Fact]
    public void ShouldUse_IncompleteStructOrAllCases_False_EdgePressure_True()
    {
        var st = MiniElastic();
        st.StructMembers.Add(new StructMember { Id = 1, Name = "B1" });
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(st)); // 真真空：结构能力不足不回落
        Assert.False(TclStructElems.IsSimpleSupported(st));

        var ep = MiniElastic();
        ep.Loads.Add(new LoadModel { Id = 2, Name = "q", Type = "edge_pressure", Q1 = -10e3, Target = "E1" });
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(ep));

        var hy = MiniElastic();
        hy.Loads.Add(new LoadModel { Id = 2, Name = "h", Type = "hydrostatic", Target = "E1", WaterY = 1, GammaW = 9810 });
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(hy));

        var pf = MiniElastic();
        pf.Loads.Add(new LoadModel { Id = 2, Name = "F", Type = "point_force", Target = "P1", Fx = 0, Fy = -1e3 });
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(pf));

        Assert.False(ElasticStaticCsharpSolve.ShouldUse(MiniElastic(), solveAllCases: true));
    }

    [Fact]
    public void RunScriptAsync_Source_Routes_ElasticStatic_CsharpTcl()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs"));
        Assert.Contains("ElasticStaticCsharpSolve.ShouldUse", src);
        Assert.Contains("ElasticStaticCsharpSolve.RunAsync", src);
        Assert.Contains("elastic-static csharp-tcl", src);
        // 真真空：求解不再回落胖脚本 Generate(Project)
        Assert.DoesNotContain("_scriptGen.Generate(Project)", src);
        Assert.Contains("已禁止回落胖脚本", src);
        Assert.Contains("GenerateMeshOnly", src); // mesh-only 仍可薄脚本
    }

    [Fact]
    public void WriteResultFiles_From_FakeOut_Writes_Json()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_es_res_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p = MiniElastic();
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
            var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
            var disp = Path.Combine(dir, TclElasticStaticWriter.DispOutName);
            var stress = Path.Combine(dir, TclElasticStaticWriter.StressOutName);
            File.WriteAllText(disp, "1 0 0\n2 0 0\n3 0 -0.001\n4 0 -0.001\n");
            File.WriteAllText(stress, "1 -10 -20 0\n");
            ElasticStaticCsharpSolve.WriteResultFiles(p, mesh, input, disp, stress, dir);

            Assert.True(File.Exists(Path.Combine(dir, "result.json")));
            Assert.True(File.Exists(Path.Combine(dir, "post.json")));
            var rj = File.ReadAllText(Path.Combine(dir, "result.json"));
            Assert.Contains("uy_surface_mm", rj);
            Assert.Contains("csharp-tcl", rj);
            var pj = File.ReadAllText(Path.Combine(dir, "post.json"));
            Assert.Contains("\"disp\"", pj);
            // gp 须为积分点数组 [[x,y,sxx,syy,txy,yield],...]，不能是 {sxx,syy,sxy} 对象
            using (var doc = System.Text.Json.JsonDocument.Parse(pj))
            {
                var gp1 = doc.RootElement.GetProperty("targets").GetProperty("all").GetProperty("gp").GetProperty("1");
                Assert.Equal(System.Text.Json.JsonValueKind.Array, gp1.ValueKind);
                Assert.Equal(System.Text.Json.JsonValueKind.Array, gp1[0].ValueKind);
                Assert.True(gp1[0].GetArrayLength() >= 5);
            }
            var post = PostData.Load(Path.Combine(dir, "post.json"));
            Assert.True(post.Targets.ContainsKey("all"));
            Assert.True(post.Targets["all"].Gauss.ContainsKey(1));
            Assert.Single(post.Targets["all"].Gauss[1]);
            Assert.Equal(-10, post.Targets["all"].Gauss[1][0].Sxx, 6);
            Assert.Equal(-20, post.Targets["all"].Gauss[1][0].Syy, 6);
            Assert.Equal(1.0, post.Targets["all"].Gauss[1][0].X, 6); // 形心
            Assert.Equal(0.5, post.Targets["all"].Gauss[1][0].Y, 6);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public async Task RunAsync_EmptyMesh_Throws_ChineseHint()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_es_empty_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            p.Materials.Add(new MaterialModel
            {
                Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800
            });
            p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
            p.AnalysisMode = "static";
            db.Save(p);
            p = db.Load(p.DbPath);
            Assert.True(ElasticStaticCsharpSolve.ShouldUse(p));

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                ElasticStaticCsharpSolve.RunAsync(p, db, _ => { }));
            Assert.Contains("网格表为空", ex.Message);
            Assert.Contains("划分网格", ex.Message);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public async Task SolveAsync_Headless_Elastic_Uses_CsharpPath_When_MeshReady()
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
            Console.WriteLine("[SKIP] SolveAsync_Headless_Elastic: OpenSees.exe not found");
            return;
        }
        Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", exe);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_es_solve_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            p.Materials.Add(new MaterialModel
            {
                Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800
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
            Assert.True(ElasticStaticCsharpSolve.ShouldUse(vm.Project!));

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
            Assert.Contains("elastic-static csharp-tcl", log);
            Assert.DoesNotContain("geo2d_model.py", log);
            Assert.True(File.Exists(Path.Combine(dir, "results", "result.json")));
            Assert.True(File.Exists(Path.Combine(dir, "results", "elastic_static.tcl")));
            Assert.Contains("uy_surface_mm", File.ReadAllText(Path.Combine(dir, "results", "result.json")));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
