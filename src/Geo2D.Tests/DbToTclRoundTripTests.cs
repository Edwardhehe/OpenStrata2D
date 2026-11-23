using System.Globalization;
using System.IO;
using System.Text.Json;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 工程库落盘后再读回，核对 C# Tcl 与内存模型一致，并检查材料、约束、边压和阶段命令。
/// 找到 OpenSees.exe 时再跑弹性静力脚本。
/// </summary>
public class DbToTclRoundTripTests
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    [Fact]
    public void Elastic_Db_RoundTrip_Keeps_Material_Fix_Spring_Pressure_And_PointForce()
    {
        var (mem, via, mesh) = RoundTrip(FillElastic, OneQuad());
        try
        {
            var memTcl = Write(new TclElasticStaticWriter(), TclElasticStaticWriter.BuildFromProject(mem, mesh), "elastic_mem.tcl");
            var dbTcl = Write(new TclElasticStaticWriter(), TclElasticStaticWriter.BuildFromProject(via, mesh), "elastic_db.tcl");
            Assert.Equal(memTcl, dbTcl);

            Assert.Contains("nDMaterial ElasticIsotropic 1 30000000 0.3 1800", dbTcl);
            Assert.Contains("node 1 0 0", dbTcl);
            Assert.Contains("node 3 2 1", dbTcl);
            Assert.Contains("element SSPquad 1 1 2 3 4 1 PlaneStrain 1", dbTcl);
            Assert.Contains("fix 1 1 1", dbTcl);
            Assert.Contains("fix 2 1 1", dbTcl);
            Assert.Contains("fix 4 1 0", dbTcl);
            Assert.Contains("uniaxialMaterial Elastic 900000 1000", dbTcl);
            Assert.Contains("sp 3 2 -0.001", dbTcl);

            var loads = ParseLoads(dbTcl);
            // 单单元面积 2、ρ=1800、gy=-9.81，每节点自重 -8829；顶边 q=10000、长 2，端点再 -10000。
            Assert.Equal(-8829, loads[1].Fy, 1e-6);
            Assert.Equal(0, loads[1].Fx, 1e-6);
            Assert.Equal(-18829, loads[3].Fy, 1e-4);
            Assert.Equal(5000, loads[3].Fx, 1e-6);
            Assert.Equal(-18829, loads[4].Fy, 1e-4);
        }
        finally { Cleanup(mem); }
    }

    [Fact]
    public void Dp_Db_RoundTrip_Writes_PlaneStrain_MohrCoulomb()
    {
        var (mem, via, mesh) = RoundTrip(FillDp, OneQuad());
        try
        {
            var memTcl = Write(new TclDpStaticWriter(), TclDpStaticWriter.BuildFromProject(mem, mesh), "dp_mem.tcl");
            var dbTcl = Write(new TclDpStaticWriter(), TclDpStaticWriter.BuildFromProject(via, mesh), "dp_db.tcl");
            Assert.Equal(memTcl, dbTcl);

            Assert.Contains(
                TclDpStaticWriter.FormatMcNdmLine(1, 1e4, 30, 0, 30e6, 0.3, 1800),
                dbTcl);
            Assert.Contains("element quad 1 1 2 3 4 1 PlaneStrain 1", dbTcl);
            Assert.DoesNotContain("nDMaterial DruckerPrager", dbTcl);
        }
        finally { Cleanup(mem); }
    }

    [Fact]
    public void Staged_Db_RoundTrip_Removes_Excavated_Element_And_Activates_Wall()
    {
        var (mem, via, mesh) = RoundTrip(FillStaged, TwoStack());
        try
        {
            StageSetService.EnsureDefaultSet(mem);
            var memTcl = Write(new TclStagedWriter(), TclStagedWriter.BuildFromProject(mem, mesh), "st_mem.tcl");
            var dbTcl = Write(new TclStagedWriter(), TclStagedWriter.BuildFromProject(via, mesh), "st_db.tcl");
            Assert.Equal(memTcl, dbTcl);

            var stage1 = dbTcl.IndexOf("STAGE_BEGIN=1", StringComparison.Ordinal);
            Assert.True(stage1 > 0);
            var before = dbTcl[..stage1];
            var after = dbTcl[stage1..];
            Assert.DoesNotContain("remove element 2", before);
            Assert.DoesNotContain("elasticBeamColumn", before);
            Assert.Contains("remove element 2", after);
            Assert.Contains("element elasticBeamColumn", after);
            Assert.Contains(" 0.8 3E+10 0.042666667 ", after);
            // 边压在第二阶段才激活：第一阶段没有顶边压力造成的 -10000 增量特征，第二阶段荷载里应出现。
            Assert.Contains("STAGE_BEGIN=0", dbTcl);
            Assert.Contains("load ", after);
        }
        finally { Cleanup(mem); }
    }

    [Fact]
    public void Seepage_Db_RoundTrip_Keeps_Permeability_And_Edge_Heads()
    {
        var (mem, via, mesh) = RoundTrip(FillSeepage, OneQuad());
        try
        {
            var memIn = TclSeepageSteadyWriter.BuildFromProject(mem, mesh);
            var dbIn = TclSeepageSteadyWriter.BuildFromProject(via, mesh);
            Assert.Equal(1e-4, dbIn.RegionK[1], 1e-15);
            Assert.False(dbIn.UsedDefaultK);
            Assert.Equal(10, dbIn.Heads[1], 1e-12);
            Assert.Equal(10, dbIn.Heads[2], 1e-12);
            Assert.Equal(1, dbIn.Heads[3], 1e-12);
            Assert.Equal(1, dbIn.Heads[4], 1e-12);

            var memTcl = Write(new TclSeepageSteadyWriter(), memIn, "seep_mem.tcl");
            var dbTcl = Write(new TclSeepageSteadyWriter(), dbIn, "seep_db.tcl");
            Assert.Equal(memTcl, dbTcl);
            Assert.Contains("element twoNodeLink", dbTcl);
            Assert.Contains("sp 1 1 10", dbTcl);
            Assert.Contains("sp 4 1 1", dbTcl);
        }
        finally { Cleanup(mem); }
    }

    [Fact]
    public void Eigen_Db_RoundTrip_Keeps_Mode_Count()
    {
        var (mem, via, mesh) = RoundTrip(FillEigen, OneQuad());
        try
        {
            Assert.Equal(4, via.EigenNumModes);
            var memTcl = Write(new TclEigenModalWriter(), TclEigenModalWriter.BuildFromProject(mem, mesh), "eig_mem.tcl");
            var dbTcl = Write(new TclEigenModalWriter(), TclEigenModalWriter.BuildFromProject(via, mesh), "eig_db.tcl");
            Assert.Equal(memTcl, dbTcl);
            Assert.Contains("set numModes 4", dbTcl);
            Assert.Contains("nDMaterial ElasticIsotropic 1 30000000 0.3 1800", dbTcl);
        }
        finally { Cleanup(mem); }
    }

    [Fact]
    public void Hs_And_Mixed_Db_RoundTrip_Keeps_Props16()
    {
        var (hsMem, hsVia, mesh) = RoundTrip(FillHs, OneQuad());
        try
        {
            var memTcl = Write(new TclHsStaticWriter(), TclHsStaticWriter.BuildFromProject(hsMem, mesh), "hs_mem.tcl");
            var dbTcl = Write(new TclHsStaticWriter(), TclHsStaticWriter.BuildFromProject(hsVia, mesh), "hs_db.tcl");
            Assert.Equal(memTcl, dbTcl);
            // 材料标签 = 材料 Id（FillHs 里是 1）。Props16 顺序：E50 Eoed Eur m c phi psi nu pref K0nc Rf Ei alpha Hpp gamma07 G0。
            Assert.Contains("nDMaterial HardeningSoil 1 40000000 40000000 120000000 0.5 10000 30 0 0.2", dbTcl);
            Assert.Contains(" 1800", dbTcl);
        }
        finally { Cleanup(hsMem); }

        var (mxMem, mxVia, mxMesh) = RoundTrip(FillMixed, TwoStack());
        try
        {
            var memTcl = Write(new TclMixedStaticWriter(), TclMixedStaticWriter.BuildFromProject(mxMem, mxMesh), "mx_mem.tcl");
            var dbTcl = Write(new TclMixedStaticWriter(), TclMixedStaticWriter.BuildFromProject(mxVia, mxMesh), "mx_db.tcl");
            Assert.Equal(memTcl, dbTcl);
            // HsProps16 用 G17 输出（保留全精度），120000000 不会写成 1.2E+08。
            Assert.Contains("nDMaterial HardeningSoil 1 40000000 40000000 120000000", dbTcl);
            Assert.Contains("nDMaterial ElasticIsotropic 2 20000000 0.3 1900", dbTcl);
        }
        finally { Cleanup(mxMem); }
    }

    [Fact]
    public void HsStaged_Db_RoundTrip_Deactivates_Group_From_Stage_Items()
    {
        var (mem, via, mesh) = RoundTrip(FillHsStaged, TwoStack());
        try
        {
            var memTcl = Write(new TclHsStagedWriter(), TclHsStagedWriter.BuildFromProject(mem, mesh), "hss_mem.tcl");
            var dbTcl = Write(new TclHsStagedWriter(), TclHsStagedWriter.BuildFromProject(via, mesh), "hss_db.tcl");
            Assert.Equal(memTcl, dbTcl);
            var end0 = dbTcl.IndexOf("STAGE_END=0", StringComparison.Ordinal);
            var begin1 = dbTcl.IndexOf("STAGE_BEGIN=1", StringComparison.Ordinal);
            var removed = dbTcl.IndexOf("remove element 2", StringComparison.Ordinal);
            Assert.True(end0 > 0 && removed > end0 && begin1 > removed);
            Assert.Contains("nDMaterial HardeningSoil 1 40000000 ", dbTcl);
        }
        finally { Cleanup(mem); }
    }

    [Fact]
    public void Elastic_Db_Tcl_OpenSees_Settles_And_Fixes_Base()
    {
        var exe = FindOpenSees();
        if (exe == null)
        {
            Console.WriteLine("[SKIP] Elastic_Db_Tcl_OpenSees: 未找到 OpenSees.exe");
            return;
        }

        var (_, via, mesh) = RoundTrip(p =>
        {
            FillElastic(p);
            p.Constraints.Clear();
            p.Loads.RemoveAll(l => l.Type != "gravity");
        }, OneQuad());
        try
        {
            var input = TclElasticStaticWriter.BuildFromProject(via, mesh);
            var tcl = Path.Combine(via.ProjectPath, "results", "elastic_static.tcl");
            new TclElasticStaticWriter().Write(input, tcl);
            Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", exe);
            var run = new OpenSeesRunner().RunTcl(tcl, line => Console.WriteLine(line), hintDir: Path.GetDirectoryName(exe));
            Assert.True(run.Ok, "弹性静力 ANALYZE_RC 不是 0");

            var disp = File.ReadAllLines(Path.Combine(via.ProjectPath, "results", TclElasticStaticWriter.DispOutName));
            var uy = disp
                .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Where(p => p.Length >= 3)
                .ToDictionary(p => int.Parse(p[0], Inv), p => double.Parse(p[2], Inv));
            Assert.Equal(0, uy[1], 1e-9);
            Assert.Equal(0, uy[2], 1e-9);
            Assert.True(uy[3] < -1e-6);
            Assert.True(uy[4] < -1e-6);
            Assert.Equal(uy[3], uy[4], 1e-9);
        }
        finally { Cleanup(via); }
    }

    /// <summary>新建工程、写入内存模型与网格、保存后再整库读回。</summary>
    private static (ProjectData Memory, ProjectData Loaded, MeshTablesData Mesh) RoundTrip(
        Action<ProjectData> fill, MeshTablesData mesh)
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_dbtcl_" + Guid.NewGuid().ToString("N"));
        var db = new ProjectDbService();
        var p = db.CreateNew(dir);
        fill(p);
        if (p.Stages.Count > 0)
            StageSetService.EnsureDefaultSet(p);
        db.Save(p);
        db.SaveMeshTables(p.DbPath, mesh);
        var loaded = db.Load(p.DbPath);
        var loadedMesh = db.LoadMeshTables(p.DbPath);
        Assert.Equal(mesh.Nodes.Count, loadedMesh.Nodes.Count);
        Assert.Equal(mesh.Elements.Count, loadedMesh.Elements.Count);
        Assert.Equal(mesh.EdgeSegs.Count, loadedMesh.EdgeSegs.Count);
        return (p, loaded, loadedMesh);
    }

    private static void FillElastic(ProjectData p)
    {
        p.AnalysisMode = "static";
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1, X0 = 0, Y0 = 0, Width = 2, Height = 1 });
        AddRectGeometry(p, yTop: 1);
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Constraints.Add(new ConstraintModel { Id = 2, Name = "left", Target = "E4", Type = "fix_ux" });
        p.Constraints.Add(new ConstraintModel
        {
            Id = 3, Name = "right spring", Target = "E2", Type = "spring", Kx = 2000, Ky = 0
        });
        p.Constraints.Add(new ConstraintModel
        {
            Id = 4, Name = "corner disp", Target = "P3", Type = "disp", Uy = -0.001
        });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
        p.Loads.Add(new LoadModel
        {
            Id = 2, Name = "top", Type = "edge_pressure", Target = "E3", Q1 = 10000, Q2 = 10000, Direction = "normal"
        });
        p.Loads.Add(new LoadModel
        {
            Id = 3, Name = "pf", Type = "point_force", Target = "P3", Fx = 5000, Fy = 0
        });
    }

    private static void FillDp(ProjectData p)
    {
        p.AnalysisMode = "static";
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "mc", Type = "MohrCoulomb",
            E = 30e6, Nu = 0.3, Rho = 1800, C = 1e4, Phi = 30, Psi = 0
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
    }

    private static void FillStaged(ProjectData p)
    {
        p.AnalysisMode = "staged";
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "keep", MaterialId = 1, MeshGroup = "keep" });
        p.Regions.Add(new RegionModel { Id = 2, Name = "exc", MaterialId = 1, MeshGroup = "exc" });
        AddStackGeometry(p);
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
        p.Loads.Add(new LoadModel
        {
            Id = 2, Name = "surcharge", Type = "surcharge", Target = "E5", Q1 = 10000, Q2 = 10000, Direction = "normal"
        });
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "墙", Type = "wall", E = 30e9, T = 0.8, Interface = "bonded"
        });
        p.StructMembers.Add(new StructMember
        {
            Id = 7, Name = "地连墙", TemplateId = 1,
            ChainJson = JsonSerializer.Serialize(new[] { new[] { 0.0, 0.0 }, new[] { 0.0, 2.0 } })
        });
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "开挖", Seq = 1,
            Items =
            {
                new StageItemModel { StageId = 11, Kind = "region", TargetId = 2, Action = "deactivate" },
                new StageItemModel { StageId = 11, Kind = "struct", TargetId = 7, Action = "activate" },
                new StageItemModel { StageId = 11, Kind = "load", TargetId = 2, Action = "activate" },
            }
        });
    }

    private static void FillSeepage(ProjectData p)
    {
        p.AnalysisMode = "seepage";
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800, Permeability = 1e-4
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        AddRectGeometry(p, yTop: 1);
        p.SeepageBcs.Add(new SeepageBcModel
        {
            Id = 1, Name = "底", Kind = "nodal_head", Target = "E1", Value = 10, HeadType = "total"
        });
        p.SeepageBcs.Add(new SeepageBcModel
        {
            Id = 2, Name = "顶", Kind = "nodal_head", Target = "E3", Value = 1, HeadType = "total"
        });
    }

    private static void FillEigen(ProjectData p)
    {
        FillElastic(p);
        p.AnalysisMode = "eigen";
        p.EigenNumModes = 4;
        p.EigenMassModel = "consistent";
        p.Constraints.Clear();
        p.Loads.Clear();
        p.Boundaries.Clear();
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
    }

    private static void FillHs(ProjectData p)
    {
        p.AnalysisMode = "static";
        p.InitMethod = "k0";
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "hs", Type = "HardeningSoil", Rho = 1800, Nu = 0.2,
            PropsJson = """{"E50":40000000,"Eoed":40000000,"Eur":120000000,"m":0.5,"c":10000,"phi":30,"psi":0,"nu":0.2,"pref":100000,"K0nc":0.5,"Rf":0.9}"""
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
        p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
    }

    private static void FillMixed(ProjectData p)
    {
        p.AnalysisMode = "static";
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "hs", Type = "HardeningSoil", Rho = 1800,
            PropsJson = """{"E50":40000000,"Eoed":40000000,"Eur":120000000,"m":0.5,"c":10000,"phi":30,"psi":0,"nu":0.2,"pref":100000,"K0nc":0.5,"Rf":0.9}"""
        });
        p.Materials.Add(new MaterialModel
        {
            Id = 2, Name = "sand", Type = "ElasticIsotropic", E = 20e6, Nu = 0.3, Rho = 1900
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "upper", MaterialId = 1 });
        p.Regions.Add(new RegionModel { Id = 2, Name = "lower", MaterialId = 2 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
    }

    private static void FillHsStaged(ProjectData p)
    {
        FillHs(p);
        p.AnalysisMode = "staged";
        p.Regions.Clear();
        p.Regions.Add(new RegionModel { Id = 1, Name = "keep", MaterialId = 1, MeshGroup = "keep" });
        p.Regions.Add(new RegionModel { Id = 2, Name = "exc", MaterialId = 1, MeshGroup = "exc" });
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "开挖", Seq = 1,
            Items =
            {
                new StageItemModel { StageId = 11, Kind = "group", TargetName = "exc", Action = "deactivate" }
            }
        });
    }

    /// <summary>宽 2、高 1 的一个四边形，四条几何边各一段网格边。</summary>
    private static MeshTablesData OneQuad() => new()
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
            new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 }
        },
        EdgeSegs =
        {
            new MeshEdgeSegRow { Id = 1, N1 = 1, N2 = 2, GeoEdgeId = 1, Seq = 0 },
            new MeshEdgeSegRow { Id = 2, N1 = 2, N2 = 3, GeoEdgeId = 2, Seq = 0 },
            new MeshEdgeSegRow { Id = 3, N1 = 3, N2 = 4, GeoEdgeId = 3, Seq = 0 },
            new MeshEdgeSegRow { Id = 4, N1 = 4, N2 = 1, GeoEdgeId = 4, Seq = 0 },
        }
    };

    /// <summary>上下两个四边形。下区 1，上区 2。顶边几何边 5。</summary>
    private static MeshTablesData TwoStack() => new()
    {
        Nodes =
        {
            new MeshNodeRow { Id = 1, X = 0, Y = 0 },
            new MeshNodeRow { Id = 2, X = 2, Y = 0 },
            new MeshNodeRow { Id = 3, X = 2, Y = 1 },
            new MeshNodeRow { Id = 4, X = 0, Y = 1 },
            new MeshNodeRow { Id = 5, X = 2, Y = 2 },
            new MeshNodeRow { Id = 6, X = 0, Y = 2 },
        },
        Elements =
        {
            new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 },
            new MeshElementRow { Id = 2, ElemType = "quad", N1 = 4, N2 = 3, N3 = 5, N4 = 6, RegionId = 2 },
        },
        EdgeSegs =
        {
            new MeshEdgeSegRow { Id = 1, N1 = 1, N2 = 2, GeoEdgeId = 1, Seq = 0 },
            new MeshEdgeSegRow { Id = 5, N1 = 6, N2 = 5, GeoEdgeId = 5, Seq = 0 },
            new MeshEdgeSegRow { Id = 6, N1 = 1, N2 = 4, GeoEdgeId = 4, Seq = 0 },
            new MeshEdgeSegRow { Id = 7, N1 = 4, N2 = 6, GeoEdgeId = 4, Seq = 0 },
        }
    };

    private static void AddRectGeometry(ProjectData p, double yTop)
    {
        p.Points.Add(new GeoPoint { Id = 1, X = 0, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 2, X = 2, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 3, X = 2, Y = yTop });
        p.Points.Add(new GeoPoint { Id = 4, X = 0, Y = yTop });
        p.Edges.Add(new GeoEdge { Id = 1, Kind = "line", StartId = 1, EndId = 2, Source = "draw" });
        p.Edges.Add(new GeoEdge { Id = 2, Kind = "line", StartId = 2, EndId = 3, Source = "draw" });
        p.Edges.Add(new GeoEdge { Id = 3, Kind = "line", StartId = 3, EndId = 4, Source = "draw" });
        p.Edges.Add(new GeoEdge { Id = 4, Kind = "line", StartId = 4, EndId = 1, Source = "draw" });
    }

    private static void AddStackGeometry(ProjectData p)
    {
        AddRectGeometry(p, yTop: 1);
        p.Points.Add(new GeoPoint { Id = 5, X = 2, Y = 2 });
        p.Points.Add(new GeoPoint { Id = 6, X = 0, Y = 2 });
        p.Edges.Add(new GeoEdge { Id = 5, Kind = "line", StartId = 6, EndId = 5, Source = "draw" });
    }

    private static string Write(TclElasticStaticWriter w, TclElasticStaticWriter.Input input, string name)
    {
        var path = Path.Combine(Path.GetTempPath(), "geo2d_dbtcl_out_" + Guid.NewGuid().ToString("N"), name);
        w.Write(input, path);
        return File.ReadAllText(path);
    }

    private static string Write(TclDpStaticWriter w, TclDpStaticWriter.Input input, string name)
    {
        var path = Path.Combine(Path.GetTempPath(), "geo2d_dbtcl_out_" + Guid.NewGuid().ToString("N"), name);
        w.Write(input, path);
        return File.ReadAllText(path);
    }

    private static string Write(TclStagedWriter w, TclStagedWriter.Input input, string name)
    {
        var path = Path.Combine(Path.GetTempPath(), "geo2d_dbtcl_out_" + Guid.NewGuid().ToString("N"), name);
        w.Write(input, path);
        return File.ReadAllText(path);
    }

    private static string Write(TclSeepageSteadyWriter w, TclSeepageSteadyWriter.Input input, string name)
    {
        var path = Path.Combine(Path.GetTempPath(), "geo2d_dbtcl_out_" + Guid.NewGuid().ToString("N"), name);
        w.Write(input, path);
        return File.ReadAllText(path);
    }

    private static string Write(TclEigenModalWriter w, TclEigenModalWriter.Input input, string name)
    {
        var path = Path.Combine(Path.GetTempPath(), "geo2d_dbtcl_out_" + Guid.NewGuid().ToString("N"), name);
        w.Write(input, path);
        return File.ReadAllText(path);
    }

    private static string Write(TclHsStaticWriter w, TclHsStaticWriter.Input input, string name)
    {
        var path = Path.Combine(Path.GetTempPath(), "geo2d_dbtcl_out_" + Guid.NewGuid().ToString("N"), name);
        w.Write(input, path);
        return File.ReadAllText(path);
    }

    private static string Write(TclMixedStaticWriter w, TclMixedStaticWriter.Input input, string name)
    {
        var path = Path.Combine(Path.GetTempPath(), "geo2d_dbtcl_out_" + Guid.NewGuid().ToString("N"), name);
        w.Write(input, path);
        return File.ReadAllText(path);
    }

    private static string Write(TclHsStagedWriter w, TclHsStagedWriter.Input input, string name)
    {
        var path = Path.Combine(Path.GetTempPath(), "geo2d_dbtcl_out_" + Guid.NewGuid().ToString("N"), name);
        w.Write(input, path);
        return File.ReadAllText(path);
    }

    private static Dictionary<int, (double Fx, double Fy)> ParseLoads(string tcl)
    {
        var loads = new Dictionary<int, (double Fx, double Fy)>();
        foreach (var raw in tcl.Split('\n'))
        {
            var s = raw.Trim();
            if (!s.StartsWith("load ", StringComparison.Ordinal)) continue;
            var p = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 4) continue;
            loads[int.Parse(p[1], Inv)] = (double.Parse(p[2], Inv), double.Parse(p[3], Inv));
        }
        return loads;
    }

    private static string? FindOpenSees()
    {
        var exe = OpenSeesRunner.FindExe(AppContext.BaseDirectory);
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

    private static void Cleanup(ProjectData p)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(p.ProjectPath) && Directory.Exists(p.ProjectPath))
                Directory.Delete(p.ProjectPath, true);
        }
        catch { /* 临时目录占用时忽略 */ }
    }
}
