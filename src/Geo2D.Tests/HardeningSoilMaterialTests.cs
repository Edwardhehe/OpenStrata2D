using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

public class HardeningSoilMaterialTests
{
    [Fact]
    public void CreateHs_WritesTypeAndProps_ToScript()
    {
        var vm = MaterialEditorViewModel.CreateHs(1);
        Assert.True(vm.IsHs);
        Assert.True(vm.Validate(out var err), err);
        var m = new MaterialModel { Id = 9 };
        Assert.True(vm.TryWrite(m));
        Assert.Equal(HardeningSoilProps.TypeName, m.Type);
        Assert.False(string.IsNullOrWhiteSpace(m.PropsJson));
        Assert.True(m.E > 0);
        Assert.True(m.Phi > 0);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_hs_" + Path.GetRandomFileName());
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            p.Materials.Clear();
            p.Materials.Add(m);
            foreach (var r in p.Regions) r.MaterialId = m.Id;
            db.Save(p);
            var script = new ScriptGenerator().ParamsJson(p);
            Assert.Contains("HardeningSoil", script);
            Assert.Contains("\"E50\"", script);
            Assert.Contains("\"Eur\"", script);
            Assert.Contains("\"useSmallStrain\": false", script);
            Assert.Contains("\"gamma07\"", script);
            Assert.Contains("\"G0\"", script);
            Assert.False(vm.UseSmallStrain);
            Assert.DoesNotContain("openseespy", script);
            Assert.False(File.Exists(Path.Combine(dir, "plugins", "HardeningSoil", "python", "hs_opensees_nd.py")));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void Csharp_HasHsCodegen()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Solve", "HardeningSoilProps.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var props = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "Services", "Solve", "HardeningSoilProps.cs"));
        var writer = File.ReadAllText(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Tcl", "TclHsStaticWriter.cs"));
        Assert.Contains("useSmallStrain", props);
        Assert.Contains("Props16", props);
        Assert.Contains("nDMaterial HardeningSoil", writer);
        Assert.DoesNotContain("hs_ctypes_fe", writer);
        Assert.DoesNotContain("openseespy", writer);
    }

    [Fact]
    public void Db_RoundTrip_PropsJson()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_hsdb_" + Path.GetRandomFileName());
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            var m = new MaterialModel { Id = 1, Name = "hs1", Rho = 1800 };
            Assert.True(MaterialEditorViewModel.CreateHs(1).TryWrite(m));
            m.Name = "hs1";
            p.Materials.Clear();
            p.Materials.Add(m);
            db.Save(p);
            var q = db.Load(p.DbPath);
            var m2 = Assert.Single(q.Materials.Where(x => x.Name == "hs1"));
            Assert.Equal(HardeningSoilProps.TypeName, m2.Type);
            Assert.False(string.IsNullOrWhiteSpace(m2.PropsJson));
            var o = HardeningSoilProps.Parse(m2);
            Assert.NotNull(o["E50"]);
            Assert.NotNull(o["Eur"]);
            Assert.NotNull(o["G0"]);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void AddToScriptJson_EmitsSixteenKeys()
    {
        var m = new MaterialModel { Id = 1, Name = "hs", Rho = 1800 };
        Assert.True(MaterialEditorViewModel.CreateHs(1).TryWrite(m));
        var jo = new JsonObject { ["type"] = m.Type };
        HardeningSoilProps.AddToScriptJson(jo, m);
        Assert.False(jo["useSmallStrain"]!.GetValue<bool>());
        foreach (var key in new[] { "E50", "Eoed", "Eur", "m", "pref", "K0nc", "Rf", "Ei", "alpha", "Hpp", "gamma07", "G0" })
            Assert.True(jo[key] != null, key);
        // 官方关闭小应变：G0 = Eur/(2(1+nu))
        var eur = jo["Eur"]!.GetValue<double>();
        var o = HardeningSoilProps.Parse(m);
        var nu = o["nu"]!.GetValue<double>();
        Assert.Equal(HardeningSoilProps.GurRef(eur, nu), jo["G0"]!.GetValue<double>(), 6);
    }

    [Fact]
    public void UseSmallStrain_Off_Vs_On_ScriptAndPropsDiffer()
    {
        var offVm = MaterialEditorViewModel.CreateHs(1);
        Assert.False(offVm.UseSmallStrain);
        Assert.False(offVm.ShowHsSmallStrain);
        var mOff = new MaterialModel { Id = 1, Name = "hs_off", Rho = 1800 };
        Assert.True(offVm.TryWrite(mOff));
        Assert.False(HardeningSoilProps.IsUseSmallStrain(mOff));

        var onVm = MaterialEditorViewModel.CreateHs(2);
        onVm.UseSmallStrain = true;
        onVm.Gamma07 = "0.0002";
        onVm.G0 = "150000"; // kPa UI → SI in TryWrite
        Assert.True(onVm.ShowHsSmallStrain);
        var mOn = new MaterialModel { Id = 2, Name = "hs_on", Rho = 1800 };
        Assert.True(onVm.TryWrite(mOn));
        Assert.True(HardeningSoilProps.IsUseSmallStrain(mOn));

        var joOff = new JsonObject { ["type"] = mOff.Type };
        var joOn = new JsonObject { ["type"] = mOn.Type };
        HardeningSoilProps.AddToScriptJson(joOff, mOff);
        HardeningSoilProps.AddToScriptJson(joOn, mOn);
        Assert.False(joOff["useSmallStrain"]!.GetValue<bool>());
        Assert.True(joOn["useSmallStrain"]!.GetValue<bool>());
        Assert.Equal(0.0002, joOn["gamma07"]!.GetValue<double>(), 9);
        // G0 on 侧为用户值（Pa）；off 侧为 Gur
        Assert.True(joOn["G0"]!.GetValue<double>() > joOff["G0"]!.GetValue<double>());
        var eur = joOff["Eur"]!.GetValue<double>();
        var nu = HardeningSoilProps.Parse(mOff)["nu"]!.GetValue<double>();
        Assert.Equal(HardeningSoilProps.GurRef(eur, nu), joOff["G0"]!.GetValue<double>(), 6);

        // 旧工程无 useSmallStrain → false
        var legacy = new MaterialModel
        {
            Id = 3, Name = "legacy", Type = HardeningSoilProps.TypeName, Rho = 1800,
            PropsJson = "{\"E50\":3e7,\"Eur\":9e7,\"nu\":0.2,\"gamma07\":1e-4,\"G0\":1e8}"
        };
        Assert.False(HardeningSoilProps.IsUseSmallStrain(legacy));
        var joL = new JsonObject { ["type"] = legacy.Type };
        HardeningSoilProps.AddToScriptJson(joL, legacy);
        Assert.False(joL["useSmallStrain"]!.GetValue<bool>());
        Assert.Equal(HardeningSoilProps.GurRef(9e7, 0.2), joL["G0"]!.GetValue<double>(), 6);
    }

    [Fact]
    public void UseSmallStrain_Off_DoesNotRequireUserG0()
    {
        var vm = MaterialEditorViewModel.CreateHs(1);
        vm.UseSmallStrain = false;
        vm.G0 = "";
        vm.Gamma07 = "";
        Assert.True(vm.Validate(out var err), err);
        var m = new MaterialModel { Id = 1 };
        Assert.True(vm.TryWrite(m));
        var o = HardeningSoilProps.Parse(m);
        Assert.False(HardeningSoilProps.IsUseSmallStrain(o));
        var eur = o["Eur"]!.GetValue<double>();
        var nu = o["nu"]!.GetValue<double>();
        Assert.Equal(HardeningSoilProps.GurRef(eur, nu), o["G0"]!.GetValue<double>(), 6);
    }

    [Fact]
    public void K0nc_Jaky_AutoFollow_AndManualOverride()
    {
        var vm = MaterialEditorViewModel.CreateHs(1);
        Assert.Equal("K0nc", vm.K0Label);
        Assert.False(string.IsNullOrWhiteSpace(vm.K0ToolTip));
        Assert.Contains("1−sinφ", vm.K0FormulaHint);
        Assert.Contains("Jaky", vm.K0FormulaHint);
        Assert.DoesNotContain("已手改", vm.K0FormulaHint);
        Assert.DoesNotContain("Manually overridden", vm.K0FormulaHint);
        Assert.Equal(25, double.Parse(vm.Friction, System.Globalization.CultureInfo.InvariantCulture));
        var k25 = HardeningSoilProps.JakyK0nc(25);
        Assert.InRange(k25, 0.577, 0.578);
        Assert.Equal(
            k25.ToString("0.########", System.Globalization.CultureInfo.InvariantCulture),
            vm.K0);

        vm.Friction = "30";
        Assert.Equal("0.5", vm.K0);

        vm.K0 = "0.4";
        vm.Friction = "25";
        Assert.Equal("0.4", vm.K0);
        Assert.Contains("1−sinφ", vm.K0FormulaHint);
        Assert.True(
            vm.K0FormulaHint.Contains("已手改") || vm.K0FormulaHint.Contains("Manually overridden"),
            vm.K0FormulaHint);

        vm.K0 = "";
        Assert.Equal(
            HardeningSoilProps.JakyK0nc(25).ToString("0.########", System.Globalization.CultureInfo.InvariantCulture),
            vm.K0);

        var m = new MaterialModel { Id = 1 };
        Assert.True(vm.TryWrite(m));
        Assert.Equal(HardeningSoilProps.JakyK0nc(25), m.K0!.Value, 6);
        var o = HardeningSoilProps.Parse(m);
        Assert.Equal(HardeningSoilProps.JakyK0nc(25), o["K0nc"]!.GetValue<double>(), 6);
    }

    [Fact]
    public void JakyK0nc_Phi30_And25()
    {
        Assert.Equal(0.5, HardeningSoilProps.JakyK0nc(30), 9);
        Assert.InRange(HardeningSoilProps.JakyK0nc(25), 0.577, 0.578);
    }

    [Fact]
    public void ResolveK0nc_EmptyUsesJaky_NoPhiFallsBack()
    {
        var o = new JsonObject { ["phi"] = 30.0 };
        Assert.Equal(0.5, HardeningSoilProps.ResolveK0nc(o), 9);
        o["phi"] = 25.0;
        Assert.InRange(HardeningSoilProps.ResolveK0nc(o), 0.577, 0.578);
        o["K0nc"] = 0.4;
        Assert.Equal(0.4, HardeningSoilProps.ResolveK0nc(o), 9);
        var bare = new JsonObject();
        Assert.Equal(0.5, HardeningSoilProps.ResolveK0nc(bare), 9);
    }

    [Fact]
    public void CreateHs_DoesNotHardcodeHalf()
    {
        var vm = MaterialEditorViewModel.CreateHs(1);
        Assert.NotEqual("0.5", vm.K0);
        var m = new MaterialModel();
        Assert.True(vm.TryWrite(m));
        Assert.NotEqual(0.5, m.K0);
    }

}
