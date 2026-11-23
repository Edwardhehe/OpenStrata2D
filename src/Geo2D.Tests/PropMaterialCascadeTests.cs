using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>属性↔材料挂钩：改属性材料后，已挂该属性的网格材料快照/导出立即同步。</summary>
public class PropMaterialCascadeTests
{
    private static string Tmp() => Path.Combine(Path.GetTempPath(), "geo2d_prop_cascade_" + Guid.NewGuid().ToString("N"));

    private static void SyncBack(MainViewModel vm) =>
        typeof(MainViewModel).GetMethod("SyncBack", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, null);

    private static void RefreshPropItems(MainViewModel vm) =>
        typeof(MainViewModel).GetMethod("RefreshPropItems", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .Invoke(vm, null);

    [Fact]
    public void CascadeFacePropMaterial_Updates_Only_Regions_With_That_FacePropId()
    {
        var regions = new List<RegionModel>
        {
            new() { Id = 1, Name = "a", FacePropId = 10, MaterialId = 1 },
            new() { Id = 2, Name = "b", FacePropId = 10, MaterialId = 1 },
            new() { Id = 3, Name = "c", FacePropId = 20, MaterialId = 1 },
            new() { Id = 4, Name = "d", FacePropId = null, MaterialId = 1 },
        };
        var n = PropertyListService.CascadeFacePropMaterial(regions, 10, 99);
        Assert.Equal(2, n);
        Assert.Equal(99, regions[0].MaterialId);
        Assert.Equal(99, regions[1].MaterialId);
        Assert.Equal(1, regions[2].MaterialId);
        Assert.Equal(1, regions[3].MaterialId);
        Assert.Equal(0, PropertyListService.CascadeFacePropMaterial(regions, 10, 99));
    }

    [Fact]
    public void EditFace_Material_Cascades_To_Regions_And_ScriptGenerator()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            Assert.NotNull(vm.Project);

            vm.Materials.Add(new MaterialModel { Id = 2, Name = "sand", Type = "ElasticIsotropic", E = 50e6, Nu = 0.3, Rho = 1900 });
            // 矩形自重工程打开时已把旧面材料迁成二维属性；复用它，避免再插入同 Id 造成主键冲突。
            var fp = vm.FaceProps.FirstOrDefault()
                ?? new FaceProp { Id = 1, Name = "PS1", MaterialId = 1 };
            if (!vm.FaceProps.Contains(fp))
            {
                fp.Id = vm.FaceProps.Count == 0 ? 1 : vm.FaceProps.Max(f => f.Id) + 1;
                vm.FaceProps.Add(fp);
            }
            fp.MaterialId = 1;
            fp.Name = "PS1";
            var fpId = fp.Id;
            foreach (var r in vm.Regions)
            {
                r.FacePropId = fpId;
                r.MaterialId = 1;
            }
            SyncBack(vm);
            RefreshPropItems(vm);

            vm.AskFaceProp = editor =>
            {
                editor.Material = vm.Materials.First(m => m.Id == 2);
                editor.AcceptCommand.Execute(null);
                return true;
            };
            vm.SelectedProp = vm.PropItems.First(x => x.Dim == "2d" && x.Id == fpId);
            vm.EditPropCommand.Execute(null);

            Assert.Equal(2, vm.FaceProps.First(f => f.Id == fpId).MaterialId);
            Assert.All(vm.Regions.Where(r => r.FacePropId == fpId), r => Assert.Equal(2, r.MaterialId));
            Assert.All(vm.Project!.Regions.Where(r => r.FacePropId == fpId), r => Assert.Equal(2, r.MaterialId));

            var root = ExtractParamsJson(new ScriptGenerator().ParamsJson(vm.Project!));
            var regions = root["regions"]!.AsArray();
            Assert.Contains(regions, r => (long?)r!["material_id"] == 2);
            Assert.DoesNotContain(regions, r => (long?)r!["id"] == vm.Regions[0].Id && (long?)r!["material_id"] == 1);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void EditLine_Material_Syncs_Template_E_And_Script_Equivalent()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            vm.Materials.Add(new MaterialModel
            {
                Id = 10, Name = "steel_A", Type = "ElasticIsotropic", E = 200e9, Nu = 0.3, Rho = 7850, Notes = "struct"
            });
            vm.Materials.Add(new MaterialModel
            {
                Id = 11, Name = "steel_B", Type = "ElasticIsotropic", E = 210e9, Nu = 0.3, Rho = 7850, Notes = "struct"
            });
            vm.Sections.Add(new StructSection { Id = 1, Name = "B1", Type = "rect", B = 0.3, H = 0.5, A = 0.15, I = 0.003125, Spacing = 1 });
            var tpl = new StructTemplate
            {
                Id = 1, Name = "beam1", Type = "beam", Element = "beam",
                SectionId = 1, MaterialId = 10, E = 200e9, Spacing = 1, A = 0.15, I = 0.003125
            };
            vm.StructTemplates.Add(tpl);
            vm.Project!.StructMembers.Add(new StructMember { Id = 1, Name = "M1", TemplateId = 1, EdgesJson = "[]" });
            SyncBack(vm);
            RefreshPropItems(vm);

            vm.AskLineProp = editor =>
            {
                editor.BeamMaterial = vm.Materials.First(m => m.Id == 11);
                editor.AcceptCommand.Execute(null);
                return true;
            };
            vm.SelectedProp = vm.PropItems.First(x => x.Dim == "1d" && x.Id == 1);
            vm.EditPropCommand.Execute(null);

            Assert.Equal(11, tpl.MaterialId);
            Assert.Equal(210e9, tpl.E);
            Assert.Equal(210e9, StructService.Equivalent(vm.Project!, tpl).E);

            var root = ExtractParamsJson(new ScriptGenerator().ParamsJson(vm.Project!));
            var members = root["structs"]!.AsArray();
            var m0 = Assert.Single(members, x => (long?)x!["id"] == 1);
            Assert.Equal(210e9, (double?)m0!["E"]);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void SyncLinePropMaterial_Copies_E_From_Linked_Material()
    {
        var tpl = new StructTemplate { MaterialId = 3, E = 1 };
        var mats = new[] { new MaterialModel { Id = 3, E = 123.0 } };
        Assert.True(PropertyListService.SyncLinePropMaterial(tpl, mats));
        Assert.Equal(123.0, tpl.E);
        Assert.False(PropertyListService.SyncLinePropMaterial(tpl, mats));
    }

    private static JsonNode ExtractParamsJson(string script) => JsonNode.Parse(script)!;
}