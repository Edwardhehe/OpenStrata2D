using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using System.Threading;
using Xunit;

namespace Geo2D.Tests;

public class SectionDisplayTests
{
    static ProjectData Proj(string units = "SI")
    {
        var p = new ProjectData();
        p.Meta.Add(new MetaEntry { Key = "units", Value = units });
        p.Sections.Add(new StructSection { Id = 1, Type = SectionLibrary.Rect, B = 0.8, H = 0.6 });
        p.Sections.Add(new StructSection { Id = 2, Type = SectionLibrary.Circle, D = 0.609 });
        p.Sections.Add(new StructSection { Id = 3, Type = SectionLibrary.Pipe, D = 0.609, T = 0.016 });
        p.Sections.Add(new StructSection { Id = 4, Type = SectionLibrary.Area, A = 0.03 });
        p.StructTemplates.Add(new StructTemplate { Id = 10, Type = "beam", SectionId = 1 });
        p.StructTemplates.Add(new StructTemplate { Id = 11, Type = "strut", SectionId = 3 });
        p.StructTemplates.Add(new StructTemplate { Id = 12, Type = "anchor", SectionId = 4 });
        p.StructTemplates.Add(new StructTemplate { Id = 13, Type = "wall", T = 0.8 });
        return p;
    }

    [Fact]
    public void RectUsesHeightAsBandDepth()
    {
        var p = Proj();
        Assert.True(SectionDisplay.TryGetDims(p, p.StructTemplates[0], out var d));
        Assert.Equal(0.6, d.Depth, 9);
        Assert.Equal(0.8, d.Width, 9);
        Assert.Equal("800×600 mm", SectionDisplay.Describe(d));
    }

    [Fact]
    public void CirclePipeWallDims()
    {
        var p = Proj();
        Assert.True(SectionDisplay.TryGetDims(p.StructTemplates[0], p.Sections[1], out var c));
        Assert.Equal(0.609, c.Depth, 9);
        Assert.True(SectionDisplay.TryGetDims(p, p.StructTemplates[1], out var pipe));
        Assert.Equal(SectionLibrary.Pipe, pipe.Kind);
        Assert.Equal(0.016, pipe.Wall, 9);
        Assert.Equal("Φ609×16 mm", SectionDisplay.Describe(pipe));
        Assert.True(SectionDisplay.TryGetDims(p, p.StructTemplates[3], out var wall));
        Assert.Equal(0.8, wall.Depth, 9);
    }

    [Fact]
    public void AreaOnlySectionIsMissing()
    {
        var p = Proj();
        Assert.False(SectionDisplay.TryGetDims(p, p.StructTemplates[2], out _));
        Assert.False(SectionDisplay.TryGetDims(new StructTemplate { Type = "strut", A = 0.03 }, null, out _));
        Assert.False(SectionDisplay.TryGetDims(new StructTemplate(), new StructSection { Type = SectionLibrary.Rect, B = 0.3 }, out _));
    }

    [Theory]
    [InlineData("SI", 1.0)]
    [InlineData("kN-m", 1.0)]
    [InlineData("N-mm", 1000.0)]
    [InlineData("kN-mm", 1000.0)]
    public void LengthFactorFollowsProjectUnits(string units, double f)
    {
        var p = Proj(units);
        Assert.Equal(f, SectionDisplay.LengthFactor(p));
        SectionDisplay.TryGetDims(p, p.StructTemplates[0], out var d);
        Assert.Equal(0.3 * f, SectionDisplay.HalfDepthInModel(d, SectionDisplay.LengthFactor(p)), 9);
    }

    [Fact]
    public void ToggleStatePersistsInMeta()
    {
        var p = Proj();
        Assert.Empty(SectionDisplay.Read(p));
        Assert.True(SectionDisplay.Set(p, 11, true));
        Assert.True(SectionDisplay.Set(p, 10, true));
        Assert.False(SectionDisplay.Set(p, 10, true));
        Assert.Equal("10,11", p.Meta.Single(m => m.Key == SectionDisplay.MetaKey).Value);
        Assert.True(SectionDisplay.IsOn(p, 10));
        Assert.True(SectionDisplay.Set(p, 10, false));
        Assert.False(SectionDisplay.IsOn(p, 10));
        Assert.Equal(new long[] { 11 }, SectionDisplay.Read(p));
        p.StructTemplates.RemoveAll(t => t.Id == 11);
        Assert.Empty(SectionDisplay.Read(p));
        Assert.Equal(new long[] { 3, 7 }, SectionDisplay.Parse(" 7, x,3,7 ").OrderBy(x => x));
    }

    [Fact]
    public void BandOffsetsBothSidesOfAxis()
    {
        var q = SectionDisplay.Band(new List<(double, double)> { (0, 0), (10, 0) }, 0.3);
        Assert.Single(q);
        Assert.Equal(0.3, q[0][0].Y, 9);
        Assert.Equal(-0.3, q[0][2].Y, 9);
        Assert.Equal(10, q[0][1].X, 9);
    }

