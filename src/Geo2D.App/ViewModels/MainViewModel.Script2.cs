using System.Globalization;
using System.Text.Json.Nodes;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>
/// 脚本扩展（端到端测试）：材料 / 工况 / 荷载 / 约束 / 组合 / 剖分 / 求解 / 窗口 / 日志断言。
/// 都走与界面相同的 ViewModel 命令与集合（不直接改数据库）。
/// </summary>
public partial class MainViewModel
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private static Dictionary<string, string> KV(IEnumerable<string> parts) =>
        parts.Where(p => p.Contains('=')).ToDictionary(p => p[..p.IndexOf('=')].ToLowerInvariant(), p => p[(p.IndexOf('=') + 1)..]);

    private static double D(string s) => double.Parse(s, NumberStyles.Float, Inv);

    /// <summary>距点最近的几何边 E&lt;id&gt;（直线段距离；圆弧按弦）。</summary>
    public string EdgeAt(V2 p)
    {
        var pts = Project!.Points.ToDictionary(q => q.Id, q => new V2(q.X, q.Y));
        double Dist(GeoEdge e)
        {
            var a = pts[e.StartId]; var b = pts[e.EndId];
            var ab = new V2(b.X - a.X, b.Y - a.Y); var l2 = ab.X * ab.X + ab.Y * ab.Y;
            var t = l2 > 0 ? Math.Clamp(((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / l2, 0, 1) : 0;
            var c = new V2(a.X + t * ab.X, a.Y + t * ab.Y);
            return Math.Sqrt((p.X - c.X) * (p.X - c.X) + (p.Y - c.Y) * (p.Y - c.Y));
        }
        return "E" + Project.Edges.MinBy(Dist)!.Id;
    }

    private string ResolveTarget(Dictionary<string, string> kv, string fallback)
    {
        if (kv.TryGetValue("atp", out var ap))
        {
            var q = Geom.ParseCoord(ap, null) ?? throw new FormatException(ap);
            return "P" + Project!.Points.MinBy(p => (p.X - q.X) * (p.X - q.X) + (p.Y - q.Y) * (p.Y - q.Y))!.Id;
        }
        if (kv.TryGetValue("at", out var at)) return EdgeAt(Geom.ParseCoord(at, null) ?? throw new FormatException(at));
        return kv.GetValueOrDefault("target", fallback);
    }

    /// <summary>扩展指令；返回 null = 非扩展指令，Task = 已处理（可能异步）。</summary>
    private async Task<bool> RunScriptExtAsync(string cmd, string arg)
    {
        var a = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var kv = KV(a);
        if (RunStageCommand(cmd, a, kv)) return true;
        switch (cmd)
        {
            case "addmat":
            {   // addmat <名> <elastic|mc|hs> E=.. nu=.. rho=..；mc: c/phi/psi；hs: E50/Eoed/Eur/m/c/phi/…
                var kind = a[1].ToLowerInvariant();
                if (kind is "dp" or "druckerprager" or "drucker-prager")
                    RemovedDruckerPrager.ThrowIfPresent(new[] { new MaterialModel { Name = a[0], Type = RemovedDruckerPrager.TypeName } });
                var type = kind switch
                {
                    "mc" or "mohrcoulomb" => "MohrCoulomb",
                    "hs" or "hardeningsoil" or "hardening" => "HardeningSoil",
                    _ => "ElasticIsotropic"
                };
                var m = new MaterialModel
                {
                    Id = NextId(Materials.Select(x => x.Id)), Name = a[0], Type = type,
                    E = D(kv.GetValueOrDefault("e", kv.GetValueOrDefault("eur", "30e6"))),
                    Nu = D(kv.GetValueOrDefault("nu", "0.3")), Rho = D(kv.GetValueOrDefault("rho", "1800")),
                    Permeability = kv.TryGetValue("k", out var ksat) ? D(ksat) : null
                };
                if (type == "HardeningSoil")
                {
                    var o = HardeningSoilProps.Defaults();
                    o["E50"] = D(kv.GetValueOrDefault("e50", "30e6"));
                    o["Eoed"] = D(kv.GetValueOrDefault("eoed", kv.GetValueOrDefault("e50", "30e6")));
                    o["Eur"] = D(kv.GetValueOrDefault("eur", "90e6"));
                    o["m"] = D(kv.GetValueOrDefault("m", "0.5"));
                    o["c"] = D(kv.GetValueOrDefault("c", "0"));
                    o["phi"] = D(kv.GetValueOrDefault("phi", "30"));
                    o["psi"] = D(kv.GetValueOrDefault("psi", "0"));
                    o["nu"] = m.Nu ?? 0.3;
                    if (kv.TryGetValue("pref", out var pref)) o["pref"] = D(pref);
                    if (kv.TryGetValue("rf", out var rf)) o["Rf"] = D(rf);
                    // Defaults() 里 Ei=90e6 会钉死；未显式给 ei 时跟随 Eur，避免 E50>Ei 时 HS 插件 optimize_hs_bricks 失败
                    if (kv.TryGetValue("ei", out var ei)) o["Ei"] = D(ei);
                    else o["Ei"] = (double)o["Eur"]!;
                    if (kv.TryGetValue("k0nc", out var k0nc) || kv.TryGetValue("k0", out k0nc)) o["K0nc"] = D(k0nc);
                    var useSs = kv.TryGetValue("usesmallstrain", out var uss)
                        && (uss == "1" || uss.Equals("true", StringComparison.OrdinalIgnoreCase));
                    o[HardeningSoilProps.UseSmallStrainKey] = useSs;
                    if (useSs)
                    {
                        if (kv.TryGetValue("g0", out var g0)) o["G0"] = D(g0);
                        if (kv.TryGetValue("gamma07", out var g7)) o["gamma07"] = D(g7);
                    }
                    HardeningSoilProps.ApplyToMaterial(m, o);
                    m.Rho = D(kv.GetValueOrDefault("rho", "1800"));
                    if (kv.TryGetValue("k", out ksat)) m.Permeability = D(ksat);
                }
                else
                {
                    m.C = kv.TryGetValue("c", out var cEl) ? D(cEl) : null;
                    m.Phi = kv.TryGetValue("phi", out var fEl) ? D(fEl) : null;
                    m.Psi = kv.TryGetValue("psi", out var sEl) ? D(sEl) : null;
                }
                Materials.Add(m); ApplyEdits();
                AppendLog($"[draw-script] 材料 {m.Id} {m.Name} {m.Type}");
                return true;
            }
            case "setmat":
            {   // setmat <id> key=value（type/e/nu/rho/c/phi/psi/k）
                var m = SoilMaterial.Resolve(Materials, a[0]) ?? throw new InvalidOperationException(Loc.Get("Err.MatMissing", a[0]));
                foreach (var (k, v) in kv)
                    switch (k)
                    {
                        case "type":
                            if (RemovedDruckerPrager.IsType(v))
                                RemovedDruckerPrager.ThrowIfPresent(new[] { new MaterialModel { Name = m.Name, Type = RemovedDruckerPrager.TypeName } });
                            m.Type = v;
                            break;
                        case "e": m.E = D(v); break;
                        case "nu": m.Nu = D(v); break;
                        case "rho": m.Rho = D(v); break;
                        case "c": m.C = D(v); break;
                        case "phi": m.Phi = D(v); break;
                        case "psi": m.Psi = D(v); break;
                        case "sigmay":
                        case "sigma_y":
                        case "sigy":
                        case "frho":
                        case "dprho":
                        case "rhobar":
                        case "rho_bar":
                            RemovedDruckerPrager.ThrowIfPresent(new[] { new MaterialModel { Name = m.Name, Type = RemovedDruckerPrager.TypeName } });
                            break;
                        case "k": m.Permeability = D(v); break;
                    }
                ApplyEdits(); return true;
            }
            case "addcase":
                AddCase(); if (a.Length > 0) { Cases[^1].Name = a[0]; ApplyEdits(); }
                SelectedCase = Cases[^1];
                AppendLog($"[draw-script] 工况 C{Cases[^1].Id} {Cases[^1].Name}");
                return true;
            case "usecase":
                SelectedCase = Cases.First(x => x.Id == long.Parse(a[0])); return true;
            case "addgravity":
                AddGravity(); ApplyEdits(); return true;
            case "addload":
            {   // addload <type> at=x,y|target=E1 q1= q2= dir= fx= fy= kh= kv= wy= case=
                AddLoad(a[0]);
                if (Loads.Count == 0 || Loads[^1].Type != a[0]) return true;
                var l = Loads[^1];
                l.Target = ResolveTarget(kv, l.Target);
                foreach (var (k, v) in kv)
                    switch (k)
                    {
                        case "q1": l.Q1 = D(v); if (!kv.ContainsKey("q2")) l.Q2 = D(v); break;
                        case "q2": l.Q2 = D(v); break;
                        case "dir": l.Direction = v; break;
                        case "fx": l.Fx = D(v); break;
                        case "fy": l.Fy = D(v); break;
                        case "kh": l.Kh = D(v); break;
                        case "kv": l.Kv = D(v); break;
                        case "wy": l.WaterY = D(v); break;
                        case "case": l.CaseId = long.Parse(v); break;
                        case "name": l.Name = v; break;
                    }
                ApplyEdits();
                AppendLog($"[draw-script] 荷载 {l.Name} {l.Type} @ {l.Target} 工况 C{l.CaseId}");
                return true;
            }
            case "addbc":
            {   // addbc <fixed|hinge|fix_ux|fix_uy|disp|spring|line_spring> at=x,y|target= ux= uy= kx= ky=
                // line_spring 的 kx/ky 是内部 N/m³（界面 kN/m³ × 1000）。未知类型直接拒绝，不先建成铰接。
                if (a.Length == 0 || !TclConstraints.IsSupportedType(a[0]) || string.IsNullOrWhiteSpace(a[0]))
                    throw new FormatException(Loc.Get("Bound.Err.AddbcType", a.Length == 0 ? "" : a[0]));
                AddBoundary(a[0]);
                var b = Constraints[^1];
                b.Type = a[0].Trim(); b.Target = ResolveTarget(kv, b.Target);
                if (string.Equals(b.Type, "line_spring", StringComparison.OrdinalIgnoreCase))
                    b.SpringFrame = "global";
                if (kv.TryGetValue("ux", out var ux)) b.Ux = D(ux);
                if (kv.TryGetValue("uy", out var uy)) b.Uy = D(uy);
                if (kv.TryGetValue("kx", out var kx)) b.Kx = D(kx);
                if (kv.TryGetValue("ky", out var ky)) b.Ky = D(ky);
                ApplyEdits();
                AppendLog($"[draw-script] 约束 {b.Name} {b.Type} @ {b.Target}");
                return true;
            }
            case "addseepbc":
            {   // addseepbc nodal_head|seepage_face at=x,y|target=E#|box=x0,y0,x1,y1 value= head=total|pressure name= group= qzero=1
                var kind = a.Length > 0 && !a[0].Contains('=') ? a[0] : "nodal_head";
                AddSeepageBc(kind);
                var s = SeepageBcs[^1];
                if (kv.TryGetValue("box", out var box))
                {
                    var bp = box.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (bp.Length != 4) throw new FormatException("box=x0,y0,x1,y1");
                    s.Target = "BOX";
                    s.BoxX0 = D(bp[0]); s.BoxY0 = D(bp[1]); s.BoxX1 = D(bp[2]); s.BoxY1 = D(bp[3]);
                }
                else
                    s.Target = ResolveTarget(kv, s.Target);
                if (kv.TryGetValue("value", out var hv)) s.Value = D(hv);
                if (kv.TryGetValue("head", out var ht)) s.HeadType = ht;
                if (kv.TryGetValue("name", out var nm)) s.Name = nm;
                if (kv.TryGetValue("group", out var gp)) s.Group = gp;
                if (kv.TryGetValue("qzero", out var qz)) s.QZeroWhenBelow = qz is "1" or "true";
                ApplyEdits();
                AppendLog($"[draw-script] 渗流边界 {s.Name} {s.Kind} @ {s.Target} value={s.Value} head={s.HeadType}");
                return true;
            }
            case "tpl":
            {   // tpl <名称> [from=<模板名|类型>] key=value（type/element/e/a/i/d/t/s/pre/k/free）：新建或修改结构模板，如 tpl 钢支撑仅受压 from=strut element=truss_c
                Geo2D.App.Services.StructService.EnsureTemplates(Project!);
                if (!StructTemplates.SequenceEqual(Project!.StructTemplates)) Reset(StructTemplates, Project.StructTemplates);
                var t = StructTemplates.FirstOrDefault(x => x.Name == a[0]);
                if (t == null)
                {
                    var src = kv.TryGetValue("from", out var fr) ? StructTemplates.FirstOrDefault(x => x.Name == fr) ?? StructTemplates.First(x => x.Type == fr) : null;
                    t = new StructTemplate { Id = NextId(StructTemplates.Select(x => x.Id)), Name = a[0] };
                    if (src != null)
                    {
                        t.Type = src.Type; t.E = src.E; t.D = src.D; t.T = src.T; t.A = src.A; t.I = src.I; t.Spacing = src.Spacing;
                        t.Prestress = src.Prestress; t.Element = src.Element; t.K = src.K; t.FreeLength = src.FreeLength;
                        t.SectionId = src.SectionId; t.MaterialId = src.MaterialId;
                    }
                    StructTemplates.Add(t);
                }
                bool geom = false;
                foreach (var (k, v) in kv)
                    switch (k)
                    {
                        case "type": t.Type = v; geom = true; break;
                        case "element": t.Element = v; break;
                        case "e": t.E = D(v); break;
                        case "a": t.A = D(v); geom = true; break;
                        case "i": t.I = D(v); geom = true; break;
                        case "d": t.D = D(v); geom = true; break;
                        case "t": t.T = D(v); geom = true; break;
                        case "s": t.Spacing = D(v); break;
                        case "pre": t.Prestress = D(v); break;
                        case "k": t.K = D(v); break;
                        case "free": t.FreeLength = D(v); break;
                    }
                if (geom) { t.SectionId = null; Geo2D.App.Services.SectionLibrary.Adopt(Project!); }
                if (!Sections.SequenceEqual(Project!.Sections)) Reset(Sections, Project.Sections);
                if (!Materials.SequenceEqual(Project.Materials)) Reset(Materials, Project.Materials);
                ApplyEdits();
                var q = Geo2D.App.Services.StructService.Equivalent(Project!, t);
                AppendLog($"[draw-script] 结构模板 {t.Id} {t.Name}：{t.Type} {q.Element} A/s={q.A:G4} 预加力={q.Prestress:G4} N/m");
                return true;
            }
            case "addcombo":
                AddCombo(); if (arg.Length > 0) { Combos[^1].ItemsText = arg; ApplyEdits(); }
                AppendLog($"[draw-script] 组合 {Combos[^1].Id}：{Combos[^1].ItemsText}");
                return true;
            case "target": SolveTarget = arg; return true;
            case "allcases": SolveAllCases = arg != "off"; return true;
            case "lc": SetMeshSize(D(arg)); return true;
            case "eltype": SetElementType(arg); return true;
            case "mesh":
            case "solve":
                await RunRequestedAnalysisAsync(cmd == "mesh", cmd == "solve");
                return true;
            case "window": ShowWindow?.Invoke(arg); return true;
            case "expect-log":
            {
                var ok = Log.Contains(arg);
                AppendLog($"[draw-check] 日志含“{arg}”：{(ok ? "PASS" : "FAIL")}");
                if (!ok) AppendLog("[error] 日志断言失败");
                return true;
            }
            case "expect-nodes":
            {
                var n = int.Parse(a[0]); var cnt = _mesh?.Nodes.Count ?? 0;
                var ok = a.Length > 1 && a[1] == "min" ? cnt >= n : cnt == n;
                AppendLog($"[draw-check] 网格节点 {cnt}，期望 {(a.Length > 1 ? "≥" : "")}{n}：{(ok ? "PASS" : "FAIL")}");
                if (!ok) AppendLog("[error] 网格节点数不符");
                return true;
            }
        }
        return false;
    }
}
