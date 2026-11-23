using System.Text.Json;
using Geo2D.App.Geometry;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>每延米等效截面（平面应变，厚度 1 m）。Element：beam | truss | spring。Prestress：N/m，拉为正。</summary>
public readonly record struct EquivSection(string Element, double E, double A, double I, double K, double Prestress, bool Shared, double? Nu = null, double? Rho = null);

/// <summary>
/// 析取结构单元（GTS 第⑤步，纯数据、无 UI）。
/// 支护桩/地连墙/一般梁 → 等效梁 elasticBeamColumn（与土共节点：线须为面内嵌入线或面边界）；
/// 内支撑 → 桁架或弹簧（只连端点），按水平间距折算，预加力；
/// 锚杆 → 自由段桁架（仅端点，不与土共节点）+ 锚固段桁架（嵌入线，与土共节点），预应力加在自由段。
/// 折算（s = 水平间距）：桩 A=πD²/4/s、I=πD⁴/64/s；墙 A=t、I=t³/12；梁 A/s、I/s；支撑/锚杆 A/s、k/s、预加力 P/s。
/// </summary>
public static class StructService
{
    public static readonly string[] Types = { "pile", "wall", "strut", "anchor", "beam" };
    public static readonly string[] Fixities = { "free", "pin", "fixed" };

    public static string TypeLabel(string t) => t switch
    {
        "pile" => Loc.Get("Struct.Type.Pile"),
        "wall" => Loc.Get("Struct.Type.Wall"),
        "strut" => Loc.Get("Struct.Type.Strut"),
        "anchor" => Loc.Get("Struct.Type.Anchor"),
        "beam" => Loc.Get("Struct.Type.Beam"),
        _ => t
    };

    public static EquivSection Equivalent(StructTemplate t) => Equivalent(t, null, null);

    /// <summary>有截面/材料时：E、ν、重度取材料；桩/墙/管的 A、I 已是每延米；矩形和面积再除模板间距。无截面时走原模板字段。</summary>
    public static EquivSection Equivalent(ProjectData p, StructTemplate t)
    {
        StructSection? sec = t.SectionId is long sid ? p.Sections.FirstOrDefault(s => s.Id == sid) : null;
        MaterialModel? mat = t.MaterialId is long mid ? p.Materials.FirstOrDefault(m => m.Id == mid) : null;
        return Equivalent(t, sec, mat);
    }

    public static EquivSection Equivalent(StructTemplate t, StructSection? section, MaterialModel? material)
    {
        if (section == null)
        {
            var legacy = EquivalentLegacy(t);
            if (material == null) return legacy;
            return legacy with { E = material.E ?? legacy.E, Nu = material.Nu, Rho = material.Rho };
        }
        var s = t.Spacing > 0 ? t.Spacing : 1.0;
        double pre = (t.Prestress ?? 0) / s;
        double E = material?.E ?? t.E;
        if (t.Type == "strut" && t.Element == "spring")
            return new("spring", E, 1.0, 0, (t.K ?? throw new ArgumentException(Loc.Get("Struct.Err.NeedK", t.Name))) / s, -pre, false, material?.Nu, material?.Rho);
        bool per = section.PerMeter || section.Type is SectionLibrary.Pile or SectionLibrary.Wall or SectionLibrary.Pipe;
        double A = per ? section.A : section.A / s;
        double I = per ? section.I : section.I / s;
        return t.Type switch
        {
            "pile" or "wall" => new("beam", E, A, I, 0, 0, true, material?.Nu, material?.Rho),
            // 梁预应力：模板正值=拉力（N/根），这里已除间距，单位 N/m。桩/墙不带预应力。
            "beam" => new("beam", E, A, I, 0, pre, true, material?.Nu, material?.Rho),
            "strut" => new(t.Element == "truss_c" ? "truss_c" : "truss", E, A, 0, 0, -pre, false, material?.Nu, material?.Rho),
            "anchor" => new("truss", E, A, 0, 0, pre, false, material?.Nu, material?.Rho),
            _ => throw new ArgumentException(Loc.Get("Struct.Err.UnknownType", t.Type))
        };
    }

