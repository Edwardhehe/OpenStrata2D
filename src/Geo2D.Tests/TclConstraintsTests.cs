using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>约束 spring/disp → Ground zeroLength / sp（对齐胖脚本 build_constraints）。</summary>
public class TclConstraintsTests
{
    private static (ProjectData Project, MeshTablesData Mesh,
        Dictionary<int, (double X, double Y)> Points) MiniRect()
    {
        // 0..2 x 0..1 矩形；底边 E10=1—2，顶边 E11=4—3；左下 P1→节点1
        var p = new ProjectData();
        p.Points.Add(new GeoPoint { Id = 1, X = 0, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 2, X = 2, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 3, X = 2, Y = 1 });
        p.Points.Add(new GeoPoint { Id = 4, X = 0, Y = 1 });
        p.Edges.Add(new GeoEdge { Id = 10, StartId = 1, EndId = 2 });
        p.Edges.Add(new GeoEdge { Id = 11, StartId = 4, EndId = 3 });
        p.Materials.Add(new MaterialModel { Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 1e7, Nu = 0.3, Rho = 2000 });
        p.Regions.Add(new RegionModel { Id = 1, Name = "R1", MaterialId = 1 });
        p.MeshMap.Add(new GeoMeshMap { Dim = 0, GeoId = 1, NodeCount = 1, NodeIdsJson = "[1]" });
        p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = 10, NodeCount = 2, NodeIdsJson = "[1,2]" });
        p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = 11, NodeCount = 2, NodeIdsJson = "[4,3]" });

        var mesh = new MeshTablesData();
        mesh.Nodes.Add(new MeshNodeRow { Id = 1, X = 0, Y = 0 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 2, X = 2, Y = 0 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 3, X = 2, Y = 1 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 4, X = 0, Y = 1 });
        mesh.Elements.Add(new MeshElementRow { Id = 1, N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 });
        mesh.EdgeSegs.Add(new MeshEdgeSegRow { Id = 1, N1 = 1, N2 = 2, GeoEdgeId = 10, Seq = 0 });
        mesh.EdgeSegs.Add(new MeshEdgeSegRow { Id = 2, N1 = 4, N2 = 3, GeoEdgeId = 11, Seq = 0 });

        var points = mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y));
        return (p, mesh, points);
    }

    [Fact]
    public void Apply_Fixed_OrIntoFix_PreservesBoundary()
    {
        var (p, mesh, points) = MiniRect();
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "base", Target = "E10", Type = "fixed" });
        var fix = new Dictionary<int, (int FixUx, int FixUy)> { [1] = (0, 1) }; // 已有 uy
        var springs = new List<(int, double, double)>();
        var disps = new Dictionary<(int, int), double>();
        TclConstraints.Apply(fix, springs, disps, p, mesh, points, 1.0);
        Assert.Equal((1, 1), fix[1]); // OR
        Assert.Equal((1, 1), fix[2]);
        Assert.Empty(springs);
        Assert.Empty(disps);
    }

    [Fact]
    public void Apply_EdgeSpring_TributaryTimesThickness()
    {
        var (p, mesh, points) = MiniRect();
        // 旧边 spring 不乘传入厚度：底边长 2，两端各 L/2=1；kx=1000 → 每节点 1000，与 thickness=1.5 无关
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "ks", Target = "E10", Type = "spring", Kx = 1000, Ky = 2000
        });
        var fix = new Dictionary<int, (int, int)>();
        var springs = new List<(int Node, double Kx, double Ky)>();
        var disps = new Dictionary<(int, int), double>();
        TclConstraints.Apply(fix, springs, disps, p, mesh, points, thickness: 1.5);
        Assert.Equal(2, springs.Count);
        Assert.Equal(1.0, TclConstraints.LegacyEdgeSpringThickness);
        Assert.Contains(springs, s => s.Node == 1 && Math.Abs(s.Kx - 1000) < 1e-9 && Math.Abs(s.Ky - 2000) < 1e-9);
        Assert.Contains(springs, s => s.Node == 2 && Math.Abs(s.Kx - 1000) < 1e-9 && Math.Abs(s.Ky - 2000) < 1e-9);
    }

    [Fact]
    public void Apply_PointSpring_PerNode()
    {
        var (p, mesh, points) = MiniRect();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "ps", Target = "P1", Type = "spring", Kx = 5e5, Ky = 0
        });
        var fix = new Dictionary<int, (int, int)>();
        var springs = new List<(int Node, double Kx, double Ky)>();
        var disps = new Dictionary<(int, int), double>();
        TclConstraints.Apply(fix, springs, disps, p, mesh, points, 1.0);
        Assert.Single(springs);
        Assert.Equal(1, springs[0].Node);
        Assert.Equal(5e5, springs[0].Kx);
        Assert.Equal(0, springs[0].Ky);
    }

    [Fact]
    public void Apply_Disp_UxUy()
    {
        var (p, mesh, points) = MiniRect();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "d", Target = "E11", Type = "disp", Ux = 0.01, Uy = -0.002
        });
        var fix = new Dictionary<int, (int, int)>();
        var springs = new List<(int, double, double)>();
        var disps = new Dictionary<(int, int), double>();
        TclConstraints.Apply(fix, springs, disps, p, mesh, points, 1.0);
        Assert.Equal(0.01, disps[(4, 1)]);
        Assert.Equal(0.01, disps[(3, 1)]);
        Assert.Equal(-0.002, disps[(4, 2)]);
        Assert.Equal(-0.002, disps[(3, 2)]);
    }

    [Fact]
    public void Apply_Disp_EmptyDirection_NotWritten()
    {
        var (p, mesh, points) = MiniRect();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "dx", Target = "E11", Type = "disp", Ux = 0.01, Uy = null
        });
        p.Constraints.Add(new ConstraintModel
        {
            Id = 2, Name = "dy", Target = "E10", Type = "disp", Ux = null, Uy = -0.005
        });
        p.Constraints.Add(new ConstraintModel
        {
            Id = 3, Name = "empty", Target = "E11", Type = "disp"
        });
        var fix = new Dictionary<int, (int, int)>();
        var springs = new List<(int, double, double)>();
        var disps = new Dictionary<(int, int), double>();
        TclConstraints.Apply(fix, springs, disps, p, mesh, points, 1.0);
        Assert.Equal(0.01, disps[(4, 1)]);
        Assert.Equal(0.01, disps[(3, 1)]);
        Assert.False(disps.ContainsKey((4, 2)));
        Assert.False(disps.ContainsKey((3, 2)));
        Assert.Contains(disps, kv => kv.Value == -0.005 && kv.Key.Item2 == 2);
        Assert.DoesNotContain(disps, kv => kv.Key.Item2 == 2 && (kv.Key.Item1 == 3 || kv.Key.Item1 == 4));
        Assert.Equal(2, disps.Count(kv => kv.Key.Item2 == 1));
    }

    [Fact]
    public void Apply_Disp_ZeroIsImposed_NotUnconstrained()
    {
        var (p, mesh, points) = MiniRect();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "z", Target = "E11", Type = "disp", Ux = 0.0, Uy = null
        });
        var fix = new Dictionary<int, (int, int)>();
        var springs = new List<(int, double, double)>();
        var disps = new Dictionary<(int, int), double>();
        TclConstraints.Apply(fix, springs, disps, p, mesh, points, 1.0);
        Assert.Equal(0.0, disps[(4, 1)]);
        Assert.Equal(0.0, disps[(3, 1)]);
        Assert.False(disps.ContainsKey((4, 2)));
    }

    [Fact]
    public void EmitGroundSprings_WritesNodeFixMaterialZeroLength()
    {
        var points = new Dictionary<int, (double X, double Y)> { [7] = (1.5, 0.0) };
        var sb = new StringBuilder();
        TclConstraints.EmitGroundSprings(sb, new[] { (7, 1e6, 2e6) }, points);
        var tcl = sb.ToString();
        Assert.Contains($"node {TclConstraints.GroundNodeBase + 7} 1.5 0", tcl);
        Assert.Contains($"fix {TclConstraints.GroundNodeBase + 7} 1 1", tcl);
        Assert.Contains("uniaxialMaterial Elastic", tcl);
        Assert.Contains($"element zeroLength", tcl);
        Assert.Contains($" {TclConstraints.GroundNodeBase + 7} 7 -mat ", tcl);
        Assert.DoesNotContain("1e8", tcl);
        Assert.DoesNotContain("1.0e8", tcl);
    }

    [Fact]
    public void EmitImposedDisp_WritesSp()
    {
        var sb = new StringBuilder();
        var disps = new Dictionary<(int, int), double> { [(3, 2)] = -0.001, [(3, 1)] = 0.0 };
        TclConstraints.EmitImposedDisp(sb, disps);
        var tcl = sb.ToString();
        Assert.Contains("sp 3 1 0", tcl);
        Assert.Contains("sp 3 2 -0.001", tcl);
    }

    [Fact]
    public void ElasticWriter_EmitsGroundAndSp_InsidePattern()
    {
        var (p, mesh, _) = MiniRect();
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "base", Target = "E10", Type = "fixed" });
        // P1 落在已 fixed 的底边上。同向弹簧会被跳过，改挂到未约束的 P4，才能写出地面弹簧。
        p.MeshMap.Add(new GeoMeshMap { Dim = 0, GeoId = 4, NodeCount = 1, NodeIdsJson = "[4]" });
        p.Constraints.Add(new ConstraintModel
        {
            Id = 2, Name = "ks", Target = "P4", Type = "spring", Kx = 1e6, Ky = 1e6
        });
        p.Constraints.Add(new ConstraintModel
        {
            Id = 3, Name = "d", Target = "E11", Type = "disp", Uy = -0.001
        });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gx = 0, Gy = -9.81 });

        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        Assert.NotEmpty(input.Springs);
        Assert.NotEmpty(input.Disps);
        Assert.True(input.Fix.ContainsKey(1) && input.Fix[1].FixUx == 1);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_cstr_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var tclPath = Path.Combine(dir, "elastic.tcl");
            new TclElasticStaticWriter().Write(input, tclPath);
            var tcl = File.ReadAllText(tclPath);
            Assert.Contains("uniaxialMaterial Elastic", tcl);
            Assert.Contains("element zeroLength", tcl);
            Assert.Contains("sp ", tcl);
            Assert.Contains("constraints Transformation", tcl);
            // sp 须在 pattern 内
            var iPat = tcl.IndexOf("pattern Plain 1 1 {", StringComparison.Ordinal);
            var iClose = tcl.IndexOf('}', iPat);
            var iSp = tcl.IndexOf("sp ", iPat, StringComparison.Ordinal);
            Assert.True(iSp > iPat && iSp < iClose, "sp should be inside load pattern");
            Assert.DoesNotContain("algorithm Linear", tcl);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void ShouldUse_SpringDisp_True_OnFivePaths()
    {
        ProjectData MiniElastic()
        {
            var (p, _, _) = MiniRect();
            p.AnalysisMode = "static";
            p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81 });
            return p;
        }

        var spring = MiniElastic();
        spring.Constraints.Add(new ConstraintModel { Id = 1, Name = "k", Type = "spring", Target = "P1", Kx = 1e5 });
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(spring));

        var disp = MiniElastic();
        disp.Constraints.Add(new ConstraintModel { Id = 1, Name = "d", Type = "disp", Target = "E10", Ux = 0 });
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(disp));

        // DP
        var dp = MiniElastic();
        dp.Materials[0].Type = "MohrCoulomb";
        dp.Materials[0].C = 10e3;
        dp.Materials[0].Phi = 30;
        dp.Constraints.Add(new ConstraintModel { Id = 1, Name = "k", Type = "spring", Target = "P1", Ky = 1e5 });
        Assert.True(DpStaticCsharpSolve.ShouldUse(dp));

        // HS
        var hs = MiniElastic();
        hs.Materials[0].Type = "HardeningSoil";
        hs.Constraints.Add(new ConstraintModel { Id = 1, Name = "d", Type = "disp", Target = "E10", Uy = 0 });
        Assert.True(HsOpenseesCsharpSolve.ShouldUse(hs));

        // Staged
        var st = MiniElastic();
        st.AnalysisMode = "staged";
        st.Stages.Add(new StageModel { Id = 1, Name = "s0", Seq = 0 });
        st.Stages.Add(new StageModel { Id = 2, Name = "s1", Seq = 1 });
        st.Constraints.Add(new ConstraintModel { Id = 1, Name = "k", Type = "spring", Target = "P1", Kx = 1e4 });
        Assert.True(StagedCsharpSolve.ShouldUse(st));

        // HsStaged
        var hss = MiniElastic();
        hss.AnalysisMode = "staged";
        hss.Materials[0].Type = "HardeningSoil";
        hss.Stages.Add(new StageModel { Id = 1, Name = "s0", Seq = 0 });
        hss.Stages.Add(new StageModel { Id = 2, Name = "s1", Seq = 1 });
        hss.Constraints.Add(new ConstraintModel { Id = 1, Name = "d", Type = "disp", Target = "E11", Ux = 0.0 });
        Assert.True(HsStagedCsharpSolve.ShouldUse(hss));

        // 真真空：未知约束类型不回落胖脚本；ShouldUse 仍 true，Require 显式抛错
        var bad = MiniElastic();
        bad.Constraints.Add(new ConstraintModel { Id = 1, Name = "x", Type = "roller", Target = "E10" });
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(bad));
        var ex = Assert.Throws<InvalidOperationException>(() =>
            TclConstraints.RequireConstraintsSupported(bad.Constraints));
        Assert.Contains("roller", ex.Message);
    }

    [Fact]
    public void AreConstraintsSupported_FixedSpringDisp_Only()
    {
        Assert.True(TclConstraints.AreConstraintsSupported(new[]
        {
            new ConstraintModel { Type = "fixed" },
            new ConstraintModel { Type = "spring" },
            new ConstraintModel { Type = "line_spring" },
            new ConstraintModel { Type = "disp" },
            new ConstraintModel { Type = "fix_ux" },
            new ConstraintModel { Type = "fix_uy" },
        }));
        Assert.False(TclConstraints.AreConstraintsSupported(new[]
        {
            new ConstraintModel { Type = "dashpot" },
        }));
    }

    [Fact]
    public void IsSupportedType_Displacement_Alias_And_Unknown_Throws()
    {
        Assert.True(TclConstraints.IsSupportedType("displacement"));
        Assert.True(TclConstraints.AreConstraintsSupported(new[]
        {
            new ConstraintModel { Id = 1, Type = "displacement", Target = "P1", Ux = 0.01 }
        }));
        Assert.Throws<InvalidOperationException>(() =>
            TclConstraints.RequireConstraintsSupported(new[]
            {
                new ConstraintModel { Id = 1, Type = "roller_mystery", Target = "E1" }
            }));
    }
}
