using System.Globalization;
using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

public class SectionDialogTests
{
    private static double Num(string text) =>
        double.Parse(text, NumberStyles.Float, CultureInfo.InvariantCulture);

    [Fact]
    public void Pile_AutoAreaAndInertia_MatchStructService()
    {
        Assert.True(SectionLibrary.TryCompute(SectionLibrary.Pile, 0.8, null, null, null, 1.2, null, null, out var p, out _));
        Assert.Equal(Math.PI * 0.64 / 4 / 1.2, p.APerMeter, 12);
        Assert.Equal(Math.PI * Math.Pow(0.8, 4) / 64 / 1.2, p.IPerMeter, 12);
        Assert.True(p.PerMeter);
        var vm = SectionEditorViewModel.Create(1);
        Assert.Equal("新建截面", vm.Title);
        Assert.Equal("圆桩", vm.Kind!.Label);
        Assert.Equal(Math.PI * 0.64 / 4 / 1.2, vm.Preview!.Value.APerMeter, 12);
        Assert.Equal(vm.Preview.Value.APerMeter, Num(vm.AreaText), 8);
        Assert.Equal(vm.Preview.Value.IPerMeter, Num(vm.InertiaText), 8);
    }

    [Fact]
    public void Wall_Auto_PerMetre()
    {
        Assert.True(SectionLibrary.TryCompute(SectionLibrary.Wall, null, 0.8, null, null, 1, null, null, out var w, out _));
        Assert.Equal(0.8, w.APerMeter, 12);
        Assert.Equal(0.8 * 0.8 * 0.8 / 12, w.IPerMeter, 12);
    }

    [Fact]
    public void Pipe_Annulus_DividedBySpacing()
    {
        const double d = 0.609, tw = 0.016, s = 6;
        var di = d - 2 * tw;
        var a = Math.PI / 4 * (d * d - di * di) / s;
        var i = Math.PI / 64 * (Math.Pow(d, 4) - Math.Pow(di, 4)) / s;
        Assert.True(SectionLibrary.TryCompute(SectionLibrary.Pipe, d, tw, null, null, s, null, null, out var p, out _));
        Assert.Equal(a, p.APerMeter, 12);
        Assert.Equal(i, p.IPerMeter, 12);
        Assert.False(SectionLibrary.TryCompute(SectionLibrary.Pipe, d, d, null, null, s, null, null, out _, out var err));
        Assert.Contains("壁厚", err);
    }

    [Fact]
    public void Rect_Section_NotHandFilledInertia()
    {
        Assert.True(SectionLibrary.TryCompute(SectionLibrary.Rect, null, null, 0.4, 0.6, 1, null, null, out var r, out _));
        Assert.Equal(0.4 * 0.6, r.ASingle, 12);
        Assert.Equal(0.4 * Math.Pow(0.6, 3) / 12, r.ISingle, 12);
        Assert.False(r.PerMeter);
    }

    [Fact]
    public void SpecChange_UpdatesPreview_AcceptWrites_CancelDoesNot()
    {
        var vm = SectionEditorViewModel.Create(2);
        var before = vm.AreaText;
        vm.Diameter = "1";
        Assert.NotEqual(before, vm.AreaText);
        Assert.Equal(Math.PI * 1 / 4 / 1.2, vm.Preview!.Value.APerMeter, 12);
        Assert.Equal(Math.PI * 1 / 64 / 1.2, vm.Preview.Value.IPerMeter, 12);
        var target = new StructSection { Id = 9, Name = "旧", A = 3, I = 4, Type = "wall" };

        Assert.False(SectionEditorViewModel.ShouldCommit(false, vm));
        Assert.False(SectionEditorViewModel.ShouldCommit(null, vm));
        Assert.Equal("旧", target.Name);
        Assert.Equal(3, target.A);

        vm.AcceptCommand.Execute(null);
        Assert.True(SectionEditorViewModel.ShouldCommit(true, vm));
        Assert.True(vm.TryWrite(target));
        Assert.Equal(9, target.Id);
        Assert.Equal("圆桩_2", target.Name);
        Assert.Equal(SectionLibrary.Pile, target.Type);
        Assert.Equal(1, target.D);
        Assert.Equal(1.2, target.Spacing);
        Assert.True(target.PerMeter);
        Assert.Equal(Math.PI / 4 / 1.2, target.A, 12);
        Assert.Equal(Math.PI / 64 / 1.2, target.I, 12);
    }

