using System.Globalization;
using System.Text;

namespace Geo2D.App.Services;

/// <summary>
/// 施工阶段的荷载、强制位移，以及土体拓扑变化后的不平衡力坡道。
/// <para>
/// 自重写在单元体力上（<c>element quad ... b1 b2</c>）。开挖 <c>remove element</c>
/// 或填土新生单元时，重量与刚度会立刻进入剩余体系，形成一步到位的不平衡力；
/// 弹性或摩尔库仑往往仍能收敛，硬化土在卸载路径或低围压填土上则经常无法收敛。
/// 因此在分析之前按已提交的 <c>eleForce</c> 施加反向节点力，并用 Path 从 1 降到 0，
/// 把开挖卸载或新填土自重沿路径逐渐施加。体力仍写在单元上，拆除时重量会准确消失；
/// 坡道只负责把已经出现的残差按时间放出。
/// </para>
/// </summary>
public static class TclStageRamp
{
    /// <summary>滤掉指向已删除节点的强制位移，避免 <c>sp</c> 引用不存在的节点。</summary>
    /// <param name="disps">原始强制位移（节点 + 自由度 → 值）。</param>
    /// <param name="dropped">已被删除的节点集合。</param>
    /// <returns>仍可施加的强制位移。</returns>
    /// <exception cref="ArgumentNullException">参数为空。</exception>
    public static Dictionary<(int Node, int Dof), double> LiveDisps(
        IReadOnlyDictionary<(int Node, int Dof), double> disps,
        IReadOnlySet<int> dropped)
    {
        ArgumentNullException.ThrowIfNull(disps);
        ArgumentNullException.ThrowIfNull(dropped);
        var live = new Dictionary<(int Node, int Dof), double>();
        foreach (var (k, v) in disps)
        {
            if (dropped.Contains(k.Node)) continue;
            live[k] = v;
        }
        return live;
    }

