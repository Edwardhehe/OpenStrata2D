using System.Text.Json;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 分析工况的组目录与求解过滤。
/// 施工阶段不选组，只绑定施工阶段组；其它求解类型激活网格组、边界组、荷载组。
/// 稳态渗流的边界组取渗流边界，且不列出静力荷载组。
/// 对话框打开时用 <see cref="Preview"/> 画激活集；求解用 <see cref="Scope"/>。
/// </summary>
public static class AnalysisCaseService
{
    /// <summary>未指定网格组的面。界面显示为「默认网格组」。</summary>
    public const string MeshDefaultKey = "";

    public static bool IsStaged(string? solutionType) =>
        string.Equals(solutionType, "staged", StringComparison.OrdinalIgnoreCase);

    /// <summary>静力、边坡稳定、特征值列出荷载组；施工阶段与稳态渗流不列。</summary>
    public static bool ShowsLoads(string? solutionType) =>
        !IsStaged(solutionType)
        && !string.Equals(solutionType, "seepage", StringComparison.OrdinalIgnoreCase);

    public static List<string> MeshNames(ProjectData p)
    {
        var names = new List<string> { MeshDefaultKey };
        foreach (var g in MeshControlService.Groups(p))
            if (!names.Contains(g.Name)) names.Add(g.Name);
        foreach (var (n, _) in StructService.Groups(p))
            if (n != "-" && !names.Contains(n)) names.Add(n);
        return names;
    }

    public static string MeshKey(RegionModel r) =>
        string.IsNullOrWhiteSpace(r.MeshGroup) ? MeshDefaultKey : r.MeshGroup.Trim();

