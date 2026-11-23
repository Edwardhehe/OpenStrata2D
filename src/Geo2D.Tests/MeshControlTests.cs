using System.IO;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

public class MeshControlTests
{
    private static (ProjectData P, LineEditService L) RectFace(double w = 20, double h = 10)
    {
        var p = new ProjectData(); var l = new LineEditService();
        l.AddCurves(p, Geom.Rect(new(0, -h), new(w, 0)));
        new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        return (p, l);
    }

    [Fact]
    public void Quality_GoodSquare_BadSliver_Inverted()
    {
        var sq = MeshQuality.Evaluate(0, new List<V2> { new(0, 0), new(1, 0), new(1, 1), new(0, 1) });
        Assert.False(sq.Bad); Assert.Equal(1, sq.Aspect, 9); Assert.Equal(90, sq.MinAngle, 6); Assert.Equal(1, sq.ScaledJacobian, 9);
        var eq = MeshQuality.Evaluate(0, new List<V2> { new(0, 0), new(1, 0), new(0.5, Math.Sqrt(3) / 2) });
        Assert.False(eq.Bad); Assert.Equal(1, eq.ScaledJacobian, 9);
        var sliver = MeshQuality.Evaluate(0, new List<V2> { new(0, 0), new(10, 0), new(5, 0.3) });
        Assert.True(sliver.Bad);
        var bow = MeshQuality.Evaluate(0, new List<V2> { new(0, 0), new(1, 1), new(1, 0), new(0, 1) });
        Assert.True(bow.Bad); Assert.True(bow.ScaledJacobian <= 0);
        var cw = MeshQuality.Evaluate(0, new List<V2> { new(0, 0), new(0, 1), new(1, 1), new(1, 0) }); // 顺时针也按正向评估
        Assert.False(cw.Bad);
        var thin = MeshQuality.Evaluate(0, new List<V2> { new(0, 0), new(10, 0), new(10, 1), new(0, 1) });
        Assert.True(thin.Bad); Assert.Equal(10, thin.Aspect, 9);
    }

    [Fact]
    public void Embed_LineCrossingTwoFaces_SplitPerFace()
    {
        var p = new ProjectData(); var l = new LineEditService();
        l.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
        l.AddCurve(p, new Curve(new(0, -5), new(20, -5)));
        new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        var pile = l.AddCurve(p, new Curve(new(10, 0), new(10, -8)));
        var (n, _) = MeshControlService.Embed(p, new[] { pile }, l);
        Assert.Equal(2, n);
        Assert.Equal(2, p.EmbeddedLines.Select(x => x.RegionId).Distinct().Count());
        Assert.Contains(p.Points, q => Math.Abs(q.X - 10) < 1e-9 && Math.Abs(q.Y + 5) < 1e-9); // 交点共点
        Assert.Equal(200, p.Regions.Sum(r => GeometryService.RegionArea(p, r.Id)), 6);   // 面环随分层线打断更新
    }

    [Fact]
    public void Quality_Hook_Default_Mesh_Choices()
    {
        var choices = new DrawingController(new LineEditService(), () => null, _ => { }).MeshElementChoices;
        Assert.Contains("quad", choices);
        Assert.Contains("tri", choices);
        Assert.Contains("mix", choices);
        Assert.Equal(4, choices.Count);
    }

    [Fact]
    public void FaceMesh_Set_And_Clear()
    {
        var (p, _) = RectFace();
        var rid = p.Regions[0].Id;
        Assert.Equal(1, MeshControlService.SetFace(p, new[] { rid }, 0.5, "tri", "soil"));
        Assert.Equal(0.5, p.Regions[0].MeshLc); Assert.Equal("tri", p.Regions[0].MeshElement); Assert.Equal("soil", p.Regions[0].MeshGroup);
        MeshControlService.SetFace(p, new[] { rid }, 0, "", "");
        Assert.Null(p.Regions[0].MeshLc); Assert.Null(p.Regions[0].MeshElement); Assert.Null(p.Regions[0].MeshGroup);
        Assert.Throws<ArgumentException>(() => MeshControlService.SetFace(p, new[] { rid }, null, "hex", null));
    }

