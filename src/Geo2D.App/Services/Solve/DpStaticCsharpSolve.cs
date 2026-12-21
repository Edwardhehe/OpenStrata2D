using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// MC/DP 静力产品求解走 C# Tcl（mesh_* → OpenSees.exe）。
/// 分流在弹性之后：先 ElasticStaticCsharpSolve，再本类，否则胖脚本。
/// </summary>
public static class DpStaticCsharpSolve
{
    public const string LogTag = "(dp-static csharp-tcl)";

    /// <summary>
    /// 静力 + 至少一处 MC/DP（可混弹性面）+ 允许简单结构 + 固定/弹簧/强制位移约束/边压 + 非 staged/srm/seepage/eigen/--all。
    /// 全弹性由 ElasticStaticCsharpSolve 先接；本类不抢。
    /// </summary>
    public static bool ShouldUse(ProjectData project, bool solveAllCases = false)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (solveAllCases) return false;
        if (ScriptGenerator.IsStaged(project)
            || ScriptGenerator.IsSrm(project)
            || ScriptGenerator.IsSeepage(project)
            || ScriptGenerator.IsEigen(project))
            return false;

        var mode = string.IsNullOrWhiteSpace(project.AnalysisMode) ? "static" : project.AnalysisMode.Trim();
        if (!mode.Equals("static", StringComparison.OrdinalIgnoreCase))
            return false;
        // 复杂结构：RunAsync/BuildFromProject 显式抛错，不因 IsSimpleSupported 回落胖脚本
        // 未知约束：Apply 显式抛错，不因 AreConstraintsSupported 回落胖脚本
        // 未知荷载：Apply 显式抛错，不因 AreLoadsSupported 回落胖脚本

        if (project.Regions.Count == 0) return false;
        if (SoilMaterialMix.NonlinearNames(project).Count > 1) return false;
        var mats = project.Materials.ToDictionary(m => m.Id);
        var anyDp = false;
        foreach (var r in project.Regions)
        {
            if (r.MaterialId is not long mid || !mats.TryGetValue(mid, out var mat))
                return false;
            if (TclDpStaticWriter.IsDpOrMc(mat))
                anyDp = true;
            else if (!TclDpStaticWriter.IsElastic(mat))
                return false; // HS 等 → Mixed/Hs 承接；皆非则 MainViewModel 真真空显式错误
        }
        return anyDp;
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

        var mesh = db.LoadMeshTables(project.DbPath ?? project.ProjectPath);
        if (mesh.Nodes.Count == 0 || mesh.Elements.Count == 0)
            throw new InvalidOperationException(
                "网格表为空（mesh_nodes/mesh_elements）。请先划分网格并入库后再做 MC/DP 静力求解。");

        (project, mesh) = AnalysisSolveFilter.Apply(project, mesh, log);
        log($"[run] {LogTag} writing Tcl from mesh_* …");
        var writer = new TclDpStaticWriter();
        var input = TclDpStaticWriter.BuildFromProject(project, mesh);
        var resultsDir = Path.Combine(project.ProjectPath, "results");
        Directory.CreateDirectory(resultsDir);
        var tclPath = Path.Combine(resultsDir, TclDpStaticWriter.ScriptFileName);
        writer.Write(input, tclPath);
        log($"[gen] {tclPath} {LogTag}");

        var needMc = input.Materials.Values.Any(m => m.UseTrueMc);
        IReadOnlyList<string>? extraPath = null;
        if (needMc)
        {
            var mcDll = McDllLocator.RequireDll(project.ProjectPath);
            extraPath = McDllLocator.RuntimePathDirs(mcDll);
            log($"[dp] MohrCoulomb.dll={mcDll} {LogTag}");
        }

        var runner = new OpenSeesRunner();
        var run = await runner.RunTclAsync(
            tclPath,
            onLine: line => log(line),
            requireMarkers: new[] { "ANALYZE_RC=0", "DISP_FILE_OK" },
            ct: ct,
            hintDir: project.ProjectPath,
            extraPathDirs: extraPath).ConfigureAwait(false);
        log($"[run] exit={run.ExitCode} {LogTag}");
        if (!run.Ok)
            throw new InvalidOperationException(
                $"OpenSees MC/DP 静力求解失败（exit={run.ExitCode}）{LogTag}。请查看上方日志。");

