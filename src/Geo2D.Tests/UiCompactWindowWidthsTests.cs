using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 小窗宽度约定（MIDAS GTS 紧凑弹窗）：
/// - 参数/生成类：Width 约 360–480，MinWidth 略小；
/// - 材料列表：约 380–440；属性列表：约 480–520；
/// - 分析求解是工况列表，Width 640、MinWidth 520，不封顶；
/// - 工作台 Geometry/Struct/Stage：约 900–960；MainWindow 不收。
/// </summary>
public class UiCompactWindowWidthsTests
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

    static string WindowHead(string fileName)
    {
        var path = Path.Combine(FindRepoRoot(), "src", "Geo2D.App", "Views", fileName);
        Assert.True(File.Exists(path), path);
        var t = File.ReadAllText(path);
        return t.Substring(0, Math.Min(900, t.Length));
    }

    static int? AttrInt(string head, string name)
    {
        // Width must not match MinWidth/MaxWidth
        var pattern = name == "Width"
            ? @"(?<![A-Za-z])Width=""(\d+)"""
            : $@"{name}=""(\d+)""";
        var m = Regex.Match(head, pattern);
        return m.Success ? int.Parse(m.Groups[1].Value) : null;
    }

    [Fact]
    public void Param_Dialogs_Width_Within_360_480()
    {
        var expect = new Dictionary<string, (int wLo, int wHi, int? minLo, int? minHi)>
        {
            ["BoundaryWindow.xaml"] = (360, 480, 320, 420),
            ["LoadWindow.xaml"] = (360, 480, 320, 420),
            ["MeshWindow.xaml"] = (400, 440, 360, 400),
            ["SizeControlWindow.xaml"] = (360, 480, 320, 420),
            ["MaterialEditorWindow.xaml"] = (360, 480, 320, 420),
            ["FacePropWindow.xaml"] = (360, 480, 300, 400),
            ["LinePropWindow.xaml"] = (500, 500, 440, 440),
            ["SectionEditorWindow.xaml"] = (360, 480, 320, 420),
            ["PostWindow.xaml"] = (360, 480, 320, 420),
            ["NewProjectWindow.xaml"] = (360, 480, 320, 420),
            ["AboutWindow.xaml"] = (400, 440, 380, 420),
            ["DrawGeomWindow.xaml"] = (300, 400, 260, 360),
            ["FaceWindow.xaml"] = (300, 400, 260, 360),
            ["SplitFaceWindow.xaml"] = (300, 400, 260, 360),
        };
        foreach (var (file, (wLo, wHi, minLo, minHi)) in expect)
        {
            var head = WindowHead(file);
            var w = AttrInt(head, "Width");
            Assert.True(w.HasValue, file + " missing Width");
            Assert.InRange(w!.Value, wLo, wHi);
            if (minLo.HasValue)
            {
                var mw = AttrInt(head, "MinWidth");
                Assert.True(mw.HasValue, file + " missing MinWidth");
                Assert.InRange(mw!.Value, minLo.Value, minHi!.Value);
                Assert.True(mw.Value <= w.Value, file + " MinWidth must be <= Width");
            }
        }
    }

    [Fact]
    public void List_Dialogs_Width_Material_And_Property_Compact()
    {
        foreach (var file in new[] { "MaterialWindow.xaml", "PropertyWindow.xaml" })
        {
            var w = AttrInt(WindowHead(file), "Width");
            Assert.True(w.HasValue, file + " missing Width");
            Assert.InRange(w!.Value, 380, 440);
            var mw = AttrInt(WindowHead(file), "MinWidth");
            Assert.True(mw.HasValue, file + " missing MinWidth");
            Assert.InRange(mw!.Value, 340, 400);
            Assert.True(mw.Value <= w.Value, file + " MinWidth must be <= Width");
        }
    }

    [Fact]
    public void Workbench_Windows_Width_Around_900()
    {
        var expect = new Dictionary<string, (int lo, int hi)>
        {
            ["StageWindow.xaml"] = (800, 960),
        };
        foreach (var (file, (lo, hi)) in expect)
        {
            var w = AttrInt(WindowHead(file), "Width");
            Assert.True(w.HasValue, file + " missing Width");
            Assert.InRange(w!.Value, lo, hi);
        }
    }

    [Fact]
    public void MainWindow_Not_Shrunk()
    {
        var w = AttrInt(WindowHead("MainWindow.xaml"), "Width");
        Assert.True(w.HasValue);
        Assert.True(w!.Value >= 1200, "MainWindow should stay wide");
    }

    [Fact]
    public void MeshWindow_1D_Compact_Width_Like_MatProp()
    {
        var head = WindowHead("MeshWindow.xaml");
        var w = AttrInt(head, "Width");
        var mw = AttrInt(head, "MinWidth");
        Assert.Equal(420, w);
        Assert.Equal(380, mw);
        var full = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "Geo2D.App", "Views", "MeshWindow.xaml"));
        Assert.DoesNotContain("GapHint", full);
        Assert.Contains("{Binding Hint}", full);
        Assert.Contains("ColumnDefinition Width=\"78\"", full);
    }

    [Fact]
    public void MeshWindow_Has_No_Primary_DataGrid()
    {
        var path = Path.Combine(FindRepoRoot(), "src", "Geo2D.App", "Views", "MeshWindow.xaml");
        var t = File.ReadAllText(path);
        Assert.DoesNotContain("DataGrid", t);
        Assert.Contains("SizeToContent=\"Height\"", t);
    }

    [Fact]
    public void MaxWidth_Caps_Compact_Dialogs()
    {
        var expect = new Dictionary<string, int>
        {
            ["MaterialWindow.xaml"] = 480,
            ["PropertyWindow.xaml"] = 480,
            ["BoundaryWindow.xaml"] = 440,
            ["LoadWindow.xaml"] = 440,
            ["MeshWindow.xaml"] = 440,
        };
        foreach (var (file, max) in expect)
        {
            var head = WindowHead(file);
            var mw = AttrInt(head, "MaxWidth");
            Assert.True(mw.HasValue, file + " missing MaxWidth");
            Assert.Equal(max, mw!.Value);
        }
    }

    /// <summary>分析求解列出已建工况，列宽需要比参数小窗更宽，并且允许用户再拉宽。</summary>
    [Fact]
    public void AnalysisWindow_Is_Case_List()
    {
        var head = WindowHead("AnalysisWindow.xaml");
        Assert.Equal(640, AttrInt(head, "Width"));
        Assert.Equal(520, AttrInt(head, "MinWidth"));
        Assert.Null(AttrInt(head, "MaxWidth"));
        var path = Path.Combine(FindRepoRoot(), "src", "Geo2D.App", "Views", "AnalysisWindow.xaml");
        var t = File.ReadAllText(path);
        Assert.Contains("SolveCheckedCommand", t);
        Assert.Contains("Solve.Col.Name", t);
        Assert.Contains("Solve.SelectAll", t);
        Assert.DoesNotContain("SolutionTypeChoice", t);
    }

    [Fact]
    public void MainWindow_CompactTools_Do_Not_Restore_Size()
    {
        var cs = File.ReadAllText(Path.Combine(FindRepoRoot(), "src", "Geo2D.App", "Views", "MainWindow.xaml.cs"));
        Assert.Contains("IsCompactTool", cs);
        Assert.Contains("if (!IsCompactTool(name))", cs);
        Assert.Contains("or \"material\" or \"mesh\"", cs);
    }
}

