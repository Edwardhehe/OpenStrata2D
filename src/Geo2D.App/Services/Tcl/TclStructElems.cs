using System.Globalization;
using System.Text;
using System.Text.Json;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 结构单元 Tcl 片段（对齐 Scripts/tcl_mech/struct_elems.py / model_template.build_structs）。
/// 梁（bonded）= 连续梁坐在随土移动的平动支座上，不是逐节点铰接：
/// <list type="bullet">
/// <item>土 ndf=2；孪生 STRUCT_NODE_BASE+n 为 ndf=3（ux,uy,θ）。</item>
/// <item>相邻 <c>elasticBeamColumn</c> 共用同一孪生节点 → θ 连续、弯矩可传递；不写 <c>-release</c>。</item>
/// <item><c>equalDOF soil twin 1 2</c> 只强制平动（支座位移=土位移）；θ 由梁 EI 自己解，土不给集中力矩。
/// Penalty 不记初位移：开挖后才建梁时须先 <c>setNodeDisp twin … -commit</c> 把土体当前平动写到孪生，否则罚残差把已有沉降当间隙，梁内力一直是 0。</item>
/// <item>FixStart/FixEnd 默认 free：端头 M=0。仅用户选 fixed 才 <c>fix twin 0 0 1</c>；中间节点从不锁 θ。</item>
/// </list>
/// 桁架/支撑：与土共节点 + Truss；锚杆：自由段首尾一根 Truss + 锚固段逐段 Truss。
/// 支撑 Element=spring：等效 Truss，A=1、E=k·L。预应力：自由段 InitStressMaterial(σ0=P/A)。
/// p-y：土壤—bridge(ndf2)—孪生梁，zeroLength + equalDOF(bridge,twin,1 2)。
/// 独立 GEN：端点未落网格时 GEN_NODE_BASE+k（梁 ndf3、桁架 ndf2）。
/// </summary>
public static class TclStructElems
{
    public const int StructNodeBase = 10_000_000;
    public const int GenNodeBase = 20_000_000;
    public const int StructEleBase = 10_000_000;
    /// <summary>p-y bridge 节点基址（ndf2），对齐 struct_elems.PY_BRIDGE_NODE_BASE。</summary>
    public const int PyBridgeNodeBase = 70_000_000;

