using System.IO;

using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>工程树右键删除：分析树约束 / 模型树材料等。</summary>
public class TreeDeleteFromTreeTests
{
    private static MainViewModel ReadyVm()
    {
        var vm = new MainViewModel { Headless = true, Project = new ProjectData() };
        vm.AskConfirmDelete = _ => true;
        return vm;
    }

    private static void Sta(Action body)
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

    private static void Rebuild(MainViewModel vm, ProjectData p)
    {
        typeof(MainViewModel).GetMethod("RebuildTree", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(vm, new object?[] { p, null });
    }

    [Fact]
    public void CanDeleteFromTree_Leaves_And_Folders()
    {
        var leaf = new TreeNodeViewModel("c", "constraint", new ConstraintModel { Id = 1, Name = "约束-1" });
        Assert.True(MainViewModel.CanDeleteFromTree(leaf));
        var group = new TreeNodeViewModel("g", "constraint", "边界组1");
        Assert.True(MainViewModel.CanDeleteFromTree(group));
        var root = new TreeNodeViewModel("边界 (2)", "constraint");
        Assert.False(MainViewModel.CanDeleteFromTree(root));
        var folder = new TreeNodeViewModel("边 (3)", "gedge", "几何组1");
        Assert.False(MainViewModel.CanDeleteFromTree(folder));
        var mat = new TreeNodeViewModel("m", "material", new MaterialModel { Id = 1, Name = "soil" });
        Assert.True(MainViewModel.CanDeleteFromTree(mat));
        var edge = new TreeNodeViewModel("E1", "gedge", new GeoEdge { Id = 1 });
        Assert.True(MainViewModel.CanDeleteFromTree(edge));
        var acRoot = new TreeNodeViewModel("分析工况 (1)", "acase");
        Assert.False(MainViewModel.CanDeleteFromTree(acRoot));
        var acLeaf = new TreeNodeViewModel("静力 · A", "acase", new AnalysisCaseModel { Id = 2, Name = "A" });
        Assert.True(MainViewModel.CanDeleteFromTree(acLeaf));
    }

    [Fact]
    public void DeleteFromTree_Constraint_And_BoundGroup()
    {
        Sta(() =>
        {
            var vm = ReadyVm();
            var p = vm.Project!;
            p.Constraints.Add(new ConstraintModel { Id = 1, Name = "约束-1", Type = "fixed", Target = "E1", Group = "边界组1" });
            p.Constraints.Add(new ConstraintModel { Id = 2, Name = "约束-2", Type = "fix_ux", Target = "E1", Group = "边界组1" });
            p.Constraints.Add(new ConstraintModel { Id = 3, Name = "约束-3", Type = "fix_uy", Target = "E2", Group = "边界组2" });
            vm.Constraints.Clear();
            foreach (var c in p.Constraints) vm.Constraints.Add(c);
            vm.SideTreeTabIndex = SideTreeLayers.Analysis;
            Rebuild(vm, p);

            var cRoot = Assert.Single(vm.TreeRoots, r => r.Category == "constraint");
            var g1 = Assert.Single(cRoot.Children, c => c.Payload as string == "边界组1");
            var leaf = Assert.Single(g1.Children, c => c.Payload is ConstraintModel cm && cm.Id == 2);
            vm.DeleteFromTreeCommand.Execute(leaf);
            Assert.DoesNotContain(vm.Constraints, c => c.Id == 2);
            Assert.Equal(2, vm.Constraints.Count);

            Rebuild(vm, vm.Project!);
            cRoot = Assert.Single(vm.TreeRoots, r => r.Category == "constraint");
            g1 = Assert.Single(cRoot.Children, c => c.Payload as string == "边界组1");
            vm.DeleteFromTreeCommand.Execute(g1);
            Assert.DoesNotContain(vm.Constraints, c => c.Group == "边界组1");
            Assert.Single(vm.Constraints);
            Assert.Equal(3, vm.Constraints[0].Id);
        });
    }

    [Fact]
    public void DeleteFromTree_Material_ModelTree()
    {
        Sta(() =>
        {
            var vm = ReadyVm();
            var p = vm.Project!;
            p.Materials.Add(new MaterialModel { Id = 1, Name = "soil_a", Type = "ElasticIsotropic", E = 1e7, Nu = 0.3, Rho = 1800 });
            p.Materials.Add(new MaterialModel { Id = 2, Name = "soil_b", Type = "ElasticIsotropic", E = 2e7, Nu = 0.3, Rho = 1900 });
            vm.Materials.Clear();
            foreach (var m in p.Materials) vm.Materials.Add(m);
            vm.SideTreeTabIndex = SideTreeLayers.Model;
            Rebuild(vm, p);

            var mats = Assert.Single(vm.TreeRoots, r => r.Category == "material");
            var leaf = Assert.Single(mats.Children, c => c.Payload is MaterialModel m && m.Id == 1);
            Assert.True(MainViewModel.CanDeleteFromTree(leaf));
            vm.DeleteFromTreeCommand.Execute(leaf);
            Assert.DoesNotContain(vm.Materials, m => m.Id == 1);
            Assert.Single(vm.Materials);
            Assert.Equal("soil_b", vm.Materials[0].Name);
            Assert.Equal(SideTreeLayers.Model, vm.SideTreeTabIndex);
            Assert.Contains(vm.TreeRoots, r => r.Category == "material");
            Assert.DoesNotContain(vm.TreeRoots, r => r.Category == "constraint" || r.Category == "acase");
        });
    }

    /// <summary>粘滞 BoundDialogMode 下删材料：仍停在模型树，并选中剩余材料。</summary>
    [Fact]
    public void DeleteFromTree_Material_KeepsModelTab_WhenBoundDialogModeSticky()
    {
        Sta(() =>
        {
            var vm = ReadyVm();
            var p = vm.Project!;
            p.Materials.Add(new MaterialModel { Id = 1, Name = "soil_a", Type = "ElasticIsotropic", E = 1e7, Nu = 0.3, Rho = 1800 });
            p.Materials.Add(new MaterialModel { Id = 2, Name = "soil_b", Type = "ElasticIsotropic", E = 2e7, Nu = 0.3, Rho = 1900 });
            vm.Materials.Clear();
            foreach (var m in p.Materials) vm.Materials.Add(m);
            vm.BoundDialogMode = "constraint"; // 模拟关窗前未清 mode
            vm.SideTreeTabIndex = SideTreeLayers.Model;
            Rebuild(vm, p);

            var mats = Assert.Single(vm.TreeRoots, r => r.Category == "material");
            var leaf = Assert.Single(mats.Children, c => c.Payload is MaterialModel m && m.Id == 1);
            vm.DeleteFromTreeCommand.Execute(leaf);

            Assert.Equal(SideTreeLayers.Model, vm.SideTreeTabIndex);
            Assert.DoesNotContain(vm.Materials, m => m.Id == 1);
            Assert.NotNull(vm.SelectedNode);
            Assert.Equal("material", vm.SelectedNode!.Category);
            Assert.True(vm.SelectedNode.Payload is MaterialModel mm && mm.Id == 2
                        || vm.SelectedNode.Payload == null);
        });
    }

    [Fact]
    public void DeleteFromTree_Load_Leaf()
    {
        Sta(() =>
        {
            var vm = ReadyVm();
            var p = vm.Project!;
            p.Cases.Add(new LoadCaseModel { Id = 1, Name = "工况1", Stage = 1 });
            p.Loads.Add(new LoadModel { Id = 1, Name = "edge_1", Type = "edge_pressure", Target = "E1", CaseId = 1, Group = "荷载组1", Q1 = 100, Q2 = 100 });
            vm.Cases.Clear(); foreach (var c in p.Cases) vm.Cases.Add(c);
            vm.Loads.Clear(); foreach (var l in p.Loads) vm.Loads.Add(l);
            vm.SideTreeTabIndex = SideTreeLayers.Analysis;
            Rebuild(vm, p);

            var lRoot = Assert.Single(vm.TreeRoots, r => r.Category == "load");
            var g = Assert.Single(lRoot.Children, c => c.Payload as string == "荷载组1");
            var leaf = Assert.Single(g.Children);
            vm.DeleteFromTreeCommand.Execute(leaf);
            Assert.Empty(vm.Loads);
        });
    }

    /// <summary>分析树：右键删除分析工况，工程数据与树同步，激活工况清空；取消确认则保留。</summary>
    [Fact]
    public void DeleteFromTree_AnalysisCase_RemovesDataAndTree()
    {
        Sta(() =>
        {
            var vm = ReadyVm();
            var p = vm.Project!;
            p.AnalysisCases.Add(new AnalysisCaseModel { Id = 1, Name = "静力一", SolutionType = "static" });
            p.AnalysisCases.Add(new AnalysisCaseModel { Id = 2, Name = "开挖", SolutionType = "staged", StageSetId = 3 });
            p.ActiveAnalysisCaseId = 2;
            vm.SideTreeTabIndex = SideTreeLayers.Analysis;
            Rebuild(vm, p);

            var root = Assert.Single(vm.TreeRoots, r => r.Category == "acase");
            Assert.Equal(2, root.Children.Count);
            Assert.False(MainViewModel.CanDeleteFromTree(root));
            var keep = Assert.Single(root.Children, c => c.Payload is AnalysisCaseModel m && m.Id == 1);
            var del = Assert.Single(root.Children, c => c.Payload is AnalysisCaseModel m && m.Id == 2);
            Assert.True(MainViewModel.CanDeleteFromTree(del));

            vm.AskConfirmDelete = _ => false;
            vm.DeleteFromTreeCommand.Execute(del);
            Assert.Equal(2, vm.Project!.AnalysisCases.Count);
            Assert.Equal(2L, vm.Project.ActiveAnalysisCaseId);

            vm.AskConfirmDelete = _ => true;
            vm.DeleteFromTreeCommand.Execute(del);
            Assert.DoesNotContain(vm.Project.AnalysisCases, c => c.Id == 2);
            Assert.Null(vm.Project.ActiveAnalysisCaseId);
            Assert.Single(vm.Project.AnalysisCases);
            Assert.Equal(1, vm.Project.AnalysisCases[0].Id);

            root = Assert.Single(vm.TreeRoots, r => r.Category == "acase");
            Assert.Single(root.Children);
            Assert.Equal(1L, Assert.IsType<AnalysisCaseModel>(root.Children[0].Payload).Id);
            Assert.True(MainViewModel.CanDeleteFromTree(keep = root.Children[0]));

            vm.DeleteFromTreeCommand.Execute(keep);
            Assert.Empty(vm.Project.AnalysisCases);
            Assert.Null(vm.Project.ActiveAnalysisCaseId);
            root = Assert.Single(vm.TreeRoots, r => r.Category == "acase");
            Assert.Empty(root.Children);
        });
    }


    /// <summary>模型树：右键删除土体网格组，清 MeshGroup、删 FE 单元，树与库一致消失。</summary>
    [Fact]
    public void DeleteFromTree_MeshGroup_Soil_RemovesGroupAndMesh()
    {
        Sta(() =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "geo2d_del_mg_soil_" + Guid.NewGuid().ToString("N"));
            try
            {
                var db = new ProjectDbService();
                var p = db.CreateNew(dir);
                p.Regions.Add(new RegionModel { Id = 1, Name = "clay", MeshGroup = "土体", MeshElement = "quad" });
                p.Regions.Add(new RegionModel { Id = 2, Name = "rock", MeshGroup = "岩体", MeshElement = "tri" });
                p.MeshMap.Add(new GeoMeshMap { Dim = 2, GeoId = 1, NodeCount = 4, NodeIdsJson = "[1,2,3,4]" });
                p.MeshMap.Add(new GeoMeshMap { Dim = 2, GeoId = 2, NodeCount = 3, NodeIdsJson = "[5,6,7]" });
                MeshControlService.BuildGroupMap(p);
                db.Save(p);
                db.SaveMeshTables(p.DbPath, new MeshTablesData
                {
                    Nodes =
                    {
                        new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                        new MeshNodeRow { Id = 2, X = 1, Y = 0 },
                        new MeshNodeRow { Id = 3, X = 1, Y = 1 },
                        new MeshNodeRow { Id = 4, X = 0, Y = 1 },
                        new MeshNodeRow { Id = 5, X = 2, Y = 0 },
                        new MeshNodeRow { Id = 6, X = 3, Y = 0 },
                        new MeshNodeRow { Id = 7, X = 2, Y = 1 },
                    },
                    Elements =
                    {
                        new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1, MeshGroup = "土体" },
                        new MeshElementRow { Id = 2, ElemType = "tri", N1 = 5, N2 = 6, N3 = 7, RegionId = 2, MeshGroup = "岩体" },
                    }
                });

                var vm = new MainViewModel { Headless = true };
                // 与打开工程一致：ApplyProject 会 Reset(Regions/...)，避免 CommitProject.SyncBack 用空列表覆盖 Project.Regions
                typeof(MainViewModel).GetMethod("ApplyProject", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                    .Invoke(vm, new object?[] { db.Load(p.DbPath) });
                vm.AskConfirmDelete = _ => true;
                vm.SideTreeTabIndex = SideTreeLayers.Model;
                Rebuild(vm, vm.Project!);

                var gRoot = Assert.Single(vm.TreeRoots, r => r.Category == "meshgroup");
                var soil = Assert.Single(gRoot.Children, c => c.Payload as string == "土体");
                Assert.True(MainViewModel.CanDeleteFromTree(soil));
                var clayId = vm.Project!.Regions.Single(r => r.Name == "clay").Id;
                var rockId = vm.Project.Regions.Single(r => r.Name == "rock").Id;
                vm.DeleteFromTreeCommand.Execute(soil);

                // CommitProject/落库后仍按名称定位（CreateNew/Load 可能重分配 Id）
                var clay = Assert.Single(vm.Project!.Regions, r => r.Name == "clay");
                var rock = Assert.Single(vm.Project.Regions, r => r.Name == "rock");
                Assert.Null(clay.MeshGroup);
                Assert.Equal("岩体", rock.MeshGroup);
                Assert.DoesNotContain(MeshControlService.CatalogNames(vm.Project), n => n == "土体");
                Rebuild(vm, vm.Project);
                gRoot = Assert.Single(vm.TreeRoots, r => r.Category == "meshgroup");
                Assert.DoesNotContain(gRoot.Children, c => c.Payload as string == "土体");
                Assert.Contains(gRoot.Children, c => c.Payload as string == "岩体");

                var tables = db.LoadMeshTables(vm.Project.DbPath);
                Assert.DoesNotContain(tables.Elements, e => e.MeshGroup == "土体" || e.RegionId == clayId);
                Assert.Single(tables.Elements);
                Assert.Equal("岩体", tables.Elements[0].MeshGroup);
                Assert.Equal(rockId, tables.Elements[0].RegionId);
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });
    }

