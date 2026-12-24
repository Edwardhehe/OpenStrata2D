using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>某阶段累计生效状态（与脚本 stage_states 同一规则）。</summary>
public sealed record StageState(HashSet<long> Regions, HashSet<long> Structs, HashSet<long> Constraints, HashSet<long> Loads, double? Water, Dictionary<long, double> Preload)
{
    /// <summary>各区域本阶段水头（存档 10.7：区域属性 → 阶段全域水位 → 分区水位条目，逐阶段累计）。</summary>
    public Dictionary<long, RegionWater> WaterReg { get; init; } = new();
    /// <summary>Change Property：区域 Id → 本阶段材料 Id（累计覆盖）。</summary>
    public Dictionary<long, long> ChangeMat { get; init; } = new();
}

/// <summary>施工阶段：累计激活状态、校核、目标选项。
/// 默认：区域与边界约束激活；构件与非自重荷载未激活；激活土体自重始终计入（与 model_template.stage_states 一致）。</summary>
public static class StageService
{
    /// <summary>换材料只保留在阶段条目里。求解不改已有单元，避免丢掉应力。</summary>
    public static void LogIgnoredChangeMat(ProjectData project, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(project);
        log ??= _ => { };
        var n = project.Stages.Sum(s => s.Items.Count(i => i.Kind is "change_mat" or "mat"));
        if (n > 0)
            log($"[staged] 换材料 {n} 条已保留，求解不执行。");
    }

    public static readonly string[] Kinds = { "region", "group", "struct", "constraint", "load", "case", "water", "change_mat" };

    public static IEnumerable<StageModel> Ordered(IEnumerable<StageModel> stages) => stages.OrderBy(s => s.Seq).ThenBy(s => s.Id);

    /// <summary>
    /// 历史曾把「有施工阶段却仍为 static」自动改成 staged。
    /// 现已尊重分析窗求解类型：静力可在已建阶段数据下仍按 static 求解，此方法恒返回 false（兼容旧调用）。
    /// </summary>
    public static bool EnsureStaged(ProjectData p) => false;

    public static List<StageState> States(ProjectData p, IEnumerable<StageModel> stages)
    {
        var reg = p.Regions.Select(r => r.Id).ToHashSet();
        var str = new HashSet<long>();
        var con = p.Constraints.Select(c => c.Id).ToHashSet();
        var lod = new HashSet<long>();
        var loadIds = p.Loads.Where(l => l.Type != "gravity").Select(l => l.Id).ToHashSet();
        double? water = null;
        var wreg = p.Regions.ToDictionary(r => r.Id, WaterService.Of);
        var cmap = new Dictionary<long, long>();
        var outp = new List<StageState>();
        foreach (var s in Ordered(stages))
        {
            reg = new(reg); str = new(str); con = new(con); lod = new(lod); wreg = new(wreg); cmap = new(cmap);
            var pre = new Dictionary<long, double>();
            if (s.WaterY is double w0)
            {
                water = w0;
                foreach (var k in wreg.Keys.ToList()) wreg[k] = new RegionWater(w0, null);
            }
            foreach (var it in s.Items)
            {
                bool on = it.Action == "activate";
                void Set(HashSet<long> h, long id) { if (on) h.Add(id); else h.Remove(id); }
                var id = it.TargetId ?? -1;
                switch (it.Kind)
                {
                    case "region": if (p.Regions.Any(r => r.Id == id)) Set(reg, id); break;
                    case "group":
                        // 与模型树网格组一致：同名面 + 同名结构构件一并激活/钝化（含仅 StructMember.Group 的支护组）
                        foreach (var r in p.Regions.Where(r => (r.MeshGroup ?? "") == (it.TargetName ?? ""))) Set(reg, r.Id);
                        foreach (var m in p.StructMembers.Where(m => (m.Group ?? "") == (it.TargetName ?? ""))) Set(str, m.Id);
                        break;
                    case "struct":
                        if (p.StructMembers.Any(m => m.Id == id)) { Set(str, id); if (on && it.Value is double v) pre[id] = v; }
                        break;
                    case "constraint":
                        foreach (var cid in ConstraintTargets(p, it)) Set(con, cid);
                        break;
                    case "load":
                        foreach (var lid in LoadTargets(p, it)) if (loadIds.Contains(lid)) Set(lod, lid);
                        break;
                    case "case":
                        foreach (var l in p.Loads.Where(l => l.CaseId == id && loadIds.Contains(l.Id))) Set(lod, l.Id);
                        break;
                    case "water":
                        foreach (var rid in WaterTargets(p, it)) wreg[rid] = new RegionWater(it.Value, WaterService.ParseLine(it.Data));
                        break;
                    case "change_mat":
                    case "mat":
                        if (it.Value is double mv)
                            foreach (var rid in WaterTargets(p, it)) cmap[rid] = (long)mv;
                        break;
                }
            }
            outp.Add(new StageState(reg, str, con, lod, water, pre) { WaterReg = wreg, ChangeMat = cmap });
        }
        return outp;
    }