    [Fact]
    public void Edit_Recalculates_InvalidDoesNotMutate()
    {
        var src = new StructSection { Id = 2, Name = "桩", Type = SectionLibrary.Pile, D = 0.8, Spacing = 1.2 };
        Assert.True(SectionLibrary.TryCompute(SectionLibrary.Pile, 0.8, null, null, null, 1.2, null, null, out var props, out _));
        SectionLibrary.Apply(src, props);
        var vm = SectionEditorViewModel.Edit(src);
        Assert.Equal("编辑截面", vm.Title);
        vm.Diameter = "0.6";
        Assert.Equal(Math.PI * 0.36 / 4 / 1.2, vm.Preview!.Value.APerMeter, 12);
        vm.Diameter = "0";
        var copy = new StructSection { Id = 2, Name = "桩", A = 5, I = 6 };
        Assert.False(vm.TryWrite(copy));
        Assert.Equal(5, copy.A);
        Assert.Equal(6, copy.I);
        Assert.False(vm.Accepted);
        vm.Diameter = "0.5";
        vm.AcceptCommand.Execute(null);
        Assert.True(vm.TryWrite(copy));
        Assert.Equal(0.5, copy.D);
        Assert.Equal(Math.PI * 0.25 / 4 / 1.2, copy.A, 12);
        Assert.Equal(2, copy.Id);
    }

    [Fact]
    public void LegacyTemplate_SplitsGeometry_AndKeepsEquivalent()
    {
        var p = new ProjectData();
        p.StructTemplates.Add(new StructTemplate { Id = 1, Name = "桩", Type = "pile", E = 30e9, D = 0.8, Spacing = 1.2 });
        p.StructTemplates.Add(new StructTemplate { Id = 2, Name = "墙", Type = "wall", E = 30e9, T = 0.8 });
        p.StructTemplates.Add(new StructTemplate { Id = 3, Name = "撑", Type = "strut", E = 206e9, A = 0.03, Spacing = 6, Prestress = 300e3, Element = "truss" });
        SectionLibrary.Adopt(p);
        Assert.Equal(3, p.Sections.Count);
        Assert.Equal(p.Sections[0].Id, p.StructTemplates[0].SectionId);
        Assert.Equal(SectionLibrary.Pile, p.Sections[0].Type);
        Assert.Equal(SectionLibrary.Wall, p.Sections[1].Type);
        Assert.Equal(SectionLibrary.Area, p.Sections[2].Type);
        Assert.Equal(0.03, p.Sections[2].A, 12);
        var pile = StructService.Equivalent(p, p.StructTemplates[0]);
        Assert.Equal(Math.PI * 0.64 / 4 / 1.2, pile.A, 12);
        Assert.Equal(Math.PI * Math.Pow(0.8, 4) / 64 / 1.2, pile.I, 12);
        Assert.Equal(30e9, pile.E, 6);
        Assert.Equal(0.2, pile.Nu);
        Assert.Equal(2500, pile.Rho);
        var wall = StructService.Equivalent(p, p.StructTemplates[1]);
        Assert.Equal(0.8, wall.A, 12);
        Assert.Equal(0.512 / 12, wall.I, 12);
        var strut = StructService.Equivalent(p, p.StructTemplates[2]);
        Assert.Equal(0.005, strut.A, 12);
        Assert.Equal(-50e3, strut.Prestress, 6);
        Assert.Equal(0.3, strut.Nu);
        Assert.Equal(7850, strut.Rho);
        var n = p.Sections.Count;
        var mats = p.Materials.Count;
        SectionLibrary.Adopt(p);
        Assert.Equal(n, p.Sections.Count);
        Assert.Equal(mats, p.Materials.Count);
    }

    [Fact]
    public void Section_RoundTrip_Sqlite()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_sec_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            StructService.EnsureTemplates(p);
            p.StructTemplates[0].Spacing = 1.7;
            db.Save(p);
            var q = db.Load(p.DbPath);
            Assert.Equal(p.Sections.Count, q.Sections.Count);
            Assert.Equal(p.StructTemplates[0].SectionId, q.StructTemplates[0].SectionId);
            Assert.Equal(p.StructTemplates[0].MaterialId, q.StructTemplates[0].MaterialId);
            Assert.Equal(1.7, q.StructTemplates[0].Spacing, 12);
            var sec = q.Sections.Single(s => s.Id == q.StructTemplates[0].SectionId);
            Assert.Equal(SectionLibrary.Pile, sec.Type);
            Assert.Equal(0.8, sec.D);
            Assert.True(sec.PerMeter);
            Assert.Equal(Math.PI * 0.64 / 4 / 1.2, sec.A, 12);
            var eq = StructService.Equivalent(q, q.StructTemplates.First(t => t.Type == "strut"));
            Assert.Equal(0.0298 / 6, eq.A, 10);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
