using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Geo2D.App.Models;



namespace Geo2D.App.Services;



/// <summary>
/// 独立边坡稳定 SRM（analysis_mode=srm）：复用 <see cref="StagedSrmCoupling"/> 折减/搜索，
/// 每试算走 C# Tcl Writer + OpenSees.exe（与阶段末 RunStageEndSrmAsync 同后端）。
/// 禁 Linear+1e8 / ctypes / OpenSeesPy。
/// </summary>
public static class SrmCsharpSolve
{
    public const string LogTag = "(srm csharp-tcl)";
    public const string SolverId = "csharp-tcl-srm";



    /// <summary>
    /// analysis_mode=srm + 材料可被 Elastic/Dp/Hs 静力 Writer 承接 + 简单结构/约束/荷载；非 --all。
    /// </summary>
    public static bool ShouldUse(ProjectData project, bool solveAllCases = false)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (solveAllCases) return false;
        if (!ScriptGenerator.IsSrm(project)) return false;
        if (ScriptGenerator.IsStaged(project)
            || ScriptGenerator.IsSeepage(project)
            || ScriptGenerator.IsEigen(project))
            return false;
        // 复杂结构：RunAsync/BuildFromProject 显式抛错，不因 IsSimpleSupported 回落胖脚本
        // 未知约束：Apply 显式抛错
        // 未知荷载：Apply 显式抛错



        if (project.Regions.Count == 0) return false;
        if (SoilMaterialMix.NonlinearNames(project).Count > 1) return false;
        if (SoilMaterialMix.HasElasticSoil(project)) return false;
        var mats = project.Materials.ToDictionary(m => m.Id);
        var anyHs = false;
        var anyDp = false;
        foreach (var r in project.Regions)
        {
            if (r.MaterialId is not long mid || !mats.TryGetValue(mid, out var mat))
                return false;
            if (HardeningSoilProps.IsHs(mat.Type))
                anyHs = true;
            else if (TclDpStaticWriter.IsDpOrMc(mat))
                anyDp = true;
            else
                return false;
        }

