using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>稳态渗流 Tcl 组装器（本步不接 Solve / SeepageCsharpSolve）。</summary>
public class TclSeepageSteadyWriterTests
{
    /// <summary>单四边形 + 左右 BOX 水头（上游 10、下游 0）。</summary>
    private static (ProjectData Project, MeshTablesData Mesh) MiniSeepageRect()
    {
        var p = new ProjectData();
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic",
            E = 30e6, Nu = 0.3, Rho = 1800, Permeability = 1e-4
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.SeepageBcs.Add(new SeepageBcModel
        {
            Id = 1, Name = "upstream", Kind = "nodal_head", Target = "BOX",
            Value = 10, HeadType = "total", Group = "seep",
            BoxX0 = -0.05, BoxY0 = -0.05, BoxX1 = 0.05, BoxY1 = 1.05
        });
        p.SeepageBcs.Add(new SeepageBcModel
        {
            Id = 2, Name = "downstream", Kind = "nodal_head", Target = "BOX",
            Value = 0, HeadType = "total", Group = "seep",
            BoxX0 = 1.95, BoxY0 = -0.05, BoxX1 = 2.05, BoxY1 = 1.05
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
                new MeshElementRow
                {
                    Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1
                }
            },
            EdgeSegs =
            {
                new MeshEdgeSegRow { Id = 1, N1 = 1, N2 = 4, GeoEdgeId = 1 },
                new MeshEdgeSegRow { Id = 2, N1 = 2, N2 = 3, GeoEdgeId = 2 },
            }
        };
        return (p, mesh);
    }

    [Fact]
    public void BuildFromProject_EmptyMesh_Throws_Chinese()
    {
        var p = new ProjectData();
        var ex = Assert.Throws<InvalidOperationException>(() =>
            TclSeepageSteadyWriter.BuildFromProject(p, new MeshTablesData()));
        Assert.Contains("mesh_nodes", ex.Message);
    }

    [Fact]
    public void BuildFromProject_Applies_BoxHeads_And_RegionK()
    {
        var (p, mesh) = MiniSeepageRect();
        var input = TclSeepageSteadyWriter.BuildFromProject(p, mesh);
        Assert.Equal(4, input.Points.Count);
        Assert.Single(input.Cells);
        Assert.Equal(1e-4, input.RegionK[1]);
        Assert.False(input.UsedDefaultK);
        // left nodes 1,4 → h=10; right 2,3 → h=0
        Assert.Equal(10, input.Heads[1]);
        Assert.Equal(10, input.Heads[4]);
        Assert.Equal(0, input.Heads[2]);
        Assert.Equal(0, input.Heads[3]);
        Assert.True(input.Heads.Count >= 2);
    }

    [Fact]
    public void BuildFromProject_DefaultK_When_Permeability_Missing()
    {
        var (p, mesh) = MiniSeepageRect();
        p.Materials[0].Permeability = null;
        var input = TclSeepageSteadyWriter.BuildFromProject(p, mesh);
        Assert.Equal(TclSeepageSteadyWriter.KDefault, input.RegionK[1]);
        Assert.True(input.UsedDefaultK);
    }

    [Fact]
    public void AssemblePairSprings_PositiveOffDiagonalContribution()
    {
        var (p, mesh) = MiniSeepageRect();
        var input = TclSeepageSteadyWriter.BuildFromProject(p, mesh);
        var pair = TclSeepageSteadyWriter.AssemblePairSprings(input);
        Assert.NotEmpty(pair);
        Assert.True(pair.Values.Any(v => Math.Abs(v) > 1e-20));
    }

