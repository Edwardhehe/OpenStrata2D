using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>边界约束目标类型下拉项（顶点/节点/线）。</summary>
public sealed record BoundTargetKindChoice(string Id, string Label);

/// <summary>
/// 边界/荷载服务（纯数据）：旧工程迁移（包围盒四边 → 几何边约束、荷载归入工况）、目标引用校验、求解目标列表。
/// </summary>
public sealed class BoundaryLoadService
{
    /// <summary>约束对话框「类型」下拉（铰接/无转动；「固定」已移除，TX+TY 勾选表示固支；旧 Type=fixed 仍可读可解）。disp/spring 走独立位移窗。</summary>
    public static readonly string[] ConstraintDialogTypes = { "hinge", "no_rot" };
    /// <summary>库内与求解识别的全部力学约束类型（含滚轴 fix_ux/fix_uy、位移、弹簧）。</summary>
    public static readonly string[] ConstraintTypes = { "fixed", "hinge", "no_rot", "fix_ux", "fix_uy", "disp", "spring", "line_spring" };
    /// <summary>渗流边界种类（对标 GTS 节点水头 / 渗流面）。</summary>
    public static readonly string[] SeepageBcKinds = { "nodal_head", "seepage_face" };
    public static readonly string[] SeepageHeadTypes = { "total", "pressure" };
    /// <summary>MIDAS 式目标类型：顶点(几何点 P) / 节点(BOX 框选网格节点) / 线(边 E)。</summary>
    public static readonly string[] TargetKinds = { "vertex", "node", "line" };

    public static string InferTargetKind(string? target)
    {
        var parts = ProjectDbService.ParseTargets(target);
        var (kind, _) = parts.Count > 0 ? parts[0] : ProjectDbService.ParseTarget(target);
        return kind switch
        {
            "point" => "vertex",
            "box" or "node" => "node",
            "edge" => "line",
            _ => "line"
        };
    }

    public static List<string> TargetsForKind(ProjectData p, string? kind) => kind switch
    {
        "vertex" => p.Points.Select(q => $"P{q.Id}").ToList(),
        "node" => new List<string> { "BOX" },
        "line" => p.Edges.Select(e => $"E{e.Id}").ToList(),
        _ => GeoTargets(p)
    };

    public static string DefaultTarget(ProjectData p, string? kind)
    {
        var list = TargetsForKind(p, kind);
        return list.FirstOrDefault() ?? (kind == "node" ? "BOX" : kind == "vertex" ? "P1" : "E1");
    }

    /// <summary>按荷载类型推断目标种类。</summary>
    public static string InferLoadTargetKind(string? loadType, string? target)
    {
        var lt = (loadType ?? "").Trim().ToLowerInvariant();
        var pts = ProjectDbService.ParseTargets(target);
        if (pts.Count > 0)
        {
            var (fk, fid) = pts[0];
            target = fk switch
            {
                "edge" => $"E{fid}",
                "point" => $"P{fid}",
                "box" => "BOX",
                "region" => $"R{fid}",
                "struct" => $"S{fid}",
                "all" => "*",
                _ => target,
            };
        }
        if (lt is "point_force" or "point_moment")
        {
            var k = InferTargetKind(target);
            return k is "vertex" or "node" ? k : "vertex";
        }
        if (lt is "edge_pressure" or "hydrostatic") return "line";
        if (lt == "prestress") return "struct";
        if (lt is "gravity" or "body")
        {
            var (kind, _) = ProjectDbService.ParseTarget(target);
            return kind == "region" ? "region" : "all";
        }
        return InferTargetKind(target);
    }

    /// <summary>某荷载类型可用的目标种类 Id（不含文案）。</summary>
    public static string[] LoadTargetKindIds(string? loadType) => (loadType ?? "").Trim().ToLowerInvariant() switch
    {
        "point_force" or "point_moment" => new[] { "vertex", "node" },
        "edge_pressure" or "hydrostatic" => new[] { "line" },
        "prestress" => new[] { "struct" },
        "gravity" or "body" => new[] { "all", "region" },
        _ => new[] { "line", "vertex" },
    };

    public static List<string> LoadTargetsForKind(ProjectData p, string? kind) => kind switch
    {
        "vertex" => p.Points.Select(q => $"P{q.Id}").ToList(),
        "node" => new List<string> { "BOX" },
        "line" => p.Edges.Select(e => $"E{e.Id}").ToList(),
        "region" => p.Regions.Select(r => $"R{r.Id}").ToList(),
        "all" => new List<string> { "*" },
        "struct" => PrestressableMembers(p).Select(m => $"S{m.Id}").ToList(),
        _ => GeoTargets(p),
    };