    [Fact]
    public void SceneDrawsBandOnlyWhenChecked()
    {
        var p = Proj();
        p.Points.Add(new GeoPoint { Id = 1, X = 0, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 2, X = 10, Y = 0 });
        p.Edges.Add(new GeoEdge { Id = 1, StartId = 1, EndId = 2 });
        p.StructMembers.Add(new StructMember { Id = 1, TemplateId = 10, EdgesJson = "[1]" });
        var off = new SceneBuilder().Build(p, null);
        Assert.DoesNotContain(off.FillGroups, g => g.Triangles.Count > 0 && g.Triangles.All(t => Math.Abs(t.Z - SceneBuilder.SectionZ) < 1e-9));
        SectionDisplay.Set(p, 10, true);
        var on = new SceneBuilder().Build(p, null);
        var band = on.FillGroups.Single(g => g.Triangles.Count > 0 && g.Triangles.All(t => Math.Abs(t.Z - SceneBuilder.SectionZ) < 1e-9));
        Assert.Equal(0.3, band.Triangles.Max(t => t.Y), 9);
        Assert.Equal(-0.3, band.Triangles.Min(t => t.Y), 9);
    }

    [Fact]
    public void TreeNodeToggleRaisesCallback()
    {
        var n = new TreeNodeViewModel("t", "stemplate", new StructTemplate { Id = 5 }) { CanShowSection = true };
        bool? got = null;
        n.SectionToggled += (_, v) => got = v;
        n.ShowSection = true;
        Assert.True(got);
        n.SetShowSectionSilently(false);
        Assert.True(got);
        Assert.False(n.ShowSection);
    }

