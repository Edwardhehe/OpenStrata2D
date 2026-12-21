using System.Globalization;
using System.Text;

namespace Geo2D.App.Services;

/// <summary>
/// 接触三态，写在土单元生死和梁单元出生之后、本阶段 <c>analyze</c> 之前。
/// <list type="bullet">
/// <item>墙未激活，或墙已激活但本步是勾选了忽略摩擦的初应力步：不建接触单元。两侧土都在时用平动 <c>equalDOF</c> 把对分节点捆回，避免未建墙把土切开。</item>
/// <item>墙激活且不是「忽略摩擦的初应力步」：去掉捆绑，直接按用户 μ 出生 <c>zeroLengthContact2D</c>；埋入连续土体的端头由梁孪生与连续土节点直接平动耦合承担端承。静力单步没有下一步，勾选忽略摩擦时该步用 μ=0。</item>
/// <item>只挖一侧：删该侧接触单元。不把该侧土节点留给梁孪生；两侧都挖空时摘掉中介点与孪生的平动捆绑。</item>
/// <item>整墙钝化：删接触，两侧土都还在时重新 <c>equalDOF</c> 捆回。梁 <c>remove element</c> 之后再删不再引用的中介点和孪生。</item>
/// </list>
/// <para>
/// <c>setNodeDisp</c> 只在接触出生时写到当时新建的自由节点：中介点（<see cref="ContactIds.BridgeBase"/> + 原土节点）
/// 和梁孪生（<see cref="TclStructElems.StructNodeBase"/> + 原土节点）的 ux、uy，不改已连土单元的对分节点位移。
/// 参考位移取仍存活的原土节点（原节点已不在则取该侧土节点）。
/// 已 <c>fix</c> 的地节点不写 <c>setNodeDisp</c>。这和线弹性边界禁止改已固定节点的约定一致。
/// </para>
/// </summary>
public sealed class ContactLife
{
    private readonly ContactModel _model;
    private readonly HashSet<int> _tied = new();
    private readonly HashSet<int> _pairsOn = new();
    private readonly Dictionary<int, int> _bondedTwins = new();
    private readonly HashSet<int> _bridges = new();
    /// <summary>已经在模型里出生过的梁孪生。钝化时从 <see cref="_bondedTwins"/> 摘掉，节点要等梁单元删除后再 <c>remove node</c>。</summary>
    private readonly HashSet<int> _spawnedTwins = new();

    /// <summary>刚写完的 <see cref="Retire"/> 是否修改了接触或捆绑拓扑。</summary>
    public bool LastRetireChanged { get; private set; }

    /// <summary>刚写完的 <see cref="Engage"/> 是否修改了接触或捆绑拓扑。</summary>
    public bool LastEngageChanged { get; private set; }

    private ContactLife(ContactModel model) => _model = model;

    public static ContactLife? Create(ContactModel? model) =>
        model is { HasGeometry: true } ? new ContactLife(model) : null;

    /// <summary>删掉本阶段不该再留的接触、捆绑和临时粘结。必须在 <c>remove node</c> 之前。</summary>
    public void Retire(StringBuilder sb, IReadOnlySet<int> alive, IReadOnlySet<long> activeStructs, bool initialStress)
    {
        ArgumentNullException.ThrowIfNull(sb);
        LastRetireChanged = false;
        var wanted = _model.Members.Where(m => WantContact(m, activeStructs, initialStress))
            .Select(m => m.Id).ToHashSet();
        var contactSoils = new HashSet<int>();
        var retained = new Dictionary<int, int>();
        foreach (var p in _model.Pairs)
        {
            if (wanted.Contains(p.MemberId))
            {
                contactSoils.Add(p.OriginalSoil);
                if (alive.Contains(p.SoilNode))
                {
                    retained[p.Twin] = p.Bridge;
                    continue;
                }
            }
            if (!_pairsOn.Remove(p.Tag)) continue;
            RemoveElement(sb, p.Tag);
            LastRetireChanged = true;
        }
        // 按共享节点的所有构件共同确定约束，不能因其中一段钝化就拆掉另一段的捆绑。
        foreach (var m in _model.Members.Where(m => activeStructs.Contains(m.Id)))
        {
            IEnumerable<int> fixedSoils = wanted.Contains(m.Id) ? m.BondedTips : m.Soils;
            foreach (var soil in fixedSoils)
                if (alive.Contains(soil) && !contactSoils.Contains(soil))
                    retained[ContactIds.TwinNode(soil)] = soil;
        }
        foreach (var (twin, master) in _bondedTwins.ToArray())
        {
            if (retained.TryGetValue(twin, out var next) && next == master) continue;
            _bondedTwins.Remove(twin);
            RemoveMp(sb, twin);
            LastRetireChanged = true;
        }
        foreach (var sp in _model.Splits)
        {
            if (!contactSoils.Contains(sp.Original) && alive.Contains(sp.Original) && alive.Contains(sp.Duplicate)) continue;
            if (!_tied.Remove(sp.Duplicate)) continue;
            RemoveMp(sb, sp.Duplicate);
            LastRetireChanged = true;
        }
    }

