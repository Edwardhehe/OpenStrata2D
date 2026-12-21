using System.IO;
using System.Linq;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

public class StageSetTests
{
    [Fact]
    public void GroupTypes_ThreeOnly()
    {
        Assert.Equal(3, StageSetGroupTypes.All.Length);
        Assert.False(StageSetGroupTypes.IsKnown("consolidation"));
    }

    [Fact]
    public void EnsureDefaultSet_MigratesFlatStages()
    {
        var p = new ProjectData();
        p.Stages.Add(new StageModel { Id = 1, Name = "初始", Seq = 0 });
        p.Stages.Add(new StageModel { Id = 2, Name = "开挖", Seq = 1 });
        StageSetService.EnsureDefaultSet(p);
        Assert.Single(p.StageSets);
        Assert.Equal(StageSetService.DefaultSetName, p.StageSets[0].Name);
        Assert.All(p.Stages, s => Assert.Equal(p.StageSets[0].Id, s.StageSetId));
        Assert.Equal(p.StageSets[0].Id, p.SelectedStageSetId);
    }

    [Fact]
    public void Modify_SetName_Refreshes_Analysis_Tree_And_Db()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_stageset_" + Guid.NewGuid().ToString("N"));
        try
        {
            var vm = new MainViewModel { Headless = true };
            vm.CreateRectGravityProject(dir);
            vm.SideTreeTabIndex = SideTreeLayers.Analysis;
            vm.StageSetTool.NameText = "施工阶段1";
            vm.StageSetTool.AddCommand.Execute(null);
            vm.StageSetTool.NameText = "改名后";
            vm.StageSetTool.ModifyCommand.Execute(null);

            var titles = vm.TreeRoots.SelectMany(r => r.Children).Where(n => n.Category == "stage").Select(n => n.Title);
            Assert.Contains("改名后", titles);
            var db = new ProjectDbService().Load(Path.Combine(dir, "project.db"));
            Assert.Contains(db.StageSets, s => s.Name == "改名后");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ActiveStages_FiltersBySelectedSet()
    {
        var p = new ProjectData();
        p.StageSets.Add(new StageSetModel { Id = 1, Name = "A", GroupType = StageSetGroupTypes.Stress });
        p.StageSets.Add(new StageSetModel { Id = 2, Name = "B", GroupType = StageSetGroupTypes.Seepage });
        p.Stages.Add(new StageModel { Id = 10, Name = "s1", Seq = 0, StageSetId = 1 });
        p.Stages.Add(new StageModel { Id = 11, Name = "p1", Seq = 0, StageSetId = 2, Seepage = true, SubType = StageSubTypes.SeepageSteady });
        p.SelectedStageSetId = 2;
        Assert.Equal(new[] { "p1" }, StageSetService.ActiveStages(p).Select(s => s.Name));
    }

    [Fact]
    public void ActiveStages_EmptyOrRemovedSetNeverSolvesOtherSets()
    {
        var p = new ProjectData { SelectedStageSetId = 2 };
        p.StageSets.Add(new StageSetModel { Id = 1, Name = "A" });
        p.StageSets.Add(new StageSetModel { Id = 2, Name = "B" });
        p.Stages.Add(new StageModel { Id = 1, StageSetId = 1, Name = "excavate" });
        Assert.Empty(StageSetService.ActiveStages(p));
        p.StageSets.RemoveAt(1);
        Assert.Empty(StageSetService.ActiveStages(p));
        p.SelectedStageSetId = null;
        Assert.Single(StageSetService.ActiveStages(p));
    }

    [Fact]
    public void SubType_MapsSeepage()
    {
        var s = new StageModel();
        StageSubTypes.ApplyToStage(s, StageSubTypes.SeepageSteady);
        Assert.True(s.Seepage);
        Assert.Equal(StageSubTypes.SeepageSteady, s.SubType);
        StageSubTypes.ApplyToStage(s, StageSubTypes.SeepageTransient);
        Assert.True(s.Seepage);
        Assert.Equal(StageSubTypes.SeepageTransient, s.SubType);
        Assert.True(StageSetService.CanTimeSteps(StageSetGroupTypes.Seepage, StageSubTypes.SeepageTransient));
        Assert.Contains(StageSubTypes.SeepageTransient, StageSubTypes.AllowedForGroup(StageSetGroupTypes.Seepage));
        Assert.Contains(StageSubTypes.SeepageTransient, StageSubTypes.AllowedForGroup(StageSetGroupTypes.StressSeepageSlope));
        StageSubTypes.ApplyToStage(s, StageSubTypes.Stress);
        Assert.False(s.Seepage);
    }

    [Fact]
    public void GrayRules_SeepageDisablesResetAndSrm()
    {
        Assert.False(StageSetService.CanResetDisp(StageSetGroupTypes.Seepage, StageSubTypes.SeepageSteady));
        Assert.False(StageSetService.CanSrm(StageSetGroupTypes.StressSeepageSlope, StageSubTypes.SeepageSteady));
        Assert.True(StageSetService.CanSrm(StageSetGroupTypes.StressSeepageSlope, StageSubTypes.Stress));
        Assert.False(StageSetService.CanLdf(StageSetGroupTypes.Stress, StageSubTypes.Stress));
        Assert.False(StageSetService.CanSam(StageSetGroupTypes.Stress, StageSubTypes.Stress));
    }

    [Fact]
    public void StageSets_Db_RoundTrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_ss_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            p.AnalysisMode = "staged";
            // CreateNew→Load 已 EnsureDefaultSet 插入 Id=1，复用并改类型
            if (p.StageSets.Count == 0)
                p.StageSets.Add(new StageSetModel { Id = 1, Name = "施工阶段组-1", Seq = 0, GroupType = StageSetGroupTypes.StressSeepageSlope });
            else
            {
                p.StageSets[0].Name = "施工阶段组-1";
                p.StageSets[0].GroupType = StageSetGroupTypes.StressSeepageSlope;
            }
            var set = p.StageSets[0];
            p.Stages.Add(new StageModel { Id = 10, Name = "应力1", Seq = 0, StageSetId = set.Id, SubType = StageSubTypes.Stress });
            p.Stages.Add(new StageModel { Id = 11, Name = "渗流1", Seq = 1, StageSetId = set.Id, SubType = StageSubTypes.SeepageSteady, Seepage = true });
            p.SelectedStageSetId = set.Id;
            p.Cases.Add(new LoadCaseModel { Id = 1, Name = "绑组", Stage = 1, StageSetId = set.Id });
            db.Save(p);
            var q = db.Load(p.DbPath);
            StageSetService.EnsureDefaultSet(q);
            Assert.Equal(StageSetGroupTypes.StressSeepageSlope, q.StageSets.Single().GroupType);
            Assert.Equal(1L, q.SelectedStageSetId);
            Assert.Equal(StageSubTypes.SeepageSteady, q.Stages.Single(s => s.Name == "渗流1").SubType);
            Assert.True(q.Stages.Single(s => s.Name == "渗流1").Seepage);
            Assert.Equal(1L, q.Cases.Single().StageSetId);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
