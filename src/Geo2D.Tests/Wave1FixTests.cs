using System.Globalization;
using System.IO;
using System.Text.Json;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>Wave 1：渗流活动网、接触对分、施工阶段生命周期、地应力竖缝、脚本参数与唯一命名。</summary>
public class Wave1FixTests
{
    [Fact]
    public void StagedSeepageExcavation_ParseHeadSucceeds()
    {
        var (p, mesh) = MiniTwoStageSeepage();
        var water = new Dictionary<long, RegionWater>
        {
            [1] = new RegionWater(1.0, null),
            [2] = new RegionWater(1.0, null),
        };
        var input = StagedSeepageCoupling.TryBuildSeepageInput(p, mesh, new HashSet<int> { 1 }, water);
        Assert.NotNull(input);
        Assert.DoesNotContain(5, input!.Points.Keys);
        Assert.DoesNotContain(6, input.Points.Keys);
        Assert.All(input.Heads.Keys, n => Assert.Contains(n, input.Points.Keys));

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_w1_head_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "head.out");
            File.WriteAllLines(path, input.Cells.SelectMany(c => c.Conn).Distinct().OrderBy(n => n)
                .Select(n => n.ToString(CultureInfo.InvariantCulture) + " 1.0"));
            var heads = SeepageCsharpSolve.ParseHead(path, input.Cells.SelectMany(c => c.Conn).Distinct());
            Assert.Equal(input.Points.Count, heads.Count);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    [Fact]
    public void StagedSeepage_ExplicitBcPreservesStageWaterReg()
    {
        var (p, mesh) = MiniTwoStageSeepage();
        p.Regions[0].WaterTableY = 10;
        p.Regions[1].WaterTableY = 10;
        p.SeepageBcs.Add(new SeepageBcModel
        {
            Id = 1, Name = "n1", Kind = "nodal_head", Target = "N1", Value = 8, HeadType = "total",
        });
        var water = new Dictionary<long, RegionWater>
        {
            [1] = new RegionWater(3.0, null),
            [2] = new RegionWater(3.0, null),
        };
        var input = StagedSeepageCoupling.TryBuildSeepageInput(p, mesh, new HashSet<int> { 1, 2 }, water);
        Assert.NotNull(input);
        Assert.Equal(8, input!.Heads[1]);
        Assert.Contains(input.Heads, kv => kv.Key != 1 && Math.Abs(kv.Value - 3.0) < 1e-9);
        Assert.DoesNotContain(input.Heads.Values, h => Math.Abs(h - 10.0) < 1e-9);
    }

