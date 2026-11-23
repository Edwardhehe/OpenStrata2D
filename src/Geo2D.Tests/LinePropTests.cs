using System.IO;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

public class LinePropTests
{
    [Fact]
    public void TrussRect_StoresSingleArea_SpacingOnTemplate()
    {
        Assert.True(LinePropEditorViewModel.TryMake("truss", "rect", 0.2, 0.4, 0, 2, "桁架", null, 200e9,
            out var sec, out var tpl, out var err), err);
        Assert.Equal(SectionLibrary.Rect, sec.Type);
        Assert.Equal(0.08, sec.A, 12);
        Assert.Equal(0.2 * 0.4 * 0.4 * 0.4 / 12, sec.I, 12);
        Assert.False(sec.PerMeter);
        Assert.Equal("strut", tpl.Type);
        Assert.Equal("truss", tpl.Element);
        Assert.Equal(2, tpl.Spacing);
        sec.Id = 1;
        tpl.SectionId = 1;
        var p = new ProjectData();
        p.Sections.Add(sec);
        var eq = StructService.Equivalent(p, tpl);
        Assert.Equal(0.04, eq.A, 12);
        Assert.False(eq.Shared);
    }

    [Fact]
    public void BeamCircle_Inertia_SharedWithSoil()
    {
        Assert.True(LinePropEditorViewModel.TryMake("beam", "circle", 0, 0, 0.5, 1, "梁", 3, 30e9,
            out var sec, out var tpl, out var err), err);
        Assert.Equal(SectionLibrary.Circle, sec.Type);
        Assert.Equal(Math.PI * 0.25 / 4, sec.A, 12);
        Assert.Equal(Math.PI * Math.Pow(0.5, 4) / 64, sec.I, 12);
        Assert.Equal("beam", tpl.Type);
        Assert.Equal(3, tpl.MaterialId);
        var p = new ProjectData();
        sec.Id = 1;
        tpl.SectionId = 1;
        p.Sections.Add(sec);
        p.StructTemplates.Add(tpl);
        var eq = StructService.Equivalent(p, tpl);
        Assert.True(eq.Shared);
        Assert.Equal(sec.I, eq.I, 12);
    }


    [Fact]
    public void AssignTemplate_UsesExistingBeam()
    {
        var p = new ProjectData();
        var c = new DrawingController(new LineEditService(), () => p, _ => { }) { PixelSize = 0.01 };
        var id = c.Service.AddCurve(p, new Curve(new(0, 0), new(3, 0)));
        Assert.True(LinePropEditorViewModel.TryMake("beam", "rect", 0.2, 0.4, 0, 1, "B", null, 30e9,
            out var sec, out var tpl, out _));
        sec.Id = 1;
        tpl.Id = 1;
        tpl.SectionId = 1;
        p.Sections.Add(sec);
        p.StructTemplates.Add(tpl);
        c.Selection.Add(id);
        Assert.True(c.AssignTemplate(1));
        Assert.Equal(1, Assert.Single(p.StructMembers).TemplateId);
        Assert.Empty(c.Selection);
    }

    [Fact]
    public void TopBar_Number_Color_SharedName_And_Tabs()
    {
        var mats = new List<MaterialModel>
        {
            new() { Id = 1, Name = "steel", E = 200e9 },
            new() { Id = 2, Name = "conc", E = 30e9 }
        };
        var created = LinePropEditorViewModel.Create(mats, colorIndex: 2);
        Assert.Equal("", created.NumberText);
        Assert.True(created.CanEditColor);
        Assert.Equal(0, created.KindIndex);
        Assert.Equal(2, created.Materials.Count);
        Assert.Contains(created.Materials, m => m.Name == "steel");
        Assert.False(string.IsNullOrWhiteSpace(created.Name));

        var tpl = new StructTemplate { Id = 9, Name = "B1", Type = "beam", Spacing = 1.5, MaterialId = 2, E = 30e9 };
        var sec = new StructSection { Id = 1, Type = SectionLibrary.Rect, B = 0.2, H = 0.4, A = 0.08, I = 0.001 };
        var edit = LinePropEditorViewModel.Edit(tpl, sec, mats, colorIndex: 1);
        Assert.Equal("9", edit.NumberText);
        Assert.Equal(1, edit.KindIndex);
        Assert.Equal("B1", edit.Name);
        Assert.Equal(2, edit.BeamMaterial?.Id);
        Assert.Equal("1.5", edit.BeamSpacing);
    }

