using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// HS 静力产品求解：mesh_* → TclHsStaticWriter → OpenSees.exe + HardeningSoil.dll。
/// 禁止 ctypes（忽略 GEO2D_HS_SOLVER=ctypes）。static + 全土 HS；可嵌入简单 bonded/梁 p-y 与锚杆（可含预应力 InitStress；TclStructElems）。
/// </summary>
public static class HsOpenseesCsharpSolve
{
    public const string LogTag = "(hs-static csharp-tcl)";

    /// <summary>
    /// 静力 + 全土 HardeningSoil + 简单 bonded/梁 p-y 与锚杆（可含预应力）可嵌 + 固定/弹簧/强制位移约束/边压 + 非 staged/srm/seepage/eigen/--all。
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
        // 复杂结构：ShouldUse 不再回落胖脚本；BuildFromProject/Emit 显式抛错
        // 未知约束：Apply 显式抛错，不因 AreConstraintsSupported 回落胖脚本
        // 未知荷载：Apply 显式抛错，不因 AreLoadsSupported 回落胖脚本

        if (project.Regions.Count == 0) return false;
        var mats = project.Materials.ToDictionary(m => m.Id);
        foreach (var r in project.Regions)
        {
            if (r.MaterialId is not long mid || !mats.TryGetValue(mid, out var mat))
                return false;
            if (!HardeningSoilProps.IsHs(mat.Type))
                return false;
        }

        return true;
    }

    /// <summary>
    /// 写 Tcl、把 DLL 目录加入 PATH、跑 OpenSees、写出 result.json / post.json。
    /// 忽略 GEO2D_HS_SOLVER=ctypes（永不走 ctypes）。
    /// </summary>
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
            log("[hs] 忽略 GEO2D_HS_SOLVER=ctypes；产品路径仅 OpenSees.exe + HardeningSoil.dll");
        }

        var mesh = db.LoadMeshTables(project.DbPath ?? project.ProjectPath);
        if (mesh.Nodes.Count == 0 || mesh.Elements.Count == 0)
            throw new InvalidOperationException(
                "网格表为空（mesh_nodes/mesh_elements）。请先划分网格并入库后再做 HS 静力求解。");

        (project, mesh) = AnalysisSolveFilter.Apply(project, mesh, log);
        var hint = project.ProjectPath;
        var dll = HsDllLocator.RequireDll(hint);
        log($"[hs] HardeningSoil.dll={dll} {LogTag}");

        log($"[run] {LogTag} writing Tcl from mesh_* …");
        var writer = new TclHsStaticWriter();
        var input = TclHsStaticWriter.BuildFromProject(project, mesh);
        var resultsDir = Path.Combine(project.ProjectPath, "results");
        Directory.CreateDirectory(resultsDir);
        var tclPath = Path.Combine(resultsDir, TclHsStaticWriter.ScriptFileName);
        writer.Write(input, tclPath);
        log($"[gen] {tclPath} {LogTag}");

        var runner = new OpenSeesRunner();
        var run = await runner.RunTclAsync(
            tclPath,
            onLine: line => log(line),
            requireMarkers: new[] { "STATIC_OK", "ANALYZE_RC=0", "DISP_FILE_OK", "STRESS_FILE_OK" },
            ct: ct,
            hintDir: project.ProjectPath,
            extraPathDirs: HsDllLocator.RuntimePathDirs(dll)).ConfigureAwait(false);
        log($"[run] exit={run.ExitCode} {LogTag}");
        if (run.ExitCode != 0
            || !run.Output.Contains("ANALYZE_RC=0", StringComparison.Ordinal)
            || !run.Output.Contains("STATIC_OK", StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"OpenSees HS 静力求解失败（exit={run.ExitCode}）{LogTag}。请查看上方日志。");

        var dispPath = Path.Combine(resultsDir, TclHsStaticWriter.DispOutName);
        WriteResultFiles(project, mesh, input, dispPath, resultsDir, log, run.Output);
    }

    public static void WriteResultFiles(
        ProjectData project,
        MeshTablesData mesh,
        TclHsStaticWriter.Input input,
        string dispPath,
        string resultsDir,
        Action<string>? log = null,
        string? solverOutput = null)
    {
        if (!File.Exists(dispPath))
            throw new FileNotFoundException("缺少位移结果文件: " + dispPath, dispPath);

        var disp = ElasticStaticCsharpSolve.ParseDisp(dispPath);
        var stressPath = Path.Combine(resultsDir, TclHsStaticWriter.StressOutName);
        var stress = File.Exists(stressPath)
            ? ElasticStaticCsharpSolve.ParseStress(stressPath)
            : new Dictionary<int, (double Sxx, double Syy, double Sxy)>();
        var forcePath = Path.Combine(resultsDir, TclHsStaticWriter.ForceOutName);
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
            ["solver"] = "csharp-tcl-hs",
            ["nnode"] = input.Points.Count,
            ["nelem"] = input.Cells.Count,
            ["uy_surface_m"] = uySurface,
            ["uy_surface_mm"] = uySurface * 1000.0,
            ["uy_min_mm"] = uyMin * 1000.0,
            ["vtu"] = vtu,
            ["applied_Fx"] = appliedFx,
            ["applied_Fy"] = appliedFy,
            ["k0_ic"] = input.K0Ic,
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

        var yield = PostResultFill.YieldMap(
            project, input.Cells.Select(c => (c.Tag, c.RegionId)), stress);
        var gp = PostJsonHelpers.BuildGpObject(
            input.Points, input.Cells.Select(c => (c.Tag, c.Conn)), stress, yield);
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
                }
            },
            ["solver"] = "csharp-tcl-hs",
        };
        File.WriteAllText(Path.Combine(resultsDir, "post.json"),
            PostJsonHelpers.ToText(post, indented: true), Encoding.UTF8);
        log?.Invoke($"[post] result.json / post.json written {LogTag}");
    }
}
