using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>薄剖分脚本 + MESH_PARAMS；产品 MeshAsync 已接 GenerateMeshOnly。</summary>
public class MeshOnlyScriptTests
{
    private static ProjectData RectProject()
    {
        var p = new ProjectData();
        var geo = new GeometryService();
        geo.AddLoopRegion(p, "soil", null, geo.BuildLoop(p, new[] { (0.0, 0.0), (10.0, 0.0), (10.0, 5.0), (0.0, 5.0) }));
        p.MeshSettings.Add(new MeshSettingsModel { Id = 1, Lc = 2.0, ElementType = "quad" });
        p.Materials.Add(new MaterialModel { Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*", CaseId = 1 });
        p.Cases.Add(new LoadCaseModel { Id = 1, Name = "Case1", Stage = 1 });
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "fix", Target = "E1", Type = "fixed" });
        p.Stages.Add(new StageModel { Id = 1, Name = "S1", Seq = 1 });
        p.AnalysisMode = "staged";
        return p;
    }

    [Fact]
    public void MeshParamsJson_Omits_Solve_Fields()
    {
        var root = ScriptGenerator.MeshParamsJson(RectProject());
        foreach (var key in new[]
                 {
                     "materials", "loads", "constraints", "cases", "combos", "stages",
                     "seepage_bcs", "boundaries", "analysis", "srm", "eigen", "solve_target", "g"
                 })
            Assert.False(root.ContainsKey(key), $"mesh params must not contain '{key}'");

        Assert.True(root.ContainsKey("mesh"));
        Assert.True(root.ContainsKey("points"));
        Assert.True(root.ContainsKey("edges"));
        Assert.True(root.ContainsKey("regions"));
        Assert.Equal(2.0, root["mesh"]!["lc"]!.GetValue<double>());
        Assert.Equal(4, root["points"]!.AsArray().Count);
        Assert.Equal(4, root["edges"]!.AsArray().Count);
        Assert.Single(root["regions"]!.AsArray());
        Assert.NotNull(root["regions"]![0]!["outer"]);
    }

    [Fact]
    public void GenerateMeshOnly_Replaces_Marker_And_Has_No_Sqlite()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_meshonly_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p = RectProject();
            p.ProjectPath = dir;
            var path = new ScriptGenerator().GenerateMeshOnly(p);
            Assert.Equal(Path.Combine(dir, "scripts", ScriptGenerator.MeshScriptName), path);
            Assert.True(File.Exists(Path.Combine(dir, "scripts", ScriptGenerator.MeshParamsFileName)));