    /// <summary>
    /// 结构力学节点坐标：土体节点、孪生（STRUCT_NODE_BASE+n）、GEN、p-y bridge 都落到几何点。
    /// </summary>
    public static (double X, double Y) NodeXy(
        int tag,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        Plan plan)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(plan);
        if (points.TryGetValue(tag, out var p)) return p;
        // 接触中介点必须先于 p-y（70_000_000）判断，否则 40_000_000 段会被当成 p-y 再减错。
        if (ContactIds.IsBridgeNode(tag))
        {
            var soil = tag - ContactIds.BridgeBase;
            if (points.TryGetValue(soil, out p)) return p;
        }
        if (tag >= PyBridgeNodeBase)
        {
            var soil = tag - PyBridgeNodeBase;
            if (points.TryGetValue(soil, out p)) return p;
        }
        else if (tag >= GenNodeBase)
        {
            if (plan.Gen.TryGetValue(tag, out var g)) return (g.X, g.Y);
        }
        else if (tag >= StructNodeBase)
        {
            var soil = tag - StructNodeBase;
            if (points.TryGetValue(soil, out p)) return p;
        }
        return (0, 0);
    }

    public sealed class Plan
    {
        public Dictionary<int, int> Twins { get; } = new(); // soil -> twin
        /// <summary>独立 GEN 节点：tag -> (x,y,ndf)；ndf≥3 梁、ndf=2 桁架/锚杆。</summary>
        public Dictionary<int, (double X, double Y, int Ndf)> Gen { get; } = new();
        /// <summary>p-y 弹簧刚度（N/m）：soil -> kn；键存在即该孪生走 spring 界面而非 equalDOF(soil,twin)。</summary>
        public Dictionary<int, double> PyK { get; } = new();
        /// <summary>接触墙的土节点。这些节点不在这里 equalDOF 到孪生，交给 ContactLife。</summary>
        public HashSet<int> ContactSoils { get; } = new();
        /// <summary>接触墙的节点链（原土节点，沿构件方向）。</summary>
        public List<ContactChain> ContactChains { get; } = new();
        public List<(int Tag, int I, int J, double A, double E, double Izz)> Beams { get; } = new();
        public List<(int Tag, int I, int J, double A, double E, string MatKind, double Prestress)> Trusses { get; } = new();
        public HashSet<int> RotFix { get; } = new(); // twin or gen node tags
        public HashSet<int> Pins { get; } = new(); // soil node ids (ndf2) or gen tags
        public List<MemberRec> Members { get; } = new();
        /// <summary>几何点 Id → 梁力学节点（孪生/GEN）；集中力矩 point_moment 用。</summary>
        public Dictionary<long, int> PtBeam { get; } = new();
        public bool HasMembers => Members.Count > 0;
        public bool HasTwins => Twins.Count > 0;
        public bool HasGen => Gen.Count > 0;
        public bool HasPy => PyK.Count > 0;
    }

    /// <summary>一条接触梁沿网格的原土节点链，以及分布刚度（N/m³）。</summary>
    public sealed class ContactChain
    {
        public long MemberId { get; init; }
        public string Name { get; init; } = "";
        public double Mu { get; init; }
        public double Kn { get; init; }
        public double Kt { get; init; }
        public bool IgnoreFriction { get; init; }
        public List<int> Soils { get; init; } = new();
    }

    public sealed class MemberRec
    {
        public long Id { get; init; }
        public string Name { get; init; } = "";
        public string Element { get; init; } = "beam";
        /// <summary>自由段/梁/支撑单元 tag。</summary>
        public List<int> ElementTags { get; } = new();
        /// <summary>锚杆锚固段单元 tag（与土共节点分段 Truss）。</summary>
        public List<int> BondElementTags { get; } = new();
        public List<int> Nodes { get; } = new();
        /// <summary>本构件用到的梁孪生节点。</summary>
        public List<int> TwinNodes { get; } = new();
        /// <summary>本构件 p-y 弹簧单元 tag。</summary>
        public List<int> PyEleTags { get; } = new();
        /// <summary>本构件 p-y 桥接节点。</summary>
        public List<int> PyBridgeNodes { get; } = new();
        /// <summary>本构件独立 GEN 节点。</summary>
        public List<int> GenNodes { get; } = new();
        /// <summary>本构件锁转角的节点。</summary>
        public List<int> RotFixNodes { get; } = new();
        /// <summary>本构件铰接节点。</summary>
        public List<int> PinNodes { get; } = new();
    }

    /// <summary>
    /// 是否为本步 C# Tcl 可承载的结构：梁/桁架/仅受压桁架/支撑弹簧（Element=spring），锚杆（可含预应力），以及梁 p-y（Interface=spring）；
    /// 端点未落网格时由 GEN 节点承接（不再因此拒用）。
    /// Interface：空白当 bonded；spring / py 为 p-y；contact 为零厚度接触。未知词记入原因并在求解前拒绝，不再静默当成 bonded。
    /// 仍排除：缺模板、锚杆非 truss、无可提取边、BondEdges 用于非锚杆等。
    /// 无构件时返回 true（调用方按 Count 判断）。
    /// </summary>
    /// <summary>
    /// 列出仍无法走 C# Tcl 的结构原因（缺模板 / Equivalent 失败 / 非 beam|truss|truss_c|spring /
    /// 锚杆非桁架 / 无边或链 / 非锚杆却有 BondEdges）。空串 = 可支持。
    /// </summary>
    public static string DescribeUnsupported(ProjectData project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (project.StructMembers.Count == 0) return "";
        var reasons = new List<string>();
        foreach (var m in project.StructMembers)
        {
            var t = project.StructTemplates.FirstOrDefault(x => x.Id == m.TemplateId);
            if (t == null)
            {
                reasons.Add($"构件 {m.Name}(id={m.Id}) 缺模板 TemplateId={m.TemplateId}");
                continue;
            }
            var isAnchor = string.Equals(t.Type, "anchor", StringComparison.OrdinalIgnoreCase);
            string iface;
            try { iface = StructInterface.Canonical(t.Interface); }
            catch (InvalidOperationException ex)
            {
                reasons.Add(ex.Message);
                continue;
            }
            if (iface == StructInterface.Contact && !StructInterface.IsContactBeamType(t))
            {
                reasons.Add(Loc.Get("Contact.Err.NotBeam"));
                continue;
            }
            EquivSection eq;
            try { eq = StructService.Equivalent(project, t); }
            catch (Exception ex)
            {
                reasons.Add($"构件 {m.Name} Equivalent 失败: {ex.Message}");
                continue;
            }
            if (isAnchor)
            {
                if (eq.Element is not ("truss" or "truss_c"))
                    reasons.Add($"锚杆 {m.Name} Element={eq.Element}（仅支持 truss/truss_c）");
                var hasFree = !string.IsNullOrWhiteSpace(m.ChainJson)
                              || GeometryService.ParseEdges(m.EdgesJson).Count > 0;
                var hasBond = GeometryService.ParseEdges(m.BondEdgesJson).Count > 0;
                if (!hasFree && !hasBond)
                    reasons.Add($"锚杆 {m.Name} 无自由段边/链且无粘结段 BondEdges");
            }
            else
            {
                if (eq.Element is not ("beam" or "truss" or "truss_c" or "spring"))
                    reasons.Add($"构件 {m.Name} Element={eq.Element}（仅支持 beam/truss/truss_c/spring）");
                var hasChain = !string.IsNullOrWhiteSpace(m.ChainJson);
                var hasEdges = GeometryService.ParseEdges(m.EdgesJson).Count > 0;
                if (!hasChain && !hasEdges)
                    reasons.Add($"构件 {m.Name} 无 ChainJson/EdgesJson 可提取几何");
                if (GeometryService.ParseEdges(m.BondEdgesJson).Count > 0)
                    reasons.Add($"构件 {m.Name} 非锚杆却含 BondEdges（C# Tcl 未迁界面粘结）");
            }
        }
        return string.Join("; ", reasons);
    }

    public static bool IsSimpleSupported(ProjectData project)
        => string.IsNullOrEmpty(DescribeUnsupported(project));

    /// <summary>从工程 + 网格建结构 plan；无构件返回 null；本步不支持的结构抛明确错误。</summary>
    public static Plan? BuildFromProject(ProjectData project, MeshTablesData mesh)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        if (project.StructMembers.Count == 0) return null;
        if (!IsSimpleSupported(project))
            throw new InvalidOperationException(
                "结构构件无法走 C# Tcl：" + DescribeUnsupported(project)
                + "。已禁止回落胖脚本；请补全模板/边，或扩展 TclStructElems。");

        var points = mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y));
        if (points.Count == 0)
            throw new InvalidOperationException("网格无节点，无法提取结构单元。");

        var xs = points.Values.Select(p => p.X).ToList();
        var ys = points.Values.Select(p => p.Y).ToList();
        var span = Math.Max(Math.Max(xs.Max() - xs.Min(), ys.Max() - ys.Min()), 1.0);
        var tol = 1e-6 * span;
        var lc = project.MeshSettings.FirstOrDefault()?.Lc ?? 1.0;
        if (!(lc > 0)) lc = 1.0;

        var plan = new Plan();
        var thickness = TclMech.ReadThickness(project);
        var edgeById = project.Edges.ToDictionary(e => e.Id);
        var geoPts = project.Points.ToDictionary(q => q.Id);
        var genKey = new Dictionary<(long, long), int>(); // quantized xy -> gen tag

        int GenAt(double x, double y, int ndf)
        {
            var key = (RoundTol(x, tol), RoundTol(y, tol));
            if (genKey.TryGetValue(key, out var existing))
            {
                var cur = plan.Gen[existing];
                plan.Gen[existing] = (cur.X, cur.Y, Math.Max(ndf, cur.Ndf));
                return existing;
            }
            var n = GenNodeBase + genKey.Count + 1;
            genKey[key] = n;
            plan.Gen[n] = (x, y, ndf);
            return n;
        }

        // 返回 (力学节点, 土体节点或 null)。梁：网格→孪生 ndf3；未落网格→GEN。桁架：可 0.75·lc 吸附，否则 GEN ndf2。
        (int Mech, int? Soil) MechNode(double x, double y, bool beam)
        {
            var s = SoilAt(points, x, y, tol);
            if (s is null && !beam)
            {
                var near = NearestSoil(points, x, y);
                if (near is int nn)
                {
                    var (px, py) = points[nn];
                    var dn = Math.Sqrt((px - x) * (px - x) + (py - y) * (py - y));
                    if (dn <= 0.75 * lc)
                        s = nn;
                }
            }
            if (s is null)
                return (GenAt(x, y, beam ? 3 : 2), null);
            if (beam)
            {
                var tw = StructNodeBase + s.Value;
                plan.Twins[s.Value] = tw;
                return (tw, s);
            }
            return (s.Value, s);
        }

        (double X, double Y) XyOf(int n)
        {
            if (points.TryGetValue(n, out var p)) return p;
            if (n >= StructNodeBase && n < GenNodeBase && points.TryGetValue(n - StructNodeBase, out p))
                return p;
            if (plan.Gen.TryGetValue(n, out var g)) return (g.X, g.Y);
            throw new InvalidOperationException($"节点 {n} 无坐标（非网格/孪生/GEN）。");
        }

        double DistMech(int a, int b)
        {
            var (xa, ya) = XyOf(a); var (xb, yb) = XyOf(b);
            var dx = xa - xb; var dy = ya - yb;
            return dx * dx + dy * dy;
        }

        foreach (var m in project.StructMembers)
        {
            var t = project.StructTemplates.First(x => x.Id == m.TemplateId);
            var eq = StructService.Equivalent(project, t);
            eq = eq with
            {
                A = eq.A * thickness,
                I = eq.I * thickness,
                K = eq.K * thickness,
                Prestress = eq.Prestress * thickness
            };
            if (StructInterface.Canonical(t.Interface) == StructInterface.Contact && eq.Element != "beam")
                throw new InvalidOperationException(Loc.Get("Contact.Err.NotBeam"));
            var rec = new MemberRec { Id = m.Id, Name = m.Name, Element = eq.Element };
            var k = 0;
            var isAnchor = string.Equals(t.Type, "anchor", StringComparison.OrdinalIgnoreCase);

            if (isAnchor)
            {
                k = AppendAnchor(plan, rec, m, eq, mesh, points, edgeById, geoPts, tol, lc, k, MechNode, DistMech);
                if (rec.Nodes.Count == 0)
                    throw new InvalidOperationException($"锚杆构件 {m.Name}：未提取到节点。");
                ApplyEndFix(plan, m, rec.Nodes, beam: false);
            }
            else if (eq.Element == "beam")
            {
                var iface = StructInterface.Canonical(t.Interface);
                if (iface == StructInterface.Contact)
                    ContactGuard.ThrowIfNotBeam(t);
                var isPy = iface == StructInterface.Spring;
                var isContact = iface == StructInterface.Contact;
                var kn = ((t.K is double tk && tk > 0) ? tk : 1e7) * thickness;
                var xyChain = ResolveBeamXy(project, mesh, m, points, edgeById, geoPts, tol, lc);
                if (xyChain.Count < 2)
                    throw new InvalidOperationException(isContact
                        ? Loc.Get("Contact.Err.NoChain", m.Name)
                        : $"梁构件 {m.Name}：未提取到至少 2 个点。");
                var mech = new List<int>();
                var contactSoils = new List<int>();
                foreach (var (x, y) in xyChain)
                {
                    var (b, s) = MechNode(x, y, beam: true);
                    if (mech.Count == 0 || mech[^1] != b) mech.Add(b);
                    if (isPy && s is int soil)
                    {
                        if (!plan.PyK.TryGetValue(soil, out var oldKn) || kn > oldKn)
                            plan.PyK[soil] = kn;
                    }
                    if (isContact && s is int cs && (contactSoils.Count == 0 || contactSoils[^1] != cs))
                    {
                        contactSoils.Add(cs);
                        plan.ContactSoils.Add(cs);
                    }
                }
                if (isContact)
                {
                    if (contactSoils.Count < 2)
                        throw new InvalidOperationException(Loc.Get("Contact.Err.NoChain", m.Name));
                    plan.ContactChains.Add(new ContactChain
                    {
                        MemberId = m.Id,
                        Name = string.IsNullOrWhiteSpace(m.Name) ? t.Name : m.Name,
                        Mu = StructInterface.MuOf(t),
                        Kn = StructInterface.KnOf(t),
                        Kt = StructInterface.KtOf(t),
                        IgnoreFriction = StructInterface.IgnoreFrictionOf(t),
                        Soils = contactSoils
                    });
                }
                if (mech.Count < 2)
                    throw new InvalidOperationException($"梁构件 {m.Name}：未提取到至少 2 个力学节点。");
                for (var i = 0; i < mech.Count - 1; i++)
                {
                    k++;
                    var tag = StructEleBase + (int)m.Id * 10000 + k;
                    plan.Beams.Add((tag, mech[i], mech[i + 1], eq.A, eq.E, eq.I));
                    rec.ElementTags.Add(tag);
                }
                rec.Nodes.AddRange(mech);
                ApplyEndFix(plan, m, mech, beam: true);
            }
            else
            {
                var eids = GeometryService.ParseEdges(m.EdgesJson);
                if (eids.Count == 0 && !string.IsNullOrWhiteSpace(m.ChainJson))
                {
                    var chain = ParseChain(m.ChainJson!);
                    if (chain.Count < 2)
                        throw new InvalidOperationException($"桁架构件 {m.Name}：ChainJson 点数不足。");
                    var i = MechNode(chain[0][0], chain[0][1], beam: false).Mech;
                    var j = MechNode(chain[^1][0], chain[^1][1], beam: false).Mech;
                    k++;
                    var tag = StructEleBase + (int)m.Id * 10000 + k;
                    var (a, e, kind) = TrussSection(eq, XyOf, i, j);
                    plan.Trusses.Add((tag, i, j, a, e, kind, eq.Prestress));
                    rec.ElementTags.Add(tag);
                    rec.Nodes.Add(i); rec.Nodes.Add(j);
                }
                else
                {
                    foreach (var se in eids)
                    {
                        var eid = Math.Abs(se);
                        var (xi, yi, xj, yj) = EdgeEndXy(eid, edgeById, geoPts, mesh, points, tol);
                        var i = MechNode(xi, yi, beam: false).Mech;
                        var j = MechNode(xj, yj, beam: false).Mech;
                        k++;
                        var tag = StructEleBase + (int)m.Id * 10000 + k;
                        var (a, e, kind) = TrussSection(eq, XyOf, i, j);
                        plan.Trusses.Add((tag, i, j, a, e, kind, eq.Prestress));
                        rec.ElementTags.Add(tag);
                        if (!rec.Nodes.Contains(i)) rec.Nodes.Add(i);
                        if (!rec.Nodes.Contains(j)) rec.Nodes.Add(j);
                    }
                }
                if (rec.Nodes.Count == 0)
                    throw new InvalidOperationException($"桁架构件 {m.Name}：未提取到节点。");
                ApplyEndFix(plan, m, rec.Nodes, beam: false);
            }
            FillMemberDeps(plan, rec);
            plan.Members.Add(rec);
        }

        // 几何点 → 梁节点（集中力矩），对齐 model_template.build_structs pt_beam
        var beamNodes = new HashSet<int>();
        foreach (var b in plan.Beams)
        {
            beamNodes.Add(b.I);
            beamNodes.Add(b.J);
        }
        if (beamNodes.Count > 0)
        {
            var pnode = new Dictionary<long, int>();
            foreach (var mm in project.MeshMap.Where(m => m.Dim == 0))
            {
                try
                {
                    var ids = System.Text.Json.JsonSerializer.Deserialize<List<int>>(mm.NodeIdsJson) ?? new List<int>();
                    if (ids.Count > 0) pnode[mm.GeoId] = ids[0];
                }
                catch { /* ignore bad mesh map */ }
            }
            foreach (var gp in project.Points)
            {
                int? soil = null;
                if (pnode.TryGetValue(gp.Id, out var sn)) soil = sn;
                else soil = SoilAt(points, gp.X, gp.Y, tol);

                int? cand = null;
                if (soil is int s)
                    cand = StructNodeBase + s;
                else
                {
                    var key = (RoundTol(gp.X, tol), RoundTol(gp.Y, tol));
                    if (genKey.TryGetValue(key, out var gn) && plan.Gen.TryGetValue(gn, out var gg) && gg.Ndf >= 3)
                        cand = gn;
                }
                if (cand is int c && beamNodes.Contains(c))
                    plan.PtBeam[gp.Id] = c;
            }
        }
        return plan;
    }

    /// <summary>
    /// 写出结构 Tcl：土体保持 ndf=2；梁先切 <c>model … ndf 3</c> 建孪生节点与 elasticBeamColumn，再切回 ndf=2。
    /// bonded：相邻梁段共用孪生节点（连续梁）；先把土体当前 ux,uy 写入孪生再 <c>equalDOF soil twin 1 2</c>，不写 <c>-release</c>。
    /// p-y：ndf=2 bridge + zeroLength + equalDOF(bridge,twin,1 2)。
    /// 混 ndf 分析须用 <see cref="TclMixedDof"/>（Penalty，禁止 Transformation/Plain）。
    /// 返回下一可用材料号。
    /// </summary>
    public static int Emit(StringBuilder sb, Plan plan, IReadOnlyDictionary<int, (double X, double Y)> points,
        bool emitEqualDof = true, int matTag0 = 1_000_000)
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(points);
        if (!plan.HasMembers) return matTag0;

        var inv = CultureInfo.InvariantCulture;
        var needTwins = new HashSet<int>();
        var needGen = new HashSet<int>();
        void Collect(int n)
        {
            if (n >= StructNodeBase && n < GenNodeBase)
                needTwins.Add(n - StructNodeBase);
            else if (n >= GenNodeBase)
                needGen.Add(n);
        }
        foreach (var (_, i, j, _, _, _) in plan.Beams)
        {
            Collect(i); Collect(j);
        }
        foreach (var (_, i, j, _, _, _, _) in plan.Trusses)
        {
            Collect(i); Collect(j);
        }
        foreach (var s in plan.Twins.Keys)
            needTwins.Add(s);

        var twinList = needTwins.OrderBy(x => x).ToList();
        var hasNdf3 = plan.Beams.Count > 0 || twinList.Count > 0
                      || needGen.Any(n => plan.Gen.TryGetValue(n, out var g) && g.Ndf >= 3);
        if (hasNdf3)
        {
            sb.AppendLine("# continuous beam on moving translational supports: shared twins keep rotation continuous; equalDOF 1 2 only; no moment release");
            sb.AppendLine("model basic -ndm 2 -ndf 3");
            foreach (var s in twinList)
            {
                var tw = plan.Twins.TryGetValue(s, out var ttw) ? ttw : StructNodeBase + s;
                if (!points.TryGetValue(s, out var xy))
                    throw new InvalidOperationException($"孪生土体节点 {s} 不在网格中。");
                EmitNodeGuarded(sb, inv, tw, xy.X, xy.Y);
            }
            foreach (var n in needGen.OrderBy(x => x))
            {
                if (!plan.Gen.TryGetValue(n, out var g) || g.Ndf < 3) continue;
                EmitNodeGuarded(sb, inv, n, g.X, g.Y);
            }
            foreach (var n in plan.RotFix.OrderBy(x => x))
            {
                if (needGen.Contains(n))
                    sb.AppendLine($"fix {n} 1 1 1");
                else if (n >= StructNodeBase && n < GenNodeBase && needTwins.Contains(n - StructNodeBase))
                    sb.AppendLine($"fix {n} 0 0 1");
            }
            foreach (var n in plan.Pins.OrderBy(x => x))
            {
                if (needGen.Contains(n) && !plan.RotFix.Contains(n)
                    && plan.Gen.TryGetValue(n, out var pinG) && pinG.Ndf >= 3)
                    sb.AppendLine($"fix {n} 1 1 0");
            }
            sb.AppendLine("geomTransf Linear 1");
            foreach (var (tag, i, j, A, E, Izz) in plan.Beams)
            {
                sb.AppendLine(string.Create(inv,
                    $"element elasticBeamColumn {tag} {i} {j} {A:G8} {E:G8} {Izz:G8} 1"));
            }
            sb.AppendLine("model basic -ndm 2 -ndf 2");
        }

        foreach (var n in needGen.OrderBy(x => x))
        {
            if (!plan.Gen.TryGetValue(n, out var g) || g.Ndf != 2) continue;
            EmitNodeGuarded(sb, inv, n, g.X, g.Y);
            if (plan.Pins.Contains(n))
                sb.AppendLine($"fix {n} 1 1");
        }

        foreach (var n in plan.Pins.OrderBy(x => x))
        {
            if (n < StructNodeBase)
            {
                sb.AppendLine($"set _pindirs [getFixedDOFs {n}]");
                sb.AppendLine($"if {{1 ni $_pindirs || 2 ni $_pindirs}} {{fix {n} [expr {{1 ni $_pindirs}}] [expr {{2 ni $_pindirs}}]}}");
            }
        }

        var smt = matTag0;
        foreach (var s in twinList)
        {
            var tw = plan.Twins.TryGetValue(s, out var ttw) ? ttw : StructNodeBase + s;
                if (plan.PyK.TryGetValue(s, out var kn))
            {
                if (!points.TryGetValue(s, out var xy))
                    throw new InvalidOperationException($"p-y 土体节点 {s} 不在网格中。");
                sb.AppendLine(string.Create(inv, $"uniaxialMaterial Elastic {smt} {kn:G8}"));
                var mx = smt; smt++;
                sb.AppendLine(string.Create(inv, $"uniaxialMaterial Elastic {smt} {kn:G8}"));
                var my = smt; smt++;
                var et = StructEleBase - 1 - s;
                var br = PyBridgeNodeBase + s;
                EmitNodeGuarded(sb, inv, br, xy.X, xy.Y);
                sb.AppendLine($"element zeroLength {et} {s} {br} -mat {mx} {my} -dir 1 2");
                EmitEqualTrans(sb, br, tw);
            }
            else if (plan.ContactSoils.Contains(s))
            {
                // 接触不在这里把土和孪生焊死。未激活时的捆绑、激活时的中介点由 ContactLife 写。
            }
            else if (emitEqualDof)
            {
                // 开挖后土节点可能已 remove：缺节点时跳过，避免 equalDOF 踩空
                EmitEqualTrans(sb, s, tw);
            }
        }

        foreach (var (tag, i, j, A, E, kind, pre) in plan.Trusses)
        {
            sb.AppendLine(string.Create(inv, $"uniaxialMaterial {kind} {smt} {E:G8}"));
            var mt = smt; smt++;
            if (Math.Abs(pre) > 0)
            {
                var sig0 = pre / A;
                sb.AppendLine(string.Create(inv, $"uniaxialMaterial InitStressMaterial {smt} {mt} {sig0:G8}"));
                mt = smt; smt++;
            }
            sb.AppendLine(string.Create(inv, $"element Truss {tag} {i} {j} {A:G8} {mt}"));
        }
        return smt;
    }

    /// <summary>
    /// 写出节点：<c>node</c> 命令在 OpenSees 里对已存在 tag 是 FATAL，因此先查 <c>getNodeTags</c>。
    /// 施工阶段同一结构节点可能被多个阶段引用（墙先建孪生，支撑阶段又命中同一土节点），
    /// 与 <see cref="EmitEqualTrans"/> 的守卫语义保持一致。
    /// </summary>
    private static void EmitNodeGuarded(StringBuilder sb, CultureInfo inv, int tag, double x, double y)
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(inv);
        sb.AppendLine(string.Create(inv,
            $"if {{[lsearch -exact [getNodeTags] {tag}] < 0}} {{ node {tag} {x:G8} {y:G8} }}"));
    }

    /// <summary>
    /// 平动耦合：把主节点当前 ux,uy 写入从节点并 <c>-commit</c>，再 <c>equalDOF 1 2</c>。
    /// OpenSees Penalty 不保存初位移；施工阶段在已沉降土体上建梁时，若不先对齐，
    /// 罚函数把几十毫米沉降当约束残差，<c>NormDispIncr</c> 会把 Δu≈0 判成收敛，梁 <c>localForce</c> 全 0。
    /// 缺节点（开挖删土）时跳过。
    /// </summary>
    /// <summary>
    /// 平动对齐后再 <c>equalDOF 1 2</c>。已固定的自由度不要写 <c>setNodeDisp</c>（线弹性边界和地节点同样禁止）。
    /// <paramref name="equalDof"/> 为 false 时只对齐，用于接触中介点出生：相对位移为 0，初力为 0。
    /// </summary>
    public static void EmitEqualTrans(StringBuilder sb, int master, int slave, bool alignUx = true, bool alignUy = true, bool equalDof = true)
    {
        ArgumentNullException.ThrowIfNull(sb);
        sb.AppendLine(
            $"if {{[lsearch -exact [getNodeTags] {master}] >= 0 && [lsearch -exact [getNodeTags] {slave}] >= 0}} {{");
        if (alignUx)
            sb.AppendLine($"  catch {{setNodeDisp {slave} 1 [nodeDisp {master} 1] -commit}}");
        if (alignUy)
            sb.AppendLine($"  catch {{setNodeDisp {slave} 2 [nodeDisp {master} 2] -commit}}");
        if (equalDof)
            sb.AppendLine($"  equalDOF {master} {slave} 1 2");
        sb.AppendLine("}");
    }

    private static (double A, double E, string Kind) TrussSection(
        EquivSection eq, Func<int, (double X, double Y)> xyOf, int i, int j)
    {
        if (eq.Element == "spring")
        {
            var pi = xyOf(i); var pj = xyOf(j);
            var dx = pj.X - pi.X;
            var dy = pj.Y - pi.Y;
            var L = Math.Sqrt(dx * dx + dy * dy);
            if (L <= 0)
                throw new InvalidOperationException("支撑弹簧长度为零，无法折算 E=k·L。");
            if (!(eq.K > 0))
                throw new InvalidOperationException("支撑 Element=spring 需要正刚度 K。");
            return (1.0, eq.K * L, "Elastic");
        }
        var kind = eq.Element == "truss_c" ? "ENT" : "Elastic";
        return (eq.A, eq.E, kind);
    }

    private static int AppendAnchor(
        Plan plan, MemberRec rec, StructMember m, EquivSection eq,
        MeshTablesData mesh,
        Dictionary<int, (double X, double Y)> points,
        Dictionary<long, GeoEdge> edgeById,
        Dictionary<long, GeoPoint> geoPts,
        double tol, double lc, int k,
        Func<double, double, bool, (int Mech, int? Soil)> mechNode,
        Func<int, int, double> distMech)
    {
        var kind = eq.Element == "truss_c" ? "ENT" : "Elastic";
        List<int>? freeNodes = null;
        List<int>? bondNodes = null;

        var freeEids = GeometryService.ParseEdges(m.EdgesJson).Select(Math.Abs).ToList();
        if (freeEids.Count > 0)
            freeNodes = ResolveEdgeChainMechNodes(mesh, freeEids, edgeById, geoPts, points, tol, beam: false, mechNode, distMech);
        else if (!string.IsNullOrWhiteSpace(m.ChainJson))
        {
            var chain = ParseChain(m.ChainJson!);
            if (chain.Count >= 2)
            {
                var i = mechNode(chain[0][0], chain[0][1], false).Mech;
                var j = mechNode(chain[^1][0], chain[^1][1], false).Mech;
                freeNodes = new List<int> { i, j };
            }
        }

        var bondEids = GeometryService.ParseEdges(m.BondEdgesJson).Select(Math.Abs).ToList();
        if (bondEids.Count > 0)
            bondNodes = ResolveEdgeChainMechNodes(mesh, bondEids, edgeById, geoPts, points, tol, beam: false, mechNode, distMech);

        if (freeNodes is { Count: >= 2 } && bondNodes is { Count: >= 1 })
        {
            var d0 = distMech(freeNodes[0], bondNodes[0]);
            var d1 = distMech(freeNodes[^1], bondNodes[0]);
            if (d0 < d1) freeNodes.Reverse();
            if (bondNodes.Count >= 2)
            {
                var db0 = distMech(bondNodes[^1], freeNodes[^1]);
                var db1 = distMech(bondNodes[0], freeNodes[^1]);
                if (db0 < db1) bondNodes.Reverse();
            }
        }

        if (freeNodes is { Count: >= 2 })
        {
            var i = freeNodes[0];
            var j = freeNodes[^1];
            k++;
            var tag = StructEleBase + (int)m.Id * 10000 + k;
            plan.Trusses.Add((tag, i, j, eq.A, eq.E, kind, eq.Prestress));
            rec.ElementTags.Add(tag);
            if (!rec.Nodes.Contains(i)) rec.Nodes.Add(i);
            if (!rec.Nodes.Contains(j)) rec.Nodes.Add(j);
        }

        if (bondNodes is { Count: >= 2 })
        {
            for (var idx = 0; idx < bondNodes.Count - 1; idx++)
            {
                var i = bondNodes[idx];
                var j = bondNodes[idx + 1];
                if (i == j) continue;
                k++;
                var tag = StructEleBase + (int)m.Id * 10000 + k;
                plan.Trusses.Add((tag, i, j, eq.A, eq.E, kind, 0));
                rec.BondElementTags.Add(tag);
                rec.ElementTags.Add(tag);
                if (!rec.Nodes.Contains(i)) rec.Nodes.Add(i);
                if (!rec.Nodes.Contains(j)) rec.Nodes.Add(j);
            }
        }

        return k;
    }

    private static List<int> ResolveEdgeChainMechNodes(
        MeshTablesData mesh,
        List<long> eids,
        Dictionary<long, GeoEdge> edgeById,
        Dictionary<long, GeoPoint> geoPts,
        Dictionary<int, (double X, double Y)> points,
        double tol,
        bool beam,
        Func<double, double, bool, (int Mech, int? Soil)> mechNode,
        Func<int, int, double> distMech)
    {
        var seq = new List<int>();
        var edgeCount = 0;
        foreach (var eid in eids)
        {
            var segs = mesh.EdgeSegs
                .Where(s => s.GeoEdgeId == eid)
                .OrderBy(s => s.Seq ?? int.MaxValue)
                .ThenBy(s => s.Id)
                .ToList();
            List<int> edgeNodes;
            if (segs.Count > 0)
            {
                edgeNodes = OrderedNodesFromSegs(segs);
                if (beam)
                {
                    var mech = new List<int>();
                    foreach (var s in edgeNodes)
                    {
                        var (x, y) = points[s];
                        mech.Add(mechNode(x, y, true).Mech);
                    }
                    edgeNodes = mech;
                }
            }
            else
            {
                var (xi, yi, xj, yj) = EdgeEndXy(eid, edgeById, geoPts, mesh, points, tol);
                edgeNodes = new List<int>
                {
                    mechNode(xi, yi, beam).Mech,
                    mechNode(xj, yj, beam).Mech
                };
            }
            if (seq.Count > 0 && edgeNodes.Count > 0)
            {
                // 拼接第二条边时，若首条边本身在网格分段里与第二条边反向，则先翻转首段，避免首尾折返重叠。
                if (edgeCount == 1)
                {
                    var dTail = Math.Min(distMech(seq[^1], edgeNodes[0]), distMech(seq[^1], edgeNodes[^1]));
                    var dHead = Math.Min(distMech(seq[0], edgeNodes[0]), distMech(seq[0], edgeNodes[^1]));
                    if (dHead < dTail)
                        seq.Reverse();
                }
                if (edgeNodes[^1] == seq[^1] || distMech(edgeNodes[^1], seq[^1]) < distMech(edgeNodes[0], seq[^1]))
                    edgeNodes.Reverse();
                if (edgeNodes[0] == seq[^1]) edgeNodes = edgeNodes.Skip(1).ToList();
            }
            seq.AddRange(edgeNodes);
            if (edgeNodes.Count > 0) edgeCount++;
        }
        return seq;
    }

    /// <summary>
    /// 只处理构件首末：free 不加约束（端头 M=0）；pin 锁平动；fixed 梁另锁 θ。
    /// 中间节点不加 Pins/RotFix，以保持连续梁。
    /// </summary>
    private static void ApplyEndFix(Plan plan, StructMember m, IReadOnlyList<int> mechNodes, bool beam)
    {
        void One(string fix, int n)
        {
            if (string.Equals(fix, "free", StringComparison.OrdinalIgnoreCase)) return;
            var baseN = n >= StructNodeBase && n < GenNodeBase ? n - StructNodeBase : n;
            plan.Pins.Add(baseN);
            if (string.Equals(fix, "fixed", StringComparison.OrdinalIgnoreCase) && beam)
                plan.RotFix.Add(n);
        }
        if (mechNodes.Count > 0)
        {
            One(m.FixStart, mechNodes[0]);
            One(m.FixEnd, mechNodes[^1]);
        }
    }

    private static List<(double X, double Y)> ResolveBeamXy(
        ProjectData project, MeshTablesData mesh, StructMember m,
        Dictionary<int, (double X, double Y)> points,
        Dictionary<long, GeoEdge> edgeById,
        Dictionary<long, GeoPoint> geoPts,
        double tol, double lc)
    {
        if (!string.IsNullOrWhiteSpace(m.ChainJson))
        {
            var chain = ParseChain(m.ChainJson!);
            var outL = new List<(double, double)>();
            foreach (var xy in chain)
            {
                var pt = (xy[0], xy[1]);
                if (outL.Count == 0 || Dist(outL[^1], pt) > tol * tol)
                    outL.Add(pt);
            }
            return outL;
        }

        var eids = GeometryService.ParseEdges(m.EdgesJson).Select(Math.Abs).ToList();
        var seq = new List<(double X, double Y)>();
        var edgeCount = 0;
        foreach (var eid in eids)
        {
            var segs = mesh.EdgeSegs
                .Where(s => s.GeoEdgeId == eid)
                .OrderBy(s => s.Seq ?? int.MaxValue)
                .ThenBy(s => s.Id)
                .ToList();
            List<(double X, double Y)> edgeXy;
            if (segs.Count > 0)
            {
                var ns = OrderedNodesFromSegs(segs);
                edgeXy = ns.Select(n => points[n]).ToList();
            }
            else
            {
                if (!edgeById.TryGetValue(eid, out var ge))
                    throw new InvalidOperationException($"梁 {m.Name} 引用未知边 E{eid}。");
                var L = EdgeLen(ge, geoPts);
                int segN;
                if (ge.SeedCount is int sc && sc > 0) segN = sc;
                else if (ge.SeedSize is double ss && ss > 0) segN = Math.Max(1, (int)Math.Ceiling(L / ss - 1e-9));
                else segN = Math.Max(1, (int)Math.Ceiling(L / lc - 1e-9));
                edgeXy = new List<(double, double)>();
                for (var i = 0; i <= segN; i++)
                    edgeXy.Add(EdgeXy(ge, geoPts, i / (double)segN));
            }
            if (seq.Count > 0 && edgeXy.Count > 0)
            {
                // 拼接第二条边时，若首条边方向与第二条边相反，先翻转首段，避免生成折返重叠梁。
                if (edgeCount == 1)
                {
                    var dTail = Math.Min(Dist(seq[^1], edgeXy[0]), Dist(seq[^1], edgeXy[^1]));
                    var dHead = Math.Min(Dist(seq[0], edgeXy[0]), Dist(seq[0], edgeXy[^1]));
                    if (dHead < dTail)
                        seq.Reverse();
                }
                if (Dist(edgeXy[^1], seq[^1]) < Dist(edgeXy[0], seq[^1]))
                    edgeXy.Reverse();
                if (Dist(edgeXy[0], seq[^1]) < tol * tol)
                    edgeXy = edgeXy.Skip(1).ToList();
            }
            seq.AddRange(edgeXy);
            if (edgeXy.Count > 0) edgeCount++;
        }
        return seq;
    }

    private static (double Xi, double Yi, double Xj, double Yj) EdgeEndXy(
        long eid,
        Dictionary<long, GeoEdge> edgeById,
        Dictionary<long, GeoPoint> geoPts,
        MeshTablesData mesh,
        Dictionary<int, (double X, double Y)> points,
        double tol)
    {
        var segs = mesh.EdgeSegs.Where(s => s.GeoEdgeId == eid).OrderBy(s => s.Seq ?? int.MaxValue).ThenBy(s => s.Id).ToList();
        if (segs.Count > 0)
        {
            var ns = OrderedNodesFromSegs(segs);
            var a = points[ns[0]]; var b = points[ns[^1]];
            return (a.X, a.Y, b.X, b.Y);
        }
        if (!edgeById.TryGetValue(eid, out var ge))
            throw new InvalidOperationException($"未知几何边 E{eid}。");
        if (!geoPts.TryGetValue(ge.StartId, out var ga) || !geoPts.TryGetValue(ge.EndId, out var gb))
            throw new InvalidOperationException($"边 E{eid} 端点缺失。");
        return (ga.X, ga.Y, gb.X, gb.Y);
    }

    private static (double X, double Y) EdgeXy(GeoEdge e, Dictionary<long, GeoPoint> geoPts, double t)
    {
        if (!geoPts.TryGetValue(e.StartId, out var a) || !geoPts.TryGetValue(e.EndId, out var b))
            throw new InvalidOperationException($"边 E{e.Id} 端点缺失。");
        if (string.Equals(e.Kind, "arc", StringComparison.OrdinalIgnoreCase)
            && e.Cx is double cx && e.Cy is double cy)
        {
            var t0 = Math.Atan2(a.Y - cy, a.X - cx);
            var d = Math.Atan2(b.Y - cy, b.X - cx) - t0;
            while (d > Math.PI) d -= 2 * Math.PI;
            while (d < -Math.PI) d += 2 * Math.PI;
            var r = Math.Sqrt((a.X - cx) * (a.X - cx) + (a.Y - cy) * (a.Y - cy));
            return (cx + r * Math.Cos(t0 + d * t), cy + r * Math.Sin(t0 + d * t));
        }
        return (a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t);
    }

    private static double EdgeLen(GeoEdge e, Dictionary<long, GeoPoint> geoPts)
    {
        double sum = 0;
        var prev = EdgeXy(e, geoPts, 0);
        for (var k = 1; k <= 32; k++)
        {
            var cur = EdgeXy(e, geoPts, k / 32.0);
            sum += Math.Sqrt(Dist(prev, cur));
            prev = cur;
        }
        return sum;
    }

    private static List<int> OrderedNodesFromSegs(List<MeshEdgeSegRow> segs)
    {
        var nodes = new List<int> { segs[0].N1, segs[0].N2 };
        for (var i = 1; i < segs.Count; i++)
        {
            var a = segs[i].N1; var b = segs[i].N2;
            if (a == nodes[^1]) nodes.Add(b);
            else if (b == nodes[^1]) nodes.Add(a);
            else if (a == nodes[0]) { nodes.Insert(0, b); }
            else if (b == nodes[0]) { nodes.Insert(0, a); }
            else { nodes.Add(a); nodes.Add(b); }
        }
        var outL = new List<int>();
        foreach (var n in nodes)
            if (outL.Count == 0 || outL[^1] != n) outL.Add(n);
        return outL;
    }

    private static List<double[]> ParseChain(string json)
    {
        var arr = JsonSerializer.Deserialize<List<double[]>>(json)
                  ?? throw new InvalidOperationException("ChainJson 无法解析。");
        return arr.Where(a => a != null && a.Length >= 2).ToList()!;
    }

    private static int? SoilAt(Dictionary<int, (double X, double Y)> points, double x, double y, double tol)
    {
        foreach (var (n, (px, py)) in points)
        {
            if (ContactIds.IsSplitNode(n)) continue;
            if (Math.Abs(px - x) < tol && Math.Abs(py - y) < tol) return n;
        }
        int? best = null; var bestD = double.MaxValue;
        foreach (var (n, (px, py)) in points)
        {
            if (ContactIds.IsSplitNode(n)) continue;
            var d = Math.Sqrt((px - x) * (px - x) + (py - y) * (py - y));
            if (d < bestD) { bestD = d; best = n; }
        }
        return bestD < tol * 10 ? best : null;
    }

    private static int? NearestSoil(Dictionary<int, (double X, double Y)> points, double x, double y)
    {
        int? best = null; var bestD = double.MaxValue;
        foreach (var (n, (px, py)) in points)
        {
            if (ContactIds.IsSplitNode(n)) continue;
            var d = (px - x) * (px - x) + (py - y) * (py - y);
            if (d < bestD) { bestD = d; best = n; }
        }
        return best;
    }

    private static long RoundTol(double v, double tol)
    {
        if (!(tol > 0)) return (long)Math.Round(v * 1e9);
        return (long)Math.Round(v / tol);
    }

    private static double Dist((double X, double Y) a, (double X, double Y) b)
    {
        var dx = a.X - b.X; var dy = a.Y - b.Y;
        return dx * dx + dy * dy;
    }

    /// <summary>把构件依赖的孪生、p-y、GEN、铰接与转角约束记到 <see cref="MemberRec"/>。</summary>
    private static void FillMemberDeps(Plan plan, MemberRec rec)
    {
        foreach (var n in rec.Nodes)
        {
            if (n >= StructNodeBase && n < GenNodeBase)
            {
                if (!rec.TwinNodes.Contains(n)) rec.TwinNodes.Add(n);
                var soil = n - StructNodeBase;
                if (plan.PyK.ContainsKey(soil))
                {
                    var br = PyBridgeNodeBase + soil;
                    var et = StructEleBase - 1 - soil;
                    if (!rec.PyBridgeNodes.Contains(br)) rec.PyBridgeNodes.Add(br);
                    if (!rec.PyEleTags.Contains(et)) rec.PyEleTags.Add(et);
                }
            }
            else if (n >= GenNodeBase && !rec.GenNodes.Contains(n))
                rec.GenNodes.Add(n);
            if (plan.RotFix.Contains(n) && !rec.RotFixNodes.Contains(n))
                rec.RotFixNodes.Add(n);
            if (plan.Pins.Contains(n) && !rec.PinNodes.Contains(n))
                rec.PinNodes.Add(n);
        }
    }

    /// <summary>
    /// 钝化已失效结构构件：先拆单元，再删不再被任何激活构件引用的孪生、p-y 桥接与 GEN 节点。
    /// 接触墙的孪生与中介点由 <see cref="ContactLife"/> 处理，这里只拆它们的梁单元。
    /// </summary>
    public static void EmitDeactivate(
        StringBuilder sb,
        Plan plan,
        IEnumerable<long> goneMemberIds,
        IReadOnlySet<long> remainingActiveIds)
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(goneMemberIds);
        ArgumentNullException.ThrowIfNull(remainingActiveIds);

        var gone = goneMemberIds.ToHashSet();
        if (gone.Count == 0) return;
        var contactIds = plan.ContactChains.Select(c => c.MemberId).ToHashSet();

        var stillUsed = new HashSet<int>();
        var stillPySoil = new HashSet<int>();
        foreach (var rec in plan.Members)
        {
            if (!remainingActiveIds.Contains(rec.Id)) continue;
            foreach (var n in rec.Nodes) stillUsed.Add(n);
            foreach (var n in rec.TwinNodes) stillUsed.Add(n);
            foreach (var n in rec.PyBridgeNodes) stillUsed.Add(n);
            foreach (var n in rec.GenNodes) stillUsed.Add(n);
            foreach (var tw in rec.TwinNodes)
            {
                if (tw >= StructNodeBase && tw < GenNodeBase)
                    stillPySoil.Add(tw - StructNodeBase);
            }
        }

        foreach (var rec in plan.Members.Where(m => gone.Contains(m.Id)))
        {
            foreach (var tag in rec.ElementTags.Concat(rec.BondElementTags).Distinct())
                sb.AppendLine($"if {{[lsearch -exact [getEleTags] {tag}] >= 0}} {{ remove element {tag} }}");
            if (contactIds.Contains(rec.Id)) continue;
            foreach (var et in rec.PyEleTags)
            {
                var soil = StructEleBase - 1 - et;
                if (stillPySoil.Contains(soil)) continue;
                sb.AppendLine($"if {{[lsearch -exact [getEleTags] {et}] >= 0}} {{ remove element {et} }}");
            }
        }

        var drop = new HashSet<int>();
        foreach (var rec in plan.Members.Where(m => gone.Contains(m.Id) && !contactIds.Contains(m.Id)))
        {
            foreach (var n in rec.TwinNodes.Concat(rec.PyBridgeNodes).Concat(rec.GenNodes))
            {
                if (!stillUsed.Contains(n))
                    drop.Add(n);
            }
        }

        foreach (var n in drop.OrderBy(x => x))
        {
            sb.AppendLine($"catch {{remove mp {n}}}");
            sb.AppendLine($"catch {{remove sp {n} 1}}");
            sb.AppendLine($"catch {{remove sp {n} 2}}");
            sb.AppendLine($"catch {{remove sp {n} 3}}");
            sb.AppendLine($"catch {{remove node {n}}}");
        }
    }
}
