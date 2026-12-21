using System.IO;
using System.Text.Json;

namespace Geo2D.App.Post;

/// <summary>积分点结果：坐标、应力（拉为正，Pa）、归一化屈服函数（摩尔-库仑或硬化土；null = 弹性或已移除的本构）。</summary>
public readonly record struct GaussPoint(double X, double Y, double Sxx, double Syy, double Txy, double? Yield)
{
    public bool Yielded => Yield is double f && f >= -1e-3;
}

/// <summary>结构单元端点与端力（localForce：梁 [N1,V1,M1,N2,V2,M2]，桁架 [N1,N2]）。</summary>
public sealed record MemberElement(long Tag, long I, long J, double Xi, double Yi, double Xj, double Yj, double[] Local, double[] Basic, bool Bond)
{
    public double Length => Math.Sqrt((Xj - Xi) * (Xj - Xi) + (Yj - Yi) * (Yj - Yi));
    /// <summary>内力（梁符号：N 拉为正，弯矩 M 与剪力 V 取 i/j 端截面内力）。</summary>
    public (double N, double V, double M) AtI => Local.Length >= 6 ? (-Local[0], Local[1], -Local[2]) : (Basic.Length > 0 ? Basic[0] : (Local.Length > 0 ? -Local[0] : 0), 0, 0);
    public (double N, double V, double M) AtJ => Local.Length >= 6 ? (Local[3], -Local[4], Local[5]) : (Basic.Length > 0 ? Basic[0] : (Local.Length > 1 ? Local[1] : 0), 0, 0);
}

public sealed record MemberResult(long Id, string Name, string Type, string Element, List<MemberElement> Elements)
{
    public bool IsBeam => Element == "beam";
}

/// <summary>
/// 一个接触对的节点力。FnN/FtN 为牛顿，已含厚度和影响长度。
/// GapM 为 OpenSees 间隙：侵入为正。界面张开为正，显示时取相反数。
/// </summary>
public sealed record ContactSample(
    int Tag, double X, double Y, double Nx, double Ny, double Tx, double Ty,
    double FnN, double FtN, double GapM, double Thickness, double Trib);

public sealed class PostTarget
{
    public string Name { get; init; } = "";
    public Dictionary<long, (double Ux, double Uy)> Disp { get; } = new();
    public Dictionary<long, List<GaussPoint>> Gauss { get; } = new();
    public List<MemberResult> Members { get; } = new();
    /// <summary>零厚度接触样本。力为节点力（N），间隙侵入为正。</summary>
    public List<ContactSample> Contacts { get; } = new();
    /// <summary>施工阶段：本阶段未激活（已开挖 / 尚未回填）的单元，后处理不显示。</summary>
    public HashSet<long> Inactive { get; } = new();
    /// <summary>稳态渗流：节点总水头 h (m)。非空则本结果为渗流场。</summary>
    public Dictionary<long, double> Head { get; } = new();
    /// <summary>稳态渗流：节点孔压 u (Pa，压为正)。</summary>
    public Dictionary<long, double> PoreSeep { get; } = new();
    /// <summary>稳态渗流：节点压力水头 hp = max(0, h−y) (m)。</summary>
    public Dictionary<long, double> PressureHead { get; } = new();
    /// <summary>稳态渗流：单元水力梯度 (ix, iy)。</summary>
    public Dictionary<long, (double Ix, double Iy)> Grad { get; } = new();
    /// <summary>稳态渗流：单元 Darcy 流速 (vx, vy) m/s，v = −k∇h。</summary>
    public Dictionary<long, (double Vx, double Vy)> Velocity { get; } = new();
    public bool IsSeepage => Head.Count > 0;
    /// <summary>施工阶段：本阶段各区域水头（分区水位 / 测压线，存档 10.7）；空 = 用区域静态水位。</summary>
    public Dictionary<long, Geo2D.App.Services.RegionWater> Water { get; } = new();
}

/// <summary>施工阶段条目（post.json stages）。</summary>
public sealed record StageInfo(int Index, int Seq, string Name, string Target)
{
    public override string ToString() => $"{Index}  {Name}";
}