    public static string Describe(ProjectData p, StageState s)
    {
        var sep = Loc.Get("Common.ListSep");
        string Names<T>(IEnumerable<T> all, Func<T, long> id, Func<T, string> nm, HashSet<long> on) =>
            string.Join(sep, all.Where(x => on.Contains(id(x))).Select(nm)) is { Length: > 0 } t ? t : Loc.Get("Stage.None");
        var water = s.Water is double w ? Loc.Get("Stage.Desc.WaterGlobal", w.ToString("G4")) : Loc.Get("Stage.Desc.WaterRegion");
        var zones = s.WaterReg.Count > 0
            ? Loc.Get("Stage.Desc.Zones", string.Join(sep, p.Regions.Where(r => s.WaterReg.ContainsKey(r.Id)).Select(r => $"R{r.Id} {s.WaterReg[r.Id].Describe()}")))
            : "";
        var mats = s.ChangeMat.Count > 0
            ? "\n" + Loc.Get("Stage.Desc.ChangeMat", string.Join(sep, s.ChangeMat.Select(kv => $"R{kv.Key}→M{kv.Value}")))
            : "";
        return Loc.Get("Stage.Desc.Regions", s.Regions.Count, p.Regions.Count, Names(p.Regions, r => r.Id, r => $"R{r.Id} {r.Name}" + (string.IsNullOrEmpty(r.MeshGroup) ? "" : $"[{r.MeshGroup}]"), s.Regions)) + "\n" +
               Loc.Get("Stage.Desc.Structs", s.Structs.Count, p.StructMembers.Count, Names(p.StructMembers, m => m.Id, m => $"S{m.Id} {m.Name}" + (s.Preload.TryGetValue(m.Id, out var v) ? Loc.Get("Stage.Desc.Preload", (v / 1e3).ToString("G4")) : ""), s.Structs)) + "\n" +
               Loc.Get("Stage.Desc.Constraints", s.Constraints.Count, p.Constraints.Count, Names(p.Constraints, c => c.Id, c => c.Name, s.Constraints)) + "\n" +
               Loc.Get("Stage.Desc.Loads", Names(p.Loads, l => l.Id, l => l.Name, s.Loads)) + "\n" +
               Loc.Get("Stage.Desc.Water", water) + zones + mats;
    }

    /// <summary>水位条目作用的区域：TargetId = 区域；否则 TargetName = 网格组。</summary>
    public static IEnumerable<long> WaterTargets(ProjectData p, StageItemModel it) =>
        it.TargetId is long id ? p.Regions.Where(r => r.Id == id).Select(r => r.Id)
            : p.Regions.Where(r => !string.IsNullOrEmpty(it.TargetName) && (r.MeshGroup ?? "") == it.TargetName).Select(r => r.Id);

    /// <summary>边界条目：TargetId = 单条；否则 TargetName = 边界组名（按 BoundGroups.Normalize 对齐默认组）。</summary>
    public static IEnumerable<long> ConstraintTargets(ProjectData p, StageItemModel it) =>
        it.TargetId is long id ? p.Constraints.Where(c => c.Id == id).Select(c => c.Id)
            : p.Constraints.Where(c => !string.IsNullOrEmpty(it.TargetName)
                && BoundGroups.Normalize(c.Group) == BoundGroups.Normalize(it.TargetName)).Select(c => c.Id);