            var script = File.ReadAllText(path);
            Assert.DoesNotContain("__MESH_PARAMS__", script);
            Assert.Contains("mesh_params.json", script);
            Assert.Contains("MESH_PARAMS = json.loads", script);
            Assert.Contains("import gmsh", script);
            Assert.Contains("entity_map.json", script);
            Assert.DoesNotContain("import sqlite", script, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("sqlite3", script, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("\"materials\"", script);
            Assert.DoesNotContain("\"loads\"", script);
            Assert.DoesNotContain("\"stages\"", script);
            Assert.Contains("def build_mesh", script);

            var side = JsonNode.Parse(File.ReadAllText(Path.Combine(dir, "scripts", ScriptGenerator.MeshParamsFileName)))!.AsObject();
            Assert.False(side.ContainsKey("materials"));
            Assert.True(side.ContainsKey("mesh"));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void GenerateMeshOnly_Gmsh_Smoke_Rect_Writes_Msh()
    {
        if (!TryProbeGmsh(out var py, out var reason))
        {
            // 无 gmsh：跳过（xunit 无内置 Skip 时用早退 + 输出说明）
            System.Console.WriteLine("[SKIP] GenerateMeshOnly_Gmsh_Smoke: " + reason);
            return;
        }

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_meshgmsh_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p = RectProject();
            p.ProjectPath = dir;
            var script = new ScriptGenerator().GenerateMeshOnly(p);
            var psi = new ProcessStartInfo
            {
                FileName = py,
                Arguments = $"\"{script}\"",
                WorkingDirectory = Path.Combine(dir, "scripts"),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var proc = Process.Start(psi)!;
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            Assert.True(proc.WaitForExit(120000), "gmsh mesh-only timed out");
            Assert.True(proc.ExitCode == 0, $"mesh-only failed exit={proc.ExitCode}\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
            var msh = Path.Combine(dir, "mesh", "model.msh");
            var emap = Path.Combine(dir, "mesh", "entity_map.json");
            Assert.True(File.Exists(msh), "missing mesh/model.msh");
            Assert.True(File.Exists(emap), "missing mesh/entity_map.json");
            Assert.True(new FileInfo(msh).Length > 100);
            var map = JsonNode.Parse(File.ReadAllText(emap))!.AsObject();
            Assert.True(map.ContainsKey("regions"));
            Assert.True(map.ContainsKey("edges"));
            Assert.True(map.ContainsKey("surface_region"));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }


    /// <summary>产品入口：剖分走 GenerateMeshOnly，求解仍 Generate；不再对胖脚本传 --mesh-only。</summary>
    [Fact]
    public void RunScriptAsync_Source_MeshUses_GenerateMeshOnly()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs"));
        Assert.Contains("GenerateMeshOnly(Project)", src);
        Assert.Contains("mesh-only thin", src);
        Assert.DoesNotContain("meshOnly ? \"--mesh-only\"", src);
        Assert.DoesNotContain("_scriptGen.Generate(Project)", src);
        Assert.Contains("已禁止回落胖脚本", src);
        // 缺土等门控须在进度窗之前；MeshRegionFilter 须保留到 GenerateMeshOnly 之后再清空
        Assert.Contains("门控先于进度窗", src);
        Assert.Contains("FacesMissingSoil(Project, Project.MeshRegionFilter)", src);
        var genAt = src.IndexOf("GenerateMeshOnly(Project)", StringComparison.Ordinal);
        var clearAt = src.IndexOf("Project.MeshRegionFilter = null;", genAt, StringComparison.Ordinal);
        Assert.True(genAt >= 0 && clearAt > genAt, "MeshRegionFilter must be cleared only after GenerateMeshOnly");
    }

    /// <summary>GenerateMeshOnly → gmsh → ImportMeshAfterMeshing 落三表（无 gmsh 则 skip）。</summary>
    [Fact]
    public void MeshOnly_Then_Import_Writes_MeshTables()
    {
        if (!TryProbeGmsh(out var py, out var reason))
        {
            System.Console.WriteLine("[SKIP] MeshOnly_Then_Import: " + reason);
            return;
        }

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_meshimp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            var geo = new GeometryService();
            geo.AddLoopRegion(p, "soil", 1, geo.BuildLoop(p, new[] { (0.0, 0.0), (10.0, 0.0), (10.0, 5.0), (0.0, 5.0) }));
            if (p.Materials.All(m => m.Id != 1))
                p.Materials.Add(new MaterialModel { Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800 });
            var ms = p.MeshSettings.FirstOrDefault() ?? new MeshSettingsModel { Id = 1 };
            ms.Lc = 2.0; ms.ElementType = "quad";
            if (p.MeshSettings.Count == 0) p.MeshSettings.Add(ms);
            foreach (var r in p.Regions) r.MaterialId = 1;
            db.Save(p);
            p = db.Load(p.DbPath);

            var script = new ScriptGenerator().GenerateMeshOnly(p);
            var psi = new ProcessStartInfo
            {
                FileName = py,
                Arguments = $"\"{script}\"",
                WorkingDirectory = Path.Combine(dir, "scripts"),
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var proc = Process.Start(psi)!;
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            Assert.True(proc.WaitForExit(120000), "gmsh timed out");
            Assert.True(proc.ExitCode == 0, $"mesh failed exit={proc.ExitCode}\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
            Assert.Contains("[mesh]", stdout + stderr);

            var msh = Path.Combine(dir, "mesh", "model.msh");
            Assert.True(File.Exists(msh));
            var mesh = new GmshMeshReader().Read(msh);
            Assert.True(mesh.Nodes.Count > 0);
            Assert.True(mesh.Elements.Count > 0);

            var summary = db.ImportMeshAfterMeshing(p, msh, mesh);
            Assert.NotNull(summary);
            var (nNodes, nElems, nSegs, nMap) = summary!.Value;
            Assert.True(nNodes > 0);
            Assert.True(nElems > 0);
            Assert.True(nMap > 0);
            var tables = db.LoadMeshTables(p.DbPath);
            foreach (var edge in p.Edges)
            {
                var segs = tables.EdgeSegs.Where(s => s.GeoEdgeId == edge.Id).OrderBy(s => s.Seq).ToList();
                Assert.NotEmpty(segs);
                var start = p.Points.Single(pt => pt.Id == edge.StartId);
                var first = mesh.Nodes[segs[0].N1];
                Assert.Equal(start.X, first.X, 7);
                Assert.Equal(start.Y, first.Y, 7);
                for (var j = 1; j < segs.Count; j++)
                    Assert.Equal(segs[j - 1].N2, segs[j].N1);
            }
            System.Console.WriteLine($"[mesh-import] nodes={nNodes} elems={nElems} segs={nSegs} map={nMap}");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    private static bool TryProbeGmsh(out string python, out string reason)
    {
        python = ResolvePython();
        reason = "";
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = python,
                Arguments = "-c \"import gmsh; print(gmsh.__version__)\"",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using var proc = Process.Start(psi)!;
            var so = proc.StandardOutput.ReadToEnd();
            var se = proc.StandardError.ReadToEnd();
            if (!proc.WaitForExit(20000) || proc.ExitCode != 0)
            {
                reason = $"python={python} import gmsh failed: {se}{so}";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            reason = $"python={python} probe error: {ex.Message}";
            return false;
        }
    }

    private static string ResolvePython()
    {
        var env = Environment.GetEnvironmentVariable("GEO2D_PYTHON");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var cand = Path.Combine(dir.FullName, ".venv", "Scripts", "python.exe");
            if (File.Exists(cand)) return cand;
            dir = dir.Parent;
        }
        return "python";
    }
}
