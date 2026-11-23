using System.Globalization;
using System.Text;

namespace Geo2D.App.Services;

/// <summary>
/// 施工阶段的单元激活与钝化，按 ANSYS 单元生死 / OpenSees <c>remove element</c> / GTS 钝化的共同约定：
/// <list type="bullet">
/// <item>钝化：单元退出计算（不再提供刚度、不再产生自重与外荷载、应力应变不再参与），
/// 只属于该单元的节点一并删除，仍被其它单元共用的节点保留。
/// 存活单元的已提交应力留在材质里。自重写在单元体力上，单元一删重量与刚度同时精确消失，
/// 被挖土体的自重自动成为剩余体系的不平衡力——不需要额外的释放力坡道。</item>
/// <item>激活：单元恢复原始刚度与荷载，应变从零开始（无历史），不继承旧单元的应力。
/// 新节点先对齐本单元上已有节点的平均平动再提交，使当前构型下初应变近似为零
/// （侧限、界面沉降均匀时严格为零）；自重随单元体力自动恢复。GTS 的可选 LDF 缓释不在此实现。</item>
/// </list>
/// 两个 Writer（纯土 staged、硬化土 staged）都只调用这里，避免钝化/激活写法分散。
/// </summary>
public static class TclElementLife
{
    /// <summary>
    /// 钝化单元：逐个 <c>remove element</c>，再删除因此变成孤立的节点。
    /// </summary>
    /// <param name="sb">目标脚本。</param>
    /// <param name="removed">本阶段要钝化的单元 tag。</param>
    /// <param name="connOf">单元 tag → 节点列表。返回 null 表示该单元不在网格中。</param>
    /// <param name="stillUsed">本阶段结束后仍被激活单元使用的节点集合。</param>
    /// <param name="orphanRemover">写出删除孤立节点的回调（各 Writer 的节点记录方式不同）。</param>
    /// <returns>被移除的单元 tag（实际存在于网格中的）。</returns>
    public static List<int> Deactivate(
        StringBuilder sb,
        IEnumerable<int> removed,
        Func<int, IReadOnlyList<int>?> connOf,
        IReadOnlySet<int> stillUsed,
        Action<IReadOnlyCollection<int>> orphanRemover)
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(removed);
        ArgumentNullException.ThrowIfNull(connOf);
        ArgumentNullException.ThrowIfNull(stillUsed);
        ArgumentNullException.ThrowIfNull(orphanRemover);