    /// <summary>
    /// 无截面库时按模板几何折算。墙缺 T 但 A&gt;0 时，按矩形墙每延米把 A 当作厚度（兼容只写 A/I 的旧 params）。
    /// </summary>
    private static EquivSection EquivalentLegacy(StructTemplate t)
    {
        var s = t.Spacing > 0 ? t.Spacing : 1.0;
        double pre = (t.Prestress ?? 0) / s;
        switch (t.Type)
        {
            case "pile":
            {
                var d = t.D ?? throw new ArgumentException(Loc.Get("Struct.Err.NeedD", t.Name));
                return new("beam", t.E, Math.PI * d * d / 4 / s, Math.PI * Math.Pow(d, 4) / 64 / s, 0, 0, true);
            }
            case "wall":
            {
                if (t.T is double givenT && givenT > 0)
                    return new("beam", t.E, givenT, givenT * givenT * givenT / 12.0, 0, 0, true);
                if (t.A is double givenA && givenA > 0)
                {
                    var inertia = t.I is double givenI && givenI > 0
                        ? givenI
                        : givenA * givenA * givenA / 12.0;
                    return new("beam", t.E, givenA, inertia, 0, 0, true);
                }
                throw new ArgumentException(Loc.Get("Struct.Err.NeedT", t.Name));
            }
            case "beam":
                return new("beam", t.E, (t.A ?? throw new ArgumentException(Loc.Get("Struct.Err.NeedA", t.Name))) / s,
                    (t.I ?? throw new ArgumentException(Loc.Get("Struct.Err.NeedI", t.Name))) / s, 0, pre, true);
            case "strut":
                if (t.Element == "spring")
                    return new("spring", t.E, 1.0, 0, (t.K ?? throw new ArgumentException(Loc.Get("Struct.Err.NeedK", t.Name))) / s, -pre, false);
                return new(t.Element == "truss_c" ? "truss_c" : "truss", t.E, (t.A ?? throw new ArgumentException(Loc.Get("Struct.Err.NeedA", t.Name))) / s, 0, 0, -pre, false); // 预加力 = 压；truss_c 仅受压
            case "anchor":
                return new("truss", t.E, (t.A ?? throw new ArgumentException(Loc.Get("Struct.Err.NeedA", t.Name))) / s, 0, 0, pre, false);  // 预应力 = 拉
            default: throw new ArgumentException(Loc.Get("Struct.Err.UnknownType", t.Type));
        }
    }

    /// <summary>缺省模板（新工程/旧工程首次使用时补齐）。</summary>
    public static void EnsureTemplates(ProjectData p)
    {
        void Add(StructTemplate t) { if (!p.StructTemplates.Any(x => x.Name == t.Name)) { t.Id = GeometryService.NextId(p.StructTemplates.Select(x => x.Id)); p.StructTemplates.Add(t); } }
        Add(new StructTemplate { Name = Loc.Get("Struct.Tpl.Pile"), Type = "pile", E = 30e9, D = 0.8, Spacing = 1.2 });
        Add(new StructTemplate { Name = Loc.Get("Struct.Tpl.Wall"), Type = "wall", E = 30e9, T = 0.8 });
        Add(new StructTemplate { Name = Loc.Get("Struct.Tpl.Strut"), Type = "strut", E = 206e9, A = 0.0298, Spacing = 6, Prestress = 300e3, Element = "truss" });
        Add(new StructTemplate { Name = Loc.Get("Struct.Tpl.Anchor"), Type = "anchor", E = 195e9, A = 5.6e-4, Spacing = 1.5, Prestress = 200e3, FreeLength = 5 });
        SectionLibrary.Adopt(p);
    }

    public static List<long> Edges(string json) => GeometryService.ParseEdges(json).Select(Math.Abs).ToList();

