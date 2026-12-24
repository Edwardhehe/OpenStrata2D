using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 独立稳态渗流产品求解走 C# Tcl（mesh_* + 渗流 BC → OpenSees.exe）。
/// 阶段耦合渗流见 Staged；--all 由 SolveAllCasesCsharpSolve 编排。
/// </summary>
public static class SeepageCsharpSolve
{
    public const string LogTag = "(seepage-steady csharp-tcl)";
    public const string SolverId = "csharp-tcl-seepage";
    public const double GammaW = 9810.0;

    /// <summary>
    /// 稳态渗流分析类型；至少一条渗流 BC；排除 --all。
    /// 阶段耦合渗流由 AnalysisMode≠seepage 自然排除（staged 走 StagedCsharpSolve / 胖脚本）。
    /// </summary>
    public static bool ShouldUse(ProjectData project, bool solveAllCases = false)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (solveAllCases) return false;
        if (!ScriptGenerator.IsSeepage(project)) return false;
        if (ScriptGenerator.IsStaged(project)
            || ScriptGenerator.IsSrm(project)
            || ScriptGenerator.IsEigen(project))
            return false;
        if (project.SeepageBcs.Count == 0)
            return false;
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

        var mesh = db.LoadMeshTables(project.DbPath ?? project.ProjectPath);
        if (mesh.Nodes.Count == 0 || mesh.Elements.Count == 0)
            throw new InvalidOperationException(
                "网格表为空（mesh_nodes/mesh_elements）。请先划分网格并入库后再做稳态渗流求解。");

        (project, mesh) = AnalysisSolveFilter.Apply(project, mesh, log);
        log($"[run] {LogTag} writing Tcl from mesh_* …");
        var writer = new TclSeepageSteadyWriter();
        var input = TclSeepageSteadyWriter.BuildFromProject(project, mesh);
        if (input.UsedDefaultK)
            log($"[seepage-tcl] some regions missing k; default {TclSeepageSteadyWriter.KDefault:g} m/s");
        var resultsDir = Path.Combine(project.ProjectPath, "results");
        Directory.CreateDirectory(resultsDir);
        var tclPath = Path.Combine(resultsDir, TclSeepageSteadyWriter.ScriptFileName);
        writer.Write(input, tclPath);
        log($"[gen] {tclPath} {LogTag}");

        var runner = new OpenSeesRunner();
        var run = await runner.RunTclAsync(
            tclPath,
            onLine: line => log(line),
            requireMarkers: new[] { "ANALYZE_RC=0", "HEAD_FILE_OK" },
            ct: ct,
            hintDir: project.ProjectPath).ConfigureAwait(false);
        log($"[run] exit={run.ExitCode} {LogTag}");
        if (!run.Ok)
            throw new InvalidOperationException(
                $"OpenSees 稳态渗流求解失败（exit={run.ExitCode}）{LogTag}。请查看上方日志。");

