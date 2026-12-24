using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 阶段末强度折减（SRM）：对齐胖脚本 reduce_strength + srm_coupled_search。
/// 土体 c / tanφ / tanψ 折减；结构不折减。C# 编排 OpenSees.exe 试算循环。
/// 禁 Linear+1e8 / ctypes / OpenSeesPy。
/// </summary>
public static class StagedSrmCoupling
{
    public const string BackendLabel = "tcl";

    /// <summary>阶段切片：供弹性、摩尔-库仑、硬化土施工阶段共用强度折减编排。</summary>
    public readonly record struct StageSlice(
        bool Srm,
        string Name,
        HashSet<int> ActiveElements,
        HashSet<long> ActiveStructs,
        HashSet<long>? ActiveLoads = null,
        HashSet<long>? ActiveConstraints = null);

    public sealed class Cfg
    {
        public double InitialFactor { get; init; } = 1.0;
        public double FactorIncrement { get; init; } = 0.1;
        public double Resolution { get; init; } = 0.01;
        public double MaxFactor { get; init; } = 3.0;
        /// <summary>软判据：umax &gt; ULimitRatio × 域高 → 失稳。</summary>
        public double ULimitRatio { get; init; } = 0.05;
    }

    public sealed class TrialRecord
    {
        public double Srf { get; init; }
        public bool Converged { get; init; }
    }

    public sealed class Result
    {
        public int StageIndex { get; init; }
        public string StageName { get; init; } = "";
        public double? Fs { get; set; }
        public List<TrialRecord> History { get; } = new();
        public int NActive { get; init; }
        public string Message { get; set; } = "";
        public string Backend { get; init; } = BackendLabel;
    }

    public static bool IsStageEndSrm(StageModel s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return s.Srm;
    }

    public static Cfg FromProject(ProjectData project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return new Cfg
        {
            InitialFactor = project.SrmInitialFactor,
            FactorIncrement = project.SrmFactorIncrement,
            Resolution = project.SrmResolution,
            MaxFactor = project.SrmMaxFactor,
            ULimitRatio = project.SrmULimitRatio > 0 ? project.SrmULimitRatio : 0.05,
        };
    }

    /// <summary>GTS NX：仅 MohrCoulomb/DP/HS 折减 c、φ、ψ；弹性不变。</summary>
    public static MaterialModel ReduceStrength(MaterialModel m, double srf)
    {
        ArgumentNullException.ThrowIfNull(m);
        if (srf <= 0)
            throw new ArgumentOutOfRangeException(nameof(srf), "SRF (strength reduction factor) must be > 0");

        var outMat = CloneMaterial(m);
        var isDp = TclDpStaticWriter.IsDpOrMc(m);
        var isHs = HardeningSoilProps.IsHs(m.Type);
        if (!isDp && !isHs)
            return outMat;

        var c0 = m.C ?? 0.0;
        var phi0 = m.Phi ?? 0.0;
        var psi0 = m.Psi ?? 0.0;

        double? jsonC = null, jsonPhi = null, jsonPsi = null;
        JsonObject? o = null;
        if (!string.IsNullOrWhiteSpace(m.PropsJson))
        {
            try { o = JsonNode.Parse(m.PropsJson) as JsonObject; } catch { o = null; }
            if (o is not null)
            {
                jsonC = AsDouble(o["c"]);
                jsonPhi = AsDouble(o["phi"]);
                jsonPsi = AsDouble(o["psi"]);
            }
        }

        var c = (jsonC ?? c0) / srf;
        var phiDeg = jsonPhi ?? phi0;
        var psiDeg = jsonPsi ?? psi0;

        var phi = phiDeg * Math.PI / 180.0;
        phi = Math.Max(Math.Min(phi, 89.0 * Math.PI / 180.0), -89.0 * Math.PI / 180.0);
        var phiRed = Math.Atan(Math.Tan(phi) / srf) * 180.0 / Math.PI;

        var psi = psiDeg * Math.PI / 180.0;
        var phiAbs = Math.Abs(phi);
        psi = Math.Max(Math.Min(psi, phiAbs > 1e-15 ? phiAbs : 89.0 * Math.PI / 180.0), 0.0);
        var psiRed = psi > 0 ? Math.Atan(Math.Tan(psi) / srf) * 180.0 / Math.PI : 0.0;

        outMat.C = c;
        outMat.Phi = phiRed;
        outMat.Psi = psiRed;

        if (o is not null)
        {
            o["c"] = c;
            o["phi"] = phiRed;
            o["psi"] = psiRed;
            outMat.PropsJson = o.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
        }

        return outMat;
    }

