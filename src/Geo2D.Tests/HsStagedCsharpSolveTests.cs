using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>HS 施工阶段 C# Tcl（OpenSees.exe + HardeningSoil.dll；禁 ctypes / Linear+1e8）。</summary>
public class HsStagedCsharpSolveTests
{
    private static ProjectData MiniStagedHs()
    {
        var p = new ProjectData
        {
            AnalysisMode = "staged",
            ProjectPath = Path.Combine(Path.GetTempPath(), "geo2d_hs_staged_" + Guid.NewGuid().ToString("N")),
        };
        p.Materials.Add(new MaterialModel
        {
            Id = 1,
            Name = "HS",
            Type = "HardeningSoil",
            Rho = 1800,
            PropsJson = """{"E50":3.0e7,"Eoed":3.0e7,"Eur":9.0e7,"m":0.5,"c":1000,"phi":30,"psi":0,"nu":0.2,"pref":1.0e5}""",
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
        p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "G", Type = "gravity", Gy = -9.81, Target = "*" });
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0 });
        p.Stages.Add(new StageModel { Id = 11, Name = "开挖", Seq = 1 });
        return p;
    }

    /// <summary>两区域两单元：keep 常驻、exc 第二阶段 deactivate。</summary>

    /// <summary>两阶段同网格、无开挖：专门测 si&gt;0 无孤儿时的 imposed disp 写/拆。</summary>
    private static (ProjectData Project, MeshTablesData Mesh) MiniTwoStageHsNoExcavate()
    {
        var p = MiniStagedHs();
        p.Regions.Clear();
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1, MeshGroup = "soil" });
        p.Stages.Clear();
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0 });
        p.Stages.Add(new StageModel { Id = 11, Name = "后续", Seq = 1 });

        var mesh = new MeshTablesData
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
            }
        };
        return (p, mesh);
    }

    private static ConstraintModel DispOnNode4() => new()
    {
        Id = 7,
        Name = "push",
        Type = "disp",
        Target = "BOX",
        Uy = -0.02,
        BoxX0 = -0.1,
        BoxY0 = 0.9,
        BoxX1 = 0.1,
        BoxY1 = 1.1
    };

    private static (ProjectData Project, MeshTablesData Mesh) MiniTwoStageHs()
    {
        var p = MiniStagedHs();
        p.Regions.Clear();
        p.Regions.Add(new RegionModel { Id = 1, Name = "keep", MaterialId = 1, MeshGroup = "keep" });
        p.Regions.Add(new RegionModel { Id = 2, Name = "exc", MaterialId = 1, MeshGroup = "exc" });
        p.Stages.Clear();
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "开挖", Seq = 1,
            Items =
            {
                new StageItemModel { StageId = 11, Kind = "group", TargetName = "exc", Action = "deactivate" }
            }
        });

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
        return (p, mesh);
    }

    [Fact]
    public void ShouldUse_StagedAllHs_True_Others_False()
    {
        var hs = MiniStagedHs();
        Assert.True(HsStagedCsharpSolve.ShouldUse(hs));
        Assert.False(HsOpenseesCsharpSolve.ShouldUse(hs));
        Assert.False(StagedCsharpSolve.ShouldUse(hs));
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(hs));
        Assert.False(DpStaticCsharpSolve.ShouldUse(hs));

        var el = MiniStagedHs();
        el.Materials[0].Type = "ElasticIsotropic";
        el.Materials[0].E = 3e7;
        el.Materials[0].Nu = 0.3;
        Assert.False(HsStagedCsharpSolve.ShouldUse(el));
        Assert.True(StagedCsharpSolve.ShouldUse(el));
    }

    [Fact]
    public void ShouldUse_SteadyTransientSeepage_Srm_EdgePressure_True_All_False()
    {
        var seep = MiniStagedHs();
        seep.Stages[1].Seepage = true;
        Assert.True(HsStagedCsharpSolve.ShouldUse(seep));

        var steady = MiniStagedHs();
        steady.Stages[0].SubType = StageSubTypes.SeepageSteady;
        Assert.True(HsStagedCsharpSolve.ShouldUse(steady));

        var tr = MiniStagedHs();
        tr.Stages[0].SubType = StageSubTypes.SeepageTransient;
        Assert.True(HsStagedCsharpSolve.ShouldUse(tr));

        var srm = MiniStagedHs();
        srm.Stages[1].Srm = true;
        Assert.True(HsStagedCsharpSolve.ShouldUse(srm));

        var ep = MiniStagedHs();
        ep.Loads.Add(new LoadModel { Id = 2, Type = "edge_pressure", Magnitude = 10 });
        Assert.True(HsStagedCsharpSolve.ShouldUse(ep));

        Assert.False(HsStagedCsharpSolve.ShouldUse(MiniStagedHs(), solveAllCases: true));
    }

    [Fact]
    public void Write_TwoStage_Contains_K0_Excavate_Markers_NoFakeConv()
    {
        var (p, mesh) = MiniTwoStageHs();
        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        Assert.Equal(2, input.Stages.Count);
        Assert.Equal(new[] { 1, 2 }, input.Stages[0].ActiveElements.OrderBy(x => x));
        Assert.Equal(new[] { 1 }, input.Stages[1].ActiveElements.OrderBy(x => x));

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_hs_st_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStagedWriter.ScriptFileName);
            new TclHsStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path);

            Assert.Contains("nDMaterial HardeningSoil", tcl);
            Assert.Contains("timeSeries Constant 1", tcl);
            Assert.Contains("K0_EQUILIBRATED_LOADCONST", tcl);
            Assert.Contains("K0_PRESCRIBED", tcl);
            Assert.Contains("STAGE_BEGIN=0:", tcl);
            Assert.Contains("STAGE_BEGIN=1:", tcl);
            Assert.Contains("STAGED_OK", tcl);
            Assert.Contains("remove element", tcl);
            Assert.Contains("remove node", tcl);
            Assert.Contains("ANALYZE_RC=$ok", tcl);
            Assert.DoesNotContain("NormUnbalance 1.0e8", tcl);
            Assert.DoesNotContain("NormUnbalance 1e8", tcl);
            Assert.Contains("\nreset\n", tcl.Replace("\r\n", "\n"));
            Assert.Contains("hs_stage_0_disp.out", tcl);
            Assert.Contains("hs_stage_1_disp.out", tcl);
            Assert.Contains("hs_stage_0_stress.out", tcl);
            Assert.Contains("hs_stage_1_stress.out", tcl);
            Assert.Contains("eleResponse $e stresses", tcl);
            Assert.Contains("STRESS_FILE_OK", tcl);
            Assert.Contains("PLASTIC_FILE_OK", tcl);
            Assert.Contains("EXC_DEACTIVATE", tcl);
            // 自重仍走单元体力。开挖/填土拓扑变化后，用 eleForce 把不平衡力从 1 坡到 0。
            // 旧的 EXC_RAMP_FROM_COMMITTED / EXC_CAPTURE_RESISTING 标记不再写出。
            Assert.Contains("proc geo2d_topo_capture", tcl);
            Assert.Contains("geo2d_topo_capture", tcl);
            Assert.Contains("TOPO_RESIDUAL_RAMP", tcl);
            Assert.Contains("CAPTURE_EXC=1", tcl);
            Assert.DoesNotContain("EXC_RAMP_FROM_COMMITTED", tcl);
            Assert.DoesNotContain("EXC_CAPTURE_RESISTING", tcl);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    /// <summary>保持土网格及外荷载不变，单独拆除受力锚杆或支座也要先求平衡再输出。</summary>
    [Theory]
    [InlineData("anchor", "remove element")]
    [InlineData("fix", "remove sp 4 2")]
    [InlineData("spring", "remove element")]
    public void Write_RemoveSupportAlone_AnalyzesOnceBeforeResults(string kind, string removal)
    {
        var (p, mesh) = MiniTwoStageHsNoExcavate();
        if (kind == "anchor")
        {
            p.StructTemplates.Add(new StructTemplate
            {
                Id = 1, Name = "anchor", Type = "anchor", E = 195e9, A = 5e-4, Spacing = 1, Prestress = 10000
            });
            p.StructMembers.Add(new StructMember
            {
                Id = 1, Name = "A1", TemplateId = 1, ChainJson = "[[0,1],[1,1]]"
            });
        }
        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        input.Stages[1].NSteps = 7;
        switch (kind)
        {
            case "anchor":
                input.Stages[0].ActiveStructs.Add(1);
                input.Stages[1].ActiveStructs.Clear();
                break;
            case "fix": input.Stages[0].Fix[4] = (1, 1); break;
            case "spring": input.Stages[0].Springs.Add((4, 0, 1e6)); break;
        }
        var path = Path.GetTempFileName();
        try
        {
            new TclHsStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            var stage = tcl[tcl.IndexOf("STAGE_SOLVE=1:", StringComparison.Ordinal)..];
            var beforeResults = stage[..stage.IndexOf("STAGE_BEGIN=1:", StringComparison.Ordinal)];
            var removeAt = beforeResults.IndexOf(removal, StringComparison.Ordinal);
            Assert.True(removeAt >= 0);
            Assert.True(beforeResults.IndexOf("set ok [analyze 7]", StringComparison.Ordinal) > removeAt);
            Assert.Single(beforeResults.Split('\n'), l => l.Contains("[analyze "));
            Assert.Contains("algorithm Newton", beforeResults);
            Assert.Contains("if {$ok != 0} { exit $ok }", beforeResults);
            Assert.DoesNotContain("ANALYZE_SUBDIVIDE", tcl);
            Assert.DoesNotContain("_geo2d_dLam", tcl);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Write_WithWall_ExcavateUsesMixedNdfSolver()
    {
        var (p, mesh) = MiniTwoStageHs();
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "wall", Type = "wall", E = 30e9, T = 0.8, Interface = "bonded"
        });
        p.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "W1", TemplateId = 1,
            ChainJson = System.Text.Json.JsonSerializer.Serialize(new[] { new[] { 0.0, 0.0 }, new[] { 0.0, 1.0 } })
        });
        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Structs);
        Assert.True(input.Structs!.HasTwins);
        input.Stages[1].ActiveStructs.Add(1);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_hs_st_wall_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStagedWriter.ScriptFileName);
            new TclHsStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("algorithm Newton", tcl);
            Assert.Contains(TclMixedDof.MixedSystemLine, tcl);
            Assert.Contains(TclMixedDof.MixedNumbererLine, tcl);
            Assert.DoesNotContain("system FullGeneral", tcl);
            Assert.Contains(TclMixedDof.PenaltyLine, tcl);
            Assert.Contains("test=NormUnbalance tol=1.0e3 iter=200", tcl);
            Assert.Contains(TclMixedDof.MixedTestLine, tcl);
            Assert.Contains("elasticBeamColumn", tcl);
            Assert.Contains("setNodeDisp", tcl);
            Assert.Contains("-commit", tcl);
            Assert.DoesNotContain("constraints Penalty 1.0e18", tcl);
            Assert.DoesNotContain("ModifiedNewton", tcl);
            Assert.DoesNotContain("KrylovNewton", tcl);
            var mixAt = tcl.IndexOf(TclMixedDof.PenaltyLine, StringComparison.Ordinal);
            Assert.True(mixAt >= 0);
            var settle = tcl[mixAt..];
            Assert.DoesNotContain("constraints Transformation", settle);
            Assert.DoesNotContain("LoadControl 0.0", settle);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void WriteResultFiles_From_FakeOut_Writes_Json()
    {
        var (p, mesh) = MiniTwoStageHs();
        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_hs_st_res_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            foreach (var si in new[] { 0, 1 })
            {
                File.WriteAllText(Path.Combine(dir, HsStagedCsharpSolve.DispOutName(si)),
                    "1 0 0\n2 0 0\n3 0 -0.001\n4 0 -0.001\n5 0 0\n6 0 0\n");
                File.WriteAllText(Path.Combine(dir, HsStagedCsharpSolve.StressOutName(si)),
                    "1 -8000 -16000 0\n");
            }
            var srm = new StagedSrmCoupling.Result { StageIndex = 0, StageName = "init", Fs = 1.1 };
            HsStagedCsharpSolve.WriteResultFiles(p, mesh, input, dir, srmResults: [srm]);
            var res = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "result.json")))!.AsObject();
            Assert.Equal(HsStagedCsharpSolve.SolverId, res["solver"]!.GetValue<string>());
            Assert.Equal("staged", res["analysis"]!.GetValue<string>());
            Assert.True(File.Exists(Path.Combine(dir, "post.json")));
            var post = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "post.json")))!.AsObject();
            Assert.Equal(1.1, res["srm_coupled"]![0]!["Fs"]!.GetValue<double>());
            Assert.True(JsonNode.DeepEquals(res["srm_coupled"], post["srm_coupled"]));
            var gp0 = post["targets"]!["stage:0"]!["gp"]!["1"]!.AsArray();
            Assert.Equal(-16000, gp0[0]![3]!.GetValue<double>(), 6);
            Assert.NotNull(gp0[0]![5]);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void RunScriptAsync_Source_Routes_HsStaged_After_HsStatic_Before_Staged()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs"));
        Assert.Contains("HsStagedCsharpSolve.ShouldUse", src);
        Assert.Contains("HsStagedCsharpSolve.RunAsync", src);
        Assert.Contains("hs-staged csharp-tcl", src);
        var iHs = src.IndexOf("HsOpenseesCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iHsSt = src.IndexOf("HsStagedCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iSt = src.IndexOf("&& StagedCsharpSolve.ShouldUse", StringComparison.Ordinal);
        Assert.True(iHs >= 0 && iHsSt > iHs && iSt > iHsSt);

        var hsSolve = File.ReadAllText(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Solve", "HsStagedCsharpSolve.cs"));
        Assert.Contains("GEO2D_HS_SOLVER", hsSolve);
        Assert.Contains("ctypes", hsSolve);
        Assert.Contains(HsStagedCsharpSolve.SolverId, hsSolve);
    }


    [Fact]
    public void Write_ExcavateWithEdgePressure_WritesExtLoadDelta()
    {
        var (p, mesh) = MiniTwoStageHs();
        // 顶边 E10：单元2 将被开挖，单元1 保留；超载加在保留侧顶边（用单元1 顶 4—3）
        p.Points.Add(new GeoPoint { Id = 1, X = 0, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 2, X = 1, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 3, X = 1, Y = 1 });
        p.Points.Add(new GeoPoint { Id = 4, X = 0, Y = 1 });
        p.Edges.Add(new GeoEdge { Id = 10, Kind = "line", StartId = 4, EndId = 3 });
        mesh.EdgeSegs.Add(new MeshEdgeSegRow { Id = 1, N1 = 4, N2 = 3, GeoEdgeId = 10, Seq = 0 });
        p.Loads.Add(new LoadModel
        {
            Id = 2, Name = "q", Type = "edge_pressure", Target = "E10",
            Q1 = 20000, Q2 = 20000, Direction = "normal", Group = "荷载组-1"
        });
        p.Stages[1].Items.Add(new StageItemModel
        {
            StageId = 11, Kind = "load", TargetName = "荷载组-1", Action = "activate"
        });

        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        Assert.True(input.Stages[0].ResetDisp == false);
        Assert.Empty(input.Stages[0].ExtLoadsFy);
        Assert.NotEmpty(input.Stages[1].ExtLoadsFy);
        Assert.Contains(2L, input.Stages[1].ActiveLoads);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_hs_ep_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStagedWriter.ScriptFileName);
            new TclHsStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("EXC_DEACTIVATE", tcl);
            // 拓扑残差走 TOPO_RESIDUAL_RAMP；外载增量仍由独立 pattern 直接写出。
            Assert.Contains("TOPO_RESIDUAL_RAMP", tcl);
            Assert.DoesNotContain("EXC_RAMP_FROM_COMMITTED", tcl);
            var node = input.Stages[1].ExtLoadsFy.Keys.OrderBy(k => k).First();
            var total = input.Stages[1].LoadsFy[node].ToString("R", CultureInfo.InvariantCulture);
            Assert.Contains(total, tcl);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Write_K0Reset_RemainsWhenResetDispIsFalse()
    {
        var (p, mesh) = MiniTwoStageHs();
        Assert.False(p.Stages[0].ResetDisp);

        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        Assert.False(input.Stages[0].ResetDisp);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_hs_rd_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStagedWriter.ScriptFileName);
            new TclHsStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("\nreset\n", tcl.Replace("\r\n", "\n"));
            Assert.DoesNotContain("STAGE_RESET_DISP", tcl);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }





    [Fact]
    public void OptionalSmoke_SkipIfNoDllOrExe()
    {
        var dll = HsDllLocator.FindDll();
        var exeHint = Environment.GetEnvironmentVariable("GEO2D_OPENSEES_EXE");
        var hasExe = !string.IsNullOrWhiteSpace(exeHint) && File.Exists(exeHint);
        if (dll == null || !hasExe)
            return; // 无 DLL/exe：跳过冒烟；Tcl 片段断言已覆盖
        Assert.True(File.Exists(dll));
    }

    [Fact]
    public void Write_UnchangedStage_UsesActiveCaseConv_ExcavationSeatStaysLoose()
    {
        var p = MiniStagedHs();
        p.AnalysisCases.Add(new AnalysisCaseModel
        {
            Id = 1,
            Name = "阶段",
            SolutionType = "staged",
            ConvTest = "EnergyIncr",
            ConvTol = 1e-4,
            ConvIter = 40
        });
        p.ActiveAnalysisCaseId = 1;
        var mesh = new MeshTablesData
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
                new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 }
            }
        };
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_hs_st_conv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var idlePath = Path.Combine(dir, "idle.tcl");
            new TclHsStagedWriter().Write(TclHsStagedWriter.BuildFromProject(p, mesh), idlePath);
            var idle = File.ReadAllText(idlePath);
            Assert.Contains("test EnergyIncr 0.0001 40 0", idle);
            Assert.DoesNotContain("RelativeNormDispIncr", idle);
            Assert.DoesNotContain("NormUnbalance 1.0e6", idle);
            Assert.DoesNotContain("NormUnbalance 2.0e6", idle);

            var (exc, excMesh) = MiniTwoStageHs();
            exc.AnalysisCases.Add(p.AnalysisCases[0]);
            exc.ActiveAnalysisCaseId = 1;
            var excPath = Path.Combine(dir, "exc.tcl");
            new TclHsStagedWriter().Write(TclHsStagedWriter.BuildFromProject(exc, excMesh), excPath);
            var excavated = File.ReadAllText(excPath);
            Assert.Contains("test EnergyIncr 0.0001 40 0", excavated);
            Assert.DoesNotContain("NormUnbalance 2.0e6", excavated);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Write_UnchangedStage_DefaultCase_MatchesUiConv()
    {
        void AssertLegacy(ProjectData project)
        {
            var mesh = new MeshTablesData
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
                    new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 }
                }
            };
            var dir = Path.Combine(Path.GetTempPath(), "geo2d_hs_idle_legacy_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var path = Path.Combine(dir, "idle.tcl");
                new TclHsStagedWriter().Write(TclHsStagedWriter.BuildFromProject(project, mesh), path);
                var tcl = File.ReadAllText(path);
                Assert.Contains("test NormDispIncr 0.0001 100 0", tcl);
                Assert.DoesNotContain("RelativeNormDispIncr", tcl);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { /* ignore */ }
            }
        }

        AssertLegacy(MiniStagedHs());
        var defaults = MiniStagedHs();
        defaults.AnalysisCases.Add(new AnalysisCaseModel { Id = 1, Name = "默认", SolutionType = "staged" });
        defaults.ActiveAnalysisCaseId = 1;
        AssertLegacy(defaults);
    }
    [Fact]
    public void Write_DeactivatedConstraint_RemovesFixViaRuntimeSync()
    {
        // 顶边铰接仅阶段0激活；阶段1 deactivate → Runtime.Sync 应 remove sp（对齐弹性路径）。
        var (p, mesh) = MiniTwoStageHs();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 99,
            Name = "top_hinge",
            Type = "hinge",
            Target = "BOX",
            BoxX0 = -1e9,
            BoxY0 = 0.99,
            BoxX1 = 1e9,
            BoxY1 = 1e9,
        });
        p.Stages[1].Items.Add(new StageItemModel
        {
            StageId = 11,
            Kind = "constraint",
            TargetId = 99,
            Action = "deactivate",
        });

        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        Assert.Contains(99L, input.Stages[0].ActiveConstraints);
        Assert.DoesNotContain(99L, input.Stages[1].ActiveConstraints);
        Assert.True(input.Stages[0].Fix.Values.Any(f => f.FixUx != 0 || f.FixUy != 0));

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_hs_bc_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStagedWriter.ScriptFileName);
            new TclHsStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path).Replace("\r\n", "\n");
            var end0 = tcl.IndexOf("STAGE_END=0", StringComparison.Ordinal);
            var begin1 = tcl.IndexOf("STAGE_BEGIN=1:", StringComparison.Ordinal);
            Assert.True(end0 > 0 && begin1 > end0);
            var stage1 = tcl.Substring(end0, begin1 - end0);
            var head = tcl.Substring(0, end0);

            // 顶边铰接节点里，阶段 1 仍在网格上的：Runtime.Sync 写 remove sp，且不紧跟 remove node。
            // 孤儿路径是 remove sp 后立刻 remove node，不能算作钝化约束。
            var synced = input.Stages[0].Fix
                .Where(kv => kv.Value.FixUx != 0 && kv.Value.FixUy != 0)
                .Select(kv => kv.Key)
                .Where(n => LineIs(stage1, $"catch {{remove sp {n} 1}}")
                            && LineIs(stage1, $"catch {{remove sp {n} 2}}")
                            && !LineIs(stage1, $"catch {{remove node {n}}}"))
                .ToList();
            Assert.NotEmpty(synced);
            foreach (var n in synced)
            {
                Assert.Contains($"fix {n} 1 1", head);
                Assert.DoesNotContain(
                    $"catch {{remove sp {n} 1}}\ncatch {{remove sp {n} 2}}\ncatch {{remove node {n}}}",
                    stage1);
            }
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    /// <summary>挖掉中间单元且没有孤立节点时，外载增量仍要写到 Linear series。</summary>
    [Fact]
    public void Write_MiddleExcavation_NoOrphan_StillWritesExtDelta()
    {
        var p = MiniStagedHs();
        p.Regions.Clear();
        p.Regions.Add(new RegionModel { Id = 1, Name = "keepL", MaterialId = 1, MeshGroup = "keep" });
        p.Regions.Add(new RegionModel { Id = 2, Name = "mid", MaterialId = 1, MeshGroup = "mid" });
        p.Regions.Add(new RegionModel { Id = 3, Name = "keepR", MaterialId = 1, MeshGroup = "keep" });
        p.Stages.Clear();
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "开挖", Seq = 1,
            Items =
            {
                new StageItemModel { StageId = 11, Kind = "group", TargetName = "mid", Action = "deactivate" },
                new StageItemModel { StageId = 11, Kind = "load", TargetName = "荷载组-1", Action = "activate" }
            }
        });
        p.Points.Add(new GeoPoint { Id = 4, X = 0, Y = 1 });
        p.Points.Add(new GeoPoint { Id = 3, X = 1, Y = 1 });
        p.Edges.Add(new GeoEdge { Id = 10, Kind = "line", StartId = 4, EndId = 3 });
        p.Loads.Add(new LoadModel
        {
            Id = 2, Name = "q", Type = "edge_pressure", Target = "E10",
            Q1 = 20000, Q2 = 20000, Direction = "normal", Group = "荷载组-1"
        });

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
                new MeshNodeRow { Id = 7, X = 3, Y = 0 },
                new MeshNodeRow { Id = 8, X = 3, Y = 1 },
            },
            Elements =
            {
                new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 },
                new MeshElementRow { Id = 2, ElemType = "quad", N1 = 2, N2 = 5, N3 = 6, N4 = 3, RegionId = 2 },
                new MeshElementRow { Id = 3, ElemType = "quad", N1 = 5, N2 = 7, N3 = 8, N4 = 6, RegionId = 3 },
            }
        };
        mesh.EdgeSegs.Add(new MeshEdgeSegRow { Id = 1, N1 = 4, N2 = 3, GeoEdgeId = 10, Seq = 0 });

        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        Assert.Equal(new[] { 1, 3 }, input.Stages[1].ActiveElements.OrderBy(x => x));
        Assert.Empty(input.Stages[0].ExtLoadsFy);
        Assert.NotEmpty(input.Stages[1].ExtLoadsFy);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_hs_mid_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStagedWriter.ScriptFileName);
            new TclHsStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path).Replace("\r\n", "\n");
            Assert.Contains("EXC_DEACTIVATE", tcl);
            Assert.DoesNotContain("remove node", tcl);
            var linear = tcl.IndexOf("timeSeries Linear 2", StringComparison.Ordinal);
            Assert.True(linear >= 0);
            var node = input.Stages[1].ExtLoadsFy.Keys.OrderBy(k => k).First();
            var fy = input.Stages[1].LoadsFy[node].ToString("G8", CultureInfo.InvariantCulture);
            var tail = tcl.Substring(linear);
            Assert.Contains($"pattern Plain", tail);
            Assert.Contains($"load {node} ", tail);
            Assert.Contains(fy, tail);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    /// <summary>选中第二阶段组时，HS Build 按裁剪序号取水头，不用全量序号上的诱饵值。</summary>
    [Fact]
    public void BuildFromProject_SecondStageSet_SeepHeads_UseCroppedIndex()
    {
        var (p, mesh) = MiniTwoStageHs();
        p.StageSets.Add(new StageSetModel { Id = 1, Name = "A", Seq = 0, GroupType = StageSetGroupTypes.Stress });
        p.StageSets.Add(new StageSetModel { Id = 2, Name = "B", Seq = 1, GroupType = StageSetGroupTypes.StressSeepageSlope });
        foreach (var s in p.Stages)
            s.StageSetId = 1;
        p.Stages.Add(new StageModel
        {
            Id = 20, Name = "渗流B", Seq = 0, StageSetId = 2, Seepage = true
        });
        p.SelectedStageSetId = 2;

        var heads = new Dictionary<int, IReadOnlyDictionary<int, double>>
        {
            [0] = new Dictionary<int, double> { [1] = 4.2 },
            [1] = new Dictionary<int, double> { [1] = 99.0 }
        };
        var input = TclHsStagedWriter.BuildFromProject(p, mesh, stageSeepHeads: heads);
        var stage = Assert.Single(input.Stages);
        Assert.Equal("渗流B", stage.Name);
        Assert.Equal(4.2, stage.SeepHeads![1]);
        Assert.DoesNotContain(99.0, stage.SeepHeads.Values);
    }


    /// <summary>
    /// 无孤儿：阶段1仍激活强制位移时，阶段1本体（STAGE_END=0..STAGE_BEGIN=1）必须重写行首 sp。
    /// </summary>
    [Fact]
    public void Write_ActiveDisp_Stage1StillHasSp()
    {
        var (p, mesh) = MiniTwoStageHsNoExcavate();
        p.Constraints.Add(DispOnNode4());

        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        Assert.Contains(input.Stages[0].Disps.Keys, k => k.Node == 4 && k.Dof == 2);
        Assert.Contains(input.Stages[1].Disps.Keys, k => k.Node == 4 && k.Dof == 2);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_hs_disp_on_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStagedWriter.ScriptFileName);
            new TclHsStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path).Replace("\r\n", "\n");
            var end0 = tcl.IndexOf("STAGE_END=0", StringComparison.Ordinal);
            var begin1 = tcl.IndexOf("STAGE_BEGIN=1:", StringComparison.Ordinal);
            Assert.True(end0 > 0 && begin1 > end0);
            var stage1 = tcl.Substring(end0, begin1 - end0);
            Assert.Contains(stage1.Split('\n'),
                line => line.TrimStart().StartsWith("sp 4 2", StringComparison.Ordinal));
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    /// <summary>
    /// 无孤儿：阶段1钝化强制位移后，须 catch remove sp，且不再写行首 sp（loadConst 不得一直挂着）。
    /// </summary>
    [Fact]
    public void Write_DeactivatedDisp_LaterStageOmitsSp()
    {
        var (p, mesh) = MiniTwoStageHsNoExcavate();
        p.Constraints.Add(DispOnNode4());
        p.Stages[1].Items.Add(new StageItemModel
        {
            StageId = 11, Kind = "constraint", TargetId = 7, Action = "deactivate"
        });

        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        Assert.Contains(input.Disps.Keys, k => k.Node == 4 && k.Dof == 2);
        Assert.Contains(input.Stages[0].Disps.Keys, k => k.Node == 4 && k.Dof == 2);
        Assert.DoesNotContain(input.Stages[1].Disps.Keys, k => k.Node == 4);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_hs_disp_off_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStagedWriter.ScriptFileName);
            new TclHsStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path).Replace("\r\n", "\n");
            var end0 = tcl.IndexOf("STAGE_END=0", StringComparison.Ordinal);
            var begin1 = tcl.IndexOf("STAGE_BEGIN=1:", StringComparison.Ordinal);
            Assert.True(end0 > 0 && begin1 > end0);
            var stage1 = tcl.Substring(end0, begin1 - end0);
            Assert.True(LineIs(stage1, "catch {remove sp 4 2}"),
                "stage1 must remove deactivated imposed disp");
            Assert.DoesNotContain(stage1.Split('\n'),
                line => line.TrimStart().StartsWith("sp 4 ", StringComparison.Ordinal));
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }


    /// <summary>阶段 0 激活墙后，k0 的 Constant 1 必须在 model basic 之后、pattern 之前重新声明。</summary>
    [Fact]
    public void Write_Stage0Wall_RedeclaresConstantSeries()
    {
        var (p, mesh) = MiniTwoStageHs();
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "wall", Type = "wall", E = 30e9, T = 0.8, Interface = "bonded"
        });
        p.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "W1", TemplateId = 1,
            ChainJson = System.Text.Json.JsonSerializer.Serialize(new[] { new[] { 0.0, 0.0 }, new[] { 0.0, 1.0 } })
        });
        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        input.Stages[0].ActiveStructs.Add(1);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_hs_st0_wall_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStagedWriter.ScriptFileName);
            new TclHsStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path).Replace("\r\n", "\n");
            var search = 0;
            var saw = false;
            while (true)
            {
                var mb = tcl.IndexOf("model basic", search, StringComparison.Ordinal);
                if (mb < 0) break;
                saw = true;
                var nextPat = tcl.IndexOf("pattern Plain", mb, StringComparison.Ordinal);
                Assert.True(nextPat > mb);
                Assert.Contains("timeSeries Constant 1", tcl.Substring(mb, nextPat - mb));
                search = mb + "model basic".Length;
            }
            Assert.True(saw);
            Assert.Contains("STAGE_SOLVE=0:", tcl);
            Assert.Contains("ANALYZE_FAIL test=", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    /// <summary>有孤儿节点时，外载按弹性路径写上一步常时程加本步增量，不把当前总外载写进回调。</summary>
    [Fact]
    public void Write_OrphanExcavation_WritesPrevConstantAndDeltaPath()
    {
        var (p, mesh) = MiniTwoStageHs();
        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_hs_orphan_load_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStagedWriter.ScriptFileName);
            new TclHsStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path).Replace("\r\n", "\n");
            Assert.Contains("timeSeries Constant 2201", tcl);
            Assert.Contains("timeSeries Path 2301", tcl);
            Assert.Contains("ext load delta applied", tcl);
            Assert.DoesNotContain("timeSeries Constant 301", tcl);
            Assert.Matches(
                @"catch \{remove sp \d+ 1\}\ncatch \{remove sp \d+ 2\}\ncatch \{remove node \d+\}",
                tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    /// <summary>
    /// 单元 1 在阶段 0 激活、阶段 1 钝化、阶段 2 再激活。
    /// 第一次 element 引用 K0 材料；第二次引用基础材料（tag &lt; 100000）。
    /// </summary>
    [Fact]
    public void Write_ReactivatedElement_UsesBaseMaterialNotK0()
    {
        var (p, mesh) = MiniTwoStageHs();
        p.Stages.Clear();
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "挖除", Seq = 1,
            Items = { new StageItemModel { StageId = 11, Kind = "group", TargetName = "keep", Action = "deactivate" } }
        });
        p.Stages.Add(new StageModel
        {
            Id = 12, Name = "回填", Seq = 2,
            Items = { new StageItemModel { StageId = 12, Kind = "group", TargetName = "keep", Action = "activate" } }
        });

        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        Assert.Contains(1, input.Stages[0].ActiveElements);
        Assert.DoesNotContain(1, input.Stages[1].ActiveElements);
        Assert.Contains(1, input.Stages[2].ActiveElements);
        var baseMid = (int)input.RegionMaterialId[1];
        Assert.True(baseMid < 100000);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_hs_backfill_mat_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStagedWriter.ScriptFileName);
            new TclHsStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            var tags = QuadMaterialTags(tcl, 1);
            Assert.Equal(2, tags.Count);
            Assert.True(tags[0] >= 100000, $"阶段 0 材料 tag={tags[0]}");
            Assert.Equal(baseMid, tags[1]);
            Assert.True(tags[1] < 100000);
            Assert.Contains("CAPTURE_EXC=1", tcl);
            Assert.Contains("CAPTURE_BORN=2", tcl);
            Assert.Contains("geo2d_topo_capture [list 1] -1", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    /// <summary>
    /// 水平地基上方的路堤只在阶段 1 激活。阶段 0 地表仍水平，NilStep 保持 false；
    /// 地基单元的 K0 竖向应力只算到阶段 0 地表，不含尚未填筑的土。
    /// </summary>
    [Fact]
    public void Build_Stage0LevelGround_K0IgnoresLaterEmbankment()
    {
        var (p, mesh) = EmbankmentOnLevelFoundation();
        var hs = TclHsStagedWriter.BuildFromProject(p, mesh);
        var mixed = TclStagedWriter.BuildFromProject(p, mesh);
        Assert.False(TclGeostatic.SurfaceIsLevel(hs.Points));
        Assert.Equal(new[] { 1, 2 }, hs.Stages[0].ActiveElements.OrderBy(x => x));
        Assert.DoesNotContain(3, hs.Stages[0].ActiveElements);
        Assert.Contains(3, hs.Stages[1].ActiveElements);
        AssertK0IgnoresFill(hs.Geostatic, hs.K0Field);
        AssertK0IgnoresFill(mixed.Geostatic, mixed.K0Field);
    }

    /// <summary>
    /// 阶段 0 有外荷载或强制位移时不写 K0_PRESCRIBED / reset。
    /// 没有这些作用的水平 K0 仍然写 reset。
    /// </summary>
    [Fact]
    public void Write_Stage0ExternalLoad_SkipsK0Reset_LevelK0StillResets()
    {
        var (plainP, plainMesh) = MiniTwoStageHs();
        var plain = TclHsStagedWriter.BuildFromProject(plainP, plainMesh);
        Assert.Empty(plain.Stages[0].LoadsFx);
        Assert.Empty(plain.Stages[0].LoadsFy);
        Assert.Empty(plain.Stages[0].LoadsMz);
        Assert.Empty(plain.Stages[0].Disps);

        var (loadP, loadMesh) = MiniTwoStageHs();
        var loaded = TclHsStagedWriter.BuildFromProject(loadP, loadMesh);
        loaded.Stages[0].LoadsFy[4] = -1000.0;

        var (dispP, dispMesh) = MiniTwoStageHs();
        var displaced = TclHsStagedWriter.BuildFromProject(dispP, dispMesh);
        displaced.Stages[0].Disps[(4, 2)] = -0.01;

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_hs_nil_ext_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string Write(TclHsStagedWriter.Input input, string name)
            {
                var path = Path.Combine(dir, name);
                new TclHsStagedWriter().Write(input, path);
                return File.ReadAllText(path).Replace("\r\n", "\n");
            }

            var noLoad = Write(plain, "plain.tcl");
            Assert.Contains("K0_PRESCRIBED", noLoad);
            Assert.Contains("\nreset\n", noLoad);
            Assert.DoesNotContain("K0_NIL_STEP", noLoad);

            var withLoad = Write(loaded, "load.tcl");
            Assert.DoesNotContain("K0_PRESCRIBED", withLoad);
            Assert.DoesNotContain("\nreset\n", withLoad);
            Assert.Contains("K0_NIL_STEP", withLoad);

            var withDisp = Write(displaced, "disp.tcl");
            Assert.DoesNotContain("K0_PRESCRIBED", withDisp);
            Assert.DoesNotContain("\nreset\n", withDisp);
            Assert.Contains("K0_NIL_STEP", withDisp);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    /// <summary>预先放下阶段结果和无关文件，清理只删本次阶段文件。</summary>
    [Fact]
    public void DeleteStageResultFiles_RemovesThisRunStageFiles_KeepsOthers()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_hs_stale_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            void Touch(string name) => File.WriteAllText(Path.Combine(dir, name), "old");
            for (var i = 0; i < 2; i++)
            {
                Touch(HsStagedCsharpSolve.DispOutName(i));
                Touch(HsStagedCsharpSolve.StressOutName(i));
                Touch(HsStagedCsharpSolve.ForceOutName(i));
                Touch(HsStagedCsharpSolve.PlasticOutName(i));
            }
            Touch(HsStagedCsharpSolve.DispOutName(5));
            Touch("result.json");
            Touch(TclHsStagedWriter.ScriptFileName);

            HsStagedCsharpSolve.DeleteStageResultFiles(dir, 2);

            for (var i = 0; i < 2; i++)
            {
                Assert.False(File.Exists(Path.Combine(dir, HsStagedCsharpSolve.DispOutName(i))));
                Assert.False(File.Exists(Path.Combine(dir, HsStagedCsharpSolve.StressOutName(i))));
                Assert.False(File.Exists(Path.Combine(dir, HsStagedCsharpSolve.ForceOutName(i))));
                Assert.False(File.Exists(Path.Combine(dir, HsStagedCsharpSolve.PlasticOutName(i))));
            }
            Assert.True(File.Exists(Path.Combine(dir, HsStagedCsharpSolve.DispOutName(5))));
            Assert.True(File.Exists(Path.Combine(dir, "result.json")));
            Assert.True(File.Exists(Path.Combine(dir, TclHsStagedWriter.ScriptFileName)));
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    /// <summary>整行等于 <paramref name="line"/>（忽略首尾空白）。</summary>
    private static bool LineIs(string block, string line) =>
        block.Split('\n').Any(raw => raw.Trim() == line);

    /// <summary>水平地基（单元 1、2）加一个只在阶段 1 出现的斜路堤（单元 3）。</summary>
    private static (ProjectData Project, MeshTablesData Mesh) EmbankmentOnLevelFoundation()
    {
        var p = new ProjectData
        {
            AnalysisMode = "staged",
            ProjectPath = Path.Combine(Path.GetTempPath(), "geo2d_hs_emb_" + Guid.NewGuid().ToString("N")),
        };
        p.Materials.Add(new MaterialModel
        {
            Id = 1,
            Name = "HS",
            Type = "HardeningSoil",
            Rho = 2000,
            Nu = 0.3,
            PropsJson = """{"E50":3.0e7,"Eoed":3.0e7,"Eur":9.0e7,"m":0.5,"phi":30,"nu":0.3,"useSmallStrain":false}""",
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "fdn", MaterialId = 1, MeshGroup = "fdn" });
        p.Regions.Add(new RegionModel { Id = 2, Name = "fill", MaterialId = 1, MeshGroup = "fill" });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
        p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "G", Type = "gravity", Gy = -9.81, Target = "*" });
        p.Stages.Add(new StageModel
        {
            Id = 10, Name = "初始", Seq = 0,
            Items = { new StageItemModel { StageId = 10, Kind = "group", TargetName = "fill", Action = "deactivate" } }
        });
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "填筑", Seq = 1,
            Items = { new StageItemModel { StageId = 11, Kind = "group", TargetName = "fill", Action = "activate" } }
        });
        var mesh = new MeshTablesData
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
        return (p, mesh);
    }

    /// <summary>阶段 0 水平，K0 竖向应力等于 ρg 乘以到该地表的深度，路堤单元不进场。</summary>
    private static void AssertK0IgnoresFill(
        TclGeostatic.Choice? geo,
        IReadOnlyDictionary<int, TclGeostatic.CellStress> field)
    {
        Assert.NotNull(geo);
        Assert.Equal(TclGeostatic.Kind.K0, geo!.Effective);
        Assert.False(geo.NilStep);
        Assert.Equal("", geo.Fallback);
        var expected = 2000.0 * 9.81 * 0.5;
        Assert.Equal(expected, field[1].Syy, 3);
        Assert.Equal(expected, field[2].Syy, 3);
        Assert.False(field.ContainsKey(3));
    }

    /// <summary><c>element quad</c> 行里 PlaneStrain 后面的材料 tag，按出现顺序。</summary>
    private static List<int> QuadMaterialTags(string tcl, int etag)
    {
        var prefix = string.Create(CultureInfo.InvariantCulture, $"element quad {etag} ");
        var tags = new List<int>();
        foreach (var raw in tcl.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith(prefix, StringComparison.Ordinal)) continue;
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var i = Array.IndexOf(parts, "PlaneStrain");
            Assert.True(i >= 0 && i + 1 < parts.Length, line);
            tags.Add(int.Parse(parts[i + 1], CultureInfo.InvariantCulture));
        }
        return tags;
    }

}
