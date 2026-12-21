using System.Text;

namespace Geo2D.App.Services;

/// <summary>
/// 平面应变土体 ndf=2（ux, uy）与梁 ndf=3（ux, uy, rz）共存时的 Tcl 约定。
/// <list type="bullet">
/// <item>土节点按 <c>model basic -ndm 2 -ndf 2</c> 建，quad/tri31 只用平动。</item>
/// <item>梁在 <c>ndf 3</c> 下建孪生节点（STRUCT_NODE_BASE+n），<c>elasticBeamColumn</c> 用转角。</item>
/// <item><c>equalDOF soil twin 1 2</c> 只耦合平动，rz 留在梁上。</item>
/// <item>有 equalDOF 时不能用 <c>constraints Plain</c>。
/// Transformation 按统一 ndf 组 C 阵，混 2/3 时会 ACCESS_VIOLATION。</item>
/// <item>混 ndf 求解对齐 DP 带梁开挖：BandGeneral + RCM + Penalty + Newton，有限步长 LoadControl。
/// HS 禁止 <c>LoadControl 0.0</c>（插件在零增量 Newton 上会 ACCESS_VIOLATION）。</item>
/// </list>
/// </summary>
public static class TclMixedDof
{
    /// <summary>混 ndf + equalDOF 用的罚函数（与 HS 固结算例同量级，避免 1e18 把刚度淹没）。</summary>
    public const string PenaltyLine = "constraints Penalty 1.0e12 1.0e12";

    /// <summary>同 ndf 多点约束（弹簧、强制位移、渗流）。</summary>
    public const string TransformationLine = "constraints Transformation";

    /// <summary>无 MP 约束。</summary>
    public const string PlainLine = "constraints Plain";

    /// <summary>混 ndf 编号：与 DP 施工阶段相同（RCM + BandGeneral 已能算通带梁开挖）。</summary>
    public const string MixedNumbererLine = "numberer RCM";

    /// <summary>混 ndf 求解器。没有接触时仍是 BandGeneral，本常量不因接触而改掉。</summary>
    public const string MixedSystemLine = "system BandGeneral";

    /// <summary>只有本工程真有接触单元时才换非对称求解器。创建失败不得退回 BandGeneral。</summary>
    public static string SystemLine(bool asymmetricContact) =>
        asymmetricContact ? "system UmfPack" : MixedSystemLine;

    /// <summary>
    /// 混 ndf 收敛准则。Penalty 下 <c>NormDispIncr</c> 会把 Δu≈0 判成收敛，
    /// 开挖不平衡力不进入梁，弯矩/剪力全 0。
    /// </summary>
    public const string MixedTestLine = "test NormUnbalance 1.0e3 200 1";

    /// <summary>纯土体（同 ndf）位移增量准则。</summary>
    public const string DispIncrTestLine = "test NormDispIncr 0.0001 100 0";

    /// <summary>写出收敛准则。给出分析工况准则时，混自由度也使用它，不另换一套容差。</summary>
    public static string TestLine(TclStructElems.Plan? plan, string? convTest = null, double? convTol = null, int? convIter = null) =>
        convTest != null || convTol != null || convIter != null
            ? TclConvergence.Line(convTest, convTol ?? TclConvergence.DefaultTol, convIter ?? TclConvergence.DefaultIter)
            : HasMixedNdf(plan)
                ? MixedTestLine
                : DispIncrTestLine;

    /// <summary>
    /// 产品写出用的准则。混自由度且工况没有显式准则时用 <see cref="MixedTestLine"/>，
    /// 避免 Penalty 下位移增量把开挖不平衡力判成已收敛。用户写了工况准则时仍用那一条。
    /// </summary>
    public static string SolveTestLine(bool mixedNdf, bool explicitCriterion, string? test, double tol, int iter) =>
        mixedNdf && !explicitCriterion ? MixedTestLine : TclConvergence.Line(test, tol, iter);

    /// <summary>写出一次 <c>analyze</c>。失败不换算法。</summary>
    public static void EmitAnalyze(StringBuilder sb, int nsteps)
    {
        ArgumentNullException.ThrowIfNull(sb);
        nsteps = Math.Max(nsteps, 1);
        sb.AppendLine($"set ok [analyze {nsteps}]");
    }

    /// <summary>是否存在 ndf=3 梁孪生（与土 ndf=2 混用）。</summary>
    public static bool HasMixedNdf(TclStructElems.Plan? plan) =>
        plan is { HasTwins: true };

    /// <summary>
    /// 需要多点约束处理器（equalDOF / p-y / 弹簧 / 强制位移）。
    /// line_spring 已在 Apply 里并进同一弹簧列表，调用方用 Springs.Count 即可覆盖纯线弹性工程。
    /// </summary>
    public static bool NeedsMpHandler(
        TclStructElems.Plan? plan,
        bool springsOrDisps = false) =>
        HasMixedNdf(plan) || plan is { HasPy: true } || springsOrDisps;

    /// <summary>
    /// 写出 <c>constraints …</c>：混 ndf → Penalty；仅同 ndf MP → Transformation；否则 Plain。
    /// </summary>
    public static string ConstraintsLine(
        TclStructElems.Plan? plan,
        bool springsOrDisps = false)
    {
        if (HasMixedNdf(plan) || plan is { HasPy: true })
            return PenaltyLine;
        if (springsOrDisps)
            return TransformationLine;
        return PlainLine;
    }
}
