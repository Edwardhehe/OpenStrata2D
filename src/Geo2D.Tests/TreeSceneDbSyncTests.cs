using System.IO;
using System.Reflection;
using System.Windows.Media;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 模型树、视口和 project.db 同一时刻一致。
/// 边界和属性提交后立即落库。网格显示读 mesh_* 表。
/// </summary>
public class TreeSceneDbSyncTests
{
    private static string Tmp() => Path.Combine(Path.GetTempPath(), "geo2d_sync_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void Geometry_Tree_Scene_And_Db_Match_After_Create()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateCaseProject("layered_flat_same", dir);
            vm.SideTreeTabIndex = SideTreeLayers.Model;

            var faces = Payloads<RegionModel>(vm, "region");
            var points = Payloads<GeoPoint>(vm, "gpoint");
            var edges = Payloads<GeoEdge>(vm, "gedge");
            Assert.Equal(vm.Project!.Regions.Select(r => r.Id).OrderBy(x => x), faces.Select(r => r.Id).OrderBy(x => x));
            Assert.Equal(vm.Project.Points.Select(p => p.Id).OrderBy(x => x), points.Select(p => p.Id).OrderBy(x => x));
            Assert.Equal(vm.Project.Edges.Select(e => e.Id).OrderBy(x => x), edges.Select(e => e.Id).OrderBy(x => x));
            Assert.True(vm.Scene.RegionLines.Count >= vm.Project.Edges.Count * 2);
            var usedMats = vm.Project.Regions.Select(r => r.MaterialId).Distinct().Count();
            Assert.Equal(usedMats, vm.Scene.Legend.Count);

            var db = new ProjectDbService().Load(vm.Project.DbPath);
            Assert.Equal(vm.Project.Points.Count, db.Points.Count);
            Assert.Equal(vm.Project.Edges.Count, db.Edges.Count);
            Assert.Equal(vm.Project.Regions.Select(r => r.Name).OrderBy(x => x), db.Regions.Select(r => r.Name).OrderBy(x => x));
            Assert.Equal(vm.Project.Materials[0].E, db.Materials[0].E);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void AddBoundary_Updates_Tree_Scene_And_Db_Together()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateCaseProject("layered_flat_same", dir);
            vm.SideTreeTabIndex = SideTreeLayers.Analysis;
            var symbolsBefore = vm.Scene.LineGroups.Sum(g => g.Points.Count);
            var before = vm.Project!.Constraints.Count;

            vm.AddBoundaryCommand.Execute("fixed");
            Assert.Equal(before + 1, vm.Constraints.Count);
            Assert.Equal(vm.Project.Constraints.Select(c => c.Id), Payloads<ConstraintModel>(vm, "constraint").Select(c => c.Id));
            Assert.True(vm.Scene.LineGroups.Sum(g => g.Points.Count) > symbolsBefore);
            var db = new ProjectDbService().Load(vm.Project.DbPath);
            Assert.Equal(vm.Project.Constraints.Select(c => (c.Id, c.Type, c.Target)),
                db.Constraints.Select(c => (c.Id, c.Type, c.Target)));

            vm.Drawing.UndoCommand.Execute(null);
            Assert.Equal(before, vm.Project.Constraints.Count);
            Assert.Equal(before, new ProjectDbService().Load(vm.Project.DbPath).Constraints.Count);

            var again = new MainViewModel { Headless = true };
            again.OpenRecentCommand.Execute(vm.Project.DbPath);
            again.SideTreeTabIndex = SideTreeLayers.Analysis;
            Assert.Equal(before, Payloads<ConstraintModel>(again, "constraint").Count);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Property_Edit_Updates_Tree_And_Db_Together()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateCaseProject("layered_flat_same", dir);
            vm.SideTreeTabIndex = SideTreeLayers.Model;
            var matNode = Flatten(vm).First(n => n.Payload is MaterialModel);
            vm.SelectedNode = matNode;
            vm.ApplyProperty("mat.name", "粉土");
            vm.ApplyProperty("mat.E", "31000");

            Assert.Contains("粉土", Flatten(vm).First(n => n.Payload is MaterialModel).Title);
            Assert.Equal(31e6, vm.Project!.Materials.Single(m => m.Name == "粉土").E);
            var db = new ProjectDbService().Load(vm.Project.DbPath);
            Assert.Equal("粉土", db.Materials.Single(m => m.Name == "粉土").Name);
            Assert.Equal(31e6, db.Materials.Single(m => m.Name == "粉土").E);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Mesh_On_Screen_Follows_Mesh_Tables_Without_Msh()
    {
        var dir = Tmp();
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateCaseProject("layered_flat_same", dir);
            var db = new ProjectDbService();
            db.SaveMeshTables(vm.Project!.DbPath, new MeshTablesData
            {
                Nodes =
                {
                    new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                    new MeshNodeRow { Id = 2, X = 1, Y = 0 },
                    new MeshNodeRow { Id = 3, X = 1, Y = 1 },
                    new MeshNodeRow { Id = 4, X = 0, Y = 1 },
                },
                Elements =
                {
                    new MeshElementRow
                    {
                        Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4,
                        RegionId = vm.Project.Regions[0].Id
                    }
                }
            });

            var again = new MainViewModel { Headless = true };
            again.OpenRecentCommand.Execute(vm.Project.DbPath);
            again.SideTreeTabIndex = SideTreeLayers.Model;

            var display = typeof(MainViewModel).GetField("_mesh", BindingFlags.Instance | BindingFlags.NonPublic)!
                .GetValue(again) as MeshGeometryData;
            var tables = db.LoadMeshTables(vm.Project.DbPath);
            Assert.NotNull(display);
            Assert.Equal(4, display!.NodeCount);
            Assert.Equal(1, display.ElementCount);
            Assert.Equal(4, tables.Nodes.Count);
            Assert.Equal(8, again.Scene.MeshLines.Count);
            var meshNode = Flatten(again).Single(n => n.Category == "mesh");
            Assert.Same(display, meshNode.Payload);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Stored_Colors_Reload_And_Match_Tree_Swatches()
    {
        var dir = Tmp();
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            p.Materials.Add(new MaterialModel
            {
                Id = 1, Name = "clay", Type = "ElasticIsotropic", E = 1e7, Nu = 0.3, Rho = 1800, ColorHex = "#E69F00"
            });
            p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1, FacePropId = 1 });
            p.FaceProps.Add(new FaceProp { Id = 1, Name = "fp", MaterialId = 1, ColorHex = "#CC79A7" });
            p.StructTemplates.Add(new StructTemplate { Id = 1, Name = "wall1", Type = "beam", E = 3e10, ColorHex = "#00C853" });
            db.Save(p);

            var loaded = db.Load(p.DbPath);
            Assert.Equal("#E69F00", loaded.Materials.Single().ColorHex);
            Assert.Equal("#CC79A7", loaded.FaceProps.Single().ColorHex);
            Assert.Equal("#00C853", loaded.StructTemplates.Single().ColorHex);

            var vm = new MainViewModel { Headless = true };
            vm.OpenRecentCommand.Execute(p.DbPath);
            vm.SideTreeTabIndex = SideTreeLayers.Model;
            Assert.Equal(ColorAssign.ParseHex("#E69F00", default), Swatch(vm, "material"));
            Assert.Equal(ColorAssign.ParseHex("#CC79A7", default), Swatch(vm, "faceprop"));
            Assert.Equal(ColorAssign.ParseHex("#00C853", default), Swatch(vm, "stemplate"));
            vm.ViewportColorMode = ViewportColorMode.Material;
            Assert.Contains(vm.Scene.Legend, item => item.Name.Contains("clay") && item.Brush.Color == Swatch(vm, "material"));
            vm.ViewportColorMode = ViewportColorMode.Property;
            Assert.Contains(vm.Scene.Legend, item => item.Name == "fp" && item.Brush.Color == Swatch(vm, "faceprop"));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    private static Color Swatch(MainViewModel vm, string category)
    {
        var node = Flatten(vm).First(n => n.Category == category && n.SwatchBrush != null);
        return ((SolidColorBrush)node.SwatchBrush!).Color;
    }

    private static List<T> Payloads<T>(MainViewModel vm, string category) where T : class =>
        Flatten(vm).Where(n => n.Category == category).Select(n => n.Payload).OfType<T>().ToList();

    private static IEnumerable<TreeNodeViewModel> Flatten(MainViewModel vm)
    {
        foreach (var r in vm.TreeRoots)
            foreach (var n in Walk(r))
                yield return n;
    }

    private static IEnumerable<TreeNodeViewModel> Walk(TreeNodeViewModel n)
    {
        yield return n;
        foreach (var c in n.Children)
            foreach (var x in Walk(c))
                yield return x;
    }
}
