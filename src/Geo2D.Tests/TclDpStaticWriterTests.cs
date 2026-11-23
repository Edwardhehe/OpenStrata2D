using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>C# MC/DP 静力 Tcl 组装器（产品 SolveAsync 尚未分流）。</summary>
public class TclDpStaticWriterTests
{
    private static (ProjectData Project, MeshTablesData Mesh) MiniMcRect()
    {
        var p = new ProjectData { AnalysisMode = "static" };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "clay", Type = "MohrCoulomb",
            E = 30e6, Nu = 0.3, Rho = 1800, C = 1e4, Phi = 30, Psi = 0
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
        p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gx = 0, Gy = -9.81, Target = "*" });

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
        return (p, mesh);
    }

    [Fact]
    public void Build_DruckerPrager_Throws_And_DoesNotConvert()
    {
        var (p, mesh) = MiniMcRect();
        p.Materials[0].Type = "DruckerPrager";
        p.Materials[0].Name = "old-dp";
        var ex = Assert.Throws<InvalidOperationException>(() => TclDpStaticWriter.BuildFromProject(p, mesh));
        Assert.Contains("Drucker-Prager", ex.Message);
        Assert.Contains("已移除", ex.Message);
        Assert.Contains("不会把它自动换成", ex.Message);
        Assert.Equal("DruckerPrager", p.Materials[0].Type);
    }

    [Fact]
    public void BuildFromProject_EmptyMesh_Throws_Chinese()
    {
        var p = new ProjectData();
        p.Materials.Add(new MaterialModel { Id = 1, Type = "MohrCoulomb", E = 1e7, Nu = 0.3, C = 1e4, Phi = 30 });
        var ex = Assert.Throws<InvalidOperationException>(() =>
            TclDpStaticWriter.BuildFromProject(p, new MeshTablesData()));
        Assert.Contains("网格表为空", ex.Message);
    }

    [Fact]
    public void BuildFromProject_ElasticOnly_Throws()
    {
        var p = new ProjectData();
        p.Materials.Add(new MaterialModel { Id = 1, Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800 });
        p.Regions.Add(new RegionModel { Id = 1, MaterialId = 1 });
        var mesh = new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 1, Y = 0 },
                new MeshNodeRow { Id = 3, X = 0, Y = 1 },
            },
            Elements = { new MeshElementRow { Id = 1, ElemType = "tri", N1 = 1, N2 = 2, N3 = 3, RegionId = 1 } }
        };
        var ex = Assert.Throws<InvalidOperationException>(() =>
            TclDpStaticWriter.BuildFromProject(p, mesh));
        Assert.Contains("MohrCoulomb", ex.Message);
    }

    [Fact]
    public void Write_MiniMcQuad_Contains_MohrCoulomb_And_Quad()
    {
        var (p, mesh) = MiniMcRect();
        var input = TclDpStaticWriter.BuildFromProject(p, mesh);
        Assert.True(input.Materials[1].IsDp);
        Assert.True(input.Materials[1].UseTrueMc);
        Assert.True(input.LoadsFy.Values.Any(v => v < 0));

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_dp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclDpStaticWriter.ScriptFileName);
            new TclDpStaticWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("nDMaterial MohrCoulomb", tcl);
            Assert.DoesNotContain("nDMaterial DruckerPrager", tcl);
            Assert.Contains("element quad 1", tcl);
            Assert.DoesNotContain("element SSPquad 1", tcl); // DP 四节点用 quad
            Assert.Contains("fix ", tcl);
            Assert.Contains("pattern Plain", tcl);
            Assert.Contains("analysis Static", tcl);
            Assert.Contains("test NormDispIncr 0.0001 100 0", tcl);
            Assert.Contains("algorithm Newton", tcl);
            Assert.DoesNotContain("geo2dAdaptiveAnalyze", tcl);
            Assert.DoesNotContain("ModifiedNewton", tcl);
            Assert.DoesNotContain("KrylovNewton", tcl);
            Assert.Contains("ANALYZE_RC=$ok", tcl);
            Assert.Contains("DISP_FILE_OK", tcl);
            Assert.Contains("PLASTIC_FILE_OK", tcl);
            Assert.Contains("dp_disp.out", tcl);
            Assert.Contains("dp_plastic.out", tcl);
            Assert.DoesNotContain("openseespy", tcl, StringComparison.OrdinalIgnoreCase);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Adaptive_AnchorsOnUserTol_And_DoesNotDropIterBelow200()
    {
        var (p, mesh) = MiniMcRect();
        p.AnalysisCases.Add(new AnalysisCaseModel
        {
            Id = 1,
            Name = "dp",
            SolutionType = "static",
            ConvTest = "NormUnbalance",
            ConvTol = 1e-4,
            ConvIter = 40
        });
        p.ActiveAnalysisCaseId = 1;
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_dp_adapt_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "a.tcl");
            new TclDpStaticWriter().Write(TclDpStaticWriter.BuildFromProject(p, mesh), path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("test NormUnbalance 0.0001 40 0", tcl);
            Assert.DoesNotContain("geo2dAdaptiveAnalyze", tcl);
            Assert.DoesNotContain("1.0e-2", tcl);

            p.AnalysisCases[0].ConvIter = 300;
            new TclDpStaticWriter().Write(TclDpStaticWriter.BuildFromProject(p, mesh), path);
            tcl = File.ReadAllText(path);
            Assert.Contains("test NormUnbalance 0.0001 300 0", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Write_Tri31_For_Triangle()
    {
        var p = new ProjectData();
        var matTri = new MaterialModel
        {
            Id = 1, Name = "mc", Type = "MohrCoulomb",
            E = 20e6, Nu = 0.25, Rho = 2000, C = 8e3, Phi = 20, Psi = 0
        };
        p.Materials.Add(matTri);
        p.Regions.Add(new RegionModel { Id = 1, MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Edge = "bottom", FixUx = 1, FixUy = 1 });
        var mesh = new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 2, Y = 0 },
                new MeshNodeRow { Id = 3, X = 1, Y = 1 },
            },
            Elements = { new MeshElementRow { Id = 7, ElemType = "tri", N1 = 1, N2 = 2, N3 = 3, RegionId = 1 } }
        };
        var input = TclDpStaticWriter.BuildFromProject(p, mesh);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_dp_tri_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "t.tcl");
            new TclDpStaticWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("element tri31 7 1 2 3 1 PlaneStrain 1", tcl);
            Assert.Contains("nDMaterial MohrCoulomb 1", tcl);
            Assert.DoesNotContain("nDMaterial DruckerPrager", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Write_ClockwiseQuad_Is_Reversed_To_CounterClockwise()
    {
        var p = new ProjectData();
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "mc", Type = "MohrCoulomb",
            E = 30e6, Nu = 0.3, Rho = 1800, C = 20e3, Phi = 25, Psi = 0
        });
        p.Regions.Add(new RegionModel { Id = 1, MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Edge = "bottom", FixUx = 1, FixUy = 1 });
        // 1→2→3→4 为顺时针；(0,0)→(0,1)→(1,1)→(1,0)。
        var mesh = new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 0, Y = 1 },
                new MeshNodeRow { Id = 3, X = 1, Y = 1 },
                new MeshNodeRow { Id = 4, X = 1, Y = 0 },
            },
            Elements = { new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 } }
        };
        var input = TclDpStaticWriter.BuildFromProject(p, mesh);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_dp_ccw_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclDpStaticWriter.ScriptFileName);
            new TclDpStaticWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("element quad 1 1 4 3 2 1 PlaneStrain 1", tcl);
            Assert.DoesNotContain("element quad 1 1 2 3 4", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void WriteFromProject_Reads_Mesh_And_Writes()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_dp_fromproj_" + Guid.NewGuid().ToString("N"));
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
            p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
            db.Save(p);
            p = db.Load(p.DbPath);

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

            var tclPath = new TclDpStaticWriter().WriteFromProject(p, db);
            Assert.True(File.Exists(tclPath));
            Assert.EndsWith("dp_static.tcl", tclPath);
            Assert.Contains("nDMaterial MohrCoulomb", File.ReadAllText(tclPath));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void OpenSees_Smoke_MiniDp_Or_Skip()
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
            Console.WriteLine("[SKIP] OpenSees_Smoke_MiniDp: OpenSees.exe not found (set GEO2D_OPENSEES_EXE)");
            return;
        }
        Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", exe);

        var (p, mesh) = MiniMcRect();
        var input = TclDpStaticWriter.BuildFromProject(p, mesh);
        input.NSteps = 5;
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_os_dp_smoke_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var tcl = Path.Combine(dir, TclDpStaticWriter.ScriptFileName);
            new TclDpStaticWriter().Write(input, tcl);
            var mcDll = McDllLocator.RequireDll(AppContext.BaseDirectory);
            var extra = McDllLocator.RuntimePathDirs(mcDll);
            var result = new OpenSeesRunner().RunTcl(tcl, line => Console.WriteLine(line),
                requireMarkers: new[] { "ANALYZE_RC=0", "DISP_FILE_OK" },
                hintDir: Path.GetDirectoryName(exe),
                extraPathDirs: extra);
            Assert.True(result.Ok, "ANALYZE_RC not 0: " + result.Output);
            Assert.Contains("nDMaterial MohrCoulomb", File.ReadAllText(tcl));
            Assert.True(File.Exists(Path.Combine(dir, TclDpStaticWriter.DispOutName)));
            Assert.True(File.Exists(Path.Combine(dir, TclDpStaticWriter.PlasticOutName)));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void SolveAsync_Now_Routes_Dp_Via_DpStaticCsharpSolve()
    {
        // 分流在 DpStaticCsharpSolve；本组装器被其调用
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs"));
        Assert.Contains("ElasticStaticCsharpSolve.ShouldUse", src);
        Assert.Contains("DpStaticCsharpSolve.ShouldUse", src);
        Assert.Contains("DpStaticCsharpSolve.RunAsync", src);
    }
}
