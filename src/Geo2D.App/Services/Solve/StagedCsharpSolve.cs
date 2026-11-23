using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 施工阶段产品求解走 C# Tcl（mesh_* → TclStagedWriter → OpenSees.exe）。
/// 分流在弹性静力、DP 静力之后：非 HS 简单 staged（含 bonded/锚杆/预应力/p-y + 稳态渗流半耦合）。
/// 过复杂结构仍走胖；稳态+瞬态渗流半耦合与阶段末 SRM 已迁；--all 由 SolveAllCasesCsharpSolve；独立 srm 见 SrmCsharpSolve。
/// </summary>
public static class StagedCsharpSolve
{
    public const string LogTag = "(staged csharp-tcl)";
    public const string SolverId = "csharp-tcl-staged";

    /// <summary>单阶段位移文件名（与 TclStagedWriter 写出一致）。</summary>
    public static string DispOutName(int stageIndex) => TclStagedWriter.DispOutName(stageIndex);

    /// <summary>单阶段土体应力文件名。</summary>
    public static string StressOutName(int stageIndex) => TclStagedWriter.StressOutName(stageIndex);

    /// <summary>单阶段结构内力文件名。</summary>
    public static string ForceOutName(int stageIndex) => TclStagedWriter.ForceOutName(stageIndex);

    /// <summary>单阶段 DP 塑性状态文件名。</summary>
    public static string PlasticOutName(int stageIndex) => TclStagedWriter.PlasticOutName(stageIndex);

