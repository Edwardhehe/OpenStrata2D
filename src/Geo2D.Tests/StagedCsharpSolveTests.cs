using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using Geo2D.App.Models;
using Geo2D.App.Post;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>施工阶段 SolveAsync 分流到 C# Tcl；HS/渗流仍胖脚本；弹性/DP 静力不抢 staged。</summary>
public class StagedCsharpSolveTests
{
    private static ProjectData MiniStagedElastic()
    {
        var p = new ProjectData { ProjectPath = Path.GetTempPath(), AnalysisMode = "staged" };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0 });
        p.Stages.Add(new StageModel { Id = 11, Name = "开挖", Seq = 1 });
        return p;
    }

    private static ProjectData MiniStagedMc()
    {
        var p = MiniStagedElastic();
        p.Materials[0].Type = "MohrCoulomb";
        p.Materials[0].C = 1e4;
        p.Materials[0].Phi = 30;
        p.Materials[0].Psi = 0;
        return p;
    }

    [Fact]
    public void ShouldUse_StagedElasticOrMc_True_And_StaticPaths_False()
    {
        var el = MiniStagedElastic();
        Assert.True(StagedCsharpSolve.ShouldUse(el));
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(el));
        Assert.False(DpStaticCsharpSolve.ShouldUse(el));

        var mc = MiniStagedMc();
        Assert.True(StagedCsharpSolve.ShouldUse(mc));
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(mc));
        Assert.False(DpStaticCsharpSolve.ShouldUse(mc));
    }

    [Fact]
    public void ShouldUse_Static_Hs_TransientSeepage_All_EdgePressure_False_SrmTrue()
    {
        var st = MiniStagedElastic();
        st.AnalysisMode = "static";
        st.Stages.Clear();
        Assert.False(StagedCsharpSolve.ShouldUse(st));

        var hs = MiniStagedElastic();
        hs.Materials[0].Type = "HardeningSoil";
        Assert.False(StagedCsharpSolve.ShouldUse(hs));

        // 稳态渗流半耦合已迁 C# Tcl
        var seep = MiniStagedElastic();
        seep.Stages[1].Seepage = true;
        Assert.True(StagedCsharpSolve.ShouldUse(seep));

        var seepSub = MiniStagedElastic();
        seepSub.Stages[0].SubType = StageSubTypes.SeepageSteady;
        Assert.True(StagedCsharpSolve.ShouldUse(seepSub));

        // 瞬态渗流对齐胖脚本：亦走 C# Tcl 稳态半耦合；阶段末 SRM 已迁
        var seepTr = MiniStagedElastic();
        seepTr.Stages[0].SubType = StageSubTypes.SeepageTransient;
        Assert.True(StagedCsharpSolve.ShouldUse(seepTr));

        var srm = MiniStagedElastic();
        srm.Stages[1].Srm = true;
        Assert.True(StagedCsharpSolve.ShouldUse(srm));

        var modeSrm = MiniStagedElastic();
        modeSrm.AnalysisMode = "srm";
        Assert.False(StagedCsharpSolve.ShouldUse(modeSrm));

        Assert.False(StagedCsharpSolve.ShouldUse(MiniStagedElastic(), solveAllCases: true));

        var ep = MiniStagedElastic();
        ep.Loads.Add(new LoadModel { Id = 2, Name = "q", Type = "edge_pressure", Q1 = -10e3, Target = "E1" });
        Assert.True(StagedCsharpSolve.ShouldUse(ep));

        var complex = MiniStagedElastic();
        complex.StructMembers.Add(new StructMember { Id = 1, Name = "A1", TemplateId = 999 });
        Assert.True(StagedCsharpSolve.ShouldUse(complex)); // 真真空：结构门控移除
        Assert.False(TclStructElems.IsSimpleSupported(complex));
    }

    [Fact]
    public void RunScriptAsync_Source_Routes_Elastic_Dp_Then_Staged()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs"));
        Assert.Contains("ElasticStaticCsharpSolve.ShouldUse", src);
        Assert.Contains("DpStaticCsharpSolve.ShouldUse", src);
        Assert.Contains("StagedCsharpSolve.ShouldUse", src);
        Assert.Contains("StagedCsharpSolve.RunAsync", src);
        Assert.Contains("staged csharp-tcl", src);
        var iEl = src.IndexOf("ElasticStaticCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iDp = src.IndexOf("DpStaticCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iSt = src.IndexOf("&& StagedCsharpSolve.ShouldUse", StringComparison.Ordinal);
        Assert.True(iEl >= 0 && iDp > iEl && iSt > iDp);
        Assert.DoesNotContain("_scriptGen.Generate(Project)", src);
        Assert.Contains("已禁止回落胖脚本", src);
    }

    [Fact]
    public void SurfaceUy_ActiveIntersectDisp_NotFullDisp()
    {
        // 活动顶面节点不在 disp；活动底边在 disp 且 uy=-0.01；全 disp 还含固定底 uy=0。
        // 旧回退取全 disp Min 会得到 -0.01 仍“碰巧对”，这里让全 disp 另有 uy=-9 验证不会退回全表。
        var points = new Dictionary<int, (double X, double Y)>
        {
            [1] = (0, 0), [2] = (1, 0), [3] = (1, 1), [4] = (0, 1),
        };
        var cells = new List<(int Tag, IReadOnlyList<int> Conn, long RegionId)>
        {
            (1, new[] { 1, 2, 3, 4 }, 1),
        };
        var disp = new Dictionary<int, (double Ux, double Uy)>
        {
            [1] = (0, -0.01), [2] = (0, -0.01),
            [99] = (0, -9.0), // 不在活动池
        };
        var active = new HashSet<int> { 1 };
        Assert.Equal(-0.01, StagedCsharpSolve.SurfaceUy(points, cells, active, disp), 9);
    }

    [Fact]
    public void SurfaceUy_UsesActiveElementCrest()
    {
        var points = new Dictionary<int, (double X, double Y)>
        {
            [1] = (0, 0), [2] = (1, 0), [3] = (1, 1), [4] = (0, 1),
            [5] = (1, 2), [6] = (0, 2),
        };
        var cells = new List<(int Tag, IReadOnlyList<int> Conn, long RegionId)>
        {
            (1, new[] { 1, 2, 3, 4 }, 1),
            (2, new[] { 4, 3, 5, 6 }, 1),
        };
        var disp = new Dictionary<int, (double Ux, double Uy)>
        {
            [1] = (0, 0), [2] = (0, 0), [3] = (0, -0.002), [4] = (0, -0.002),
            [5] = (0, 0), [6] = (0, 0),
        };
        var active = new HashSet<int> { 1 };
        Assert.Equal(-0.002, StagedCsharpSolve.SurfaceUy(points, cells, active, disp), 9);
        Assert.Equal(0, StagedCsharpSolve.SurfaceUy(points, cells, new HashSet<int> { 1, 2 }, disp), 9);
    }

    [Fact]
    public void WriteResultFiles_From_FakeOut_Writes_Staged_Json()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_staged_res_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p = MiniStagedElastic();
            p.ProjectPath = dir;
            // 两阶段：初始全激活；开挖钝化单元 2（需 mesh 两单元）
            var mesh = new MeshTablesData
            {
                Nodes =
                {
                    new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                    new MeshNodeRow { Id = 2, X = 2, Y = 0 },
                    new MeshNodeRow { Id = 3, X = 2, Y = 1 },
                    new MeshNodeRow { Id = 4, X = 0, Y = 1 },
                    new MeshNodeRow { Id = 5, X = 2, Y = 2 },
                    new MeshNodeRow { Id = 6, X = 0, Y = 2 },
                },
                Elements =
                {
                    new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 },
                    new MeshElementRow { Id = 2, ElemType = "quad", N1 = 4, N2 = 3, N3 = 5, N4 = 6, RegionId = 1 },
                }
            };
            // 阶段 0 全开；阶段 1 钝化单元 2 —— 通过 deactivate 网格组较复杂，这里直接 Build 后改 ActiveElements
            var input = TclStagedWriter.BuildFromProject(p, mesh);
            Assert.True(input.Stages.Count >= 2);
            // 保证 stage1 钝化单元 2（若 States 未区分，手动改以便测 inactive）
            input.Stages[1].ActiveElements.Remove(2);
            p.StructTemplates.Add(new StructTemplate { Id = 3, Name = "墙", Type = "wall", E = 30e9, T = 0.8 });
            p.StructMembers.Add(new StructMember { Id = 7, Name = "地连墙", TemplateId = 3, EdgesJson = "[]" });
            input.Stages[1].ActiveStructs.Add(7);

            File.WriteAllText(Path.Combine(dir, StagedCsharpSolve.DispOutName(0)),
                "1 0 0\n2 0 0\n3 0 -0.001\n4 0 -0.001\n5 0 -0.002\n6 0 -0.002\n");
            File.WriteAllText(Path.Combine(dir, StagedCsharpSolve.DispOutName(1)),
                "1 0 0\n2 0 0\n3 0 -0.002\n4 0 -0.002\n5 0 -0.003\n6 0 -0.003\n");
            File.WriteAllText(Path.Combine(dir, StagedCsharpSolve.StressOutName(0)),
                "1 -10000 -20000 500\n2 -30000 -40000 0\n");
            File.WriteAllText(Path.Combine(dir, StagedCsharpSolve.StressOutName(1)),
                "1 -15000 -25000 100\n");

            var srm = new StagedSrmCoupling.Result { StageIndex = 1, StageName = "cut", Fs = 1.25 };
            StagedCsharpSolve.WriteResultFiles(p, mesh, input, dir, srmResults: [srm]);

            Assert.True(File.Exists(Path.Combine(dir, "result.json")));
            Assert.True(File.Exists(Path.Combine(dir, "post.json")));
            var rj = File.ReadAllText(Path.Combine(dir, "result.json"));
            Assert.Contains("csharp-tcl-staged", rj);
            Assert.Contains("\"analysis\": \"staged\"", rj);
            Assert.Contains("uy_surface_mm", rj);
            using var resDoc = JsonDocument.Parse(rj);
            Assert.Equal(1.25, resDoc.RootElement.GetProperty("srm_coupled")[0].GetProperty("Fs").GetDouble());
            // 阶段 1 钝化上层后，地表取活动单元顶（y=1，uy=-0.002 m），不再用已挖掉的 y=2。
            Assert.Equal(-2.0, resDoc.RootElement.GetProperty("uy_surface_mm").GetDouble(), 6);
            var pj = File.ReadAllText(Path.Combine(dir, "post.json"));
            Assert.Contains("csharp-tcl-staged", pj);
            Assert.Contains("stage:0", pj);
            Assert.Contains("stage:1", pj);
            Assert.Contains("inactive", pj);
            var post = PostData.Load(Path.Combine(dir, "post.json"));
            var wall = Assert.Single(post.Targets["stage:1"].Members);
            Assert.Equal(7, wall.Id);
            Assert.Equal("地连墙", wall.Name);
            Assert.Equal("wall", wall.Type);
            Assert.Equal("beam", wall.Element);
            var gp0 = post.Targets["stage:0"].Gauss;
            Assert.Equal(-20000, gp0[1][0].Syy, 6);
            Assert.Equal(-40000, gp0[2][0].Syy, 6);
            var gp1 = post.Targets["stage:1"].Gauss;
            Assert.Equal(-25000, gp1[1][0].Syy, 6);
            Assert.False(gp1.ContainsKey(2));
            post.SetTarget("stage:0");
            var syy = PostService.NodalField(post, post.Targets["stage:0"], PostQuantity.Syy);
            Assert.Equal(-20000, syy[1], 6);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ParseLocalForces_BeamLine_HasSixComponents()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_force_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var f = Path.Combine(dir, "stage_0_force.out");
            File.WriteAllText(f, "10000001 10 -20 30 -10 20 -30\n");
            var d = StagedCsharpSolve.ParseLocalForces(f);
            Assert.Equal(new[] { 10.0, -20.0, 30.0, -10.0, 20.0, -30.0 }, d[10000001]);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void WriteResultFiles_WithBeamLocalForces_Writes_PostElements()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_staged_force_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p = MiniStagedElastic();
            p.ProjectPath = dir;
            p.StructTemplates.Add(new StructTemplate
            {
                Id = 1, Name = "wall", Type = "wall", E = 30e9, T = 0.8, Interface = "bonded"
            });
            p.StructMembers.Add(new StructMember
            {
                Id = 1, Name = "W1", TemplateId = 1,
                ChainJson = JsonSerializer.Serialize(new[] { new[] { 0.0, 0.0 }, new[] { 0.0, 1.0 } })
            });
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
            var input = TclStagedWriter.BuildFromProject(p, mesh);
            Assert.NotNull(input.Structs);
            Assert.NotEmpty(input.Structs!.Beams);
            foreach (var si in new[] { 0, 1 })
            {
                File.WriteAllText(Path.Combine(dir, StagedCsharpSolve.DispOutName(si)),
                    "1 0 0\n2 0 0\n3 0 -0.001\n4 0 -0.001\n");
                File.WriteAllText(Path.Combine(dir, StagedCsharpSolve.StressOutName(si)),
                    "1 -10000 -20000 0\n");
                var fb = new StringBuilder();
                foreach (var b in input.Structs.Beams)
                    fb.AppendLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"{b.Tag} 10 -20 30 -10 20 -30"));
                File.WriteAllText(Path.Combine(dir, StagedCsharpSolve.ForceOutName(si)), fb.ToString());
            }
            input.Stages[0].ActiveStructs.Add(1);
            input.Stages[1].ActiveStructs.Add(1);

            StagedCsharpSolve.WriteResultFiles(p, mesh, input, dir);

            var post = PostData.Load(Path.Combine(dir, "post.json"));
            var wall = Assert.Single(post.Targets["stage:1"].Members);
            Assert.NotEmpty(wall.Elements);
            Assert.Equal(10, wall.Elements[0].Local[0], 6);
            Assert.Equal(-10, wall.Elements[0].AtI.N, 6);
            Assert.Equal(-20000, post.Targets["stage:0"].Gauss[1][0].Syy, 6);
            var hist = post.History.Single(h => h.Index == 1);
            var mh = hist.Members[1];
            Assert.Equal("W1", mh.Name);
            Assert.Equal(30.0, mh.MAbsMax, 6);
            Assert.Equal(-10.0, mh.NMin, 6);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void WriteResultFiles_McStress_FillsYield()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_staged_yld_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p = MiniStagedMc();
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
            var input = TclStagedWriter.BuildFromProject(p, mesh);
            foreach (var si in new[] { 0, 1 })
            {
                File.WriteAllText(Path.Combine(dir, StagedCsharpSolve.DispOutName(si)),
                    "1 0 0\n2 0 0\n3 0 -0.001\n4 0 -0.001\n");
                File.WriteAllText(Path.Combine(dir, StagedCsharpSolve.StressOutName(si)),
                    "1 -10000 -20000 0\n");
            }
            StagedCsharpSolve.WriteResultFiles(p, mesh, input, dir);
            var post = PostData.Load(Path.Combine(dir, "post.json"));
            var g = post.Targets["stage:0"].Gauss[1][0];
            Assert.NotNull(g.Yield);
            Assert.True(PostPlastic.HasDp(post.Targets["stage:0"]));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }


    [Fact]
    public async Task RunAsync_EmptyMesh_Throws_ChineseHint()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_staged_empty_" + Guid.NewGuid().ToString("N"));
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
            p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
            p.AnalysisMode = "staged";
            p.Stages.Add(new StageModel { Id = 1, Name = "S0", Seq = 0 });
            db.Save(p);
            p = db.Load(p.DbPath);
            Assert.True(StagedCsharpSolve.ShouldUse(p));

            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                StagedCsharpSolve.RunAsync(p, db, _ => { }));
            Assert.Contains("网格表为空", ex.Message);
            Assert.Contains("划分网格", ex.Message);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ShouldUse_SteadyAndTransientSeepage_True_SrmTrue()
    {
        var seep = MiniStagedElastic();
        seep.Stages[1].Seepage = true;
        Assert.True(StagedCsharpSolve.ShouldUse(seep));

        var steady = MiniStagedElastic();
        steady.Stages[0].SubType = StageSubTypes.SeepageSteady;
        Assert.True(StagedCsharpSolve.ShouldUse(steady));

        var tr = MiniStagedElastic();
        tr.Stages[0].SubType = StageSubTypes.SeepageTransient;
        Assert.True(StagedCsharpSolve.ShouldUse(tr));

        var srm = MiniStagedElastic();
        srm.Stages[1].Srm = true;
        Assert.True(StagedCsharpSolve.ShouldUse(srm));
    }

    /// <summary>真摩尔-库仑的阶段末折减必须走 MC/DP 静力 Tcl，不能落到弹性写出器。</summary>
    [Fact]
    public void StageEndSrmRoute_MohrCoulomb_UsesDpWriter()
    {
        var mcProj = MiniStagedMc();
        mcProj.Boundaries.Clear();
        var mc = TclStagedWriter.BuildFromProject(mcProj, OneQuadMesh());
        Assert.True(mc.HasMc);
        Assert.False(mc.HasDp);
        var mcRoute = StagedCsharpSolve.RouteStageEndSrm(mc);
        Assert.True(mcRoute.UseDpWriter);
        Assert.False(mcRoute.MixedTrials);

        var elProj = MiniStagedElastic();
        elProj.Boundaries.Clear();
        var elRoute = StagedCsharpSolve.RouteStageEndSrm(
            TclStagedWriter.BuildFromProject(elProj, OneQuadMesh()));
        Assert.False(elRoute.UseDpWriter);
        Assert.False(elRoute.MixedTrials);

        var mixed = new TclStagedWriter.Input();
        mixed.Materials[1] = new TclStagedWriter.MatRec { IsHs = true };
        mixed.Materials[2] = new TclStagedWriter.MatRec { IsDp = true, UseTrueMc = true };
        var mixedRoute = StagedCsharpSolve.RouteStageEndSrm(mixed);
        Assert.False(mixedRoute.UseDpWriter);
        Assert.True(mixedRoute.MixedTrials);
    }

            [Fact]
    public void ShouldUse_MixedHsElastic_True_AllHs_False()
    {
        var mix = MiniStagedElastic();
        mix.Materials.Add(new MaterialModel
        {
            Id = 2, Name = "hs", Type = "HardeningSoil", Rho = 1800, Nu = 0.2,
            PropsJson = "{\"E50\":3e7,\"Eur\":9e7,\"nu\":0.2}"
        });
        mix.Regions.Add(new RegionModel { Id = 2, Name = "R2", MaterialId = 2 });
        Assert.True(StagedCsharpSolve.ShouldUse(mix));
        Assert.False(HsStagedCsharpSolve.ShouldUse(mix));

        var allHs = MiniStagedElastic();
        allHs.Materials[0].Type = "HardeningSoil";
        allHs.Materials[0].PropsJson = "{\"E50\":3e7,\"Eur\":9e7,\"nu\":0.2}";
        Assert.False(StagedCsharpSolve.ShouldUse(allHs));
        Assert.True(HsStagedCsharpSolve.ShouldUse(allHs));
    }

    /// <summary>阶段末折减用的摩尔-库仑土体。模量可空，用来让建 Tcl 在 OpenSees 之前失败。</summary>
    private static ProjectData MiniDpForStageSrm(bool withModulus)
    {
        var p = new ProjectData
        {
            ProjectPath = Path.GetTempPath(),
            AnalysisMode = "staged",
            SrmInitialFactor = 1.0,
            SrmFactorIncrement = 0.1,
            SrmResolution = 0.05,
            SrmMaxFactor = 1.5,
        };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "clay", Type = "MohrCoulomb",
            E = withModulus ? 30e6 : null,
            Nu = 0.3, Rho = 1800, C = 20e3, Phi = 25, Psi = 0
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
        return p;
    }

    private static MeshTablesData OneQuadMesh() => new()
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
            new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 },
        },
    };

    /// <summary>阶段末建 Tcl 失败时原文上抛，折减搜索停止。</summary>
    [Fact]
    public async Task RunStageEndSrm_BuildTclFails_ThrowsOriginal()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_srm_stage_tcl_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p = MiniDpForStageSrm(withModulus: false);
            p.ProjectPath = dir;
            var slices = new List<StagedSrmCoupling.StageSlice>
            {
                new(true, "dig", new HashSet<int> { 1 }, new HashSet<long>()),
            };
            var lines = new List<string>();
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                StagedCsharpSolve.RunStageEndSrmAsync(
                    p, OneQuadMesh(), slices, Path.Combine(dir, "results"),
                    StagedSrmCoupling.FromProject(p), lines.Add, hasDp: true));
            Assert.Equal("材料 clay 缺少 E/ν。", ex.Message);
            Assert.DoesNotContain(lines, l => l.Contains("建 Tcl 失败", StringComparison.Ordinal));
            Assert.DoesNotContain(lines, l => l.Contains("未求得 Fs", StringComparison.Ordinal));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    /// <summary>
    /// 选中第二组时，渗流跳过日志用裁剪序号。该组没有足够水头，不启动 OpenSees。
    /// 全量 Ordered 里该阶段不是 0，旧实现会记成 stage 1。
    /// </summary>
    [Fact]
    public async Task SolveStageSeepageHeads_SecondSet_UsesCroppedIndex_WithoutOpenSees()
    {
        var p = MiniStagedElastic();
        p.StageSets.Add(new StageSetModel { Id = 1, Name = "A", Seq = 0, GroupType = StageSetGroupTypes.Stress });
        p.StageSets.Add(new StageSetModel { Id = 2, Name = "B", Seq = 1, GroupType = StageSetGroupTypes.StressSeepageSlope });
        p.Stages[0].StageSetId = 1;
        p.Stages[1].StageSetId = 1;
        p.Stages.Add(new StageModel
        {
            Id = 20, Name = "渗B", Seq = 0, StageSetId = 2, Seepage = true
        });
        p.SelectedStageSetId = 2;

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_seep_idx_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var logs = new List<string>();
            var heads = await StagedCsharpSolve.SolveStageSeepageHeadsAsync(
                p, OneQuadMesh(), dir, logs.Add, CancellationToken.None);
            Assert.Empty(heads);
            var joined = string.Join("\n", logs);
            Assert.Contains("[seepage] stage 0 skip", joined);
            Assert.DoesNotContain("[seepage] stage 1 skip", joined);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    /// <summary>阶段末折减遇到已取消的令牌时上抛，搜索停止。</summary>
    [Fact]
    public async Task RunStageEndSrm_Canceled_Throws()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_srm_stage_cancel_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p = MiniDpForStageSrm(withModulus: true);
            p.ProjectPath = dir;
            var slices = new List<StagedSrmCoupling.StageSlice>
            {
                new(true, "dig", new HashSet<int> { 1 }, new HashSet<long>()),
            };
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            var lines = new List<string>();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                StagedCsharpSolve.RunStageEndSrmAsync(
                    p, OneQuadMesh(), slices, Path.Combine(dir, "results"),
                    StagedSrmCoupling.FromProject(p), lines.Add, cts.Token, hasDp: true));
            Assert.DoesNotContain(lines, l => l.Contains("未求得 Fs", StringComparison.Ordinal));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    /// <summary>
    /// 摩尔-库仑水平地基加阶段 1 路堤，走产品求解直到 OpenSees 打印 STAGED_OK。
    /// 路堤引用不带初应力的基础材料。阶段 0 只有地基的 K0 应力，阶段 1 路堤产生压应力。
    /// </summary>
    [Fact]
    public async Task K0LaterFill_Mc_OpenSees_ReachesStagedOk()
    {
        var exe = OpenSeesRunner.FindExe(AppContext.BaseDirectory);
        Assert.False(string.IsNullOrWhiteSpace(exe), "未找到 OpenSees.exe");
        Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", exe);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_k0_fill_e2e_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            p.AnalysisMode = "staged";
            p.InitMethod = "k0";
            p.Materials.Add(new MaterialModel
            {
                Id = 1, Name = "MC", Type = "MohrCoulomb",
                E = 30e6, Nu = 0.3, Rho = 2000, C = 10e3, Phi = 30, Psi = 0
            });
            p.Regions.Add(new RegionModel { Id = 1, Name = "fdn", MaterialId = 1, MeshGroup = "fdn" });
            p.Regions.Add(new RegionModel { Id = 2, Name = "fill", MaterialId = 1, MeshGroup = "fill" });
            p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
            p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
            p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
            p.Loads.Add(new LoadModel { Id = 1, Name = "G", Type = "gravity", Gy = -9.81, Target = "*" });
            foreach (var st in LaterFillStages())
                p.Stages.Add(st);
            db.Save(p);
            db.SaveMeshTables(p.DbPath!, LaterFillMesh());
            p = db.Load(p.DbPath!);
            Assert.True(StagedCsharpSolve.ShouldUse(p));

            var mesh = db.LoadMeshTables(p.DbPath!);
            var input = TclStagedWriter.BuildFromProject(p, mesh);
            Assert.Equal(TclGeostatic.Kind.K0, input.Geostatic!.Effective);
            Assert.DoesNotContain(3, input.K0Field.Keys);
            Assert.Contains(3, input.Stages[1].ActiveElements);
            var expected = TclGeostatic.TensionPositive(input.K0Field[1]);

            var lines = new List<string>();
            await StagedCsharpSolve.RunAsync(p, db, lines.Add);
            var log = string.Join('\n', lines);
            Assert.Contains("STAGED_OK", log);
            Assert.DoesNotContain("NDMaterial no found", log);
            Assert.DoesNotContain("ANALYZE_FAILED", log);

            var tcl = File.ReadAllText(Path.Combine(p.ProjectPath, "results", TclStagedWriter.ScriptFileName));
            var fillMat = ElementMaterialTag(tcl, 3);
            Assert.True(fillMat < 100000, $"路堤材料号 {fillMat}");
            Assert.Contains($"nDMaterial MohrCoulomb {fillMat} ", tcl);

            var stage0 = ParseStress(Path.Combine(p.ProjectPath, "results", TclStagedWriter.StressOutName(0)));
            Assert.DoesNotContain(3, stage0.Keys);
            Assert.Contains(1, stage0.Keys);
            Assert.Contains(2, stage0.Keys);
            Assert.InRange(stage0[1].Syy, expected.Syy * 1.02, expected.Syy * 0.98);
            Assert.InRange(stage0[2].Syy, expected.Syy * 1.02, expected.Syy * 0.98);

            var stage1 = ParseStress(Path.Combine(p.ProjectPath, "results", TclStagedWriter.StressOutName(1)));
            Assert.Contains(3, stage1.Keys);
            Assert.True(stage1[3].Syy < -1000, $"路堤 σyy={stage1[3].Syy}");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    /// <summary>阶段 0 钝化路堤，阶段 1 再激活。</summary>
    private static IEnumerable<StageModel> LaterFillStages()
    {
        yield return new StageModel
        {
            Id = 10, Name = "初始", Seq = 0,
            Items = { new StageItemModel { StageId = 10, Kind = "group", TargetName = "fill", Action = "deactivate" } }
        };
        yield return new StageModel
        {
            Id = 11, Name = "填筑", Seq = 1,
            Items = { new StageItemModel { StageId = 11, Kind = "group", TargetName = "fill", Action = "activate" } }
        };
    }

    /// <summary>单元 1、2 为地基，单元 3 为路堤。</summary>
    private static MeshTablesData LaterFillMesh() => new()
    {
        Nodes =
        {
            new MeshNodeRow { Id = 1, X = 0, Y = 0 },
            new MeshNodeRow { Id = 2, X = 2, Y = 0 },
            new MeshNodeRow { Id = 3, X = 2, Y = 1 },
            new MeshNodeRow { Id = 4, X = 0, Y = 1 },
            new MeshNodeRow { Id = 5, X = 4, Y = 0 },
            new MeshNodeRow { Id = 6, X = 4, Y = 1 },
            new MeshNodeRow { Id = 7, X = 2, Y = 3 },
            new MeshNodeRow { Id = 8, X = 0, Y = 2 },
        },
        Elements =
        {
            new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 },
            new MeshElementRow { Id = 2, ElemType = "quad", N1 = 2, N2 = 5, N3 = 6, N4 = 3, RegionId = 1 },
            new MeshElementRow { Id = 3, ElemType = "quad", N1 = 4, N2 = 3, N3 = 7, N4 = 8, RegionId = 2 },
        }
    };

    /// <summary>读出土单元材料号。quad 的材料号在 PlaneStrain 后面。</summary>
    private static int ElementMaterialTag(string tcl, int etag)
    {
        foreach (var raw in tcl.Split('\n'))
        {
            var tok = raw.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tok.Length < 10 || tok[0] != "element" || tok[1] != "quad") continue;
            if (int.Parse(tok[2], CultureInfo.InvariantCulture) != etag) continue;
            var plane = Array.IndexOf(tok, "PlaneStrain");
            return int.Parse(tok[plane + 1], CultureInfo.InvariantCulture);
        }
        throw new InvalidOperationException($"脚本里没有单元 {etag}");
    }

    /// <summary>读 etag sxx syy sxy。</summary>
    private static Dictionary<int, (double Sxx, double Syy, double Sxy)> ParseStress(string path)
    {
        var map = new Dictionary<int, (double Sxx, double Syy, double Sxy)>();
        foreach (var raw in File.ReadAllLines(path))
        {
            var tok = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tok.Length < 4) continue;
            map[int.Parse(tok[0], CultureInfo.InvariantCulture)] = (
                double.Parse(tok[1], CultureInfo.InvariantCulture),
                double.Parse(tok[2], CultureInfo.InvariantCulture),
                double.Parse(tok[3], CultureInfo.InvariantCulture));
        }
        return map;
    }
}
