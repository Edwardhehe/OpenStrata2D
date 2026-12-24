using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 特征/模态产品求解走 C# Tcl（mesh_* + 弹性/HS ρ>0 + 约束/简单结构 → OpenSees.exe eigen）。
/// --all 由 SolveAllCasesCsharpSolve 编排。
/// </summary>
public static class EigenCsharpSolve
{
    public const string LogTag = "(eigen-modal csharp-tcl)";
    public const string SolverId = "csharp-tcl-eigen";

    public sealed class ModeRow
    {
        public int Mode { get; init; }
        public double Lambda { get; init; }
        public double Omega { get; init; }
        public double FreqHz { get; init; }
        public double PeriodS { get; init; }
    }

    /// <summary>
    /// 特征/模态；区域材料弹性或 HS（Eur→弹性）且 ρ>0；简单结构 + 固定/弹簧/强制位移约束；排除 --all。
    /// </summary>
    public static bool ShouldUse(ProjectData project, bool solveAllCases = false)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (solveAllCases) return false;
        if (!ScriptGenerator.IsEigen(project)) return false;
        if (ScriptGenerator.IsStaged(project)
            || ScriptGenerator.IsSrm(project)
            || ScriptGenerator.IsSeepage(project))
            return false;
        // 复杂结构：RunAsync/BuildFromProject 显式抛错，不因 IsSimpleSupported 回落胖脚本
        // 未知约束：Apply 显式抛错

        if (project.Regions.Count == 0) return false;
        if (SoilMaterialMix.NonlinearNames(project).Count > 1) return false;
        var mats = project.Materials.ToDictionary(m => m.Id);
        foreach (var r in project.Regions)
        {
            if (r.MaterialId is not long mid || !mats.TryGetValue(mid, out var mat))
                return false;
            if (!(mat.Rho is > 0.0))
                return false;
            if (ElasticStaticCsharpSolve.IsElasticMaterial(mat))
            {
                if (!(mat.E is > 0.0)) return false;
                continue;
            }
            if (HardeningSoilProps.IsHs(mat.Type))
            {
                var (E, _, _) = TclEigenModalWriter.ResolveEigenProps(mat);
                if (!(E > 0.0)) return false;
                continue;
            }
            // 摩尔-库仑：模态用 E/ν。Drucker-Prager 在 BuildFromProject 拒绝，不换成弹性。
            if (TclDpStaticWriter.IsDpOrMc(mat))
            {
                var (E, _, _) = TclEigenModalWriter.ResolveEigenProps(mat);
                if (!(E > 0.0)) return false;
                continue;
            }
            return false;
        }

