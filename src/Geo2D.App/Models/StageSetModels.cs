using Geo2D.App.Services;

namespace Geo2D.App.Models;

/// <summary>施工阶段组类型（GTS「阶段类型」本期前三项）。</summary>
public static class StageSetGroupTypes
{
    public const string Stress = "stress";
    public const string Seepage = "seepage";
    public const string StressSeepageSlope = "stress_seepage_slope";
    public static readonly string[] All = { Stress, Seepage, StressSeepageSlope };
    public static string Label(string t) => t switch
    {
        Stress => Loc.Get("StageSet.Type.Stress"),
        Seepage => Loc.Get("StageSet.Type.Seepage"),
        StressSeepageSlope => Loc.Get("StageSet.Type.StressSeepageSlope"),
        _ => t
    };
    public static bool IsKnown(string? t) => t is Stress or Seepage or StressSeepageSlope;
}

/// <summary>子阶段类型（GTS「定义施工阶段」阶段类型）：映射 Seepage 旗标。</summary>
public static class StageSubTypes
{
    public const string Stress = "stress";
    public const string SeepageSteady = "seepage_steady";
    /// <summary>瞬态渗流（UI 可开时间步；求解对齐胖脚本：阶段稳态半耦合）。</summary>
    public const string SeepageTransient = "seepage_transient";

    public static string Label(string t) => t switch
    {
        Stress => Loc.Get("Stage.SubType.Stress"),
        SeepageSteady => Loc.Get("Stage.SubType.SeepageSteady"),
        SeepageTransient => Loc.Get("Stage.SubType.SeepageTransient"),
        _ => t
    };

    public static string FromSeepage(bool seepage) => seepage ? SeepageSteady : Stress;

    public static void ApplyToStage(StageModel s, string subType)
    {
        s.SubType = subType;
        if (subType == SeepageSteady || subType == SeepageTransient)
            s.Seepage = true;
        else
            s.Seepage = false;
    }

    /// <summary>组类型 × 子类型允许的子类型列表。</summary>
    public static IReadOnlyList<string> AllowedForGroup(string groupType) => groupType switch
    {
        StageSetGroupTypes.Stress => new[] { Stress },
        StageSetGroupTypes.Seepage => new[] { SeepageSteady, SeepageTransient },
        StageSetGroupTypes.StressSeepageSlope => new[] { Stress, SeepageSteady, SeepageTransient },
        _ => new[] { Stress }
    };
}

/// <summary>施工阶段组 / Stage Set（表 stage_sets）。分析工况绑整套组。</summary>
public sealed class StageSetModel
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public int Seq { get; set; }
    /// <summary>stress | seepage | stress_seepage_slope</summary>
    public string GroupType { get; set; } = StageSetGroupTypes.Stress;
    public string? Notes { get; set; }
    public string TypeLabel => StageSetGroupTypes.Label(GroupType);
}
