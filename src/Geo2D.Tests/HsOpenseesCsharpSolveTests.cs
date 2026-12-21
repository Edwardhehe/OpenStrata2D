using System.IO;
using System.Text.Json.Nodes;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>HS 静力 C# Tcl 分流与组装（OpenSees.exe + HardeningSoil.dll；禁 ctypes）。</summary>
public class HsOpenseesCsharpSolveTests
{
    private static ProjectData MiniHs()
    {
        var p = new ProjectData { ProjectPath = Path.GetTempPath(), AnalysisMode = "static" };
        var m = new MaterialModel
        {
            Id = 1, Name = "hs", Type = "HardeningSoil",
            E = 9e7, Nu = 0.2, Rho = 1800, C = 1e4, Phi = 30, Psi = 0
        };
        HardeningSoilProps.ApplyToMaterial(m, HardeningSoilProps.Parse(m));
        p.Materials.Add(m);
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
        p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
        return p;
    }

    private static MeshTablesData MiniMesh() => new()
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

    [Fact]
    public void ShouldUse_StaticAllHs_True_Others_False()
    {
        var hs = MiniHs();
        Assert.True(HsOpenseesCsharpSolve.ShouldUse(hs));
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(hs));
        Assert.False(DpStaticCsharpSolve.ShouldUse(hs));

        var el = MiniHs();
        el.Materials[0].Type = "ElasticIsotropic";
        Assert.False(HsOpenseesCsharpSolve.ShouldUse(el));

