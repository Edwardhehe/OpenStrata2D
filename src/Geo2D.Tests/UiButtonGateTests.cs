using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// Modeling Open* commands must refuse when Project is null (ribbon IsEnabled is not enough).
/// </summary>
public class UiButtonGateTests
{
    static void Sta(Action body)
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void OpenCommands_WithoutProject_DoNotShowWindows()
    {
        Sta(() =>
        {
            var shown = new List<string>();
            var vm = new MainViewModel { Headless = true };
            Assert.Null(vm.Project);
            vm.ShowWindow = shown.Add;

            vm.OpenMaterialWindowCommand.Execute(null);
            vm.OpenMeshDialogCommand.Execute("2d");
            vm.OpenGeometryCommand.Execute("line");
            vm.OpenFaceWindowCommand.Execute(null);
            vm.OpenSplitFaceWindowCommand.Execute(null);
            vm.OpenStageWindowCommand.Execute(null);
            vm.OpenAnalysisWindowCommand.Execute(null);
            vm.OpenPostWindowCommand.Execute(null);
            vm.OpenDxfWindowCommand.Execute(null);
            vm.OpenPropertyWindowCommand.Execute(null);
            vm.OpenBcDialogCommand.Execute("constraint");
            vm.OpenLoadDialogCommand.Execute("point_force");
            vm.OpenSizeControlCommand.Execute(null);
            vm.OpenStructWindowCommand.Execute(null);

            Assert.Empty(shown);
        });
    }

    [Fact]
    public void OpenCommands_WithProject_DoShowWindows()
    {
        Sta(() =>
        {
            var shown = new List<string>();
            var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
            vm.ShowWindow = shown.Add;

            vm.OpenMaterialWindowCommand.Execute(null);
            vm.OpenMeshDialogCommand.Execute("1d");
            vm.OpenGeometryCommand.Execute("rect");
            vm.OpenFaceWindowCommand.Execute(null);
            vm.OpenStageWindowCommand.Execute(null);
            vm.OpenAnalysisWindowCommand.Execute(null);
            vm.OpenPostWindowCommand.Execute(null);
            vm.OpenDxfWindowCommand.Execute(null);

            Assert.Contains("material", shown);
            Assert.Contains("mesh", shown);
            Assert.Contains("draw-geom", shown);
            Assert.Contains("face", shown);
            Assert.Contains("stage", shown);
            Assert.Contains("analysis", shown);
            Assert.DoesNotContain("post", shown); // Post.Data absent on empty project: no ShowWindow("post")
            Assert.DoesNotContain("dxf", shown); // layer window removed; ImportDxfAuto is one-shot
            Assert.DoesNotContain("geom", shown); // full geometry window removed
            Assert.DoesNotContain("struct", shown);
        });
    }
}