    public static string DefaultLoadTarget(ProjectData p, string? kind)
    {
        var list = LoadTargetsForKind(p, kind);
        return list.FirstOrDefault() ?? kind switch
        {
            "node" => "BOX",
            "vertex" => "P1",
            "region" => "R1",
            "all" => "*",
            "struct" => "S1",
            _ => "E1",
        };
    }

    /// <summary>预应力仅桁架/梁（含 truss_c）。</summary>
    public static bool IsPrestressableElement(string? element)
    {
        var e = (element ?? "").Trim().ToLowerInvariant();
        return e is "truss" or "truss_c" or "beam";
    }

    public static string EffectiveElement(StructTemplate t)
    {
        if (!string.IsNullOrWhiteSpace(t.Element)) return t.Element!;
        return t.Type is "strut" or "anchor" ? "truss" : "beam";
    }

    public static IEnumerable<StructMember> PrestressableMembers(ProjectData p)
    {
        var byId = p.StructTemplates.ToDictionary(x => x.Id);
        foreach (var m in p.StructMembers)
        {
            if (!byId.TryGetValue(m.TemplateId, out var tpl)) continue;
            if (IsPrestressableElement(EffectiveElement(tpl))) yield return m;
        }
    }

    /// <summary>
    /// 界面预应力按每延米（N/m）填写。模板字段 <c>Prestress</c> 是每根的力（N），
    /// 写入前乘水平间距；<see cref="StructService.Equivalent"/> 再除间距还原成每延米。
    /// 同一模板被多条预应力命中时，后写的覆盖先写的。
    /// </summary>
    public static int SyncPrestressToTemplates(ProjectData p)
    {
        var byMember = p.StructMembers.ToDictionary(m => m.Id);
        var byTpl = p.StructTemplates.ToDictionary(x => x.Id);
        int n = 0;
        foreach (var l in p.Loads.Where(l => l.Type == "prestress"))
        {
            foreach (var (kind, id) in ProjectDbService.ParseTargets(l.Target))
            {
                if (kind != "struct" || id is null || !byMember.TryGetValue(id.Value, out var m)) continue;
                if (!byTpl.TryGetValue(m.TemplateId, out var tpl)) continue;
                if (!IsPrestressableElement(EffectiveElement(tpl))) continue;
                var spacing = tpl.Spacing > 0 ? tpl.Spacing : 1.0;
                tpl.Prestress = l.Magnitude is double mag ? mag * spacing : null;
                n++;
            }
        }
        return n;
    }


    public static readonly string[] LoadTypes = { "gravity", "body", "edge_pressure", "hydrostatic", "point_force", "point_moment", "prestress" };
    public static readonly string[] Directions = { "normal", "global" };

    /// <summary>旧工程迁移。返回是否改动。</summary>
    public bool Migrate(ProjectData p)
    {
        bool changed = false;
        if (p.Cases.Count == 0)
        {
            p.Cases.Add(new LoadCaseModel { Id = 1, Name = p.Loads.Any(l => l.Type == "gravity") ? Loc.Get("Load.Default.Gravity") : Loc.Get("Load.Default.Case1"), Stage = 1 });
            changed = true;
        }
        foreach (var l in p.Loads)
        {
            if (l.CaseId == null || p.Cases.All(c => c.Id != l.CaseId)) { l.CaseId = p.Cases[0].Id; changed = true; }
            if (string.IsNullOrWhiteSpace(l.Target)) { l.Target = l.RegionId is long r ? $"R{r}" : "*"; changed = true; }
        }
        // 旧包围盒四边约束 → 落在该边上的几何边
        if (p.Boundaries.Count > 0 && p.Points.Count > 0)
        {
            double x0 = p.Points.Min(q => q.X), x1 = p.Points.Max(q => q.X), y0 = p.Points.Min(q => q.Y), y1 = p.Points.Max(q => q.Y);
            double tol = 1e-9 * Math.Max(1, Math.Max(x1 - x0, y1 - y0));
            var pts = p.Points.ToDictionary(q => q.Id);
            bool On(string side, GeoPoint q) => side switch
            {
                "bottom" => Math.Abs(q.Y - y0) < tol, "top" => Math.Abs(q.Y - y1) < tol,
                "left" => Math.Abs(q.X - x0) < tol, "right" => Math.Abs(q.X - x1) < tol, _ => false
            };
            foreach (var b in p.Boundaries)
            {
                var type = b.FixUx == 1 && b.FixUy == 1 ? "fixed" : b.FixUx == 1 ? "fix_ux" : b.FixUy == 1 ? "fix_uy" : null;
                if (type == null) continue;
                foreach (var e in p.Edges.Where(e => e.Kind == "line" && On(b.Edge, pts[e.StartId]) && On(b.Edge, pts[e.EndId])))
                    p.Constraints.Add(new ConstraintModel
                    {
                        Id = GeometryService.NextId(p.Constraints.Select(c => c.Id)), Name = $"{b.Name}_E{e.Id}", Target = $"E{e.Id}", Type = type,
                        Group = BoundGroups.Default,
                        Notes = Loc.Get("Bound.MigratedFromBox", b.Edge)
                    });
            }
            p.Boundaries.Clear();
            changed = true;
        }
        if (BoundGroups.EnsureAssigned(p) > 0) changed = true;
        if (LoadGroups.EnsureAssigned(p) > 0) changed = true;
        if (SeepageGroups.EnsureAssigned(p) > 0) changed = true;
        return changed;
    }

