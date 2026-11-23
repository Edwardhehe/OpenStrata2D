using System.IO;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

public class StructTests
{
    private static (ProjectData P, LineEditService L) TwoLayers()
    {
        var p = new ProjectData(); var l = new LineEditService();
        l.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
        l.AddCurve(p, new Curve(new(0, -5), new(20, -5)));
        new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        StructService.EnsureTemplates(p);
        return (p, l);
    }
    private static long Tpl(ProjectData p, string type) => p.StructTemplates.First(t => t.Type == type).Id;

    [Fact]
    public void Equivalent_PerMetre()
    {
        var pile = StructService.Equivalent(new StructTemplate { Type = "pile", E = 30e9, D = 0.8, Spacing = 1.2 });
        Assert.Equal("beam", pile.Element);
        Assert.Equal(Math.PI * 0.64 / 4 / 1.2, pile.A, 12); Assert.Equal(Math.PI * Math.Pow(0.8, 4) / 64 / 1.2, pile.I, 12);
        var wall = StructService.Equivalent(new StructTemplate { Type = "wall", E = 30e9, T = 0.8 });
        Assert.Equal(0.8, wall.A, 12); Assert.Equal(0.8 * 0.8 * 0.8 / 12, wall.I, 12);
        var strut = StructService.Equivalent(new StructTemplate { Type = "strut", E = 206e9, A = 0.03, Spacing = 6, Prestress = 300e3 });
        Assert.Equal("truss", strut.Element); Assert.Equal(0.005, strut.A, 12); Assert.Equal(-50e3, strut.Prestress, 9);
        var spr = StructService.Equivalent(new StructTemplate { Type = "strut", Element = "spring", K = 6e8, Spacing = 6 });
        Assert.Equal(1e8, spr.K, 6);
        var an = StructService.Equivalent(new StructTemplate { Type = "anchor", E = 195e9, A = 6e-4, Spacing = 1.5, Prestress = 300e3 });
        Assert.Equal(4e-4, an.A, 12); Assert.Equal(200e3, an.Prestress, 9); Assert.False(an.Shared);
        Assert.Throws<ArgumentException>(() => StructService.Equivalent(new StructTemplate { Type = "pile" }));
    }

    [Fact]
    public void Wall_WithoutT_UsesAreaAsThickness()
    {
        const double givenI = 0.04266666666666668;
        var withI = StructService.Equivalent(new StructTemplate { Type = "wall", Name = "wall", E = 30e9, A = 0.8, I = givenI });
        Assert.Equal("beam", withI.Element);
        Assert.Equal(0.8, withI.A, 12);
        Assert.Equal(givenI, withI.I, 12);
        var derived = StructService.Equivalent(new StructTemplate { Type = "wall", Name = "wall", E = 30e9, A = 0.8 });
        Assert.Equal(0.8, derived.A, 12);
        Assert.Equal(0.8 * 0.8 * 0.8 / 12, derived.I, 12);
        Assert.Throws<ArgumentException>(() => StructService.Equivalent(new StructTemplate { Type = "wall", Name = "wall", E = 30e9 }));

        var p = new ProjectData();
        p.StructTemplates.Add(new StructTemplate { Id = 1, Name = "wall", Type = "wall", E = 30e9, A = 0.8, I = givenI });
        SectionLibrary.Adopt(p);
        var sec = Assert.Single(p.Sections);
        Assert.Equal(SectionLibrary.Wall, sec.Type);
        Assert.Equal(0.8, sec.T);
        Assert.Equal(0.8, sec.A, 12);
        Assert.Equal(givenI, sec.I, 12);
        var eq = StructService.Equivalent(p, p.StructTemplates[0]);
        Assert.Equal(0.8, eq.A, 12);
        Assert.Equal(givenI, eq.I, 12);
    }

    
    [Fact]
    public void Wall_OnlyI_ThrowsNeedT()
    {
        var t = new StructTemplate
        {
            Id = 9,
            Name = "wall_only_i",
            Type = "wall",
            E = 30e9,
            A = null,
            I = 0.0427,
            T = null,
        };
        Assert.Null(SectionLibrary.FromLegacy(t));
        Assert.Throws<ArgumentException>(() => StructService.Equivalent(t));
    }

[Fact]
    public void Pile_CrossingLayers_AutoEmbedded_SplitAndShared()
    {
        var (p, l) = TwoLayers();
        var e = l.AddCurve(p, new Curve(new(10, 0), new(10, -8)));
        var m = StructService.ExtractFromLines(p, l, new[] { e }, Tpl(p, "pile"), null, "free", "fixed").Single();
        var edges = StructService.Edges(m.EdgesJson);
        Assert.Equal(2, edges.Count);                                         // 在分层线处打断
        Assert.All(edges, id => Assert.Contains(p.EmbeddedLines, x => x.EdgeId == id));
        Assert.Equal(8, edges.Sum(id => LineEditService.CurveOf(p, p.Edges.First(x => x.Id == id))!.Length), 9);
        Assert.Equal(Loc.Get("Struct.Type.Pile"), m.Group); Assert.Equal("fixed", m.FixEnd);
        Assert.Contains(p.Points, q => Math.Abs(q.X - 10) < 1e-9 && Math.Abs(q.Y) < 1e-9); // 顶面共点
    }

