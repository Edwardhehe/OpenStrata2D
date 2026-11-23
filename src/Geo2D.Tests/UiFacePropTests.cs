using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace Geo2D.Tests;

/// <summary>2D property editor (plane strain): top No/Name/Color; soil material; coord/angle disabled; OK/Cancel/Apply.</summary>
public class UiFacePropTests
{
    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "FacePropWindow.xaml")))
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
    public void Editor_Has_Midas_TopBar_PlaneStrain_Material_CoordGray_BottomButtons()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "FacePropWindow.xaml"));

        Assert.Contains("Prop.Col.No", xaml);
        Assert.Contains("Common.Name", xaml);
        Assert.Contains("FaceProp.Color", xaml);
        Assert.Contains("NumberText", xaml);
        Assert.Contains("ColorBrush", xaml);
        Assert.Contains("Binding Name, UpdateSourceTrigger=PropertyChanged", xaml);

        Assert.Contains("Prop.Subtype.PlaneStrain", xaml);
        Assert.DoesNotContain("<TabItem", xaml);

        Assert.Contains("ItemsSource=\"{Binding Materials}\"", xaml);
        Assert.Contains("SelectedItem=\"{Binding Material}\"", xaml);
        Assert.Contains("Prop1D.Mat", xaml);

        Assert.Contains("FaceProp.CoordSys", xaml);
        Assert.Contains("CanEditCoordSys", xaml);
        Assert.Contains("CoordSysChoices", xaml);
        Assert.Contains("FaceProp.Angle", xaml);
        Assert.Contains("AngleDeg", xaml);

        Assert.Contains("AcceptCommand", xaml);
        Assert.Contains("Common.Cancel", xaml);
        Assert.Contains("ApplyCommand", xaml);
        Assert.Contains("FaceProp.Apply", xaml);
    }

    [Fact]
    public void Editor_BottomButton_Order_Ok_Cancel_Apply()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "FacePropWindow.xaml"));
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
                         "FaceProp.Apply", "FaceProp.Color", "FaceProp.Color.Tip",
                         "FaceProp.TitleNew", "FaceProp.TitleEdit", "FaceProp.CoordSys",
                         "FaceProp.Coord.Global", "FaceProp.Coord.Angle", "FaceProp.Angle",
                         "FaceProp.Coord.Tip", "Prop.Subtype.PlaneStrain", "Prop.Col.No", "Prop.Apply.Done"
                     })
                Assert.Contains($"x:Key=\"{key}\"", t);
        }
    }

    [Fact]
    public void Props_Wire_Apply_SoilMaterials_And_ShouldCommit()
    {
        var propsVm = Read(Path.Combine("src", "Geo2D.App", "ViewModels", "MainViewModel.Props.cs"));
        Assert.Contains("Materials.Where(SoilMaterial.IsSoil)", propsVm);
        Assert.Contains("ApplyRequested", propsVm);
        Assert.Contains("NotifyAssignedId", propsVm);
        Assert.Contains("FacePropEditorViewModel.ShouldCommit", propsVm);
        Assert.Contains("FaceProp.Apply", propsVm);
        Assert.Contains("CascadeFacePropMaterial", propsVm);
    }

    [Fact]
    public void ViewModel_Marks_CoordSys_NotPersistable()
    {
        var vm = Read(Path.Combine("src", "Geo2D.App", "ViewModels", "FacePropEditorViewModel.cs"));
        Assert.Contains("CanEditCoordSys => false", vm);
        Assert.Contains("CanEditColor => true", vm);

        var models = Read(Path.Combine("src", "Geo2D.App", "Models", "ProjectModels.cs"));
        var start = models.IndexOf("public sealed class FaceProp", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = models.IndexOf("public sealed class", start + 1, StringComparison.Ordinal);
        var faceBlock = models.Substring(start, end - start);
        Assert.Contains("MaterialId", faceBlock);
        Assert.Contains("ColorHex", faceBlock);
        Assert.DoesNotContain("CoordSys", faceBlock);
        Assert.DoesNotContain("Angle", faceBlock);
    }
}
