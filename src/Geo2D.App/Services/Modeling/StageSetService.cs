using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>施工阶段组：活动组过滤、旧库迁移、灰态规则（不碰 tcl_mech）。</summary>
public static class StageSetService
{
    public const string DefaultSetName = "施工阶段组-1";

    public static IEnumerable<StageModel> StagesOfSet(ProjectData p, long setId) =>
        StageService.Ordered(p.Stages.Where(s => s.StageSetId == setId));

    /// <summary>求解用阶段：有 SelectedStageSetId 则仅该组，否则全部。</summary>
    public static IEnumerable<StageModel> ActiveStages(ProjectData p)
    {
        if (p.SelectedStageSetId is long sid)
        {
            var ofSet = StagesOfSet(p, sid).ToList();
            if (ofSet.Count > 0) return ofSet;
        }
        return StageService.Ordered(p.Stages);
    }

    public static StageSetModel? FindSet(ProjectData p, long? id) =>
        id is long x ? p.StageSets.FirstOrDefault(s => s.Id == x) : null;

    /// <summary>打开旧库：无 stage_sets 时插入默认组并挂上全部 stages。</summary>
    public static void EnsureDefaultSet(ProjectData p)
    {
        if (p.StageSets.Count > 0)
        {
            foreach (var s in p.Stages.Where(x => x.StageSetId == null))
                s.StageSetId = p.StageSets[0].Id;
            if (p.SelectedStageSetId == null)
                p.SelectedStageSetId = p.StageSets[0].Id;
            return;
        }
        // 无阶段时不自动建空组，留给「施工阶段组」窗添加（避免清空 UI 后被回填）
        if (p.Stages.Count == 0) return;
        var set = new StageSetModel
        {
            Id = p.Stages.Count > 0 ? Math.Max(1, p.Stages.Max(s => s.Id) + 1) : 1,
            Name = DefaultSetName,
            Seq = 0,
            GroupType = StageSetGroupTypes.Stress
        };
        // 若 stages 已有 id 冲突，用更大 id
        if (p.Stages.Any(s => s.Id == set.Id))
            set.Id = p.Stages.Max(s => s.Id) + 1;
        p.StageSets.Add(set);
        foreach (var s in p.Stages)
            s.StageSetId = set.Id;
        p.SelectedStageSetId = set.Id;
    }

    public static long NextSetId(ProjectData p) =>
        Math.Max(1, p.StageSets.Select(s => s.Id).DefaultIfEmpty(0).Max() + 1);

    public static void ApplyGroupTypeDefaults(StageModel stage, string groupType, string? subType = null)
    {
        var allowed = StageSubTypes.AllowedForGroup(groupType);
        var st = subType != null && allowed.Contains(subType) ? subType : allowed[0];
        StageSubTypes.ApplyToStage(stage, st);
        if (groupType == StageSetGroupTypes.StressSeepageSlope && st == StageSubTypes.Stress)
            stage.Srm = stage.Srm; // 可勾 SRM；不强制
        if (st != StageSubTypes.Stress)
        {
            stage.ResetDisp = false;
            stage.Srm = false;
            stage.Sam = false;
        }
    }

    /// <summary>灰态：渗流子类型禁清零/SRM/SAM/LDF；应力禁时间步。</summary>
    public static bool CanResetDisp(string groupType, string subType) =>
        subType == StageSubTypes.Stress;

    public static bool CanSrm(string groupType, string subType) =>
        subType == StageSubTypes.Stress && groupType is StageSetGroupTypes.Stress or StageSetGroupTypes.StressSeepageSlope;

    public static bool CanSam(string groupType, string subType) => false; // 占位：内核未就绪

    public static bool CanLdf(string groupType, string subType) => false; // 占位

    public static bool CanTimeSteps(string groupType, string subType) =>
        subType is StageSubTypes.SeepageTransient; // 瞬态开时间步；稳态用 Steps
}
