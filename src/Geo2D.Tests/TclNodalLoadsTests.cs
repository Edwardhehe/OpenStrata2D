using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>边压/静水压/点力等效节点力（对齐胖脚本 esegs + 外法向 + Gauss）。</summary>
public class TclNodalLoadsTests
{
    private static (ProjectData Project, MeshTablesData Mesh,
        Dictionary<int, (double X, double Y)> Points,
        List<(int Tag, IReadOnlyList<int> Conn, long RegionId)> Cells) MiniRectTopEdge()
    {
        // 单元 0..2 x 0..1，顶边 E10 = 节点 4—3（左→右），外法向 +Y
        var p = new ProjectData();
        p.Points.Add(new GeoPoint { Id = 1, X = 0, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 2, X = 2, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 3, X = 2, Y = 1 });
        p.Points.Add(new GeoPoint { Id = 4, X = 0, Y = 1 });
        p.Edges.Add(new GeoEdge { Id = 10, Kind = "line", StartId = 4, EndId = 3 });
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });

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
                new MeshEdgeSegRow { Id = 1, N1 = 4, N2 = 3, GeoEdgeId = 10, Seq = 0 }
            }
        };
        var points = mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y));
        var cells = new List<(int, IReadOnlyList<int>, long)>
        {
            (1, new[] { 1, 2, 3, 4 }, 1L)
        };
        return (p, mesh, points, cells);
    }

    [Fact]
    public void GaussSeg_UniformQ_Equals_ConsistentNodal()
    {
        // 长度 L=2，q=恒值 → ∫N_a q ds = ∫N_b q ds = q L / 2
        var (ia, ib) = TclNodalLoads.GaussSeg(0, 0, 2, 0, (_, _) => 10.0, Array.Empty<double>());
        Assert.Equal(10.0, ia, 6);
        Assert.Equal(10.0, ib, 6);
    }

    [Fact]
    public void EdgePressure_Normal_DownIntoSoil_TotalFy_Negative()
    {
        var (p, mesh, points, cells) = MiniRectTopEdge();
        // q>0 压向土体：顶边外法向 +Y，dv = -n → Fy 向下为负
        p.Loads.Add(new LoadModel
        {
            Id = 2, Name = "q", Type = "edge_pressure", Target = "E10",
            Q1 = 1000, Q2 = 1000, Direction = "normal"
        });
        var fx = new Dictionary<int, double>();
        var fy = new Dictionary<int, double>();
        TclNodalLoads.ApplyEdgeHydroPoint(fx, fy, p, mesh, points, cells, thickness: 1.0);

        var totalFy = fy.Values.Sum();
        // 合力 = -q * L * t = -1000 * 2 * 1
        Assert.Equal(-2000.0, totalFy, 4);
        Assert.True(fy.ContainsKey(3) && fy.ContainsKey(4));
        Assert.Equal(-1000.0, fy[3], 4);
        Assert.Equal(-1000.0, fy[4], 4);
        Assert.Empty(fx); // 纯竖向
    }

    [Fact]
    public void Hydrostatic_WaterAbove_AppliesPressureIntoSoil()
    {
        var (p, mesh, points, cells) = MiniRectTopEdge();
        // 顶边 y=1，水位 y=2，γw=9810 → q = 9810*(2-1)=9810 恒值
        p.Loads.Add(new LoadModel
        {
            Id = 3, Name = "h", Type = "hydrostatic", Target = "E10",
            WaterY = 2.0, GammaW = 9810
        });
        var fx = new Dictionary<int, double>();
        var fy = new Dictionary<int, double>();
        TclNodalLoads.ApplyEdgeHydroPoint(fx, fy, p, mesh, points, cells, 1.0);
        Assert.Equal(-9810.0 * 2.0, fy.Values.Sum(), 2);
    }

    [Fact]
    public void PointForce_ViaMeshMap_Accumulates()
    {
        var (p, mesh, points, cells) = MiniRectTopEdge();
        p.MeshMap.Add(new GeoMeshMap
        {
            Dim = 0, GeoId = 4, NodeCount = 1, NodeIdsJson = "[4]"
        });
        p.Loads.Add(new LoadModel
        {
            Id = 4, Name = "F", Type = "point_force", Target = "P4", Fx = 12, Fy = -34
        });
        var fx = new Dictionary<int, double>();
        var fy = new Dictionary<int, double>();
        TclNodalLoads.ApplyEdgeHydroPoint(fx, fy, p, mesh, points, cells, 1.0);
        Assert.Equal(12.0, fx[4], 9);
        Assert.Equal(-34.0, fy[4], 9);
    }

    [Fact]
    public void ActiveLoads_Empty_SkipsEdgePressure()
    {
        var (p, mesh, points, cells) = MiniRectTopEdge();
        p.Loads.Add(new LoadModel
        {
            Id = 2, Name = "q", Type = "edge_pressure", Target = "E10", Q1 = 1000, Q2 = 1000
        });
        var fx = new Dictionary<int, double>();
        var fy = new Dictionary<int, double>();
        TclNodalLoads.ApplyEdgeHydroPoint(
            fx, fy, p, mesh, points, cells, 1.0,
            onlyLoadIds: new HashSet<long>()); // 阶段无激活荷载
        Assert.Empty(fx);
        Assert.Empty(fy);
    }

    [Fact]
    public void AreLoadsSupported_Known_And_Unknown()
    {
        Assert.True(TclNodalLoads.AreLoadsSupported(new[]
        {
            new LoadModel { Type = "gravity" },
            new LoadModel { Type = "edge_pressure" },
            new LoadModel { Type = "surcharge" },
            new LoadModel { Type = "hydrostatic" },
            new LoadModel { Type = "point_force" },
            new LoadModel { Type = "point_moment" },
            new LoadModel { Type = "prestress" },
            new LoadModel { Type = "body" },
        }));
        Assert.False(TclNodalLoads.AreLoadsSupported(new[]
        {
            new LoadModel { Type = "unknown_load_xyz" },
        }));
    }

    [Fact]
    public void ApplyEdgeHydroPoint_SurchargeAlias_SameAsEdgePressure()
    {
        var (p, mesh, _, _) = MiniRectTopEdge();
        p.Loads.Add(new LoadModel
        {
            Id = 2, Name = "sur", Type = "surcharge", Target = "E10",
            Q1 = 500, Q2 = 500, Direction = "normal"
        });
        var fx = new Dictionary<int, double>();
        var fy = new Dictionary<int, double>();
        var pts = mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y));
        var cells = mesh.Elements.Select(e => (
            e.Id,
            (IReadOnlyList<int>)(e.N4 is int n4
                ? new[] { e.N1, e.N2, e.N3, n4 }
                : new[] { e.N1, e.N2, e.N3 }),
            e.RegionId ?? 0L)).ToList();
        TclNodalLoads.ApplyEdgeHydroPoint(fx, fy, p, mesh, pts, cells, 1.0);
        Assert.True(fy.GetValueOrDefault(3) < -400);
        Assert.True(fy.GetValueOrDefault(4) < -400);
    }

    [Fact]
    public void ElasticWriter_Build_Includes_EdgePressure_In_LoadsFy()
    {
        var (p, mesh, _, _) = MiniRectTopEdge();
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gx = 0, Gy = -9.81 });
        p.Loads.Add(new LoadModel
        {
            Id = 2, Name = "q", Type = "edge_pressure", Target = "E10",
            Q1 = 500, Q2 = 500, Direction = "normal"
        });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        // 边压贡献 -500*2 = -1000，叠加自重（负）
        Assert.True(input.LoadsFy.GetValueOrDefault(3) < -400);
        Assert.True(input.LoadsFy.GetValueOrDefault(4) < -400);
    }

    [Fact]
    public void ElasticWriter_Tcl_NoFakeLinearConv()
    {
        var (p, mesh, _, _) = MiniRectTopEdge();
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81 });
        p.Loads.Add(new LoadModel
        {
            Id = 2, Name = "q", Type = "edge_pressure", Target = "E10",
            Q1 = 100, Q2 = 100
        });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_edge_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var tcl = new TclElasticStaticWriter().Write(input, Path.Combine(dir, "m.tcl"));
            var text = File.ReadAllText(tcl);
            Assert.DoesNotContain("system Linear", text);
            Assert.DoesNotContain("1e8", text);
            Assert.Contains("pattern Plain", text);
            Assert.Contains("load ", text);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void ApplyPointMoments_BeamTop_MapsMz_ToTwin()
    {
        var p = new ProjectData { AnalysisMode = "static" };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
        p.Points.Add(new GeoPoint { Id = 1, X = 0, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 2, X = 0, Y = 1 });
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "wall", Type = "wall", E = 30e9, T = 0.8, Interface = "bonded"
        });
        p.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "W1", TemplateId = 1,
            ChainJson = System.Text.Json.JsonSerializer.Serialize(new[] { new[] { 0.0, 0.0 }, new[] { 0.0, 1.0 } })
        });
        p.Loads.Add(new LoadModel
        {
            Id = 2, Name = "M", Type = "point_moment", Magnitude = 12e3, Target = "P2"
        });
        p.MeshMap.Add(new GeoMeshMap { GeoId = 2, Dim = 0, NodeIdsJson = "[4]" });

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

        Assert.True(ElasticStaticCsharpSolve.ShouldUse(p));
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Structs);
        Assert.True(input.Structs!.PtBeam.ContainsKey(2));
        var twin = input.Structs.PtBeam[2];
        Assert.Equal(TclStructElems.StructNodeBase + 4, twin);
        Assert.Equal(12e3, input.LoadsMz.GetValueOrDefault(twin), 3);

        var tclPath = Path.Combine(Path.GetTempPath(), "pm_test.tcl");
        new TclElasticStaticWriter().Write(input, tclPath);
        var text = File.ReadAllText(tclPath);
        Assert.Contains($"load {twin}", text);
        Assert.Contains("12000", text); // Magnitude 12e3 → G8
        Assert.True(System.Text.RegularExpressions.Regex.IsMatch(
            text, $@"load\s+{twin}\s+\S+\s+\S+\s+\S+"));
        Assert.DoesNotContain("1.0e8", text);
        Assert.DoesNotContain("Linear 1e8", text);
    }

    [Fact]
    public void AppendNodalLoadLines_Mz_UsesThreeComponents()
    {
        var sb = new System.Text.StringBuilder();
        var fx = new Dictionary<int, double> { [1] = 10, [2] = 0 };
        var fy = new Dictionary<int, double> { [1] = 20, [2] = 0 };
        var mz = new Dictionary<int, double> { [2] = 5 };
        TclNodalLoads.AppendNodalLoadLines(sb, fx, fy, mz, System.Globalization.CultureInfo.InvariantCulture);
        var s = sb.ToString();
        Assert.Contains("load 1 10 20", s);
        Assert.Contains("load 2 0 0 5", s);
    }

    [Fact]
    public void RequireLoadsSupported_Unknown_Throws()
    {
        Assert.Throws<InvalidOperationException>(() =>
            TclNodalLoads.RequireLoadsSupported(new[]
            {
                new LoadModel { Id = 1, Name = "t", Type = "temperature", Target = "*" }
            }));
    }
}
