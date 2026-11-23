using System.Windows.Media;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>树重命名 / 着色模式 / 色块 / 组勾选显隐。</summary>
public class TreeRenameColorVisTests
{
    private static MainViewModel ReadyVm()
    {
        var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
        return vm;
    }

    private static void Sta(Action body)
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void GeomGroups_Rename_Empty_Conflict_Ok()
    {
        var p = new ProjectData();
        var l = new LineEditService();
        l.AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)), "draw", "组A");
        l.AddCurves(p, new[] { new Curve(new(20, 0), new(30, 0)) }, "draw", "组B");
        var (okEmpty, errEmpty, _) = GeomGroups.Rename(p, "组A", "  ");
        Assert.False(okEmpty);
        Assert.Equal("Tree.Rename.Empty", errEmpty);
        var (okClash, errClash, _) = GeomGroups.Rename(p, "组A", "组B");
        Assert.False(okClash);
        Assert.Equal("Tree.Rename.Conflict", errClash);
        var (ok, err, n) = GeomGroups.Rename(p, "组A", "组C");
        Assert.True(ok);
        Assert.Null(err);
        Assert.True(n > 0);
        Assert.Contains("组C", GeomGroups.Names(p));
        Assert.DoesNotContain("组A", GeomGroups.Names(p).Where(x => x != GeomGroups.Default));
    }

    [Fact]
    public void MeshGroup_Rename_Empty_Conflict_And_ColorMeta()
    {
        var (p, _) = RectTwoGroups();
        ColorAssign.MeshGroupColor(p, "soil");
        ColorAssign.MeshGroupColor(p, "rock");
        var hexSoil = p.Meta.First(m => m.Key == "mgcolor:soil").Value;
        var (okEmpty, errEmpty, _) = MeshControlService.RenameGroup(p, "soil", "");
        Assert.False(okEmpty);
        Assert.Equal("Tree.Rename.Empty", errEmpty);
        var (okClash, errClash, _) = MeshControlService.RenameGroup(p, "soil", "rock");
        Assert.False(okClash);
        Assert.Equal("Tree.Rename.Conflict", errClash);
        var (ok, err, n) = MeshControlService.RenameGroup(p, "soil", "soil_renamed");
        Assert.True(ok);
        Assert.Null(err);
        Assert.True(n >= 1);
        Assert.Contains(p.Regions, r => r.MeshGroup == "soil_renamed");
        Assert.DoesNotContain(p.Meta, m => m.Key == "mgcolor:soil");
        Assert.Equal(hexSoil, p.Meta.First(m => m.Key == "mgcolor:soil_renamed").Value);
    }

    [Fact]
    public void ColorAssign_Palette_NotNearBlack_Distinct()
    {
        Assert.True(ColorAssign.Palette.Length >= 8);
        foreach (var c in ColorAssign.Palette)
        {
            double lum = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
            Assert.True(lum > 0.25, $"palette color too dark #{c.R:X2}{c.G:X2}{c.B:X2} lum={lum:F3}");
        }
        var p = new ProjectData();
        p.Materials.Add(new MaterialModel { Id = 1, Name = "m1" });
        p.Materials.Add(new MaterialModel { Id = 2, Name = "m2" });
        ColorAssign.EnsureMaterial(p.Materials[0], p);
        ColorAssign.EnsureMaterial(p.Materials[1], p);
        Assert.False(string.Equals(p.Materials[0].ColorHex, p.Materials[1].ColorHex, StringComparison.OrdinalIgnoreCase));
        var c1 = ColorAssign.MeshGroupColor(p, "g1");
        var c2 = ColorAssign.MeshGroupColor(p, "g2");
        Assert.NotEqual(ColorAssign.ToHex(c1), ColorAssign.ToHex(c2));
    }

    [Fact]
    public void SceneBuilder_GeomLightBlue_And_ColorModes()
    {
        Sta(() =>
        {
            var p = new ProjectData();
            var l = new LineEditService();
            l.AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
            new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
            p.Materials.Add(new MaterialModel { Id = 1, Name = "soil", ColorHex = "#E69F00" });
            p.FaceProps.Add(new FaceProp { Id = 1, Name = "fp1", MaterialId = 1, ColorHex = "#56B4E9" });
            p.Regions[0].MaterialId = 1;
            p.Regions[0].FacePropId = 1;
            p.Regions[0].MeshGroup = "G1";
            var sb = new SceneBuilder();
            var scMat = sb.Build(p, null, null, null, ViewportColorMode.Material);
            var scProp = sb.Build(p, null, null, null, ViewportColorMode.Property);
            var scMg = sb.Build(p, null, null, null, ViewportColorMode.MeshGroup);
            Assert.Equal(SceneBuilder.GeomLightBlue, Color.FromRgb(0x7E, 0xC8, 0xE3));
            // region fill differs by mode (material amber vs prop blue vs mesh auto)
            var fillMat = ColorAssign.RegionFill(p, p.Regions[0], ViewportColorMode.Material);
            var fillProp = ColorAssign.RegionFill(p, p.Regions[0], ViewportColorMode.Property);
            var fillMg = ColorAssign.RegionFill(p, p.Regions[0], ViewportColorMode.MeshGroup);
            Assert.Equal("#E69F00", ColorAssign.ToHex(fillMat));
            Assert.Equal("#56B4E9", ColorAssign.ToHex(fillProp));
            Assert.NotEqual(ColorAssign.ToHex(fillMat), ColorAssign.ToHex(fillMg));
            Assert.NotNull(scMat);
            Assert.NotNull(scProp);
            Assert.NotNull(scMg);
        });
    }

    [Fact]
    public void Tree_Rename_Via_AskRenameText_And_Swatch_Checkbox()
    {
        Sta(() =>
        {
            var vm = ReadyVm();
            var p = vm.Project!;
            vm.Drawing.AddCoordinateCurves(Geom.Rect(new(0, 0), new(10, 5)), "组A");
            foreach (var e in p.Edges) vm.Drawing.Selection.Add(e.Id);
            vm.Drawing.FaceGeomGroup = "组A";
            vm.Drawing.FacesFromSelection();
            p.Regions[0].MeshGroup = "soil";
            p.Materials.Add(new MaterialModel { Id = 1, Name = "m1" });
            p.FaceProps.Add(new FaceProp { Id = 1, Name = "fp1", MaterialId = 1 });
            vm.SideTreeTabIndex = SideTreeLayers.Model;
            typeof(MainViewModel).GetMethod("RebuildTree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(vm, new object?[] { p, null });

            var geom = Assert.Single(vm.TreeRoots, r => r.Category == "geom");
            var gg = Assert.Single(geom.Children, c => c.Category == "geomgroup" && (string)c.Payload! == "组A");
            Assert.True(gg.ShowVisibilityCheck);

            var mats = Assert.Single(vm.TreeRoots, r => r.Category == "material");
            Assert.All(mats.Children, c => Assert.True(c.HasSwatch));
            var propRoot = Assert.Single(vm.TreeRoots, r => r.Category == "prop");
            var fps = Assert.Single(propRoot.Children, r => r.Category == "faceprop");
            Assert.All(fps.Children, c => Assert.True(c.HasSwatch));

            var mgRoot = Assert.Single(vm.TreeRoots, r => r.Category == "meshgroup");
            var mg = Assert.Single(mgRoot.Children, c => (string)c.Payload! == "soil");
            Assert.True(mg.ShowVisibilityCheck);
            Assert.True(mg.HasSwatch);

            // rename geom group
            vm.AskRenameText = (_, cur) => cur == "组A" ? "组Z" : cur;
            vm.RenameGroupFromTreeCommand.Execute(gg);
            Assert.Contains("组Z", GeomGroups.Names(p));

            // rename mesh group
            typeof(MainViewModel).GetMethod("RebuildTree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(vm, new object?[] { p, null });
            mgRoot = Assert.Single(vm.TreeRoots, r => r.Category == "meshgroup");
            mg = Assert.Single(mgRoot.Children, c => (string)c.Payload! == "soil");
            vm.AskRenameText = (_, cur) => cur == "soil" ? "soil2" : cur;
            vm.RenameGroupFromTreeCommand.Execute(mg);
            Assert.Equal("soil2", p.Regions[0].MeshGroup);

            // visibility checkbox hide/show
            typeof(MainViewModel).GetMethod("RebuildTree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(vm, new object?[] { p, null });
            mgRoot = Assert.Single(vm.TreeRoots, r => r.Category == "meshgroup");
            mg = Assert.Single(mgRoot.Children);
            Assert.True(mg.IsVisible);
            mg.IsVisible = false;
            Assert.Contains("soil2", vm.Visibility.HiddenMeshGroups);
            mg.IsVisible = true;
            Assert.DoesNotContain("soil2", vm.Visibility.HiddenMeshGroups);

            // color mode toggles
            Assert.True(vm.ColorByMaterial);
            vm.ColorByProperty = true;
            Assert.Equal(ViewportColorMode.Property, vm.ViewportColorMode);
            vm.ColorByMeshGroup = true;
            Assert.Equal(ViewportColorMode.MeshGroup, vm.ViewportColorMode);
            vm.ColorByMaterial = true;
            Assert.Equal(ViewportColorMode.Material, vm.ViewportColorMode);
        });
    }


    [Fact]
    public void GeomGroup_And_MeshGroup_Checkbox_Independent()
    {
        Sta(() =>
        {
            var vm = ReadyVm();
            var p = vm.Project!;
            vm.Drawing.AddCoordinateCurves(Geom.Rect(new(0, 0), new(10, 5)), "组A");
            foreach (var e in p.Edges) vm.Drawing.Selection.Add(e.Id);
            vm.Drawing.FaceGeomGroup = "组A";
            vm.Drawing.FacesFromSelection();
            Assert.NotEmpty(p.Regions);
            p.Regions[0].MeshGroup = "soil";
            // 假网格：至少让 SceneBuilder 走 mesh 分支
            var mesh = new MeshGeometryData();
            mesh.Nodes[1] = (0, 0, 0);
            mesh.Nodes[2] = (10, 0, 0);
            mesh.Nodes[3] = (10, 5, 0);
            mesh.Elements.Add((1, 2, 3, null));
            mesh.ElementEntities.Add(1);
            mesh.SurfaceRegion[1] = p.Regions[0].Id;
            mesh.Edges.Add((1, 2));
            mesh.Edges.Add((2, 3));
            mesh.Edges.Add((3, 1));
            p.MeshMap.Add(new GeoMeshMap { Dim = 2, GeoId = p.Regions[0].Id, NodeCount = 3, NodeIdsJson = "[1,2,3]" });
            vm.SideTreeTabIndex = SideTreeLayers.Model;
            typeof(MainViewModel).GetMethod("RebuildTree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(vm, new object?[] { p, mesh });

            var geom = Assert.Single(vm.TreeRoots, r => r.Category == "geom");
            var gg = Assert.Single(geom.Children, c => c.Category == "geomgroup" && (string)c.Payload! == "组A");
            var mgRoot = Assert.Single(vm.TreeRoots, r => r.Category == "meshgroup");
            var mg = Assert.Single(mgRoot.Children, c => (string)c.Payload! == "soil");

            // 关几何组：几何边/面隐藏，网格组仍可见且网格可绘
            gg.IsVisible = false;
            Assert.Contains(p.Edges[0].Id, vm.Visibility.HiddenEdges);
            Assert.Contains(p.Regions[0].Id, vm.Visibility.HiddenRegions);
            Assert.DoesNotContain("soil", vm.Visibility.HiddenMeshGroups);
            Assert.False(vm.Visibility.IsRegionVisible(p.Regions[0]));
            Assert.True(vm.Visibility.IsMeshOfRegionVisible(p.Regions[0]));
            var sc1 = new SceneBuilder().Build(p, mesh, null, vm.Visibility);
            Assert.True(sc1.MeshLines.Count > 0, "mesh should still draw when only geom group hidden");
            Assert.True(mg.IsVisible);

            // 开回几何，关网格组：几何可见，网格不绘
            gg.IsVisible = true;
            mg.IsVisible = false;
            Assert.DoesNotContain(p.Regions[0].Id, vm.Visibility.HiddenRegions);
            Assert.Contains("soil", vm.Visibility.HiddenMeshGroups);
            Assert.True(vm.Visibility.IsRegionVisible(p.Regions[0]));
            Assert.False(vm.Visibility.IsMeshOfRegionVisible(p.Regions[0]));
            var sc2 = new SceneBuilder().Build(p, mesh, null, vm.Visibility);
            Assert.Empty(sc2.MeshLines);
            Assert.True(gg.IsVisible);
        });
    }

    private static (ProjectData P, LineEditService L) RectTwoGroups()
    {
        var p = new ProjectData();
        var l = new LineEditService();
        l.AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        l.AddCurve(p, new Curve(new(0, 2.5), new(10, 2.5)));
        new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        Assert.True(p.Regions.Count >= 2);
        p.Regions[0].MeshGroup = "soil";
        p.Regions[1].MeshGroup = "rock";
        return (p, l);
    }
}
