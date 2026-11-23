using System.IO;
using System.Text.Json;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 用产品 Tcl 生成器复现 <c>examples/foundation_beam_ps</c>：
/// 30×12 m 弹性土 + 顶边条基梁 + 跨中 300 kN。
/// </summary>
public class FoundationBeamPsWriterTests
{
    const double L = 30.0;
    const double H = 12.0;
    const int Nx = 40;
    const int Ny = 16;
    const double Esoil = 4.0e7;
    const double Nu = 0.3;
    const double Ebeam = 3.0e10;
    const double Abeam = 0.8;
    const double P = 300000.0;
    /// <summary>手写 Tcl 金样：跨中土节点竖向位移（m）。</summary>
    const double GoldMidUy = -0.00545067780858015955;
    /// <summary>手写 Tcl 金样：梁端弯矩绝对值最大值（N·m）。</summary>
    const double GoldMaxAbsM = 403465.3763188405;

    static double Izz => 1.0 * Math.Pow(0.8, 3) / 12.0;

    static int Nid(int i, int j) => j * (Nx + 1) + i + 1;

    /// <summary>与 run_model.tcl 相同的结构化网格 + 顶边连续梁 + 跨中点力。</summary>
    static (ProjectData Project, MeshTablesData Mesh) Build()
    {
        var dx = L / Nx;
        var dy = H / Ny;
        var p = new ProjectData { AnalysisMode = "static" };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = Esoil, Nu = Nu, Rho = 0
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
        p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
        p.Points.Add(new GeoPoint { Id = 5, X = L / 2.0, Y = H, Name = "mid" });
        p.Loads.Add(new LoadModel
        {
            Id = 1, Name = "P", Type = "point_force", Target = "P5", Fx = 0, Fy = -P
        });
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "footing", Type = "beam", Element = "beam",
            E = Ebeam, A = Abeam, I = Izz, Spacing = 1, Interface = "bonded"
        });
        var top = new List<double[]>();
        for (var i = 0; i <= Nx; i++)
            top.Add(new[] { i * dx, H });
        p.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "B1", TemplateId = 1,
            ChainJson = JsonSerializer.Serialize(top),
            FixStart = "free", FixEnd = "free"
        });

        var mesh = new MeshTablesData();
        for (var j = 0; j <= Ny; j++)
        {
            for (var i = 0; i <= Nx; i++)
            {
                mesh.Nodes.Add(new MeshNodeRow
                {
                    Id = Nid(i, j), X = i * dx, Y = j * dy
                });
            }
        }
        var etag = 1;
        for (var j = 0; j < Ny; j++)
        {
            for (var i = 0; i < Nx; i++)
            {
                mesh.Elements.Add(new MeshElementRow
                {
                    Id = etag++,
                    ElemType = "quad",
                    N1 = Nid(i, j),
                    N2 = Nid(i + 1, j),
                    N3 = Nid(i + 1, j + 1),
                    N4 = Nid(i, j + 1),
                    RegionId = 1
                });
            }
        }
        return (p, mesh);
    }

    static string? FindOpenSees()
    {
        var exe = OpenSeesRunner.FindExe(AppContext.BaseDirectory)
                  ?? OpenSeesRunner.FindExe(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")));
        if (exe != null) return exe;
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null)
        {
            var cand = Path.Combine(d.FullName, "artifacts", "solvers", "OpenSees.exe");
            if (File.Exists(cand)) return cand;
            d = d.Parent;
        }
        return null;
    }

    [Fact]
    public void Write_Contains_Sspquad_Beam_Penalty_NormUnbalance()
    {
        var (p, mesh) = Build();
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Structs);
        Assert.Equal(Nx, input.Structs!.Beams.Count);
        Assert.Equal(Nx + 1, input.Structs.Twins.Count);
        Assert.Contains(input.LoadsFy, kv => Math.Abs(kv.Value + P) < 1e-6);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_fbeam_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclElasticStaticWriter.ScriptFileName);
            new TclElasticStaticWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("nDMaterial ElasticIsotropic", tcl);
            Assert.Contains("element SSPquad", tcl);
            Assert.Contains("element elasticBeamColumn", tcl);
            Assert.Contains("equalDOF", tcl);
            Assert.Contains("constraints Penalty 1.0e12 1.0e12", tcl);
            Assert.Contains(TclMixedDof.MixedTestLine, tcl);
            Assert.DoesNotContain("test NormDispIncr 0.0001 100 0", tcl);
            Assert.Contains("load ", tcl);
            Assert.Contains("-300000", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    [Fact]
    public void OpenSees_MatchesHandTclGold_Or_Skip()
    {
        var exe = FindOpenSees();
        if (exe == null)
        {
            Console.WriteLine("[SKIP] FoundationBeamPs: OpenSees.exe not found");
            return;
        }
        Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", exe);

        var (p, mesh) = Build();
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_fbeam_os_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var tcl = Path.Combine(dir, TclElasticStaticWriter.ScriptFileName);
            new TclElasticStaticWriter().Write(input, tcl);
            var result = new OpenSeesRunner().RunTcl(tcl, line => Console.WriteLine(line),
                hintDir: Path.GetDirectoryName(exe));
            Assert.True(result.Ok, "ANALYZE_RC not 0:\n" + result.Output);

            var disp = ElasticStaticCsharpSolve.ParseDisp(Path.Combine(dir, TclElasticStaticWriter.DispOutName));
            var mid = Nid(Nx / 2, Ny);
            Assert.True(disp.TryGetValue(mid, out var u), "缺跨中位移");
            Console.WriteLine($"MID_UY={u.Uy} gold={GoldMidUy} rel={Math.Abs(u.Uy - GoldMidUy) / Math.Abs(GoldMidUy)}");
            Assert.True(Math.Abs(u.Uy - GoldMidUy) / Math.Abs(GoldMidUy) < 1e-3,
                $"MID_UY={u.Uy} gold={GoldMidUy}");

            var forces = StagedCsharpSolve.ParseLocalForces(Path.Combine(dir, TclElasticStaticWriter.ForceOutName));
            var maxAbsM = 0.0;
            foreach (var b in input.Structs!.Beams)
            {
                if (!forces.TryGetValue(b.Tag, out var f) || f.Length < 6) continue;
                maxAbsM = Math.Max(maxAbsM, Math.Abs(f[2]));
                maxAbsM = Math.Max(maxAbsM, Math.Abs(f[5]));
            }
            Assert.True(maxAbsM > 1.0, "梁弯矩仍为 0（混 ndf 假收敛？）");
            Console.WriteLine($"MAX_ABS_M={maxAbsM} gold={GoldMaxAbsM} rel={Math.Abs(maxAbsM - GoldMaxAbsM) / GoldMaxAbsM}");
            Assert.True(Math.Abs(maxAbsM - GoldMaxAbsM) / GoldMaxAbsM < 1e-2,
                $"MAX_ABS_M={maxAbsM} gold={GoldMaxAbsM}");
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }
}
