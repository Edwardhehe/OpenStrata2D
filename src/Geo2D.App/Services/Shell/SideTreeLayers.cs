using System.Collections.Generic;

namespace Geo2D.App.Services;

/// <summary>
/// 左侧工程树底部分页：0 模型 / 1 分析 / 2 结果。
/// 与顶栏工作步（WorkTabLayers）独立；工作步不再过滤工程树。
/// </summary>
public static class SideTreeLayers
{
    public const int Model = 0, Analysis = 1, Results = 2;

    static readonly HashSet<string> ModelCats = new(StringComparer.OrdinalIgnoreCase)
    {
        "coordsys", "viewpoint", "workplane", "meta", "material", "prop", "faceprop", "section", "stemplate",
        "geom", "geomgroup", "region", "loop", "gpoint", "gedge", "embed", "meshctl", "meshgroup",
        "struct", "mesh", "quality", "refine"
    };

    static readonly HashSet<string> AnalysisCats = new(StringComparer.OrdinalIgnoreCase)
    {
        "constraint", "seepage_bc", "load", "acase", "combo", "stage", "target"
    };

    static readonly HashSet<string> ResultsCats = new(StringComparer.OrdinalIgnoreCase)
    {
        "result", "post"
    };

    public static bool Show(string category, int sideTab) => sideTab switch
    {
        Model => ModelCats.Contains(category),
        Analysis => AnalysisCats.Contains(category),
        Results => ResultsCats.Contains(category),
        _ => true
    };

    public static bool IsModel(string category) => ModelCats.Contains(category);
    public static bool IsAnalysis(string category) => AnalysisCats.Contains(category);
    public static bool IsResults(string category) => ResultsCats.Contains(category);

    /// <summary>该页签应对齐的根类别（含占位），便于测试与文档。</summary>
    public static IReadOnlyList<string> ExpectedRoots(int sideTab) => sideTab switch
    {
        Model => new[]
        {
            "coordsys", "viewpoint", "workplane", "meta", "material", "prop", "section",
            "geom", "meshctl", "mesh", "refine"
        },
        Analysis => new[] { "load", "constraint", "stage", "acase", "combo", "target" },
        Results => new[] { "result" },
        _ => Array.Empty<string>()
    };
}