    [Fact]
    public void Anchor_SplitFreeAndBond()
    {
        var (p, l) = TwoLayers();
        var e = l.AddCurve(p, new Curve(new(20, -2), new(8, -2)));   // 锚头在右边界
        var t = p.StructTemplates.First(x => x.Type == "anchor"); t.FreeLength = 5;
        var m = StructService.ExtractFromLines(p, l, new[] { e }, t.Id).Single();
        var free = StructService.Edges(m.EdgesJson); var bond = StructService.Edges(m.BondEdgesJson);
        Assert.Single(free); Assert.Single(bond);
        var cf = LineEditService.CurveOf(p, p.Edges.First(x => x.Id == free[0]))!;
        Assert.Equal(5, cf.Length, 9);
        Assert.DoesNotContain(p.EmbeddedLines, x => x.EdgeId == free[0]);   // 自由段不与土共节点
        Assert.Contains(p.EmbeddedLines, x => x.EdgeId == bond[0]);
    }

    [Fact]
    public void Strut_OutsideFaces_NotEmbedded_AndUndoRestores()
    {
        var (p, l) = TwoLayers();
        var e = l.AddCurve(p, new Curve(new(20, -1), new(25, -1)));
        l.Checkpoint(p);
        StructService.ExtractFromLines(p, l, new[] { e }, Tpl(p, "strut"), "撑", "free", "pin");
        Assert.Single(p.StructMembers); Assert.Empty(p.EmbeddedLines);
        Assert.Contains(e, LineEditService.LoopEdgeIds(p));                  // 构件线受保护，不被清理
        Assert.DoesNotContain(e, LineEditService.LoopEdgeIdsNoMembers(p));   // 但不参与剖分
        l.Undo(p);
        Assert.Empty(p.StructMembers);
        l.Redo(p);
        Assert.Single(p.StructMembers);
    }

    [Fact]
    public void BreakMemberLine_PropagatesEdges()
    {
        var (p, l) = TwoLayers();
        var e = l.AddCurve(p, new Curve(new(20, -1), new(26, -1)));
        var m = StructService.ExtractFromLines(p, l, new[] { e }, Tpl(p, "strut")).Single();
        var parts = l.BreakAt(p, e, new V2(23, -1))!;
        Assert.Equal(parts.OrderBy(x => x), StructService.Edges(m.EdgesJson).OrderBy(x => x));
    }

    [Fact]
    public void SaveLoad_RoundTrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_struct_" + Guid.NewGuid().ToString("N"));
        var db = new ProjectDbService();
        var p = db.CreateNew(dir);
        var l = new LineEditService();
        l.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
        new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        StructService.EnsureTemplates(p);
        p.StructTemplates[0].Spacing = 1.7;
        var e = l.AddCurve(p, new Curve(new(5, 0), new(5, -6)));
        StructService.ExtractFromLines(p, l, new[] { e }, p.StructTemplates[0].Id, "G1", "pin", "fixed");
        db.Save(p);
        var q = db.Load(p.DbPath);
        Assert.Equal(p.StructTemplates.Count, q.StructTemplates.Count);
        Assert.Equal(1.7, q.StructTemplates[0].Spacing, 12);
        var m = Assert.Single(q.StructMembers);
        Assert.Equal("G1", m.Group); Assert.Equal("pin", m.FixStart); Assert.Equal("fixed", m.FixEnd);
        Assert.Equal(p.StructMembers[0].EdgesJson, m.EdgesJson);
        try { Directory.Delete(dir, true); } catch { }
    }

    [Fact]
    public void ElementCount_UsesMeshMapOrSeeds()
    {
        var (p, l) = TwoLayers();
        var e = l.AddCurve(p, new Curve(new(25, 0), new(25, -6)));  // 面外独立梁：按播种
        var m = StructService.ExtractFromLines(p, l, new[] { e }, Tpl(p, "wall")).Single();
        Assert.Equal(6, StructService.ElementCount(p, m, 1.0).Main);
        p.Edges.First(x => x.Id == e).SeedCount = 4;
        Assert.Equal(4, StructService.ElementCount(p, m, 1.0).Main);
    }
}
