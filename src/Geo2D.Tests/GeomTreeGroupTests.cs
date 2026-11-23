using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>工作树：几何 → 几何组 → 点/线/面；新建可指定几何组。</summary>
public class GeomTreeGroupTests
{
    private static MainViewModel ReadyVm()
    {
        var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
        return vm;
    }

    [Fact]
    public void GeomGroups_Normalize_And_Names()
    {
        Assert.Equal(GeomGroups.Default, GeomGroups.Normalize(null));
        Assert.Equal(GeomGroups.Default, GeomGroups.Normalize("  "));
        Assert.Equal("组-A", GeomGroups.Normalize(" 组-A "));
        var p = new ProjectData();
        Assert.Equal(new[] { GeomGroups.Default }, GeomGroups.Names(p));
        p.Edges.Add(new GeoEdge { Id = 1, StartId = 1, EndId = 2, Layer = "组-B" });
        p.Regions.Add(new RegionModel { Id = 1, Name = "r1", Layer = "组-A" });
        var names = GeomGroups.Names(p);
        Assert.Contains(GeomGroups.Default, names);
        Assert.Contains("组-A", names);
        Assert.Contains("组-B", names);
    }

    [Fact]
    public void Tree_Geometry_Groups_Points_Lines_Faces()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var vm = ReadyVm();
                var p = vm.Project!;
                // 组默认：矩形四边（走 Drawing 以便刷新 Regions 列表与树）
                vm.Drawing.DrawGeomGroup = GeomGroups.Default;
                vm.Drawing.AddCoordinateCurves(Geom.Rect(new(0, 0), new(10, 5)), GeomGroups.Default);
                // 另一组：一条线
                vm.Drawing.AddCoordinateCurves(new[] { new Curve(new(20, 0), new(30, 0)) }, "组-B");
                // 面归默认组
                foreach (var e in p.Edges.Where(e => GeomGroups.EdgeIn(e, GeomGroups.Default)))
                    vm.Drawing.Selection.Add(e.Id);
                vm.Drawing.FaceGeomGroup = GeomGroups.Default;
                vm.Drawing.FacesFromSelection();
                vm.SideTreeTabIndex = SideTreeLayers.Model;

                var geom = Assert.Single(vm.TreeRoots, r => r.Category == "geom");
                Assert.Equal(Loc.Get("Tree.Geometry"), geom.Title);
                Assert.DoesNotContain(vm.TreeRoots, r => r.Category is "region" or "gpoint" or "gedge");

                var groupNames = geom.Children.Select(c => c.Title).ToList();
                Assert.Contains(GeomGroups.Default, groupNames);
                Assert.Contains("组-B", groupNames);
                Assert.All(geom.Children, c => Assert.Equal("geomgroup", c.Category));

                var def = Assert.Single(geom.Children, c => (string)c.Payload! == GeomGroups.Default);
                Assert.Equal(3, def.Children.Count);
                Assert.Equal("gpoint", def.Children[0].Category);
                Assert.Equal("gedge", def.Children[1].Category);
                Assert.Equal("region", def.Children[2].Category);
                Assert.Contains("点", def.Children[0].Title);
                Assert.Contains("线", def.Children[1].Title);
                Assert.Contains("面", def.Children[2].Title);
                Assert.DoesNotContain("区域", def.Children[2].Title);
                Assert.True(def.Children[1].Children.Count >= 4);
                Assert.Single(def.Children[2].Children); // 一个面

                var b = Assert.Single(geom.Children, c => (string)c.Payload! == "组-B");
                Assert.Single(b.Children[1].Children); // 一条线
                Assert.Empty(b.Children[2].Children); // 无面
                Assert.True(geom.SelectOnly);
                Assert.All(def.Children, c => Assert.True(c.SelectOnly));
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void Tree_Geometry_Click_Selects_Without_Window()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var vm = ReadyVm();
                var p = vm.Project!;
                vm.Drawing.AddCoordinateCurves(Geom.Rect(new(0, 0), new(10, 5)), GeomGroups.Default);
                foreach (var e in p.Edges)
                    vm.Drawing.Selection.Add(e.Id);
                vm.Drawing.FacesFromSelection();

