using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Geo2D.Tests;

/// <summary>属性列表窗：列号/名称/类型/子类型；右侧建立(1D/2D)/修改/复制/删除/关闭；无赋给所选/重新编号；无导入类按钮。</summary>
public class UiPropertyListTests
{
    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "PropertyWindow.xaml")))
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
    public void PropertyWindow_Columns_And_Right_Actions_No_Import()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "PropertyWindow.xaml"));
        Assert.Contains("Prop.Col.No", xaml);
        Assert.Contains("Common.Name", xaml);
        Assert.Contains("Common.Type", xaml);
        Assert.Contains("Prop.Col.Subtype", xaml);
        Assert.Contains("Binding=\"{Binding Id}\"", xaml);
        Assert.Contains("Binding=\"{Binding Name}\"", xaml);
        Assert.Contains("Binding=\"{Binding TypeText}\"", xaml);
        Assert.Contains("Binding=\"{Binding SubtypeText}\"", xaml);

        Assert.Contains("Prop.Create", xaml);
        Assert.Contains("Prop.Create1D", xaml);
        Assert.Contains("Prop.Create2D", xaml);
        Assert.Contains("NewLinePropCommand", xaml);
        Assert.Contains("NewFacePropCommand", xaml);
        Assert.Contains("Prop.Edit", xaml);
        Assert.Contains("Draw.Copy", xaml);
        Assert.Contains("CopyPropCommand", xaml);
        Assert.Contains("Common.Delete", xaml);
        Assert.Contains("DeletePropCommand", xaml);
        Assert.Contains("Common.Close", xaml);

        Assert.DoesNotContain("Mat.Import", xaml);
        Assert.DoesNotContain("ImportExcel", xaml);
        Assert.DoesNotContain("ExportExcel", xaml);
        Assert.DoesNotContain("PickAssignPropCommand", xaml);
        Assert.DoesNotContain("Prop.Assign", xaml);
        Assert.DoesNotContain("Prop.Renumber", xaml);
        Assert.DoesNotContain("RenumberPropsCommand", xaml);
        Assert.DoesNotContain("Mat.Database", xaml);
        Assert.Contains("Width=\"420\"", xaml);
        Assert.Contains("MinWidth=\"380\"", xaml);
        Assert.Contains("WindowStartupLocation=\"Manual\"", xaml);
        Assert.DoesNotContain("CenterOwner", xaml);
        Assert.DoesNotContain("Prop.List.Hint", xaml);
        Assert.Contains("Width=\"40\"", xaml);

        int iCreate = xaml.IndexOf("Prop.Create", StringComparison.Ordinal);
        int iGrid = xaml.IndexOf("ItemsSource=\"{Binding PropItems}\"", StringComparison.Ordinal);
        Assert.True(iCreate >= 0 && iGrid > iCreate);
    }

    [Fact]
    public void PropertyWindow_RightPanel_Button_Order()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "PropertyWindow.xaml"));
        var m = Regex.Match(xaml, @"DockPanel\.Dock=""Right""[^>]*>(.*?)</StackPanel>\s*<DockPanel>", RegexOptions.Singleline);
        Assert.True(m.Success, "right StackPanel not found");
        var body = m.Groups[1].Value;
        int i1 = body.IndexOf("Prop.Create}", StringComparison.Ordinal);
        int i2 = body.IndexOf("Prop.Create1D", StringComparison.Ordinal);
        int i3 = body.IndexOf("Prop.Create2D", StringComparison.Ordinal);
        int i4 = body.IndexOf("Prop.Edit", StringComparison.Ordinal);
        int i5 = body.IndexOf("Draw.Copy", StringComparison.Ordinal);
        int i6 = body.IndexOf("Common.Delete", StringComparison.Ordinal);
        int i7 = body.IndexOf("Common.Close", StringComparison.Ordinal);
        Assert.True(i1 >= 0 && i2 > i1 && i3 > i2 && i4 > i3 && i5 > i4 && i6 > i5 && i7 > i6,
            $"order {i1},{i2},{i3},{i4},{i5},{i6},{i7}");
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
                         "Prop.Create", "Prop.Create1D", "Prop.Create2D", "Prop.Edit",
                         "Prop.Copy.Done", "Prop.Col.No", "Prop.Col.Subtype",
                         "Prop.Type.1D", "Prop.Type.2D", "Prop.Subtype.Truss", "Prop.Subtype.Beam",
                         "Prop.Subtype.PlaneStrain", "Prop.List.Hint", "Common.Close", "Draw.Copy",
                         "Common.Delete", "Common.Name", "Common.Type"
                     })
                Assert.Contains($"x:Key=\"{key}\"", t);
        }
    }

    [Fact]
    public void FaceAndLineEditors_Material_Combo_Uses_Materials_Binding()
    {
        var face = Read(Path.Combine("src", "Geo2D.App", "Views", "FacePropWindow.xaml"));
        Assert.Contains("ItemsSource=\"{Binding Materials}\"", face);
        Assert.Contains("SelectedItem=\"{Binding Material}\"", face);

        var line = Read(Path.Combine("src", "Geo2D.App", "Views", "LinePropWindow.xaml"));
        Assert.Contains("ItemsSource=\"{Binding Materials}\"", line);
        Assert.Contains("SelectedItem=\"{Binding TrussMaterial}\"", line);
        Assert.Contains("SelectedItem=\"{Binding BeamMaterial}\"", line);

        var propsVm = Read(Path.Combine("src", "Geo2D.App", "ViewModels", "MainViewModel.Props.cs"));
        Assert.Contains("Materials.Where(SoilMaterial.IsSoil)", propsVm);
        Assert.Contains("LinePropEditorViewModel.Create(Materials.ToList()", propsVm);
    }
}
