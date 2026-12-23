using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 施工阶段边界：包围盒始终有效；约束表按阶段激活集写入 fix / 弹簧 / 强制位移。
/// 位移清零只改后续位移文件的参考零点，不调用 Domain <c>reset</c>（那会把应力退回初始应力）。
/// </summary>
public static class TclStageBoundary
{
    /// <summary>
    /// 把包围盒与本阶段仍激活的约束写入 <paramref name="fix"/> / <paramref name="springs"/> / <paramref name="disps"/>。
    /// </summary>
    public static void CopyActive(
        IDictionary<int, (int FixUx, int FixUy)> fix,
        ICollection<(int Node, double Kx, double Ky)> springs,
        IDictionary<(int Node, int Dof), double> disps,
        IReadOnlyDictionary<int, (int FixUx, int FixUy)> boxFix,
        ProjectData project,
        MeshTablesData mesh,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        double thickness,
        IReadOnlySet<long> activeConstraintIds,
        ICollection<string>? warnings = null)
    {
        ArgumentNullException.ThrowIfNull(fix);
        ArgumentNullException.ThrowIfNull(springs);
        ArgumentNullException.ThrowIfNull(disps);
        ArgumentNullException.ThrowIfNull(boxFix);
        ArgumentNullException.ThrowIfNull(activeConstraintIds);
        foreach (var kv in boxFix)
            fix[kv.Key] = kv.Value;
        TclConstraints.Apply(fix, springs, disps, project, mesh, points, thickness, activeConstraintIds, warnings);
    }

    /// <summary>本阶段开始前记下位移参考。之后写出的位移减去它。</summary>
    public static void EmitResetBaseline(StringBuilder sb, bool subtractGeo)
    {
        ArgumentNullException.ThrowIfNull(sb);
        sb.AppendLine("foreach n [getNodeTags] {");
        if (subtractGeo)
        {
            sb.AppendLine("  if {[info exists _geoUx($n)]} {");
            sb.AppendLine("    set _rstUx($n) [expr {[nodeDisp $n 1] - $_geoUx($n)}]");
            sb.AppendLine("    set _rstUy($n) [expr {[nodeDisp $n 2] - $_geoUy($n)}]");
            sb.AppendLine("  } else {");
            sb.AppendLine("    set _rstUx($n) [nodeDisp $n 1]");
            sb.AppendLine("    set _rstUy($n) [nodeDisp $n 2]");
            sb.AppendLine("  }");
        }
        else
        {
            sb.AppendLine("  set _rstUx($n) [nodeDisp $n 1]");
            sb.AppendLine("  set _rstUy($n) [nodeDisp $n 2]");
        }
        sb.AppendLine("}");
        sb.AppendLine("puts {STAGE_RESET_DISP}");
    }

    /// <summary>在已有 <c>_ux</c>/<c>_uy</c> 上减去位移清零参考。</summary>
    public static void EmitResetSubtract(StringBuilder sb, string indent = "  ")
    {
        ArgumentNullException.ThrowIfNull(sb);
        sb.AppendLine($"{indent}if {{[info exists _rstUx($n)]}} {{ set _ux [expr {{$_ux - $_rstUx($n)}}]; set _uy [expr {{$_uy - $_rstUy($n)}}] }}");
    }

    /// <summary>跨阶段跟踪已经写出的 fix 与地面弹簧，按本阶段激活集增删。</summary>
    public sealed class Runtime
    {
        private readonly Dictionary<int, (int Ux, int Uy)> _fix = new();
        /// <summary>每个土节点上当前还在的地面弹簧单元。第一期全球刚度通常一条，拆除时按列表拆光。</summary>
        private readonly Dictionary<int, List<int>> _springEle = new();
        private readonly Dictionary<int, (double Kx, double Ky)> _springK = new();
        private int _nextMat = TclConstraints.MatTag0;
        private int _nextEle = TclConstraints.EleTag0;

        /// <summary>节点刚创建并已写出 <c>fix</c> 时登记，避免本阶段再写一次。</summary>
        public void NoteFix(int node, int ux, int uy)
        {
            if (ux == 0 && uy == 0) _fix.Remove(node);
            else _fix[node] = (ux, uy);
        }

