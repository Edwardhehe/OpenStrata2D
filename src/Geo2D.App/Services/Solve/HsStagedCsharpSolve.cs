using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// HS 施工阶段产品求解：mesh_* → TclHsStagedWriter → OpenSees.exe + HardeningSoil.dll。
/// 禁止 ctypes。分流在 HS 静力之后、非 HS staged 之前。
/// </summary>
public static class HsStagedCsharpSolve
{
    public const string LogTag = "(hs-staged csharp-tcl)";
    public const string SolverId = "csharp-tcl-hs-staged";

    public static string DispOutName(int stageIndex) => TclHsStagedWriter.DispOutName(stageIndex);

    /// <summary>单阶段土体应力文件名。</summary>
    public static string StressOutName(int stageIndex) => TclHsStagedWriter.StressOutName(stageIndex);

    /// <summary>单阶段结构内力文件名。</summary>
    public static string ForceOutName(int stageIndex) => TclHsStagedWriter.ForceOutName(stageIndex);

    /// <summary>单阶段塑性状态文件名。</summary>
    public static string PlasticOutName(int stageIndex) => TclHsStagedWriter.PlasticOutName(stageIndex);

    /// <summary>
    /// 调用 OpenSees 之前删除本次各阶段将要重写的位移、应力、内力和塑性文件。
    /// 名字与 <see cref="TclHsStagedWriter.DispOutName"/>、<see cref="TclHsStagedWriter.StressOutName"/>、
    /// <see cref="TclHsStagedWriter.ForceOutName"/>、<see cref="TclHsStagedWriter.PlasticOutName"/> 一致。
    /// 只删除阶段下标 0 到 <paramref name="stageCount"/> − 1，同目录里的其它文件保留。
    /// </summary>
    /// <param name="resultsDir">结果目录。</param>
    /// <param name="stageCount">本次阶段数。</param>
    internal static void DeleteStageResultFiles(string resultsDir, int stageCount)
    {
        ArgumentException.ThrowIfNullOrEmpty(resultsDir);
        if (stageCount < 0)
            throw new ArgumentOutOfRangeException(nameof(stageCount));
        for (var i = 0; i < stageCount; i++)
        {
            File.Delete(Path.Combine(resultsDir, TclHsStagedWriter.DispOutName(i)));
            File.Delete(Path.Combine(resultsDir, TclHsStagedWriter.StressOutName(i)));
            File.Delete(Path.Combine(resultsDir, TclHsStagedWriter.ForceOutName(i)));
            File.Delete(Path.Combine(resultsDir, TclHsStagedWriter.PlasticOutName(i)));
        }
    }

    /// <summary>
    /// staged + 全土 HS + 简单 bonded（含锚/预应力/p-y）+ 稳态/瞬态渗流半耦合 + 阶段末 SRM + 非 --all。
    /// </summary>
    public static bool ShouldUse(ProjectData project, bool solveAllCases = false)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (solveAllCases) return false;
        if (!ScriptGenerator.IsStaged(project)) return false;
        if (ScriptGenerator.IsSrm(project)
            || ScriptGenerator.IsSeepage(project)
            || ScriptGenerator.IsEigen(project))
            return false;