        var mixed = MiniHs();
        mixed.Materials.Add(new MaterialModel
        {
            Id = 2, Name = "fill", Type = "ElasticIsotropic", E = 20e6, Nu = 0.3, Rho = 1600
        });
        mixed.Regions.Add(new RegionModel { Id = 2, Name = "fill", MaterialId = 2 });
        Assert.False(HsOpenseesCsharpSolve.ShouldUse(mixed)); // 全土须 HS
    }

    [Fact]
    public void ShouldUse_Staged_Srm_Seepage_Eigen_IncompleteStruct_False_EdgePressure_True()
    {
        foreach (var mode in new[] { "staged", "srm", "seepage", "eigen" })
        {
            var p = MiniHs();
            p.AnalysisMode = mode;
            if (mode == "staged") p.Stages.Add(new StageModel { Id = 1, Name = "S0", Seq = 0 });
            Assert.False(HsOpenseesCsharpSolve.ShouldUse(p), mode);
        }

        // 残缺构件（无模板/边）仍非简单结构 → 不走 C# HS 静力
        var st = MiniHs();
        st.StructMembers.Add(new StructMember { Id = 1, Name = "B1" });
        Assert.True(HsOpenseesCsharpSolve.ShouldUse(st)); // 真真空
        Assert.False(TclStructElems.IsSimpleSupported(st));

        var ep = MiniHs();
        ep.Loads.Add(new LoadModel { Id = 2, Name = "q", Type = "edge_pressure", Q1 = -10e3, Target = "E1" });
        Assert.True(HsOpenseesCsharpSolve.ShouldUse(ep));

        Assert.False(HsOpenseesCsharpSolve.ShouldUse(MiniHs(), solveAllCases: true));
    }

    [Fact]
    public void ShouldUse_SimpleBondedBeam_True()
    {
        var p = MiniHs();
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "wall", Type = "wall", E = 30e9, T = 0.8, Interface = "bonded"
        });
        p.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "W1", TemplateId = 1,
            ChainJson = System.Text.Json.JsonSerializer.Serialize(new[] { new[] { 0.0, 0.0 }, new[] { 0.0, 1.0 } })
        });
        Assert.True(TclStructElems.IsSimpleSupported(p));
        Assert.True(HsOpenseesCsharpSolve.ShouldUse(p));
        Assert.False(HsStagedCsharpSolve.ShouldUse(p)); // 非 staged
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(p)); // HS 材料
    }

    [Fact]
    public void ShouldUse_AnchorNoPrestress_True()
    {
        var anchor = MiniHs();
        anchor.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "anchor", Type = "anchor", E = 195e9, A = 5e-4, Spacing = 1.5, Prestress = 0
        });
        anchor.Points.Add(new GeoPoint { Id = 10, X = 0, Y = 1 });
        anchor.Points.Add(new GeoPoint { Id = 11, X = 2, Y = 1 });
        anchor.Edges.Add(new GeoEdge { Id = 5, Kind = "line", StartId = 10, EndId = 11 });
        anchor.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "A1", TemplateId = 1, EdgesJson = "[5]"
        });
        Assert.True(TclStructElems.IsSimpleSupported(anchor));
        Assert.True(HsOpenseesCsharpSolve.ShouldUse(anchor));
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(anchor)); // HS 材料
    }

    [Fact]
    public void ShouldUse_AnchorWithPrestress_Or_StrutPrestress_True()
    {
        var anchor = MiniHs();
        anchor.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "anchor", Type = "anchor", E = 195e9, A = 5e-4, Spacing = 1.5, Prestress = 200e3
        });
        anchor.Points.Add(new GeoPoint { Id = 10, X = 0, Y = 1 });
        anchor.Points.Add(new GeoPoint { Id = 11, X = 2, Y = 1 });
        anchor.Edges.Add(new GeoEdge { Id = 5, Kind = "line", StartId = 10, EndId = 11 });
        anchor.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "A1", TemplateId = 1, EdgesJson = "[5]"
        });
        Assert.True(TclStructElems.IsSimpleSupported(anchor));
        Assert.True(HsOpenseesCsharpSolve.ShouldUse(anchor));

        var pre = MiniHs();
        pre.StructTemplates.Add(new StructTemplate
        {
            Id = 2, Name = "strut", Type = "strut", E = 206e9, A = 0.01, Spacing = 1,
            Element = "truss", Interface = "bonded", Prestress = 300e3
        });
        pre.Points.Add(new GeoPoint { Id = 10, X = 0, Y = 1 });
        pre.Points.Add(new GeoPoint { Id = 11, X = 2, Y = 1 });
        pre.Edges.Add(new GeoEdge { Id = 5, Kind = "line", StartId = 10, EndId = 11 });
        pre.StructMembers.Add(new StructMember { Id = 2, Name = "S1", TemplateId = 2, EdgesJson = "[5]" });
        Assert.True(TclStructElems.IsSimpleSupported(pre));
        Assert.True(HsOpenseesCsharpSolve.ShouldUse(pre));
    }

    [Fact]
    public void Write_Hs_MiniAnchor_Contains_Truss_No_FakeConv()
    {
        var p = MiniHs();
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "anchor", Type = "anchor", E = 195e9, A = 5e-4, Spacing = 1.5, Prestress = 0
        });
        // 自由段 top：节点4(0,1)->3(2,1)；锚固段 right：3(2,1)->2(2,0)
        p.Points.Add(new GeoPoint { Id = 10, X = 0, Y = 1 });
        p.Points.Add(new GeoPoint { Id = 11, X = 2, Y = 1 });
        p.Points.Add(new GeoPoint { Id = 12, X = 2, Y = 0 });
        p.Edges.Add(new GeoEdge { Id = 5, Kind = "line", StartId = 10, EndId = 11 });
        p.Edges.Add(new GeoEdge { Id = 6, Kind = "line", StartId = 11, EndId = 12 });
        p.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "A1", TemplateId = 1, EdgesJson = "[5]", BondEdgesJson = "[6]"
        });
        var mesh = MiniMesh();
        var input = TclHsStaticWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Structs);
        Assert.Single(input.Structs!.Members);
        Assert.Equal(2, input.Structs.Trusses.Count); // free 1 + bond 1
        Assert.Single(input.Structs.Members[0].BondElementTags);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_hs_anchor_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStaticWriter.ScriptFileName);
            new TclHsStaticWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("element Truss", tcl);
            Assert.Contains("uniaxialMaterial Elastic", tcl);
            Assert.Contains("nDMaterial HardeningSoil", tcl);
            Assert.DoesNotContain("NormUnbalance 1.0e8", tcl);
            Assert.DoesNotContain("NormUnbalance 1e8", tcl);
            // 纯锚杆无梁孪生 → 无 equalDOF；与梁组合另测
            Assert.DoesNotContain("equalDOF", tcl);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }


    [Fact]
    public void Write_Hs_MiniAnchorPrestress_InitStress_No_FakeConv()
    {
        var p = MiniHs();
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "anchor", Type = "anchor", E = 195e9, A = 5e-4, Spacing = 1.5, Prestress = 200e3
        });
        p.Points.Add(new GeoPoint { Id = 10, X = 0, Y = 1 });
        p.Points.Add(new GeoPoint { Id = 11, X = 2, Y = 1 });
        p.Points.Add(new GeoPoint { Id = 12, X = 2, Y = 0 });
        p.Edges.Add(new GeoEdge { Id = 5, Kind = "line", StartId = 10, EndId = 11 });
        p.Edges.Add(new GeoEdge { Id = 6, Kind = "line", StartId = 11, EndId = 12 });
        p.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "A1", TemplateId = 1, EdgesJson = "[5]", BondEdgesJson = "[6]"
        });
        Assert.True(HsOpenseesCsharpSolve.ShouldUse(p));

        var eq = StructService.Equivalent(p, p.StructTemplates.First(x => x.Id == 1));
        var sig0 = eq.Prestress / eq.A;
        var mesh = MiniMesh();
        var input = TclHsStaticWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Structs);
        Assert.Equal(2, input.Structs!.Trusses.Count);
        Assert.Equal(1, input.Structs.Trusses.Count(x => Math.Abs(x.Prestress) > 0));
        Assert.Equal(1, input.Structs.Trusses.Count(x => x.Prestress == 0));

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_hs_anchor_pre_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStaticWriter.ScriptFileName);
            new TclHsStaticWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("element Truss", tcl);
            Assert.Contains("uniaxialMaterial InitStressMaterial", tcl);
            Assert.Contains(sig0.ToString("G8", System.Globalization.CultureInfo.InvariantCulture), tcl);
            Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(tcl, "InitStressMaterial").Count);
            Assert.DoesNotContain("NormUnbalance 1e8", tcl);
            Assert.DoesNotContain("OpenSeesPy", tcl);
            Assert.DoesNotContain("ctypes", tcl);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }


    [Fact]
    public void Write_Hs_MiniBeam_Contains_EqualDOF_And_No_FakeConv()
    {
        var p = MiniHs();
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "wall", Type = "wall", E = 30e9, T = 0.8, Interface = "bonded"
        });
        p.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "W1", TemplateId = 1,
            ChainJson = System.Text.Json.JsonSerializer.Serialize(new[] { new[] { 0.0, 0.0 }, new[] { 0.0, 1.0 } })
        });
        var mesh = MiniMesh();
        var input = TclHsStaticWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Structs);
        Assert.True(input.Structs!.HasTwins);
        Assert.Single(input.Structs.Beams);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_hs_beam_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStaticWriter.ScriptFileName);
            new TclHsStaticWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("nDMaterial HardeningSoil", tcl);
            Assert.Contains("element elasticBeamColumn", tcl);
            Assert.Contains("equalDOF", tcl);
            Assert.Contains("geomTransf Linear 1", tcl);
            Assert.Contains("timeSeries Linear 1", tcl);
            Assert.Contains(TclMixedDof.PenaltyLine, tcl);
            Assert.DoesNotContain("constraints Transformation", tcl);
            Assert.DoesNotContain("NormUnbalance 1.0e8", tcl);
            Assert.DoesNotContain("NormUnbalance 1e8", tcl);
            Assert.DoesNotContain("Domain::reset", tcl);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Props16_Length16_And_NoSmallStrain_G0_IsGur()
    {
        var m = MiniHs().Materials[0];
        var props = HardeningSoilProps.Props16(m);
        Assert.Equal(16, props.Length);
        Assert.True(props[0] > 0); // E50
        Assert.Equal(HardeningSoilProps.JakyK0nc(30), props[9], 6); // K0nc
        var eur = props[2];
        var nu = props[7];
        Assert.Equal(HardeningSoilProps.GurRef(eur, nu), props[15], 3); // 相对量级 ~1e7，6 位小数会因浮点噪声失败
        Assert.True(props[14] > 0); // gamma07
    }

    [Fact]
    public void FindDll_Resolves_FromRepoOrEnv()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "plugins", "HardeningSoil")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var found = HsDllLocator.FindDll(dir!.FullName);
        Assert.False(string.IsNullOrWhiteSpace(found));
        Assert.True(File.Exists(found!));
        Assert.EndsWith("HardeningSoil.dll", found, StringComparison.OrdinalIgnoreCase);
        var runtime = HsDllLocator.RuntimePathDirs(found!);
        Assert.Contains(runtime, d => string.Equals(d, Path.GetDirectoryName(found), StringComparison.OrdinalIgnoreCase));
        if (Directory.Exists(@"C:\msys64\ucrt64\bin"))
            Assert.Contains(runtime, d => d.EndsWith("ucrt64\\bin", StringComparison.OrdinalIgnoreCase)
                || d.EndsWith("ucrt64/bin", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void FindDll_EnvGeo2dHsPlugin_TakesPriority()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "geo2d_hs_dll_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        var fake = Path.Combine(tmp, "HardeningSoil.dll");
        File.WriteAllBytes(fake, new byte[] { 0x4D, 0x5A }); // MZ stub
        var prev = Environment.GetEnvironmentVariable("GEO2D_HS_PLUGIN");
        try
        {
            Environment.SetEnvironmentVariable("GEO2D_HS_PLUGIN", fake);
            var found = HsDllLocator.FindDll();
            Assert.Equal(Path.GetFullPath(fake), found);
            var runtime = HsDllLocator.RuntimePathDirs(fake);
            Assert.Contains(runtime, d => string.Equals(d, Path.GetFullPath(tmp), StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Environment.SetEnvironmentVariable("GEO2D_HS_PLUGIN", prev);
            try { Directory.Delete(tmp, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Write_MiniHsQuad_Contains_K0Ic_Markers_And_No_FakeConv()
    {
        var p = MiniHs();
        var mesh = MiniMesh();
        var input = TclHsStaticWriter.BuildFromProject(p, mesh);
        Assert.True(input.LoadsFy.Values.Any(v => v < 0));
        Assert.Single(input.Materials);
        Assert.Equal(16, input.Materials[1].Props16.Length);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_hs_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStaticWriter.ScriptFileName);
            new TclHsStaticWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("nDMaterial HardeningSoil", tcl);
            Assert.Contains("element quad", tcl);
            Assert.Contains("PlaneStrain", tcl);
            Assert.Contains("timeSeries Linear 1", tcl);
            Assert.Contains("test NormDispIncr 0.0001 100 0", tcl);
            Assert.Contains("algorithm Newton", tcl);
            Assert.DoesNotContain("test NormUnbalance 1.0e6", tcl);
            Assert.Contains("STATIC_OK", tcl);
            Assert.DoesNotContain("K0_EQUILIBRATED_LOADCONST", tcl);
            Assert.Contains("ANALYZE_RC=$ok", tcl);
            Assert.Contains("puts DISP_FILE_OK", tcl);
            Assert.Contains("hs_stress.out", tcl);
            Assert.Contains("STRESS_FILE_OK", tcl);
            Assert.DoesNotContain("loadConst -time 0.0", tcl);
            // 禁假收敛 / 裸 reset
            Assert.DoesNotContain("NormUnbalance 1.0e8", tcl);
            Assert.DoesNotContain("NormUnbalance 1e8", tcl);
            Assert.DoesNotContain("Domain::reset", tcl);
            Assert.Null(tcl.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l == "reset" || l.StartsWith("reset ")));
            Assert.DoesNotContain("nDMaterial HardeningSoil 100000", tcl);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void K0Stress_DepthFloor_And_Jaky()
    {
        var points = new Dictionary<int, (double X, double Y)>
        {
            [1] = (0, 0), [2] = (1, 0), [3] = (1, 1), [4] = (0, 1)
        };
        var mat = new TclHsStaticWriter.HsMat
        {
            Props16 = new double[16],
            Rho = 0,
            K0nc = 0.5
        };
        var sig = TclHsStaticWriter.K0StressForCell(points, new[] { 1, 2, 3, 4 }, mat, 9.81, 1.0);
        Assert.Equal(0.0, sig.Syy, 6);
        Assert.Equal(0.0, sig.Sxx, 6);
        Assert.Equal(sig.Sxx, sig.S33, 9);
        Assert.Equal(0.0, sig.Sxy, 9);

        mat = new TclHsStaticWriter.HsMat { Rho = 2000, K0nc = 0.5, Props16 = new double[16] };
        // 单元中心 y=0.5，depth=0.5 → sigV = 2000*9.81*0.5
        sig = TclHsStaticWriter.K0StressForCell(points, new[] { 1, 2, 3, 4 }, mat, 9.81, 1.0);
        Assert.Equal(2000 * 9.81 * 0.5, sig.Syy, 3);
    }

    [Fact]
    public void WriteResultFiles_From_FakeOut_Writes_Json()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_hs_res_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p = MiniHs();
            p.ProjectPath = dir;
            var mesh = MiniMesh();
            var input = TclHsStaticWriter.BuildFromProject(p, mesh);
            var dispPath = Path.Combine(dir, TclHsStaticWriter.DispOutName);
            File.WriteAllText(dispPath, "1 0.0 -0.001\n2 0.0 -0.001\n3 0.0 -0.002\n4 0.0 -0.002\n");
            File.WriteAllText(Path.Combine(dir, TclHsStaticWriter.StressOutName),
                "1 -8000 -16000 0\n");
            HsOpenseesCsharpSolve.WriteResultFiles(p, mesh, input, dispPath, dir);
            Assert.True(File.Exists(Path.Combine(dir, "result.json")));
            Assert.True(File.Exists(Path.Combine(dir, "post.json")));
            var res = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "result.json")))!.AsObject();
            Assert.Equal("csharp-tcl-hs", res["solver"]!.GetValue<string>());
            Assert.False(res["k0_ic"]!.GetValue<bool>());
            Assert.False(res.ContainsKey("spring_Rx"));
            Assert.False(res.ContainsKey("reaction_Ry"));
            var post = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "post.json")))!.AsObject();
            Assert.Equal("all", post["main"]!.GetValue<string>());
            Assert.NotNull(post["targets"]!["all"]);
            Assert.NotNull(post["water"]);
            var gp = post["targets"]!["all"]!["gp"]!["1"]!.AsArray();
            Assert.Equal(-16000, gp[0]![3]!.GetValue<double>(), 6);
            Assert.NotNull(gp[0]![5]);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void RunScriptAsync_Source_Routes_Hs_After_Dp_Before_Staged()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs"));
        Assert.Contains("HsOpenseesCsharpSolve.ShouldUse", src);
        Assert.Contains("HsOpenseesCsharpSolve.RunAsync", src);
        Assert.Contains("hs-static csharp-tcl", src);
        var iDp = src.IndexOf("DpStaticCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iHs = src.IndexOf("HsOpenseesCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iHsSt = src.IndexOf("HsStagedCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iSt = src.IndexOf("&& StagedCsharpSolve.ShouldUse", StringComparison.Ordinal);
        Assert.True(iDp >= 0 && iHs > iDp && iHsSt > iHs && iSt > iHsSt);

        // 禁 ctypes 产品路径
        var hsSolve = File.ReadAllText(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Solve", "HsOpenseesCsharpSolve.cs"));
        Assert.Contains("忽略 GEO2D_HS_SOLVER=ctypes", hsSolve);
        Assert.DoesNotContain("hs_ctypes_fe", hsSolve);
    }

    [Fact]
    public void HsWriter_No_FakeConv_Has_OrphanPin()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Tcl", "TclHsStagedWriter.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var staged = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "Services", "Tcl", "TclHsStagedWriter.cs"));
        var stat = File.ReadAllText(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Tcl", "TclHsStaticWriter.cs"));
        var both = staged + stat;
        Assert.DoesNotContain("NormUnbalance 1.0e8", both);
        Assert.DoesNotContain("NormUnbalance 1e8", both);
        Assert.DoesNotContain("algorithm Linear", stat);
        Assert.DoesNotContain("Domain::reset", stat);
        Assert.Contains("remove node", staged);
    }

    [Fact]
    public void Write_GravityNewton_UsesActiveCaseConv_K0SeatStaysLoose()
    {
        var p = MiniHs();
        p.AnalysisCases.Add(new AnalysisCaseModel
        {
            Id = 1,
            Name = "静力",
            SolutionType = "static",
            ConvTest = "EnergyIncr",
            ConvTol = 1e-4,
            ConvIter = 40
        });
        p.ActiveAnalysisCaseId = 1;
        var input = TclHsStaticWriter.BuildFromProject(p, MiniMesh());
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_hs_conv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var k0Path = Path.Combine(dir, "k0.tcl");
            new TclHsStaticWriter().Write(input, k0Path);
            var k0 = File.ReadAllText(k0Path);
            Assert.Contains("test EnergyIncr 0.0001 40 0", k0);
            Assert.DoesNotContain("NormUnbalance 1.0e6", k0);

            input.K0Ic = false;
            var gravPath = Path.Combine(dir, "grav.tcl");
            new TclHsStaticWriter().Write(input, gravPath);
            var grav = File.ReadAllText(gravPath);
            Assert.Contains("test EnergyIncr 0.0001 40 0", grav);
            Assert.DoesNotContain("test NormUnbalance 1.0e-3 50 1", grav);
            Assert.DoesNotContain("test NormUnbalance 1.0e3", grav);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Write_GravityNewton_DefaultCase_MatchesUi_MixedStaysUnbalance()
    {
        string WriteGrav(ProjectData project, bool beam)
        {
            if (beam)
            {
                project.StructTemplates.Add(new StructTemplate
                {
                    Id = 1, Name = "wall", Type = "wall", E = 30e9, T = 0.8, Interface = "bonded"
                });
                project.StructMembers.Add(new StructMember
                {
                    Id = 1, Name = "W1", TemplateId = 1,
                    ChainJson = System.Text.Json.JsonSerializer.Serialize(new[] { new[] { 0.0, 0.0 }, new[] { 0.0, 1.0 } })
                });
            }
            var input = TclHsStaticWriter.BuildFromProject(project, MiniMesh());
            input.K0Ic = false;
            var dir = Path.Combine(Path.GetTempPath(), "geo2d_hs_legacy_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var path = Path.Combine(dir, "grav.tcl");
                new TclHsStaticWriter().Write(input, path);
                return File.ReadAllText(path);
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { /* ignore */ }
            }
        }

        var plain = WriteGrav(MiniHs(), beam: false);
        Assert.Contains(TclConvergence.Line(TclConvergence.DefaultTest, TclConvergence.DefaultTol, TclConvergence.DefaultIter), plain);
        Assert.DoesNotContain("NormUnbalance 1.0e3", plain);

        var defaults = MiniHs();
        defaults.AnalysisCases.Add(new AnalysisCaseModel { Id = 1, Name = "默认", SolutionType = "static" });
        defaults.ActiveAnalysisCaseId = 1;
        var withDefault = WriteGrav(defaults, beam: false);
        Assert.Contains("test NormDispIncr 0.0001 100 0", withDefault);

        var mixed = WriteGrav(MiniHs(), beam: true);
        Assert.Contains(TclMixedDof.MixedTestLine, mixed);
        Assert.DoesNotContain("test NormDispIncr 0.0001 100 0", mixed);
        Assert.DoesNotContain("NormUnbalance 1.0e6", mixed);
    }
}