    [Fact]
    public void Apply_DoesNotClose_ButRaisesEvent()
    {
        var vm = LinePropEditorViewModel.Create(Array.Empty<MaterialModel>());
        vm.Name = "T1";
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
    public void Accept_ExportsSharedName_CancelDoesNotAccept()
    {
        var mats = new[] { new MaterialModel { Id = 5, Name = "S", E = 210e9 } };
        var vm = LinePropEditorViewModel.Create(mats);
        vm.Name = "MainTruss";
        vm.TrussMaterial = mats[0];
        vm.TrussShape = "rect";
        vm.TrussB = "0.1";
        vm.TrussH = "0.2";
        vm.TrussSpacing = "2";
        Assert.False(LinePropEditorViewModel.ShouldCommit(false, vm));
        Assert.False(LinePropEditorViewModel.ShouldCommit(null, vm));
        vm.AcceptCommand.Execute(null);
        Assert.True(LinePropEditorViewModel.ShouldCommit(true, vm));
        Assert.True(vm.TryExport(out var sec, out var tpl, out var err), err);
        Assert.Equal("MainTruss", tpl.Name);
        Assert.Equal("MainTruss", sec.Name);
        Assert.Equal("strut", tpl.Type);
        Assert.Equal(5, tpl.MaterialId);
        Assert.Equal(210e9, tpl.E);
    }

    [Fact]
    public void NotifyAssignedId_UpdatesNumberAndColor()
    {
        var vm = LinePropEditorViewModel.Create(Array.Empty<MaterialModel>(), colorIndex: 0);
        Assert.Equal("", vm.NumberText);
        vm.NotifyAssignedId(42, 3);
        Assert.False(vm.IsNew);
        Assert.Equal("42", vm.NumberText);
        Assert.NotNull(vm.ColorBrush);
    }

    [Fact]
    public void BeamTab_ExportsInertia_TrussClearsI()
    {
        var vm = LinePropEditorViewModel.Create(Array.Empty<MaterialModel>());
        vm.Name = "BeamA";
        vm.KindIndex = 1;
        vm.BeamShape = "circle";
        vm.BeamD = "0.4";
        vm.BeamSpacing = "1";
        Assert.True(vm.TryExport(out var sec, out var tpl, out var err), err);
        Assert.Equal("beam", tpl.Type);
        Assert.Equal(sec.I, tpl.I);
        Assert.True(tpl.I > 0);

        vm.KindIndex = 0;
        vm.Name = "TrussA";
        vm.TrussShape = "rect";
        vm.TrussB = "0.2";
        vm.TrussH = "0.3";
        Assert.True(vm.TryExport(out _, out var truss, out err), err);
        Assert.Equal("strut", truss.Type);
        Assert.Equal(0, truss.I);
    }


    [Fact]
    public void Typing_0_dot_8_Keeps_Incomplete_Decimal_Then_Parses()
    {
        var vm = LinePropEditorViewModel.Create(Array.Empty<MaterialModel>());
        vm.TrussShape = "circle";
        vm.TrussD = "0";
        Assert.Equal("0", vm.TrussD);
        vm.TrussD = "0."; // 中间态不得被回写成 "0"
        Assert.Equal("0.", vm.TrussD);
        Assert.True(NumericText.IsIncomplete(vm.TrussD));
        vm.TrussD = "0.8";
        Assert.Equal("0.8", vm.TrussD);
        Assert.Equal(0.8, vm.TrussDValue, 12);
        Assert.True(vm.TryExport(out var sec, out _, out var err), err);
        Assert.Equal(0.8, sec.D);
    }

    [Fact]
    public void Typing_Comma_Decimal_Accepted()
    {
        var vm = LinePropEditorViewModel.Create(Array.Empty<MaterialModel>());
        vm.TrussShape = "circle";
        vm.TrussD = "0,8";
        Assert.Equal(0.8, vm.TrussDValue, 12);
        Assert.True(NumericText.TryParse(vm.TrussD, out var v));
        Assert.Equal(0.8, v, 12);
    }
}
