using System.IO;
using System.Text.Json.Nodes;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>土/结构材料隔离、有阶段强制 staged、外框约束向导。</summary>
public class SoilAndStageGuardTests
{
    [Fact]
    public void EnsureDefaultMaterial_SkipsStruct_CreatesSoilDefault()
    {
        var p = new ProjectData();
        p.Materials.Add(new MaterialModel { Id = 1, Name = "C30", E = 30e9, Notes = SoilMaterial.StructNote, ElementFamily = "quad" });
        p.Materials.Add(new MaterialModel { Id = 2, Name = "钢材", E = 206e9, Notes = SoilMaterial.StructNote });
        var id = FaceService.EnsureDefaultMaterial(p);
        Assert.Equal(3, id);
        Assert.Equal("soil_default", p.Materials.Single(m => m.Id == 3).Name);
        Assert.True(SoilMaterial.IsSoil(p.Materials.Single(m => m.Id == 3)));
        Assert.Equal(3, FaceService.EnsureDefaultMaterial(p));
    }

    [Fact]
    public void FacesFromLines_DoesNotAutoBindMaterial()
    {
        var p = new ProjectData();
        var l = new LineEditService();
        p.Materials.Add(new MaterialModel { Id = 1, Name = "C30", E = 30e9, Notes = SoilMaterial.StructNote });
        l.AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        var r = new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList(), geomGroup: "几何组-1");
        Assert.Equal(1, r.Created);
        Assert.Null(p.Regions[0].MaterialId);
        Assert.Null(p.Regions[0].MeshGroup);
        Assert.Equal("几何组-1", p.Regions[0].Layer);
        Assert.Contains(p.Regions[0].Name, SoilMaterial.FacesMissingSoil(p)); // 须经属性赋材料后才可剖分
    }

    [Fact]
    public void PreferredId_IgnoresSelectedStruct()
    {
        var mats = new[]
        {
            new MaterialModel { Id = 1, Name = "C30", Notes = SoilMaterial.StructNote },
            new MaterialModel { Id = 4, Name = "fill" }
        };
        Assert.Equal(4, SoilMaterial.PreferredId(mats, mats[0]));
        Assert.Equal(4, SoilMaterial.PreferredId(mats, mats[1]));
        Assert.Null(SoilMaterial.PreferredId(mats.Take(1)));
    }

    [Fact]
    public void Resolve_ByIdOrName()
    {
        var mats = new[]
        {
            new MaterialModel { Id = 2, Name = "fill" },
            new MaterialModel { Id = 3, Name = "Base" }
        };
        Assert.Equal("fill", SoilMaterial.Resolve(mats, "2")!.Name);
        Assert.Equal(3, SoilMaterial.Resolve(mats, "base")!.Id);
        Assert.Null(SoilMaterial.Resolve(mats, "steel"));
    }

    [Fact]
    public void FacesMissingSoil_DetectsStructAndMissing()
    {
        var p = new ProjectData();
        p.Materials.Add(new MaterialModel { Id = 1, Name = "C30", Notes = SoilMaterial.StructNote });
        p.Materials.Add(new MaterialModel { Id = 2, Name = "fill" });
        p.Regions.Add(new RegionModel { Id = 1, Name = "face_c30", MaterialId = 1 });
        p.Regions.Add(new RegionModel { Id = 2, Name = "face_fill", MaterialId = 2 });
        p.Regions.Add(new RegionModel { Id = 3, Name = "face_none", MaterialId = null });
        Assert.Equal(new[] { "face_c30", "face_none" }, SoilMaterial.FacesMissingSoil(p));
    }

