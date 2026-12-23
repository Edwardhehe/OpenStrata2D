using System.Globalization;
using System.Text;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 力学 Tcl 共用的边界、荷载组装与写出。各 Writer 的材料 / analyze 仍各自负责。
/// 渗流不用本类（水头弹簧网，不是力学 fix / 节点力）。
/// </summary>
public static class TclMech
{
    /// <summary>
    /// 平面应变厚度。读 meta 键 thickness（忽略大小写）；缺省、非正或无法解析时为 1。
    /// </summary>
    public static double ReadThickness(ProjectData? project)
    {
        var raw = project?.Meta.FirstOrDefault(m =>
            string.Equals(m.Key, "thickness", StringComparison.OrdinalIgnoreCase))?.Value;
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var t) && t > 0)
            return t;
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.CurrentCulture, out t) && t > 0)
            return t;
        return 1.0;
    }

    /// <summary>
    /// 重力加速度。读 meta 键 <c>g</c>（忽略大小写）；缺省、非正或无法解析时为 9.81。
    /// </summary>
    public static double ReadGravity(ProjectData? project)
    {
        var raw = project?.Meta.FirstOrDefault(m =>
            string.Equals(m.Key, "g", StringComparison.OrdinalIgnoreCase))?.Value;
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var g) && g > 0 && double.IsFinite(g))
            return g;
        if (double.TryParse(raw, NumberStyles.Float, CultureInfo.CurrentCulture, out g) && g > 0 && double.IsFinite(g))
            return g;
        return 9.81;
    }

    /// <summary>
    /// 调用方未改默认重力时采用工程 <c>Meta["g"]</c>；显式传入非默认值时保持该值。
    /// </summary>
    public static double ResolveGravity(ProjectData? project, double g, double defaultG = 9.81)
        => Math.Abs(g - defaultG) < 1e-15 ? ReadGravity(project) : g;

    /// <summary>
    /// 包围盒 <c>Boundaries</c> + 约束表 → fix / 弹簧 / 强制位移。
    /// <paramref name="thickness"/> 只给 line_spring 使用；旧边 spring 在 Apply 内固定乘 1。
    /// </summary>
    public static void ApplyBoundaries(
        IDictionary<int, (int FixUx, int FixUy)> fix,
        ICollection<(int Node, double Kx, double Ky)> springs,
        IDictionary<(int Node, int Dof), double> disps,
        ProjectData project,
        MeshTablesData mesh,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        double thickness,
        ICollection<string>? warnings = null)
    {
        TclConstraints.ApplyBoxFixes(fix, points, project.Boundaries);
        TclConstraints.Apply(fix, springs, disps, project, mesh, points, thickness, warnings: warnings);
    }

    /// <summary>
    /// 静力共用：边界 + 自重 + 边压/水压/点力/力矩；有构件则生成结构 plan。
    /// 施工阶段请用 <see cref="ApplyBoundaries"/>，再按激活网单独施力。
    /// </summary>
    public static TclStructElems.Plan? ApplyStaticBcsAndLoads(
        ProjectData project,
        MeshTablesData mesh,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        IReadOnlyList<(int Tag, IReadOnlyList<int> Conn, long RegionId)> cells,
        IReadOnlyDictionary<long, long> regionMaterialId,
        IDictionary<int, (int FixUx, int FixUy)> fix,
        ICollection<(int Node, double Kx, double Ky)> springs,
        IDictionary<(int Node, int Dof), double> disps,
        IDictionary<int, double> loadsFx,
        IDictionary<int, double> loadsFy,
        IDictionary<int, double> loadsMz,
        double thickness,
        double g,
        Func<long, double> materialRho,
        ICollection<string>? warnings = null,
        bool includePointForces = true)
    {
        ArgumentNullException.ThrowIfNull(project);
        ApplyBoundaries(fix, springs, disps, project, mesh, points, thickness, warnings);
        TclNodalLoads.ApplyGravity(
            loadsFx, loadsFy, project.Loads, cells, points, regionMaterialId, materialRho, thickness, g);
        TclStructElems.Plan? plan = null;
        if (project.StructMembers.Count > 0)
        {
            plan = TclStructElems.BuildFromProject(project, mesh);
            // no_rot 落在梁孪生上时锁孪生 rz（土体节点无转角自由度，由 Apply 按约定跳过）。
            TclConstraints.ApplyNoRotToPlan(project, mesh, points, plan);
        }
        TclNodalLoads.ApplyEdgeHydroPoint(
            loadsFx, loadsFy, project, mesh, points, cells, thickness, includePointForces: includePointForces);
        TclNodalLoads.ApplyPointMoments(loadsMz, project, mesh, points, plan);
        return plan;
    }

    /// <summary>接触对分后只均分未指定侧别的点荷载，再并回总节点力。</summary>
    public static void ApplyContactPointLoads(
        ContactModel contact,
        MeshTablesData mesh,
        ProjectData project,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        IDictionary<int, double> loadsFx,
        IDictionary<int, double> loadsFy,
        IReadOnlyCollection<long>? onlyLoadIds = null)
    {
        var pfx = new Dictionary<int, double>();
        var pfy = new Dictionary<int, double>();
        TclNodalLoads.ApplyPointForces(pfx, pfy, project, mesh, points, onlyLoadIds);
        ContactMesh.HalveBoundaryLoads(contact, mesh, pfx, pfy);
        ContactMesh.MergeLoads(loadsFx, loadsFy, pfx, pfy);
    }

    /// <summary>写出非零 <c>fix n ux uy</c>。</summary>
    public static void EmitFixes(
        StringBuilder sb,
        IReadOnlyDictionary<int, (int FixUx, int FixUy)> fix,
        IEnumerable<string>? warnings = null)
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(fix);
        TclConstraints.EmitWarnings(sb, warnings);
        foreach (var (n, (dx, dy)) in fix.OrderBy(kv => kv.Key))
        {
            if (dx != 0 || dy != 0)
                sb.AppendLine($"fix {n} {dx} {dy}");
        }
    }

    /// <summary>结构构件 + 地面弹簧（有则写）。</summary>
    public static void EmitSupports(
        StringBuilder sb,
        TclStructElems.Plan? structs,
        IReadOnlyList<(int Node, double Kx, double Ky)> springs,
        IReadOnlyDictionary<int, (double X, double Y)> points)
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(springs);
        ArgumentNullException.ThrowIfNull(points);
        if (structs is { HasMembers: true } plan)
            TclStructElems.Emit(sb, plan, points);
        if (springs.Count > 0)
            TclConstraints.EmitGroundSprings(sb, springs, points);
    }

    /// <summary>
    /// <c>timeSeries</c> + <c>pattern Plain</c>：节点力与强制位移。
    /// </summary>
    public static void EmitLoadPattern(
        StringBuilder sb,
        string timeSeriesKind,
        IReadOnlyDictionary<int, double> loadsFx,
        IReadOnlyDictionary<int, double> loadsFy,
        IReadOnlyDictionary<int, double> loadsMz,
        IReadOnlyDictionary<(int Node, int Dof), double> disps,
        CultureInfo? inv = null,
        int seriesTag = 1,
        int patternTag = 1)
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(loadsFx);
        ArgumentNullException.ThrowIfNull(loadsFy);
        ArgumentNullException.ThrowIfNull(loadsMz);
        ArgumentNullException.ThrowIfNull(disps);
        inv ??= CultureInfo.InvariantCulture;
        var kind = string.IsNullOrWhiteSpace(timeSeriesKind) ? "Linear" : timeSeriesKind.Trim();
        sb.AppendLine($"timeSeries {kind} {seriesTag}");
        sb.AppendLine($"pattern Plain {patternTag} {seriesTag} {{");
        TclNodalLoads.AppendNodalLoadLines(sb, loadsFx, loadsFy, loadsMz, inv);
        if (disps.Count > 0)
            TclConstraints.EmitImposedDisp(sb, disps);
        sb.AppendLine("}");
    }
}