    /// <summary>荷载条目：TargetId = 单条；否则 TargetName = 荷载组名（不含自重，按 LoadGroups.Normalize 对齐默认组）。</summary>
    public static IEnumerable<long> LoadTargets(ProjectData p, StageItemModel it) =>
        it.TargetId is long id ? p.Loads.Where(l => l.Id == id && l.Type != "gravity").Select(l => l.Id)
            : p.Loads.Where(l => l.Type != "gravity" && !string.IsNullOrEmpty(it.TargetName)
                && global::Geo2D.App.Services.LoadGroups.Normalize(l.Group) == global::Geo2D.App.Services.LoadGroups.Normalize(it.TargetName)).Select(l => l.Id);

    /// <summary>边界组名列表（已命名的 Group）。</summary>
    public static List<string> ConstraintGroups(ProjectData p) =>
        p.Constraints.Where(c => !string.IsNullOrWhiteSpace(c.Group)).Select(c => c.Group!).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();

    /// <summary>渗流边界组名（与力学边界组分开）。</summary>
    public static List<string> SeepageGroups(ProjectData p) =>
        p.SeepageBcs.Where(c => !string.IsNullOrWhiteSpace(c.Group)).Select(c => c.Group!).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();

    /// <summary>荷载组名列表（已命名的 Group，不含自重）。</summary>
    public static List<string> LoadGroups(ProjectData p) =>
        p.Loads.Where(l => l.Type != "gravity" && !string.IsNullOrWhiteSpace(l.Group)).Select(l => l.Group!).Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();

    /// <summary>把未编组的边界/荷载划入可命名组（覆盖已有同名组中的条目）。</summary>
    public static int AssignGroup(ProjectData p, string kind, string groupName, IEnumerable<long> ids)
    {
        var name = (groupName ?? "").Trim();
        if (string.IsNullOrEmpty(name)) throw new ArgumentException(Loc.Get("Stage.NeedGroup"));
        var set = ids.ToHashSet();
        int n = 0;
        if (kind == "constraint")
            foreach (var c in p.Constraints.Where(c => set.Contains(c.Id))) { c.Group = name; n++; }
        else if (kind == "load")
            foreach (var l in p.Loads.Where(l => l.Type != "gravity" && set.Contains(l.Id))) { l.Group = name; n++; }
        else throw new ArgumentException(Loc.Get("Stage.Err.Kind"));
        return n;
    }

    /// <summary>引用检查与常见问题（返回文字列表，空 = 通过）。</summary>
    public static List<string> Validate(ProjectData p, IList<StageModel> stages)
    {
        var errs = new List<string>();
        if (stages.Count == 0) { errs.Add(Loc.Get("Stage.Err.Empty")); return errs; }
        foreach (var s in stages)
            foreach (var it in s.Items)
            {
                bool ok = it.Kind switch
                {
                    "region" => p.Regions.Any(r => r.Id == it.TargetId),
                    "group" => !string.IsNullOrEmpty(it.TargetName)
                        && (p.Regions.Any(r => (r.MeshGroup ?? "") == it.TargetName)
                            || p.StructMembers.Any(m => (m.Group ?? "") == it.TargetName)),
                    "struct" => p.StructMembers.Any(m => m.Id == it.TargetId),
                    "constraint" => ConstraintTargets(p, it).Any(),
                    "load" => LoadTargets(p, it).Any(),
                    "case" => p.Cases.Any(c => c.Id == it.TargetId),
                    "water" => WaterTargets(p, it).Any(),
                    "change_mat" or "mat" => WaterTargets(p, it).Any() && it.Value is double mid && p.Materials.Any(m => m.Id == (long)mid && SoilMaterial.IsSoil(m)),
                    _ => false
                };
                if (!ok) errs.Add(Loc.Get("Stage.Err.TargetMissing", s.Name, it.Display));
                if (it.IsWater && !string.IsNullOrWhiteSpace(it.Data) && WaterService.ParseLine(it.Data) is null)
                    errs.Add(Loc.Get("Stage.Err.WaterFmt", s.Name));
            }
        var st = States(p, stages);
        for (int i = 0; i < st.Count; i++)
            if (st[i].Regions.Count == 0) errs.Add(Loc.Get("Stage.Err.NoSoil", Ordered(stages).ElementAt(i).Name));
        errs.AddRange(WaterOverlapWarnings(p, stages));
        errs.AddRange(SeepageWarnings(p, stages));
        return errs;
    }

