using System.Globalization;
using System.Text;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 静力迭代的三条绝对收敛准则，对应 OpenSees <c>test</c>。
/// 当前分析工况上的选择写入 Tcl；未设置时用位移增量 0.0001、100 次。
/// </summary>
public static class TclConvergence
{
    public const string Unbalance = "NormUnbalance";
    public const string DispIncr = "NormDispIncr";
    public const string Energy = "EnergyIncr";

    public const string DefaultTest = DispIncr;
    public const double DefaultTol = 0.0001;
    public const int DefaultIter = 100;

    /// <summary>只接受三条绝对准则，其它名字回到位移增量。</summary>
    public static string Normalize(string? test) => test switch
    {
        Unbalance => Unbalance,
        DispIncr => DispIncr,
        Energy => Energy,
        _ => DefaultTest
    };

    /// <summary>当前分析工况上的准则；没有工况时用默认。</summary>
    public static (string Test, double Tol, int Iter) Read(ProjectData? project)
    {
        var ac = Active(project);
        if (ac == null)
            return (DefaultTest, DefaultTol, DefaultIter);
        var tol = ac.ConvTol > 0 && !double.IsNaN(ac.ConvTol) && !double.IsInfinity(ac.ConvTol)
            ? ac.ConvTol : DefaultTol;
        var iter = ac.ConvIter > 0 ? ac.ConvIter : DefaultIter;
        return (Normalize(ac.ConvTest), tol, iter);
    }

    /// <summary>
    /// 当前工况是否偏离默认收敛准则。
    /// 无 Active 工况、准则名为空，或仍是位移增量 0.0001 / 100 次时为 false。
    /// 写出 Tcl 时仍使用 <see cref="Read"/> 的结果，默认也与界面一致。
    /// </summary>
    public static bool IsExplicit(ProjectData? project) => IsExplicit(Active(project));

    /// <summary>工况上的 Conv* 是否偏离默认。空或默认三元组视为未指定。</summary>
    public static bool IsExplicit(AnalysisCaseModel? ac)
    {
        if (ac == null || string.IsNullOrWhiteSpace(ac.ConvTest)) return false;
        if (ac.ConvTol <= 0 || double.IsNaN(ac.ConvTol) || double.IsInfinity(ac.ConvTol)) return false;
        if (ac.ConvIter <= 0) return false;
        var tolSame = Math.Abs(ac.ConvTol - DefaultTol) <= DefaultTol * 1e-6;
        return Normalize(ac.ConvTest) != DefaultTest || !tolSame || ac.ConvIter != DefaultIter;
    }

    static AnalysisCaseModel? Active(ProjectData? project)
    {
        if (project?.ActiveAnalysisCaseId is not long id) return null;
        return project.AnalysisCases.FirstOrDefault(c => c.Id == id);
    }

    /// <summary>一行 <c>test Norm… tol iter 0</c>。默认容差写成 <c>0.0001</c>。</summary>
    public static string Line(string? test, double tol, int iter)
    {
        var name = Normalize(test);
        if (tol <= 0 || double.IsNaN(tol) || double.IsInfinity(tol)) tol = DefaultTol;
        if (iter < 1) iter = DefaultIter;
        var tolText = Math.Abs(tol - DefaultTol) <= 1e-15 ? "0.0001" : tol.ToString("G8", CultureInfo.InvariantCulture);
        return string.Create(CultureInfo.InvariantCulture, $"test {name} {tolText} {iter} 0");
    }

    /// <summary>
    /// 打印 <c>analyze</c> 的返回码。非 0 时立刻 <c>exit $ok</c>，不写结果、不进入下一阶段。
    /// </summary>
    public static void EmitStopUnlessConverged(StringBuilder sb)
    {
        ArgumentNullException.ThrowIfNull(sb);
        sb.AppendLine("puts \"ANALYZE_RC=$ok\"");
        sb.AppendLine("flush stdout");
        sb.AppendLine("flush stderr");
        sb.AppendLine("if {$ok != 0} { exit $ok }");
    }
}
