using System.IO;
using System.Text.Json.Nodes;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>网格读入、Python 查找，以及求解类型写入脚本时的优先级。</summary>
public class MeshAndRuntimeTests
{
    [Fact]
    public void GmshReader_Reads_Msh2_Quad_And_Skips_Lines()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_msh_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "mesh"));
        try
        {
            var msh = Path.Combine(dir, "mesh", "model.msh");
            File.WriteAllText(msh, """
                $MeshFormat
                2.2 0 8
                $EndMeshFormat
                $Nodes
                4
                1 0 0 0
                2 2 0 0
                3 2 1 0
                4 0 1 0
                $EndNodes
                $Elements
                2
                1 1 2 7 1 1 2
                2 3 2 42 1 1 2 3 4
                $EndElements
                """);
            File.WriteAllText(Path.Combine(dir, "mesh", "entity_map.json"), """
                {"surface_region":{"42":7},"points":{},"edges":{},"regions":{}}
                """);
            var mesh = new GmshMeshReader().Read(msh);
            Assert.Equal(4, mesh.NodeCount);
            var el = Assert.Single(mesh.Elements);
            Assert.Equal((1, 2, 3, (int?)4), el);
            Assert.Equal(42, Assert.Single(mesh.ElementEntities));
            Assert.Equal(7, mesh.SurfaceRegion[42]);
            Assert.Equal(4, mesh.EdgeCount);
            Assert.NotNull(new GmshMeshReader().TryFindAndRead(dir));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void FindPython_Uses_Geo2dPython_Then_Walks_To_Venv()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_pyfind_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var fake = Path.Combine(dir, "python.exe");
        File.WriteAllBytes(fake, new byte[] { 0 });
        var prev = Environment.GetEnvironmentVariable("GEO2D_PYTHON");
        try
        {
            Environment.SetEnvironmentVariable("GEO2D_PYTHON", fake);
            Assert.Equal(fake, PythonRunner.FindPython(dir));
            Environment.SetEnvironmentVariable("GEO2D_PYTHON", Path.Combine(dir, "missing.exe"));
            var planted = Path.Combine(dir, ".venv", "Scripts");
            Directory.CreateDirectory(planted);
            File.WriteAllBytes(Path.Combine(planted, "python.exe"), new byte[] { 0 });
            var found = PythonRunner.FindPython(dir);
            Assert.NotEqual(Path.Combine(planted, "python.exe"), found);
            if (found != null)
                Assert.EndsWith(Path.Combine(".venv", "Scripts", "python.exe"), found, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GEO2D_PYTHON", prev);
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Theory]
    [InlineData("eigen", "eigen")]
    [InlineData("seepage", "seepage")]
    [InlineData("srm", "srm")]
    [InlineData("static", "static")]
    [InlineData("staged", "staged")]
    public void Script_Analysis_Follows_Mode_Even_When_Stages_Exist(string mode, string expect)
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_mode_" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = new ProjectDbService().CreateNew(dir);
            p.AnalysisMode = mode;
            p.Stages.Add(new StageModel { Id = 1, Name = "exc", Seq = 1 });
            var par = JsonNode.Parse(new ScriptGenerator().ParamsJson(p))!;
            Assert.Equal(expect, par["analysis"]!.GetValue<string>());
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