/// <summary>构件阶段历史：轴力范围、|M|max、顶端位移、最大水平位移（m、N/m、N·m/m）。</summary>
public sealed record MemberHistory(string Name, string Type, double NMin, double NMax, double MAbsMax, double? HeadUx, double? HeadUy, double? MaxUx);

public sealed class StageHistory
{
    public int Index { get; init; }
    public int Seq { get; init; }
    public string Name { get; init; } = "";
    public double MaxDisp { get; init; }
    public int NActive { get; init; }
    public Dictionary<long, (double Ux, double Uy)> Points { get; } = new();
    public Dictionary<long, MemberHistory> Members { get; } = new();
}

/// <summary>results/post.json（脚本输出）的只读模型。</summary>
public sealed class PostData
{
    public string Main { get; private set; } = "";
    public Dictionary<long, (double X, double Y)> Nodes { get; } = new();
    /// <summary>全部单元（施工阶段含各阶段未激活单元）。</summary>
    public List<(long Tag, long[] Conn, long Region)> AllCells { get; } = new();
    /// <summary>当前结果的激活单元（SetTarget 过滤；非阶段结果 = AllCells）。所有后处理绘图/查询/导出遍历此表。</summary>
    public List<(long Tag, long[] Conn, long Region)> Cells { get; private set; } = new();
    public List<StageInfo> Stages { get; } = new();
    public List<StageHistory> History { get; } = new();
    public string InitMethod { get; private set; } = "";
    public bool IsStaged => Stages.Count > 0;

    /// <summary>切换当前结果：按该结果的未激活单元过滤 Cells。</summary>
    public void SetTarget(string target)
    {
        var tt = Targets.TryGetValue(target, out var t) ? t : null;
        var ina = tt?.Inactive;
        Cells = ina is { Count: > 0 } ? AllCells.Where(c => !ina.Contains(c.Tag)).ToList() : AllCells;
        CurrentWater = tt?.Water is { Count: > 0 } w ? w : null;
    }

    /// <summary>当前结果的分区水头（SetTarget 设置；null = 区域静态水位）。</summary>
    public Dictionary<long, Geo2D.App.Services.RegionWater>? CurrentWater { get; private set; }

    /// <summary>区域 region 在 x 处的水头（当前阶段分区水位优先）。</summary>
    public double? HeadAt(long region, double x) =>
        CurrentWater != null ? (CurrentWater.TryGetValue(region, out var w) ? w.HeadAt(x) : null)
            : WaterTable.TryGetValue(region, out var s) ? s : null;

    public StageInfo? StageOf(string target) => Stages.FirstOrDefault(s => s.Target == target);
    public Dictionary<long, double?> WaterTable { get; } = new();
    public double GammaW { get; private set; } = 9810;
    public Dictionary<string, PostTarget> Targets { get; } = new();
    public string SourcePath { get; private set; } = "";
    public bool HasWater => WaterTable.Values.Any(v => v != null) || Targets.Values.Any(t => t.Water.Values.Any(w => !w.IsDry));
    /// <summary>单独稳态渗流结果（main=seepage 或目标含 head 场）。</summary>
    public bool IsSeepage => string.Equals(Main, "seepage", StringComparison.OrdinalIgnoreCase)
        || Targets.Values.Any(t => t.IsSeepage);