                var geom = Assert.Single(vm.TreeRoots, r => r.Category == "geom");
                var group = Assert.Single(geom.Children);
                var point = group.Children[0].Children[0];
                var line = group.Children[1].Children[0];
                var face = Assert.Single(group.Children[2].Children);
                Assert.IsType<GeoPoint>(point.Payload);
                Assert.IsType<GeoEdge>(line.Payload);
                Assert.IsType<RegionModel>(face.Payload);
                Assert.True(point.SelectOnly && line.SelectOnly && face.SelectOnly);

                string? shown = null;
                vm.ShowWindow = n => shown = n;
                vm.EditNodeCommand.Execute(point);
                vm.EditNodeCommand.Execute(line);
                vm.EditNodeCommand.Execute(face);
                Assert.Null(shown);

                vm.SelectedNode = line;
                var edge = (GeoEdge)line.Payload!;
                Assert.Equal(new[] { edge.Id }, vm.Drawing.Selection.OrderBy(id => id));
                Assert.Empty(vm.Drawing.SelectedPoints);
                Assert.Empty(vm.Drawing.SelectedRegions);

                vm.SelectedNode = face;
                var region = (RegionModel)face.Payload!;
                Assert.Equal(new[] { region.Id }, vm.Drawing.SelectedRegions.OrderBy(id => id));
                Assert.Empty(vm.Drawing.Selection);