    [Fact]
    public void Seed_Count_Size_Bias_And_FollowsBreak()
    {
        var p = new ProjectData(); var l = new LineEditService();
        var id = l.AddCurve(p, new Curve(new(0, 0), new(10, 0)));
        MeshControlService.SetSeed(p, new[] { id }, null, 0.7, 1.2);
        var e = p.Edges.Single();
        Assert.Equal(15, MeshControlService.ExpectedSegments(e, 10)); // ceil(10/0.7)
        Assert.Equal(1.2, e.SeedBias);
        MeshControlService.SetSeed(p, new[] { id }, 10, null, 1);
        Assert.Null(e.SeedBias); Assert.Equal(10, MeshControlService.ExpectedSegments(e, 10));
        var ids = l.BreakAt(p, id, new V2(3, 0))!;
        Assert.Equal(2, ids.Count);
        var segs = ids.Select(i => p.Edges.First(x => x.Id == i).SeedCount).ToList();
        Assert.Equal(new int?[] { 3, 7 }, segs);
        // 按尺寸播种：两段都保留尺寸
        MeshControlService.SetSeed(p, ids, null, 0.5, 2);
        var c = l.BreakAt(p, ids[1], new V2(5, 0))!;
        Assert.All(c, i => { var x = p.Edges.First(q => q.Id == i); Assert.Equal(0.5, x.SeedSize); Assert.Equal(2, x.SeedBias); });
    }

    [Fact]
    public void Embed_InsideFace_SkipsBoundaryAndOutside_UndoRedo()
    {
        var (p, l) = RectFace();
        var inner = l.AddCurve(p, new Curve(new(10, 0), new(10, -6)));    // 桩线：从地表到 -6（端点在面边界上）
        var outside = l.AddCurve(p, new Curve(new(25, -2), new(28, -2)));
        var boundary = p.Edges.First().Id;
        var d = new DrawingController(l, () => p, _ => { });
        foreach (var i in new[] { inner, outside, boundary }) d.Selection.Add(i);
        d.EmbedLines();
        Assert.Single(p.EmbeddedLines);
        Assert.Equal(inner, p.EmbeddedLines[0].EdgeId); Assert.Equal(p.Regions[0].Id, p.EmbeddedLines[0].RegionId);
        Assert.Equal("embed", p.EmbeddedLines[0].Kind);
        d.Undo(); Assert.Empty(p.EmbeddedLines);
        d.Redo(); Assert.Single(p.EmbeddedLines);
        // 嵌入线被打断：各段都嵌入
        l.BreakAt(p, inner, new V2(10, -3));
        Assert.Equal(2, p.EmbeddedLines.Count);
    }

