using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using System.Windows.Media;
using Xunit;

namespace Geo2D.Tests;

public class MaterialDialogTests
{
    [Fact]
    public void MaterialEditorWindow_Xaml_DoesNotShowElementFamily()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var xaml = Path.Combine(root, "Geo2D.App", "Views", "MaterialEditorWindow.xaml");
        Assert.True(File.Exists(xaml), xaml);
        var text = File.ReadAllText(xaml);
        Assert.DoesNotContain("ElementFamily", text);
        Assert.DoesNotContain("Mat.Family", text);
        Assert.DoesNotContain("Families", text);
    }

    [Fact]
    public void ElasticDialog_HasNameModulusPoissonUnitWeight_AndOtherModelFields()
    {
        var vm = MaterialEditorViewModel.Create(plastic: false, ordinal: 2);
        Assert.False(vm.IsPlastic);
        Assert.Equal("新增弹性材料", vm.Title);
        Assert.Equal("elastic_2", vm.Name);
        Assert.Equal("30000", vm.Modulus);
        Assert.Equal("0.3", vm.Poisson);
        Assert.Equal("1800", vm.UnitWeight);
        // 弹性自动 K0 = ν/(1−ν)；未手改
        Assert.Equal("K0", vm.K0Label);
        Assert.True(double.TryParse(vm.K0, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var k0e));
        Assert.InRange(k0e, 0.42857, 0.42858); // 0.3/0.7
        Assert.Equal("quad", vm.ElementFamily);
        Assert.Equal("", vm.Cohesion);
        Assert.True(vm.Validate(out _));
    }

    [Fact]
    public void McDialog_HasStrengthAndK0()
    {
        var vm = MaterialEditorViewModel.Create(plastic: true, ordinal: 1);
        Assert.True(vm.IsPlastic);
        Assert.Equal("新增摩尔库伦材料", vm.Title);
        Assert.Equal(MaterialEditorViewModel.MohrType, vm.SelectedModelType.TypeKey);
        Assert.Equal("mc_1", vm.Name);
        Assert.Equal("20", vm.Cohesion);
        Assert.Equal("30", vm.Friction);
        Assert.Equal("0", vm.Dilation);
        // MC 自动 K0 = Jaky(30°) = 0.5
        Assert.Equal("0.5", vm.K0);
        Assert.Equal("K0", vm.K0Label);
        vm.K0 = "0.5";
        Assert.True(vm.Validate(out _));
    }

    [Fact]
    public void ModelTypes_DoNotIncludeDruckerPrager()
    {
        var vm = MaterialEditorViewModel.Create(plastic: true, ordinal: 1);
        Assert.DoesNotContain(vm.ModelTypes, t => t.TypeKey.Contains("Drucker", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(3, vm.ModelTypes.Count);
        Assert.Throws<InvalidOperationException>(() =>
            MaterialEditorViewModel.Create("DruckerPrager", 1));
    }

    [Fact]
    public void McDialog_Create_WritesMohrCoulomb()
    {
        var vm = MaterialEditorViewModel.Create(MaterialEditorViewModel.MohrType, ordinal: 3);
        Assert.Equal("新增摩尔库伦材料", vm.Title);
        var m = new MaterialModel { Id = 10 };
        Assert.True(vm.TryWrite(m));
        Assert.Equal(MaterialEditorViewModel.MohrType, m.Type);
        Assert.Equal(20e3, m.C);
    }

    [Fact]
    public void Accept_WritesElastic_CancelDoesNot()
    {
        var vm = MaterialEditorViewModel.Create(plastic: false, ordinal: 1);
        vm.Name = "填土";
        vm.Modulus = "40000";
        vm.Poisson = "0.25";
        vm.UnitWeight = "1900";
        vm.K0 = "0.6";
        vm.Notes = "上层";
        var target = new MaterialModel { Id = 3, Name = "old", C = 1, Phi = 2, Psi = 3 };

        Assert.False(MaterialEditorViewModel.ShouldCommit(false, vm));
        Assert.False(MaterialEditorViewModel.ShouldCommit(null, vm));
        Assert.Equal("old", target.Name);

        vm.AcceptCommand.Execute(null);
        Assert.True(MaterialEditorViewModel.ShouldCommit(true, vm));
        Assert.True(vm.TryWrite(target));
        Assert.Equal(3, target.Id);
        Assert.Equal("填土", target.Name);
        Assert.Equal(MaterialEditorViewModel.ElasticType, target.Type);
        Assert.Equal(4e7, target.E);
        Assert.Equal(0.25, target.Nu);
        Assert.Equal(1900, target.Rho);
        Assert.Equal(0.6, target.K0);
        Assert.Equal("上层", target.Notes);
        Assert.Equal(1, target.C);
        Assert.Equal(2, target.Phi);
        Assert.Equal(3, target.Psi);
    }

    [Fact]
    public void Edit_DruckerPrager_Throws_And_DoesNotMutate()
    {
        var src = new MaterialModel
        {
            Id = 8, Name = "soil", Type = "DruckerPrager",
            E = 30e6, Nu = 0.3, Rho = 1800, C = 10e3, Phi = 30, Psi = 0, K0 = 0.55,
            ElementFamily = "tri", Notes = "n"
        };
        var ex = Assert.Throws<InvalidOperationException>(() => MaterialEditorViewModel.Edit(src));
        Assert.Contains("已移除", ex.Message);
        Assert.Equal("DruckerPrager", src.Type);
        Assert.Equal(10e3, src.C);
        Assert.Equal(30, src.Phi);
    }

    [Fact]
    public void RejectsBadPoissonFrictionAndDilation()
    {
        var elastic = MaterialEditorViewModel.Create(false, 1);
        elastic.Poisson = "0.5";
        Assert.False(elastic.Validate(out var e1));
        Assert.Contains("ν", e1);

        var mc = MaterialEditorViewModel.Create(true, 1);
        mc.Friction = "90";
        Assert.False(mc.Validate(out var e2));
        Assert.Contains("φ", e2);

        mc.Friction = "20";
        mc.Dilation = "21";
        Assert.False(mc.Validate(out var e3));
        Assert.Contains("ψ", e3);
    }

    [Fact]
    public void Apply_DoesNotClose_ButRaisesEvent()
    {
        var vm = MaterialEditorViewModel.Create(plastic: false, ordinal: 1);
        vm.Name = "填土";
        var raised = 0;
        vm.ApplyRequested += () => raised++;
        var closed = 0;
        vm.CloseRequested += _ => closed++;
        vm.ApplyCommand.Execute(null);
        Assert.Equal(1, raised);
        Assert.Equal(0, closed);
        Assert.False(vm.Accepted);
        Assert.True(vm.Validate(out _));
    }

    [Fact]
    public void TopBar_Number_Color_ModelTypes_And_GrayFlags()
    {
        var created = MaterialEditorViewModel.Create(false, 3);
        Assert.Equal("", created.NumberText);
        Assert.True(created.CanEditColor);
        Assert.False(created.CanEditThermal);
        Assert.False(created.CanEditDamping);
        Assert.False(created.CanEditMcSafety);
        Assert.False(created.CanEditAnisoPerm);
        Assert.Equal(3, created.ModelTypes.Count);
        Assert.Contains(created.ModelTypes, t => t.TypeKey == MaterialEditorViewModel.MohrType);
        Assert.DoesNotContain(created.ModelTypes, t => t.TypeKey.Contains("Drucker", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(MaterialEditorViewModel.ElasticType, created.SelectedModelType.TypeKey);

        var src = new MaterialModel
        {
            Id = 7, Name = "soil", Type = "MohrCoulomb",
            E = 30e6, Nu = 0.3, Rho = 1800, C = 10e3, Phi = 30, Psi = 0
        };
        var edit = MaterialEditorViewModel.Edit(src, colorIndex: 1);
        Assert.Equal("7", edit.NumberText);
        Assert.Equal(MaterialEditorViewModel.MohrType, edit.SelectedModelType.TypeKey);
        Assert.True(edit.IsPlastic);
        Assert.False(edit.IsHs);
        Assert.True(edit.CanEditColor); // 新建与编辑均可改色
        Assert.Equal(ColorAssign.ToHex(ColorAssign.ByIndex(1)), edit.ColorHex);
        Assert.Equal(ColorAssign.ByIndex(1), edit.ColorBrush.Color);
    }

    [Fact]
    public void Create_AllTypes_ColorBrush_Matches_Palette_NotGray()
    {
        var elastic = MaterialEditorViewModel.Create(false, 1);
        var mc = MaterialEditorViewModel.Create(true, 2);
        var hs = MaterialEditorViewModel.CreateHs(3);
        foreach (var vm in new[] { elastic, mc, hs })
        {
            Assert.False(string.IsNullOrWhiteSpace(vm.ColorHex));
            Assert.NotEqual(Colors.Gray, vm.ColorBrush.Color);
            Assert.NotEqual(Colors.LightGray, vm.ColorBrush.Color);
        }
        Assert.Equal(ColorAssign.ToHex(ColorAssign.ByIndex(0)), elastic.ColorHex);
        Assert.Equal(ColorAssign.ToHex(ColorAssign.ByIndex(1)), mc.ColorHex);
        Assert.Equal(ColorAssign.ToHex(ColorAssign.ByIndex(2)), hs.ColorHex);
        Assert.Equal(ColorAssign.ByIndex(0), elastic.ColorBrush.Color);
    }

    [Fact]
    public void Edit_Uses_Material_ColorHex_On_Brush()
    {
        var src = new MaterialModel
        {
            Id = 3, Name = "clay", Type = MaterialEditorViewModel.ElasticType,
            E = 30e6, Nu = 0.3, Rho = 1800, ColorHex = "#FF6E40"
        };
        var edit = MaterialEditorViewModel.Edit(src, colorIndex: 0);
        Assert.Equal("#FF6E40", edit.ColorHex);
        Assert.Equal(ColorAssign.ParseHex("#FF6E40", Colors.Gray), edit.ColorBrush.Color);

        var blank = new MaterialModel
        {
            Id = 4, Name = "sand", Type = MaterialEditorViewModel.HardeningType,
            E = 90e6, Nu = 0.2, Rho = 1800, ColorHex = ""
        };
        var editHs = MaterialEditorViewModel.Edit(blank, colorIndex: 4);
        Assert.Equal(ColorAssign.ToHex(ColorAssign.ByIndex(4)), editHs.ColorHex);
        Assert.Equal(ColorAssign.ByIndex(4), editHs.ColorBrush.Color);
    }

    [Fact]
    public void CycleColor_Updates_Brush_And_Writes_Back()
    {
        var vm = MaterialEditorViewModel.Create(false, 1);
        var first = vm.ColorHex;
        Assert.True(vm.CycleColorCommand.CanExecute(null));
        vm.CycleColorCommand.Execute(null);
        Assert.NotEqual(first, vm.ColorHex);
        Assert.Equal(ColorAssign.ToHex(ColorAssign.ByIndex(1)), vm.ColorHex);
        var m = new MaterialModel();
        Assert.True(vm.TryWrite(m));
        Assert.Equal(vm.ColorHex, m.ColorHex);
    }

    [Fact]
    public void ModelType_Switch_ToHs_EnablesHsFlags()
    {
        var vm = MaterialEditorViewModel.Create(false, 1);
        Assert.False(vm.IsHs);
        var hs = vm.ModelTypes.First(t => t.TypeKey == MaterialEditorViewModel.HardeningType);
        vm.SelectedModelType = hs;
        Assert.True(vm.IsHs);
        Assert.True(vm.IsPlastic);
        Assert.False(string.IsNullOrWhiteSpace(vm.E50));
    }

    [Fact]
    public void K0_AutoFollow_ElasticAndMc()
    {
        var el = MaterialEditorViewModel.Create(false, 1);
        Assert.Equal("K0", el.K0Label);
        el.Poisson = "0.2";
        Assert.Equal("0.25", el.K0);
        el.K0 = "0.33";
        el.Poisson = "0.3";
        Assert.Equal("0.33", el.K0);
        el.K0 = "";
        Assert.InRange(double.Parse(el.K0, System.Globalization.CultureInfo.InvariantCulture), 0.42857, 0.42858);

        var mc = MaterialEditorViewModel.Create(true, 1);
        Assert.Equal("0.5", mc.K0);
        mc.Friction = "25";
        Assert.Equal(
            HardeningSoilProps.JakyK0nc(25).ToString("0.########", System.Globalization.CultureInfo.InvariantCulture),
            mc.K0);
        mc.K0 = "0.4";
        mc.Friction = "30";
        Assert.Equal("0.4", mc.K0);
    }

    [Fact]
    public void K0FormulaHint_VisibleByMaterialType_AndManual()
    {
        var el = MaterialEditorViewModel.Create(false, 1);
        Assert.Contains("ν/(1−ν)", el.K0FormulaHint);
        Assert.DoesNotContain("已手改", el.K0FormulaHint);
        Assert.DoesNotContain("Manually overridden", el.K0FormulaHint);
        el.K0 = "0.33";
        Assert.Contains("ν/(1−ν)", el.K0FormulaHint);
        Assert.True(
            el.K0FormulaHint.Contains("已手改") || el.K0FormulaHint.Contains("Manually overridden"),
            el.K0FormulaHint);

        var mc = MaterialEditorViewModel.Create(true, 1);
        Assert.Contains("1−sinφ", mc.K0FormulaHint);
        Assert.Contains("Jaky", mc.K0FormulaHint);
        Assert.DoesNotContain("已手改", mc.K0FormulaHint);
        mc.K0 = "0.4";
        Assert.Contains("1−sinφ", mc.K0FormulaHint);
        Assert.True(
            mc.K0FormulaHint.Contains("已手改") || mc.K0FormulaHint.Contains("Manually overridden"),
            mc.K0FormulaHint);
        mc.K0 = "";
        Assert.Contains("1−sinφ", mc.K0FormulaHint);
        Assert.DoesNotContain("已手改", mc.K0FormulaHint);
        Assert.DoesNotContain("Manually overridden", mc.K0FormulaHint);
    }
}
