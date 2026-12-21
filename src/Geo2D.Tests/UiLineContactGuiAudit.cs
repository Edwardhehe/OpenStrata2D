using System.IO;
using System.Reflection;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>接触界面的对话框、属性面板、阶段只读列表和存盘。不弹窗、不移动光标。</summary>
public class UiLineContactGuiAudit
{
    [Fact]
    public void BeamPage_ShowsContact_AndTrussCannotSelectIt()
    {
        var xaml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Geo2D.App", "Views", "LinePropWindow.xaml"));
        Assert.Contains("InterfaceKind", xaml);
        Assert.Contains("ShowContact", xaml);
        Assert.Contains("ShowSpring", xaml);
        Assert.Contains("WindowStartupLocation=\"CenterOwner\"", xaml);
        Assert.Contains("SizeToContent=\"Height\"", xaml);
        Assert.DoesNotContain("PlaceGeomLeft", xaml);
        // 桁架/梁参数标签列须放下「法向刚度 Kn (kN/m³)」（YaHei UI 12dip 约 116 + 右距 6）。
        var labelCols = System.Text.RegularExpressions.Regex.Matches(xaml,
            @"<Grid\.ColumnDefinitions>\s*<ColumnDefinition Width=""(\d+)""/>\s*<ColumnDefinition Width=""\*""/>");
        Assert.Equal(2, labelCols.Count);
        foreach (System.Text.RegularExpressions.Match m in labelCols)
            Assert.True(int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) >= 126,
                "标签列过窄，单位会被裁切: " + m.Value);
        var stage = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Geo2D.App", "Views", "StageWindow.xaml"));
        Assert.Contains("ContactLines", stage);
        Assert.DoesNotContain("ContactLines", stage.Split("ItemsControl")[0]);

        var mats = new List<MaterialModel> { new() { Id = 1, Name = "c", E = 30e9 } };
        var sec = new StructSection { Type = SectionLibrary.Rect, B = 0.3, H = 0.6, A = 0.18, I = 0.005 };
        var wall = new StructTemplate { Id = 3, Name = "墙", Type = "wall", Spacing = 1, Interface = "contact" };
        var edit = LinePropEditorViewModel.Edit(wall, sec, mats);
        Assert.Equal(1, edit.KindIndex);
        Assert.Equal("contact", edit.InterfaceKind);
        Assert.True(edit.ShowContact);
        Assert.Equal("0.4", edit.ContactMu);
        Assert.Null(wall.ContactMu);

        edit.ContactMu = "0.55";
        edit.ContactKn = "2e6";
        edit.ContactKt = "2e5";
        edit.ContactIgnoreFriction = false;
        Assert.True(edit.TryExport(out _, out var exported, out var error), error);
        Assert.Equal("wall", exported.Type);
        Assert.Equal("contact", exported.Interface);
        Assert.Equal(0.55, exported.ContactMu);
        Assert.Equal(2e9, exported.ContactKn);
        Assert.Equal(2e8, exported.ContactKt);
        Assert.False(exported.ContactIgnoreFrictionInit);

        edit.KindIndex = 0;
        edit.InterfaceKind = "contact";
        Assert.False(edit.TryExport(out _, out _, out var trussErr));
        Assert.Equal(Loc.Get("Contact.Err.NotBeam"), trussErr);
        Assert.Equal("bonded", edit.InterfaceKind);
    }

    [Fact]
    public void ApplyAndOk_RoundTrip_AndPropertyPanelRejectsUnknown()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_contact_ui_" + Guid.NewGuid().ToString("N"));
        var db = new ProjectDbService();
        var project = db.CreateNew(dir);
        try
        {
            var vm = new MainViewModel { Headless = true, Project = project };
            vm.AskLineProp = editor =>
            {
                editor.KindIndex = 1;
                editor.Name = "接触梁";
                editor.InterfaceKind = "contact";
                editor.ContactMu = "0.4";
                editor.ContactKn = "1e6";
                editor.ContactKt = "1e5";
                editor.ApplyCommand.Execute(null);
                return true;
            };
            vm.NewLinePropCommand.Execute(null);
            var saved = project.StructTemplates.Single(t => t.Name == "接触梁");
            Assert.Equal("contact", saved.Interface);
            Assert.Equal(1e9, saved.ContactKn);
            var loaded = db.Load(dir);
            var again = loaded.StructTemplates.Single(t => t.Name == "接触梁");
            Assert.Equal("contact", again.Interface);
            Assert.Equal(0.4, again.ContactMu);
            Assert.Equal(1e9, again.ContactKn);
            Assert.Equal(1e8, again.ContactKt);
            Assert.True(again.ContactIgnoreFrictionInit);

            vm.Project = loaded;
            typeof(MainViewModel).GetField("_propertyTarget", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(vm, again);
            vm.ApplyProperty("tpl.iface", "glued");
            Assert.Contains("[prop]", vm.Log);
            Assert.Equal("contact", again.Interface);
            typeof(MainViewModel).GetField("_propertyTarget", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(vm, again);
            vm.ApplyProperty("tpl.kn", "3e6");
            Assert.Equal(3e9, again.ContactKn);

            var tool = new StageToolViewModel(vm);
            tool.RefreshGroupCatalog();
            Assert.NotEmpty(tool.ContactLines);
            Assert.Contains("μ=0.4", tool.ContactLines[0]);
            Assert.DoesNotContain(tool.DragTargets, t => t.Display.Contains("接触梁", StringComparison.Ordinal));

            again.ContactIgnoreFrictionInit = false;
            tool.RefreshGroupCatalog();
            var line = Assert.Single(tool.ContactLines);
            Assert.Contains("μ=0.4", line);
            Assert.DoesNotContain("μ=0.4  μ", line);
            Assert.False(line.EndsWith(' '), "未忽略摩擦时不应留尾随空格: [" + line + "]");
            Assert.Equal(1, line.Count(ch => ch == 'μ'));
        }
        finally { try { Directory.Delete(dir, true); } catch { /* 临时工程 */ } }
    }

    private static string RepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null)
        {
            if (File.Exists(Path.Combine(d.FullName, "OpenStrata2D.sln"))) return d.FullName;
            d = d.Parent;
        }
        throw new InvalidOperationException("找不到仓库根目录");
    }
}
