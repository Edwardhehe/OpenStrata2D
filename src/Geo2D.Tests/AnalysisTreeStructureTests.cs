using System.Reflection;
using System.Threading;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>分析树：荷载组→边界组→施工阶段组→分析工况；阶段组只列组名；树标签无 @目标。</summary>
public class AnalysisTreeStructureTests
{
    static void Rebuild(MainViewModel vm, ProjectData p)
    {
        typeof(MainViewModel).GetMethod("RebuildTree", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(vm, new object?[] { p, null });
    }

    static ProjectData Sample()
    {
        var p = new ProjectData();
        p.StageSets.Add(new StageSetModel { Id = 3, Name = "开挖组", Seq = 0, GroupType = StageSetGroupTypes.Stress });
        p.StageSets.Add(new StageSetModel { Id = 9, Name = "渗流组", Seq = 1, GroupType = StageSetGroupTypes.Seepage });
        p.Stages.Add(new StageModel { Id = 1, Name = "初始", Seq = 0, StageSetId = 3 });
        p.Stages.Add(new StageModel { Id = 2, Name = "开挖", Seq = 1, StageSetId = 3 });
        p.Stages[1].Items.Add(new StageItemModel { StageId = 2, Kind = "mesh", TargetName = "土", Action = "deactivate" });
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "底固支", Type = "fixed", Target = "E4", Group = "边界组A" });
        p.Loads.Add(new LoadModel { Id = 1, Name = "面压", Type = "edge_pressure", Target = "*", Group = "荷载组A", Q1 = 10, Q2 = 10 });
        p.AnalysisCases.Add(new AnalysisCaseModel { Id = 1, Name = "静力1", SolutionType = "static" });
        p.Cases.Add(new LoadCaseModel { Id = 1, Name = "旧工况", Stage = 1 });
        return p;
    }

    [Fact]
    public void ExpectedRoots_Order_And_NoCase()
    {
        var roots = SideTreeLayers.ExpectedRoots(SideTreeLayers.Analysis);
        Assert.Equal(new[] { "load", "constraint", "stage", "acase", "combo", "target" }, roots);
        Assert.DoesNotContain("case", roots);
        Assert.False(SideTreeLayers.Show("case", SideTreeLayers.Analysis));
    }

    [Fact]
    public void AnalysisTree_Order_Names_StageSetLeaves_NoAtTarget()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                Loc.SetCulture("zh-CN", persist: false);
                var p = Sample();
                var vm = new MainViewModel { Headless = true, Project = p };
                foreach (var c in p.Constraints) vm.Constraints.Add(c);
                foreach (var l in p.Loads) vm.Loads.Add(l);
                foreach (var g in p.StageSets) vm.StageSets.Add(g);
                foreach (var s in p.Stages) vm.Stages.Add(s);
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                Rebuild(vm, p);

                Assert.DoesNotContain(vm.TreeRoots, r => r.Category == "case");

                var cats = vm.TreeRoots.Select(r => r.Category).ToList();
                var iLoad = cats.IndexOf("load");
                var iBound = cats.IndexOf("constraint");
                var iStage = cats.IndexOf("stage");
                var iAcase = cats.IndexOf("acase");
                Assert.True(iLoad >= 0 && iBound > iLoad && iStage > iBound && iAcase > iStage);

                Assert.Contains("荷载组", Assert.Single(vm.TreeRoots, r => r.Category == "load").Title);
                Assert.Contains("边界组", Assert.Single(vm.TreeRoots, r => r.Category == "constraint").Title);
                var stRoot = Assert.Single(vm.TreeRoots, r => r.Category == "stage");
                Assert.Contains("施工阶段组", stRoot.Title);
                Assert.Contains("分析工况", Assert.Single(vm.TreeRoots, r => r.Category == "acase").Title);

                Assert.Equal(2, stRoot.Children.Count);
                Assert.Equal(new[] { "开挖组", "渗流组" }, stRoot.Children.Select(c => c.Title).ToList());
                Assert.All(stRoot.Children, c =>
                {
                    Assert.IsType<StageSetModel>(c.Payload);
                    Assert.Empty(c.Children);
                });
                Assert.DoesNotContain(stRoot.Children, c => c.Title.StartsWith("S"));
                Assert.DoesNotContain(Flatten(stRoot), n => n.Payload is StageModel or StageItemModel);

                var loadLeaf = Flatten(Assert.Single(vm.TreeRoots, r => r.Category == "load"))
                    .First(n => n.Payload is LoadModel);
                Assert.DoesNotContain("@", loadLeaf.Title);
                Assert.Contains("面压", loadLeaf.Title);
                var conLeaf = Flatten(Assert.Single(vm.TreeRoots, r => r.Category == "constraint"))
                    .First(n => n.Payload is ConstraintModel);
                Assert.DoesNotContain("@", conLeaf.Title);
                Assert.Contains("底固支", conLeaf.Title);
                Assert.DoesNotContain("E4", conLeaf.Title);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    [Fact]
    public void StageSet_EditNode_OpensStageWindow()
    {
        Exception? err = null;
        var th = new Thread(() =>
        {
            try
            {
                Loc.SetCulture("zh-CN", persist: false);
                var p = Sample();
                var vm = new MainViewModel { Headless = true, Project = p };
                foreach (var g in p.StageSets) vm.StageSets.Add(g);
                foreach (var s in p.Stages) vm.Stages.Add(s);
                vm.SelectedStageSetId = 3;
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                Rebuild(vm, p);

                string? shown = null;
                vm.ShowWindow = k => shown = k;
                var leaf = Assert.Single(vm.TreeRoots.Single(r => r.Category == "stage").Children,
                    c => c.Payload is StageSetModel ss && ss.Id == 3);
                vm.EditNodeCommand.Execute(leaf);
                Assert.Equal("stage", shown);
                Assert.Equal(3L, vm.EditingStageSetId);
                Assert.True(vm.IsStageEditContext);
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA);
        th.Start();
        th.Join();
        Assert.Null(err);
    }

    static IEnumerable<TreeNodeViewModel> Flatten(TreeNodeViewModel n)
    {
        yield return n;
        foreach (var c in n.Children)
            foreach (var x in Flatten(c)) yield return x;
    }
}
