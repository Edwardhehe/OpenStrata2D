using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;

namespace Geo2D.App.Services;

/// <summary>静力与施工末阶段共用的支座反力。总反力含弹簧地节点，弹簧分项不再重复相加。</summary>
internal static class TclReactions
{
    private const string Prefix = "SUPPORT_REACTIONS ";

    public static void Emit(StringBuilder sb, IReadOnlyList<(int Node, double Kx, double Ky)> springs)
    {
        sb.AppendLine("""
            reactions
            set rx 0.0
            set ry 0.0
            set sx 0.0
            set sy 0.0
            set maxDef 0.0
            set _supports [dict create]
            foreach n [lsort -integer -unique [getFixedNodes]] {
              foreach d [getFixedDOFs $n] {
                if {$d ni {1 2}} continue
                dict set _supports [list $n $d] 1
                foreach slave [getConstrainedNodes $n] {
                  if {$d in [getConstrainedDOFs $slave $n $d]} {
                    dict set _supports [list $slave $d] 1
                  }
                }
              }
            }
            foreach nd [dict keys $_supports] {
              lassign $nd n d
              if {$d == 1} {set rx [expr {$rx + [nodeReaction $n 1]}]}
              if {$d == 2} {set ry [expr {$ry + [nodeReaction $n 2]}]}
            }
            """);
        var activeSprings = springs
            .GroupBy(s => s.Node)
            .Select(g => (Node: g.Key, X: g.Sum(s => s.Kx), Y: g.Sum(s => s.Ky)))
            .Where(s => s.X != 0 || s.Y != 0)
            .ToList();
        if (activeSprings.Count > 0)
            sb.AppendLine("foreach n [getNodeTags] {set _rnodes($n) 1}");
        foreach (var (node, x, y) in activeSprings)
        {
            var ground = TclConstraints.GroundNodeBase + node;
            var ux = x == 0 ? "0.0" : FormattableString.Invariant($"$_srx / double({x:G8})");
            var uy = y == 0 ? "0.0" : FormattableString.Invariant($"$_sry / double({y:G8})");
            sb.AppendLine($"if {{[info exists _rnodes({node})] && [info exists _rnodes({ground})]}} {{");
            sb.AppendLine($"  set _srx [nodeReaction {ground} 1]");
            sb.AppendLine($"  set _sry [nodeReaction {ground} 2]");
            sb.AppendLine("  set sx [expr {$sx + $_srx}]");
            sb.AppendLine("  set sy [expr {$sy + $_sry}]");
            sb.AppendLine($"  set maxDef [expr {{max($maxDef,hypot({ux},{uy}))}}]");
            sb.AppendLine("}");
        }
        sb.AppendLine($"puts \"{Prefix}$rx $ry $sx $sy $maxDef\"");
    }

    /// <summary>仅消费本次 OpenSees 进程输出。离线读取旧结果时，未知反力保留为空。</summary>
    public static void AddTo(JsonObject result, string? output, bool hasSprings)
    {
        if (output == null) return;
        using var reader = new StringReader(output);
        while (reader.ReadLine() is { } line)
        {
            if (!line.StartsWith(Prefix, StringComparison.Ordinal)) continue;
            var fields = line[Prefix.Length..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var v = new double[5];
            if (fields.Length != v.Length) break;
            for (var i = 0; i < fields.Length; i++)
                if (!double.TryParse(fields[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]) || !double.IsFinite(v[i]))
                    throw new InvalidDataException($"OpenSees 反力数据无效：{line}");
            result["reaction_Rx"] = v[0];
            result["reaction_Ry"] = v[1];
            if (hasSprings)
            {
                result["spring_Rx"] = v[2];
                result["spring_Ry"] = v[3];
                result["spring_max_def_m"] = v[4];
            }
            return;
        }
        throw new InvalidDataException("缺少 OpenSees 支座反力结果。");
    }
}
