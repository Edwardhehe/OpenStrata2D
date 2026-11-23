using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>C# 弹性静力 Tcl 组装器 + OpenSeesRunner（产品 SolveAsync 尚未分流）。</summary>
public class TclElasticStaticWriterTests
{
    private static (ProjectData Project, MeshTablesData Mesh) MiniRect()
    {
        var p = new ProjectData();
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800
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
    public void BuildFromProject_EmptyMesh_Throws_ClearMessage()
    {
        var p = new ProjectData();
        var ex = Assert.Throws<InvalidOperationException>(() =>
            TclElasticStaticWriter.BuildFromProject(p, new MeshTablesData()));
        Assert.Contains("mesh_nodes", ex.Message);
    }

    [Fact]
    public void Write_MiniMesh_Contains_KeyTclFragments()
    {
        var (p, mesh) = MiniRect();
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        Assert.Equal(4, input.Points.Count);
        Assert.Single(input.Cells);
        Assert.True(input.Fix.Count >= 3); // bottom+left+right corners
        Assert.True(input.LoadsFy.Values.Any(v => v < 0));

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_elastic_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclElasticStaticWriter.ScriptFileName);
            new TclElasticStaticWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("model BasicBuilder", tcl);
            Assert.Contains("nDMaterial ElasticIsotropic", tcl);
            Assert.Contains("node 1", tcl);
            Assert.Contains("element SSPquad", tcl);
            Assert.Contains("fix ", tcl);
            Assert.Contains("pattern Plain", tcl);
            Assert.Contains("load ", tcl);
            Assert.Contains("analysis Static", tcl);
            Assert.Contains("ANALYZE_RC=$ok", tcl);
            Assert.Contains("DISP_FILE_OK", tcl);
            Assert.DoesNotContain("openseespy", tcl, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("import opensees", tcl, StringComparison.OrdinalIgnoreCase);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void WriteFromProject_Reads_MeshTables_And_Writes_Tcl()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_fromproj_" + Guid.NewGuid().ToString("N"));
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

            var tclPath = new TclElasticStaticWriter().WriteFromProject(p, db);
            Assert.True(File.Exists(tclPath));
            Assert.EndsWith("elastic_static.tcl", tclPath);
            var tcl = File.ReadAllText(tclPath);
            Assert.Contains("model BasicBuilder", tcl);
            Assert.Contains("element SSPquad 1", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void OpenSees_Smoke_MiniStatic_Or_Skip()
    {
        var exe = OpenSeesRunner.FindExe(AppContext.BaseDirectory)
                   ?? OpenSeesRunner.FindExe(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")));
        // also probe repo artifacts via walking up from test bin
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
            Console.WriteLine("[SKIP] OpenSees_Smoke: OpenSees.exe not found (set GEO2D_OPENSEES_EXE)");
            return;
        }
        Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", exe);

        var (p, mesh) = MiniRect();
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_os_smoke_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var tcl = Path.Combine(dir, TclElasticStaticWriter.ScriptFileName);
            new TclElasticStaticWriter().Write(input, tcl);
            var result = new OpenSeesRunner().RunTcl(tcl, line => Console.WriteLine(line), hintDir: Path.GetDirectoryName(exe));
            Assert.True(result.Ok, "ANALYZE_RC not 0");
            Assert.True(File.Exists(Path.Combine(dir, TclElasticStaticWriter.DispOutName)));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
