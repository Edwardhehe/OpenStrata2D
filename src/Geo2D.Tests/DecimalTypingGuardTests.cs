using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Data;
using Geo2D.App.Converters;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 全面复查「键入 0.8」中间态：XAML 不得把 double 绑到 PropertyChanged；
/// 材料/截面/新建工程/尺寸控制/网格/SRM 等 string 数字框须保留「0.」。
/// </summary>
public class DecimalTypingGuardTests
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

    static string ViewsDir => Path.Combine(FindRepoRoot(), "src", "Geo2D.App", "Views");

    static string ReadView(string fileName) =>
        File.ReadAllText(Path.Combine(ViewsDir, fileName));

    /// <summary>扫全部 Views：double 敏感字段不得使用 PropertyChanged（会抹掉「0.」）。</summary>
    [Fact]
    public void Xaml_Audit_No_Double_PropertyChanged_Wipe_Bindings()
    {
        var files = Directory.GetFiles(ViewsDir, "*.xaml");
        Assert.True(files.Length >= 20, "expected >=20 view xaml, got " + files.Length);

        // 已知会抹点的 double 源属性：不得出现 UpdateSourceTrigger=PropertyChanged
        var wipeProps = new[]
        {
            "AngleDeg", "GridSpacing", "WaterY", "Steps",
            "SketchX0", "SketchY0", "SketchW", "SketchH", "SketchCx", "SketchCy", "SketchR",
            "MeshSettings.Lc", "Fx", "Fy", "Mx", "My", "Q1", "Q2",
        };

        var textBoxCount = 0;
        var propertyChangedCount = 0;
        foreach (var path in files)
        {
            var xaml = File.ReadAllText(path);
            textBoxCount += Regex.Matches(xaml, @"<TextBox\b").Count;
            propertyChangedCount += Regex.Matches(xaml, @"UpdateSourceTrigger=PropertyChanged").Count;

            foreach (var prop in wipeProps)
            {
                var pattern = $@"Binding\s+(?:Path=)?{Regex.Escape(prop)}\b[^}}]*UpdateSourceTrigger=PropertyChanged";
                Assert.False(Regex.IsMatch(xaml, pattern),
                    $"{Path.GetFileName(path)}: {prop} must not use PropertyChanged (wipes '0.')");
            }
        }

        Assert.True(textBoxCount >= 100, "scan expected many TextBoxes, got " + textBoxCount);
        Assert.True(propertyChangedCount >= 50, "scan expected many PropertyChanged bindings, got " + propertyChangedCount);

        // 7364e51 策略：敏感 double 改 LostFocus
        var faceProp = ReadView("FacePropWindow.xaml");
        Assert.Contains("Binding AngleDeg, UpdateSourceTrigger=LostFocus", faceProp);

        var stage = ReadView("StageWindow.xaml");
        Assert.Contains("SelectedStage.WaterY", stage);
        Assert.Contains("UpdateSourceTrigger=LostFocus", stage);
        Assert.Contains("SelectedStage.Steps", stage);

        var main = ReadView("MainWindow.xaml");
        Assert.Contains("Binding GridSpacing, UpdateSourceTrigger=LostFocus", main);

        // 网格尺寸默认 LostFocus（无 PropertyChanged）
        var mesh = ReadView("MeshWindow.xaml");
        Assert.Contains("Main.MeshSettings.Lc", mesh);
        Assert.DoesNotContain("MeshSettings.Lc, UpdateSourceTrigger=PropertyChanged", mesh);
        Assert.Contains("Drawing.MeshLcText, UpdateSourceTrigger=PropertyChanged", mesh);
    }

    /// <summary>代表性 string 数字框：键入 0 → 0. → 0.8 中间态不得被回写。</summary>
    [Theory]
    [InlineData("material-poisson")]
    [InlineData("material-k0")]
    [InlineData("section-diameter")]
    [InlineData("section-spacing")]
    [InlineData("newproject-gravity")]
    [InlineData("newproject-thickness")]
    [InlineData("sizecontrol-size")]
    [InlineData("sizecontrol-start")]
    [InlineData("mesh-lc")]
    [InlineData("mesh-seed")]
    [InlineData("srm-initial")]
    [InlineData("srm-resolution")]
    [InlineData("lineprop-truss-d")]
    [InlineData("lineprop-beam-spacing")]
    public void Typing_0_dot_8_Keeps_Incomplete_Across_Editors(string path)
    {
        switch (path)
        {
            case "material-poisson":
            {
                var vm = MaterialEditorViewModel.Create(false, 1);
                TypeDot8(s => vm.Poisson = s, () => vm.Poisson);
                Assert.True(NumericText.TryParse(vm.Poisson, out var v));
                Assert.Equal(0.8, v, 12);
                break;
            }
            case "material-k0":
            {
                var vm = MaterialEditorViewModel.Create(false, 1);
                vm.K0 = "0.33"; // 先标为手改，避免自动回写干扰中间态断言
                TypeDot8(s => vm.K0 = s, () => vm.K0);
                break;
            }
            case "section-diameter":
            {
                var vm = SectionEditorViewModel.Create(1);
                TypeDot8(s => vm.Diameter = s, () => vm.Diameter);
                break;
            }
            case "section-spacing":
            {
                var vm = SectionEditorViewModel.Create(1);
                TypeDot8(s => vm.Spacing = s, () => vm.Spacing);
                break;
            }
            case "newproject-gravity":
            {
                var vm = NewProjectViewModel.Create();
                TypeDot8(s => vm.Gravity = s, () => vm.Gravity);
                break;
            }
            case "newproject-thickness":
            {
                var vm = NewProjectViewModel.Create();
                TypeDot8(s => vm.Thickness = s, () => vm.Thickness);
                break;
            }
            case "sizecontrol-size":
            {
                var ed = SizeControlEditorViewModel.Create();
                TypeDot8(s => ed.SizeText = s, () => ed.SizeText);
                break;
            }
            case "sizecontrol-start":
            {
                var ed = SizeControlEditorViewModel.Create();
                TypeDot8(s => ed.StartSizeText = s, () => ed.StartSizeText);
                break;
            }
            case "mesh-lc":
            {
                var d = new DrawingController(new LineEditService(), () => null, _ => { });
                TypeDot8(s => d.MeshLcText = s, () => d.MeshLcText);
                break;
            }
            case "mesh-seed":
            {
                var d = new DrawingController(new LineEditService(), () => null, _ => { });
                TypeDot8(s => d.SeedSizeText = s, () => d.SeedSizeText);
                break;
            }
            case "srm-initial":
            {
                var vm = new MainViewModel { Headless = true };
                TypeDot8(s => vm.SrmInitialFactor = s, () => vm.SrmInitialFactor);
                break;
            }
            case "srm-resolution":
            {
                var vm = new MainViewModel { Headless = true };
                TypeDot8(s => vm.SrmResolution = s, () => vm.SrmResolution);
                break;
            }
            case "lineprop-truss-d":
            {
                var vm = LinePropEditorViewModel.Create(Array.Empty<Geo2D.App.Models.MaterialModel>());
                vm.TrussShape = "circle";
                TypeDot8(s => vm.TrussD = s, () => vm.TrussD);
                Assert.Equal(0.8, vm.TrussDValue, 12);
                break;
            }
            case "lineprop-beam-spacing":
            {
                var vm = LinePropEditorViewModel.Create(Array.Empty<Geo2D.App.Models.MaterialModel>());
                TypeDot8(s => vm.BeamSpacing = s, () => vm.BeamSpacing);
                break;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(path), path, null);
        }
    }

    [Theory]
    [InlineData("0,8")]
    [InlineData("0.8")]
    public void Comma_And_Dot_Decimals_Accepted_On_Material_And_Section(string text)
    {
        var mat = MaterialEditorViewModel.Create(false, 1);
        mat.Poisson = text;
        Assert.True(NumericText.TryParse(mat.Poisson, out var nu));
        Assert.Equal(0.8, nu, 12);

        var sec = SectionEditorViewModel.Create(1);
        sec.Diameter = text;
        Assert.True(NumericText.TryParse(sec.Diameter, out var d));
        Assert.Equal(0.8, d, 12);

        var np = NewProjectViewModel.Create();
        np.Gravity = text;
        Assert.True(NumericText.TryParse(np.Gravity, out var g));
        Assert.Equal(0.8, g, 12);
    }

    [Fact]
    public void PaKpaConverter_Incomplete_Returns_DoNothing()
    {
        var c = new PaKpaConverter();
        var culture = CultureInfo.InvariantCulture;
        Assert.Same(Binding.DoNothing, c.ConvertBack("0.", typeof(double), null, culture));
        Assert.Same(Binding.DoNothing, c.ConvertBack(".", typeof(double), null, culture));
        Assert.Same(Binding.DoNothing, c.ConvertBack("", typeof(double), null, culture));
        var back = c.ConvertBack("0.8", typeof(double), null, culture);
        Assert.IsType<double>(back);
        Assert.Equal(800.0, (double)back, 12); // 0.8 kPa → 800 Pa
    }

    static void TypeDot8(Action<string> set, Func<string> get)
    {
        set("0");
        Assert.Equal("0", get());
        set("0.");
        Assert.Equal("0.", get());
        Assert.True(NumericText.IsIncomplete(get()));
        set("0.8");
        Assert.Equal("0.8", get());
        Assert.False(NumericText.IsIncomplete(get()));
    }
}