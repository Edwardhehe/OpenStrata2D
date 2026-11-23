using System.IO;
using System.Linq;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>DXF 一键导入：不经图层窗，默认用途直接写入工程。</summary>
public class DxfImportAutoTests
{
    static DxfImportAutoTests() => DxfImportService.EnsureEncodings();

    static string TmpDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "geo2d_dxf_auto_" + Path.GetRandomFileName());
        Directory.CreateDirectory(d);
        return d;
    }

    [Fact]
    public void ImportDxfAuto_Sample_WritesRegionsAndNoLayerDialogNeeded()
    {
        var dir = TmpDir();
        var dxf = Path.Combine(dir, "sample.dxf");
        DxfImportService.WriteSample(dxf);
        var vm = new MainViewModel { Headless = true };
        vm.CreateEmptyProject(dir);
        var regsBefore = vm.Regions.Count;
        vm.ImportDxfAuto(dxf);
        Assert.True(vm.Regions.Count > regsBefore, "soil closed polyline should become region(s)");
        Assert.Contains(vm.DxfLayers, l => l.Name == "SOIL");
        Assert.Contains(vm.DxfLayers, l => l.Name == "WATER");
        Assert.Equal(DxfImportService.RoleSoil, vm.DxfLayers.First(l => l.Name == "SOIL").Role);
        Assert.Equal(DxfImportService.RoleWater, vm.DxfLayers.First(l => l.Name == "WATER").Role);
    }

    [Fact]
    public void ImportDxfAuto_LineSample_WritesEditableCurves()
    {
        var dir = TmpDir();
        var dxf = Path.Combine(dir, "lines.dxf");
        DxfImportService.WriteLineSample(dxf);
        var vm = new MainViewModel { Headless = true };
        vm.CreateEmptyProject(dir);
        // line-sample GEO has closed PL -> default RoleSoil (regions), not RoleLines
        vm.ImportDxfAuto(dxf);
        Assert.True(vm.Regions.Count >= 1 || (vm.Project?.Edges?.Count ?? 0) > 0,
            "should import geometry from line sample");
    }

    [Fact]
    public void ImportDxfAuto_CrossingLine_BreaksAtIntersections()
    {
        var dir = TmpDir();
        var dxf = Path.Combine(dir, "cross.dxf");
        DxfImportService.WriteCrossSample(dxf);
        var vm = new MainViewModel { Headless = true };
        vm.CreateEmptyProject(dir);
        vm.ImportDxfAuto(dxf);

        var p = vm.Project!;
        Assert.Contains(p.Points, q => Math.Abs(q.X) < 1e-6 && Math.Abs(q.Y + 5) < 1e-6);
        Assert.Contains(p.Points, q => Math.Abs(q.X - 20) < 1e-6 && Math.Abs(q.Y + 5) < 1e-6);
        Assert.Equal(3, p.Edges.Count(e => e.Layer == "CUT"));
        var region = Assert.Single(p.Regions);
        Assert.Equal("loops", region.GeomType);
        var loop = Assert.Single(p.Loops, l => l.RegionId == region.Id && l.Role == "outer");
        Assert.Equal(6, GeometryService.ParseEdges(loop.EdgesJson).Count);
    }

    [Fact]
    public void ImportDxfAsLines_CrossingLine_BreaksAtIntersections()
    {
        var dir = TmpDir();
        var dxf = Path.Combine(dir, "cross_lines.dxf");
        DxfImportService.WriteCrossSample(dxf);
        var vm = new MainViewModel { Headless = true };
        vm.CreateEmptyProject(dir);
        vm.ImportDxfAsLines(dxf);

        var p = vm.Project!;
        var hit = Assert.Single(p.Points, q => Math.Abs(q.X) < 1e-6 && Math.Abs(q.Y + 5) < 1e-6);
        // 横线贯穿竖边：交点处四段相接（竖边两段 + 横线两侧）
        Assert.Equal(4, p.Edges.Count(e => e.StartId == hit.Id || e.EndId == hit.Id));
    }

    [Fact]
    public void ImportDxfAsLines_ForcesAllLayersToLines()
    {
        var dir = TmpDir();
        var dxf = Path.Combine(dir, "as_lines.dxf");
        DxfImportService.WriteLineSample(dxf);
        var vm = new MainViewModel { Headless = true };
        vm.CreateEmptyProject(dir);
        var edgesBefore = vm.Project!.Edges.Count;
        vm.ImportDxfAsLines(dxf);
        Assert.True(vm.Project.Edges.Count > edgesBefore);
        Assert.All(vm.DxfLayers, l => Assert.Equal(DxfImportService.RoleLines, l.Role));
    }

    [Fact]
    public void OpenDxfWindow_DoesNotRequireLayerUi()
    {
        var vm = new MainViewModel { Headless = true };
        vm.CreateEmptyProject(TmpDir());
        // should not throw / not open window
        vm.OpenDxfWindowCommand.Execute(null);
    }

    [Fact]
    public void Fixture_OnlyLines_ImportDxfAuto_HasEdges()
    {
        var root = FindRepoRoot();
        var dxf = Path.Combine(root, "docs", "dxf-fixtures", "only_lines.dxf");
        if (!File.Exists(dxf)) return;
        var dir = TmpDir();
        var vm = new MainViewModel { Headless = true };
        vm.CreateEmptyProject(dir);
        var before = vm.Project!.Edges.Count;
        vm.ImportDxfAuto(dxf);
        Assert.True(vm.Project.Edges.Count > before || vm.Regions.Count > 0);
    }

    /// <summary>
    /// 土体图层里除闭合多段线外还有直线/圆弧时，这些实体不能被静默丢弃：
    /// 仍生成面，同时同层非闭合实体导入为可编辑线。
    /// 夹具 open_bulge_arc.dxf = 1 闭合多段线 + 3 直线 + 1 圆弧，同一图层。
    /// </summary>
    [Fact]
    public void Fixture_SoilLayerWithOpenEntities_KeepsLines()
    {
        var root = FindRepoRoot();
        var dxf = Path.Combine(root, "docs", "dxf-fixtures", "open_bulge_arc.dxf");
        if (!File.Exists(dxf)) return;
        var dir = TmpDir();
        var vm = new MainViewModel { Headless = true };
        vm.CreateEmptyProject(dir);
        vm.ImportDxfAuto(dxf);

        Assert.NotEmpty(vm.Regions);                       // 闭合多段线仍生成面
        var dxfEdges = vm.Project!.Edges.Where(e => e.Source == "dxf").ToList();
        // 3 条直线 + 1 段圆弧（圆弧按 ≤90° 分段，至少 1 段）。闭合多段线不应重复成边。
        Assert.True(dxfEdges.Count >= 4, $"dxf edges = {dxfEdges.Count}");
    }

    /// <summary>土体图层上的闭合多段线只生成面，不重复导入为线。</summary>
    [Fact]
    public void Fixture_ClosedPolylineOnly_NoDuplicateEdges()
    {
        var root = FindRepoRoot();
        var dxf = Path.Combine(root, "docs", "dxf-fixtures", "closed_lwpoly.dxf");
        if (!File.Exists(dxf)) return;
        var dir = TmpDir();
        var vm = new MainViewModel { Headless = true };
        vm.CreateEmptyProject(dir);
        vm.ImportDxfAuto(dxf);

        Assert.NotEmpty(vm.Regions);
        // 面自身的环边由拓扑生成（source 为空）；不应再有 source=dxf 的重复线。
        Assert.DoesNotContain(vm.Project!.Edges, e => e.Source == "dxf");
    }

    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "MainWindow.xaml")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("repo root");
    }
}