    /// <summary>模型树：右键删除结构「支护」组，删除组内梁构件，组从树与目录消失。</summary>
    [Fact]
    public void DeleteFromTree_MeshGroup_SupportStruct_DeletesMembers()
    {
        Sta(() =>
        {
            var vm = ReadyVm();
            var p = vm.Project!;
            p.StructTemplates.Add(new StructTemplate { Id = 1, Name = "梁模板", Type = "beam", E = 30e9, A = 0.01, I = 1e-4 });
            p.StructMembers.Add(new StructMember { Id = 1, Name = "梁1", TemplateId = 1, Group = "支护", EdgesJson = "[1]" });
            p.StructMembers.Add(new StructMember { Id = 2, Name = "梁2", TemplateId = 1, Group = "支护", EdgesJson = "[2]" });
            p.StructMembers.Add(new StructMember { Id = 3, Name = "板带", TemplateId = 1, Group = "其他", EdgesJson = "[3]" });
            vm.SideTreeTabIndex = SideTreeLayers.Model;
            Rebuild(vm, p);

            var gRoot = Assert.Single(vm.TreeRoots, r => r.Category == "meshgroup");
            var support = Assert.Single(gRoot.Children, c => c.Payload as string == "支护");
            Assert.True(MainViewModel.CanDeleteFromTree(support));
            vm.DeleteFromTreeCommand.Execute(support);

            Assert.DoesNotContain(vm.Project!.StructMembers, m => m.Group == "支护");
            Assert.DoesNotContain(vm.Project.StructMembers, m => m.Id is 1 or 2);
            Assert.Single(vm.Project.StructMembers);
            Assert.Equal("其他", vm.Project.StructMembers[0].Group);
            Assert.DoesNotContain(MeshControlService.CatalogNames(vm.Project), n => n == "支护");
            Rebuild(vm, vm.Project);
            gRoot = Assert.Single(vm.TreeRoots, r => r.Category == "meshgroup");
            Assert.DoesNotContain(gRoot.Children, c => c.Payload as string == "支护");
        });
    }

