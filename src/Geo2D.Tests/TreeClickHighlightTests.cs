using System.Text.Json;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>模型树与分析树单击：几何、网格、边界、荷载在视口高亮对应图素。</summary>
public class TreeClickHighlightTests
{
    static void Sta(Action a)
    {
        Exception? err = null;
        var th = new Thread(() => { try { a(); } catch (Exception ex) { err = ex; } });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err?.ToString());
    }

    static TreeNodeViewModel? Find(IEnumerable<TreeNodeViewModel> roots, Func<TreeNodeViewModel, bool> pred)
    {
        foreach (var n in roots)
        {
            if (pred(n)) return n;
            var hit = Find(n.Children, pred);
            if (hit != null) return hit;
        }
        return null;
    }

    [Fact]
    public void TreeClick_Highlights_Geom_Mesh_Boundary_And_Load() => Sta(() =>
    {
        var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
        var p = vm.Project!;
        vm.Drawing.AddCoordinateCurves(Geom.Rect(new(0, 0), new(10, 5)), GeomGroups.Default);
        foreach (var e in p.Edges) vm.Drawing.Selection.Add(e.Id);
        vm.Drawing.FacesFromSelection();
        var face = Assert.Single(p.Regions);
        face.MeshGroup = "soil";
        var edgeA = p.Edges[0];
        var edgeB = p.Edges[1];
        var point = p.Points[0];
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "fix-a", Type = "fixed", Target = "E" + edgeA.Id, Group = "bc" });
        p.Constraints.Add(new ConstraintModel { Id = 2, Name = "fix-b", Type = "fixed", Target = "E" + edgeB.Id, Group = "bc" });
        p.SeepageBcs.Add(new SeepageBcModel { Id = 1, Name = "head", Kind = "nodal_head", Target = "P" + point.Id, Value = 1, Group = "seep" });
        p.Loads.Add(new LoadModel { Id = 1, Name = "q", Type = "edge_pressure", Target = "E" + edgeB.Id, Group = "ld" });
        p.Loads.Add(new LoadModel { Id = 2, Name = "g", Type = "gravity", Target = "*", Group = "ld" });
        p.Materials.Add(new MaterialModel { Id = 1, Name = "soil", Type = "ElasticIsotropic" });

        var mesh = new MeshGeometryData();
        mesh.Nodes[1] = (0, 0, 0);
        mesh.Nodes[2] = (10, 0, 0);
        mesh.Nodes[3] = (10, 5, 0);
        mesh.Nodes[4] = (0, 5, 0);
        mesh.Nodes[9] = (100, 100, 0);
        mesh.Elements.Add((1, 2, 3, 4));
        mesh.ElementEntities.Add(7);
        mesh.SurfaceRegion[7] = face.Id;
        p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = edgeA.Id, NodeCount = 2, NodeIdsJson = JsonSerializer.Serialize(new[] { 1, 2 }) });
        typeof(MainViewModel).GetField("_mesh", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .SetValue(vm, mesh);

        vm.SideTreeTabIndex = SideTreeLayers.Analysis;
        vm.SideTreeTabIndex = SideTreeLayers.Model;

        var geom = Assert.Single(vm.TreeRoots, r => r.Category == "geom");
        var group = Assert.Single(geom.Children);
        vm.SelectedNode = group;
        Assert.Equal(p.Edges.Select(e => e.Id).OrderBy(id => id), vm.Drawing.Selection.OrderBy(id => id));
        Assert.Equal(p.Points.Select(q => q.Id).OrderBy(id => id), vm.Drawing.SelectedPoints.OrderBy(id => id));
        Assert.Equal(new[] { face.Id }, vm.Drawing.SelectedRegions.OrderBy(id => id));

        var kept = vm.Drawing.Selection.ToHashSet();
        var material = Find(vm.TreeRoots, n => n.Payload is MaterialModel);
        Assert.NotNull(material);
        vm.SelectedNode = material;
        Assert.Equal(kept.OrderBy(id => id), vm.Drawing.Selection.OrderBy(id => id));

        var meshGroup = Find(vm.TreeRoots, n => n.Category == "meshgroup" && n.Payload is string s && s == "soil");
        Assert.NotNull(meshGroup);
        vm.SelectedNode = meshGroup;
        Assert.Equal(new[] { face.Id }, vm.Drawing.SelectedRegions.OrderBy(id => id));
        Assert.Equal(new[] { 0 }, vm.Drawing.SelectedElements.OrderBy(i => i));

        vm.SideTreeTabIndex = SideTreeLayers.Analysis;
        var one = Find(vm.TreeRoots, n => n.Payload is ConstraintModel c && c.Id == 1);
        Assert.NotNull(one);
        vm.SelectedNode = one;
        Assert.Equal(new[] { edgeA.Id }, vm.Drawing.Selection.OrderBy(id => id));
        Assert.Empty(vm.Drawing.SelectedPoints);

        var bcGroup = Find(vm.TreeRoots, n => n.Category == "constraint" && n.Payload is string s && s == "bc");
        Assert.NotNull(bcGroup);
        vm.SelectedNode = bcGroup;
        Assert.Equal(new[] { edgeA.Id, edgeB.Id }.OrderBy(id => id), vm.Drawing.Selection.OrderBy(id => id));

        var seep = Find(vm.TreeRoots, n => n.Payload is SeepageBcModel);
        Assert.NotNull(seep);
        vm.SelectedNode = seep;
        Assert.Equal(new[] { point.Id }, vm.Drawing.SelectedPoints.OrderBy(id => id));
        Assert.Empty(vm.Drawing.Selection);

        var pressure = Find(vm.TreeRoots, n => n.Payload is LoadModel l && l.Type == "edge_pressure");
        Assert.NotNull(pressure);
        vm.SelectedNode = pressure;
        Assert.Equal(new[] { edgeB.Id }, vm.Drawing.Selection.OrderBy(id => id));

        var gravity = Find(vm.TreeRoots, n => n.Payload is LoadModel l && l.Type == "gravity");
        Assert.NotNull(gravity);
        vm.SelectedNode = gravity;
        Assert.Contains(face.Id, vm.Drawing.SelectedRegions);
        Assert.Contains(0, vm.Drawing.SelectedElements);
    });
}