        return anyHs || anyDp;
    }



    public static async Task RunAsync(
        ProjectData project,
        ProjectDbService db,
        Action<string> log,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(db);
        SoilMaterialMix.ThrowIfMultipleNonlinear(project);
        SoilMaterialMix.ThrowIfElasticSoilForSrm(project);
        log ??= _ => { };



        var mesh = db.LoadMeshTables(project.DbPath ?? project.ProjectPath);
        if (mesh.Nodes.Count == 0 || mesh.Elements.Count == 0)
            throw new InvalidOperationException(
                "网格表为空（mesh_nodes/mesh_elements）。请先划分网格并入库后再做独立 SRM 求解。");

        (project, mesh) = AnalysisSolveFilter.Apply(project, mesh, log);

        var cfg = StagedSrmCoupling.FromProject(project);
        var resultsDir = Path.Combine(project.ProjectPath, "results");
        Directory.CreateDirectory(resultsDir);
        var trialDir = Path.Combine(resultsDir, "srm_trials");
        Directory.CreateDirectory(trialDir);



        var mats = project.Materials.ToDictionary(m => m.Id);
        var mixedTrials = TclMixedStaticWriter.IsMixedSupported(project);
        var hsTrials = !mixedTrials && project.Regions.Any(r =>
            r.MaterialId is long mid && mats.TryGetValue(mid, out var m) && HardeningSoilProps.IsHs(m.Type));
        var hasDp = !hsTrials && !mixedTrials && project.Regions.Any(r =>
            r.MaterialId is long mid && mats.TryGetValue(mid, out var m) && TclDpStaticWriter.IsDpOrMc(m));



        var needMc = project.Regions.Any(r =>
            r.MaterialId is long mid && mats.TryGetValue(mid, out var mm)
            && TclDpStaticWriter.PreferTrueMcPlugin(mm));
        var extraPathList = McDllLocator.MergeRuntimePaths(
            project.ProjectPath, needHs: hsTrials || mixedTrials, needMc: needMc);
        IReadOnlyList<string>? extraPath = extraPathList.Count > 0 ? extraPathList : null;
        if (extraPath != null)
            log($"[srm] plugin PATH dirs={extraPathList.Count} {LogTag}");



        if (!project.Loads.Any(l => string.Equals(l.Type, "gravity", StringComparison.OrdinalIgnoreCase)))
            log($"[srm] 警告：未定义 gravity 荷载，SRM 结果可能无意义 {LogTag}");



        var charLen = StagedSrmCoupling.CharLength(mesh);
        var allStructs = project.StructMembers.Select(s => s.Id).ToHashSet();
        var runner = new OpenSeesRunner();
        const string dispName = "srm_disp.out";
        const string stressName = "srm_stress.out";



        log(string.Create(CultureInfo.InvariantCulture,
            $"[srm] Slope Stability (SRM)：initial={cfg.InitialFactor:g} increment={cfg.FactorIncrement:g} resolution={cfg.Resolution:g} max={cfg.MaxFactor:g} {LogTag}"));



        Dictionary<int, (double Ux, double Uy)>? lastOkDisp = null;
        Dictionary<int, (double Sxx, double Syy, double Sxy)>? lastOkStress = null;



        bool Trial(double srf)
        {
            ct.ThrowIfCancellationRequested();
            var (ok, disp, stress) = RunOneTrial(
                project, mesh, srf, allStructs, trialDir, dispName, stressName,
                hasDp, hsTrials, mixedTrials, charLen, cfg, runner, extraPath, log, ct);
            if (ok)
            {
                lastOkDisp = disp;
                lastOkStress = stress;
            }
            return ok;
        }



        var search = await Task.Run(() =>
            StagedSrmCoupling.Search(cfg, Trial, stageIndex: 0, stageName: "srm", nActive: mesh.Elements.Count),
            ct).ConfigureAwait(false);



        if (search.Fs is double fos)
        {
            search.Message = string.Create(CultureInfo.InvariantCulture,
                $"强度折减安全系数 Fs = {fos:0.####}（GTS NX SRM：最后收敛的强度折减系数）");
            if (lastOkDisp is null || search.History.Count == 0
                || Math.Abs(search.History[^1].Srf - fos) > 1e-9
                || !search.History[^1].Converged)
            {
                var (_, disp, stress) = RunOneTrial(
                    project, mesh, fos, allStructs, trialDir, dispName, stressName,
                    hasDp, hsTrials, mixedTrials, charLen, cfg, runner, extraPath, log, ct);
                lastOkDisp = disp;
                lastOkStress = stress;
            }
        }
        else
        {
            search.Message =
                "在初始安全系数及以下均未收敛（边坡在未折减强度下已不稳定，且无法求得 FoS<1 的收敛解）";
        }



        WriteResultFiles(project, mesh, resultsDir, cfg, search, lastOkDisp, lastOkStress, log);
        log($"[srm] {search.Message} {LogTag}");
    }



    /// <summary>
    /// 单档折减试算。BuildFromProject、Write 与 <see cref="OperationCanceledException"/> 原样上抛。
    /// OpenSees 未收敛、没有位移文件或位移过大时返回 false。
    /// </summary>
    private static (bool Ok, Dictionary<int, (double Ux, double Uy)>? Disp,
        Dictionary<int, (double Sxx, double Syy, double Sxy)>? Stress) RunOneTrial(
        ProjectData project,
        MeshTablesData mesh,
        double srf,
        HashSet<long> activeStructs,
        string trialDir,
        string dispName,
        string stressName,
        bool hasDp,
        bool hsTrials,
        bool mixedTrials,
        double charLen,
        StagedSrmCoupling.Cfg cfg,
        OpenSeesRunner runner,
        IEnumerable<string>? extraPath,
        Action<string> log,
        CancellationToken ct = default)
    {
        var trialProj = StagedSrmCoupling.CloneForTrial(project, srf, activeStructs);
        var tag = srf.ToString("0.######", CultureInfo.InvariantCulture).Replace(".", "p");
        var tclPath = Path.Combine(trialDir, "trial_" + tag + ".tcl");
        if (mixedTrials)
        {
            var input = TclMixedStaticWriter.BuildFromProject(trialProj, mesh);
            new TclMixedStaticWriter().Write(input, tclPath, dispOutName: dispName, stressOutName: stressName);
        }
        else if (hsTrials)
        {
            var input = TclHsStaticWriter.BuildFromProject(trialProj, mesh);
            new TclHsStaticWriter().Write(input, tclPath, dispOutName: dispName);
        }
        else if (hasDp)
        {
            var input = TclDpStaticWriter.BuildFromProject(trialProj, mesh);
            new TclDpStaticWriter().Write(input, tclPath, dispOutName: dispName, stressOutName: stressName);
        }
        else
        {
            var input = TclElasticStaticWriter.BuildFromProject(trialProj, mesh);
            new TclElasticStaticWriter().Write(input, tclPath, dispOutName: dispName, stressOutName: stressName);
        }



        var run = runner.RunTcl(
            tclPath,
            onLine: line => log(line),
            requireMarkers: new[] { "ANALYZE_RC=0" },
            hintDir: project.ProjectPath,
            extraPathDirs: extraPath,
            ct: ct);
        if (!run.Ok)
        {
            log(string.Create(CultureInfo.InvariantCulture, $"[srm] SRF={srf:0.####} 不收敛 {LogTag}"));
            return (false, null, null);
        }



        var dispPath = Path.Combine(trialDir, dispName);
        if (!File.Exists(dispPath))
            dispPath = Path.Combine(Path.GetDirectoryName(tclPath)!, dispName);
        if (!File.Exists(dispPath))
        {
            log(string.Create(CultureInfo.InvariantCulture, $"[srm] SRF={srf:0.####} 无位移文件 {LogTag}"));
            return (false, null, null);
        }



        var disp = ElasticStaticCsharpSolve.ParseDisp(dispPath);
        var umax = StagedSrmCoupling.MaxDispMagnitude(disp);
        if (charLen > 0 && umax > cfg.ULimitRatio * charLen)
        {
            log(string.Create(CultureInfo.InvariantCulture,
                $"[srm] SRF={srf:0.####} 位移过大 umax={umax:0.####} m {LogTag}"));
            return (false, disp, null);
        }



        Dictionary<int, (double Sxx, double Syy, double Sxy)>? stress = null;
        var stressPath = Path.Combine(trialDir, stressName);
        if (!File.Exists(stressPath))
            stressPath = Path.Combine(Path.GetDirectoryName(tclPath)!, stressName);
        if (File.Exists(stressPath))
            stress = ElasticStaticCsharpSolve.ParseStress(stressPath);



        log(string.Create(CultureInfo.InvariantCulture,
            $"[srm] SRF={srf:0.####} 收敛 umax={umax * 1000:0.###} mm {LogTag}"));
        return (true, disp, stress);
    }



    public static void WriteResultFiles(
        ProjectData project,
        MeshTablesData mesh,
        string resultsDir,
        StagedSrmCoupling.Cfg cfg,
        StagedSrmCoupling.Result search,
        IReadOnlyDictionary<int, (double Ux, double Uy)>? disp,
        IReadOnlyDictionary<int, (double Sxx, double Syy, double Sxy)>? stress,
        Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(search);
        Directory.CreateDirectory(resultsDir);



        disp ??= new Dictionary<int, (double, double)>();
        stress ??= new Dictionary<int, (double, double, double)>();



        var points = mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y));
        var ys = points.Values.Select(p => p.Y).DefaultIfEmpty(0).ToList();
        var ymax = ys.Count > 0 ? ys.Max() : 0;
        var tol = 1e-6 * Math.Max((ys.Count > 0 ? ys.Max() - ys.Min() : 1.0), 1.0);
        var surf = points
            .Where(kv => Math.Abs(kv.Value.Y - ymax) < tol && disp.ContainsKey(kv.Key))
            .Select(kv => disp[kv.Key].Uy)
            .ToList();
        var uySurface = surf.Count > 0
            ? surf.Min()
            : disp.Values.Select(d => d.Uy).DefaultIfEmpty(0).Min();
        var uyMin = disp.Values.Select(d => d.Uy).DefaultIfEmpty(0).Min();
        var umax = StagedSrmCoupling.MaxDispMagnitude(disp);



        var hist = new JsonArray();
        foreach (var h in search.History)
        {
            hist.Add(new JsonObject
            {
                ["srf"] = h.Srf,
                ["converged"] = h.Converged,
            });
        }



        var vtu = Path.Combine(resultsDir, "model.vtu");
        var res = new JsonObject
        {
            ["target"] = "srm",
            ["analysis"] = "srm",
            ["backend"] = StagedSrmCoupling.BackendLabel,
            ["solver"] = SolverId,
            ["safety_factor"] = search.Fs is double f0 ? f0 : null,
            ["Fs"] = search.Fs is double f1 ? f1 : null,
            ["converged"] = search.Fs is not null,
            ["srm"] = new JsonObject
            {
                ["initial_factor"] = cfg.InitialFactor,
                ["factor_increment"] = cfg.FactorIncrement,
                ["resolution"] = cfg.Resolution,
                ["max_factor"] = cfg.MaxFactor,
                ["u_limit_ratio"] = cfg.ULimitRatio,
                ["history"] = hist.DeepClone(),
            },
            ["nnode"] = mesh.Nodes.Count,
            ["nelem"] = mesh.Elements.Count,
            ["uy_surface_m"] = uySurface,
            ["uy_surface_mm"] = uySurface * 1000.0,
            ["uy_min_mm"] = uyMin * 1000.0,
            ["umax_m"] = umax,
            ["vtu"] = vtu,
            ["message"] = search.Message,
        };
        File.WriteAllText(Path.Combine(resultsDir, "result.json"),
            res.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);



        var nodes = new JsonObject();
        foreach (var (id, (x, y)) in points.OrderBy(k => k.Key))
            nodes[id.ToString(CultureInfo.InvariantCulture)] = new JsonArray(x, y);



        var cells = new JsonArray();
        foreach (var e in mesh.Elements.OrderBy(x => x.Id))
        {
            var conn = e.N4 is int n4
                ? new JsonArray(e.N1, e.N2, e.N3, n4)
                : new JsonArray(e.N1, e.N2, e.N3);
            cells.Add(new JsonArray(e.Id, conn, e.RegionId ?? 0));
        }



        var water = new JsonObject();
        foreach (var r in project.Regions)
            water[r.Id.ToString(CultureInfo.InvariantCulture)] = r.WaterTableY;



        var dispObj = new JsonObject();
        foreach (var (n, (ux, uy)) in disp.OrderBy(k => k.Key))
            dispObj[n.ToString(CultureInfo.InvariantCulture)] = new JsonArray(ux, uy);



        var cellConns = mesh.Elements.Select(e =>
        {
            IReadOnlyList<int> conn = e.N4 is int n4
                ? new[] { e.N1, e.N2, e.N3, n4 }
                : new[] { e.N1, e.N2, e.N3 };
            return (e.Id, conn);
        });
        var yieldCells = mesh.Elements.Select(e => (e.Id, e.RegionId ?? 0L));
        var yield = PostResultFill.YieldMap(project, yieldCells, stress);
        var gp = PostJsonHelpers.BuildGpObject(points, cellConns, stress, yield);



        var srmPost = new JsonObject
        {
            ["safety_factor"] = search.Fs is double f2 ? f2 : null,
            ["Fs"] = search.Fs is double f3 ? f3 : null,
            ["history"] = hist,
        };



        var post = new JsonObject
        {
            ["main"] = "srm",
            ["nodes"] = nodes,
            ["cells"] = cells,
            ["water"] = water,
            ["gamma_w"] = 9810.0,
            ["targets"] = new JsonObject
            {
                ["srm"] = new JsonObject
                {
                    ["disp"] = dispObj,
                    ["gp"] = gp,
                    ["structs"] = new JsonArray(),
                    ["applied"] = new JsonArray(0.0, 0.0),
                    ["factors"] = new JsonObject(),
                }
            },
            ["srm"] = srmPost,
            ["solver"] = SolverId,
        };
        File.WriteAllText(Path.Combine(resultsDir, "post.json"),
            PostJsonHelpers.ToText(post, indented: false), Encoding.UTF8);



        var pvdLines = new[]
        {
            "<?xml version=\"1.0\"?>",
            "<VTKFile type=\"Collection\" version=\"0.1\" byte_order=\"LittleEndian\">",
            "<Collection>",
            "  <DataSet timestep=\"0\" group=\"\" part=\"0\" name=\"srm\" file=\"model.vtu\"/>",
            "</Collection>",
            "</VTKFile>",
        };
        File.WriteAllText(Path.Combine(resultsDir, "model.pvd"),
            string.Join("\n", pvdLines) + "\n", Encoding.UTF8);



        log?.Invoke($"[out] {LogTag} Fs={(search.Fs?.ToString("0.####", CultureInfo.InvariantCulture) ?? "null")} -> result.json / post.json");
    }
}

