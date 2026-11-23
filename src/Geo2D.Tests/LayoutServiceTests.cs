using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;
using System.IO;
using System.Linq;
using Geo2D.App.ViewModels;

namespace Geo2D.Tests;

public class LayoutServiceTests
{
    [Fact]
    public void UnitDisplay_ReadsMetaOrFallsBack()
    {
        Assert.Equal("长度 m    力 N    应力 Pa    输入 kPa", UnitDisplay.Format(null));
        Assert.Equal("长度 m    力 N    应力 Pa    输入 kPa", UnitDisplay.Format(new ProjectData()));
        var p = new ProjectData { Meta = { new MetaEntry { Key = "units", Value = "SI" } } };
        Assert.Equal("单位 SI    长度 m    力 N    应力 Pa", UnitDisplay.Format(p));
        Assert.Equal(("m", "kN", "kPa"), UnitDisplay.Map("kN-m"));
        Assert.Equal(("m", "N", "Pa"), UnitDisplay.Map("自定义"));
        Assert.Equal("m", UnitDisplay.LengthOf(null));
        Assert.Equal("m", UnitDisplay.LengthOf(new ProjectData()));
        Assert.Equal("m", UnitDisplay.LengthOf(p));
        var pMm = new ProjectData { Meta = { new MetaEntry { Key = "units", Value = "N-mm" } } };
        Assert.Equal("mm", UnitDisplay.LengthOf(pMm));
        var pKnM = new ProjectData { Meta = { new MetaEntry { Key = "units", Value = "kN-m" } } };
        Assert.Equal("m", UnitDisplay.LengthOf(pKnM));
    }

    [Fact]
    public void CoordinateGeometry_BuildsCurves()
    {
        var line = CoordinateGeometryService.Build(new CoordGeomRequest { Kind = CoordGeomKind.Line, X2 = 3, Y2 = 4 });
        Assert.Single(line);
        Assert.Equal(5, line[0].Length, 9);

        var rect = CoordinateGeometryService.Build(new CoordGeomRequest { Kind = CoordGeomKind.Rect, X2 = 2, Y2 = 1 });
        Assert.Equal(4, rect.Count);

        var cir = CoordinateGeometryService.Build(new CoordGeomRequest { Kind = CoordGeomKind.Circle, Radius = 1 });
        Assert.NotEmpty(cir);
        Assert.All(cir, c => Assert.True(c.IsArc));

        var poly = CoordinateGeometryService.Build(new CoordGeomRequest { Kind = CoordGeomKind.Polyline, Polyline = "0,0; 1,0; 1,2" });
        Assert.Equal(2, poly.Count);

        Assert.Throws<ArgumentException>(() => CoordinateGeometryService.Build(new CoordGeomRequest
        { Kind = CoordGeomKind.Arc3P, X2 = 1, X3 = 2 }));
        Assert.Throws<ArgumentException>(() => CoordinateGeometryService.Build(new CoordGeomRequest
        { Kind = CoordGeomKind.Circle, Radius = 0 }));
        var flat = Assert.Throws<ArgumentException>(() => CoordinateGeometryService.Build(new CoordGeomRequest
        { Kind = CoordGeomKind.Rect, X2 = 10 }));
        Assert.Equal(Loc.Get("Err.RectFlat"), flat.Message);
    }

