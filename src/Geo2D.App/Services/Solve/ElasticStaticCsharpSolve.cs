using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 弹性静力产品求解走 C# Tcl（mesh_* → OpenSees.exe）。
/// 不支持项仍走胖 Generate；--all 由 SolveAllCasesCsharpSolve 编排（不回落胖 --all）。
/// </summary>
public static class ElasticStaticCsharpSolve
{
    public const string LogTag = "(elastic-static csharp-tcl)";

    /// <summary>
    /// 是否应走本路径：静力 + 土体均为弹性 + 允许简单 bonded 结构与锚杆（可含预应力）+ 自重/边压/静水压/点力 + 固定/弹簧/强制位移 + 非 --all。
    /// mesh_* 是否已入库在求解时再检查（空表抛明确中文错误）。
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

        // 面绑定材料须全为弹性；无区域则不走（避免空壳误分流）
        if (project.Regions.Count == 0) return false;
        var mats = project.Materials.ToDictionary(m => m.Id);
        foreach (var r in project.Regions)
        {
            if (r.MaterialId is not long mid || !mats.TryGetValue(mid, out var mat))
                return false;
            if (!IsElasticMaterial(mat))
                return false;
        }

        return true;
    }

    public static bool IsElasticMaterial(MaterialModel m)
    {
        var t = (m.Type ?? "").Trim();
        return t.Length == 0
               || t.Equals("ElasticIsotropic", StringComparison.OrdinalIgnoreCase)
               || t.Equals("elastic", StringComparison.OrdinalIgnoreCase)
               || t.Equals("Elastic", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 写 Tcl、跑 OpenSees、写出 result.json / post.json（供 ReadResult / LoadPostResults）。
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

        var mesh = db.LoadMeshTables(project.DbPath ?? project.ProjectPath);
        if (mesh.Nodes.Count == 0 || mesh.Elements.Count == 0)
            throw new InvalidOperationException(
                "网格表为空（mesh_nodes/mesh_elements）。请先划分网格并入库后再做弹性静力求解。");

        (project, mesh) = AnalysisSolveFilter.Apply(project, mesh, log);
        log($"[run] {LogTag} writing Tcl from mesh_* …");
        var writer = new TclElasticStaticWriter();
        var input = TclElasticStaticWriter.BuildFromProject(project, mesh);
        var resultsDir = Path.Combine(project.ProjectPath, "results");
        Directory.CreateDirectory(resultsDir);
        var tclPath = Path.Combine(resultsDir, TclElasticStaticWriter.ScriptFileName);
        writer.Write(input, tclPath);
        log($"[gen] {tclPath} {LogTag}");

        var runner = new OpenSeesRunner();
        var run = await runner.RunTclAsync(
            tclPath,
            onLine: line => log(line),
            ct: ct,
            hintDir: project.ProjectPath).ConfigureAwait(false);
        log($"[run] exit={run.ExitCode} {LogTag}");
        if (!run.Ok)
            throw new InvalidOperationException(
                $"OpenSees 弹性静力求解失败（exit={run.ExitCode}）{LogTag}。请查看上方日志。");

        var dispPath = Path.Combine(resultsDir, TclElasticStaticWriter.DispOutName);
        var stressPath = Path.Combine(resultsDir, TclElasticStaticWriter.StressOutName);
        WriteResultFiles(project, mesh, input, dispPath, stressPath, resultsDir, log, run.Output);
    }

    /// <summary>从 recorder 写出 result.json / post.json（最小静力形，对齐胖脚本字段）。</summary>
    public static void WriteResultFiles(
        ProjectData project,
        MeshTablesData mesh,
        TclElasticStaticWriter.Input input,
        string dispPath,
        string stressPath,
        string resultsDir,
        Action<string>? log = null,
        string? solverOutput = null)
    {
        if (!File.Exists(dispPath))
            throw new FileNotFoundException("缺少位移结果文件: " + dispPath, dispPath);

        var disp = ParseDisp(dispPath);
        var stress = File.Exists(stressPath) ? ParseStress(stressPath) : new Dictionary<int, (double Sxx, double Syy, double Sxy)>();
        var forcePath = Path.Combine(resultsDir, TclElasticStaticWriter.ForceOutName);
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
        // 本步不强制写 VTU；result 仍带路径字段，后处理以 post.json 为主
        var res = new JsonObject
        {
            ["target"] = string.IsNullOrWhiteSpace(project.SolveTarget) ? "all" : project.SolveTarget,
            ["analysis"] = "static",
            ["solver"] = "csharp-tcl",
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
        {
            if (!input.Points.ContainsKey(n)) continue; // 梁孪生不进土节点表
            dispObj[n.ToString(CultureInfo.InvariantCulture)] = new JsonArray(ux, uy);
        }

        var gp = PostJsonHelpers.BuildGpObject(
            input.Points,
            input.Cells.Select(c => (c.Tag, c.Conn)),
            stress);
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
            ["solver"] = "csharp-tcl",
        };
        File.WriteAllText(Path.Combine(resultsDir, "post.json"),
            PostJsonHelpers.ToText(post, indented: false), Encoding.UTF8);

        log?.Invoke($"[out] {LogTag} uy_surface={uySurface * 1000:F4} mm -> result.json / post.json");
    }

    public static Dictionary<int, (double Ux, double Uy)> ParseDisp(string path)
    {
        var d = new Dictionary<int, (double, double)>();
        var row = 0;
        foreach (var raw in File.ReadLines(path))
        {
            row++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3
                || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var ux)
                || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var uy)
                || !double.IsFinite(ux) || !double.IsFinite(uy) || !d.TryAdd(n, (ux, uy)))
                throw new InvalidDataException($"位移数据无效或重复：{path}，第 {row} 行。");
        }
        if (d.Count == 0) throw new InvalidDataException($"位移结果为空：{path}");
        return d;
    }

    public static Dictionary<int, (double Sxx, double Syy, double Sxy)> ParseStress(string path)
    {
        var d = new Dictionary<int, (double, double, double)>();
        var row = 0;
        foreach (var raw in File.ReadLines(path))
        {
            row++;
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4
                || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var e)
                || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var sxx)
                || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out var syy)
                || !double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var sxy)
                || !double.IsFinite(sxx) || !double.IsFinite(syy) || !double.IsFinite(sxy)
                || !d.TryAdd(e, (sxx, syy, sxy)))
                throw new InvalidDataException($"应力数据无效或重复：{path}，第 {row} 行。");
        }
        return d;
    }
}