    [Fact]
    public void MeshAxis_OrdersAlongEdge_And_SegmentsBreak()
    {
        var p = Proj();
        p.Points.Add(new GeoPoint { Id = 1, X = 0, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 2, X = 10, Y = 0 });
        p.Edges.Add(new GeoEdge { Id = 1, StartId = 1, EndId = 2 });
        // 故意乱序写入节点 id
        p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = 1, NodeCount = 4, NodeIdsJson = "[30,10,20,40]" });
        var mesh = new MeshGeometryData();
        mesh.Nodes[10] = (0, 0, 0);
        mesh.Nodes[20] = (3, 0, 0);
        mesh.Nodes[30] = (7, 0, 0);
        mesh.Nodes[40] = (10, 0, 0);
        var axis = SectionDisplay.MeshAxis(p, mesh, 1)!;
        Assert.Equal(new[] { 0.0, 3, 7, 10 }, axis.Select(a => a.X).ToArray());
        var segs = SectionDisplay.Segments(axis).ToList();
        Assert.Equal(3, segs.Count);
        Assert.Equal(0, segs[0][0].X);
        Assert.Equal(3, segs[0][1].X);
        Assert.Equal(7, segs[2][0].X);
        Assert.Equal(10, segs[2][1].X);
    }

    [Fact]
    public void SceneDrawsSeparateBandsPerMeshSegment()
    {
        var p = Proj();
        p.Points.Add(new GeoPoint { Id = 1, X = 0, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 2, X = 10, Y = 0 });
        p.Edges.Add(new GeoEdge { Id = 1, StartId = 1, EndId = 2 });
        p.StructMembers.Add(new StructMember { Id = 1, TemplateId = 10, EdgesJson = "[1]" });
        p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = 1, NodeCount = 3, NodeIdsJson = "[1,2,3]" });
        var mesh = new MeshGeometryData();
        mesh.Nodes[1] = (0, 0, 0);
        mesh.Nodes[2] = (5, 0, 0);
        mesh.Nodes[3] = (10, 0, 0);
        SectionDisplay.Set(p, 10, true);
        var on = new SceneBuilder().Build(p, mesh);
        var band = on.FillGroups.Single(g => g.Triangles.Count > 0 && g.Triangles.All(t => Math.Abs(t.Z - SceneBuilder.SectionZ) < 1e-9));
        // 两段各 2 三角 → 至少 12 个顶点（每段 2 三角 × 3）
        Assert.True(band.Triangles.Count >= 12, $"got {band.Triangles.Count}");
        // 中点处应有端帽竖边（截面断开）：竖线 x≈5
        var edges = on.LineGroups.Where(g => g.Thickness > 1.0).SelectMany(g =>
        {
            var pts = g.Points;
            var list = new List<(double x0,double y0,double x1,double y1)>();
            for (int i = 0; i + 1 < pts.Count; i += 2)
                list.Add((pts[i].X, pts[i].Y, pts[i + 1].X, pts[i + 1].Y));
            return list;
        }).ToList();
        Assert.Contains(edges, e => Math.Abs(e.x0 - 5) < 1e-6 && Math.Abs(e.x1 - 5) < 1e-6);
    }

    [Fact]
    public void SectionBand_HiddenWhenMeshGroupOff_AndShowsWhenOn()
    {
        var p = Proj();
        p.Points.Add(new GeoPoint { Id = 1, X = 0, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 2, X = 10, Y = 0 });
        p.Edges.Add(new GeoEdge { Id = 1, StartId = 1, EndId = 2 });
        p.StructMembers.Add(new StructMember { Id = 1, TemplateId = 10, EdgesJson = "[1]", Group = "support" });
        SectionDisplay.Set(p, 10, true);
        var vis = new ViewportVisibility();
        var on = new SceneBuilder().Build(p, null, null, vis);
        Assert.Contains(on.FillGroups, g => g.Triangles.Count > 0 && g.Triangles.All(tr => Math.Abs(tr.Z - SceneBuilder.SectionZ) < 1e-9));
        vis.SetMeshGroupVisible("support", false);
        Assert.False(vis.IsMeshOfMemberVisible(p.StructMembers[0]));
        var off = new SceneBuilder().Build(p, null, null, vis);
        Assert.DoesNotContain(off.FillGroups, g => g.Triangles.Count > 0 && g.Triangles.All(tr => Math.Abs(tr.Z - SceneBuilder.SectionZ) < 1e-9));
        vis.SetMeshGroupVisible("support", true);
        var back = new SceneBuilder().Build(p, null, null, vis);
        Assert.Contains(back.FillGroups, g => g.Triangles.Count > 0 && g.Triangles.All(tr => Math.Abs(tr.Z - SceneBuilder.SectionZ) < 1e-9));
    }

    [Fact]
    public void OneD_MeshLines_HiddenWhenMeshGroupOff()
    {
        var p = Proj();
        p.Points.Add(new GeoPoint { Id = 1, X = 0, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 2, X = 10, Y = 0 });
        p.Edges.Add(new GeoEdge { Id = 1, StartId = 1, EndId = 2 });
        p.StructMembers.Add(new StructMember { Id = 1, TemplateId = 10, EdgesJson = "[1]", Group = "support" });
        p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = 1, NodeCount = 2, NodeIdsJson = "[101,102]" });
        var mesh = new MeshGeometryData();
        mesh.Nodes[101] = (0, 0, 0);
        mesh.Nodes[102] = (10, 0, 0);
        mesh.Edges.Add((101, 102));
        var vis = new ViewportVisibility();
        var on = new SceneBuilder().Build(p, mesh, null, vis);
        Assert.True(on.MeshLines.Count >= 2);
        vis.SetMeshGroupVisible("support", false);
        var off = new SceneBuilder().Build(p, mesh, null, vis);
        Assert.Empty(off.MeshLines);
    }

    [Fact]
    public void Tree_ShowSection_Checkbox_LeftOfTitle_NoContentLabel()
    {
        string? xamlPath = null;
        var dir = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        for (var d = dir; d != null; d = d.Parent)
        {
            var cand = System.IO.Path.Combine(d.FullName, "src", "Geo2D.App", "Views", "MainWindow.xaml");
            if (System.IO.File.Exists(cand)) { xamlPath = cand; break; }
            cand = System.IO.Path.Combine(d.FullName, "Geo2D.App", "Views", "MainWindow.xaml");
            if (System.IO.File.Exists(cand)) { xamlPath = cand; break; }
        }
        Assert.True(xamlPath != null, "MainWindow.xaml not found from " + AppContext.BaseDirectory);
        var xaml = System.IO.File.ReadAllText(xamlPath!);
        var iSec = xaml.IndexOf("AutomationProperties.AutomationId=\"TreeShowSection\"", StringComparison.Ordinal);
        var iTitle = xaml.IndexOf("Text=\"{Binding DisplayTitle}\"", StringComparison.Ordinal);
        Assert.True(iSec > 0 && iTitle > iSec, "TreeShowSection checkbox must appear before DisplayTitle");
        var sliceStart = Math.Max(0, iSec - 280);
        var slice = xaml.Substring(sliceStart, Math.Min(400, xaml.Length - sliceStart));
        Assert.DoesNotContain("Content=\"{DynamicResource Tree.ShowSection}\"", slice);
    }

    [Fact]
    public void Tree_Props_Split_Into_1D_And_2D_DefaultUnchecked()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var p = Proj();
                p.FaceProps.Add(new FaceProp { Id = 1, Name = "soil-fp" });
                var vm = new MainViewModel { Headless = true, Project = p };
                vm.SideTreeTabIndex = SideTreeLayers.Model;
                typeof(MainViewModel).GetMethod("RebuildTree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(vm, new object?[] { p, null });
                var prop = Assert.Single(vm.TreeRoots, r => r.Category == "prop");
                Assert.Contains(prop.Children, c => c.Category == "stemplate");
                Assert.Contains(prop.Children, c => c.Category == "faceprop");
                var one = prop.Children.First(c => c.Category == "stemplate").Children.First();
                Assert.True(one.CanShowSection);
                Assert.False(one.ShowSection);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }
}