    /// <summary>补捆绑或出生接触。必须在本阶段土节点和梁孪生已经写出之后。</summary>
    public void Engage(
        StringBuilder sb,
        IReadOnlySet<int> alive,
        IReadOnlySet<long> activeStructs,
        bool initialStress,
        IReadOnlyDictionary<int, (int FixUx, int FixUy)> fix)
    {
        ArgumentNullException.ThrowIfNull(sb);
        var inv = CultureInfo.InvariantCulture;
        LastEngageChanged = false;
        var wanted = _model.Members.Where(m => WantContact(m, activeStructs, initialStress))
            .Select(m => m.Id).ToHashSet();
        var contactSoils = _model.Pairs.Where(p => wanted.Contains(p.MemberId))
            .Select(p => p.OriginalSoil).ToHashSet();
        foreach (var m in _model.Members)
        {
            var want = WantContact(m, activeStructs, initialStress);
            if (!want)
            {
                foreach (var sp in SplitsOf(m.Id))
                {
                    if (contactSoils.Contains(sp.Original) || !alive.Contains(sp.Original) || !alive.Contains(sp.Duplicate) || _tied.Contains(sp.Duplicate))
                        continue;
                    EmitTie(sb, sp.Original, sp.Duplicate, fix);
                    _tied.Add(sp.Duplicate);
                    LastEngageChanged = true;
                }
                if (!activeStructs.Contains(m.Id)) continue;
                foreach (var soil in m.Soils)
                {
                    if (contactSoils.Contains(soil) || !alive.Contains(soil)) continue;
                    var twin = ContactIds.TwinNode(soil);
                    if (!_bondedTwins.TryAdd(twin, soil)) continue;
                    _spawnedTwins.Add(twin);
                    TclStructElems.EmitEqualTrans(sb, soil, twin);
                    LastEngageChanged = true;
                }
                continue;
            }

            foreach (var group in PairsOf(m.Id).GroupBy(p => p.Bridge))
            {
                var any = group.Where(p => alive.Contains(p.SoilNode)).ToList();
                if (any.Count == 0) continue;
                var head = any[0];
                var reference = alive.Contains(head.OriginalSoil)
                    ? head.OriginalSoil
                    : head.SoilNode;
                if (_bridges.Add(head.Bridge))
                {
                    sb.AppendLine(string.Create(inv,
                        $"if {{[lsearch -exact [getNodeTags] {head.Bridge}] < 0}} {{ node {head.Bridge} {head.X:G8} {head.Y:G8} }}"));
                    // 中介点是自由节点，两端自由度都对齐到参考土节点，保证出生间隙和切向相对位移为 0。
                    TclStructElems.EmitEqualTrans(sb, reference, head.Bridge, equalDof: false);
                }
                foreach (var p in any)
                {
                    if (!_pairsOn.Add(p.Tag)) continue;
                    sb.AppendLine(string.Create(inv,
                        $"if {{[lsearch -exact [getNodeTags] {p.SoilNode}] >= 0 && [lsearch -exact [getNodeTags] {p.Bridge}] >= 0 && [lsearch -exact [getEleTags] {p.Tag}] < 0}} {{ element zeroLengthContact2D {p.Tag} {p.SoilNode} {p.Bridge} {p.KnNode:G8} {p.KtNode:G8} {m.Mu:G8} -normal {p.Nx:G8} {p.Ny:G8} }}"));
                    LastEngageChanged = true;
                }
                if (!any.Any(p => _pairsOn.Contains(p.Tag))) continue;
                var twin = head.Twin;
                if (_bondedTwins.TryAdd(twin, head.Bridge))
                {
                    _spawnedTwins.Add(twin);
                    TclStructElems.EmitEqualTrans(sb, head.Bridge, twin);
                    LastEngageChanged = true;
                }
            }

            // 埋入土体内部的墙端（土单元绕过端头，未对分）直接与连续土节点平动耦合，承担端承。
            foreach (var tip in m.BondedTips.OrderBy(x => x))
            {
                if (!alive.Contains(tip)) continue;
                var twin = ContactIds.TwinNode(tip);
                if (_bondedTwins.TryAdd(twin, tip))
                {
                    _spawnedTwins.Add(twin);
                    TclStructElems.EmitEqualTrans(sb, tip, twin);
                    LastEngageChanged = true;
                }
            }
        }
    }