        /// <summary>节点即将删除：先拆光它的全部地面弹簧单元，再删地节点。</summary>
        public void DetachNode(StringBuilder sb, int node)
        {
            ArgumentNullException.ThrowIfNull(sb);
            RemoveSprings(sb, node);
            _fix.Remove(node);
        }

        /// <summary>拆掉该土节点已登记的全部 zeroLength，再删地节点。不写 setNodeDisp。</summary>
        private void RemoveSprings(StringBuilder sb, int node)
        {
            if (!_springEle.TryGetValue(node, out var tags)) return;
            foreach (var et in tags)
                sb.AppendLine($"if {{[lsearch -exact [getEleTags] {et}] >= 0}} {{ remove element {et} }}");
            var gn = (TclConstraints.GroundNodeBase + node).ToString(CultureInfo.InvariantCulture);
            sb.AppendLine($"catch {{remove sp {gn} 1}}");
            sb.AppendLine($"catch {{remove sp {gn} 2}}");
            sb.AppendLine($"catch {{remove node {gn}}}");
            _springEle.Remove(node);
            _springK.Remove(node);
        }

        /// <summary>
        /// 把现存节点的 fix / 弹簧改到本阶段激活集。
        /// 刚度变化或中途激活：拆掉旧单元和地节点，再按参考坐标重建。
        /// zeroLength 在创建瞬间把当时相对位移记为零力基准，因此不写 setNodeDisp，也不用 InitStressMaterial。
        /// </summary>
        /// <returns>本阶段实际增删或修改了固定约束、弹簧时返回 true。</returns>
        public bool Sync(
            StringBuilder sb,
            IReadOnlyDictionary<int, (int FixUx, int FixUy)> wantFix,
            IReadOnlyList<(int Node, double Kx, double Ky)> wantSprings,
            IReadOnlyDictionary<int, (double X, double Y)> points,
            ISet<int> liveNodes)
        {
            ArgumentNullException.ThrowIfNull(sb);
            ArgumentNullException.ThrowIfNull(wantFix);
            ArgumentNullException.ThrowIfNull(wantSprings);
            ArgumentNullException.ThrowIfNull(points);
            ArgumentNullException.ThrowIfNull(liveNodes);

            var changed = false;
            foreach (var n in liveNodes.OrderBy(x => x))
            {
                wantFix.TryGetValue(n, out var want);
                _fix.TryGetValue(n, out var have);
                if (want == have) continue;
                changed = true;
                if (have.Ux != 0) sb.AppendLine($"catch {{remove sp {n} 1}}");
                if (have.Uy != 0) sb.AppendLine($"catch {{remove sp {n} 2}}");
                if (want.FixUx != 0 || want.FixUy != 0)
                    sb.AppendLine($"fix {n} {want.FixUx} {want.FixUy}");
                if (want.FixUx == 0 && want.FixUy == 0) _fix.Remove(n);
                else _fix[n] = want;
            }

            var merged = new Dictionary<int, (double Kx, double Ky)>();
            foreach (var (n, kx, ky) in wantSprings)
            {
                if (!liveNodes.Contains(n)) continue;
                merged.TryGetValue(n, out var cur);
                merged[n] = (cur.Kx + kx, cur.Ky + ky);
            }

            foreach (var n in _springEle.Keys.ToList())
            {
                var same = liveNodes.Contains(n)
                    && merged.TryGetValue(n, out var wk)
                    && wk == _springK[n];
                if (same) continue;
                RemoveSprings(sb, n);
                changed = true;
            }

            var pending = new List<(int Node, double Kx, double Ky)>();
            foreach (var (n, k) in merged.OrderBy(kv => kv.Key))
            {
                if (Math.Abs(k.Kx) <= 0 && Math.Abs(k.Ky) <= 0) continue;
                if (_springK.TryGetValue(n, out var have) && have == k) continue;
                pending.Add((n, k.Kx, k.Ky));
            }
            if (pending.Count == 0) return changed;

            var ele0 = _nextEle;
            var (mt, et) = TclConstraints.EmitGroundSprings(sb, pending, points, _nextMat, _nextEle);
            _nextMat = mt;
            _nextEle = et;
            foreach (var (n, kx, ky) in pending)
            {
                // EmitGroundSprings 对每个仍有刚度的节点写一条 zeroLength。
                _springEle[n] = new List<int> { ele0++ };
                _springK[n] = (kx, ky);
            }
            return true;
        }
    }
}