    [Fact]
    public void Strings_ErrRectFlat_PresentInBothLocales()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var zh = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"));
        var en = File.ReadAllText(Path.Combine(dir.FullName, "src", "Geo2D.App", "Resources", "Strings.en-US.xaml"));
        Assert.Contains("x:Key=\"Err.RectFlat\"", zh);
        Assert.Contains("矩形宽高不能为 0，请检查两个角点坐标。", zh);
        Assert.Contains("x:Key=\"Err.RectFlat\"", en);
        Assert.Contains("Rectangle width and height cannot be 0; check the two corner coordinates.", en);
        Assert.DoesNotContain(">Err.RectFlat<", zh);
        Assert.DoesNotContain(">Err.RectFlat<", en);
    }

    [Fact]
    public void SideTreeLayers_ModelAnalysisResults_Partition()
    {
        Assert.True(SideTreeLayers.Show("material", SideTreeLayers.Model));
        Assert.True(SideTreeLayers.Show("mesh", SideTreeLayers.Model));
        Assert.True(SideTreeLayers.Show("coordsys", SideTreeLayers.Model));
        Assert.False(SideTreeLayers.Show("constraint", SideTreeLayers.Model));
        Assert.False(SideTreeLayers.Show("result", SideTreeLayers.Model));

        Assert.True(SideTreeLayers.Show("constraint", SideTreeLayers.Analysis));
        Assert.True(SideTreeLayers.Show("seepage_bc", SideTreeLayers.Analysis));
        Assert.False(SideTreeLayers.Show("seepage_bc", SideTreeLayers.Model));
        Assert.False(SideTreeLayers.Show("seepage_bc", SideTreeLayers.Results));
        Assert.True(SideTreeLayers.Show("load", SideTreeLayers.Analysis));
        Assert.True(SideTreeLayers.Show("stage", SideTreeLayers.Analysis));
        Assert.False(SideTreeLayers.Show("case", SideTreeLayers.Analysis));
        Assert.False(SideTreeLayers.Show("material", SideTreeLayers.Analysis));
        Assert.False(SideTreeLayers.Show("mesh", SideTreeLayers.Analysis));

        Assert.True(SideTreeLayers.Show("result", SideTreeLayers.Results));
        Assert.False(SideTreeLayers.Show("material", SideTreeLayers.Results));
        Assert.False(SideTreeLayers.Show("stage", SideTreeLayers.Results));

        Assert.Contains("coordsys", SideTreeLayers.ExpectedRoots(SideTreeLayers.Model));
        Assert.Contains("stage", SideTreeLayers.ExpectedRoots(SideTreeLayers.Analysis));
        Assert.Contains("result", SideTreeLayers.ExpectedRoots(SideTreeLayers.Results));
    }

    [Fact]
    public void SideTree_Rebuild_FiltersAndPlaceholders()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
                vm.Project.Materials.Add(new MaterialModel { Id = 1, Name = "soil", Type = "MohrCoulomb", E = 1e7 });
                vm.Materials.Add(vm.Project.Materials[0]);
                vm.Project.Stages.Add(new StageModel { Id = 1, Name = "init", Seq = 0 });
                vm.Project.Constraints.Add(new ConstraintModel { Id = 1, Name = "fix", Type = "fixed", Target = "bottom" });
                vm.Constraints.Add(vm.Project.Constraints[0]);
                vm.ApplyEditsCommand.Execute(null);

                vm.SideTreeTabIndex = SideTreeLayers.Model;
                var modelCats = vm.TreeRoots.Select(r => r.Category).ToArray();
                Assert.Contains("coordsys", modelCats);
                Assert.Contains("viewpoint", modelCats);
                Assert.Contains("workplane", modelCats);
                Assert.Contains("material", modelCats);
                Assert.Contains("geom", modelCats);
                Assert.DoesNotContain("constraint", modelCats);
                Assert.DoesNotContain("stage", modelCats);
                Assert.DoesNotContain("result", modelCats);

                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                var analysisCats = vm.TreeRoots.Select(r => r.Category).ToArray();
                Assert.Contains("stage", analysisCats);
                Assert.Contains("constraint", analysisCats);
                Assert.DoesNotContain("material", analysisCats);
                Assert.DoesNotContain("coordsys", analysisCats);

                vm.SideTreeTabIndex = SideTreeLayers.Results;
                Assert.Single(vm.TreeRoots);
                Assert.Equal("result", vm.TreeRoots[0].Category);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void MainWindow_Xaml_HasSideTreeTabsAndLeftProps()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "MainWindow.xaml")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var xaml = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "Views", "MainWindow.xaml"));
        Assert.Contains("SideTreeTabIndex", xaml);
        Assert.Contains("SideTree.Model", xaml);
        Assert.Contains("SideTree.Analysis", xaml);
        Assert.Contains("SideTree.Results", xaml);
        Assert.Contains("ResizeDirection=\"Rows\"", xaml);
        Assert.DoesNotContain("DockPanel Grid.Column=\"4\"", xaml);
        Assert.Contains("ColumnDefinition Width=\"280\"", xaml);
        Assert.DoesNotContain("Width=\"260\" MinWidth=\"180\"", xaml);
        Assert.Contains("Binding Properties", xaml);
    }

}
