using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Geo2D.Tests;

/// <summary>材料列表窗：左表号/名称/类型；右侧仅保留建立(下拉)/修改/复制/删除（无赋给所选面）；无导入/Excel/重编号/数据库/关闭按钮。</summary>
public class UiMaterialListTests
{
    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "MaterialWindow.xaml")))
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
    public void MaterialWindow_Has_Crud_Only_No_Import_Export()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "MaterialWindow.xaml"));
        Assert.Contains("Mat.Create", xaml);
        Assert.Contains("Mat.AddElastic", xaml);
        Assert.Contains("Mat.AddMc", xaml);
        Assert.Contains("Mat.AddHs", xaml);
        Assert.DoesNotContain("Mat.AddDp", xaml);
        Assert.Contains("AddElasticMaterialCommand", xaml);
        Assert.Contains("AddMcMaterialCommand", xaml);
        Assert.DoesNotContain("AddDpMaterialCommand", xaml);
        Assert.Contains("AddHsMaterialCommand", xaml);
        Assert.Contains("Prop.Edit", xaml);
        Assert.Contains("EditSelectedMaterialCommand", xaml);
        Assert.Contains("Draw.Copy", xaml);
        Assert.Contains("CopyMaterialCommand", xaml);
        Assert.Contains("Common.Delete", xaml);
        Assert.Contains("DeleteMaterialCommand", xaml);

        Assert.DoesNotContain("Mat.Import", xaml);
        Assert.DoesNotContain("Mat.ImportExcel", xaml);
        Assert.DoesNotContain("Mat.ExportExcel", xaml);
        Assert.DoesNotContain("Mat.Renumber", xaml);
        Assert.DoesNotContain("Mat.Database", xaml);
        Assert.DoesNotContain("Common.Close", xaml);
        Assert.DoesNotContain("PickAssignMaterialCommand", xaml); // GTS：材料不直接赋面，经属性挂网格组

        Assert.Contains("Mat.Col.No", xaml);
        Assert.Contains("Common.Name", xaml);
        Assert.Contains("Common.Type", xaml);
        Assert.Contains("Binding=\"{Binding Id}\"", xaml);
        Assert.Contains("Binding=\"{Binding Name}\"", xaml);
        Assert.Contains("Binding=\"{Binding Type}\"", xaml);
        Assert.Contains("Width=\"420\"", xaml);
        Assert.Contains("MinWidth=\"380\"", xaml);
        Assert.DoesNotContain("Mat.List.Hint", xaml);
        Assert.Contains("Width=\"40\"", xaml);

        int iCreate = xaml.IndexOf("Mat.Create", StringComparison.Ordinal);
        int iGrid = xaml.IndexOf("ItemsSource=\"{Binding Materials}\"", StringComparison.Ordinal);
        Assert.True(iCreate >= 0 && iGrid > iCreate);
    }

    [Fact]
    public void MaterialWindow_RightPanel_Button_Order()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "MaterialWindow.xaml"));
        var m = Regex.Match(xaml, @"DockPanel\.Dock=""Right""[^>]*>(.*?)</StackPanel>\s*<DockPanel>", RegexOptions.Singleline);
        Assert.True(m.Success, "right StackPanel not found");
        var body = m.Groups[1].Value;
        int i1 = body.IndexOf("Mat.Create}", StringComparison.Ordinal);
        int i2 = body.IndexOf("Mat.AddElastic", StringComparison.Ordinal);
        int iMc = body.IndexOf("Mat.AddMc", StringComparison.Ordinal);
        int i4 = body.IndexOf("Mat.AddHs", StringComparison.Ordinal);
        int i5 = body.IndexOf("Prop.Edit", StringComparison.Ordinal);
        int i6 = body.IndexOf("Draw.Copy", StringComparison.Ordinal);
        int i7 = body.IndexOf("Common.Delete", StringComparison.Ordinal);
        Assert.True(i1 >= 0 && i2 > i1 && iMc > i2 && i4 > iMc && i5 > i4 && i6 > i5 && i7 > i6,
            $"order {i1},{i2},{iMc},{i4},{i5},{i6},{i7}");
        Assert.DoesNotContain("Common.Close", body);
        Assert.DoesNotContain("Mat.Import", body);
    }

    [Fact]
    public void ListStrings_Present_In_Both_Cultures()
    {
        foreach (var file in new[]
                 {
                     Path.Combine("src", "Geo2D.App", "Resources", "Strings.zh-CN.xaml"),
                     Path.Combine("src", "Geo2D.App", "Resources", "Strings.en-US.xaml"),
                 })
        {
            var t = Read(file);
            foreach (var key in new[]
                     {
                         "Mat.Create", "Mat.Copy.Done", "Mat.Col.No", "Mat.List.Hint",
                         "Mat.AddElastic", "Mat.AddMc", "Mat.AddHs", "Mat.RemovedDp",
                         "Prop.Edit", "Draw.Copy", "Common.Delete", "Common.Name", "Common.Type"
                     })
                Assert.Contains($"x:Key=\"{key}\"", t);
        }
    }
}