    /// <summary>
    /// 由所选几何线析取构件（可撤销由调用方 Checkpoint）。梁类/锚固段：面内的独立线自动嵌入（跨面在面边界处打断）。
    /// 锚杆：每条线一根，自线起点（锚头）量取自由段长度打断，后段为锚固段。返回新构件。
    /// </summary>
    public static List<StructMember> ExtractFromLines(ProjectData p, LineEditService lines, IEnumerable<long> edgeIds, long templateId,
        string? group = null, string fixStart = "free", string fixEnd = "free")
    {
        var t = p.StructTemplates.FirstOrDefault(x => x.Id == templateId) ?? throw new ArgumentException(Loc.Get("Struct.Err.NoTemplate", templateId));
        var eq = Equivalent(p, t);
        var ids = edgeIds.Distinct().Where(id => p.Edges.Any(e => e.Id == id)).ToList();
        if (ids.Count == 0) throw new InvalidOperationException(Loc.Get("Struct.Err.NeedLines"));
        if (!Fixities.Contains(fixStart) || !Fixities.Contains(fixEnd)) throw new ArgumentException(Loc.Get("Struct.Err.Fixity"));
        var res = new List<StructMember>();
        string Name() => $"{TypeLabel(t.Type)}{p.StructMembers.Count(m => p.StructTemplates.FirstOrDefault(x => x.Id == m.TemplateId)?.Type == t.Type) + res.Count + 1}";
        StructMember New(List<long> main, List<long> bond) => new()
        {
            Id = GeometryService.NextId(p.StructMembers.Select(m => m.Id).Concat(res.Select(m => m.Id))), Name = Name(), TemplateId = t.Id,
            Group = string.IsNullOrWhiteSpace(group) ? TypeLabel(t.Type) : group.Trim(),
            EdgesJson = JsonSerializer.Serialize(main), BondEdgesJson = JsonSerializer.Serialize(bond), FixStart = fixStart, FixEnd = fixEnd
        };
        if (t.Type == "anchor")
        {
            foreach (var id in ids)
            {
                var c = LineEditService.Curves(p)[id];
                var lf = t.FreeLength ?? 0;
                List<long> free = new() { id }, bond = new();
                if (lf > 1e-9 && lf < c.Length - 1e-9)
                {
                    var parts = lines.BreakAt(p, id, c.At(lf / c.Length)) ?? new List<long> { id };
                    free = new() { parts[0] }; bond = parts.Skip(1).ToList();
                }
                else if (lf <= 1e-9) { free = new(); bond = new() { id }; }
                bond = EmbedKeep(p, lines, bond);
                res.Add(New(free, bond));
            }
        }
        else if (eq.Shared)
            res.Add(New(EmbedKeep(p, lines, ids), new()));
        else
            res.AddRange(ids.Select(id => New(new() { id }, new())));
        p.StructMembers.AddRange(res);
        return res;
    }

    /// <summary>由网格节点链（折线坐标）析取梁类构件（脚本沿折线取网格节点）。</summary>
    public static StructMember ExtractFromChain(ProjectData p, IReadOnlyList<V2> chain, long templateId, string? group = null,
        string fixStart = "free", string fixEnd = "free")
    {
        var t = p.StructTemplates.FirstOrDefault(x => x.Id == templateId) ?? throw new ArgumentException(Loc.Get("Struct.Err.NoTemplate", templateId));
        if (chain.Count < 2) throw new ArgumentException(Loc.Get("Struct.Err.ChainShort"));
        var m = new StructMember
        {
            Id = GeometryService.NextId(p.StructMembers.Select(x => x.Id)), Name = Loc.Get("Struct.ChainName", TypeLabel(t.Type), p.StructMembers.Count + 1), TemplateId = t.Id,
            Group = string.IsNullOrWhiteSpace(group) ? TypeLabel(t.Type) : group.Trim(),
            ChainJson = JsonSerializer.Serialize(chain.Select(v => new[] { v.X, v.Y })), FixStart = fixStart, FixEnd = fixEnd
        };
        p.StructMembers.Add(m);
        return m;
    }