    public static List<string> BoundNames(ProjectData p, string? solutionType)
    {
        if (string.Equals(solutionType, "seepage", StringComparison.OrdinalIgnoreCase))
        {
            var set = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var s in p.SeepageBcs)
                set.Add(SeepageKey(s));
            if (set.Count == 0) set.Add(SeepageDefault());
            return set.ToList();
        }
        return BoundGroups.Names(p);
    }

    /// <summary>未填写渗流组时使用的组名，与库存默认组相同。</summary>
    public static string SeepageDefault() => SeepageGroups.Default;

    public static string SeepageKey(SeepageBcModel s) => SeepageGroups.Normalize(s.Group);

    public static List<string> LoadNames(ProjectData p) => LoadGroups.Names(p);

    public static string Display(string folder, string key) => folder switch
    {
        "mesh" => string.IsNullOrEmpty(key) ? Loc.Get("AnalysisCase.Mesh.Default") : key,
        "bound" => key == SeepageGroups.Default ? SeepageGroups.DisplayName(key) : BoundGroups.DisplayName(key),
        "load" => LoadGroups.DisplayName(key),
        _ => key
    };

    /// <summary>null JSON = 目录中的全部组；"[]" = 空激活集。</summary>
    public static List<string>? ParseGroups(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        return JsonSerializer.Deserialize<List<string>>(json) ?? new List<string>();
    }

    public static string FormatGroups(IEnumerable<string> names) =>
        JsonSerializer.Serialize(names.ToList());

    /// <summary>把存档列表落到当前目录上。null 存档 = 全部。</summary>
    public static HashSet<string> Materialize(string? json, IReadOnlyList<string> catalog)
    {
        var cat = new HashSet<string>(catalog, StringComparer.Ordinal);
        var saved = ParseGroups(json);
        if (saved == null) return cat;
        return new HashSet<string>(saved.Where(cat.Contains), StringComparer.Ordinal);
    }

    /// <summary>求解时采用的组过滤。无当前工况，或工况求解类型与分析窗不一致时不过滤。</summary>
    public static AnalysisSolveScope Scope(ProjectData p)
    {
        if (p.ActiveAnalysisCaseId is not long id) return new AnalysisSolveScope();
        var ac = p.AnalysisCases.FirstOrDefault(c => c.Id == id);
        if (ac == null) return new AnalysisSolveScope();
        if (!string.Equals(ac.SolutionType, string.IsNullOrWhiteSpace(p.AnalysisMode) ? "static" : p.AnalysisMode, StringComparison.OrdinalIgnoreCase))
            return new AnalysisSolveScope();
        if (IsStaged(ac.SolutionType))
            return new AnalysisSolveScope { Case = ac };

        var meshKeys = Materialize(ac.MeshGroupsJson, MeshNames(p));
        var boundKeys = Materialize(ac.BoundGroupsJson, BoundNames(p, ac.SolutionType));
        IReadOnlyList<long>? meshIds = null;
        IReadOnlyList<StructMember>? members = null;
        if (!SameSet(meshKeys, MeshNames(p)))
        {
            meshIds = p.Regions.Where(r => meshKeys.Contains(MeshKey(r))).Select(r => r.Id).ToList();
            members = p.StructMembers.Where(m => MemberInMesh(m, meshKeys)).ToList();
        }

        IReadOnlyList<ConstraintModel>? constraints = null;
        IReadOnlyList<SeepageBcModel>? seepage = null;
        if (string.Equals(ac.SolutionType, "seepage", StringComparison.OrdinalIgnoreCase))
        {
            if (!SameSet(boundKeys, BoundNames(p, "seepage")))
                seepage = p.SeepageBcs.Where(s => boundKeys.Contains(SeepageKey(s))).ToList();
        }
        else if (!SameSet(boundKeys, BoundNames(p, ac.SolutionType)))
        {
            constraints = p.Constraints.Where(c => boundKeys.Contains(BoundGroups.Normalize(c.Group))).ToList();
        }

        IReadOnlyList<LoadModel>? loads = null;
        if (ShowsLoads(ac.SolutionType))
        {
            var loadKeys = Materialize(ac.LoadGroupsJson, LoadNames(p));
            if (!SameSet(loadKeys, LoadNames(p)))
                loads = p.Loads.Where(l => loadKeys.Contains(LoadGroups.Normalize(l.Group))).ToList();
        }

        return new AnalysisSolveScope
        {
            Case = ac,
            MeshRegionIds = meshIds,
            StructMembers = members,
            Constraints = constraints,
            SeepageBcs = seepage,
            Loads = loads
        };
    }

    /// <summary>构件是否落在已激活的网格组里。空组与「-」归入默认网格组。</summary>
    public static bool MemberInMesh(StructMember m, IReadOnlySet<string> meshKeys)
    {
        var g = (m.Group ?? "").Trim();
        if (g.Length == 0 || g == "-") return meshKeys.Contains(MeshDefaultKey);
        return meshKeys.Contains(g);
    }

    /// <summary>
    /// 对话框里当前激活组对应的可视对象。
    /// 渗流工况的边界组对应渗流边界，力学约束和静力荷载不画。
    /// </summary>
    public static AnalysisCasePreview Preview(
        ProjectData p,
        string? solutionType,
        IReadOnlySet<string> meshKeys,
        IReadOnlySet<string> boundKeys,
        IReadOnlySet<string> loadKeys)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(meshKeys);
        ArgumentNullException.ThrowIfNull(boundKeys);
        ArgumentNullException.ThrowIfNull(loadKeys);
        var regions = p.Regions.Where(r => meshKeys.Contains(MeshKey(r))).Select(r => r.Id).ToHashSet();
        var structs = p.StructMembers.Where(m => MemberInMesh(m, meshKeys)).Select(m => m.Id).ToHashSet();
        var seepageCase = string.Equals(solutionType, "seepage", StringComparison.OrdinalIgnoreCase);
        if (seepageCase)
        {
            return new AnalysisCasePreview
            {
                Regions = regions,
                Structs = structs,
                Constraints = new HashSet<long>(),
                Loads = new HashSet<long>(),
                Seepage = p.SeepageBcs.Where(s => boundKeys.Contains(SeepageKey(s))).Select(s => s.Id).ToHashSet()
            };
        }
        var loads = ShowsLoads(solutionType)
            ? p.Loads.Where(l => loadKeys.Contains(LoadGroups.Normalize(l.Group))).Select(l => l.Id).ToHashSet()
            : new HashSet<long>();
        return new AnalysisCasePreview
        {
            Regions = regions,
            Structs = structs,
            Constraints = p.Constraints.Where(c => boundKeys.Contains(BoundGroups.Normalize(c.Group))).Select(c => c.Id).ToHashSet(),
            Loads = loads,
            Seepage = new HashSet<long>()
        };
    }

    static bool SameSet(HashSet<string> selected, IReadOnlyList<string> catalog)
    {
        if (selected.Count != catalog.Count) return false;
        return catalog.All(selected.Contains);
    }
}

/// <summary>分析工况对话框当前激活集，供视口只画这些对象。</summary>
public sealed class AnalysisCasePreview
{
    public HashSet<long> Regions { get; init; } = new();
    public HashSet<long> Structs { get; init; } = new();
    public HashSet<long> Constraints { get; init; } = new();
    public HashSet<long> Loads { get; init; } = new();
    /// <summary>渗流边界。空集表示这条工况不画渗流符号。</summary>
    public HashSet<long> Seepage { get; init; } = new();
}

/// <summary>当前分析工况作用到求解脚本的过滤。null 字段表示沿用工程里的全部条目。</summary>
public sealed class AnalysisSolveScope
{
    public AnalysisCaseModel? Case { get; init; }
    public IReadOnlyList<long>? MeshRegionIds { get; init; }
    public IReadOnlyList<StructMember>? StructMembers { get; init; }
    public IReadOnlyList<ConstraintModel>? Constraints { get; init; }
    public IReadOnlyList<SeepageBcModel>? SeepageBcs { get; init; }
    public IReadOnlyList<LoadModel>? Loads { get; init; }
}