        var dispPath = Path.Combine(resultsDir, TclDpStaticWriter.DispOutName);
        var stressPath = Path.Combine(resultsDir, TclDpStaticWriter.StressOutName);
        WriteResultFiles(project, mesh, input, dispPath, stressPath, resultsDir, log, run.Output);
    }

    public static void WriteResultFiles(
        ProjectData project,
        MeshTablesData mesh,
        TclDpStaticWriter.Input input,
        string dispPath,
        string stressPath,
        string resultsDir,
        Action<string>? log = null,
        string? solverOutput = null)
    {
        if (!File.Exists(dispPath))
            throw new FileNotFoundException("缺少位移结果文件: " + dispPath, dispPath);

        var disp = ElasticStaticCsharpSolve.ParseDisp(dispPath);
        var stress = File.Exists(stressPath)
            ? ElasticStaticCsharpSolve.ParseStress(stressPath)
            : new Dictionary<int, (double Sxx, double Syy, double Sxy)>();
        var plasticPath = Path.Combine(resultsDir, TclDpStaticWriter.PlasticOutName);
        var plastic = File.Exists(plasticPath)
            ? PostResultFill.ParsePlasticPoints(plasticPath)
            : null;
        var forcePath = Path.Combine(resultsDir, TclDpStaticWriter.ForceOutName);
        var forces = File.Exists(forcePath)
            ? StagedCsharpSolve.ParseLocalForces(forcePath)
            : new Dictionary<int, double[]>();

        var ys = input.Points.Values.Select(p => p.Y).ToList();
        var ymax = ys.Max();
        var tol = 1e-6 * Math.Max(ys.Max() - ys.Min(), 1.0);
        var surf = input.Points
            .Where(kv => Math.Abs(kv.Value.Y - ymax) < tol && disp.ContainsKey(kv.Key))
            .Select(kv => disp[kv.Key].Uy)
            .ToList();
        var uySurface = surf.Count > 0 ? surf.Min() : disp.Values.Select(d => d.Uy).DefaultIfEmpty(0).Min();
        var uyMin = disp.Values.Select(d => d.Uy).DefaultIfEmpty(0).Min();
        var appliedFx = input.LoadsFx.Values.Sum();
        var appliedFy = input.LoadsFy.Values.Sum();

        Directory.CreateDirectory(resultsDir);
        var vtu = Path.Combine(resultsDir, "model.vtu");
        var res = new JsonObject
        {
            ["target"] = string.IsNullOrWhiteSpace(project.SolveTarget) ? "all" : project.SolveTarget,
            ["analysis"] = "static",
            ["solver"] = "csharp-tcl-dp",
            ["nnode"] = input.Points.Count,
            ["nelem"] = input.Cells.Count,
            ["uy_surface_m"] = uySurface,
            ["uy_surface_mm"] = uySurface * 1000.0,
            ["uy_min_mm"] = uyMin * 1000.0,
            ["vtu"] = vtu,
            ["applied_Fx"] = appliedFx,
            ["applied_Fy"] = appliedFy,
        };
        TclReactions.AddTo(res, solverOutput, input.Springs.Count > 0);
        File.WriteAllText(Path.Combine(resultsDir, "result.json"),
            PostJsonHelpers.ToText(res, indented: true), Encoding.UTF8);

        var nodes = new JsonObject();
        foreach (var (id, (x, y)) in input.Points.OrderBy(k => k.Key))
            nodes[id.ToString(CultureInfo.InvariantCulture)] = new JsonArray(x, y);

        var cells = new JsonArray();
        foreach (var (tag, conn, rid) in input.Cells)
            cells.Add(new JsonArray(tag, new JsonArray(conn.Select(n => (JsonNode)n).ToArray()), rid));

        var water = new JsonObject();
        foreach (var r in project.Regions)
            water[r.Id.ToString(CultureInfo.InvariantCulture)] = r.WaterTableY;

        var dispObj = new JsonObject();
        foreach (var (n, (ux, uy)) in disp.OrderBy(k => k.Key))
            dispObj[n.ToString(CultureInfo.InvariantCulture)] = new JsonArray(ux, uy);

        var gp = PostResultFill.BuildSoilGp(project, input.Points, input.Cells, stress, plastic);
        var structs = PostResultFill.StructsForStatic(project, input.Structs, forces, input.Points);

        var targetKey = string.IsNullOrWhiteSpace(project.SolveTarget) ? "all" : project.SolveTarget;
        var post = new JsonObject
        {
            ["main"] = targetKey,
            ["nodes"] = nodes,
            ["cells"] = cells,
            ["water"] = water,
            ["gamma_w"] = 9810.0,
            ["targets"] = new JsonObject
            {
                [targetKey] = new JsonObject
                {
                    ["disp"] = dispObj,
                    ["gp"] = gp,
                    ["structs"] = structs,
                    ["contacts"] = ContactPost.ToJson(Path.Combine(resultsDir, "contact.out"), input.Contact),
                    ["applied"] = new JsonArray(appliedFx, appliedFy),
                    ["factors"] = new JsonObject(),
                }
            },
            ["solver"] = "csharp-tcl-dp",
        };
        File.WriteAllText(Path.Combine(resultsDir, "post.json"),
            PostJsonHelpers.ToText(post, indented: false), Encoding.UTF8);

        log?.Invoke($"[out] {LogTag} uy_surface={uySurface * 1000:F4} mm -> result.json / post.json");
    }
}