    public static PostData Load(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var r = doc.RootElement;
        var d = new PostData { SourcePath = path, Main = r.GetProperty("main").GetString() ?? "" };
        foreach (var n in r.GetProperty("nodes").EnumerateObject())
            d.Nodes[long.Parse(n.Name)] = (n.Value[0].GetDouble(), n.Value[1].GetDouble());
        foreach (var c in r.GetProperty("cells").EnumerateArray())
            d.AllCells.Add((c[0].GetInt64(), c[1].EnumerateArray().Select(x => x.GetInt64()).ToArray(), c[2].GetInt64()));
        d.Cells = d.AllCells;
        foreach (var w in r.GetProperty("water").EnumerateObject())
            d.WaterTable[long.Parse(w.Name)] = w.Value.ValueKind == JsonValueKind.Number ? w.Value.GetDouble() : null;
        if (r.TryGetProperty("gamma_w", out var gw)) d.GammaW = gw.GetDouble();
        foreach (var t in r.GetProperty("targets").EnumerateObject())
        {
            var pt = new PostTarget { Name = t.Name };
            foreach (var n in t.Value.GetProperty("disp").EnumerateObject())
                pt.Disp[long.Parse(n.Name)] = (n.Value[0].GetDouble(), n.Value[1].GetDouble());
            foreach (var e in t.Value.GetProperty("gp").EnumerateObject())
            {
                var eid = long.Parse(e.Name);
                if (e.Value.ValueKind == JsonValueKind.Array)
                {
                    pt.Gauss[eid] = e.Value.EnumerateArray().Select(g => new GaussPoint(g[0].GetDouble(), g[1].GetDouble(), g[2].GetDouble(),
                        g[3].GetDouble(), g[4].GetDouble(), g[5].ValueKind == JsonValueKind.Number ? g[5].GetDouble() : null)).ToList();
                }
                else if (e.Value.ValueKind == JsonValueKind.Object)
                {
                    // 兼容旧 csharp-tcl：{sxx,syy,sxy} → 形心单积分点（写端已改为数组格式）
                    var sxx = e.Value.TryGetProperty("sxx", out var sx) ? sx.GetDouble() : 0;
                    var syy = e.Value.TryGetProperty("syy", out var sy) ? sy.GetDouble() : 0;
                    var sxy = e.Value.TryGetProperty("sxy", out var sxyEl) ? sxyEl.GetDouble()
                        : (e.Value.TryGetProperty("txy", out var txyEl) ? txyEl.GetDouble() : 0);
                    double cx = 0, cy = 0;
                    var cell = d.AllCells.FirstOrDefault(c => c.Tag == eid);
                    if (cell.Conn is { Length: > 0 } conn)
                    {
                        foreach (var nid in conn)
                            if (d.Nodes.TryGetValue(nid, out var xy)) { cx += xy.X; cy += xy.Y; }
                        cx /= conn.Length; cy /= conn.Length;
                    }
                    pt.Gauss[eid] = new List<GaussPoint> { new(cx, cy, sxx, syy, sxy, null) };
                }
                else
                    throw new InvalidOperationException(
                        $"post.json targets.{t.Name}.gp[{e.Name}] 应为积分点数组，实际为 {e.Value.ValueKind}");
            }
            if (t.Value.TryGetProperty("structs", out var ss))
                foreach (var s in ss.EnumerateArray())
                {
                    var els = new List<MemberElement>();
                    if (s.TryGetProperty("post_elements", out var pe))
                        foreach (var e in pe.EnumerateArray())
                            els.Add(new MemberElement(e.GetProperty("tag").GetInt64(), e.GetProperty("i").GetInt64(), e.GetProperty("j").GetInt64(),
                                e.GetProperty("xi").GetDouble(), e.GetProperty("yi").GetDouble(), e.GetProperty("xj").GetDouble(), e.GetProperty("yj").GetDouble(),
                                e.GetProperty("local").EnumerateArray().Select(x => x.GetDouble()).ToArray(),
                                e.GetProperty("basic").EnumerateArray().Select(x => x.GetDouble()).ToArray(), e.GetProperty("bond").GetBoolean()));
                    pt.Members.Add(new MemberResult(s.GetProperty("id").GetInt64(), s.GetProperty("name").GetString() ?? "",
                        s.GetProperty("type").GetString() ?? "", s.GetProperty("element").GetString() ?? "", els));
                }
            if (t.Value.TryGetProperty("contacts", out var cts) && cts.ValueKind == JsonValueKind.Array)
                foreach (var c in cts.EnumerateArray())
                    pt.Contacts.Add(new ContactSample(
                        c.GetProperty("tag").GetInt32(),
                        c.GetProperty("x").GetDouble(), c.GetProperty("y").GetDouble(),
                        c.GetProperty("nx").GetDouble(), c.GetProperty("ny").GetDouble(),
                        c.GetProperty("tx").GetDouble(), c.GetProperty("ty").GetDouble(),
                        c.GetProperty("fn_n").GetDouble(), c.GetProperty("ft_n").GetDouble(),
                        c.GetProperty("gap_m").GetDouble(),
                        c.TryGetProperty("thickness", out var th) ? th.GetDouble() : 1,
                        c.TryGetProperty("trib", out var tb) ? tb.GetDouble() : 0));
            if (t.Value.TryGetProperty("inactive", out var ina))
                foreach (var x in ina.EnumerateArray()) pt.Inactive.Add(x.GetInt64());
            if (t.Value.TryGetProperty("head", out var hd) && hd.ValueKind == JsonValueKind.Object)
                foreach (var n in hd.EnumerateObject()) pt.Head[long.Parse(n.Name)] = n.Value.GetDouble();
            if (t.Value.TryGetProperty("pore", out var pr) && pr.ValueKind == JsonValueKind.Object)
                foreach (var n in pr.EnumerateObject()) pt.PoreSeep[long.Parse(n.Name)] = n.Value.GetDouble();
            if (t.Value.TryGetProperty("pressure_head", out var ph) && ph.ValueKind == JsonValueKind.Object)
                foreach (var n in ph.EnumerateObject()) pt.PressureHead[long.Parse(n.Name)] = n.Value.GetDouble();
            else if (pt.Head.Count > 0)
                foreach (var (nid, h) in pt.Head)
                    if (d.Nodes.TryGetValue(nid, out var xy)) pt.PressureHead[nid] = Math.Max(0, h - xy.Y);
            if (t.Value.TryGetProperty("grad", out var gd) && gd.ValueKind == JsonValueKind.Object)
                foreach (var e in gd.EnumerateObject())
                    pt.Grad[long.Parse(e.Name)] = (e.Value[0].GetDouble(), e.Value[1].GetDouble());
            if (t.Value.TryGetProperty("velocity", out var vv) && vv.ValueKind == JsonValueKind.Object)
                foreach (var e in vv.EnumerateObject())
                    pt.Velocity[long.Parse(e.Name)] = (e.Value[0].GetDouble(), e.Value[1].GetDouble());

            if (t.Value.TryGetProperty("water", out var tw) && tw.ValueKind == JsonValueKind.Object)
                foreach (var w in tw.EnumerateObject())
                {
                    double? lv = w.Value.TryGetProperty("level", out var l) && l.ValueKind == JsonValueKind.Number ? l.GetDouble() : null;
                    List<(double, double)>? line = null;
                    if (w.Value.TryGetProperty("line", out var ln) && ln.ValueKind == JsonValueKind.Array)
                        line = ln.EnumerateArray().Select(p => (p[0].GetDouble(), p[1].GetDouble())).ToList();
                    pt.Water[long.Parse(w.Name)] = new Geo2D.App.Services.RegionWater(lv, line is { Count: >= 2 } ? line : null);
                }
            d.Targets[t.Name] = pt;
        }
        if (r.TryGetProperty("init_method", out var im) && im.ValueKind == JsonValueKind.String) d.InitMethod = im.GetString() ?? "";
        if (r.TryGetProperty("stages", out var st))
            foreach (var s in st.EnumerateArray())
                d.Stages.Add(new StageInfo(s.GetProperty("index").GetInt32(), s.GetProperty("seq").GetInt32(), s.GetProperty("name").GetString() ?? "", s.GetProperty("target").GetString() ?? ""));
        if (r.TryGetProperty("history", out var hi))
            foreach (var h in hi.EnumerateArray())
            {
                var sh = new StageHistory
                {
                    Index = h.GetProperty("index").GetInt32(), Seq = h.GetProperty("seq").GetInt32(), Name = h.GetProperty("name").GetString() ?? "",
                    MaxDisp = h.GetProperty("max_disp").GetDouble(), NActive = h.GetProperty("n_active").GetInt32()
                };
                foreach (var p in h.GetProperty("points").EnumerateObject())
                    sh.Points[long.Parse(p.Name)] = (p.Value[0].GetDouble(), p.Value[1].GetDouble());
                static double? Opt(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
                foreach (var m in h.GetProperty("members").EnumerateObject())
                    sh.Members[long.Parse(m.Name)] = new MemberHistory(m.Value.GetProperty("name").GetString() ?? "", m.Value.GetProperty("type").GetString() ?? "",
                        m.Value.GetProperty("N_min").GetDouble(), m.Value.GetProperty("N_max").GetDouble(), m.Value.GetProperty("M_absmax").GetDouble(),
                        Opt(m.Value, "head_ux"), Opt(m.Value, "head_uy"), Opt(m.Value, "max_ux"));
                d.History.Add(sh);
            }
        return d;
    }
}
