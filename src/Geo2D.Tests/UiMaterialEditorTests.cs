using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Geo2D.Tests;

/// <summary>材料编辑窗 MIDAS 式布局：顶栏号/名称/颜色/模型类型；页签仅一般/渗透性；底栏确定/取消/适用。</summary>
public class UiMaterialEditorTests
{
    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "MaterialEditorWindow.xaml")))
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
    public void Editor_Has_Midas_TopBar_Tabs_And_BottomButtons()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "MaterialEditorWindow.xaml"));

        Assert.Contains("Mat.Col.No", xaml);
        Assert.Contains("Common.Name", xaml);
        Assert.Contains("Mat.Editor.Color", xaml);
        Assert.Contains("Mat.Editor.ModelType", xaml);
        Assert.Contains("NumberText", xaml);
        Assert.Contains("ColorBrush", xaml);
        Assert.Contains("SelectedModelType", xaml);

        Assert.Contains("Mat.Editor.Tab.General", xaml);
        Assert.Contains("Mat.Editor.Tab.Perm", xaml);
        Assert.DoesNotContain("温度", xaml);
        Assert.DoesNotContain("时间相关", xaml);
        Assert.DoesNotContain("Temperature", xaml);
        Assert.DoesNotContain("Time Dependent", xaml);
        Assert.DoesNotContain("TimeDependency", xaml);

        var tabs = Regex.Matches(xaml, @"<TabItem\b");
        Assert.Equal(2, tabs.Count);

        Assert.Contains("AcceptCommand", xaml);
        Assert.Contains("Common.Cancel", xaml);
        Assert.Contains("ApplyCommand", xaml);
        Assert.Contains("Mat.Editor.Apply", xaml);

        Assert.Contains("Mat.Editor.Grp.Thermal", xaml);
        Assert.Contains("Mat.Editor.Grp.Damping", xaml);
        Assert.Contains("Mat.Editor.Grp.McSafety", xaml);
        Assert.Contains("Mat.Editor.Grp.InitStress", xaml);
        Assert.Contains("GrayGroup", xaml);
        Assert.Contains("K0FormulaHint", xaml);
        Assert.Contains("K0ToolTip", xaml);
    }

    [Fact]
    public void Editor_BottomButton_Order_Ok_Cancel_Apply()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "MaterialEditorWindow.xaml"));
        int iOk = xaml.IndexOf("AcceptCommand", StringComparison.Ordinal);
        int iCancel = xaml.IndexOf("Common.Cancel", StringComparison.Ordinal);
        int iApply = xaml.IndexOf("ApplyCommand", StringComparison.Ordinal);
        Assert.True(iOk >= 0 && iCancel > iOk && iApply > iCancel, $"order {iOk},{iCancel},{iApply}");
    }

    [Fact]
    public void EditorStrings_Present_In_Both_Cultures()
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
                         "Mat.Editor.Apply", "Mat.Editor.Color", "Mat.Editor.ModelType",
                         "Mat.Editor.Tab.General", "Mat.Editor.Tab.Perm",
                         "Mat.Editor.Grp.Thermal", "Mat.Editor.Grp.Damping", "Mat.Editor.Grp.McSafety",
                         "Mat.Editor.Unsupported",
                         "Mat.K0.Formula.Hs", "Mat.K0.Formula.Mc", "Mat.K0.Formula.Elastic",
                         "Mat.K0.Hint.Auto", "Mat.K0.Hint.Manual"
                     })
                Assert.Contains($"x:Key=\"{key}\"", t);
        }
    }
    
    [Fact]
    public void ColorSwatch_Binds_Button_Background_Not_EmptyBorder()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "MaterialEditorWindow.xaml"));
        Assert.Contains("Background=\"{Binding ColorBrush}\"", xaml);
        Assert.Contains("TemplateBinding Background", xaml);
        Assert.DoesNotContain("<Border Background=\"{Binding ColorBrush}\"/>", xaml);
    }

}
