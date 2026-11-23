using System.Windows;
using System.Windows.Controls;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>无网格时边界/荷载入口 CanExecute=false；有网格后 true。</summary>
public class UiFeMeshGateTests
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
    public void WithoutMesh_OpenBcAndLoad_CanExecute_False()
    {
        Sta(() =>
        {
            var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
            Assert.False(vm.HasValidFeMesh);
            Assert.False(vm.OpenBcDialogCommand.CanExecute("constraint"));
            Assert.False(vm.OpenBcDialogCommand.CanExecute("disp"));
            Assert.False(vm.OpenBcDialogCommand.CanExecute("nodal_head"));
            Assert.False(vm.OpenBcDialogCommand.CanExecute("seepage_face"));
            Assert.False(vm.OpenLoadDialogCommand.CanExecute("point_force"));
            Assert.False(vm.OpenLoadDialogCommand.CanExecute("point_moment"));
            Assert.False(vm.OpenLoadDialogCommand.CanExecute("edge_pressure"));
            Assert.False(vm.OpenLoadDialogCommand.CanExecute("prestress"));
            Assert.False(vm.OpenLoadDialogCommand.CanExecute("gravity"));
            Assert.False(vm.OpenLoadDialogCommand.CanExecute("body"));
            Assert.False(vm.OpenBoundaryWindowCommand.CanExecute(null));
            Assert.False(vm.OpenLoadWindowCommand.CanExecute(null));

            string? shown = null;
            vm.ShowWindow = n => shown = n;
            vm.OpenBcDialogCommand.Execute("constraint");
            vm.OpenLoadDialogCommand.Execute("point_force");
            Assert.Null(shown);
            Assert.Empty(vm.Constraints);
            Assert.Empty(vm.Loads);
        });
    }

    [Fact]
    public void WithMeshMap_OpenBcAndLoad_CanExecute_True()
    {
        Sta(() =>
        {
            var p = new ProjectData();
            TestMesh.SeedMinimal(p);
            var vm = new MainViewModel { Headless = true, Project = p };
            Assert.True(vm.HasValidFeMesh);
            Assert.True(vm.OpenBcDialogCommand.CanExecute("constraint"));
            Assert.True(vm.OpenLoadDialogCommand.CanExecute("point_force"));
            Assert.True(vm.OpenBoundaryWindowCommand.CanExecute(null));
            Assert.True(vm.OpenLoadWindowCommand.CanExecute(null));

            string? shown = null;
            vm.ShowWindow = n => shown = n;
            vm.OpenBcDialogCommand.Execute("constraint");
            Assert.Equal("boundary", shown);
            Assert.NotNull(vm.SelectedConstraint);
        });
    }

    [Fact]
    public void Notify_AfterSeed_EnablesCommands()
    {
        Sta(() =>
        {
            var p = new ProjectData();
            var vm = new MainViewModel { Headless = true, Project = p };
            Assert.False(vm.OpenBcDialogCommand.CanExecute("constraint"));
            TestMesh.SeedMinimal(p);
            vm.NotifyFeTargetCommandsCanExecute();
            Assert.True(vm.HasValidFeMesh);
            Assert.True(vm.OpenBcDialogCommand.CanExecute("constraint"));
            Assert.True(vm.OpenLoadDialogCommand.CanExecute("gravity"));
        });
    }
    [Fact]
    public void BoundaryEntryButtons_IsEnabled_Follows_CanExecute()
    {
        Sta(() =>
        {
            // 无网格：与边界页签同入口的 Command 绑定按钮应 Disabled
            var vm0 = new MainViewModel { Headless = true, Project = new ProjectData() };
            var labels = new (string kind, string? arg)[]
            {
                ("bc", "constraint"), ("bc", "disp"), ("bc", "nodal_head"), ("bc", "seepage_face"),
                ("ld", "point_force"), ("ld", "point_moment"), ("ld", "edge_pressure"),
                ("ld", "prestress"), ("ld", "gravity"), ("ld", "body"),
                ("bwin", null), ("lwin", null),
            };
            foreach (var (kind, arg) in labels)
            {
                var btn = new Button();
                btn.Command = kind switch
                {
                    "bc" => vm0.OpenBcDialogCommand,
                    "ld" => vm0.OpenLoadDialogCommand,
                    "bwin" => vm0.OpenBoundaryWindowCommand,
                    _ => vm0.OpenLoadWindowCommand,
                };
                if (arg != null) btn.CommandParameter = arg;
                Assert.False(btn.IsEnabled, "expected disabled: " + kind + "/" + arg);
            }

            // 有 MeshMap：应可点
            var proj = new ProjectData();
            TestMesh.SeedMinimal(proj);
            var vm1 = new MainViewModel { Headless = true, Project = proj };
            foreach (var (kind, arg) in labels)
            {
                var btn = new Button();
                btn.Command = kind switch
                {
                    "bc" => vm1.OpenBcDialogCommand,
                    "ld" => vm1.OpenLoadDialogCommand,
                    "bwin" => vm1.OpenBoundaryWindowCommand,
                    _ => vm1.OpenLoadWindowCommand,
                };
                if (arg != null) btn.CommandParameter = arg;
                Assert.True(btn.IsEnabled, "expected enabled: " + kind + "/" + arg);
            }
        });
    }
}