    /// <summary>
    /// 施工阶段 + 土体为弹性或 MC/DP（排除 HS）+
    /// 结构限简单 bonded（含锚杆/预应力/p-y）+ 稳态/瞬态渗流半耦合 + 阶段末 SRM + 固定/弹簧/强制位移约束/边压 + 非 --all。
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
        if (SoilMaterialMix.NonlinearNames(project).Count > 1) return false;
        var mats = project.Materials.ToDictionary(m => m.Id);
        var anyHs = false;
        var anyNonHs = false;
        foreach (var r in project.Regions)
        {
            if (r.MaterialId is not long mid || !mats.TryGetValue(mid, out var mat))
                return false;
            if (HardeningSoilProps.IsHs(mat.Type))
            {
                anyHs = true;
                continue;
            }
            if (TclDpStaticWriter.IsDpOrMc(mat) || TclDpStaticWriter.IsElastic(mat))
            {
                anyNonHs = true;
                continue;
            }
            return false; // 未知材料 → 由 MainViewModel 显式错误（不回落胖脚本）
        }
        // 纯 HS staged 由 HsStagedCsharpSolve 承接；本路径：弹性、摩尔-库仑，或硬化土与弹性混区
        if (anyHs && !anyNonHs) return false;
        return anyHs || anyNonHs;
    }

    /// <summary>
    /// 写 staged.tcl、跑 OpenSees（要求 STAGED_OK）、读 stage_*_disp/stress/force.out，写出 result/post。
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
                "网格表为空（mesh_nodes/mesh_elements）。请先划分网格并入库后再做施工阶段求解。");

        (project, mesh) = AnalysisSolveFilter.Apply(project, mesh, log);
        var resultsDir = Path.Combine(project.ProjectPath, "results");
        Directory.CreateDirectory(resultsDir);

        // 半耦合：先按渗流阶段写/跑稳态渗流 Tcl，得到节点总水头
        var stageSeepHeads = await SolveStageSeepageHeadsAsync(
            project, mesh, resultsDir, log, ct).ConfigureAwait(false);

        log($"[run] {LogTag} writing Tcl from mesh_* …");
        var writer = new TclStagedWriter();
        var input = TclStagedWriter.BuildFromProject(project, mesh, stageSeepHeads: stageSeepHeads);
        var tclPath = Path.Combine(resultsDir, TclStagedWriter.ScriptFileName);
        writer.Write(input, tclPath);
        log($"[gen] {tclPath} {LogTag}");
        StageService.LogIgnoredChangeMat(project, log);
        log($"[geostatic] requested={input.Geostatic?.Requested} effective={input.Geostatic?.TclName} fallback={input.Geostatic?.Fallback} {LogTag}");

        var extraPathList = McDllLocator.MergeRuntimePaths(
            project.ProjectPath, needHs: input.HasHs, needMc: input.HasMc);
        IReadOnlyList<string>? extraPath = extraPathList.Count > 0 ? extraPathList : null;
        if (input.HasHs || input.HasMc)
            log($"[staged] plugin PATH dirs={extraPathList.Count} (HS={input.HasHs}, MC={input.HasMc}) {LogTag}");

        var runner = new OpenSeesRunner();
        var run = await runner.RunTclAsync(
            tclPath,
            onLine: line => log(line),
            requireMarkers: new[] { "STAGED_OK" },
            ct: ct,
            hintDir: project.ProjectPath,
            extraPathDirs: extraPath).ConfigureAwait(false);
        log($"[run] exit={run.ExitCode} {LogTag}");
        // requireMarkers 已校验 STAGED_OK。真 MohrCoulomb.dll 在进程退出/wipe 时偶发 AV（exit=-1073741819），
        // 但 STAGED_OK 与 stage_* 结果已落盘；与 HS staged 一样以标记为准，不因拆卸崩溃判失败。
        var stagedOk = run.Output.Contains("STAGED_OK", StringComparison.Ordinal);
        if (!stagedOk)
            throw new InvalidOperationException(
                $"OpenSees 施工阶段求解失败（exit={run.ExitCode}，无 STAGED_OK）{LogTag}。请查看上方日志。");
        if (run.ExitCode != 0)
            log($"[warn] exit={run.ExitCode} after STAGED_OK (plugin teardown); treating as success {LogTag}");

        var srmCfg = StagedSrmCoupling.FromProject(project);
        var srmSlices = input.Stages
            .Select(s => new StagedSrmCoupling.StageSlice(
                s.Srm, s.Name, s.ActiveElements, s.ActiveStructs, s.ActiveLoads, s.ActiveConstraints))
            .ToList();
        var route = RouteStageEndSrm(input);
        var srmResults = await RunStageEndSrmAsync(
            project, mesh, srmSlices, resultsDir, srmCfg, log, ct,
            hasDp: route.UseDpWriter,
            hsTrials: false,
            mixedTrials: route.MixedTrials).ConfigureAwait(false);

        WriteResultFiles(project, mesh, input, resultsDir, log, srmResults, srmCfg);
    }

    /// <summary>
    /// 对各稳态渗流耦合阶段求解水头；无渗流阶段返回空字典。
    /// 键是 <see cref="StageSetService.ActiveStages"/> 裁剪后的序号，与
    /// <c>TclStagedWriter</c> / <c>TclHsStagedWriter</c> 的 <c>stageSeepHeads</c> 查找一致。
    /// </summary>
    public static async Task<Dictionary<int, IReadOnlyDictionary<int, double>>> SolveStageSeepageHeadsAsync(
        ProjectData project,
        MeshTablesData mesh,
        string resultsDir,
        Action<string> log,
        CancellationToken ct = default)
    {
        var result = new Dictionary<int, IReadOnlyDictionary<int, double>>();
        var solveStages = StageSetService.ActiveStages(project).ToList();
        var ordered = StageService.Ordered(solveStages).ToList();
        if (!ordered.Any(StagedSeepageCoupling.IsCoupledSeepage))
            return result;

        var states = StageService.States(project, solveStages);
        if (states.Count != ordered.Count)
            throw new InvalidOperationException("StageService.States 与阶段列表长度不一致。");
        var runner = new OpenSeesRunner();
        var writer = new TclSeepageSteadyWriter();
        var catalog = AnalysisCaseService.MeshNames(project);
        var allowedGroups = TclStagedWriter.ResolveMeshGroups(null, catalog);
        var regionAllowed = new HashSet<long>(
            project.Regions
                .Where(r => allowedGroups.Contains(AnalysisCaseService.MeshKey(r)))
                .Select(r => r.Id));

        for (var i = 0; i < ordered.Count; i++)
        {
            var stg = ordered[i];
            if (!StagedSeepageCoupling.IsCoupledSeepage(stg)) continue;
            var st = states[i];
            var activeRegs = st.Regions.Where(regionAllowed.Contains).ToHashSet();
            var active = new HashSet<int>();
            foreach (var e in mesh.Elements)
            {
                if (e.RegionId is long rid && activeRegs.Contains(rid))
                    active.Add(e.Id);
            }
            var seepIn = StagedSeepageCoupling.TryBuildSeepageInput(project, mesh, active, st.WaterReg);
            if (seepIn is null)
            {
                log($"[seepage] stage {i} skip: Heads<2 or no active cells {LogTag}");
                continue;
            }
            if (seepIn.UsedDefaultK)
                log($"[seepage] stage {i} some regions missing k; default {TclSeepageSteadyWriter.KDefault:g} m/s {LogTag}");
            var tcl = Path.Combine(resultsDir, StagedSeepageCoupling.SeepageScriptName(i));
            var headName = StagedSeepageCoupling.HeadOutName(i);
            writer.Write(seepIn, tcl, headName);
            log($"[gen] {tcl} {LogTag}");
            var run = await runner.RunTclAsync(
                tcl,
                onLine: line => log(line),
                requireMarkers: new[] { "ANALYZE_RC=0", "HEAD_FILE_OK" },
                ct: ct,
                hintDir: project.ProjectPath).ConfigureAwait(false);
            if (!run.Ok)
                throw new InvalidOperationException(
                    $"阶段 {i} 渗流求解失败（exit={run.ExitCode}）{LogTag}。");
            var heads = SeepageCsharpSolve.ParseHead(Path.Combine(resultsDir, headName));
            result[i] = heads;
            log($"[seepage] stage {i} heads={heads.Count} {LogTag}");
        }
        return result;
    }


    /// <summary>
    /// 阶段末强度折减试算用哪条静力 Tcl。
    /// 真摩尔-库仑用 <see cref="TclDpStaticWriter"/>。Drucker-Prager 在组装前拒绝。
    /// 含硬化土的混区用 <see cref="TclMixedStaticWriter"/>。
    /// </summary>
    public readonly record struct StageEndSrmRoute(bool UseDpWriter, bool MixedTrials);

    /// <summary>按本步施工阶段材料选择阶段末 SRM 的静力写出器。</summary>
    public static StageEndSrmRoute RouteStageEndSrm(TclStagedWriter.Input input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var mixed = input.HasHs && (input.HasDp || input.HasMc || input.HasElastic);
        return new StageEndSrmRoute((input.HasDp || input.HasMc) && !mixed, mixed);
    }

    /// <summary>
    /// 对各勾选 Srm 的阶段：在阶段末激活子网上做强度折减试算，对齐胖脚本 srm_coupled_search。
    /// hsTrials=true 时用 TclHsStaticWriter + HardeningSoil.dll。
    /// BuildFromProject、Write 与 <see cref="OperationCanceledException"/> 原样上抛。
    /// </summary>
    public static Task<List<StagedSrmCoupling.Result>> RunStageEndSrmAsync(
        ProjectData project,
        MeshTablesData mesh,
        IReadOnlyList<StagedSrmCoupling.StageSlice> stages,
        string resultsDir,
        StagedSrmCoupling.Cfg cfg,
        Action<string> log,
        CancellationToken ct = default,
        bool hasDp = false,
        bool hsTrials = false,
        bool mixedTrials = false)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(stages);
        ArgumentNullException.ThrowIfNull(cfg);
        log ??= _ => { };

        var results = new List<StagedSrmCoupling.Result>();
        if (stages.Any(s => s.Srm))
            SoilMaterialMix.ThrowIfElasticSoilForSrm(project);
        var needMcSrm = project.Regions.Any(r =>
            r.MaterialId is long mid
            && project.Materials.FirstOrDefault(m => m.Id == mid) is { } mm
            && TclDpStaticWriter.PreferTrueMcPlugin(mm));
        var extraPathList = McDllLocator.MergeRuntimePaths(
            project.ProjectPath, needHs: hsTrials || mixedTrials, needMc: needMcSrm);
        IReadOnlyList<string>? extraPath = extraPathList.Count > 0 ? extraPathList : null;
        if (extraPath != null)
            log($"[srm-coupled] plugin PATH dirs={extraPathList.Count} {LogTag}");

        var runner = new OpenSeesRunner();
        for (var si = 0; si < stages.Count; si++)
        {
            var spec = stages[si];
            if (!spec.Srm) continue;
            if (spec.ActiveElements.Count == 0)
            {
                log($"[srm-coupled] stage {si} skip: no active elements {LogTag}");
                continue;
            }

            var subMesh = StagedSrmCoupling.FilterMesh(mesh, spec.ActiveElements);
            var charLen = StagedSrmCoupling.CharLength(subMesh);
            var activeStructs = spec.ActiveStructs;
            var trialDir = Path.Combine(resultsDir, string.Create(CultureInfo.InvariantCulture, $"srm_stage_{si}"));
            Directory.CreateDirectory(trialDir);

            log(string.Create(CultureInfo.InvariantCulture,
                $"[srm-coupled] 试算阶段 {si}:{spec.Name}  initial={cfg.InitialFactor:g} increment={cfg.FactorIncrement:g} resolution={cfg.Resolution:g} 激活 {spec.ActiveElements.Count} 单元 {LogTag}"));

            bool Trial(double srf)
            {
                ct.ThrowIfCancellationRequested();
                var trialProj = StagedSrmCoupling.CloneForTrial(
                    project, srf, activeStructs, spec.ActiveLoads, spec.ActiveConstraints);
                var tclPath = Path.Combine(trialDir,
                    "trial_" + srf.ToString("0.######", CultureInfo.InvariantCulture).Replace(".", "p") + ".tcl");
                const string dispName = "srm_disp.out";
                if (mixedTrials)
                {
                    var input = TclMixedStaticWriter.BuildFromProject(trialProj, subMesh);
                    new TclMixedStaticWriter().Write(input, tclPath, dispOutName: dispName);
                }
                else if (hsTrials)
                {
                    var input = TclHsStaticWriter.BuildFromProject(trialProj, subMesh);
                    new TclHsStaticWriter().Write(input, tclPath, dispOutName: dispName);
                }
                else if (hasDp)
                {
                    var input = TclDpStaticWriter.BuildFromProject(trialProj, subMesh);
                    new TclDpStaticWriter().Write(input, tclPath, dispOutName: dispName);
                }
                else
                {
                    var input = TclElasticStaticWriter.BuildFromProject(trialProj, subMesh);
                    new TclElasticStaticWriter().Write(input, tclPath, dispOutName: dispName);
                }

                // 不把 ANALYZE_RC=0 设成必需标记：不收敛时 Tcl 会 exit，搜索应记失败并继续，而不是中断。
                // 真 MohrCoulomb.dll 在结果落盘后偶发访问冲突（exit=-1073741819），与施工阶段主算一样以 ANALYZE_RC=0 为准。
                var run = runner.RunTcl(
                    tclPath,
                    onLine: line => log(line),
                    requireMarkers: Array.Empty<string>(),
                    hintDir: project.ProjectPath,
                    extraPathDirs: extraPath,
                    ct: ct);
                if (!run.Output.Contains("ANALYZE_RC=0", StringComparison.Ordinal))
                {
                    log(string.Create(CultureInfo.InvariantCulture,
                        $"[srm-coupled] SRF={srf:0.####} 不收敛 exit={run.ExitCode} {LogTag}"));
                    return false;
                }
                if (run.ExitCode != 0)
                    log($"[warn] SRF={srf.ToString("0.####", CultureInfo.InvariantCulture)} exit={run.ExitCode} after ANALYZE_RC=0 (plugin teardown) {LogTag}");

                var dispPath = Path.Combine(trialDir, dispName);
                if (!File.Exists(dispPath))
                    dispPath = Path.Combine(Path.GetDirectoryName(tclPath)!, dispName);
                if (!File.Exists(dispPath))
                {
                    log(string.Create(CultureInfo.InvariantCulture,
                        $"[srm-coupled] SRF={srf:0.####} 无位移文件 {LogTag}"));
                    return false;
                }
                var disp = ElasticStaticCsharpSolve.ParseDisp(dispPath);
                var umax = StagedSrmCoupling.MaxDispMagnitude(disp);
                if (charLen > 0 && umax > cfg.ULimitRatio * charLen)
                {
                    log(string.Create(CultureInfo.InvariantCulture,
                        $"[srm-coupled] SRF={srf:0.####} 位移过大 umax={umax:0.####} m {LogTag}"));
                    return false;
                }
                log(string.Create(CultureInfo.InvariantCulture,
                    $"[srm-coupled] SRF={srf:0.####} 收敛 umax={umax * 1000:0.###} mm {LogTag}"));
                return true;
            }

            var res = StagedSrmCoupling.Search(cfg, Trial, si, spec.Name, spec.ActiveElements.Count);
            results.Add(res);
            log($"[srm-coupled] {res.Message} {LogTag}");
        }

        return Task.FromResult(results);
    }

    /// <summary>
    /// 当前阶段地表竖向位移（m）。ymax 与地表节点只取活动单元上的节点，
    /// 避免开挖后原地表已去活、位移无意义时把 uy_surface 收成 0。没有活动节点时回退到全部网格节点。
    /// </summary>
    public static double SurfaceUy(
        IReadOnlyDictionary<int, (double X, double Y)> points,
        IEnumerable<(int Tag, IReadOnlyList<int> Conn, long RegionId)>? cells,
        IReadOnlyCollection<int>? activeElements,
        IReadOnlyDictionary<int, (double Ux, double Uy)> disp)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(disp);
        IEnumerable<KeyValuePair<int, (double X, double Y)>> pool = points;
        if (activeElements is { Count: > 0 } && cells is not null)
        {
            var active = activeElements as IReadOnlySet<int> ?? activeElements.ToHashSet();
            var nodes = new HashSet<int>();
            foreach (var (tag, conn, _) in cells)
            {
                if (conn is null || !active.Contains(tag)) continue;
                foreach (var n in conn)
                    nodes.Add(n);
            }
            if (nodes.Count > 0)
                pool = points.Where(kv => nodes.Contains(kv.Key));
        }

        var ys = pool.Select(kv => kv.Value.Y).ToList();
        var ymax = ys.Count > 0 ? ys.Max() : 0.0;
        var span = ys.Count > 0 ? ys.Max() - ys.Min() : 1.0;
        var tol = 1e-6 * Math.Max(span, 1.0);
        var surf = pool
            .Where(kv => Math.Abs(kv.Value.Y - ymax) < tol && disp.ContainsKey(kv.Key))
            .Select(kv => disp[kv.Key].Uy)
            .ToList();
        if (surf.Count > 0)
            return surf.Min();
        // 活动节点 ∩ disp：避免退回全 disp（开挖后底边 uy=0 会盖掉真实顶面）。
        var activeUy = pool
            .Where(kv => disp.ContainsKey(kv.Key))
            .Select(kv => disp[kv.Key].Uy)
            .ToList();
        return activeUy.Count > 0 ? activeUy.Min() : 0.0;
    }

    /// <summary>从各阶段 disp/stress/force.out 写出 result.json / post.json（staged 形，solver=csharp-tcl-staged）。</summary>
    public static void WriteResultFiles(
        ProjectData project,
        MeshTablesData mesh,
        TclStagedWriter.Input input,
        string resultsDir,
        Action<string>? log = null,
        IReadOnlyList<StagedSrmCoupling.Result>? srmResults = null,
        StagedSrmCoupling.Cfg? srmCfg = null)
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
                throw new FileNotFoundException($"缺少阶段位移结果文件: {dispPath}", dispPath);

            var disp = ElasticStaticCsharpSolve.ParseDisp(dispPath);
            var stressPath = Path.Combine(resultsDir, StressOutName(si));
            var stress = File.Exists(stressPath)
                ? ElasticStaticCsharpSolve.ParseStress(stressPath)
                : new Dictionary<int, (double Sxx, double Syy, double Sxy)>();
            var forcePath = Path.Combine(resultsDir, ForceOutName(si));
            var forces = File.Exists(forcePath)
                ? ParseLocalForces(forcePath)
                : new Dictionary<int, double[]>();
            var plasticPath = Path.Combine(resultsDir, PlasticOutName(si));
            var plastic = File.Exists(plasticPath)
                ? PostResultFill.ParsePlasticPoints(plasticPath)
                : null;
            var key = string.Create(CultureInfo.InvariantCulture, $"stage:{si}");
            mainKey = key;

            var uySurface = SurfaceUy(input.Points, input.Cells, spec.ActiveElements, disp);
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
            var structs = ActiveStructHeaders(project, spec.ActiveStructs, input.Structs, forces, input.Points);
            var target = new JsonObject
            {
                ["disp"] = dispObj,
                ["gp"] = gp,
                ["structs"] = structs,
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
            ["reaction_Rx"] = 0.0,
            ["reaction_Ry"] = 0.0,
            ["spring_Rx"] = 0.0,
            ["spring_Ry"] = 0.0,
            ["spring_max_def_m"] = 0.0,
        };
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
            ["init_method"] = input.Geostatic?.TclName ?? "gravity",
            ["init_fallback"] = input.Geostatic?.Fallback ?? "",
            ["solver"] = SolverId,
            ["srm_coupled"] = srmArr,
        };
        File.WriteAllText(Path.Combine(resultsDir, "post.json"),
            PostJsonHelpers.ToText(post, indented: false), Encoding.UTF8);

        log?.Invoke(
            $"[out] {LogTag} stages={input.Stages.Count} uy_surface={lastUySurface * 1000:F4} mm -> result.json / post.json");
    }

    /// <summary>
    /// 后处理要求每个构件对象含 id、name、type、element。
    /// 有结构 plan 与 localForce 时写 post_elements（梁 [N1,V1,M1,N2,V2,M2]）；否则只写身份，内力图为空。
    /// </summary>
    public static JsonArray ActiveStructHeaders(
        ProjectData project,
        IEnumerable<long> activeIds,
        TclStructElems.Plan? plan = null,
        IReadOnlyDictionary<int, double[]>? localForces = null,
        IReadOnlyDictionary<int, (double X, double Y)>? points = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        var arr = new JsonArray();
        foreach (var mid in activeIds.OrderBy(x => x))
        {
            var mem = project.StructMembers.FirstOrDefault(m => m.Id == mid);
            var tpl = mem == null ? null : project.StructTemplates.FirstOrDefault(t => t.Id == mem.TemplateId);
            var element = tpl?.Element ?? "";
            if (tpl != null)
            {
                try { element = StructService.Equivalent(project, tpl).Element; }
                catch (ArgumentException) { /* 缺截面时保留模板上的单元类型 */ }
            }
            var obj = new JsonObject
            {
                ["id"] = mid,
                ["name"] = mem?.Name ?? "",
                ["type"] = tpl?.Type ?? "",
                ["element"] = element,
            };
            if (plan != null && points != null)
            {
                var rec = plan.Members.FirstOrDefault(m => m.Id == mid);
                if (rec != null)
                    obj["post_elements"] = PostElementsFor(
                        rec, plan, localForces ?? new Dictionary<int, double[]>(), points);
            }
            arr.Add(obj);
        }
        return arr;
    }

    /// <summary>把 OpenSees localForce 行解析为 tag → 分量。</summary>
    public static Dictionary<int, double[]> ParseLocalForces(string path)
    {
        var d = new Dictionary<int, double[]>();
        if (!File.Exists(path)) return d;
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) continue;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var tag)) continue;
            var vals = new double[parts.Length - 1];
            var ok = true;
            for (var i = 1; i < parts.Length; i++)
            {
                if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out vals[i - 1]))
                {
                    ok = false;
                    break;
                }
            }
            if (ok) d[tag] = vals;
        }
        return d;
    }

    /// <summary>构件下梁/桁架单元的 post_elements 数组。</summary>
    private static JsonArray PostElementsFor(
        TclStructElems.MemberRec rec,
        TclStructElems.Plan plan,
        IReadOnlyDictionary<int, double[]> localForces,
        IReadOnlyDictionary<int, (double X, double Y)> points)
    {
        var pe = new JsonArray();
        void Add(int tag, bool bond)
        {
            int i = 0, j = 0;
            var found = false;
            foreach (var b in plan.Beams)
            {
                if (b.Tag != tag) continue;
                i = b.I; j = b.J; found = true; break;
            }
            if (!found)
            {
                foreach (var t in plan.Trusses)
                {
                    if (t.Tag != tag) continue;
                    i = t.I; j = t.J; found = true; break;
                }
            }
            if (!found) return;
            var (xi, yi) = TclStructElems.NodeXy(i, points, plan);
            var (xj, yj) = TclStructElems.NodeXy(j, points, plan);
            localForces.TryGetValue(tag, out var loc);
            loc ??= Array.Empty<double>();
            pe.Add(new JsonObject
            {
                ["tag"] = tag,
                ["i"] = i,
                ["j"] = j,
                ["xi"] = xi,
                ["yi"] = yi,
                ["xj"] = xj,
                ["yj"] = yj,
                ["local"] = PostJsonHelpers.Doubles(loc),
                ["basic"] = new JsonArray(),
                ["bond"] = bond,
            });
        }
        foreach (var tag in rec.ElementTags) Add(tag, false);
        foreach (var tag in rec.BondElementTags) Add(tag, true);
        return pe;
    }
}