    /// <summary>网格组被施工阶段激活列表引用时：阻止删除并保留组与阶段项（明确反馈，不静默）。</summary>
    [Fact]
    public void DeleteFromTree_MeshGroup_BlockedWhenStageReferences()
    {
        Sta(() =>
        {
            var vm = ReadyVm();
            var p = vm.Project!;
            p.Regions.Add(new RegionModel { Id = 1, Name = "clay", MeshGroup = "土体" });
            p.Stages.Add(new StageModel
            {
                Id = 1, Name = "开挖", Seq = 1,
                Items =
                {
                    new StageItemModel { StageId = 1, Kind = "group", TargetName = "土体", Action = "deactivate" }
                }
            });
            vm.SideTreeTabIndex = SideTreeLayers.Model;
            Rebuild(vm, p);

            var gRoot = Assert.Single(vm.TreeRoots, r => r.Category == "meshgroup");
            var soil = Assert.Single(gRoot.Children, c => c.Payload as string == "土体");
            string? lastConfirm = null;
            vm.AskConfirmDelete = msg => { lastConfirm = msg; return true; };
            vm.DeleteFromTreeCommand.Execute(soil);

            Assert.Null(lastConfirm); // 未走到确认框，已因阶段引用拦截
            Assert.Equal("土体", vm.Project!.Regions[0].MeshGroup);
            Assert.Single(vm.Project.Stages[0].Items);
            Assert.Equal("土体", vm.Project.Stages[0].Items[0].TargetName);
            Assert.Contains(MeshControlService.CatalogNames(vm.Project), n => n == "土体");
            Assert.Contains("开挖", vm.StatusText);
        });
    }

}