                vm.SelectedNode = point;
                var gp = (GeoPoint)point.Payload!;
                Assert.Equal(new[] { gp.Id }, vm.Drawing.SelectedPoints.OrderBy(id => id));
                Assert.Empty(vm.Drawing.Selection);
                Assert.Empty(vm.Drawing.SelectedRegions);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err?.ToString());
    }

    [Fact]
    public void BoxSelect_Shows_Geometry_Properties()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var vm = ReadyVm();
                var p = vm.Project!;
                p.Materials.Add(new MaterialModel { Id = 7, Name = "soil_default", Type = "ElasticIsotropic" });
                vm.Drawing.AddCoordinateCurves(Geom.Rect(new(0, 0), new(10, 5)), GeomGroups.Default);
                foreach (var e in p.Edges) vm.Drawing.Selection.Add(e.Id);
                vm.Drawing.FacesFromSelection();
                var face = Assert.Single(p.Regions);
                face.MaterialId = 7;

                vm.Drawing.Tool = DrawTool.Select;
                vm.Drawing.SelectionFilter = SelectionFilterKind.Face;
                vm.Drawing.LeftDown(new(-1, -1));
                vm.Drawing.LeftUp(new(11, 6));
                Assert.Contains(vm.Properties, x => x.Name == Loc.Get("Prop.MatId") && (x.Value == "7" || x.Value == "soil_default"));

                vm.Drawing.SelectionFilter = SelectionFilterKind.All;
                vm.Drawing.LeftDown(new(-1, -1));
                vm.Drawing.LeftUp(new(11, 6));
                var summary = Assert.Single(vm.Properties);
                Assert.Equal(Loc.Get("Prop.Pick"), summary.Name);
                Assert.Contains("面", summary.Value);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err?.ToString());
    }

    [Fact]
    public void DrawDialog_AssignsGeomGroup_ToEdgeLayer()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var vm = ReadyVm();
                var g = vm.GeometryTool;
                g.Prepare("line", null);
                g.GeomGroup = "组-X";
                g.X1 = "0"; g.Y1 = "0"; g.X2 = "5"; g.Y2 = "0";
                g.ApplyCommand.Execute(null);
                Assert.Single(vm.Project!.Edges);
                Assert.Equal("组-X", vm.Project.Edges[0].Layer);

                vm.ApplyEditsCommand.Execute(null);
                vm.SideTreeTabIndex = SideTreeLayers.Model;
                var geom = Assert.Single(vm.TreeRoots, r => r.Category == "geom");
                Assert.Contains(geom.Children, c => (string?)c.Payload == "组-X");
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void FreehandDraw_UsesDrawGeomGroup()
    {
        var vm = ReadyVm();
        vm.Drawing.DrawGeomGroup = "组-手绘";
        vm.Drawing.Tool = DrawTool.Line;
        vm.Drawing.Submit("0,0");
        vm.Drawing.Submit("1,0");
        Assert.Single(vm.Project!.Edges);
        Assert.Equal("组-手绘", vm.Project.Edges[0].Layer);
    }

    [Fact]
    public void SideTree_ExpectedRoots_IncludesGeom()
    {
        Assert.Contains("geom", SideTreeLayers.ExpectedRoots(SideTreeLayers.Model));
        Assert.DoesNotContain("region", SideTreeLayers.ExpectedRoots(SideTreeLayers.Model));
        Assert.DoesNotContain("gpoint", SideTreeLayers.ExpectedRoots(SideTreeLayers.Model));
        Assert.DoesNotContain("gedge", SideTreeLayers.ExpectedRoots(SideTreeLayers.Model));
        Assert.True(SideTreeLayers.Show("geom", SideTreeLayers.Model));
        Assert.True(SideTreeLayers.Show("geomgroup", SideTreeLayers.Model));
    }

    [Fact]
    public void Tree_Face_Label_NoLoops_NoMaterial_And_MeshGroup_Not_GeomGroup()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var vm = ReadyVm();
                var p = vm.Project!;
                p.Materials.Add(new MaterialModel { Id = 7, Name = "soil_default", Type = "ElasticIsotropic" });
                vm.Drawing.DrawGeomGroup = GeomGroups.Default;
                vm.Drawing.AddCoordinateCurves(Geom.Rect(new(0, 0), new(10, 5)), GeomGroups.Default);
                foreach (var e in p.Edges) vm.Drawing.Selection.Add(e.Id);
                vm.Drawing.FaceGeomGroup = GeomGroups.Default;
                vm.Drawing.FacesFromSelection();
                var face = Assert.Single(p.Regions);
                face.MaterialId = 7; // 即便误挂材料，树也不显示
                face.GeomType = "loops";
                Assert.Equal(GeomGroups.Default, face.Layer);
                Assert.Null(face.MeshGroup);

                vm.SideTreeTabIndex = SideTreeLayers.Model;
                vm.NotifyMeshGroupsChanged(); // 重建树以反映面标签

                var geom = Assert.Single(vm.TreeRoots, r => r.Category == "geom");
                var group = Assert.Single(geom.Children, c => (string)c.Payload! == GeomGroups.Default);
                var faceNode = Assert.Single(group.Children[2].Children);
                Assert.DoesNotContain("loops", faceNode.Title, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("材料", faceNode.Title);
                Assert.DoesNotContain("mat=", faceNode.Title, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("soil_default", faceNode.Title);
                Assert.Contains($"R{face.Id}", faceNode.Title);
                Assert.Contains(face.Name, faceNode.Title);

                Assert.DoesNotContain(vm.TreeRoots, r => r.Category == "meshgroup");
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err?.ToString());
    }

    [Fact]
    public void Migrate_MeshGroup_GeomName_To_Layer()
    {
        var p = new ProjectData();
        p.Regions.Add(new RegionModel { Id = 1, Name = "f1", MeshGroup = GeomGroups.Default });
        p.Regions.Add(new RegionModel { Id = 2, Name = "f2", MeshGroup = "soil", MeshLc = 0.5 }); // 真网格组保留
        p.Regions.Add(new RegionModel { Id = 3, Name = "f3", MaterialId = 1 });
        p.Materials.Add(new MaterialModel { Id = 1, Name = "clay" });
        Assert.Equal(1, GeomGroups.MigrateFaceLayersFromMeshGroup(p));
        Assert.Equal(GeomGroups.Default, p.Regions[0].Layer);
        Assert.Null(p.Regions[0].MeshGroup);
        Assert.Equal("soil", p.Regions[1].MeshGroup);
        Assert.Equal(1, GeomGroups.MigrateFacePropsFromMaterial(p));
        Assert.Equal(p.FaceProps[0].Id, p.Regions[2].FacePropId);
        Assert.Equal(1L, p.FaceProps[0].MaterialId);
    }
}