    /// <summary>稳态渗流：缺渗透系数 k、或开启渗流却无任何水位/水头时给出明确提示。</summary>
    public static List<string> SeepageWarnings(ProjectData p, IList<StageModel>? stages = null)
    {
        var list = stages ?? p.Stages;
        var warns = new List<string>();
        var seepStages = Ordered(list).Where(s => s.Seepage).ToList();
        if (seepStages.Count == 0) return warns;
        var soils = p.Materials.Where(SoilMaterial.IsSoil).ToList();
        if (soils.Count > 0 && soils.All(m => m.Permeability is null or <= 0))
            warns.Add(Loc.Get("Stage.Warn.SeepageNoK"));
        bool AnyHead(StageState st) => st.Water is not null || st.WaterReg.Values.Any(w => w.Level is not null || w.Line is { Count: > 0 });
        var states = States(p, list);
        var ordered = Ordered(list).ToList();
        for (int i = 0; i < ordered.Count; i++)
        {
            if (!ordered[i].Seepage) continue;
            if (!AnyHead(states[i]))
                warns.Add(Loc.Get("Stage.Warn.SeepageNoHead", ordered[i].Name));
        }
        return warns;
    }

    /// <summary>
    /// hydrostatic 边荷载与阶段/区域水位同时生效时会叠水压力。返回警告（不以错误中断求解）。
    /// </summary>
    public static List<string> WaterOverlapWarnings(ProjectData p, IList<StageModel>? stages = null)
    {
        var hydro = p.Loads.Where(l => l.Type == "hydrostatic").ToList();
        if (hydro.Count == 0) return new();
        var list = stages ?? p.Stages;
        var warns = new List<string>();
        bool Wet(RegionWater w) => w.Level is not null || w.Line is { Count: > 0 };
        bool RegionWet() => p.Regions.Any(r => WaterService.Of(r) is { } rw && Wet(rw));
        if (list.Count == 0)
        {
            if (RegionWet())
                warns.Add(Loc.Get("Stage.Warn.HydroStatic"));
            return warns;
        }
        var st = States(p, list);
        var ordered = Ordered(list).ToList();
        for (int i = 0; i < st.Count; i++)
        {
            var hydroOn = hydro.Any(h => st[i].Loads.Contains(h.Id));
            if (!hydroOn) continue;
            var wet = st[i].Water is not null || st[i].WaterReg.Values.Any(Wet);
            if (wet) warns.Add(Loc.Get("Stage.Warn.HydroStage", ordered[i].Name));
        }
        return warns;
    }