    /// <summary>外框约束向导：底边约束 xy（fixed）、左右边仅约束 x（fix_ux）。已有相同目标+类型的约束不重复添加。返回新增条数。</summary>
    public int EnsureFrameSupports(ProjectData p)
    {
        if (p.Points.Count == 0 || p.Edges.Count == 0) return 0;
        double x0 = p.Points.Min(q => q.X), x1 = p.Points.Max(q => q.X);
        double y0 = p.Points.Min(q => q.Y), y1 = p.Points.Max(q => q.Y);
        double tol = 1e-9 * Math.Max(1, Math.Max(x1 - x0, y1 - y0));
        var pts = p.Points.ToDictionary(q => q.Id);
        bool On(string side, GeoPoint q) => side switch
        {
            "bottom" => Math.Abs(q.Y - y0) < tol,
            "top" => Math.Abs(q.Y - y1) < tol,
            "left" => Math.Abs(q.X - x0) < tol,
            "right" => Math.Abs(q.X - x1) < tol,
            _ => false
        };
        int added = 0;
        void Add(string name, string side, string type)
        {
            foreach (var e in p.Edges.Where(e => e.Kind == "line" && pts.ContainsKey(e.StartId) && pts.ContainsKey(e.EndId)
                     && On(side, pts[e.StartId]) && On(side, pts[e.EndId])))
            {
                var target = $"E{e.Id}";
                if (p.Constraints.Any(c => c.Target == target && c.Type == type)) continue;
                p.Constraints.Add(new ConstraintModel
                {
                    Id = GeometryService.NextId(p.Constraints.Select(c => c.Id)),
                    Name = $"{name}_E{e.Id}",
                    Target = target,
                    Type = type,
                    Group = BoundGroups.Default,
                    Notes = "frame-supports"
                });
                added++;
            }
        }
        Add("base_fixed", "bottom", "fixed");
        Add("left_roller", "left", "fix_ux");
        Add("right_roller", "right", "fix_ux");
        return added;
    }

