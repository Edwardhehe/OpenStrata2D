using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// --all / SolveAllCases：C# Tcl 逐工况/组合编排（对齐胖脚本 results/cases.json）。
/// 每个目标克隆项目、按 LoadTargetFactors 缩放荷载/约束后走既有 C# 求解器（solveAllCases=false）。
/// 若目标无法走 C#，抛错（不再显式回落胖脚本）。禁 Linear+1e8 / ctypes / OpenSeesPy。
/// </summary>
public static class SolveAllCasesCsharpSolve
{
    public const string LogTag = "(all-cases csharp-tcl)";
    public const string SolverId = "csharp-tcl-all-cases";

    public static bool ShouldUse(ProjectData project, bool solveAllCases = false)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (!solveAllCases) return false;
        return PickRunner(project) != null;
    }

    public static Func<ProjectData, ProjectDbService, Action<string>, CancellationToken, Task>? PickRunner(ProjectData project)
    {
        if (ElasticStaticCsharpSolve.ShouldUse(project, solveAllCases: false))
            return ElasticStaticCsharpSolve.RunAsync;
        if (DpStaticCsharpSolve.ShouldUse(project, solveAllCases: false))
            return DpStaticCsharpSolve.RunAsync;
        if (MixedStaticCsharpSolve.ShouldUse(project, solveAllCases: false))
            return MixedStaticCsharpSolve.RunAsync;
        if (HsOpenseesCsharpSolve.ShouldUse(project, solveAllCases: false))
            return HsOpenseesCsharpSolve.RunAsync;
        if (HsStagedCsharpSolve.ShouldUse(project, solveAllCases: false))
            return HsStagedCsharpSolve.RunAsync;
        if (StagedCsharpSolve.ShouldUse(project, solveAllCases: false))
            return StagedCsharpSolve.RunAsync;
        if (SrmCsharpSolve.ShouldUse(project, solveAllCases: false))
            return SrmCsharpSolve.RunAsync;
        if (SeepageCsharpSolve.ShouldUse(project, solveAllCases: false))
            return SeepageCsharpSolve.RunAsync;
        if (EigenCsharpSolve.ShouldUse(project, solveAllCases: false))
            return EigenCsharpSolve.RunAsync;
        return null;
    }

    public static List<string> EnumerateTargets(ProjectData project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var list = new List<string>();
        foreach (var c in project.Cases ?? Enumerable.Empty<LoadCaseModel>())
            list.Add($"case:{c.Id}");
        foreach (var c in project.Combos ?? Enumerable.Empty<LoadComboModel>())
            list.Add($"combo:{c.Id}");
        return list;
    }

    public static ProjectData CloneForTarget(ProjectData src, string target)
    {
        ArgumentNullException.ThrowIfNull(src);
        var factors = LoadTargetFactors.Resolve(src, target);
        var dst = JsonSerializer.Deserialize<ProjectData>(JsonSerializer.Serialize(src))
                  ?? throw new InvalidOperationException("克隆 ProjectData 失败");
        dst.SolveTarget = "all";
        LoadTargetFactors.ApplyScaled(src, dst, factors);
        return dst;
    }

    public static async Task RunAsync(
        ProjectData project,
        ProjectDbService db,
        Action<string> log,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(db);
        log ??= _ => { };

        var targets = EnumerateTargets(project);
        if (targets.Count == 0)
            targets.Add(string.IsNullOrWhiteSpace(project.SolveTarget) ? "all" : project.SolveTarget!);

        var resultsDir = Path.Combine(project.ProjectPath, "results");
        Directory.CreateDirectory(resultsDir);
        var allres = new JsonObject();

        log(string.Create(CultureInfo.InvariantCulture,
            $"[all] 逐工况/组合 C# Tcl 编排 targets={targets.Count} {LogTag}"));

        foreach (var target in targets)
        {
            ct.ThrowIfCancellationRequested();
            var factors = LoadTargetFactors.Resolve(project, target);
            log($"[all] >>> {target} {LogTag}");
            var clone = CloneForTarget(project, target);
            var runner = PickRunner(clone)
                ?? throw new InvalidOperationException(
                    $"目标 {target} 无法走 C# Tcl 求解（材料/结构/模式不受支持）；不再回落胖脚本。");

            await runner(clone, db, line => log(line), ct).ConfigureAwait(false);

            var entry = ReadCaseSummary(resultsDir, target, factors);
            allres[target] = entry;
            var uy = entry["uy_surface_mm"]?.GetValue<double>() ?? 0.0;
            log(string.Create(CultureInfo.InvariantCulture,
                $"[all] {target}: uy_surface = {uy:0.####} mm {LogTag}"));
        }

        var casesPath = Path.Combine(resultsDir, "cases.json");
        var json = allres.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
        await File.WriteAllTextAsync(casesPath, json, ct).ConfigureAwait(false);
        log($"[all] 写出 {casesPath} ({targets.Count} 目标) {LogTag}");
    }

    private static JsonObject ReadCaseSummary(
        string resultsDir,
        string target,
        IReadOnlyDictionary<long, double> factors)
    {
        var facObj = new JsonObject();
        foreach (var (k, v) in factors.OrderBy(kv => kv.Key))
            facObj[k.ToString(CultureInfo.InvariantCulture)] = v;

        var entry = new JsonObject
        {
            ["target"] = target,
            ["solver"] = SolverId,
            ["factors"] = facObj,
            ["uy_surface_mm"] = 0.0,
        };

        var resultPath = Path.Combine(resultsDir, "result.json");
        if (!File.Exists(resultPath)) return entry;
        try
        {
            if (JsonNode.Parse(File.ReadAllText(resultPath)) is not JsonObject node)
                return entry;
            if (node["uy_surface_mm"] != null)
                entry["uy_surface_mm"] = node["uy_surface_mm"]!.DeepClone();
            else if (node["uy_surface_m"] != null)
                entry["uy_surface_mm"] = node["uy_surface_m"]!.GetValue<double>() * 1000.0;
            if (node["applied_Fx"] != null) entry["applied_Fx"] = node["applied_Fx"]!.DeepClone();
            if (node["applied_Fy"] != null) entry["applied_Fy"] = node["applied_Fy"]!.DeepClone();
            if (node["disp"] != null) entry["disp"] = node["disp"]!.DeepClone();
        }
        catch
        {
            /* keep defaults */
        }
        return entry;
    }
}