    /// <summary>需要与土共节点的线：面内独立线 → 嵌入（跨面打断）；返回打断后覆盖原线的全部边。</summary>
    private static List<long> EmbedKeep(ProjectData p, LineEditService lines, List<long> ids)
    {
        if (ids.Count == 0) return ids;
        var orig = ids.Select(id => LineEditService.Curves(p)[id]).ToList();
        var loopEdges = p.Loops.SelectMany(l => GeometryService.ParseEdges(l.EdgesJson)).Select(Math.Abs).ToHashSet();
        var toEmbed = ids.Where(id => !loopEdges.Contains(id) && !p.EmbeddedLines.Any(x => x.EdgeId == id)).ToList();
        if (toEmbed.Count > 0) MeshControlService.Embed(p, toEmbed, lines);
        var cs = LineEditService.Curves(p);
        // 打断后按原线方向排序
        var res = new List<long>();
        foreach (var oc in orig)
            res.AddRange(cs.Where(kv => oc.Project(kv.Value.Mid).Dist < 1e-7 * Math.Max(1, oc.Length) && oc.Project(kv.Value.A).Dist < 1e-7 * Math.Max(1, oc.Length)
                                       && oc.Project(kv.Value.B).Dist < 1e-7 * Math.Max(1, oc.Length))
                .OrderBy(kv => oc.Project(kv.Value.Mid).T).Select(kv => kv.Key).Where(k => !res.Contains(k)));
        return res;
    }

    public static int Delete(ProjectData p, IEnumerable<long> memberIds)
    {
        var s = memberIds.ToHashSet();
        return p.StructMembers.RemoveAll(m => s.Contains(m.Id));
    }

    /// <summary>所选线所属的构件。</summary>
    public static List<long> MembersOfEdges(ProjectData p, IEnumerable<long> edgeIds)
    {
        var s = edgeIds.ToHashSet();
        return p.StructMembers.Where(m => Edges(m.EdgesJson).Concat(Edges(m.BondEdgesJson)).Any(s.Contains)).Select(m => m.Id).ToList();
    }

    /// <summary>
    /// 剖分后构件的单元数（与生成脚本一致）：梁类/锚固段在参与剖分的边上 = 网格线段数（geo_mesh_map 节点数-1），
    /// 未剖分的独立线：梁按播种/全局 lc 分段；桁架/弹簧/锚杆自由段每条线 1 个单元。
    /// </summary>
    public static (int Main, int Bond) ElementCount(ProjectData p, StructMember m, double lcGlobal)
    {
        var t = p.StructTemplates.FirstOrDefault(x => x.Id == m.TemplateId);
        if (t == null) return (0, 0);
        var meshed = LineEditService.LoopEdgeIdsNoMembers(p);
        int Seg(long eid)
        {
            var e = p.Edges.FirstOrDefault(x => x.Id == eid);
            if (e == null) return 0;
            var mm = p.MeshMap.FirstOrDefault(x => x.Dim == 1 && x.GeoId == eid);
            if (meshed.Contains(eid) && mm != null) return Math.Max(1, mm.NodeCount - 1);
            var L = LineEditService.CurveOf(p, e)?.Length ?? 0;
            return MeshControlService.ExpectedSegments(e, L) ?? Math.Max(1, (int)Math.Ceiling(L / lcGlobal - 1e-9));
        }
        var main = Edges(m.EdgesJson);
        var bond = Edges(m.BondEdgesJson).Sum(Seg);
        return Equivalent(p, t).Element == "beam" ? (main.Sum(Seg), bond) : (main.Count, bond);
    }

    public static List<(string Name, List<StructMember> Members)> Groups(ProjectData p) =>
        p.StructMembers.GroupBy(m => m.Group ?? "-").OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => (g.Key, g.ToList())).ToList();
}