        var headPath = Path.Combine(resultsDir, TclSeepageSteadyWriter.HeadOutName);
        WriteResultFiles(project, input, headPath, resultsDir, log);
    }

    /// <summary>从 seepage_head.out 写出 result.json / post.json（对齐胖脚本 main_seepage 字段）。</summary>
    public static void WriteResultFiles(
        ProjectData project,
        TclSeepageSteadyWriter.Input input,
        string headPath,
        string resultsDir,
        Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(input);
        if (!File.Exists(headPath))
            throw new FileNotFoundException("缺少水头结果文件: " + headPath, headPath);

        var activeNodes = input.Cells.SelectMany(c => c.Conn).Distinct();
        var hmap = ParseHead(headPath, activeNodes);
        if (hmap.Count == 0)
            throw new InvalidOperationException("水头结果为空: " + headPath);

        var grad = new Dictionary<int, (double Ix, double Iy)>();
        var kcell = new Dictionary<int, double>();
        foreach (var (tag, conn, rid) in input.Cells)
        {
            var k = input.RegionK.GetValueOrDefault(rid, TclSeepageSteadyWriter.KDefault);
            kcell[tag] = k;
            grad[tag] = CellGrad(input.Points, conn, hmap);
        }

        var pore = new Dictionary<int, double>();
        var phead = new Dictionary<int, double>();
        foreach (var (n, h) in hmap)
        {
            if (!input.Points.TryGetValue(n, out var pt)) continue;
            var ph = Math.Max(0.0, h - pt.Y);
            phead[n] = ph;
            pore[n] = GammaW * ph;
        }

        var vel = new Dictionary<int, (double Vx, double Vy)>();
        foreach (var (e, (ix, iy)) in grad)
        {
            var k = kcell[e];
            vel[e] = (-k * ix, -k * iy);
        }

        var vmax = vel.Values.Select(v => Math.Sqrt(v.Vx * v.Vx + v.Vy * v.Vy)).DefaultIfEmpty(0).Max();
        var imax = grad.Values.Select(g => Math.Sqrt(g.Ix * g.Ix + g.Iy * g.Iy)).DefaultIfEmpty(0).Max();
        var hMin = hmap.Values.Min();
        var hMax = hmap.Values.Max();
        var uMaxKpa = pore.Values.DefaultIfEmpty(0).Max() / 1e3;

        Directory.CreateDirectory(resultsDir);
        var vtu = Path.Combine(resultsDir, "model.vtu");
        var target = "seepage";
        var inv = CultureInfo.InvariantCulture;

        var res = new JsonObject
        {
            ["target"] = target,
            ["analysis"] = "seepage",
            ["backend"] = "opensees",
            ["converged"] = true,
            ["solver"] = SolverId,
            ["nnode"] = input.Points.Count,
            ["nelem"] = input.Cells.Count,
            ["n_head_nodes"] = hmap.Count,
            ["h_min_m"] = hMin,
            ["h_max_m"] = hMax,
            ["u_max_kpa"] = uMaxKpa,
            ["grad_max"] = imax,
            ["v_max_m_s"] = vmax,
            ["vtu"] = vtu,
            ["message"] = string.Create(inv,
                $"稳态渗流：h∈[{hMin:G4}, {hMax:G4}] m，最大孔压 {uMaxKpa:F3} kPa，最大水力梯度 {imax:G4}（csharp-tcl）"),
        };
        File.WriteAllText(Path.Combine(resultsDir, "result.json"),
            res.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);

        var nodes = new JsonObject();
        foreach (var (id, (x, y)) in input.Points.OrderBy(k => k.Key))
            nodes[id.ToString(inv)] = new JsonArray(JsonValue.Create(x), JsonValue.Create(y));

        var cells = new JsonArray();
        foreach (var (tag, conn, rid) in input.Cells)
        {
            var carr = new JsonArray();
            foreach (var n in conn) carr.Add(JsonValue.Create(n));
            cells.Add(new JsonArray(JsonValue.Create(tag), carr, JsonValue.Create(rid)));
        }

        var water = new JsonObject();
        foreach (var r in project.Regions)
            water[r.Id.ToString(inv)] = r.WaterTableY;

        var zeroDisp = new JsonObject();
        foreach (var id in input.Points.Keys.OrderBy(x => x))
            zeroDisp[id.ToString(inv)] = new JsonArray(JsonValue.Create(0.0), JsonValue.Create(0.0));

        var headObj = new JsonObject();
        foreach (var (n, h) in hmap.OrderBy(k => k.Key))
            headObj[n.ToString(inv)] = h;

        var poreObj = new JsonObject();
        foreach (var (n, u) in pore.OrderBy(k => k.Key))
            poreObj[n.ToString(inv)] = u;

        var pheadObj = new JsonObject();
        foreach (var (n, ph) in phead.OrderBy(k => k.Key))
            pheadObj[n.ToString(inv)] = ph;

        var gradObj = new JsonObject();
        foreach (var (e, (ix, iy)) in grad.OrderBy(k => k.Key))
            gradObj[e.ToString(inv)] = new JsonArray(JsonValue.Create(ix), JsonValue.Create(iy));

        var velObj = new JsonObject();
        foreach (var (e, (vx, vy)) in vel.OrderBy(k => k.Key))
            velObj[e.ToString(inv)] = new JsonArray(JsonValue.Create(vx), JsonValue.Create(vy));

        var post = new JsonObject
        {
            ["main"] = target,
            ["nodes"] = nodes,
            ["cells"] = cells,
            ["water"] = water,
            ["gamma_w"] = GammaW,
            ["targets"] = new JsonObject
            {
                [target] = new JsonObject
                {
                    ["disp"] = zeroDisp,
                    ["gp"] = new JsonObject(),
                    ["structs"] = new JsonArray(),
                    ["head"] = headObj,
                    ["pore"] = poreObj,
                    ["pressure_head"] = pheadObj,
                    ["grad"] = gradObj,
                    ["velocity"] = velObj,
                }
            },
            ["seepage"] = new JsonObject
            {
                ["head"] = headObj.DeepClone(),
                ["grad_max"] = imax,
                ["v_max_m_s"] = vmax,
            },
            ["solver"] = SolverId,
        };
        File.WriteAllText(Path.Combine(resultsDir, "post.json"),
            post.ToJsonString(new JsonSerializerOptions { WriteIndented = false }), Encoding.UTF8);

        log?.Invoke($"[out] {LogTag} " + res["message"]!.GetValue<string>() + " -> result.json / post.json");
    }

    /// <summary>解析 seepage_head.out：每行 <c>tag head</c>。</summary>
    public static Dictionary<int, double> ParseHead(string path, IEnumerable<int>? expectedNodes = null)
    {
        var map = new Dictionary<int, double>();
        var inv = CultureInfo.InvariantCulture;
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || !int.TryParse(parts[0], NumberStyles.Integer, inv, out var tag)
                || !double.TryParse(parts[1], NumberStyles.Float, inv, out var h) || !double.IsFinite(h)
                || !map.TryAdd(tag, h))
                throw new InvalidDataException($"水头数据无效或重复：{path}，{line}");
        }
        if (expectedNodes != null)
            foreach (var n in expectedNodes)
                if (!map.ContainsKey(n)) throw new InvalidDataException($"缺少节点 {n} 的水头：{path}");
        return map;
    }

    /// <summary>单元最小二乘平面拟合 h=a+bx+cy → (dh/dx, dh/dy)，对齐 model_template._seep_cell_grad。</summary>
    public static (double Ix, double Iy) CellGrad(
        IReadOnlyDictionary<int, (double X, double Y)> points,
        IReadOnlyList<int> conn,
        IReadOnlyDictionary<int, double> hmap)
    {
        var pts = new List<(double X, double Y, double H)>();
        foreach (var c in conn)
        {
            if (!points.TryGetValue(c, out var xy)) continue;
            if (!hmap.TryGetValue(c, out var h)) continue;
            pts.Add((xy.X, xy.Y, h));
        }
        if (pts.Count < 3) return (0, 0);
        var n = pts.Count;
        var mx = pts.Average(q => q.X);
        var my = pts.Average(q => q.Y);
        var mh = pts.Average(q => q.H);
        double sxx = 0, syy = 0, sxy = 0, sxh = 0, syh = 0;
        foreach (var q in pts)
        {
            var dx = q.X - mx;
            var dy = q.Y - my;
            var dh = q.H - mh;
            sxx += dx * dx;
            syy += dy * dy;
            sxy += dx * dy;
            sxh += dx * dh;
            syh += dy * dh;
        }
        var det = sxx * syy - sxy * sxy;
        if (Math.Abs(det) < 1e-30) return (0, 0);
        return ((sxh * syy - syh * sxy) / det, (syh * sxx - sxh * sxy) / det);
    }
}
