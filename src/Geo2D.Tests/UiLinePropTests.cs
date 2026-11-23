using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Geo2D.Tests;

/// <summary>1D 属性编辑窗 MIDAS 式布局：顶栏号/名称/颜色；页签仅桁架/梁；材料下拉；底栏确定/取消/适用。</summary>
public class UiLinePropTests
{
    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "LinePropWindow.xaml")))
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
    public void Editor_Has_Midas_TopBar_TrussBeamTabs_Material_And_BottomButtons()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "LinePropWindow.xaml"));

        Assert.Contains("Prop.Col.No", xaml);
        Assert.Contains("Common.Name", xaml);
        Assert.Contains("LineProp.Color", xaml);
        Assert.Contains("NumberText", xaml);
        Assert.Contains("ColorBrush", xaml);
        Assert.Contains("Binding Name, UpdateSourceTrigger=PropertyChanged", xaml);

        Assert.Contains("LineProp.Truss", xaml);
        Assert.Contains("LineProp.Beam", xaml);
        var tabs = Regex.Matches(xaml, @"<TabItem\b");
        Assert.Equal(2, tabs.Count);
        Assert.DoesNotContain("Prop1D.Kind.pile", xaml);
        Assert.DoesNotContain("Prop1D.Kind.embtruss", xaml);
        Assert.DoesNotContain("Prop1D.Kind.embbeam", xaml);
        
        

        Assert.Contains("ItemsSource=\"{Binding Materials}\"", xaml);
        Assert.Contains("SelectedItem=\"{Binding TrussMaterial}\"", xaml);
        Assert.Contains("SelectedItem=\"{Binding BeamMaterial}\"", xaml);
        Assert.Contains("Prop1D.Mat", xaml);
        Assert.Contains("Prop1D.Spacing", xaml);
        Assert.Contains("LineProp.Shape", xaml);
        Assert.Contains("LineProp.B", xaml);
        Assert.Contains("LineProp.H", xaml);
        Assert.Contains("LineProp.D", xaml);
        Assert.Contains("TrussPreview", xaml);
        Assert.Contains("Binding TrussD, UpdateSourceTrigger=PropertyChanged", xaml);
        Assert.Contains("Binding TrussDValue, Mode=TwoWay", xaml);
        Assert.Contains("Binding BeamDValue, Mode=TwoWay", xaml);
        Assert.Contains("BeamPreview", xaml);

        Assert.Contains("AcceptCommand", xaml);
        Assert.Contains("Common.Cancel", xaml);
        Assert.Contains("ApplyCommand", xaml);
        Assert.Contains("LineProp.Apply", xaml);
    }

    [Fact]
    public void Editor_BottomButton_Order_Ok_Cancel_Apply()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "LinePropWindow.xaml"));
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
                         "LineProp.Apply", "LineProp.Color", "LineProp.Color.Tip",
                         "LineProp.TitleNew", "LineProp.TitleEdit", "LineProp.Truss", "LineProp.Beam",
                         "Prop1D.Mat", "Prop1D.Spacing", "Prop.Col.No", "Prop.Apply.Done"
                     })
                Assert.Contains($"x:Key=\"{key}\"", t);
        }
    }

    [Fact]
    public void Props_Wire_Apply_And_Materials_List()
    {
        var propsVm = Read(Path.Combine("src", "Geo2D.App", "ViewModels", "MainViewModel.Props.cs"));
        Assert.Contains("LinePropEditorViewModel.Create(Materials.ToList()", propsVm);
        Assert.Contains("ApplyRequested", propsVm);
        Assert.Contains("NotifyAssignedId", propsVm);
        Assert.Contains("ShouldCommit", propsVm);
    }
}