using System.Globalization;
using System.IO;
using System.Windows.Data;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Converters;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>批次 C/D/E：kPa 输入、hydrostatic 警告、Change Property、MohrCoulomb、桩土界面。</summary>
public class WorkbenchAndMechTests
{
    [Fact]
    public void SiUnit_KpaRoundTrip()
    {
        Assert.Equal("20", SiUnit.ToKpa(20e3));
        Assert.Equal("30000", SiUnit.ToKpa(30e6));
        Assert.True(SiUnit.TryKpaRequired("20", out var pa));
        Assert.Equal(20e3, pa);
        Assert.True(SiUnit.TryKpa("", out var empty));
        Assert.Null(empty);
        Assert.False(SiUnit.TryKpa("x", out _));
    }


    [Fact]
    public void NullableDoubleConverter_EmptyIsNull_ZeroKept()
    {
        var c = new NullableDoubleConverter();
        Assert.Equal("", c.Convert(null, typeof(string), null, CultureInfo.InvariantCulture));
        Assert.Equal("0.01", c.Convert(0.01, typeof(string), null, CultureInfo.InvariantCulture));
        Assert.Null(c.ConvertBack("", typeof(double?), null, CultureInfo.InvariantCulture));
        Assert.Null(c.ConvertBack("  ", typeof(double?), null, CultureInfo.InvariantCulture));
        Assert.Equal(0.0, c.ConvertBack("0", typeof(double?), null, CultureInfo.InvariantCulture));
        Assert.Equal(Binding.DoNothing, c.ConvertBack("0.", typeof(double?), null, CultureInfo.InvariantCulture));
        Assert.Equal(-0.002, c.ConvertBack("-0.002", typeof(double?), null, CultureInfo.InvariantCulture));
    }

    [Fact]
    public void NewPlasticMaterial_IsMohrCoulomb_StoredAsPa()
    {
        var vm = MaterialEditorViewModel.Create(true, 1);
        var m = new MaterialModel { Id = 1 };
        Assert.True(vm.TryWrite(m));
        Assert.Equal(MaterialEditorViewModel.MohrType, m.Type);
        Assert.Equal(30e6, m.E);
        Assert.Equal(20e3, m.C);
        Assert.NotEqual("DruckerPrager", m.Type);
    }

    [Fact]
    public void ChangeMat_StatesAndScript()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_cde_" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = StageTests.Build(dir);
            p.Materials.Add(new MaterialModel { Id = 2, Name = "fill2", Type = "MohrCoulomb", E = 8e6, Nu = 0.3, Rho = 1800, C = 12e3, Phi = 18, Psi = 0 });
            var rid = p.Regions.First().Id;
            p.Stages[1].Items.Add(new StageItemModel { StageId = 11, Kind = "change_mat", TargetId = rid, TargetName = p.Regions.First().Name, Action = "set", Value = 2 });
            var st = StageService.States(p, p.Stages);
            Assert.Empty(st[0].ChangeMat);
            Assert.Equal(2, st[1].ChangeMat[rid]);
            Assert.Equal(2, st[2].ChangeMat[rid]);
            Assert.Empty(StageService.Validate(p, p.Stages));
            var script = new ScriptGenerator().ParamsJson(p);
            Assert.Contains("\"kind\": \"change_mat\"", script);
            Assert.Contains("\"type\": \"MohrCoulomb\"", script);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void HydrostaticAndStageWater_WarnsWhenBothActive()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_hydro_" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = StageTests.Build(dir);
            p.Loads.Add(new LoadModel { Id = 9, Name = "h", Type = "hydrostatic", CaseId = 1, Target = "*", WaterY = -1, GammaW = 9810 });
            Assert.Empty(StageService.WaterOverlapWarnings(p, p.Stages));
            p.Stages[1].Items.Add(new StageItemModel { StageId = 11, Kind = "load", TargetId = 9, TargetName = "h", Action = "activate" });
            var w = StageService.WaterOverlapWarnings(p, p.Stages);
            Assert.NotEmpty(w);
            Assert.Contains("超载+支撑", w[0]);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void PileInterface_PersistsAndEntersScript()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_py_" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(dir);
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            StructService.EnsureTemplates(p);
            var pile = p.StructTemplates.First(t => t.Type == "pile");
            pile.Interface = "spring";
            pile.K = 2e7;
            db.Save(p);
            var q = db.Load(p.DbPath);
            var qp = q.StructTemplates.First(t => t.Type == "pile");
            Assert.Equal("spring", qp.Interface);
            Assert.Equal(2e7, qp.K);
            var built = StageTests.Build(Path.Combine(dir, "b"));
            built.StructTemplates.First(t => t.Type == "strut").Interface = "spring";
            var js = new ScriptGenerator().ParamsJson(built);
            Assert.Contains("\"interface\": \"spring\"", js);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void RecentStore_SkipsUntitled()
    {
        var n = RecentStore.Paths.Count;
        RecentStore.Remember(Path.Combine(Path.GetTempPath(), "Geo2D", "untitled", "project.db"));
        Assert.Equal(n, RecentStore.Paths.Count);
    }

    [Fact]
    public void PropertyPanel_AssignsSoilAndKpa()
    {
        var p = new ProjectData();
        var l = new LineEditService();
        l.AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        p.Materials.Add(new MaterialModel { Id = 4, Name = "fill", E = 10e6 });
        p.Regions[0].MaterialId = 1;
        SoilMaterial.AssignToFaces(p, new[] { p.Regions[0].Id }, 4);
        Assert.Equal(4, p.Regions[0].MaterialId);
        Assert.True(SiUnit.TryKpaRequired("15", out var q));
        Assert.Equal(15e3, q);
    }
}