    [Fact]
    public void FaceSelection_ByClickInside_And_ApplyFaceMesh_Undo()
    {
        var p = new ProjectData(); var l = new LineEditService();
        l.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
        l.AddCurve(p, new Curve(new(0, -5), new(20, -5)));
        new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList()); // 两层
        Assert.Equal(2, p.Regions.Count);
        var d = new DrawingController(l, () => p, _ => { }) { PixelSize = 0.01 };
        d.LeftDown(new V2(10, -8)); d.LeftUp(new V2(10, -8));
        Assert.Single(d.SelectedRegions);
        var lower = d.SelectedRegions.Single();
        d.MeshLcText = "0.5"; d.MeshElement = "tri"; d.MeshGroupText = "lower";
        d.ApplyFaceMesh();
        var r = p.Regions.Single(x => x.Id == lower);
        Assert.Equal("tri", r.MeshElement); Assert.Equal(0.5, r.MeshLc);
        Assert.Null(p.Regions.Single(x => x.Id != lower).MeshElement);
        d.Undo();
        Assert.Null(p.Regions.Single(x => x.Id == lower).MeshElement);
    }

    [Fact]
    public void Groups_Map_Union_Of_Region_Nodes()
    {
        var p = new ProjectData();
        p.Regions.Add(new RegionModel { Id = 1, Name = "a", MeshGroup = "G" });
        p.Regions.Add(new RegionModel { Id = 2, Name = "b", MeshGroup = "G" });
        p.Regions.Add(new RegionModel { Id = 3, Name = "c", MeshGroup = "A" });
        p.MeshMap.Add(new GeoMeshMap { Dim = 2, GeoId = 1, NodeCount = 3, NodeIdsJson = "[1,2,3]" });
        p.MeshMap.Add(new GeoMeshMap { Dim = 2, GeoId = 2, NodeCount = 3, NodeIdsJson = "[3,4,5]" });
        p.MeshMap.Add(new GeoMeshMap { Dim = 2, GeoId = 3, NodeCount = 1, NodeIdsJson = "[9]" });
        MeshControlService.BuildGroupMap(p);
        var g = MeshControlService.Groups(p);
        Assert.Equal(new[] { "A", "G" }, g.Select(x => x.Name));
        Assert.Equal(5, p.MeshMap.Single(m => m.Dim == 3 && m.GeoId == 2).NodeCount);
        Assert.Equal(1, p.MeshMap.Single(m => m.Dim == 3 && m.GeoId == 1).NodeCount);
    }

    [Fact]
    public void DissolveGroup_ClearsAllFaces()
    {
        var (p, _) = RectFace();
        var rid = p.Regions[0].Id;
        MeshControlService.AssignGroup(p, new[] { rid }, "soil");
        Assert.Equal("soil", p.Regions[0].MeshGroup);
        Assert.Equal(1, MeshControlService.DissolveGroup(p, "soil"));
        Assert.Null(p.Regions[0].MeshGroup);
        Assert.Equal(0, MeshControlService.DissolveGroup(p, "soil"));
    }

    [Fact]
    public void Persist_RoundTrip_And_Script_Params()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_meshctl_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir); var l = new LineEditService();
            l.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
            new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
            var pile = l.AddCurve(p, new Curve(new(10, 0), new(10, -6)));
            MeshControlService.Embed(p, new[] { pile });
            MeshControlService.SetFace(p, new[] { p.Regions[0].Id }, 0.8, "tri", "soil");
            var top = p.Edges.First(e => LineEditService.CurveOf(p, e)!.Mid.Y == 0 && e.Id != pile).Id;
            MeshControlService.SetSeed(p, new[] { top }, 8, null, 1.1);
            db.Save(p);
            var q = db.Load(p.DbPath);
            Assert.Equal(0.8, q.Regions[0].MeshLc); Assert.Equal("tri", q.Regions[0].MeshElement); Assert.Equal("soil", q.Regions[0].MeshGroup);
            var e2 = q.Edges.Single(e => e.Id == top);
            Assert.Equal(8, e2.SeedCount); Assert.Equal(1.1, e2.SeedBias);
            Assert.Single(q.EmbeddedLines, x => x.EdgeId == pile && x.Kind == "embed");
            var script = new ScriptGenerator().ParamsJson(q);
            Assert.Contains("\"seed_count\": 8", script);
            Assert.Contains("\"element_type\": \"tri\"", script);
            Assert.Contains("\"mesh_group\": \"soil\"", script);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void EmbedInFace_RequiresPointInsideTargetFace()
    {
        var (p, l) = RectFace();
        var rid = p.Regions[0].Id;
        var inner = l.AddCurve(p, new Curve(new(10, -1), new(10, -6)));
        var outside = l.AddCurve(p, new Curve(new(25, -2), new(28, -2)));
        var boundary = p.Edges.First().Id;
        var (n, sk) = MeshControlService.EmbedInFace(p, rid, new[] { inner, outside, boundary }, l);
        Assert.Equal(1, n);
        Assert.Single(p.EmbeddedLines);
        Assert.Equal(inner, p.EmbeddedLines[0].EdgeId);
        Assert.Equal(rid, p.EmbeddedLines[0].RegionId);
        Assert.Contains(sk, s => s.Contains("边界") || s.Contains("E" + boundary));
        Assert.Contains(sk, s => s.Contains("不在面") || s.Contains("E" + outside));
    }

    [Fact]
    public void ClickFace_ThenClickInnerLine_Embeds()
    {
        var (p, l) = RectFace();
        var rid = p.Regions[0].Id;
        var inner = l.AddCurve(p, new Curve(new(10, -1), new(10, -6)));
        var d = new DrawingController(l, () => p, _ => { }) { PixelSize = 0.01 };
        d.Tool = DrawTool.Embed;
        d.LeftDown(new V2(10, -5)); // 点面
        Assert.Single(d.SelectedRegions);
        Assert.Equal(rid, d.SelectedRegions.Single());
        d.LeftDown(new V2(10, -3)); // 点面内直线
        Assert.Single(p.EmbeddedLines);
        Assert.Equal(inner, p.EmbeddedLines[0].EdgeId);
        Assert.Equal(rid, p.EmbeddedLines[0].RegionId);
        Assert.Equal("embed", p.EmbeddedLines[0].Kind);
        d.Undo(); Assert.Empty(p.EmbeddedLines);
        d.Redo(); Assert.Single(p.EmbeddedLines);
    }

    [Fact]
    public void EmbedLines_WithSelectedFace_UsesEmbedInFace()
    {
        var p = new ProjectData(); var l = new LineEditService();
        l.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
        l.AddCurve(p, new Curve(new(0, -5), new(20, -5)));
        new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        Assert.Equal(2, p.Regions.Count);
        var lower = p.Regions.Single(r => MeshControlService.PointInRegion(p, r.Id, new V2(10, -8))).Id;
        var upper = p.Regions.Single(r => r.Id != lower).Id;
        // 桩线跨越上下两层；指定下层时只嵌入落在下层的段
        var pile = l.AddCurve(p, new Curve(new(10, 0), new(10, -8)));
        var d = new DrawingController(l, () => p, _ => { }) { PixelSize = 0.01 };
        d.SelectedRegions.Add(lower);
        d.Selection.Add(pile);
        d.EmbedLines();
        Assert.True(p.EmbeddedLines.Count >= 1);
        Assert.All(p.EmbeddedLines, x => Assert.Equal(lower, x.RegionId));
        Assert.DoesNotContain(p.EmbeddedLines, x => x.RegionId == upper);
    }

        [Fact]
    public void EmbedLines_NoSelection_StartsInteractiveTool()
    {
        var (p, l) = RectFace();
        var d = new DrawingController(l, () => p, _ => { });
        d.EmbedLines();
        Assert.Equal(DrawTool.Embed, d.Tool);
        d.SelectedRegions.Add(p.Regions[0].Id);
        d.Selection.Clear();
        d.Tool = DrawTool.Select;
        d.EmbedLines();
        Assert.Equal(DrawTool.Embed, d.Tool);
        Assert.Single(d.SelectedRegions);
    }

    [Fact]
    public void FaceMesh_Accepts_Mix_And_GmshMapping()
    {
        var (p, _) = RectFace();
        var rid = p.Regions[0].Id;
        Assert.Equal(1, MeshControlService.SetFace(p, new[] { rid }, 0.8, "mix", "g1"));
        Assert.Equal("mix", p.Regions[0].MeshElement);
        Assert.Equal("mix", MeshControlService.NormalizeElementType("MIX"));
        Assert.Contains("Algorithm=6", MeshControlService.DescribeGmshMapping("tri"));
        Assert.Contains("Recombine", MeshControlService.DescribeGmshMapping("quad"));
        Assert.Contains("script gap", MeshControlService.DescribeGmshMapping("mix"));
        Assert.Throws<ArgumentException>(() => MeshControlService.NormalizeElementType("hex"));
    }

    [Fact]
    public void ElementTypes_Include_Mix()
    {
        Assert.Contains("mix", MeshControlService.ElementTypes);
        Assert.Contains("mix", MainViewModel.ElementTypes);
    }

    [Fact]
    public void ResolveMeshRegionIds_EmptySelection_MeansAll()
    {
        var (p, _) = RectFace();
        Assert.Null(MeshControlService.ResolveMeshRegionIds(p, null));
        Assert.Null(MeshControlService.ResolveMeshRegionIds(p, Array.Empty<long>()));
        Assert.Null(MeshControlService.ResolveMeshRegionIds(p, new long[] { 999 })); // 无效 id → 空选 → 全部
    }

    [Fact]
    public void ResolveMeshRegionIds_SelectionUnionPriorMeshMap()
    {
        var p = new ProjectData();
        var l = new LineEditService();
        l.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
        l.AddCurve(p, new Curve(new(0, -4), new(20, -4)));
        new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        Assert.Equal(2, p.Regions.Count);
        var r1 = p.Regions[0].Id;
        var r2 = p.Regions[1].Id;
        var batch1 = MeshControlService.ResolveMeshRegionIds(p, new[] { r1 });
        Assert.Equal(new[] { r1 }, batch1);
        p.MeshMap.Add(new GeoMeshMap { Dim = 2, GeoId = r1, NodeCount = 4, NodeIdsJson = "[1,2,3,4]" });
        var batch2 = MeshControlService.ResolveMeshRegionIds(p, new[] { r2 });
        Assert.Equal(new[] { r1, r2 }.OrderBy(x => x).ToList(), batch2);
    }

    [Fact]
    public void MeshRegionFilter_RoundTrip_OnProjectData()
    {
        var (p, _) = RectFace();
        p.MeshRegionFilter = new List<long> { p.Regions[0].Id };
        Assert.Single(p.MeshRegionFilter!);
        p.MeshRegionFilter = null;
        Assert.Null(p.MeshRegionFilter);
    }



    [Fact]
    public void DeleteGroup_RemovesRegionsMembersAndMeshMap()
    {
        var p = new ProjectData();
        p.Regions.Add(new RegionModel { Id = 1, Name = "a", MeshGroup = "支护" });
        p.Regions.Add(new RegionModel { Id = 2, Name = "b", MeshGroup = "土体" });
        p.StructMembers.Add(new StructMember { Id = 10, Name = "梁1", TemplateId = 1, Group = "支护" });
        p.MeshMap.Add(new GeoMeshMap { Dim = 2, GeoId = 1, NodeCount = 2, NodeIdsJson = "[1,2]" });
        p.MeshMap.Add(new GeoMeshMap { Dim = 2, GeoId = 2, NodeCount = 2, NodeIdsJson = "[3,4]" });
        MeshControlService.BuildGroupMap(p);
        ColorAssign.MeshGroupColor(p, "支护");

        var (cleared, deleted, ids) = MeshControlService.DeleteGroup(p, "支护");
        Assert.Equal(1, cleared);
        Assert.Equal(1, deleted);
        Assert.Equal(new long[] { 1 }, ids);
        Assert.Null(p.Regions[0].MeshGroup);
        Assert.Equal("土体", p.Regions[1].MeshGroup);
        Assert.Empty(p.StructMembers);
        Assert.DoesNotContain(p.MeshMap, m => m.Dim == 2 && m.GeoId == 1);
        Assert.Contains(p.MeshMap, m => m.Dim == 2 && m.GeoId == 2);
        Assert.DoesNotContain(MeshControlService.CatalogNames(p), n => n == "支护");
        Assert.DoesNotContain(p.Meta, m => m.Key == ColorAssign.MeshGroupMetaKey("支护"));
    }

    [Fact]
    public void StagesReferencingGroup_ListsStageNames()
    {
        var p = new ProjectData();
        p.Stages.Add(new StageModel
        {
            Id = 1, Name = "开挖",
            Items = { new StageItemModel { StageId = 1, Kind = "group", TargetName = "支护", Action = "activate" } }
        });
        p.Stages.Add(new StageModel
        {
            Id = 2, Name = "回填",
            Items = { new StageItemModel { StageId = 2, Kind = "water", TargetName = "土体", Action = "set" } }
        });
        Assert.Equal(new[] { "开挖" }, MeshControlService.StagesReferencingGroup(p, "支护"));
        Assert.Equal(new[] { "回填" }, MeshControlService.StagesReferencingGroup(p, "土体"));
        Assert.Empty(MeshControlService.StagesReferencingGroup(p, "无"));
    }

    [Fact]
    public void DissolveGroup_AlsoClearsStructMemberGroup()
    {
        var p = new ProjectData();
        p.StructMembers.Add(new StructMember { Id = 1, Name = "梁1", Group = "支护" });
        Assert.Equal(1, MeshControlService.DissolveGroup(p, "支护"));
        Assert.Null(p.StructMembers[0].Group);
        Assert.Single(p.StructMembers);
    }

}