    /// <summary>检查约束/荷载引用的几何 ID 是否存在。</summary>
    public List<string> Validate(ProjectData p)
    {
        var errs = new List<string>();
        bool Exists(string t, params char[] kinds)
        {
            var (k, id) = ProjectDbService.ParseTarget(t);
            if (k == "all") return kinds.Contains('*');
            if (k == "box") return kinds.Contains('B');
            return k switch
            {
                "edge" => kinds.Contains('E') && p.Edges.Any(e => e.Id == id),
                "point" => kinds.Contains('P') && p.Points.Any(q => q.Id == id),
                "region" => kinds.Contains('R') && p.Regions.Any(r => r.Id == id),
                "struct" => kinds.Contains('S') && p.StructMembers.Any(m => m.Id == id),
                _ => false
            };
        }
        // 约束目标：单个 BOX，或一个/多个 E#、P#（"E1,E2"）
        bool ConstraintTargetOk(string? t)
        {
            var parts = ProjectDbService.ParseTargets(t);
            if (parts.Count == 0) return false;
            return parts.All(pt => pt.Kind switch
            {
                "box" => parts.Count == 1,
                "node" => pt.Id is > 0,
                "edge" => p.Edges.Any(e => e.Id == pt.Id),
                "point" => p.Points.Any(q => q.Id == pt.Id),
                _ => false
            });
        }
        static bool BoxMissing(string? t, double? x0, double? y0, double? x1, double? y1) =>
            string.Equals((t ?? "").Trim(), "BOX", StringComparison.OrdinalIgnoreCase) && (x0 is null || y0 is null || x1 is null || y1 is null);
        foreach (var c in p.Constraints.Where(c => BoxMissing(c.Target, c.BoxX0, c.BoxY0, c.BoxX1, c.BoxY1)))
            errs.Add(Loc.Get("Bound.Err.BoxEmpty", c.Name));
        foreach (var l in p.Loads.Where(l => BoxMissing(l.Target, l.BoxX0, l.BoxY0, l.BoxX1, l.BoxY1)))
            errs.Add(Loc.Get("Load.Err.BoxEmpty", l.Name));
        foreach (var c in p.Constraints)
        {
            if (!ConstraintTargetOk(c.Target)) errs.Add(Loc.Get("Bound.Err.Target", c.Name, c.Target));
            if (string.Equals(c.Type, "line_spring", StringComparison.OrdinalIgnoreCase))
            {
                var parts = ProjectDbService.ParseTargets(c.Target);
                if (parts.Count == 0 || parts.Any(pt => pt.Kind != "edge"))
                    errs.Add(Loc.Get("Bound.Err.LineSpringTarget", c.Name, c.Target));
            }
        }
        foreach (var s in p.SeepageBcs)
        {
            if (!ConstraintTargetOk(s.Target)) errs.Add(Loc.Get("SeepBc.Err.Target", s.Name, s.Target));
            if (BoxMissing(s.Target, s.BoxX0, s.BoxY0, s.BoxX1, s.BoxY1))
                errs.Add(Loc.Get("SeepBc.Err.BoxEmpty", s.Name));
            var kind = (s.Kind ?? "").Trim().ToLowerInvariant();
            if (kind is not ("nodal_head" or "seepage_face"))
                errs.Add(Loc.Get("SeepBc.Err.Kind", s.Name, s.Kind));
            if (kind == "nodal_head")
            {
                if (s.Value is null) errs.Add(Loc.Get("SeepBc.Err.Value", s.Name));
                var ht = (s.HeadType ?? "total").Trim().ToLowerInvariant();
                if (ht is not ("total" or "pressure"))
                    errs.Add(Loc.Get("SeepBc.Err.HeadType", s.Name, s.HeadType));
            }
        }
        foreach (var l in p.Loads)
        {
            bool AllOk(params char[] kinds)
            {
                var parts = ProjectDbService.ParseTargets(l.Target);
                if (parts.Count == 0) return Exists(l.Target, kinds);
                return parts.All(pt =>
                {
                    if (pt.Kind == "all") return kinds.Contains('*');
                    if (pt.Kind == "box") return kinds.Contains('B');
                    if (pt.Kind == "node") return kinds.Contains('N') && pt.Id is > 0;
                    return pt.Kind switch
                    {
                        "edge" => kinds.Contains('E') && p.Edges.Any(e => e.Id == pt.Id),
                        "point" => kinds.Contains('P') && p.Points.Any(q => q.Id == pt.Id),
                        "region" => kinds.Contains('R') && p.Regions.Any(r => r.Id == pt.Id),
                        "struct" => kinds.Contains('S') && p.StructMembers.Any(m => m.Id == pt.Id),
                        _ => false
                    };
                });
            }
            var ok = l.Type switch
            {
                "gravity" or "body" => AllOk('*', 'R'),
                "edge_pressure" or "hydrostatic" => AllOk('E'),
                "point_force" or "point_moment" => AllOk('P', 'B', 'N'),
                "prestress" => AllOk('S'),
                _ => false
            };
            if (!ok) errs.Add(Loc.Get("Load.Err.Target", l.Name, l.Type, l.Target));
            if (p.Cases.All(c => c.Id != l.CaseId)) errs.Add(Loc.Get("Load.Err.Case", l.Name, l.CaseId));
        }
        foreach (var cb in p.Combos)
        {
            try { foreach (var (cid, _) in cb.ParseItems()) if (p.Cases.All(c => c.Id != cid)) errs.Add(Loc.Get("Load.Err.ComboCase", cb.Name, cid)); }
            catch { errs.Add(Loc.Get("Load.Err.ComboFmt", cb.Name)); }
        }
        return errs;
    }

    public static List<string> SolveTargets(ProjectData p) =>
        new[] { "all" }.Concat(p.Cases.Select(c => $"case:{c.Id}")).Concat(p.Combos.Select(c => $"combo:{c.Id}")).ToList();

    public static List<string> GeoTargets(ProjectData p) =>
        p.Edges.Select(e => $"E{e.Id}").Concat(p.Points.Select(q => $"P{q.Id}")).Concat(p.Regions.Select(r => $"R{r.Id}"))
            .Concat(new[] { "*", "BOX" }).ToList();
}
