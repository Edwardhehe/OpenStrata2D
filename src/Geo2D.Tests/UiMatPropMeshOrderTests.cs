using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Geo2D.Tests;

/// <summary>网格页签 UI 顺序：材料 → 属性 → 尺寸控制 → 划分1D → 划分2D</summary>
public class UiMatPropMeshOrderTests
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

    static string Read(string relative)
    {
        var path = Path.Combine(FindRepoRoot(), relative);
        Assert.True(File.Exists(path), "missing " + path);
        return File.ReadAllText(path);
    }

    [Fact]
    public void MeshTab_ButtonOrder_Is_Material_Property_SizeControl_Mesh1D_Mesh2D()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "MainWindow.xaml"));
        var m = Regex.Match(xaml,
            @"TabItem Header=""\{DynamicResource Tab\.Mesh\}"">(.*?)</TabItem>",
            RegexOptions.Singleline);
        Assert.True(m.Success, "Mesh TabItem not found");
        var body = m.Groups[1].Value;
        Assert.DoesNotContain("Tab.Mesh.DialogHint", body);
        Assert.Contains("OpenMeshDialogCommand", body);
        Assert.DoesNotContain("OpenMeshWindowCommand", body);

        int iMat = body.IndexOf("Rib.Material", StringComparison.Ordinal);
        int iProp = body.IndexOf("Prop.Open", StringComparison.Ordinal);
        int iSize = body.IndexOf("SizeCtrl.Open", StringComparison.Ordinal);
        int i1 = body.IndexOf("Rib.Mesh.1D", StringComparison.Ordinal);
        int i2 = body.IndexOf("Rib.Mesh.2D", StringComparison.Ordinal);
        Assert.True(iMat >= 0 && iProp >= 0 && iSize >= 0 && i1 >= 0 && i2 >= 0,
            $"markers mat={iMat} prop={iProp} size={iSize} 1d={i1} 2d={i2}");
        Assert.True(iMat < iProp && iProp < iSize && iSize < i1 && i1 < i2,
            $"expected Material < Property < SizeControl < 1D < 2D, got {iMat},{iProp},{iSize},{i1},{i2}");
        Assert.Contains("CommandParameter=\"1d\"", body);
        Assert.Contains("CommandParameter=\"2d\"", body);
    }

    [Fact]
    public void FlowStrings_Describe_1D_And_2D_Divide()
    {
        foreach (var file in new[]
                 {
                     Path.Combine("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"),
                     Path.Combine("src", "Geo2D.App", "Resources", "Strings.en-US.xaml"),
                 })
        {
            var t = Read(file);
            Assert.Contains("x:Key=\"Mesh.Gts.Flow2D\"", t);
            Assert.Contains("x:Key=\"Mesh.Gts.Flow1D\"", t);
            Assert.Contains("x:Key=\"Rib.Mesh.1D\"", t);
            Assert.Contains("x:Key=\"Rib.Mesh.2D\"", t);
            Assert.DoesNotContain("x:Key=\"Tab.Mesh.DialogHint\"", t);
            Assert.Contains("x:Key=\"Win.Mesh.1D\"", t);
            Assert.Contains("x:Key=\"Win.Mesh.2D\"", t);
        }
    }
}
