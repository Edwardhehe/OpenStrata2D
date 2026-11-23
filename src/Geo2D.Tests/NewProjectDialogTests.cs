using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

public class NewProjectDialogTests
{

    [Fact]
    public void Defaults_Are2D_kNm_OptionalNamesEmpty()
    {
        var vm = NewProjectViewModel.Create();
        Assert.True(vm.Model2D);
        Assert.True(vm.GravityY);
        Assert.Equal("kN", vm.ForceUnit);
        Assert.Equal("m", vm.LengthUnit);
        Assert.Equal("kPa", vm.StressUnit);
        Assert.Equal("kN-m", vm.UnitsKey);
        Assert.Equal("", vm.ProjectName);
        Assert.Equal("", vm.UserName);
        Assert.Equal("", vm.Description);
        Assert.Equal("9.81", vm.Gravity);
        Assert.Equal("1", vm.Thickness);
        Assert.Equal("NewOpenStrata2DProject", vm.SuggestedFolderName());
        Assert.True(vm.Validate(out _));
    }

    [Fact]
    public void EmptyNames_StillValidate_AndSuggestedFolderUsesName()
    {
        var vm = NewProjectViewModel.Create();
        vm.ProjectName = "  ";
        vm.UserName = "";
        vm.Description = "";
        Assert.True(vm.Validate(out _));
        vm.ProjectName = "边坡/A:B";
        Assert.Equal("边坡_A_B", vm.SuggestedFolderName());
    }

    [Fact]
    public void InvalidG_FailsValidate_AcceptDoesNotCommit()
    {
        var vm = NewProjectViewModel.Create();
        vm.Gravity = "0";
        Assert.False(vm.Validate(out var err));
        Assert.False(string.IsNullOrEmpty(err));
        vm.AcceptCommand.Execute(null);
        Assert.False(vm.Accepted);
        Assert.False(NewProjectViewModel.ShouldCommit(true, vm));
        Assert.False(NewProjectViewModel.ShouldCommit(null, vm));
    }

    [Fact]
    public void ComposeUnits_ForceLengthPairs()
    {
        Assert.Equal("SI", UnitDisplay.Compose("N", "m"));
        Assert.Equal("kN-m", UnitDisplay.Compose("kN", "m"));
        Assert.Equal("N-mm", UnitDisplay.Compose("N", "mm"));
        Assert.Equal("kN-mm", UnitDisplay.Compose("kN", "mm"));
        Assert.Equal(("mm", "kN", "GPa"), UnitDisplay.Map("kN-mm"));
    }

    [Fact]
    public void ApplyTo_WritesMeta_IncludingEmptyDescription_AndOpensEmptyGeometryReady()
    {
        var dir = Path.Combine(Path.GetTempPath(), "Geo2DTests", "newproj_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            Assert.Equal("SI", Meta(p, "units"));
            Assert.Equal("OpenStrata2D new project", Meta(p, "description"));

            var vm = NewProjectViewModel.Create();
            vm.ProjectName = "";
            vm.UserName = "ed";
            vm.Description = "";
            vm.ForceUnit = "N";
            vm.LengthUnit = "m";
            vm.Gravity = "9.8";
            vm.Thickness = "2";
            vm.GammaW = "9810";
            vm.AcceptCommand.Execute(null);
            Assert.True(NewProjectViewModel.ShouldCommit(true, vm));
            vm.ApplyTo(p);
            db.Save(p);

            var q = db.Load(p.DbPath);
            Assert.Equal("SI", Meta(q, "units"));
            Assert.Equal("", Meta(q, "description"));
            Assert.Equal("", Meta(q, "project_name"));
            Assert.Equal("ed", Meta(q, "user_name"));
            Assert.Equal("9.8", Meta(q, "g"));
            Assert.Equal("2", Meta(q, "thickness"));
            Assert.Equal("2d", Meta(q, "model_type"));
            Assert.Equal("Y", Meta(q, "gravity_dir"));
            Assert.Equal("9810", Meta(q, "gamma_w"));
            Assert.Empty(q.Points);
            Assert.Empty(q.Edges);
            Assert.Empty(q.Regions);
            Assert.Equal(("m", "N", "Pa"), UnitDisplay.Map(Meta(q, "units")));
            Assert.Contains("SI", UnitDisplay.Format(q));
        }
        finally
        {
            try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void ApplyTo_kNm_ConvertsGammaW_ToSI()
    {
        var p = new ProjectData();
        var vm = NewProjectViewModel.Create();
        vm.ForceUnit = "kN";
        vm.LengthUnit = "m";
        vm.GammaW = "9.81";
        vm.AcceptCommand.Execute(null);
        vm.ApplyTo(p);
        Assert.Equal("kN-m", Meta(p, "units"));
        Assert.Equal("9810", Meta(p, "gamma_w"));
        Assert.Equal(("m", "kN", "kPa"), UnitDisplay.Map(Meta(p, "units")));
    }

    static string Meta(ProjectData p, string key) =>
        p.Meta.First(m => string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase)).Value;
}
