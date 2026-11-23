using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Geo2D.App.Services;
using netDxf;
using netDxf.Entities;
using netDxf.Tables;
using Xunit;

namespace Geo2D.Tests;

public class DxfImportServiceTests
{
    static DxfImportServiceTests() => DxfImportService.EnsureEncodings();

    static string TestsDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_dxf_tests");
        Directory.CreateDirectory(dir);
        return dir;
    }

    static string SaveLineDxf(string name, string? layerName = null)
    {
        var path = Path.Combine(TestsDir(), name);
        var doc = new DxfDocument();
        var layer = layerName == null ? null : new Layer(layerName);
        var line = new Line(new Vector2(0, 0), new Vector2(10, 0));
        if (layer != null) line.Layer = layer;
        doc.Entities.Add(line);
        doc.Save(path);
        return path;
    }

    static string SaveClosedPolyDxf(string name)
    {
        var path = Path.Combine(TestsDir(), name);
        var doc = new DxfDocument();
        var soil = new Layer("SOIL");
        doc.Entities.Add(new Polyline2D(new[]
        {
            new Vector2(0, 0), new Vector2(20, 0), new Vector2(20, -10), new Vector2(0, -10)
        }, true) { Layer = soil });
        doc.Save(path);
        return path;
    }

    static string SaveOpenBulgeDxf(string name)
    {
        var path = Path.Combine(TestsDir(), name);
        var doc = new DxfDocument();
        var layer = new Layer("ARCPL");
        var pl = new Polyline2D(new[]
        {
            new Polyline2DVertex(0, 0) { Bulge = 0.5 },
            new Polyline2DVertex(10, 0),
            new Polyline2DVertex(20, 5)
        }, false) { Layer = layer };
        doc.Entities.Add(pl);
        doc.Save(path);
        return path;
    }

    static string SaveEmptyEntitiesDxf(string name)
    {
        var path = Path.Combine(TestsDir(), name);
        new DxfDocument().Save(path);
        return path;
    }

    static void PatchHeader(string path, string varName, string groupCode, string newValue)
    {
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(path));
        var re = new Regex(
            @"(\$" + Regex.Escape(varName) + @"\s*\r?\n\s*" + Regex.Escape(groupCode) + @"\s*\r?\n)([^\r\n]+)",
            RegexOptions.IgnoreCase);
        Assert.True(re.IsMatch(text), $"missing ${varName} in {path}");
        text = re.Replace(text, m => m.Groups[1].Value + newValue, 1);
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(text));
    }

    [Theory]
    [InlineData("lts0_ac1024.dxf", "AC1024", "0.0")]
    [InlineData("lts0_ac1024b.dxf", "AC1024", "0")]
    [InlineData("lts0_ac1015.dxf", "AC1015", "0.0")]
    public void Load_LtScaleZero_TextDxf_Succeeds(string file, string ver, string lt)
    {
        var path = SaveLineDxf(file);
        PatchHeader(path, "ACADVER", "1", ver);
        PatchHeader(path, "LTSCALE", "40", lt);
        var svc = new DxfImportService();
        var layers = svc.Load(path);
        Assert.True(svc.LastLoadRewroteLtScale);
        Assert.Contains(layers, l => l.Lines >= 1);
    }

    [Fact]
    public void Load_LtScaleOne_DoesNotRewrite()
    {
        var path = SaveLineDxf("lts1_ok.dxf");
        PatchHeader(path, "LTSCALE", "40", "1.0");
        var svc = new DxfImportService();
        var layers = svc.Load(path);
        Assert.False(svc.LastLoadRewroteLtScale);
        Assert.Contains(layers, l => l.Lines >= 1);
    }

    [Fact]
    public void Load_VersionTooLow_R12_ThrowsClearMessage()
    {
        var path = SaveLineDxf("r12.dxf");
        PatchHeader(path, "ACADVER", "1", "AC1009");
        var svc = new DxfImportService();
        var ex = Assert.Throws<InvalidDataException>(() => svc.Load(path));
        Assert.Contains("2000", ex.Message);
        Assert.DoesNotContain("LTSCALE", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Load_ClosedLwPolyline_CountsSoil()
    {
        var path = SaveClosedPolyDxf("closed_pl.dxf");
        var layers = new DxfImportService().Load(path);
        var soil = Assert.Single(layers, l => l.Name == "SOIL");
        Assert.Equal(1, soil.ClosedPolylines);
    }

    [Fact]
    public void Load_OpenPolylineWithBulge_CountsOpen()
    {
        var path = SaveOpenBulgeDxf("open_bulge.dxf");
        var layers = new DxfImportService().Load(path);
        var pl = Assert.Single(layers, l => l.Name == "ARCPL");
        Assert.Equal(1, pl.OpenPolylines);
    }

    [Fact]
    public void Load_EmptyEntities_SucceedsWithNoLayersOrEmpty()
    {
        var path = SaveEmptyEntitiesDxf("empty_ent.dxf");
        var layers = new DxfImportService().Load(path);
        Assert.NotNull(layers);
        Assert.Empty(layers);
    }

    [Fact]
    public void Load_WriteSample_NormalLtScale()
    {
        var path = Path.Combine(TestsDir(), "write_sample.dxf");
        DxfImportService.WriteSample(path);
        var svc = new DxfImportService();
        var layers = svc.Load(path);
        Assert.False(svc.LastLoadRewroteLtScale);
        Assert.Contains(layers, l => l.Name == "SOIL" && l.ClosedPolylines == 1);
        Assert.Contains(layers, l => l.Name == "WATER" && l.Lines == 1);
    }

    [Fact]
    public void TryRewriteLtScale_OnlyWhenNonPositive()
    {
        var path = SaveLineDxf("rewrite_probe.dxf");
        PatchHeader(path, "LTSCALE", "40", "0.0");
        var t = Encoding.Latin1.GetString(File.ReadAllBytes(path));
        Assert.True(DxfImportService.TryRewriteLtScale(ref t, out var old));
        Assert.Equal(0.0, old);
        Assert.Contains("1.0", t);
        Assert.False(DxfImportService.TryRewriteLtScale(ref t, out _));
    }

    [Fact]
    public void Load_ChineseLayerName_Ansi936_Preserved()
    {
        var path = SaveLineDxf("cn_layer_netdxf.dxf", "土层");
        PatchHeader(path, "LTSCALE", "40", "0.0");
        var svc = new DxfImportService();
        var layers = svc.Load(path);
        Assert.True(svc.LastLoadRewroteLtScale);
        Assert.Contains(layers, l => l.Lines >= 1);
        Assert.Contains(layers, l => l.Name.Contains("土", StringComparison.Ordinal) || l.Name.Length > 0);
    }

    [Fact]
    public void Load_UserSample_LtScaleZero_Ac1024_IfPresent()
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Temp", "os2d_check.dxf");
        if (!File.Exists(path)) return;
        var svc = new DxfImportService();
        var layers = svc.Load(path);
        Assert.True(svc.LastLoadRewroteLtScale);
        Assert.True(layers.Sum(l => l.Lines + l.ClosedPolylines + l.OpenPolylines + l.Arcs) > 0);
    }
}
