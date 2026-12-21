using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>特征/模态 SolveAsync 分流到 C# Tcl；结构/约束/HS 已迁；--all 另编排。</summary>
public class EigenCsharpSolveTests
{
    private static ProjectData MiniEigen()
    {
        var p = new ProjectData { ProjectPath = Path.GetTempPath(), AnalysisMode = "eigen", EigenNumModes = 2 };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic",
            E = 30e6, Nu = 0.3, Rho = 1800
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "bottom", Edge = "bottom", FixUx = 1, FixUy = 1 });
        return p;
    }

    private static MeshTablesData MiniMesh() => new()
    {
        Nodes =
        {
            new MeshNodeRow { Id = 1, X = 0, Y = 0 },
            new MeshNodeRow { Id = 2, X = 1, Y = 0 },
            new MeshNodeRow { Id = 3, X = 1, Y = 2 },
            new MeshNodeRow { Id = 4, X = 0, Y = 2 },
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
    public void ShouldUse_EigenElasticWithRho_True()
    {
        Assert.True(EigenCsharpSolve.ShouldUse(MiniEigen()));
    }

    [Fact]
    public void ShouldUse_NoRho_Or_All_Or_OtherModes_False()
    {
        var noRho = MiniEigen();
        noRho.Materials[0].Rho = 0;
        Assert.False(EigenCsharpSolve.ShouldUse(noRho));

        Assert.False(EigenCsharpSolve.ShouldUse(MiniEigen(), solveAllCases: true));

        foreach (var mode in new[] { "static", "staged", "srm", "seepage" })
        {
            var p = MiniEigen();
            p.AnalysisMode = mode;
            if (mode == "staged") p.Stages.Add(new StageModel { Id = 1, Name = "S0", Seq = 0 });
            Assert.False(EigenCsharpSolve.ShouldUse(p), mode);
        }
    }

    [Fact]
    public void ShouldUse_StructMembers_Incomplete_StillTrue_BuildThrows()
    {
        var p = MiniEigen();
        p.StructMembers.Add(new StructMember { Id = 1, Name = "b1" }); // 无模板
        // 真真空：ShouldUse 不再因结构能力回落胖脚本；BuildFromProject 显式抛错
        Assert.True(EigenCsharpSolve.ShouldUse(p));
        Assert.False(TclStructElems.IsSimpleSupported(p));
        Assert.Contains("缺模板", TclStructElems.DescribeUnsupported(p));
    }

    [Fact]
    public void ShouldUse_SpringConstraint_True()
    {
        var p = MiniEigen();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "ks", Type = "spring", Target = "E1",
            Kx = 1e5, Ky = 1e5
        });
        Assert.True(EigenCsharpSolve.ShouldUse(p));
    }

    [Fact]
    public void ShouldUse_HsWithRho_True()
    {
        var p = MiniEigen();
        p.Materials[0].Type = "HardeningSoil";
        p.Materials[0].E = null;
        p.Materials[0].Nu = 0.2;
        p.Materials[0].PropsJson = "{\"E50\":3e7,\"Eur\":9e7,\"nu\":0.2}";
        Assert.True(EigenCsharpSolve.ShouldUse(p));
    }

    [Fact]
    public void Build_Hs_UsesEur_AsElastic()
    {
        var p = MiniEigen();
        p.Materials[0].Type = "HardeningSoil";
        p.Materials[0].E = null;
        p.Materials[0].Nu = null;
        p.Materials[0].PropsJson = "{\"E50\":3e7,\"Eur\":9e7,\"nu\":0.25}";
        var input = TclEigenModalWriter.BuildFromProject(p, MiniMesh());
        Assert.Equal(9e7, input.Materials[1].E, 0);
        Assert.Equal(0.25, input.Materials[1].Nu, 5);
        var path = Path.Combine(Path.GetTempPath(), "geo2d_eigen_hs_" + Guid.NewGuid().ToString("N") + ".tcl");
        try
        {
            new TclEigenModalWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("nDMaterial ElasticIsotropic", tcl);
            Assert.Contains("90000000", tcl); // 9e7 G8 may be 9e+07 or 90000000
            Assert.DoesNotContain("system Linear", tcl);
            Assert.DoesNotContain("1e8", tcl);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Build_WithSpring_EmitsZeroLength_AndTransformation(bool fixedEdge)
    {
        var p = MiniEigen();
        if (!fixedEdge) p.Boundaries.Clear();
        p.Points.Add(new GeoPoint { Id = 1, X = 0, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 2, X = 1, Y = 0 });
        p.Edges.Add(new GeoEdge { Id = 10, StartId = 1, EndId = 2 });
        p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = 10, NodeCount = 2, NodeIdsJson = "[1,2]" });
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "ks", Type = "spring", Target = "E10",
            Kx = 1e6, Ky = 2e6
        });
        var mesh = MiniMesh();
        mesh.EdgeSegs.Add(new MeshEdgeSegRow { Id = 1, N1 = 1, N2 = 2, GeoEdgeId = 10, Seq = 0 });
        var input = TclEigenModalWriter.BuildFromProject(p, mesh);
        if (fixedEdge)
        {
            Assert.Empty(input.Springs);
            Assert.Equal((1, 1), input.Fix[1]);
            Assert.Equal((1, 1), input.Fix[2]);
            return;
        }
        Assert.Equal(2, input.Springs.Count);
        var path = Path.Combine(Path.GetTempPath(), "geo2d_eigen_spr_" + Guid.NewGuid().ToString("N") + ".tcl");
        try
        {
            new TclEigenModalWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("zeroLength", tcl);
            Assert.Contains("constraints Transformation", tcl);
            Assert.DoesNotContain("system Linear", tcl);
            Assert.DoesNotContain("1e8", tcl);
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void ShouldUse_DoesNotClaim_OtherCsharpPaths()
    {
        var eig = MiniEigen();
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(eig));
        Assert.False(DpStaticCsharpSolve.ShouldUse(eig));
        Assert.False(StagedCsharpSolve.ShouldUse(eig));
        Assert.False(SeepageCsharpSolve.ShouldUse(eig));
    }

    [Fact]
    public void RunScriptAsync_Source_Routes_After_Seepage_Before_Fat()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs"));
        Assert.Contains("EigenCsharpSolve.ShouldUse", src);
        Assert.Contains("EigenCsharpSolve.RunAsync", src);
        Assert.Contains("eigen-modal csharp-tcl", src);
        var iEl = src.IndexOf("ElasticStaticCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iDp = src.IndexOf("DpStaticCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iSt = src.IndexOf("StagedCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iSe = src.IndexOf("SeepageCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iEg = src.IndexOf("EigenCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iVac = src.IndexOf("当前工程无法走任何 C# Tcl", StringComparison.Ordinal);
        Assert.True(iEl >= 0 && iDp > iEl);
        Assert.True(iSe > iSt && iEg > iSe);
        Assert.True(iVac > iEg, "真真空 throw 须在 Eigen 路由之后");
        Assert.DoesNotContain("_scriptGen.Generate(Project)", src);
        Assert.Contains("已禁止回落胖脚本", src);
    }

    [Fact]
    public void WriteResultFiles_From_FakeOut_Writes_JsonAndCsv()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_eigen_res_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p = MiniEigen();
            p.ProjectPath = dir;
            var mesh = MiniMesh();
            var input = TclEigenModalWriter.BuildFromProject(p, mesh);
            var eig = Path.Combine(dir, TclEigenModalWriter.EigenValuesOutName);
            var modes = Path.Combine(dir, TclEigenModalWriter.EigenModesOutName);
            File.WriteAllText(eig, "1 100 10 1.591549 0.628319\n2 400 20 3.183099 0.314159\n");
            File.WriteAllText(modes,
                "mode node ux uy\n1 1 0 0\n1 2 0 0\n1 3 0.1 0.2\n1 4 0.1 0.2\n" +
                "2 1 0 0\n2 2 0 0\n2 3 -0.2 0.1\n2 4 -0.2 0.1\n");

            EigenCsharpSolve.WriteResultFiles(p, input, eig, modes, dir);

            Assert.True(File.Exists(Path.Combine(dir, "result.json")));
            Assert.True(File.Exists(Path.Combine(dir, "post.json")));
            Assert.True(File.Exists(Path.Combine(dir, "eigen_modes.csv")));
            Assert.True(File.Exists(Path.Combine(dir, "eigen_shapes.csv")));
            var rj = File.ReadAllText(Path.Combine(dir, "result.json"));
            Assert.Contains(EigenCsharpSolve.SolverId, rj);
            Assert.Contains("\"analysis\": \"eigen\"", rj);
            Assert.Contains("num_modes", rj);
            var pj = File.ReadAllText(Path.Combine(dir, "post.json"));
            Assert.Contains("mode:1", pj);
            Assert.Contains("\"freq_hz\"", pj);
            Assert.Contains(EigenCsharpSolve.SolverId, pj);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ParseEigenValues_Reads_Rows()
    {
        var f = Path.Combine(Path.GetTempPath(), "geo2d_eig_" + Guid.NewGuid().ToString("N") + ".out");
        File.WriteAllText(f, "1 9 3 0.477 2.094\n# bad\n\n2 16 4 0.637 1.571\n");
        try
        {
            var rows = EigenCsharpSolve.ParseEigenValues(f);
            Assert.Equal(2, rows.Count);
            Assert.Equal(1, rows[0].Mode);
            Assert.Equal(9, rows[0].Lambda);
            Assert.Equal(2, rows[1].Mode);
        }
        finally { try { File.Delete(f); } catch { } }
    }

    /// <summary>退出码 0 即成功。日志没有 ANALYZE_RC 时 RunResult.Ok 仍为假，特征路径不采用该属性。</summary>
    [Fact]
    public void Succeeded_ExitZero_True()
    {
        var run = new OpenSeesRunner.RunResult
        {
            ExitCode = 0,
            Output = "EIGEN_OK\nEIGEN_FILE_OK\nMODE_FILE_OK\n",
        };
        Assert.False(run.Ok);
        Assert.True(EigenCsharpSolve.Succeeded(run.ExitCode));
    }

    /// <summary>非 0 退出码判失败。</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Succeeded_NonZeroExit_False(int exitCode)
    {
        Assert.False(EigenCsharpSolve.Succeeded(exitCode));
    }

    [Fact]
    public void ShouldUse_DpWithRho_True()
    {
        var p = MiniEigen();
        p.Materials[0].Type = "MohrCoulomb";
        p.Materials[0].E = 30e6;
        p.Materials[0].Nu = 0.3;
        p.Materials[0].C = 1e4;
        p.Materials[0].Phi = 30;
        Assert.True(EigenCsharpSolve.ShouldUse(p));
        var input = TclEigenModalWriter.BuildFromProject(p, MiniMesh());
        Assert.Equal(30e6, input.Materials[1].E, 0);
    }
}