        // 稳态/瞬态渗流半耦合 + 阶段末 SRM 走 C# Tcl（IsStillExcluded 暂无项）
        if (project.Stages.Any(StagedSeepageCoupling.IsStillExcluded))
            return false;
        // 复杂结构：RunAsync/BuildFromProject 显式抛错，不因 IsSimpleSupported 回落胖脚本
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
                "网格表为空（mesh_nodes/mesh_elements）。请先划分网格并入库后再做 HS 施工阶段求解。");

        (project, mesh) = AnalysisSolveFilter.Apply(project, mesh, log);
        var dll = HsDllLocator.RequireDll(project.ProjectPath);
        var mingw = HsDllLocator.MingwRuntimeDirs();
        log($"[hs] HardeningSoil.dll={dll} {LogTag}");
        if (mingw.Count > 0)
            log($"[hs] mingw runtime={string.Join(Path.PathSeparator.ToString(), mingw)} {LogTag}");
        else
            log($"[hs] 警告：未找到 MinGW 运行库目录（libgfortran）。请安装 MSYS2 ucrt64 或设置 GEO2D_MINGW_BIN。{LogTag}");

        var resultsDir = Path.Combine(project.ProjectPath, "results");
        Directory.CreateDirectory(resultsDir);

        var stageSeepHeads = await StagedCsharpSolve.SolveStageSeepageHeadsAsync(
            project, mesh, resultsDir, log, ct).ConfigureAwait(false);

        log($"[run] {LogTag} writing Tcl from mesh_* …");
        var writer = new TclHsStagedWriter();
        var input = TclHsStagedWriter.BuildFromProject(project, mesh, stageSeepHeads: stageSeepHeads);
        var tclPath = Path.Combine(resultsDir, TclHsStagedWriter.ScriptFileName);
        writer.Write(input, tclPath);
        log($"[gen] {tclPath} {LogTag}");
        StageService.LogIgnoredChangeMat(project, log);
        log($"[geostatic] requested={input.Geostatic?.Requested} effective={input.Geostatic?.TclName} fallback={input.Geostatic?.Fallback} {LogTag}");
        DeleteStageResultFiles(resultsDir, input.Stages.Count);

        var runner = new OpenSeesRunner();
        var run = await runner.RunTclAsync(
            tclPath,
            onLine: line => log(line),
            requireMarkers: new[] { "DISP_FILE_OK", "STAGED_OK" },
            ct: ct,
            hintDir: project.ProjectPath,
            extraPathDirs: HsDllLocator.RuntimePathDirs(dll)).ConfigureAwait(false);
        log($"[run] exit={run.ExitCode} {LogTag}");

        if (run.ExitCode != 0)
            throw new InvalidOperationException($"OpenSees 硬化土施工阶段异常退出（exit={run.ExitCode}）。{LogTag}");

        var srmCfg = StagedSrmCoupling.FromProject(project);
        var srmSlices = input.Stages
            .Select(s => new StagedSrmCoupling.StageSlice(
                s.Srm, s.Name, s.ActiveElements, s.ActiveStructs, s.ActiveLoads, s.ActiveConstraints))
            .ToList();
        var srmResults = await StagedCsharpSolve.RunStageEndSrmAsync(
            project, mesh, srmSlices, resultsDir, srmCfg, log, ct,
            hasDp: false, hsTrials: true).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        WriteResultFiles(project, mesh, input, resultsDir, log, srmResults, srmCfg, run.Output);
    }

    public static void WriteResultFiles(
        ProjectData project,
        MeshTablesData mesh,
        TclHsStagedWriter.Input input,
        string resultsDir,
        Action<string>? log = null,
        IReadOnlyList<StagedSrmCoupling.Result>? srmResults = null,
        StagedSrmCoupling.Cfg? srmCfg = null,
        string? solverOutput = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(input);
        if (input.Stages.Count == 0)
            throw new InvalidOperationException("无施工阶段结果可写。");

        Directory.CreateDirectory(resultsDir);

        var allCellTags = input.Cells.Select(c => c.Tag).ToHashSet();
        var targets = new JsonObject();
        var stagesMeta = new JsonArray();
        var history = new JsonArray();
        double lastUySurface = 0;
        string mainKey = "stage:0";

        for (var si = 0; si < input.Stages.Count; si++)
        {
            var spec = input.Stages[si];
            var dispPath = Path.Combine(resultsDir, DispOutName(si));
            if (!File.Exists(dispPath))
                throw new FileNotFoundException($"缺少阶段 {si} 位移结果文件: {dispPath}", dispPath);

            var disp = ElasticStaticCsharpSolve.ParseDisp(dispPath);
            var stressPath = Path.Combine(resultsDir, StressOutName(si));
            var stress = File.Exists(stressPath)
                ? ElasticStaticCsharpSolve.ParseStress(stressPath)
                : new Dictionary<int, (double Sxx, double Syy, double Sxy)>();
            var forcePath = Path.Combine(resultsDir, ForceOutName(si));
            var forces = File.Exists(forcePath)
                ? StagedCsharpSolve.ParseLocalForces(forcePath)
                : new Dictionary<int, double[]>();
            var plasticPath = Path.Combine(resultsDir, PlasticOutName(si));
            var plastic = File.Exists(plasticPath)
                ? PostResultFill.ParsePlasticPoints(plasticPath)
                : null;
            var key = string.Create(CultureInfo.InvariantCulture, $"stage:{si}");
            mainKey = key;

            var uySurface = StagedCsharpSolve.SurfaceUy(input.Points, input.Cells, spec.ActiveElements, disp);
            lastUySurface = uySurface;

            var dispObj = new JsonObject();
            foreach (var (n, (ux, uy)) in disp.OrderBy(k => k.Key))
                dispObj[n.ToString(CultureInfo.InvariantCulture)] = new JsonArray(ux, uy);

            var inactive = allCellTags.Except(spec.ActiveElements).OrderBy(x => x).ToList();
            var inactiveArr = new JsonArray();
            foreach (var tagIn in inactive)
                inactiveArr.Add(JsonValue.Create(tagIn));

            var activeCells = input.Cells.Where(c => spec.ActiveElements.Contains(c.Tag)).ToList();
            var gp = PostResultFill.BuildSoilGp(project, input.Points, activeCells, stress, plastic);
            var structs = StagedCsharpSolve.ActiveStructHeaders(
                project, spec.ActiveStructs, input.Structs, forces, input.Points);
            var target = new JsonObject
            {
                ["disp"] = dispObj,
                ["gp"] = gp,
                ["structs"] = structs,
                ["contacts"] = ContactPost.ToJson(Path.Combine(resultsDir, $"contact_{si}.out"), input.Contact),
                ["inactive"] = inactiveArr,
            };
            PostResultFill.AttachWater(target, spec.WaterReg);
            targets[key] = target;

            stagesMeta.Add(new JsonObject
            {
                ["index"] = si,
                ["seq"] = spec.Seq,
                ["id"] = spec.StageId,
                ["name"] = spec.Name,
                ["target"] = key,
                ["uy_surface_m"] = uySurface,
                ["uy_surface_mm"] = uySurface * 1000.0,
                ["n_active"] = spec.ActiveElements.Count,
            });

            history.Add(PostResultFill.HistoryStage(
                si, spec.Seq, spec.Name, spec.ActiveElements.Count, disp, structs));
        }

        var vtu = Path.Combine(resultsDir, "model.vtu");
        var res = new JsonObject
        {
            ["target"] = mainKey,
            ["analysis"] = "staged",
            ["solver"] = SolverId,
            ["nnode"] = input.Points.Count,
            ["nelem"] = input.Cells.Count,
            ["uy_surface_m"] = lastUySurface,
            ["uy_surface_mm"] = lastUySurface * 1000.0,
            ["vtu"] = vtu,
            ["stages"] = stagesMeta.DeepClone(),
            ["k0_ic"] = input.K0Ic,
        };
        TclReactions.AddTo(res, solverOutput, input.Stages[^1].Springs.Count > 0);
        var nodes = new JsonObject();
        foreach (var (id, (x, y)) in input.Points.OrderBy(k => k.Key))
            nodes[id.ToString(CultureInfo.InvariantCulture)] = new JsonArray(x, y);

        var cells = new JsonArray();
        foreach (var (tag, conn, rid) in input.Cells)
            cells.Add(new JsonArray(tag, new JsonArray(conn.Select(n => (JsonNode)n).ToArray()), rid));

        var water = new JsonObject();
        foreach (var r in project.Regions)
            water[r.Id.ToString(CultureInfo.InvariantCulture)] = r.WaterTableY;

        var srmArr = new JsonArray();
        if (srmResults is not null)
        {
            var cfg = srmCfg ?? StagedSrmCoupling.FromProject(project);
            foreach (var r in srmResults)
                srmArr.Add(StagedSrmCoupling.ToJson(r, cfg));
        }

        var post = new JsonObject
        {
            ["main"] = mainKey,
            ["nodes"] = nodes,
            ["cells"] = cells,
            ["water"] = water,
            ["gamma_w"] = 9810.0,
            ["targets"] = targets,
            ["stages"] = stagesMeta,
            ["history"] = history,
            ["init_method"] = input.Geostatic?.TclName ?? "k0",
            ["init_fallback"] = input.Geostatic?.Fallback ?? "",
            ["solver"] = SolverId,
            ["srm_coupled"] = srmArr,
        };
        res["srm_coupled"] = srmArr.DeepClone();
        res["init_method"] = post["init_method"]!.DeepClone();
        res["init_fallback"] = post["init_fallback"]!.DeepClone();
        File.WriteAllText(Path.Combine(resultsDir, "result.json"),
            PostJsonHelpers.ToText(res, indented: true), Encoding.UTF8);

        File.WriteAllText(Path.Combine(resultsDir, "post.json"),
            PostJsonHelpers.ToText(post, indented: false), Encoding.UTF8);

        log?.Invoke(
            $"[out] {LogTag} stages={input.Stages.Count} uy_surface={lastUySurface * 1000:F4} mm -> result.json / post.json");
    }
}
