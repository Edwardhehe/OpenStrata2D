using System.IO;
using System.Text.Json.Nodes;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>稳态渗流第一期：材料 k、阶段 Seepage 标志、脚本参数、校验提示。</summary>
public class SeepageTests
{
    [Fact]
    public void Material_Permeability_RoundTrip_And_Script()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_seep_" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = StageTests.Build(dir);
            var soil = p.Materials.First(SoilMaterial.IsSoil);
            soil.Permeability = 2e-5;
            p.Stages[1].Seepage = true;
            p.Stages[1].WaterY = -3;
            var db = new ProjectDbService();
            db.Save(p);
            var q = db.Load(p.DbPath);
            Assert.Equal(2e-5, q.Materials.First(m => m.Id == soil.Id).Permeability);
            Assert.True(q.Stages[1].Seepage);
            var par = JsonNode.Parse(new ScriptGenerator().ParamsJson(q))!;
            var mat = par["materials"]!.AsArray().First(m => (long)m!["id"]! == soil.Id)!;
            Assert.Equal(2e-5, (double)mat["k"]!);
            Assert.True((bool)par["stages"]!["list"]![1]!["seepage"]!);
            Assert.False((bool)par["stages"]!["list"]![0]!["seepage"]!);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Validate_Warns_When_Seepage_Without_K_Or_Head()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_seep_" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = StageTests.Build(dir);
            foreach (var m in p.Materials) m.Permeability = null;
            p.Stages[1].Seepage = true;
            foreach (var s in p.Stages) s.WaterY = null;
            foreach (var r in p.Regions) { r.WaterTableY = null; r.WaterLineJson = null; }
            p.Stages[1].Items.RemoveAll(i => i.Kind == "water");
            var errs = StageService.Validate(p, p.Stages);
            Assert.Contains(errs, e => e.Contains("渗透系数") || e.Contains("permeability") || e.Contains("k"));
            Assert.Contains(errs, e => e.Contains("水头") || e.Contains("head") || e.Contains("水位"));
            p.Materials.First(SoilMaterial.IsSoil).Permeability = 1e-5;
            p.Stages[1].WaterY = -2;
            errs = StageService.Validate(p, p.Stages);
            Assert.DoesNotContain(errs, e => e.Contains("渗透系数") || e.Contains("SeepageNoK"));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void MaterialEditor_Accepts_Permeability()
    {
        var vm = MaterialEditorViewModel.Create(plastic: false, ordinal: 1);
        vm.Permeability = "1e-4";
        Assert.True(vm.Validate(out _));
        var m = new MaterialModel();
        Assert.True(vm.TryWrite(m));
        Assert.Equal(1e-4, m.Permeability);
        vm.Permeability = "-1";
        Assert.False(vm.Validate(out var err));
        Assert.Contains("k", err, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>稳态渗流由 C# Tcl 写出。</summary>
    [Fact]
    public void Csharp_Has_SteadySeepage()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Tcl", "TclSeepageSteadyWriter.cs")))
            dir = dir.Parent;
        var tpl = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "Services", "Tcl", "TclSeepageSteadyWriter.cs"));
        Assert.Contains("twoNodeLink", tpl);
        Assert.Contains("K_SEEP_DEFAULT", tpl);
        Assert.DoesNotContain("openseespy", tpl);
    }
}