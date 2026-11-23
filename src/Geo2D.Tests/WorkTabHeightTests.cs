using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 顶部 WorkTab（Geometry/Mesh/Boundary/Analysis/Results）切换时工具区高度须固定，避免界面跳动。
/// </summary>
public class WorkTabHeightTests
{
    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "MainWindow.xaml")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Geo2D repo root not found from " + AppContext.BaseDirectory);
    }

    static string ReadMainWindow()
    {
        var path = Path.Combine(FindRepoRoot(), "src", "Geo2D.App", "Views", "MainWindow.xaml");
        Assert.True(File.Exists(path), "missing " + path);
        return File.ReadAllText(path);
    }

    static string WorkTabSection(string xaml)
    {
        var start = xaml.IndexOf("<TabControl DockPanel.Dock=\"Top\"", StringComparison.Ordinal);
        var end = xaml.IndexOf("</TabControl>", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        return xaml.Substring(start, end - start + "</TabControl>".Length);
    }

    [Fact]
    public void MainWindow_WorkTabControl_HasFixedHeight()
    {
        var tab = WorkTabSection(ReadMainWindow());
        Assert.Contains("Height=\"88\"", tab);
        Assert.Contains("MinHeight=\"88\"", tab);
        Assert.Contains("MaxHeight=\"88\"", tab);
    }

    [Fact]
    public void MainWindow_EachWorkTab_ContentBorder_SameHeight()
    {
        var tab = WorkTabSection(ReadMainWindow());
        foreach (var key in new[] { "Tab.Geom", "Tab.Mesh", "Tab.Boundary", "Tab.Analysis", "Tab.Result" })
            Assert.Contains($"Header=\"{{DynamicResource {key}}}\"", tab);
        Assert.DoesNotContain("Tab.Quick", tab);

        var borders = Regex.Matches(tab, @"<Border Height=""(\d+)""");
        Assert.True(borders.Count >= 5, "expected >=5 fixed-height content borders, got " + borders.Count);
        var heights = borders.Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.True(heights.Count == 1, "content Border heights must be identical, got " + string.Join(",", heights));
        Assert.Equal("58", heights[0]);
    }

    [Fact]
    public void MainWindow_GeometryTab_NoWorkflowHintInRibbon()
    {
        var tab = WorkTabSection(ReadMainWindow());
        Assert.DoesNotContain("GeomWorkflowText", tab);
        Assert.DoesNotContain("DialogHint", tab);
    }
    [Fact]
    public void MainWindow_NoQuickModelingTab()
    {
        var xaml = ReadMainWindow();
        var tab = WorkTabSection(xaml);
        Assert.DoesNotContain("Tab.Quick", tab);
        Assert.DoesNotContain("Tab.Tools", tab);
        Assert.DoesNotContain("Rib.DxfLayers", tab);
        Assert.DoesNotContain("OpenDxfWindowCommand", tab);
        // 导入 DXF 仅文件菜单，不在 Ribbon
        Assert.DoesNotContain("Rib.ImportDxf", tab);
        Assert.Contains("Menu.File.ImportDxf", xaml);
        Assert.Contains("ImportDxfCommand", xaml);
        // 全图在几何页
        Assert.Contains("Toolbar.ZoomExtents", tab);
        Assert.Contains("ZoomExtentsCommand", tab);
    }

    [Fact]
    public void MainWindow_ToolsTab_Removed()
    {
        var tab = WorkTabSection(ReadMainWindow());
        Assert.DoesNotContain("Tab.Tools", tab);
        Assert.DoesNotContain("Tab.Tools.SnapHint", tab);
        Assert.DoesNotContain("Rib.DxfLayers", tab);
    }


}