    /// <summary>
    /// 梁单元已经 <c>remove element</c> 之后、本阶段 <see cref="Engage"/> 之前调用。
    /// 删掉不再被接触单元或仍在的平动捆绑引用的中介点，以及不再被仍激活构件使用的梁孪生。
    /// 从 <see cref="_bridges"/> 和 <see cref="_spawnedTwins"/> 去掉，再次出生才会重新建节点并 <c>setNodeDisp</c>。
    /// <paramref name="noteRemoved"/> 用来同步 <c>nodesCreated</c> 一类簿记，避免后续把已删节点当成还在。
    /// </summary>
    public void DropUnusedNodes(StringBuilder sb, IReadOnlySet<int> usedByActiveMembers, Action<int>? noteRemoved)
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(usedByActiveMembers);
        foreach (var bridge in _bridges.OrderBy(x => x).ToList())
        {
            if (BridgeStillReferenced(bridge)) continue;
            RemoveNode(sb, bridge, rotation: false);
            _bridges.Remove(bridge);
            noteRemoved?.Invoke(bridge);
        }

        foreach (var twin in _spawnedTwins.OrderBy(x => x).ToList())
        {
            if (usedByActiveMembers.Contains(twin)) continue;
            RemoveNode(sb, twin, rotation: true);
            _spawnedTwins.Remove(twin);
            _bondedTwins.Remove(twin);
            noteRemoved?.Invoke(twin);
        }
    }

    /// <summary>仍激活构件的力学节点（梁孪生、桁架端点）。钝化后的孪生不在这里面，可以删。</summary>
    public static HashSet<int> ActiveMemberNodes(TclStructElems.Plan? plan, IReadOnlySet<long> active)
    {
        ArgumentNullException.ThrowIfNull(active);
        var used = new HashSet<int>();
        if (plan == null) return used;
        foreach (var rec in plan.Members)
        {
            if (!active.Contains(rec.Id)) continue;
            foreach (var n in rec.Nodes)
                used.Add(n);
        }
        return used;
    }

    /// <summary>
    /// 取消「初应力步忽略摩擦」，且该墙会在初应力步按用户 μ 出生时记一条警告。
    /// 同一次求解只记一条，不按节点或接触对重复堆。
    /// <paramref name="activeStructs"/> 为 null 表示静力单步，全部接触构件都在这一步出生。
    /// </summary>
    public static void NoteUserFrictionInInitial(ContactModel? model, bool initialStep, IReadOnlySet<long>? activeStructs)
    {
        if (model == null || !initialStep) return;
        var msg = Loc.Get("Contact.Warn.FrictionInInit");
        if (model.Warnings.Contains(msg)) return;
        foreach (var m in model.Members)
        {
            if (m.IgnoreFriction) continue;
            if (activeStructs != null && !activeStructs.Contains(m.Id)) continue;
            model.Warnings.Add(msg);
            return;
        }
    }

    /// <summary>
    /// 静力单步出生。勾选忽略摩擦时本步 μ=0。没有后续施工步，所以不删单元、也不把 μ 改回去。
    /// 中介点和梁孪生用 <c>setNodeDisp</c> 对齐到原土节点；不对已固定的地节点写。
    /// </summary>
    public void EmitStaticBirth(StringBuilder sb)
    {
        ArgumentNullException.ThrowIfNull(sb);
        var inv = CultureInfo.InvariantCulture;
        var friction = _model.Members.ToDictionary(m => m.Id, m => m.IgnoreFriction ? 0.0 : m.Mu);
        foreach (var group in _model.Pairs.GroupBy(p => p.Bridge))
        {
            var head = group.First();
            sb.AppendLine(string.Create(inv,
                $"if {{[lsearch -exact [getNodeTags] {head.Bridge}] < 0}} {{ node {head.Bridge} {head.X:G8} {head.Y:G8} }}"));
            TclStructElems.EmitEqualTrans(sb, head.OriginalSoil, head.Bridge, equalDof: false);
            foreach (var p in group)
            {
                var mu = friction[p.MemberId];
                sb.AppendLine(string.Create(inv,
                    $"element zeroLengthContact2D {p.Tag} {p.SoilNode} {p.Bridge} {p.KnNode:G8} {p.KtNode:G8} {mu:G8} -normal {p.Nx:G8} {p.Ny:G8}"));
            }
            TclStructElems.EmitEqualTrans(sb, head.Bridge, head.Twin);
        }
        foreach (var member in _model.Members)
        {
            foreach (var tip in member.BondedTips.OrderBy(x => x))
                TclStructElems.EmitEqualTrans(sb, tip, ContactIds.TwinNode(tip));
        }
    }

    /// <summary>把本阶段仍在的接触单元的力、间隙写到文件。力是节点力（N），间隙侵入为正。</summary>
    public static void EmitDump(StringBuilder sb, string fileName, ContactModel? model)
    {
        ArgumentNullException.ThrowIfNull(sb);
        if (model == null || model.Pairs.Count == 0) return;
        sb.AppendLine($"set fp [open \"{fileName}\" w]");
        foreach (var p in model.Pairs)
        {
            sb.AppendLine($"if {{[lsearch -exact [getEleTags] {p.Tag}] >= 0}} {{");
            sb.AppendLine($"  set f [eleResponse {p.Tag} force]");
            sb.AppendLine($"  set g [eleResponse {p.Tag} gap]");
            sb.AppendLine($"  set pr [eleResponse {p.Tag} pressure]");
            sb.AppendLine($"  puts $fp \"{p.Tag} [lindex $f 0] [lindex $f 1] $g $pr\"");
            sb.AppendLine("}");
        }
        sb.AppendLine("close $fp");
        sb.AppendLine("puts CONTACT_FILE_OK");
    }

    public static void EmitWarnings(StringBuilder sb, ContactModel? model)
    {
        if (model == null) return;
        foreach (var w in model.Warnings)
        {
            sb.AppendLine($"puts \"CONTACT_WARN {TclResultDump.EscapeLabel(w)}\"");
        }
    }

    private bool WantContact(ContactMemberSpec m, IReadOnlySet<long> activeStructs, bool initialStress) =>
        activeStructs.Contains(m.Id) && !(initialStress && m.IgnoreFriction);

    private IEnumerable<ContactPair> PairsOf(long member) => _model.Pairs.Where(p => p.MemberId == member);
    private IEnumerable<ContactSplitNode> SplitsOf(long member) => _model.Splits.Where(s => s.MemberId == member);

    /// <summary>接触单元还在，或平动捆绑仍以该中介点为保留节点时，中介点不能删。</summary>
    private bool BridgeStillReferenced(int bridge)
    {
        foreach (var p in _model.Pairs)
        {
            if (p.Bridge != bridge) continue;
            if (_pairsOn.Contains(p.Tag)) return true;
            if (_bondedTwins.GetValueOrDefault(p.Twin) == bridge) return true;
        }
        return false;
    }

    private static void RemoveElement(StringBuilder sb, int tag) =>
        sb.AppendLine($"if {{[lsearch -exact [getEleTags] {tag}] >= 0}} {{ remove element {tag} }}");

    private static void RemoveMp(StringBuilder sb, int constrained) =>
        sb.AppendLine($"if {{[lsearch -exact [getNodeTags] {constrained}] >= 0}} {{ catch {{remove mp {constrained}}} }}");

    /// <summary>节点已无单元和约束时删除。孪生还有转角自由度，多摘一个 <c>sp</c>。</summary>
    private static void RemoveNode(StringBuilder sb, int tag, bool rotation)
    {
        sb.AppendLine($"if {{[lsearch -exact [getNodeTags] {tag}] >= 0}} {{");
        sb.AppendLine($"  catch {{remove mp {tag}}}");
        sb.AppendLine($"  catch {{remove sp {tag} 1}}");
        sb.AppendLine($"  catch {{remove sp {tag} 2}}");
        if (rotation)
            sb.AppendLine($"  catch {{remove sp {tag} 3}}");
        sb.AppendLine($"  remove node {tag}");
        sb.AppendLine("}");
    }

    /// <summary>捆绑对分节点。从节点已固定的自由度不写 setNodeDisp。</summary>
    private static void EmitTie(
        StringBuilder sb,
        int master,
        int slave,
        IReadOnlyDictionary<int, (int FixUx, int FixUy)> fix)
    {
        fix.TryGetValue(slave, out var f);
        TclStructElems.EmitEqualTrans(sb, master, slave, alignUx: f.FixUx == 0, alignUy: f.FixUy == 0);
    }
}