[Fact]
    public void EnsureStaged_NoLongerAutoPromotesStatic()
    {
        var p = new ProjectData { AnalysisMode = "static" };
        Assert.False(StageService.EnsureStaged(p));
        Assert.Equal("static", p.AnalysisMode);
        p.Stages.Add(new StageModel { Id = 1, Name = "init" });
        Assert.False(StageService.EnsureStaged(p));
        Assert.Equal("static", p.AnalysisMode);
    }

    [Fact]
    public void ScriptGenerator_RespectsExplicitStatic_EvenWithStages()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_guard_" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = StageTests.Build(dir);
            p.AnalysisMode = "static";
            var s = new ScriptGenerator().ParamsJson(p);
            Assert.Contains("\"analysis\": \"static\"", s);
            Assert.False(StageService.EnsureStaged(p));
            Assert.Equal("static", p.AnalysisMode);
            var s2 = new ScriptGenerator().ParamsJson(p);
            Assert.Contains("\"analysis\": \"static\"", s2);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void AssignToFaces_RejectsStruct_AcceptsSoil()
    {
        var p = new ProjectData();
        var l = new LineEditService();
        l.AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        p.Materials.Add(new MaterialModel { Id = 9, Name = "C30", Notes = SoilMaterial.StructNote });
        p.Materials.Add(new MaterialModel { Id = 4, Name = "fill" });
        Assert.Throws<InvalidOperationException>(() => SoilMaterial.AssignToFaces(p, new[] { p.Regions[0].Id }, 9));
        Assert.Equal(1, SoilMaterial.AssignToFaces(p, new[] { p.Regions[0].Id }, 4));
        Assert.Equal(4, p.Regions[0].MaterialId);
        Assert.Empty(SoilMaterial.FacesMissingSoil(p));
    }

    [Fact]
    public void AssignGroup_AndRemove_DoesNotTouchLc()
    {
        var p = new ProjectData();
        var l = new LineEditService();
        l.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
        l.AddCurve(p, new Curve(new(0, -5), new(20, -5)));
        new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        var ids = p.Regions.Select(r => r.Id).ToList();
        MeshControlService.SetFace(p, ids, 0.8, "quad", null);
        Assert.Equal(2, MeshControlService.AssignGroup(p, ids, "exc"));
        Assert.All(p.Regions, r => Assert.Equal("exc", r.MeshGroup));
        Assert.All(p.Regions, r => Assert.Equal(0.8, r.MeshLc));
        Assert.Equal(("exc", 2), (MeshControlService.Groups(p)[0].Name, MeshControlService.Groups(p)[0].Regions.Count));
        MeshControlService.RemoveFromGroup(p, new[] { ids[0] });
        Assert.Null(p.Regions.First(r => r.Id == ids[0]).MeshGroup);
        Assert.Equal(0.8, p.Regions.First(r => r.Id == ids[0]).MeshLc);
        Assert.Single(MeshControlService.Groups(p)[0].Regions);
    }

    [Fact]
    public void Drawing_AssignSoilAndGroup_Undo()
    {
        var p = new ProjectData();
        var l = new LineEditService();
        l.AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        p.Materials.Add(new MaterialModel { Id = 4, Name = "fill" });
        var d = new DrawingController(l, () => p, _ => { });
        d.SelectedRegions.Add(p.Regions[0].Id);
        Assert.True(d.AssignSoilToSelection(4));
        Assert.Equal(4, p.Regions[0].MaterialId);
        d.MeshGroupText = "exc1";
        d.AssignMeshGroup();
        Assert.Equal("exc1", p.Regions[0].MeshGroup);
        d.UngroupFaces();
        Assert.Null(p.Regions[0].MeshGroup);
        d.Undo();
        Assert.Equal("exc1", p.Regions[0].MeshGroup);
        d.Undo();
        Assert.Null(p.Regions[0].MeshGroup);
        d.Undo();
        Assert.NotEqual(4, p.Regions[0].MaterialId);
    }

    [Fact]
    public void FrameSupports_BottomFixed_SidesRoller_Idempotent()
    {
        var p = new ProjectData();
        var l = new LineEditService();
        l.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
        new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        var bl = new BoundaryLoadService();
        var n = bl.EnsureFrameSupports(p);
        Assert.Equal(3, n);
        Assert.Single(p.Constraints, c => c.Type == "fixed" && c.Notes == "frame-supports");
        Assert.Equal(2, p.Constraints.Count(c => c.Type == "fix_ux"));
        Assert.Equal(0, bl.EnsureFrameSupports(p));
        Assert.Equal(3, p.Constraints.Count);
        Assert.Empty(bl.Validate(p));
    }

    [Fact]
    public void FacesMissingSoil_OnlyRegionIds_SkipsUnselected()
    {
        var p = new ProjectData();
        p.Materials.Add(new MaterialModel { Id = 2, Name = "fill" });
        p.Regions.Add(new RegionModel { Id = 1, Name = "face_2", MaterialId = null });
        p.Regions.Add(new RegionModel { Id = 3, Name = "face_3", MaterialId = 2 });
        Assert.Equal(new[] { "face_2" }, SoilMaterial.FacesMissingSoil(p));
        // batch mesh selected R3 only: unselected face_2 skips soil gate
        Assert.Empty(SoilMaterial.FacesMissingSoil(p, new[] { 3L }));
        Assert.Equal(new[] { "face_2" }, SoilMaterial.FacesMissingSoil(p, new[] { 1L, 3L }));
    }

    [Fact]
    public void MeshParamsJson_ExpandsSelectionWithPriorMesh_SoilGateStaysOnSelection()
    {
        var p = new ProjectData();
        var l = new LineEditService();
        l.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
        l.AddCurve(p, new Curve(new(0, -4), new(20, -4)));
        new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        Assert.Equal(2, p.Regions.Count);
        var r1 = p.Regions[0];
        var r2 = p.Regions[1];
        r1.Name = "face_2";
        r2.Name = "face_3";
        p.Materials.Add(new MaterialModel { Id = 2, Name = "silty_clay" });
        r2.MaterialId = 2; // soil on selected face only
        p.MeshMap.Add(new GeoMeshMap { Dim = 2, GeoId = r1.Id, NodeCount = 4, NodeIdsJson = "[1,2,3,4]" });
        p.MeshRegionFilter = new List<long> { r2.Id }; // UI selected R3 only

        Assert.Empty(SoilMaterial.FacesMissingSoil(p, p.MeshRegionFilter));
        Assert.Contains("face_2", SoilMaterial.FacesMissingSoil(p)); // full-model solve still flags it

        var root = ScriptGenerator.MeshParamsJson(p);
        var ids = root["mesh_region_ids"]!.AsArray().Select(n => n!.GetValue<long>()).OrderBy(x => x).ToList();
        Assert.Equal(new[] { r1.Id, r2.Id }.OrderBy(x => x).ToList(), ids);
    }

}