    /// <summary>对齐胖脚本 srm_coupled_search 的递增 + 二分搜索。</summary>
    public static Result Search(Cfg cfg, Func<double, bool> trial, int stageIndex, string stageName, int nActive)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        ArgumentNullException.ThrowIfNull(trial);

        var f0 = cfg.InitialFactor;
        var df = Math.Max(cfg.FactorIncrement, 1e-6);
        var reso = Math.Max(cfg.Resolution, 1e-6);
        var fmax = cfg.MaxFactor;

        var result = new Result
        {
            StageIndex = stageIndex,
            StageName = stageName,
            NActive = nActive,
        };

        double? lastOk = null;
        var srf = f0;
        var ok = trial(srf);
        result.History.Add(new TrialRecord { Srf = srf, Converged = ok });
        if (ok)
        {
            lastOk = srf;
        }
        else
        {
            while (srf > reso)
            {
                srf = Math.Max(srf - df, reso * 0.5);
                ok = trial(srf);
                result.History.Add(new TrialRecord { Srf = srf, Converged = ok });
                if (ok)
                {
                    lastOk = srf;
                    break;
                }
            }
            if (lastOk is null)
            {
                result.Message = "阶段末耦合 SRM：未求得 Fs";
                return result;
            }
        }

        srf = lastOk.Value;
        double? failAt = null;
        while (srf + Math.Min(df, reso) <= fmax + 1e-15)
        {
            var nxt = Math.Min(srf + df, fmax);
            if (Math.Abs(nxt - srf) < 1e-15) break;
            ok = trial(nxt);
            result.History.Add(new TrialRecord { Srf = nxt, Converged = ok });
            if (ok)
            {
                lastOk = nxt;
                srf = nxt;
                if (Math.Abs(srf - fmax) < 1e-12) break;
            }
            else
            {
                failAt = nxt;
                break;
            }
        }

        if (failAt is not null && lastOk is not null && (failAt.Value - lastOk.Value) > reso + 1e-15)
        {
            var lo = lastOk.Value;
            var hi = failAt.Value;
            while ((hi - lo) > reso + 1e-15)
            {
                var mid = 0.5 * (lo + hi);
                ok = trial(mid);
                result.History.Add(new TrialRecord { Srf = mid, Converged = ok });
                if (ok)
                {
                    lo = mid;
                    lastOk = mid;
                }
                else
                {
                    hi = mid;
                }
            }
        }

