using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

public class FacePropTests
{
    [Fact]
    public void FaceProp_RoundTrip_Sqlite_NameAndMaterialOnly()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_faceprop_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            p.FaceProps.Add(new FaceProp { Id = 1, Name = "fill", MaterialId = 7 });
            db.Save(p);
            var q = db.Load(p.DbPath);
            var f = Assert.Single(q.FaceProps);
            Assert.Equal("fill", f.Name);
            Assert.Equal(7, f.MaterialId);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Create_TopBar_SoilMaterials_CoordSysDisabled()
    {
        var mats = new List<MaterialModel>
        {
            new() { Id = 1, Name = "clay", Notes = null },
            new() { Id = 2, Name = "steel", Notes = "struct" },
            new() { Id = 3, Name = "sand", Notes = "" }
        };
        var soils = mats.Where(SoilMaterial.IsSoil).ToList();
        var vm = FacePropEditorViewModel.Create(soils, ordinal: 1, colorIndex: 2);
        Assert.Equal("", vm.NumberText);
        Assert.True(vm.CanEditColor);
        Assert.False(vm.CanEditCoordSys);
        Assert.Equal(2, vm.Materials.Count);
        Assert.DoesNotContain(vm.Materials, m => m.Notes == "struct");
        Assert.Contains(vm.Materials, m => m.Name == "clay");
        Assert.Equal(2, vm.CoordSysChoices.Count);
        Assert.Equal("global", vm.CoordSysId);
        Assert.False(string.IsNullOrWhiteSpace(vm.Name));
        Assert.NotNull(vm.Material);
    }

    [Fact]
    public void Edit_LoadsNameMaterial_AndNumber()
    {
        var mats = new List<MaterialModel>
        {
            new() { Id = 7, Name = "clay" },
            new() { Id = 8, Name = "sand" }
        };
        var prop = new FaceProp { Id = 4, Name = "PS1", MaterialId = 8 };
        var vm = FacePropEditorViewModel.Edit(prop, mats, colorIndex: 1);
        Assert.Equal("4", vm.NumberText);
        Assert.Equal("PS1", vm.Name);
        Assert.Equal(8, vm.Material?.Id);
        Assert.True(vm.CanEditColor);
        Assert.False(vm.CanEditCoordSys);
    }

    [Fact]
    public void Apply_DoesNotClose_ButRaisesEvent()
    {
        var mats = new[] { new MaterialModel { Id = 1, Name = "clay" } };
        var vm = FacePropEditorViewModel.Create(mats, 1);
        vm.Name = "F1";
        vm.Material = mats[0];
        var raised = 0;
        vm.ApplyRequested += () => raised++;
        var closed = 0;
        vm.CloseRequested += _ => closed++;
        vm.ApplyCommand.Execute(null);
        Assert.Equal(1, raised);
        Assert.Equal(0, closed);
        Assert.False(vm.Accepted);
        Assert.True(vm.TryExport(out _, out _, out _));
    }

    [Fact]
    public void Accept_Exports_CancelDoesNotAccept()
    {
        var mats = new[] { new MaterialModel { Id = 5, Name = "clay" } };
        var vm = FacePropEditorViewModel.Create(mats, 1);
        vm.Name = "LayerA";
        vm.Material = mats[0];
        Assert.False(FacePropEditorViewModel.ShouldCommit(false, vm));
        Assert.False(FacePropEditorViewModel.ShouldCommit(null, vm));
        vm.AcceptCommand.Execute(null);
        Assert.True(FacePropEditorViewModel.ShouldCommit(true, vm));
        Assert.True(vm.TryExport(out var name, out var mid, out var err), err);
        Assert.Equal("LayerA", name);
        Assert.Equal(5, mid);
    }

    [Fact]
    public void TryExport_RequiresNameAndMaterial()
    {
        var vm = FacePropEditorViewModel.Create(Array.Empty<MaterialModel>(), 1);
        vm.Name = "";
        Assert.False(vm.TryExport(out _, out _, out var err));
        Assert.False(string.IsNullOrWhiteSpace(err));
        vm.Name = "X";
        Assert.False(vm.TryExport(out _, out _, out err));
        Assert.False(string.IsNullOrWhiteSpace(err));
    }

    [Fact]
    public void NotifyAssignedId_UpdatesNumberAndColor()
    {
        var mats = new[] { new MaterialModel { Id = 1, Name = "clay" } };
        var vm = FacePropEditorViewModel.Create(mats, 1, colorIndex: 0);
        Assert.Equal("", vm.NumberText);
        vm.NotifyAssignedId(42, 3);
        Assert.False(vm.IsNew);
        Assert.Equal("42", vm.NumberText);
        Assert.NotNull(vm.ColorBrush);
    }

    [Fact]
    public void CoordSys_LocalOnly_NotInExport()
    {
        var mats = new[] { new MaterialModel { Id = 1, Name = "clay" } };
        var vm = FacePropEditorViewModel.Create(mats, 1);
        vm.Name = "A";
        vm.Material = mats[0];
        vm.CoordSysId = "angle";
        vm.AngleDeg = 30;
        Assert.True(vm.TryExport(out var name, out var mid, out _));
        Assert.Equal("A", name);
        Assert.Equal(1, mid);
        // model has no coord/angle fields; export stays name+material
        Assert.Equal("angle", vm.CoordSysId);
        Assert.Equal(30, vm.AngleDeg);
        Assert.False(vm.CanEditCoordSys);
    }
}