    /// <summary>某类目标的可选项（Id 可空：group 按名称）。</summary>
    public static List<StageTarget> Targets(ProjectData p, string kind) => kind switch
    {
        "region" => p.Regions.Select(r => new StageTarget(kind, r.Id, r.Name, $"R{r.Id} {r.Name}" + (string.IsNullOrEmpty(r.MeshGroup) ? "" : $" [{r.MeshGroup}]"))).ToList(),
        "group" => MeshControlService.CatalogNames(p)
            .Select(g => new StageTarget(kind, null, g, Loc.Get("Stage.Target.MeshGroup", g, p.Regions.Count(r => r.MeshGroup == g)))).ToList(),
        "struct" => p.StructMembers.Select(m => new StageTarget(kind, m.Id, m.Name, $"S{m.Id} {m.Name}")).ToList(),
        "constraint" => ConstraintGroups(p).Select(g => new StageTarget(kind, null, g, Loc.Get("Stage.Target.BoundGroup", g, p.Constraints.Count(c => c.Group == g))))
            .Concat(p.Constraints.Where(c => string.IsNullOrWhiteSpace(c.Group)).Select(c => new StageTarget(kind, c.Id, c.Name, $"B{c.Id} {c.Name} {c.Type}@{c.Target}"))).ToList(),
        "load" => LoadGroups(p).Select(g => new StageTarget(kind, null, g, Loc.Get("Stage.Target.LoadGroup", g, p.Loads.Count(l => l.Type != "gravity" && l.Group == g))))
            .Concat(p.Loads.Where(l => l.Type != "gravity" && string.IsNullOrWhiteSpace(l.Group)).Select(l => new StageTarget(kind, l.Id, l.Name, $"L{l.Id} {l.Name} {l.Type}@{l.Target}"))).ToList(),
        "case" => p.Cases.Select(c => new StageTarget(kind, c.Id, c.Name, $"C{c.Id} {c.Name}")).ToList(),
        "water" => Targets(p, "region").Select(t => t with { Kind = "water" })
            .Concat(Targets(p, "group").Select(t => t with { Kind = "water" })).ToList(),
        "change_mat" or "mat" => Targets(p, "region").Select(t => t with { Kind = "change_mat" })
            .Concat(Targets(p, "group").Select(t => t with { Kind = "change_mat" })).ToList(),
        _ => new()
    };

    /// <summary>按 id（可带字母前缀）或名称解析目标（脚本用）。</summary>
    public static StageTarget Resolve(ProjectData p, string kind, string key)
    {
        var list = Targets(p, kind);
        var digits = key.TrimStart('R', 'S', 'B', 'L', 'C', 'r', 's', 'b', 'l', 'c');
        StageTarget? hit = null;
        if (kind != "group" && long.TryParse(digits, out var id))
            hit = list.FirstOrDefault(t => t.Id == id);
        hit ??= list.FirstOrDefault(t => t.Id == null && t.Name == key);
        hit ??= list.FirstOrDefault(t => t.Name == key);
        return hit ?? throw new InvalidOperationException(Loc.Get("Stage.NotFound", StageItemModel.KindName(kind), key));
    }

    /// <summary>施工阶段窗口可拖拽的组目标：网格组、边界组、荷载组。
    /// 边界/荷载组目录与 BoundGroups / LoadGroups 的 Names 对齐（始终含默认组），按 Normalize 计成员数。</summary>
    public static List<StageTarget> DragTargets(ProjectData? p)
    {
        var list = new List<StageTarget>();
        if (p == null) return list;
        list.AddRange(Targets(p, "group"));
        foreach (var g in BoundGroups.Names(p))
        {
            var n = p.Constraints.Count(c => BoundGroups.Normalize(c.Group) == g);
            list.Add(new StageTarget("constraint", null, g, Loc.Get("Stage.Target.BoundGroup", BoundGroups.DisplayName(g), n)));
        }
        foreach (var g in global::Geo2D.App.Services.LoadGroups.Names(p))
        {
            var n = p.Loads.Count(l => l.Type != "gravity" && global::Geo2D.App.Services.LoadGroups.Normalize(l.Group) == g);
            list.Add(new StageTarget("load", null, g,
                Loc.Get("Stage.Target.LoadGroup", global::Geo2D.App.Services.LoadGroups.DisplayName(g), n)));
        }
        return list;
    }

    /// <summary>主视口所选线上的结构构件。</summary>
    public static IEnumerable<StructMember> MembersOnEdges(ProjectData p, IEnumerable<long> edges)
    {
        var set = edges.ToHashSet();
        return p.StructMembers.Where(m => GeometryService.ParseEdges(m.EdgesJson).Concat(GeometryService.ParseEdges(m.BondEdgesJson)).Any(e => set.Contains(Math.Abs(e))));
    }
}

public sealed record StageTarget(string Kind, long? Id, string Name, string Display)
{
    public override string ToString() => Display;
}
