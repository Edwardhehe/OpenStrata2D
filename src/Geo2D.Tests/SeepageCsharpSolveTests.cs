using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>稳态渗流 SolveAsync 分流到 C# Tcl；阶段耦合/HS/模态/--all 仍胖脚本。</summary>
public class SeepageCsharpSolveTests
{
    private static ProjectData MiniSeepage()
    {
        var p = new ProjectData { ProjectPath = Path.GetTempPath(), AnalysisMode = "seepage" };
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
    public void ShouldUse_SeepageWithBcs_True()
    {
        Assert.True(SeepageCsharpSolve.ShouldUse(MiniSeepage()));
    }

    [Fact]
    public void ShouldUse_NoBcs_Or_All_Or_OtherModes_False()
    {
        var noBc = MiniSeepage();
        noBc.SeepageBcs.Clear();
        Assert.False(SeepageCsharpSolve.ShouldUse(noBc));

        Assert.False(SeepageCsharpSolve.ShouldUse(MiniSeepage(), solveAllCases: true));

        foreach (var mode in new[] { "static", "staged", "srm", "eigen" })
        {
            var p = MiniSeepage();
            p.AnalysisMode = mode;
            if (mode == "staged") p.Stages.Add(new StageModel { Id = 1, Name = "S0", Seq = 0 });
            Assert.False(SeepageCsharpSolve.ShouldUse(p), mode);
        }
    }

    [Fact]
    public void ShouldUse_DoesNotClaim_StaticElasticOrStaged()
    {
        var seep = MiniSeepage();
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(seep));
        Assert.False(DpStaticCsharpSolve.ShouldUse(seep));
        Assert.False(StagedCsharpSolve.ShouldUse(seep));
    }

    [Fact]
    public void RunScriptAsync_Source_Routes_After_Staged_Before_Fat()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var src = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.cs"));
        Assert.Contains("SeepageCsharpSolve.ShouldUse", src);
        Assert.Contains("SeepageCsharpSolve.RunAsync", src);
        Assert.Contains("seepage-steady csharp-tcl", src);
        var iEl = src.IndexOf("ElasticStaticCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iDp = src.IndexOf("DpStaticCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iSt = src.IndexOf("StagedCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iSe = src.IndexOf("SeepageCsharpSolve.ShouldUse", StringComparison.Ordinal);
        var iEg = src.IndexOf("EigenCsharpSolve.ShouldUse", StringComparison.Ordinal);
        Assert.True(iEl >= 0 && iDp > iEl && iSt > iDp && iSe > iSt && iEg > iSe);
        Assert.Contains("已禁止回落胖脚本", src);
        Assert.DoesNotContain("_scriptGen.Generate(Project)", src);
    }

    [Fact]
    public void WriteResultFiles_From_FakeHead_Writes_Json()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_seep_res_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p = MiniSeepage();
            p.ProjectPath = dir;
            var mesh = MiniMesh();
            var input = TclSeepageSteadyWriter.BuildFromProject(p, mesh);
            var head = Path.Combine(dir, TclSeepageSteadyWriter.HeadOutName);
            // 线性水头：左 10 → 右 0
            File.WriteAllText(head, "1 10\n2 0\n3 0\n4 10\n");
            SeepageCsharpSolve.WriteResultFiles(p, input, head, dir);

            Assert.True(File.Exists(Path.Combine(dir, "result.json")));
            Assert.True(File.Exists(Path.Combine(dir, "post.json")));
            var rj = File.ReadAllText(Path.Combine(dir, "result.json"));
            Assert.Contains(SeepageCsharpSolve.SolverId, rj);
            Assert.Contains("\"analysis\": \"seepage\"", rj);
            Assert.Contains("h_min_m", rj);
            var pj = File.ReadAllText(Path.Combine(dir, "post.json"));
            Assert.Contains("\"main\":\"seepage\"", pj.Replace(" ", ""));
            Assert.Contains("\"head\"", pj);
            Assert.Contains("\"pore\"", pj);
            Assert.Contains("\"pressure_head\"", pj);
            Assert.Contains("\"grad\"", pj);
            Assert.Contains("\"velocity\"", pj);
            Assert.Contains(SeepageCsharpSolve.SolverId, pj);

            // i ≈ -5 /m on 2m width with dh=10 → i_x = -5
            var (ix, _) = SeepageCsharpSolve.CellGrad(input.Points, input.Cells[0].Conn,
                new Dictionary<int, double> { [1] = 10, [2] = 0, [3] = 0, [4] = 10 });
            Assert.InRange(ix, -5.5, -4.5);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ParseHead_Reads_TagValueLines()
    {
        var f = Path.Combine(Path.GetTempPath(), "geo2d_head_" + Guid.NewGuid().ToString("N") + ".out");
        File.WriteAllText(f, "1 10.5\n2 0\n# comment\n\n3 1.25\n");
        try
        {
            var m = SeepageCsharpSolve.ParseHead(f);
            Assert.Equal(10.5, m[1]);
            Assert.Equal(0, m[2]);
            Assert.Equal(1.25, m[3]);
        }
        finally { try { File.Delete(f); } catch { } }
    }
}
