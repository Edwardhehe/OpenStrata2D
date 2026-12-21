using System.Text;

namespace Geo2D.App.Services;

/// <summary>
/// 阶段末把 OpenSees 单元响应写成文本，供 C# 填 post.json。
/// 土体：<c>eleResponse stresses</c> 积分点平均 → <c>etag sxx syy sxy</c>。
/// 结构：<c>localForce</c>（梁 6 分量 / 桁架轴向）→ <c>etag f1 f2 …</c>。
/// </summary>
public static class TclResultDump
{
    /// <summary>阶段名作为 Tcl 双引号字符串中的单行文本输出，保留方括号、美元符号等原始字符。</summary>
    internal static string EscapeLabel(string text)
    {
        var escaped = new StringBuilder();
        foreach (var c in text)
        {
            switch (c)
            {
                case '\r' or '\n': escaped.Append(' '); break;
                case '\\' or '"' or '$' or '[': escaped.Append('\\').Append(c); break;
                case < ' ' or > '~': escaped.Append($"\\u{(int)c:x4}"); break;
                default: escaped.Append(c); break;
            }
        }
        return escaped.ToString();
    }

    /// <summary>
    /// 写出土体应力。梁/桁架/零长度没有 stresses 时 catch 跳过，避免把结构单元写进 gp。
    /// 四节点 quad 为 4 积分点×3 分量，此处对积分点取算术平均（与弹性、摩尔-库仑静力一致）。
    /// </summary>
    public static void EmitAveragedStress(StringBuilder sb, string fileName)
    {
        ArgumentNullException.ThrowIfNull(sb);
        if (string.IsNullOrWhiteSpace(fileName))
            throw new ArgumentException("应力文件名不能为空。", nameof(fileName));

        sb.AppendLine($"set fs [open \"{fileName}\" w]");
        sb.AppendLine("foreach e [getEleTags] {");
        sb.AppendLine("  if {[catch {set s [eleResponse $e stresses]}]} { continue }");
        sb.AppendLine("  if {[llength $s] >= 3} {");
        sb.AppendLine("    set n [expr {[llength $s] / 3}]");
        sb.AppendLine("    set sxx 0.0; set syy 0.0; set sxy 0.0");
        sb.AppendLine("    for {set i 0} {$i < $n} {incr i} {");
        sb.AppendLine("      set sxx [expr {$sxx + [lindex $s [expr {3*$i}]]}]");
        sb.AppendLine("      set syy [expr {$syy + [lindex $s [expr {3*$i+1}]]}]");
        sb.AppendLine("      set sxy [expr {$sxy + [lindex $s [expr {3*$i+2}]]}]");
        sb.AppendLine("    }");
        sb.AppendLine("    puts $fs \"$e [expr {$sxx/$n}] [expr {$syy/$n}] [expr {$sxy/$n}]\"");
        sb.AppendLine("  }");
        sb.AppendLine("}");
        sb.AppendLine("close $fs");
        sb.AppendLine("puts STRESS_FILE_OK");
    }

    /// <summary>
    /// 写出结构局部内力。<c>eleResponse localForce</c> 给出梁 6 分量或桁架轴力。
    /// 土体没有该响应时跳过。
    /// </summary>
    public static void EmitLocalForces(StringBuilder sb, string fileName)
    {
        ArgumentNullException.ThrowIfNull(sb);
        if (string.IsNullOrWhiteSpace(fileName))
            throw new ArgumentException("内力文件名不能为空。", nameof(fileName));

        sb.AppendLine($"set ff [open \"{fileName}\" w]");
        sb.AppendLine("foreach e [getEleTags] {");
        sb.AppendLine("  if {[catch {set f [eleResponse $e localForce]}]} { continue }");
        sb.AppendLine("  if {[llength $f] >= 2} {");
        sb.AppendLine("    puts $ff \"$e $f\"");
        sb.AppendLine("  }");
        sb.AppendLine("}");
        sb.AppendLine("close $ff");
        sb.AppendLine("puts FORCE_FILE_OK");
    }

    /// <summary>
    /// 写出 DP 积分点状态：<c>etag g sxx syy sxy I1 ns</c>。
    /// <c>eleResponse material $g state</c> 失败（梁/HS）时 I1=ns=0，C# 再按 Mohr-Coulomb 补屈服。
    /// </summary>
    public static void EmitPlastic(StringBuilder sb, string fileName)
    {
        ArgumentNullException.ThrowIfNull(sb);
        if (string.IsNullOrWhiteSpace(fileName))
            throw new ArgumentException("塑性文件名不能为空。", nameof(fileName));

        sb.AppendLine($"set fp [open \"{fileName}\" w]");
        sb.AppendLine("foreach e [getEleTags] {");
        sb.AppendLine("  if {[catch {set s [eleResponse $e stresses]}]} { continue }");
        sb.AppendLine("  set ng [expr {[llength $s] / 3}]");
        sb.AppendLine("  if {$ng < 1} { continue }");
        sb.AppendLine("  for {set g 1} {$g <= $ng} {incr g} {");
        sb.AppendLine("    set i0 [expr {3*($g-1)}]");
        sb.AppendLine("    set sxx [lindex $s $i0]");
        sb.AppendLine("    set syy [lindex $s [expr {$i0+1}]]");
        sb.AppendLine("    set sxy [lindex $s [expr {$i0+2}]]");
        sb.AppendLine("    set I1 0.0; set ns 0.0");
        sb.AppendLine("    if {![catch {set st [eleResponse $e material $g state]}]} {");
        sb.AppendLine("      if {[llength $st] >= 2} {");
        sb.AppendLine("        set I1 [lindex $st 0]");
        sb.AppendLine("        set ns [lindex $st 1]");
        sb.AppendLine("      }");
        sb.AppendLine("    }");
        sb.AppendLine("    puts $fp \"$e $g $sxx $syy $sxy $I1 $ns\"");
        sb.AppendLine("  }");
        sb.AppendLine("}");
        sb.AppendLine("close $fp");
        sb.AppendLine("puts PLASTIC_FILE_OK");
    }
}