        return true;
    }

    /// <summary>
    /// 特征/模态脚本只做 eigen，不调用 analyze。ANALYZE_RC 只表示 analyze 返回码，不作为本路径成败条件。
    /// EIGEN_OK、EIGEN_FILE_OK、MODE_FILE_OK 已由 OpenSeesRunner 校验后，成功只要求进程退出码为 0。
    /// </summary>
    public static bool Succeeded(int exitCode) => exitCode == 0;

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
                "网格表为空（mesh_nodes/mesh_elements）。请先划分网格并入库后再做特征/模态求解。");

        (project, mesh) = AnalysisSolveFilter.Apply(project, mesh, log);
        log($"[run] {LogTag} writing Tcl from mesh_* …");
        var writer = new TclEigenModalWriter();
        var input = TclEigenModalWriter.BuildFromProject(project, mesh);
        var resultsDir = Path.Combine(project.ProjectPath, "results");
        Directory.CreateDirectory(resultsDir);
        var tclPath = Path.Combine(resultsDir, TclEigenModalWriter.ScriptFileName);
        writer.Write(input, tclPath);
        log($"[gen] {tclPath} {LogTag}");
        log(
            $"[eigen-tcl] modes={Math.Max(1, input.NumModes)} nodes={input.Points.Count} cells={input.Cells.Count} " +
            $"mass_model={TclEigenModalWriter.MassModelTag(input.MassModel)}");

        var runner = new OpenSeesRunner();
        var run = await runner.RunTclAsync(
            tclPath,
            onLine: line => log(line),
            requireMarkers: new[] { "EIGEN_OK", "EIGEN_FILE_OK", "MODE_FILE_OK" },
            ct: ct,
            hintDir: project.ProjectPath).ConfigureAwait(false);
        log($"[run] exit={run.ExitCode} {LogTag}");
        if (!Succeeded(run.ExitCode))
            throw new InvalidOperationException(
                $"OpenSees 特征/模态求解失败（exit={run.ExitCode}）{LogTag}。请查看上方日志。");

        var eigPath = Path.Combine(resultsDir, TclEigenModalWriter.EigenValuesOutName);
        var modesPath = Path.Combine(resultsDir, TclEigenModalWriter.EigenModesOutName);
        WriteResultFiles(project, input, eigPath, modesPath, resultsDir, log);
    }

    /// <summary>从 eigen_values/modes.out 写出 result.json / post.json / CSV（对齐 main_eigen）。</summary>
    public static void WriteResultFiles(
        ProjectData project,
        TclEigenModalWriter.Input input,
        string eigenValuesPath,
        string eigenModesPath,
        string resultsDir,
        Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(input);
        Directory.CreateDirectory(resultsDir);

        var summary = ParseEigenValues(eigenValuesPath);
        if (summary.Count < 1)
            throw new InvalidOperationException("Tcl eigen 未产生特征值: " + eigenValuesPath);

        var shapes = ParseEigenModes(eigenModesPath);
        var modeSet = summary.Select(r => r.Mode).ToHashSet();
        shapes = shapes.Where(kv => modeSet.Contains(kv.Key))
            .ToDictionary(kv => kv.Key, kv => kv.Value);

        var massTag = TclEigenModalWriter.MassModelTag(input.MassModel);
        var inv = CultureInfo.InvariantCulture;

        // CSV
        var csv = new StringBuilder();
        csv.AppendLine("mode,lambda,omega_rad_s,freq_Hz,period_s");
        foreach (var row in summary)
        {
            csv.AppendLine(string.Create(inv,
                $"{row.Mode},{row.Lambda:G12},{row.Omega:G12},{row.FreqHz:G12},{row.PeriodS:G12}"));
        }
        File.WriteAllText(Path.Combine(resultsDir, "eigen_modes.csv"), csv.ToString(),
            new UTF8Encoding(false));

        var mcsv = new StringBuilder();
        mcsv.AppendLine("mode,node,ux,uy");
        foreach (var m in shapes.Keys.OrderBy(x => x))
        {
            foreach (var (n, (ux, uy)) in shapes[m].OrderBy(kv => kv.Key))
                mcsv.AppendLine(string.Create(inv, $"{m},{n},{ux:G12},{uy:G12}"));
        }
        File.WriteAllText(Path.Combine(resultsDir, "eigen_shapes.csv"), mcsv.ToString(),
            new UTF8Encoding(false));

        // post.json targets mode:k（振型按 max|u|=1 归一化，便于变形显示）
        var targets = new JsonObject();
        string mainKey = summary.Count > 0 ? $"mode:{summary[0].Mode}" : "eigen";
        foreach (var row in summary)
        {
            var key = $"mode:{row.Mode}";
            var shp = shapes.GetValueOrDefault(row.Mode) ?? new Dictionary<int, (double, double)>();
            var disp = new Dictionary<int, (double Ux, double Uy)>();
            foreach (var n in input.Points.Keys)
                disp[n] = shp.TryGetValue(n, out var uv) ? uv : (0.0, 0.0);

            var umax = disp.Values.Select(v => Math.Sqrt(v.Ux * v.Ux + v.Uy * v.Uy)).DefaultIfEmpty(0).Max();
            if (umax > 0)
            {
                foreach (var n in disp.Keys.ToList())
                {
                    var (ux, uy) = disp[n];
                    disp[n] = (ux / umax, uy / umax);
                }
            }

            var dispObj = new JsonObject();
            foreach (var (n, (ux, uy)) in disp)
                dispObj[n.ToString(inv)] = new JsonArray(ux, uy);

            targets[key] = new JsonObject
            {
                ["disp"] = dispObj,
                ["gp"] = new JsonObject(),
                ["structs"] = new JsonArray(),
                ["eigen"] = new JsonObject
                {
                    ["mode"] = row.Mode,
                    ["lambda"] = row.Lambda,
                    ["omega"] = row.Omega,
                    ["freq_hz"] = row.FreqHz,
                    ["period_s"] = row.PeriodS,
                },
            };
            if (row.Mode == summary[0].Mode)
                mainKey = key;
        }

        var stages = new JsonArray();
        foreach (var row in summary)
        {
            stages.Add(new JsonObject
            {
                ["index"] = row.Mode,
                ["seq"] = row.Mode,
                ["name"] = $"mode:{row.Mode}",
                ["target"] = $"mode:{row.Mode}",
            });
        }

        var nodesObj = new JsonObject();
        foreach (var (n, (x, y)) in input.Points)
            nodesObj[n.ToString(inv)] = new JsonArray(x, y);
        var cellsArr = new JsonArray();
        foreach (var (tag, conn, rid) in input.Cells)
        {
            var c = new JsonArray();
            foreach (var ni in conn) c.Add(ni);
            cellsArr.Add(new JsonArray(tag, c, rid));
        }

        var modesJson = new JsonArray();
        foreach (var row in summary)
        {
            modesJson.Add(new JsonObject
            {
                ["mode"] = row.Mode,
                ["lambda"] = row.Lambda,
                ["omega"] = row.Omega,
                ["freq_hz"] = row.FreqHz,
                ["period_s"] = row.PeriodS,
            });
        }

        var post = new JsonObject
        {
            ["main"] = mainKey,
            ["nodes"] = nodesObj,
            ["cells"] = cellsArr,
            ["water"] = new JsonObject(),
            ["gamma_w"] = 9810.0,
            ["targets"] = targets,
            ["stages"] = stages,
            ["eigen"] = new JsonObject
            {
                ["modes"] = JsonNode.Parse(modesJson.ToJsonString())!,
                ["mass_model"] = massTag,
                ["num_modes"] = summary.Count,
            },
            ["solver"] = SolverId,
        };
        File.WriteAllText(Path.Combine(resultsDir, "post.json"), post.ToJsonString(),
            new UTF8Encoding(false));

        var msgParts = summary.Take(5)
            .Select(r => string.Create(inv, $"f{r.Mode}={r.FreqHz:G4} Hz T={r.PeriodS:G4} s"));
        var message = $"特征值分析：{summary.Count} 阶；" + string.Join("；", msgParts);

        var res = new JsonObject
        {
            ["target"] = mainKey,
            ["analysis"] = "eigen",
            ["converged"] = true,
            ["solver"] = SolverId,
            ["mass_model"] = massTag,
            ["nnode"] = input.Points.Count,
            ["nelem"] = input.Cells.Count,
            ["num_modes"] = summary.Count,
            ["modes"] = modesJson,
            ["vtu"] = Path.Combine(resultsDir, "model.vtu"),
            ["eigen_csv"] = Path.Combine(resultsDir, "eigen_modes.csv"),
            ["message"] = message,
        };
        File.WriteAllText(Path.Combine(resultsDir, "result.json"),
            res.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
            new UTF8Encoding(false));

        log?.Invoke($"[eigen] {message} -> result.json / eigen_modes.csv {LogTag}");
    }

    public static List<ModeRow> ParseEigenValues(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("缺少特征值文件: " + path, path);
        var rows = new List<ModeRow>();
        var inv = CultureInfo.InvariantCulture;
        foreach (var line in File.ReadLines(path))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5) continue;
            if (!double.TryParse(parts[0], NumberStyles.Float, inv, out var modeD) || !double.IsFinite(modeD)) continue;
            if (!double.TryParse(parts[1], NumberStyles.Float, inv, out var lam) || !double.IsFinite(lam)) continue;
            if (!double.TryParse(parts[2], NumberStyles.Float, inv, out var omega) || !double.IsFinite(omega)) continue;
            if (!double.TryParse(parts[3], NumberStyles.Float, inv, out var freq) || !double.IsFinite(freq)) continue;
            if (!double.TryParse(parts[4], NumberStyles.Float, inv, out var period) || !double.IsFinite(period)) continue;
            rows.Add(new ModeRow
            {
                Mode = (int)modeD, Lambda = lam, Omega = omega, FreqHz = freq, PeriodS = period
            });
        }
        return rows;
    }

    public static Dictionary<int, Dictionary<int, (double Ux, double Uy)>> ParseEigenModes(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("缺少振型文件: " + path, path);
        var outMap = new Dictionary<int, Dictionary<int, (double, double)>>();
        var inv = CultureInfo.InvariantCulture;
        foreach (var line in File.ReadLines(path))
        {
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 4) continue;
            if (parts[0].Equals("mode", StringComparison.OrdinalIgnoreCase)) continue;
            if (!double.TryParse(parts[0], NumberStyles.Float, inv, out var modeD) || !double.IsFinite(modeD)) continue;
            if (!double.TryParse(parts[1], NumberStyles.Float, inv, out var nodeD) || !double.IsFinite(nodeD)) continue;
            if (!double.TryParse(parts[2], NumberStyles.Float, inv, out var ux) || !double.IsFinite(ux)) continue;
            if (!double.TryParse(parts[3], NumberStyles.Float, inv, out var uy) || !double.IsFinite(uy)) continue;
            var mode = (int)modeD;
            var node = (int)nodeD;
            if (!outMap.TryGetValue(mode, out var map))
            {
                map = new Dictionary<int, (double, double)>();
                outMap[mode] = map;
            }
            map[node] = (ux, uy);
        }
        return outMap;
    }
}
