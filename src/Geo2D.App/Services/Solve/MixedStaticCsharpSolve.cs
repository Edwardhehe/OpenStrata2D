using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 静力混区（HS + DP/MC/弹性）产品求解：mesh_* → TclMixedStaticWriter → OpenSees.exe + HardeningSoil.dll。
/// 对齐独立 SRM 混区路径；无 K0。不使用 OpenSeesPy。
/// </summary>
public static class MixedStaticCsharpSolve
{
    public const string LogTag = "(mixed-static csharp-tcl)";
    public const string SolverId = "csharp-tcl-mixed";

    /// <summary>
    /// analysis_mode=static + 硬化土与弹性同场（不能再配摩尔-库仑）；非 --all。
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

        return TclMixedStaticWriter.IsMixedSupported(project);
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

        var ctypes = Environment.GetEnvironmentVariable("GEO2D_HS_SOLVER");
        if (!string.IsNullOrWhiteSpace(ctypes)
            && ctypes.Trim().Equals("ctypes", StringComparison.OrdinalIgnoreCase))
        {
            log("[mixed] 忽略 GEO2D_HS_SOLVER=ctypes；产品路径仅 OpenSees.exe + HardeningSoil.dll");
        }

        var mesh = db.LoadMeshTables(project.DbPath ?? project.ProjectPath);
        if (mesh.Nodes.Count == 0 || mesh.Elements.Count == 0)
            throw new InvalidOperationException(
                "网格表为空（mesh_nodes/mesh_elements）。请先划分网格并入库后再做混区静力求解。");

        (project, mesh) = AnalysisSolveFilter.Apply(project, mesh, log);
        log($"[run] {LogTag} writing Tcl from mesh_* …");
        var writer = new TclMixedStaticWriter();
        var input = TclMixedStaticWriter.BuildFromProject(project, mesh);
        var resultsDir = Path.Combine(project.ProjectPath, "results");
        Directory.CreateDirectory(resultsDir);
        var tclPath = Path.Combine(resultsDir, TclMixedStaticWriter.ScriptFileName);
        writer.Write(input, tclPath);
        log($"[gen] {tclPath} {LogTag}");

        var extraPath = McDllLocator.MergeRuntimePaths(
            project.ProjectPath, needHs: true, needMc: input.HasMc);
        log($"[mixed] plugin PATH dirs={extraPath.Count} {LogTag}");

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
                $"OpenSees 混区静力求解失败（exit={run.ExitCode}）{LogTag}。请查看上方日志。");

        var dispPath = Path.Combine(resultsDir, TclMixedStaticWriter.DispOutName);
        var stressPath = Path.Combine(resultsDir, TclMixedStaticWriter.StressOutName);
        WriteResultFiles(project, mesh, input, dispPath, stressPath, resultsDir, log, run.Output);
    }

    public static void WriteResultFiles(
        ProjectData project,
        MeshTablesData mesh,
        TclMixedStaticWriter.Input input,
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
        var plasticPath = Path.Combine(resultsDir, TclMixedStaticWriter.PlasticOutName);
        var plastic = File.Exists(plasticPath)
            ? PostResultFill.ParsePlasticPoints(plasticPath)
            : null;
        var forcePath = Path.Combine(resultsDir, TclMixedStaticWriter.ForceOutName);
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
            ["solver"] = SolverId,
            ["nnode"] = input.Points.Count,
            ["nelem"] = input.Cells.Count,
            ["uy_surface_m"] = uySurface,
            ["uy_surface_mm"] = uySurface * 1000.0,
            ["uy_min_mm"] = uyMin * 1000.0,
            ["vtu"] = vtu,
            ["applied_Fx"] = appliedFx,
            ["applied_Fy"] = appliedFy,
            ["mixed"] = true,
            ["has_hs"] = input.HasHs,
            ["has_dp"] = input.HasDp,
            ["has_elastic"] = input.HasElastic,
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
            ["solver"] = SolverId,
        };
        File.WriteAllText(Path.Combine(resultsDir, "post.json"),
            PostJsonHelpers.ToText(post, indented: false), Encoding.UTF8);

        log?.Invoke($"[out] {LogTag} uy_surface={uySurface * 1000:F4} mm -> result.json / post.json");
    }
}