        var gone = new List<int>();
        var orphans = new HashSet<int>();
        sb.AppendLine("# deactivate: element exits the analysis (no stiffness, no loads, stress dropped)");
        foreach (var etag in removed.OrderBy(x => x))
        {
            var conn = connOf(etag);
            if (conn == null) continue;
            sb.AppendLine(string.Create(CultureInfo.InvariantCulture, $"catch {{remove element {etag}}}"));
            gone.Add(etag);
            foreach (var n in conn)
            {
                if (!stillUsed.Contains(n))
                    orphans.Add(n);
            }
        }
        if (orphans.Count > 0)
        {
            sb.AppendLine("# remove nodes that no active element uses");
            orphanRemover(orphans.OrderBy(x => x).ToList());
        }
        return gone;
    }

    /// <summary>
    /// 激活单元：写出单元（调用方负责材质/单元类型），并保证节点存在。
    /// 应变从零开始，不继承任何历史应力。新节点的平动由 <see cref="AppendStrainFreeCall"/> 对齐。
    /// </summary>
    /// <param name="born">本阶段新激活的单元 tag。</param>
    /// <param name="emitElement">写出单个单元的回调（内部应同时确保节点已写出）。</param>
    /// <returns>实际写出的单元 tag。</returns>
    public static List<int> Activate(IEnumerable<int> born, Func<int, bool> emitElement)
    {
        ArgumentNullException.ThrowIfNull(born);
        ArgumentNullException.ThrowIfNull(emitElement);

        var live = new List<int>();
        foreach (var etag in born.OrderBy(x => x))
        {
            if (emitElement(etag))
                live.Add(etag);
        }
        return live;
    }

    /// <summary>
    /// 从第二个阶段起，某阶段活跃集相对紧邻上一阶段的差集是否非空。
    /// 判的是相邻阶段差集，不是历史上出现过的单元并集。
    /// 只有这时才写出 <c>geo2d_born_match</c>。纯开挖（后续阶段是前一阶段的子集）返回 false，
    /// 避免无用过程；回填曾在更早阶段出现、但上一阶段不在的单元也返回 true。
    /// </summary>
    public static bool LaterStageActivates(IEnumerable<IReadOnlyCollection<int>> stageActives)
    {
        ArgumentNullException.ThrowIfNull(stageActives);
        HashSet<int>? prev = null;
        foreach (var active in stageActives)
        {
            ArgumentNullException.ThrowIfNull(active);
            if (prev != null)
            {
                foreach (var etag in active)
                {
                    if (!prev.Contains(etag))
                        return true;
                }
            }

            prev = new HashSet<int>(active);
        }

        return false;
    }

    /// <summary>
    /// 写出过程：把新节点的平动设为所在单元上已有节点位移的平均值并 <c>-commit</c>。
    /// 已知节点上 <c>_geoUx</c> 与 <c>_geoUy</c> 两个分量都存在时，才把重力基线的平均值抄给新节点，
    /// 避免施工位移把初始沉降再算一遍。沿厚度方向逐层传递，多层新单元共用新节点时也能对齐。
    /// </summary>
    public static void AppendStrainFreeProc(StringBuilder sb)
    {
        ArgumentNullException.ThrowIfNull(sb);
        sb.AppendLine("# strain-free birth: new soil nodes copy the mean displacement of nodes already in the mesh");
        sb.AppendLine("proc geo2d_born_match {eles known} {");
        sb.AppendLine("  global _geoUx _geoUy");
        sb.AppendLine("  set guard 0");
        sb.AppendLine("  while {$guard < 30} {");
        sb.AppendLine("    incr guard");
        sb.AppendLine("    set progressed 0");
        sb.AppendLine("    foreach ele $eles {");
        sb.AppendLine("      set knownHere {}");
        sb.AppendLine("      set newHere {}");
        sb.AppendLine("      foreach n $ele {");
        sb.AppendLine("        if {[lsearch -exact $known $n] >= 0} {");
        sb.AppendLine("          lappend knownHere $n");
        sb.AppendLine("        } else {");
        sb.AppendLine("          lappend newHere $n");
        sb.AppendLine("        }");
        sb.AppendLine("      }");
        sb.AppendLine("      if {[llength $knownHere] == 0 || [llength $newHere] == 0} { continue }");
        sb.AppendLine("      set ux 0.0");
        sb.AppendLine("      set uy 0.0");
        sb.AppendLine("      set gux 0.0");
        sb.AppendLine("      set guy 0.0");
        sb.AppendLine("      set ng 0");
        sb.AppendLine("      foreach n $knownHere {");
        sb.AppendLine("        set ux [expr {$ux + [nodeDisp $n 1]}]");
        sb.AppendLine("        set uy [expr {$uy + [nodeDisp $n 2]}]");
        sb.AppendLine("        if {[info exists _geoUx($n)] && [info exists _geoUy($n)]} {");
        sb.AppendLine("          incr ng");
        sb.AppendLine("          set gux [expr {$gux + $_geoUx($n)}]");
        sb.AppendLine("          set guy [expr {$guy + $_geoUy($n)}]");
        sb.AppendLine("        }");
        sb.AppendLine("      }");
        sb.AppendLine("      set k [llength $knownHere]");
        sb.AppendLine("      set ux [expr {$ux / double($k)}]");
        sb.AppendLine("      set uy [expr {$uy / double($k)}]");
        sb.AppendLine("      set hasg [expr {$ng == $k}]");
        sb.AppendLine("      if {$hasg} {");
        sb.AppendLine("        set gux [expr {$gux / double($k)}]");
        sb.AppendLine("        set guy [expr {$guy / double($k)}]");
        sb.AppendLine("      }");
        sb.AppendLine("      foreach n $newHere {");
        sb.AppendLine("        setNodeDisp $n 1 $ux -commit");
        sb.AppendLine("        setNodeDisp $n 2 $uy -commit");
        sb.AppendLine("        if {$hasg} {");
        sb.AppendLine("          set _geoUx($n) $gux");
        sb.AppendLine("          set _geoUy($n) $guy");
        sb.AppendLine("        }");
        sb.AppendLine("        lappend known $n");
        sb.AppendLine("        set progressed 1");
        sb.AppendLine("      }");
        sb.AppendLine("    }");
        sb.AppendLine("    if {!$progressed} { break }");
        sb.AppendLine("  }");
        sb.AppendLine("  puts \"BORN_STRAIN_FREE guard=$guard\"");
        sb.AppendLine("}");
    }

    /// <summary>
    /// 本阶段新单元：用仍在网格中的旧节点位移初始化新节点。没有旧节点时不写。
    /// </summary>
    public static void AppendStrainFreeCall(
        StringBuilder sb,
        IEnumerable<int> born,
        Func<int, IReadOnlyList<int>?> connOf,
        IReadOnlySet<int> knownNodes)
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(born);
        ArgumentNullException.ThrowIfNull(connOf);
        ArgumentNullException.ThrowIfNull(knownNodes);
        if (knownNodes.Count == 0) return;

        var eles = new List<string>();
        foreach (var etag in born.OrderBy(x => x))
        {
            var conn = connOf(etag);
            if (conn == null || conn.Count == 0) continue;
            var hasOld = false;
            var hasNew = false;
            foreach (var n in conn)
            {
                if (knownNodes.Contains(n)) hasOld = true;
                else hasNew = true;
            }
            if (!hasOld || !hasNew) continue;
            eles.Add("{" + string.Join(" ", conn) + "}");
        }
        if (eles.Count == 0) return;

        var known = string.Join(" ", knownNodes.OrderBy(x => x));
        sb.AppendLine("geo2d_born_match [list " + string.Join(" ", eles) + "] [list " + known + "]");
    }
}
