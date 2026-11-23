using System.IO;
using Xunit;

namespace Geo2D.Tests;

/// <summary>尺寸控制全量按键可用性：线页签控件与五方法；点/自定义暂禁用；底栏确定/取消/适用；非模态选线接线。</summary>
public class UiSizeControlTests
{
    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "SizeControlWindow.xaml")))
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
    public void Window_Has_LineTab_Methods_BottomButtons_PointCustomDisabled()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "SizeControlWindow.xaml"));
        Assert.Contains("SizeCtrl.Tab.Line", xaml);
        Assert.Contains("SizeCtrl.Tab.Point", xaml);
        Assert.Contains("SizeCtrl.Tab.Custom", xaml);
        Assert.Contains("IsEnabled=\"False\"", xaml);
        Assert.Contains("SizeCtrl.Target", xaml);
        Assert.Contains("SizeCtrl.Method", xaml);
        Assert.Contains("SizeCtrl.MeshSize", xaml);
        Assert.Contains("Common.Name", xaml);
        Assert.Contains("AcceptCommand", xaml);
        Assert.Contains("Common.Cancel", xaml);
        Assert.Contains("CancelCommand", xaml);
        Assert.Contains("ApplyCommand", xaml);
        Assert.Contains("SizeCtrl.Apply", xaml);
        Assert.Contains("PickCommand", xaml);
        Assert.Contains("ShowSize", xaml);
        Assert.Contains("ShowCount", xaml);
        Assert.Contains("ShowGradLength", xaml);
        Assert.Contains("ShowRatio", xaml);
        Assert.Contains("ShowTanh", xaml);
    }

    [Fact]
    public void BottomButton_Order_Ok_Cancel_Apply()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "SizeControlWindow.xaml"));
        int iOk = xaml.IndexOf("AcceptCommand", StringComparison.Ordinal);
        int iCancel = xaml.IndexOf("Common.Cancel", StringComparison.Ordinal);
        int iApply = xaml.IndexOf("ApplyCommand", StringComparison.Ordinal);
        Assert.True(iOk >= 0 && iCancel > iOk && iApply > iCancel, $"order {iOk},{iCancel},{iApply}");
    }

    [Fact]
    public void Strings_Present_In_Both_Cultures()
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
                         "SizeCtrl.TitleNew", "SizeCtrl.Method.DivLen", "SizeCtrl.Method.Count",
                         "SizeCtrl.Method.GradLen", "SizeCtrl.Method.GradRatio", "SizeCtrl.Method.Tanh",
                         "SizeCtrl.Apply", "SizeCtrl.Gap.Name", "SizeCtrl.Gap.Tanh", "Menu.Tools.SizeControl",
                         "SizeCtrl.Open", "Dlg.NoSizeCtrlDlg"
                     })
                Assert.Contains($"x:Key=\"{key}\"", t);
        }
    }

    [Fact]
    public void EntryPoints_Menu_MeshTab_MeshWindow()
    {
        var main = Read(Path.Combine("src", "Geo2D.App", "Views", "MainWindow.xaml"));
        Assert.Contains("Menu.Tools.SizeControl", main);
        Assert.Contains("OpenSizeControlCommand", main);
        Assert.Contains("SizeCtrl.Open", main);
        // Size control is an independent Mesh-tab entry; MeshWindow is 1D/2D compact dialog only.
        var mesh = Read(Path.Combine("src", "Geo2D.App", "Views", "MeshWindow.xaml"));
        Assert.DoesNotContain("DataGrid", mesh);
        Assert.Contains("Width=\"420\"", mesh);
        Assert.Contains("MinWidth=\"380\"", mesh);
        Assert.DoesNotContain("OpenSizeControlCommand", mesh);
    }

    [Fact]
    public void Props_Wire_AskSizeControl_Pick_And_ModelessShow()
    {
        var props = Read(Path.Combine("src", "Geo2D.App", "ViewModels", "MainViewModel.Props.cs"));
        Assert.Contains("AskSizeControl", props);
        Assert.Contains("OpenSizeControl", props);
        Assert.Contains("SyncTargetsRequested", props);
        Assert.Contains("SelectionFilterKind.Line", props);
        Assert.Contains("GeomPicked", props);
        Assert.Contains("ApplySeedGradLength", props);
        Assert.Contains("ApplySeedParams", props);
        var mw = Read(Path.Combine("src", "Geo2D.App", "Views", "MainWindow.xaml.cs"));
        Assert.Contains("AskSizeControl = ShowSizeControl", mw);
        Assert.Contains("SizeControlWindow", mw);
        int iSC = mw.IndexOf("private bool? ShowSizeControl", StringComparison.Ordinal);
        Assert.True(iSC >= 0);
        var showBody = mw.Substring(iSC, Math.Min(500, mw.Length - iSC));
        Assert.Contains("dlg.Show()", showBody);
        Assert.DoesNotContain("dlg.ShowDialog()", showBody);
        var win = Read(Path.Combine("src", "Geo2D.App", "Views", "SizeControlWindow.xaml.cs"));
        Assert.Contains("NotifyWindowClosed", win);
        Assert.DoesNotContain("DialogResult", win);
        var ed = Read(Path.Combine("src", "Geo2D.App", "ViewModels", "SizeControlEditorViewModel.cs"));
        Assert.Contains("SyncTargetsRequested", ed);
        Assert.Contains("WindowClosed", ed);
    }

    [Fact]
    public void Window_Opens_Left_Manual_Modeless_Not_CenterOwner()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "SizeControlWindow.xaml"));
        Assert.Contains("WindowStartupLocation=\"Manual\"", xaml);
        Assert.DoesNotContain("CenterOwner", xaml);
        Assert.Contains("Width=\"440\"", xaml);

        var mw = Read(Path.Combine("src", "Geo2D.App", "Views", "MainWindow.xaml.cs"));
        Assert.Contains("\"size-ctrl\"", mw);
        Assert.Contains("IsGeomSideTool", mw);
        int iShow = mw.IndexOf("private bool? ShowSizeControl", StringComparison.Ordinal);
        Assert.True(iShow >= 0);
        int iPlace = mw.IndexOf("PlaceTool(dlg, \"size-ctrl\")", iShow, StringComparison.Ordinal);
        int iDlg = mw.IndexOf("dlg.Show()", iShow, StringComparison.Ordinal);
        Assert.True(iPlace >= 0 && iDlg > iPlace);
    }

    [Fact]
    public void Point_And_Custom_Tabs_Disabled_With_Later_Tip()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "SizeControlWindow.xaml"));
        int iPoint = xaml.IndexOf("SizeCtrl.Tab.Point", StringComparison.Ordinal);
        int iCustom = xaml.IndexOf("SizeCtrl.Tab.Custom", StringComparison.Ordinal);
        Assert.True(iPoint > 0 && iCustom > iPoint);
        var pointChunk = xaml.Substring(iPoint, Math.Min(180, xaml.Length - iPoint));
        var customChunk = xaml.Substring(iCustom, Math.Min(180, xaml.Length - iCustom));
        Assert.Contains("IsEnabled=\"False\"", pointChunk);
        Assert.Contains("SizeCtrl.Tab.Later", pointChunk);
        Assert.Contains("IsEnabled=\"False\"", customChunk);
        Assert.Contains("SizeCtrl.Tab.Later", customChunk);
    }

    [Fact]
    public void LineTab_Has_Target_Pick_Method_MeshSize_Name()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "SizeControlWindow.xaml"));
        int iLine = xaml.IndexOf("SizeCtrl.Tab.Line", StringComparison.Ordinal);
        int iPoint = xaml.IndexOf("SizeCtrl.Tab.Point", StringComparison.Ordinal);
        Assert.True(iLine >= 0 && iPoint > iLine);
        var line = xaml.Substring(iLine, iPoint - iLine);
        Assert.Contains("SizeCtrl.Target", line);
        Assert.Contains("SizeCtrl.Pick", line);
        Assert.Contains("PickCommand", line);
        Assert.Contains("SizeCtrl.Method", line);
        Assert.Contains("Methods", line);
        Assert.Contains("SizeCtrl.MeshSize", line);
        Assert.Contains("SizeCtrl.Count", line);
        Assert.Contains("SizeCtrl.StartSize", line);
        Assert.Contains("SizeCtrl.EndSize", line);
        Assert.Contains("SizeCtrl.Ratio", line);
        Assert.Contains("SizeCtrl.TanhCoef", line);
        Assert.Contains("Common.Name", line);
        Assert.Contains("Binding Name", line);
    }

    [Fact]
    public void CancelCommand_Wired_On_Bottom_Bar()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "SizeControlWindow.xaml"));
        Assert.Contains("CancelCommand", xaml);
        int iCancel = xaml.IndexOf("Common.Cancel", StringComparison.Ordinal);
        Assert.True(iCancel > 0);
        var chunk = xaml.Substring(iCancel, Math.Min(160, xaml.Length - iCancel));
        Assert.Contains("CancelCommand", chunk);
        Assert.Contains("IsCancel=\"True\"", chunk);

        var ed = Read(Path.Combine("src", "Geo2D.App", "ViewModels", "SizeControlEditorViewModel.cs"));
        Assert.Contains("private void Cancel()", ed);
        Assert.Contains("CloseRequested?.Invoke(false)", ed);
    }

    [Fact]
    public void Method_Resource_Keys_And_Field_Bindings_Present()
    {
        var xaml = Read(Path.Combine("src", "Geo2D.App", "Views", "SizeControlWindow.xaml"));
        // Method labels are Loc in VM; fields bind Show*
        Assert.Contains("SizeText", xaml);
        Assert.Contains("CountText", xaml);
        Assert.Contains("StartSizeText", xaml);
        Assert.Contains("EndSizeText", xaml);
        Assert.Contains("RatioText", xaml);
        Assert.Contains("TanhCoefText", xaml);

        var ed = Read(Path.Combine("src", "Geo2D.App", "ViewModels", "SizeControlEditorViewModel.cs"));
        foreach (var m in new[]
                 {
                     "DivisionLength", "Count", "LinearGradLength", "LinearGradRatio", "Tanh"
                 })
            Assert.Contains(m, ed);
    }

    [Fact]
    public void Strings_Include_Tabs_Target_Pick_Later()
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
                         "SizeCtrl.Tab.Line", "SizeCtrl.Tab.Point", "SizeCtrl.Tab.Custom", "SizeCtrl.Tab.Later",
                         "SizeCtrl.Target", "SizeCtrl.Pick", "SizeCtrl.MeshSize", "SizeCtrl.Ok",
                         "SizeCtrl.PickHint", "SizeCtrl.NoTarget"
                     })
                Assert.Contains($"x:Key=\"{key}\"", t);
        }
    }

    [Fact]
    public void OpenSizeControlCommand_Bound_In_Main_And_Not_Null()
    {
        var main = Read(Path.Combine("src", "Geo2D.App", "Views", "MainWindow.xaml"));
        Assert.Contains("OpenSizeControlCommand", main);
        Assert.DoesNotContain("Command=\"{x:Null}\"", main.Substring(
            Math.Max(0, main.IndexOf("OpenSizeControlCommand", StringComparison.Ordinal) - 80), 160));
        var props = Read(Path.Combine("src", "Geo2D.App", "ViewModels", "MainViewModel.Props.cs"));
        Assert.Contains("private void OpenSizeControl()", props);
        Assert.Contains("CloseRequested +=", props);
        Assert.Contains("ApplyRequested +=", props);
        Assert.Contains("PickRequested +=", props);
    }
}