    /// <summary>激活当步的预加力覆盖模板预应力（N/m，拉为正；按平面应变厚度缩放）。只改这份 plan 副本里的非锚固段桁架（锚杆锚固段不施加初始张拉应力）。</summary>
    public static void ApplyStagePreload(
        TclStructElems.Plan plan,
        IReadOnlyDictionary<long, double> preload,
        double thickness = 1.0)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(preload);
        if (preload.Count == 0 || plan.Trusses.Count == 0) return;
        var th = thickness > 0 && double.IsFinite(thickness) ? thickness : 1.0;
        var owner = new Dictionary<int, long>();
        foreach (var m in plan.Members)
        {
            if (!preload.ContainsKey(m.Id)) continue;
            var bond = m.BondElementTags.Count > 0 ? m.BondElementTags.ToHashSet() : null;
            foreach (var tag in m.ElementTags)
            {
                if (bond != null && bond.Contains(tag)) continue;
                owner[tag] = m.Id;
            }
        }
        for (var i = 0; i < plan.Trusses.Count; i++)
        {
            var tr = plan.Trusses[i];
            if (!owner.TryGetValue(tr.Tag, out var mid)) continue;
            plan.Trusses[i] = (tr.Tag, tr.I, tr.J, tr.A, tr.E, tr.MatKind, preload[mid] * th);
        }
    }

    /// <summary>写出捕获、坡道和拆除三个 Tcl 过程。脚本开头调用一次。</summary>
    public static void EmitProcs(StringBuilder sb)
    {
        ArgumentNullException.ThrowIfNull(sb);
        void L(string s) => sb.AppendLine(s);
        L("proc geo2d_topo_clear {} {");
        L("  global _relx _rely");
        L("  unset -nocomplain _relx _rely");
        L("  array set _relx {}");
        L("  array set _rely {}");
        L("}");
        L("proc geo2d_topo_capture {etags factor {label TOPO_CAPTURE}} {");
        L("  global _relx _rely");
        L("  if {![array exists _relx]} { array set _relx {} }");
        L("  if {![array exists _rely]} { array set _rely {} }");
        L("  foreach e $etags {");
        L("    if {[lsearch -exact [getEleTags] $e] < 0} { continue }");
        L("    if {[catch {set _fr [eleForce $e]}]} { continue }");
        L("    set nodes {}");
        L("    if {[catch {set nodes [eleNodes $e]}]} { continue }");
        L("    set _np [llength $_fr]");
        L("    set k 0");
        L("    foreach n $nodes {");
        L("      set ix [expr {2*$k}]");
        L("      set iy [expr {$ix+1}]");
        L("      if {$_np > $iy} {");
        L("        set _relx($n) [expr {([info exists _relx($n)] ? $_relx($n) : 0.0) + $factor * [lindex $_fr $ix]}]");
        L("        set _rely($n) [expr {([info exists _rely($n)] ? $_rely($n) : 0.0) + $factor * [lindex $_fr $iy]}]");
        L("      }");
        L("      incr k");
        L("    }");
        L("  }");
        L("  set sy 0.0");
        L("  foreach n [array names _rely] { set sy [expr {$sy + $_rely($n)}] }");
        L("  puts \"$label factor=$factor eles=[llength $etags] sumFy=$sy\"");
        L("  flush stdout");
        L("}");
        L("proc geo2d_topo_ramp {seriesTag patTag} {");
        L("  global _relx _rely");
        L("  catch {remove loadPattern $patTag}");
        L("  catch {remove timeSeries $seriesTag}");
        L("  timeSeries Path $seriesTag -time 0.0 1.0 1.0e12 -values 1.0 0.0 0.0");
        L("  set nload 0");
        L("  set sy 0.0");
        L("  pattern Plain $patTag $seriesTag {");
        L("    foreach n [array names _relx] {");
        L("      if {[lsearch -exact [getNodeTags] $n] < 0} { continue }");
        L("      set bx [expr {-1.0 * $_relx($n)}]");
        L("      set by [expr {-1.0 * $_rely($n)}]");
        L("      if {abs($bx) > 1e-12 || abs($by) > 1e-12} {");
        L("        load $n $bx $by");
        L("        incr nload");
        L("        set sy [expr {$sy + $by}]");
        L("      }");
        L("    }");
        L("  }");
        L("  puts \"TOPO_RESIDUAL_RAMP pat=$patTag nload=$nload appliedSumFy=$sy\"");
        L("  flush stdout");
        L("}");
        L("proc geo2d_topo_drop {patTag seriesTag} {");
        L("  catch {remove loadPattern $patTag}");
        L("  catch {remove timeSeries $seriesTag}");
        L("  puts \"TOPO_RAMP_REMOVED pat=$patTag\"");
        L("  flush stdout");
        L("}");
    }

    /// <summary>清零本阶段的捕获数组，准备累加被挖或新生单元的抵抗力。</summary>
    public static void EmitClear(StringBuilder sb)
    {
        ArgumentNullException.ThrowIfNull(sb);
        sb.AppendLine("geo2d_topo_clear");
    }

    /// <summary>
    /// 把这些单元当前的 <c>eleForce</c> 按因子累加到捕获数组。
    /// 开挖在 <c>remove</c> 之前用 +1，填土在新生之后用 −1，
    /// 随后施加的反向力在因子为 1 时抵消拓扑残差，因子收到 0 时放完。
    /// </summary>
    public static void EmitCapture(StringBuilder sb, IEnumerable<int> elementTags, double factor, string label)
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(elementTags);
        ArgumentNullException.ThrowIfNull(label);
        var tags = elementTags.Distinct().OrderBy(t => t).ToList();
        if (tags.Count == 0) return;
        var inv = CultureInfo.InvariantCulture;
        var list = string.Join(" ", tags.Select(t => t.ToString(inv)));
        var esc = label.Replace("\\", "_").Replace("\"", "_").Replace("\n", "_");
        sb.AppendLine(string.Create(inv,
            $"geo2d_topo_capture [list {list}] {factor.ToString("G17", inv)} {{{esc}}}"));
    }

    /// <summary>在当前时间 0 施加 −捕获力，并用 Path 1→0 随分析步释放。</summary>
    public static void EmitCancelRamp(StringBuilder sb, int seriesTag, int patTag)
    {
        ArgumentNullException.ThrowIfNull(sb);
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"geo2d_topo_ramp {seriesTag} {patTag}"));
    }

    /// <summary>分析成功后拆掉坡道，避免下一阶段 <c>setTime 0</c> 再次激活。</summary>
    public static void EmitDropRamp(StringBuilder sb, int seriesTag, int patTag)
    {
        ArgumentNullException.ThrowIfNull(sb);
        sb.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"if {{$ok == 0}} {{ geo2d_topo_drop {patTag} {seriesTag} }}"));
    }
}