        result.Fs = lastOk;
        result.Message = lastOk is double fos
            ? string.Create(CultureInfo.InvariantCulture,
                $"阶段末耦合强度折减 Fs = {fos:0.####}（GTS SRM + Construction Stage）")
            : "阶段末耦合 SRM：未求得 Fs";
        return result;
    }

    /// <summary>过滤激活单元；节点保留被引用者。</summary>
    public static MeshTablesData FilterMesh(MeshTablesData mesh, HashSet<int> activeElements)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(activeElements);
        var sub = new MeshTablesData();
        var used = new HashSet<int>();
        foreach (var e in mesh.Elements)
        {
            if (!activeElements.Contains(e.Id)) continue;
            sub.Elements.Add(e);
            used.Add(e.N1); used.Add(e.N2); used.Add(e.N3);
            if (e.N4 is int n4) used.Add(n4);
        }
        foreach (var n in mesh.Nodes)
        {
            if (used.Contains(n.Id))
                sub.Nodes.Add(n);
        }
        foreach (var seg in mesh.EdgeSegs)
        {
            if (used.Contains(seg.N1) && used.Contains(seg.N2))
                sub.EdgeSegs.Add(seg);
        }
        return sub;
    }

    /// <summary>
    /// 浅拷贝工程：材料按 SRF 折减；结构仅保留 activeStructs；分析模式改 static。
    /// 几何点、边、网格映射、模板、截面和当前分析工况一并带上，否则边压、构件和用户收敛准则在试算里丢失。
    /// <paramref name="activeLoadIds"/> 非空时只保留自重和这些荷载；空引用表示全部保留。
    /// 约束同理。不携带阶段末应力。
    /// </summary>
    public static ProjectData CloneForTrial(
        ProjectData project,
        double srf,
        HashSet<long> activeStructs,
        IReadOnlySet<long>? activeLoadIds = null,
        IReadOnlySet<long>? activeConstraintIds = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(activeStructs);
        var p = new ProjectData
        {
            AnalysisMode = "static",
            ProjectPath = project.ProjectPath,
            DbPath = project.DbPath,
            SrmInitialFactor = project.SrmInitialFactor,
            SrmFactorIncrement = project.SrmFactorIncrement,
            SrmResolution = project.SrmResolution,
            SrmMaxFactor = project.SrmMaxFactor,
            ActiveAnalysisCaseId = project.ActiveAnalysisCaseId,
            LoadSteps = project.LoadSteps,
        };
        foreach (var meta in project.Meta)
            p.Meta.Add(meta);
        foreach (var ac in project.AnalysisCases)
            p.AnalysisCases.Add(ac);
        foreach (var m in project.Materials)
            p.Materials.Add(ReduceStrength(m, srf));
        foreach (var r in project.Regions)
            p.Regions.Add(r);
        foreach (var b in project.Boundaries)
            p.Boundaries.Add(b);
        foreach (var pt in project.Points)
            p.Points.Add(pt);
        foreach (var e in project.Edges)
            p.Edges.Add(e);
        foreach (var map in project.MeshMap)
            p.MeshMap.Add(map);
        foreach (var t in project.StructTemplates)
            p.StructTemplates.Add(t);
        foreach (var sec in project.Sections)
            p.Sections.Add(sec);
        foreach (var ld in project.Loads)
        {
            if (activeLoadIds != null && !IsGravityLoad(ld) && !activeLoadIds.Contains(ld.Id))
                continue;
            p.Loads.Add(ld);
        }
        foreach (var c in project.Constraints)
        {
            if (activeConstraintIds != null && !activeConstraintIds.Contains(c.Id))
                continue;
            p.Constraints.Add(c);
        }
        foreach (var s in project.StructMembers)
        {
            if (activeStructs.Contains(s.Id))
                p.StructMembers.Add(s);
        }
        return p;
    }

    /// <summary>
    /// 按完整原始网格（<paramref name="fullMesh"/>）的包围盒把 <see cref="ProjectData.Boundaries"/>
    /// 展开为 <paramref name="subMesh"/> 上存活节点的显式节点约束，并清空 <see cref="ProjectData.Boundaries"/>。
    /// 避免开挖导致子网格包围盒收缩后，静态写出器把新暴露的开挖临空面误判为外边界并施加固定约束。
    /// </summary>
    public static void MaterializeBoxBoundaries(
        ProjectData trialProj,
        MeshTablesData fullMesh,
        MeshTablesData subMesh)
    {
        ArgumentNullException.ThrowIfNull(trialProj);
        ArgumentNullException.ThrowIfNull(fullMesh);
        ArgumentNullException.ThrowIfNull(subMesh);
        if (trialProj.Boundaries.Count == 0 || fullMesh.Nodes.Count == 0) return;

        var fullPts = fullMesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y));
        var boxFix = new Dictionary<int, (int FixUx, int FixUy)>();
        TclConstraints.ApplyBoxFixes(boxFix, fullPts, trialProj.Boundaries);

        var subNodeIds = subMesh.Nodes.Select(n => n.Id).ToHashSet();
        var fixXy = new List<int>();
        var fixUx = new List<int>();
        var fixUy = new List<int>();
        foreach (var (nid, (fx, fy)) in boxFix.OrderBy(kv => kv.Key))
        {
            if (!subNodeIds.Contains(nid)) continue;
            if (fx != 0 && fy != 0) fixXy.Add(nid);
            else if (fx != 0) fixUx.Add(nid);
            else if (fy != 0) fixUy.Add(nid);
        }

        var nextId = trialProj.Constraints.Count > 0 ? trialProj.Constraints.Max(c => c.Id) + 1 : 1;
        void AddFix(List<int> nodes, string type, string name)
        {
            if (nodes.Count == 0) return;
            trialProj.Constraints.Add(new ConstraintModel
            {
                Id = nextId++,
                Name = name,
                Type = type,
                Target = string.Join(",", nodes.Select(n => string.Create(CultureInfo.InvariantCulture, $"N{n}"))),
            });
        }

        AddFix(fixXy, "fixed", "__srm_box_fix_xy");
        AddFix(fixUx, "fix_ux", "__srm_box_fix_ux");
        AddFix(fixUy, "fix_uy", "__srm_box_fix_uy");
        trialProj.Boundaries.Clear();
    }

    /// <summary>仅自重常驻，附加体力与施工阶段激活集保持一致。</summary>
    private static bool IsGravityLoad(LoadModel ld) =>
        string.Equals(ld.Type, "gravity", StringComparison.OrdinalIgnoreCase);

    public static double CharLength(MeshTablesData mesh)
    {
        if (mesh.Nodes.Count == 0) return 1.0;
        var ymin = mesh.Nodes.Min(n => n.Y);
        var ymax = mesh.Nodes.Max(n => n.Y);
        return Math.Max(ymax - ymin, 1.0);
    }

    public static double MaxDispMagnitude(IReadOnlyDictionary<int, (double Ux, double Uy)> disp)
    {
        var umax = 0.0;
        foreach (var (_, (ux, uy)) in disp)
        {
            var u = Math.Sqrt(ux * ux + uy * uy);
            if (u > umax) umax = u;
        }
        return umax;
    }

    public static JsonObject ToJson(Result r, Cfg cfg)
    {
        var hist = new JsonArray();
        foreach (var h in r.History)
        {
            hist.Add(new JsonObject
            {
                ["srf"] = h.Srf,
                ["converged"] = h.Converged,
            });
        }
        return new JsonObject
        {
            ["analysis"] = "srm_coupled",
            ["stage_index"] = r.StageIndex,
            ["stage_name"] = r.StageName,
            ["safety_factor"] = r.Fs is double f ? f : null,
            ["Fs"] = r.Fs is double f2 ? f2 : null,
            ["history"] = hist,
            ["n_active"] = r.NActive,
            ["backend"] = r.Backend,
            ["message"] = r.Message,
            ["srm"] = new JsonObject
            {
                ["initial_factor"] = cfg.InitialFactor,
                ["factor_increment"] = cfg.FactorIncrement,
                ["resolution"] = cfg.Resolution,
                ["max_factor"] = cfg.MaxFactor,
                ["u_limit_ratio"] = cfg.ULimitRatio,
            },
        };
    }

    private static MaterialModel CloneMaterial(MaterialModel m) => new()
    {
        Id = m.Id,
        Name = m.Name,
        Type = m.Type,
        E = m.E,
        Nu = m.Nu,
        Rho = m.Rho,
        C = m.C,
        Phi = m.Phi,
        Psi = m.Psi,
        K0 = m.K0,
        Permeability = m.Permeability,
        PropsJson = m.PropsJson,
    };

    private static double? AsDouble(JsonNode? n)
    {
        if (n is null) return null;
        try
        {
            return n.GetValue<double>();
        }
        catch
        {
            if (double.TryParse(n.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                return d;
            return null;
        }
    }
}
