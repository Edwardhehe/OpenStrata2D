using System.Text.Json;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 求解目标 → 工况系数（对齐胖脚本 target_factors）。
/// 'all' = 全部工况×1；'case:N'；'combo:N'。
/// </summary>
public static class LoadTargetFactors
{
    public static Dictionary<long, double> Resolve(ProjectData project, string? target)
    {
        ArgumentNullException.ThrowIfNull(project);
        var t = string.IsNullOrWhiteSpace(target) ? "all" : target.Trim();
        var cases = project.Cases ?? new List<LoadCaseModel>();
        if (t.Equals("all", StringComparison.OrdinalIgnoreCase))
            return cases.ToDictionary(c => c.Id, _ => 1.0);

        var kind = t;
        var num = "";
        var ix = t.IndexOf(':');
        if (ix >= 0)
        {
            kind = t[..ix];
            num = t[(ix + 1)..];
        }

        if (kind.Equals("case", StringComparison.OrdinalIgnoreCase)
            && long.TryParse(num, out var cid))
            return new Dictionary<long, double> { [cid] = 1.0 };

        if (kind.Equals("combo", StringComparison.OrdinalIgnoreCase)
            && long.TryParse(num, out var cbid))
        {
            var f = new Dictionary<long, double>();
            foreach (var cb in project.Combos ?? Enumerable.Empty<LoadComboModel>())
            {
                if (cb.Id != cbid) continue;
                foreach (var (caseId, fac) in cb.ParseItems())
                    f[caseId] = f.GetValueOrDefault(caseId) + fac;
                return f;
            }
            throw new InvalidOperationException($"未知荷载组合 combo:{cbid}");
        }

        throw new InvalidOperationException($"未知求解目标 {t}");
    }

    /// <summary>
    /// 按系数过滤/缩放荷载与约束，写入 <paramref name="dst"/>。
    /// 荷载：无 CaseId 或系数≈0 则跳过（对齐胖脚本 case_nodal_loads / factors.get）。
    /// 约束：disp 按工况缩放；fixed/spring/fix_* 常驻不按工况过滤。
    /// </summary>
    public static void ApplyScaled(
        ProjectData src,
        ProjectData dst,
        IReadOnlyDictionary<long, double> factors)
    {
        ArgumentNullException.ThrowIfNull(src);
        ArgumentNullException.ThrowIfNull(dst);
        ArgumentNullException.ThrowIfNull(factors);

        dst.Loads.Clear();
        foreach (var ld in src.Loads ?? Enumerable.Empty<LoadModel>())
        {
            if (ld.CaseId is not long cid) continue;
            if (!factors.TryGetValue(cid, out var fac) || Math.Abs(fac) < 1e-15)
                continue;
            dst.Loads.Add(ScaleLoad(ld, fac));
        }

        dst.Constraints.Clear();
        foreach (var c in src.Constraints ?? Enumerable.Empty<ConstraintModel>())
        {
            var typ = (c.Type ?? "").Trim();
            if (typ.Equals("disp", StringComparison.OrdinalIgnoreCase)
                || typ.Equals("displacement", StringComparison.OrdinalIgnoreCase))
            {
                double fac;
                if (c.CaseId is long cid)
                {
                    if (!factors.TryGetValue(cid, out fac) || Math.Abs(fac) < 1e-15)
                        continue;
                }
                else
                    fac = 1.0;
                dst.Constraints.Add(ScaleConstraint(c, fac));
            }
            else
                dst.Constraints.Add(Clone(c));
        }
    }

    public static LoadModel ScaleLoad(LoadModel ld, double fac)
    {
        var n = Clone(ld);
        if (Math.Abs(fac - 1.0) < 1e-15) return n;
        // 求解器在荷载分量为空时采用默认值。先展开默认值，避免组合系数被跳过。
        if (string.Equals(n.Type, "gravity", StringComparison.OrdinalIgnoreCase))
            n.Gy ??= -TclHsStagedWriter.DefaultG;
        if (string.Equals(n.Type, "hydrostatic", StringComparison.OrdinalIgnoreCase))
            n.GammaW ??= TclNodalLoads.DefaultGammaW;
        if (n.Q1.HasValue) n.Q1 *= fac;
        if (n.Q2.HasValue) n.Q2 *= fac;
        if (n.Fx.HasValue) n.Fx *= fac;
        if (n.Fy.HasValue) n.Fy *= fac;
        if (n.Magnitude.HasValue) n.Magnitude *= fac;
        if (n.Gx.HasValue) n.Gx *= fac;
        if (n.Gy.HasValue) n.Gy *= fac;
        if (n.Kh.HasValue) n.Kh *= fac;
        if (n.Kv.HasValue) n.Kv *= fac;
        if (n.GammaW.HasValue) n.GammaW *= fac;
        return n;
    }

    public static ConstraintModel ScaleConstraint(ConstraintModel c, double fac)
    {
        var n = Clone(c);
        if (Math.Abs(fac - 1.0) < 1e-15) return n;
        var typ = (n.Type ?? "").Trim();
        if (typ.Equals("spring", StringComparison.OrdinalIgnoreCase))
        {
            if (n.Kx.HasValue) n.Kx *= fac;
            if (n.Ky.HasValue) n.Ky *= fac;
        }
        else if (typ.Equals("disp", StringComparison.OrdinalIgnoreCase)
                 || typ.Equals("displacement", StringComparison.OrdinalIgnoreCase))
        {
            if (n.Ux.HasValue) n.Ux *= fac;
            if (n.Uy.HasValue) n.Uy *= fac;
        }
        return n;
    }

    private static T Clone<T>(T x) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(x))!;
}