    [Fact]
    public void Write_MiniMesh_Contains_KeyTclFragments()
    {
        var (p, mesh) = MiniSeepageRect();
        var input = TclSeepageSteadyWriter.BuildFromProject(p, mesh);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_seepage_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclSeepageSteadyWriter.ScriptFileName);
            new TclSeepageSteadyWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("wipe", tcl);
            Assert.Contains("model basic -ndm 2 -ndf 2", tcl);
            Assert.Contains("node 1", tcl);
            Assert.Contains("fix 1 0 1", tcl);
            Assert.Contains("uniaxialMaterial Elastic", tcl);
            Assert.Contains("element twoNodeLink", tcl);
            Assert.Contains("-orient 1 0 0 0 1 0", tcl);
            Assert.Contains("sp 1 1 10", tcl);
            Assert.Contains("sp 2 1 0", tcl);
            Assert.Contains("analysis Static", tcl);
            Assert.Contains("test NormDispIncr 0.0001 100 0", tcl);
            Assert.DoesNotContain("test NormDispIncr 1.0e-9 40 0", tcl);
            Assert.Contains("set ok [analyze 1]", tcl);
            Assert.Contains("algorithm Newton", tcl);
            Assert.Contains("ANALYZE_RC=$ok", tcl);
            Assert.Contains("HEAD_FILE_OK", tcl);
            Assert.Contains(TclSeepageSteadyWriter.HeadOutName, tcl);
            Assert.DoesNotContain("openseespy", tcl, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("GEO2D_SEEPAGE_BACKEND", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>
    /// 无工况时渗流 Tcl 用默认位移增量准则；当前工况另设准则时写出那一条。不跑 OpenSees。
    /// </summary>
    [Fact]
    public void Write_UsesAnalysisCaseConvergence_OrDefaultWithoutCase()
    {
        var (p, mesh) = MiniSeepageRect();
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_seep_conv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclSeepageSteadyWriter.ScriptFileName);
            var plain = TclSeepageSteadyWriter.BuildFromProject(p, mesh);
            Assert.Equal(TclConvergence.DefaultTest, plain.ConvTest);
            Assert.Equal(TclConvergence.DefaultTol, plain.ConvTol);
            Assert.Equal(TclConvergence.DefaultIter, plain.ConvIter);
            var stagedPlain = StagedSeepageCoupling.TryBuildSeepageInput(
                p, mesh, new HashSet<int> { 1 }, new Dictionary<long, RegionWater>());
            Assert.NotNull(stagedPlain);
            Assert.Equal(TclConvergence.DefaultTest, stagedPlain!.ConvTest);
            Assert.Equal(TclConvergence.DefaultTol, stagedPlain.ConvTol);
            Assert.Equal(TclConvergence.DefaultIter, stagedPlain.ConvIter);

            new TclSeepageSteadyWriter().Write(plain, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("test NormDispIncr 0.0001 100 0", tcl);
            Assert.DoesNotContain("1.0e-9", tcl);
            AssertOnce(tcl);

            p.AnalysisCases.Add(new AnalysisCaseModel
            {
                Id = 1,
                Name = "渗流",
                SolutionType = "seepage",
                ConvTest = "NormUnbalance",
                ConvTol = 1e-3,
                ConvIter = 25
            });
            p.ActiveAnalysisCaseId = 1;
            var unbalance = TclSeepageSteadyWriter.BuildFromProject(p, mesh);
            Assert.Equal(TclConvergence.Unbalance, unbalance.ConvTest);
            Assert.Equal(1e-3, unbalance.ConvTol);
            Assert.Equal(25, unbalance.ConvIter);
            new TclSeepageSteadyWriter().Write(unbalance, path);
            tcl = File.ReadAllText(path);
            Assert.Contains("test NormUnbalance 0.001 25 0", tcl);
            Assert.DoesNotContain("test NormDispIncr 0.0001 100 0", tcl);
            Assert.DoesNotContain("1.0e-9", tcl);
            AssertOnce(tcl);

            p.AnalysisCases[0].ConvTest = "EnergyIncr";
            p.AnalysisCases[0].ConvTol = 1e-4;
            p.AnalysisCases[0].ConvIter = 40;
            var energy = StagedSeepageCoupling.TryBuildSeepageInput(
                p, mesh, new HashSet<int> { 1 }, new Dictionary<long, RegionWater>());
            Assert.NotNull(energy);
            Assert.Equal(TclConvergence.Energy, energy!.ConvTest);
            Assert.Equal(1e-4, energy.ConvTol);
            Assert.Equal(40, energy.ConvIter);
            new TclSeepageSteadyWriter().Write(energy, path);
            tcl = File.ReadAllText(path);
            Assert.Contains("test EnergyIncr 0.0001 40 0", tcl);
            Assert.DoesNotContain("1.0e-9", tcl);
            AssertOnce(tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>仍是一次 Newton <c>analyze</c>，失败退出，不换算法。</summary>
    private static void AssertOnce(string tcl)
    {
        Assert.Contains("set ok [analyze 1]", tcl);
        Assert.Equal(1, tcl.Split("analyze").Length - 1);
        Assert.Contains("algorithm Newton", tcl);
        Assert.Contains("if {$ok != 0} { exit $ok }", tcl);
        Assert.DoesNotContain("ModifiedNewton", tcl);
        Assert.DoesNotContain("KrylovNewton", tcl);
        Assert.DoesNotContain("NewtonLineSearch", tcl);
        Assert.DoesNotContain("BFGS", tcl);
    }

    [Fact]
    public void Write_Tri31_Style_Triangle_Also_Assembles()
    {
        var (p, mesh) = MiniSeepageRect();
        mesh.Elements.Clear();
        mesh.Elements.Add(new MeshElementRow
        {
            Id = 1, ElemType = "tri", N1 = 1, N2 = 2, N3 = 4, N4 = null, RegionId = 1
        });
        // right BC still on nodes 2; add node 3 unused ok — remove unused by only using 1,2,4
        // keep points; heads for 1,4 left and 2 right still set via BOX
        var input = TclSeepageSteadyWriter.BuildFromProject(p, mesh);
        Assert.Single(input.Cells);
        Assert.Equal(3, input.Cells[0].Conn.Count);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_seep_tri_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "seepage.tcl");
            new TclSeepageSteadyWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("twoNodeLink", tcl);
            Assert.Contains("ANALYZE_RC=$ok", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void OpenSees_Smoke_MiniSeepage_Or_Skip()
    {
        var exe = OpenSeesRunner.FindExe(AppContext.BaseDirectory)
                   ?? OpenSeesRunner.FindExe(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")));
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
            Console.WriteLine("[SKIP] OpenSees_Smoke seepage: OpenSees.exe not found (set GEO2D_OPENSEES_EXE)");
            return;
        }
        Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", exe);

        var (p, mesh) = MiniSeepageRect();
        var input = TclSeepageSteadyWriter.BuildFromProject(p, mesh);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_os_seep_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var tcl = Path.Combine(dir, TclSeepageSteadyWriter.ScriptFileName);
            new TclSeepageSteadyWriter().Write(input, tcl);
            var result = new OpenSeesRunner().RunTcl(
                tcl,
                line => Console.WriteLine(line),
                requireMarkers: new[] { "ANALYZE_RC=0", "HEAD_FILE_OK" },
                hintDir: Path.GetDirectoryName(exe));
            Assert.True(result.Ok, "ANALYZE_RC not 0");
            Assert.True(File.Exists(Path.Combine(dir, TclSeepageSteadyWriter.HeadOutName)));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