    [Fact]
    public void SeepageWrite_DropsHeadsOnMissingNodes()
    {
        var (p, mesh) = MiniTwoStageSeepage();
        var input = TclSeepageSteadyWriter.BuildFromProject(p, mesh);
        input.Heads[99] = 4.0;
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_w1_sp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "seepage.tcl");
            new TclSeepageSteadyWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.DoesNotContain("sp 99 ", tcl);
            Assert.Contains("sp 1 ", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    [Fact]
    public void InterpHead_QuadUsesBothTriangles()
    {
        var points = new Dictionary<int, (double X, double Y)>
        {
            [1] = (0, 0), [2] = (1, 0), [3] = (1, 1), [4] = (0, 1),
        };
        var heads = new Dictionary<int, double> { [1] = 0, [2] = 0, [3] = 1, [4] = 1 };
        var cells = new List<(int Tag, IReadOnlyList<int> Conn, long RegionId)>
        {
            (1, new[] { 1, 2, 3, 4 }, 1),
        };
        var h = StagedSeepageCoupling.InterpHead(heads, points, cells, 0.25, 0.75);
        Assert.NotNull(h);
        Assert.Equal(0.75, h!.Value, 6);
    }

    [Fact]
    public void ContactSplit_RightSideLoadAndConstraint()
    {
        var (p, mesh) = TwoSidedContact();
        p.Boundaries.Clear();
        p.Loads.Clear();
        p.Loads.Add(new LoadModel
        {
            Id = 2, Name = "qr", Type = "edge_pressure", Target = "E12",
            Q1 = 10e3, Q2 = 10e3, Direction = "normal",
        });
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "rightBase", Target = "E12", Type = "fixed" });
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        var dup = ContactIds.SplitNode(2);
        Assert.True(Math.Abs(input.LoadsFy.GetValueOrDefault(dup)) > 1);
        Assert.True(Math.Abs(input.LoadsFy.GetValueOrDefault(5)) > 1);
        Assert.Equal(0, input.LoadsFy.GetValueOrDefault(2), 8);
        Assert.True(input.Fix.ContainsKey(dup));
        Assert.True(input.Fix.ContainsKey(5));
        Assert.False(input.Fix.ContainsKey(2));
    }

    [Fact]
    public void ContactSplit_OneSidedLoadDoesNotLeak()
    {
        var (p, mesh) = TwoSidedContact();
        p.Boundaries.Clear();
        p.Loads.Clear();
        p.Loads.Add(new LoadModel
        {
            Id = 2, Name = "ql", Type = "edge_pressure", Target = "E11",
            Q1 = 10e3, Q2 = 10e3, Direction = "normal",
        });
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        var dup = ContactIds.SplitNode(2);
        Assert.True(Math.Abs(input.LoadsFy.GetValueOrDefault(1)) > 1);
        Assert.True(Math.Abs(input.LoadsFy.GetValueOrDefault(2)) > 1);
        Assert.Equal(0, input.LoadsFy.GetValueOrDefault(dup), 8);
        Assert.Equal(0, input.LoadsFy.GetValueOrDefault(5), 8);
    }

    [Fact]
    public void ContactSplit_PointLoadOnSplitNodeIsHalved()
    {
        var (p, mesh) = TwoSidedContact();
        p.Loads.Clear();
        p.Loads.Add(new LoadModel { Id = 2, Name = "p", Type = "point_force", Target = "N2", Fx = 100, Fy = 0 });
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        var dup = ContactIds.SplitNode(2);
        Assert.Equal(50, input.LoadsFx.GetValueOrDefault(2), 6);
        Assert.Equal(50, input.LoadsFx.GetValueOrDefault(dup), 6);
    }

    [Fact]
    public void ContactSplit_RightOnlyNodeKeepsPair()
    {
        var (p, mesh) = TwoSidedContact();
        p.StructMembers[0].ChainJson = JsonSerializer.Serialize(new[]
        {
            new[] { 1.0, 0.0 }, new[] { 1.0, 1.0 }, new[] { 1.0, 2.0 },
        });
        mesh.Nodes.Add(new MeshNodeRow { Id = 7, X = 1, Y = 2 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 8, X = 2, Y = 2 });
        mesh.Elements.Add(new MeshElementRow { Id = 3, ElemType = "quad", N1 = 3, N2 = 6, N3 = 8, N4 = 7, RegionId = 2 });
        var split = ContactMesh.PrepareStatic(p, mesh);
        Assert.Contains(split.Model.Pairs, pair => pair.OriginalSoil == 7 && pair.Side < 0 && pair.SoilNode == 7);
        Assert.DoesNotContain(split.Model.Splits, s => s.Original == 7);
    }

    [Fact]
    public void StagedDeactivateBondedBeam_NoOrphanNdf3()
    {
        var (p, mesh) = MiniTwoStageElastic();
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "wall", Type = "wall", E = 30e9, T = 0.8, Interface = "bonded",
        });
        p.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "W1", TemplateId = 1,
            ChainJson = JsonSerializer.Serialize(new[] { new[] { 0.0, 0.0 }, new[] { 0.0, 1.0 } }),
        });
        p.Stages[0].Items.Add(new StageItemModel { StageId = 10, Kind = "struct", TargetId = 1, Action = "activate" });
        p.Stages[1].Items.Add(new StageItemModel { StageId = 11, Kind = "struct", TargetId = 1, Action = "deactivate" });
        var tcl = WriteStaged(TclStagedWriter.BuildFromProject(p, mesh));
        var twin = TclStructElems.StructNodeBase + 1;
        Assert.Contains($"remove node {twin}", tcl);
        Assert.Contains("remove element", tcl);
    }

    [Fact]
    public void StagedResetDisp_PersistsAcrossSubsequentStages()
    {
        var (p, mesh) = MiniTwoStageElastic();
        p.Stages[1].ResetDisp = true;
        p.Stages.Add(new StageModel { Id = 12, Name = "后续", Seq = 2 });
        var tcl = WriteStaged(TclStagedWriter.BuildFromProject(p, mesh)).Replace("\r\n", "\n");
        var i2 = tcl.IndexOf("STAGE_BEGIN=2:", StringComparison.Ordinal);
        Assert.True(i2 > 0);
        Assert.Contains("_ux - $_rstUx", tcl[i2..]);
    }

    [Fact]
    public void StagedBackfill_UsesBaseMaterialNotK0()
    {
        var (p, mesh) = MiniTwoStageElastic();
        p.Materials[0].Type = "MohrCoulomb";
        p.Materials[0].C = 10e3;
        p.Materials[0].Phi = 30;
        p.Materials[0].Psi = 0;
        p.Stages.Add(new StageModel
        {
            Id = 12, Name = "回填", Seq = 2,
            Items = { new StageItemModel { StageId = 12, Kind = "group", TargetName = "exc", Action = "activate" } },
        });
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        Assert.Equal(TclGeostatic.Kind.K0, input.Geostatic!.Effective);
        var baseMid = (int)input.RegionMaterialId[2];
        var tcl = WriteStaged(input).Replace("\r\n", "\n");
        var s0 = Slice(tcl, "STAGE_BEGIN=0:", "STAGE_END=0");
        var s2 = Slice(tcl, "STAGE_BEGIN=2:", "STAGE_END=2");
        Assert.Contains("element quad 2 ", s0);
        var mid0 = QuadMat(s0, 2);
        var mid2 = QuadMat(s2, 2);
        Assert.True(mid0 >= 100000);
        Assert.Equal(baseMid, mid2);
    }

    [Fact]
    public void TclGeostatic_VerticalSeamNoDoubleCount()
    {
        var points = new Dictionary<int, (double X, double Y)>
        {
            [1] = (0, 0), [2] = (2, 0), [3] = (2, 1), [4] = (0, 1),
            [5] = (0, 2), [6] = (1, 1), [7] = (1, 2), [8] = (2, 2),
        };
        var cells = new List<(int Tag, IReadOnlyList<int> Conn, long RegionId)>
        {
            (1, new[] { 1, 2, 3, 4 }, 1L),
            (2, new[] { 4, 6, 7, 5 }, 1L),
            (3, new[] { 6, 3, 8, 7 }, 1L),
        };
        const double rho = 2000, g = 10;
        var field = TclGeostatic.StressByElement(cells, points, (_, _) => (rho, 0.5, 0, 0, null), g);
        // 下层形心 x=1 落在竖缝上；半开区间只计右侧上覆，σv = ρg·1.5
        Assert.Equal(rho * g * 1.5, field[1].Syy, 4);
    }

    [Fact]
    public void StagedSrm_ExcavatedFaceNotFixed()
    {
        var (p, mesh) = MiniTwoStageElastic();
        var sub = StagedSrmCoupling.FilterMesh(mesh, new HashSet<int> { 1 });
        var trial = StagedSrmCoupling.CloneForTrial(p, 1.0, new HashSet<long>());
        StagedSrmCoupling.MaterializeBoxBoundaries(trial, mesh, sub);
        Assert.Empty(trial.Boundaries);
        var input = TclElasticStaticWriter.BuildFromProject(trial, sub);
        Assert.False(input.Fix.TryGetValue(3, out var f3) && f3.FixUx != 0);
        Assert.True(input.Fix.TryGetValue(1, out var f1) && f1.FixUx != 0 && f1.FixUy != 0);
    }

    [Fact]
    public void MeshOnlyScript_TripleQuoteNameSafe()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_w1_mesh_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var p = new ProjectData { ProjectPath = dir };
            var geo = new GeometryService();
            geo.AddLoopRegion(p, "soil'''x", null, geo.BuildLoop(p, new[] { (0.0, 0.0), (2.0, 0.0), (2.0, 1.0), (0.0, 1.0) }));
            p.MeshSettings.Add(new MeshSettingsModel { Id = 1, Lc = 1.0, ElementType = "quad" });
            var script = new ScriptGenerator().GenerateMeshOnly(p);
            var text = File.ReadAllText(script);
            Assert.DoesNotContain("__MESH_PARAMS__", text);
            Assert.Contains("mesh_params.json", text);
            Assert.DoesNotContain("soil'''x", text);
            var json = File.ReadAllText(Path.Combine(dir, "scripts", ScriptGenerator.MeshParamsFileName));
            var regions = System.Text.Json.Nodes.JsonNode.Parse(json)!["regions"]!.AsArray();
            Assert.Equal("soil'''x", regions[0]!["name"]!.GetValue<string>());
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    [Fact]
    public void FaceSplit_UpdatesLoadRegionIdAndStageWater()
    {
        var p = new ProjectData();
        var lines = new LineEditService();
        var face = new FaceService(lines);
        lines.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
        face.FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        var host = p.Regions[0];
        host.MaterialId = FaceService.EnsureDefaultMaterial(p);
        p.Cases.Add(new LoadCaseModel { Id = 1, Name = "c1" });
        p.Loads.Add(new LoadModel
        {
            Id = 1, Name = "body", Type = "body", CaseId = 1, Target = $"R{host.Id}", RegionId = host.Id,
        });
        p.Stages.Add(new StageModel
        {
            Id = 1, Name = "s", Seq = 0,
            Items =
            {
                new StageItemModel { StageId = 1, Kind = "water", TargetId = host.Id, Value = 1.5 },
                new StageItemModel { StageId = 1, Kind = "change_mat", TargetId = host.Id, Value = 1 },
            },
        });
        var cut = lines.AddCurve(p, new Curve(new(0, -5), new(20, -5)));
        var r = face.SplitFacesByLines(p, new[] { cut });
        Assert.Equal(2, r.NewFaces);
        Assert.Equal(2, p.Loads.Count(l => l.Type == "body"));
        Assert.All(p.Loads.Where(l => l.Type == "body"), l =>
        {
            Assert.NotNull(l.RegionId);
            Assert.Contains(p.Regions, rg => rg.Id == l.RegionId);
            Assert.Equal($"R{l.RegionId}", l.Target);
        });
        Assert.Equal(2, p.Stages[0].Items.Count(i => i.Kind == "water"));
        Assert.Equal(2, p.Stages[0].Items.Count(i => i.Kind == "change_mat"));
        Assert.All(p.Stages[0].Items, i => Assert.Contains(p.Regions, rg => rg.Id == i.TargetId));
    }

    [Fact]
    public void DeleteRegion_RemovesLoadsAndStageWater()
    {
        var p = new ProjectData();
        var lines = new LineEditService();
        var face = new FaceService(lines);
        lines.AddCurves(p, Geom.Rect(new(0, 0), new(4, 2)));
        face.FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        var rid = p.Regions[0].Id;
        p.Loads.Add(new LoadModel { Id = 1, Name = "q", Type = "body", Target = $"R{rid}", RegionId = rid });
        p.Stages.Add(new StageModel
        {
            Id = 1, Name = "s", Seq = 0,
            Items = { new StageItemModel { StageId = 1, Kind = "water", TargetId = rid, Value = 1 } },
        });
        Assert.Equal(1, lines.DeleteRegions(p, new[] { rid }));
        Assert.Empty(p.Loads);
        Assert.Empty(p.Stages[0].Items);
    }

    [Fact]
    public void UniqueName_CopySplitDxfNoSqliteConflict()
    {
        Assert.Equal("soil_2", NameUtil.UniqueName("soil", new[] { "Soil" }));
        var p = new ProjectData();
        var lines = new LineEditService();
        var face = new FaceService(lines);
        lines.AddCurves(p, Geom.Rect(new(0, 0), new(4, 2)));
        face.FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        var (_, copyId) = lines.CopyRegion(p, p.Regions[0].Id, new V2(10, 0));
        Assert.NotEqual(p.Regions[0].Name, p.Regions.First(r => r.Id == copyId).Name);
        var cut = lines.AddCurve(p, new Curve(new(0, 1), new(4, 1)));
        face.SplitFacesByLines(p, new[] { cut });
        Assert.Equal(p.Regions.Count, p.Regions.Select(r => r.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count());

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_w1_db_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var created = db.CreateNew(dir);
            created.Regions.Clear();
            foreach (var r in p.Regions) created.Regions.Add(r);
            foreach (var loop in p.Loops) created.Loops.Add(loop);
            foreach (var pt in p.Points) created.Points.Add(pt);
            foreach (var e in p.Edges) created.Edges.Add(e);
            db.Save(created);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    [Fact]
    public void ThicknessAndGravity_ScaleStructureAndBody()
    {
        var (p, mesh) = MiniBeamStatic();
        p.Meta.Add(new MetaEntry { Key = "thickness", Value = "2" });
        p.Meta.Add(new MetaEntry { Key = "g", Value = "10" });
        var plan = TclStructElems.BuildFromProject(p, mesh);
        var (p1, mesh1) = MiniBeamStatic();
        var plan1 = TclStructElems.BuildFromProject(p1, mesh1);
        Assert.Equal(plan1.Beams[0].A * 2, plan.Beams[0].A, 8);
        Assert.Equal(plan1.Beams[0].Izz * 2, plan.Beams[0].Izz, 8);

        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        Assert.Equal(-1800 * 10 * 2 * 2, input.LoadsFy.Values.Sum(), 3);
    }

    [Fact]
    public void EigenGenPin_FixesAfterNodeCreated()
    {
        var (p, mesh) = MiniBeamStatic();
        p.StructMembers[0].ChainJson = JsonSerializer.Serialize(new[] { new[] { 10.0, 10.0 }, new[] { 12.0, 10.0 } });
        p.StructMembers[0].FixStart = "pin";
        p.StructMembers[0].FixEnd = "free";
        var input = TclEigenModalWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Structs);
        var gen = input.Structs!.Gen.Keys.OrderBy(x => x).First();
        Assert.False(input.Fix.ContainsKey(gen));
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_w1_eigen_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "eigen.tcl");
            new TclEigenModalWriter().Write(input, path);
            var tcl = File.ReadAllText(path).Replace("\r\n", "\n");
            var nodeAt = tcl.IndexOf($"node {gen} ", StringComparison.Ordinal);
            var fixAt = tcl.IndexOf($"fix {gen} 1 1 0", StringComparison.Ordinal);
            Assert.True(nodeAt >= 0 && fixAt > nodeAt);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    [Fact]
    public void StagedSpringRemoval_ClearsGroundSp()
    {
        var (p, mesh) = MiniTwoStageElastic();
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "sp", Target = "N4", Type = "spring", Kx = 1e6, Ky = 1e6,
        });
        p.Stages[1].Items.Add(new StageItemModel { StageId = 11, Kind = "constraint", TargetId = 1, Action = "deactivate" });
        var tcl = WriteStaged(TclStagedWriter.BuildFromProject(p, mesh));
        var gn = TclConstraints.GroundNodeBase + 4;
        Assert.Contains($"remove sp {gn} 1", tcl);
        Assert.Contains($"remove node {gn}", tcl);
    }

    private static (ProjectData Project, MeshTablesData Mesh) MiniTwoStageElastic()
    {
        var p = new ProjectData { AnalysisMode = "staged" };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800,
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "keep", MaterialId = 1, MeshGroup = "keep" });
        p.Regions.Add(new RegionModel { Id = 2, Name = "exc", MaterialId = 1, MeshGroup = "exc" });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
        p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gx = 0, Gy = -9.81, Target = "*" });
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "开挖", Seq = 1,
            Items = { new StageItemModel { StageId = 11, Kind = "group", TargetName = "exc", Action = "deactivate" } },
        });
        var mesh = new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 1, Y = 0 },
                new MeshNodeRow { Id = 3, X = 1, Y = 1 },
                new MeshNodeRow { Id = 4, X = 0, Y = 1 },
                new MeshNodeRow { Id = 5, X = 2, Y = 0 },
                new MeshNodeRow { Id = 6, X = 2, Y = 1 },
            },
            Elements =
            {
                new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 },
                new MeshElementRow { Id = 2, ElemType = "quad", N1 = 2, N2 = 5, N3 = 6, N4 = 3, RegionId = 2 },
            },
        };
        return (p, mesh);
    }

    private static (ProjectData Project, MeshTablesData Mesh) MiniTwoStageSeepage()
    {
        var (p, mesh) = MiniTwoStageElastic();
        p.Materials[0].Permeability = 1e-4;
        p.SeepageBcs.Add(new SeepageBcModel
        {
            Id = 1, Name = "up", Kind = "nodal_head", Target = "N1", Value = 1, HeadType = "total",
        });
        p.SeepageBcs.Add(new SeepageBcModel
        {
            Id = 2, Name = "dn", Kind = "nodal_head", Target = "N5", Value = 0, HeadType = "total",
        });
        return (p, mesh);
    }

    private static (ProjectData Project, MeshTablesData Mesh) TwoSidedContact()
    {
        var p = new ProjectData { AnalysisMode = "static" };
        p.Materials.Add(new MaterialModel { Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800 });
        p.Regions.Add(new RegionModel { Id = 1, Name = "left", MaterialId = 1 });
        p.Regions.Add(new RegionModel { Id = 2, Name = "right", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "wall", Type = "wall", E = 30e9, T = 0.6, Interface = "contact",
            ContactMu = 0.4, ContactKn = 1e9, ContactKt = 1e8, ContactIgnoreFrictionInit = true,
        });
        p.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "W1", TemplateId = 1,
            ChainJson = JsonSerializer.Serialize(new[] { new[] { 1.0, 0.0 }, new[] { 1.0, 1.0 } }),
        });
        p.Points.Add(new GeoPoint { Id = 1, X = 0, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 2, X = 1, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 5, X = 2, Y = 0 });
        p.Edges.Add(new GeoEdge { Id = 11, Kind = "line", StartId = 1, EndId = 2 });
        p.Edges.Add(new GeoEdge { Id = 12, Kind = "line", StartId = 2, EndId = 5 });
        var mesh = new MeshTablesData();
        mesh.Nodes.Add(new MeshNodeRow { Id = 1, X = 0, Y = 0 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 2, X = 1, Y = 0 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 3, X = 1, Y = 1 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 4, X = 0, Y = 1 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 5, X = 2, Y = 0 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 6, X = 2, Y = 1 });
        mesh.Elements.Add(new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 });
        mesh.Elements.Add(new MeshElementRow { Id = 2, ElemType = "quad", N1 = 2, N2 = 5, N3 = 6, N4 = 3, RegionId = 2 });
        mesh.EdgeSegs.Add(new MeshEdgeSegRow { Id = 1, N1 = 1, N2 = 2, GeoEdgeId = 11, Seq = 0 });
        mesh.EdgeSegs.Add(new MeshEdgeSegRow { Id = 2, N1 = 2, N2 = 5, GeoEdgeId = 12, Seq = 0 });
        return (p, mesh);
    }

    private static (ProjectData Project, MeshTablesData Mesh) MiniBeamStatic()
    {
        var p = new ProjectData { AnalysisMode = "static" };
        p.Materials.Add(new MaterialModel { Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800 });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Target = "*" });
        p.StructTemplates.Add(new StructTemplate { Id = 1, Name = "wall", Type = "wall", E = 30e9, T = 0.8, Interface = "bonded" });
        p.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "W1", TemplateId = 1,
            ChainJson = JsonSerializer.Serialize(new[] { new[] { 0.0, 0.0 }, new[] { 0.0, 1.0 } }),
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
                new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 },
            },
        };
        return (p, mesh);
    }

    private static string WriteStaged(TclStagedWriter.Input input)
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_w1_st_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclStagedWriter.ScriptFileName);
            new TclStagedWriter().Write(input, path);
            return File.ReadAllText(path);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    private static string Slice(string tcl, string begin, string end)
    {
        var i = tcl.IndexOf(begin, StringComparison.Ordinal);
        var j = tcl.IndexOf(end, i + begin.Length, StringComparison.Ordinal);
        Assert.True(i >= 0 && j > i);
        return tcl[i..j];
    }

    private static int QuadMat(string block, int etag)
    {
        foreach (var raw in block.Split('\n'))
        {
            var tok = raw.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tok.Length < 9 || tok[0] != "element" || tok[1] != "quad") continue;
            if (int.Parse(tok[2], CultureInfo.InvariantCulture) != etag) continue;
            var plane = Array.IndexOf(tok, "PlaneStrain");
            return int.Parse(tok[plane + 1], CultureInfo.InvariantCulture);
        }
        throw new InvalidOperationException("未找到单元 " + etag);
    }
}
