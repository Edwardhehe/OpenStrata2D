using System.Globalization;
using System.Text;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 连续体网格：各力学/渗流 Writer 共用的节点表、逆时针连接、平面实体单元行。
/// 材料和分析命令仍由各 Writer 自己写。
/// </summary>
public static class TclMesh
{
    /// <summary>四节点平面单元种类（三节点一律 <c>tri31</c>）。</summary>
    public enum QuadKind
    {
        /// <summary><c>element quad … thick PlaneStrain mid</c>（DP/MC/HS）。</summary>
        Quad,
        /// <summary><c>element SSPquad … mid PlaneStrain thick</c>（弹性）。</summary>
        SspQuad,
        /// <summary><c>element enhancedQuad … thick PlaneStrain mid</c>（模态一致质量）。</summary>
        EnhancedQuad,
    }

    /// <summary>网格三表为空则抛错。<paramref name="thenWhat"/> 接在「入库后再」后面，保留各路径原文。</summary>
    public static void RequireNonEmpty(MeshTablesData mesh, string thenWhat)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        if (mesh.Nodes.Count == 0 || mesh.Elements.Count == 0)
            throw new InvalidOperationException(
                "网格表为空（mesh_nodes/mesh_elements）。请先划分网格并入库后再" + thenWhat);
    }

    /// <summary>把 mesh_nodes 填进 Writer 的节点坐标表。</summary>
    public static void FillPoints(
        IDictionary<int, (double X, double Y)> points,
        MeshTablesData mesh)
    {
        ArgumentNullException.ThrowIfNull(points);
        ArgumentNullException.ThrowIfNull(mesh);
        foreach (var n in mesh.Nodes)
            points[n.Id] = (n.X, n.Y);
    }

    /// <summary>单元节点，OpenSees 要求的逆时针。</summary>
    public static int[] Conn(
        MeshElementRow e,
        IReadOnlyDictionary<int, (double X, double Y)> points)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(points);
        IReadOnlyList<int> raw = e.N4 is int n4
            ? new[] { e.N1, e.N2, e.N3, n4 }
            : new[] { e.N1, e.N2, e.N3 };
        return TclElementOrder.CounterClockwise(raw, points);
    }

    /// <summary>写出一个 <c>node tag x y</c>（施工阶段按需补节点）。</summary>
    public static void EmitNode(
        StringBuilder sb, int tag, double x, double y, CultureInfo? inv = null)
    {
        ArgumentNullException.ThrowIfNull(sb);
        inv ??= CultureInfo.InvariantCulture;
        sb.AppendLine(string.Create(inv, $"node {tag} {x:G8} {y:G8}"));
    }

    /// <summary>按节点号升序写出 <c>node tag x y</c>。</summary>
    public static void EmitNodes(
        StringBuilder sb,
        IReadOnlyDictionary<int, (double X, double Y)> points,
        CultureInfo? inv = null)
    {
        ArgumentNullException.ThrowIfNull(sb);
        ArgumentNullException.ThrowIfNull(points);
        inv ??= CultureInfo.InvariantCulture;
        foreach (var (tag, (x, y)) in points.OrderBy(kv => kv.Key))
            sb.AppendLine(string.Create(inv, $"node {tag} {x:G8} {y:G8}"));
    }

    /// <summary>写出一个平面土体单元。三节点一律 tri31；四节点按 <paramref name="quad"/>。</summary>
    /// <param name="bodyFx">单元体力 x 分量（单位体积力，kN/m³；负号与重力方向一致）。</param>
    /// <param name="bodyFy">单元体力 y 分量（自重取 −ρg）。<paramref name="quad"/> 为
    /// <see cref="QuadKind.EnhancedQuad"/> 或两者皆 0 时不写体力。</param>
    public static void EmitSolidElement(
        StringBuilder sb,
        int etag,
        IReadOnlyList<int> conn,
        double thickness,
        int mid,
        QuadKind quad,
        CultureInfo? inv = null,
        double bodyFx = 0.0,
        double bodyFy = 0.0)
    {
        ArgumentNullException.ThrowIfNull(sb);
        sb.AppendLine(SolidElementLine(etag, conn, thickness, mid, quad, inv, bodyFx, bodyFy));
    }

    /// <summary>
    /// 平面土体单元 Tcl 行（不含换行）。
    /// 签名顺序按 OpenSees 源码：<c>quad</c> 为 <c>tag i j k l thk type matTag pressure rho b1 b2</c>；
    /// <c>SSPquad</c> 为 <c>tag i j k l matTag type thk b1 b2</c>；
    /// <c>tri31</c> 为 <c>tag i j k thk type matTag pressure rho b1 b2</c>（恰好 11 个剩余参数才读体力）。
    /// 体力（<c>b1 b2</c>）写在单元上时，自重随单元生死自动加减，无需节点力与释放力坡道；
    /// <c>enhancedQuad</c> 不支持体力，只能留 0 并由调用方拒绝。
    /// </summary>
    public static string SolidElementLine(
        int etag,
        IReadOnlyList<int> conn,
        double thickness,
        int mid,
        QuadKind quad,
        CultureInfo? inv = null,
        double bodyFx = 0.0,
        double bodyFy = 0.0)
    {
        ArgumentNullException.ThrowIfNull(conn);
        var culture = inv ?? CultureInfo.InvariantCulture;
        var body3 = BodySuffix(culture, bodyFx, bodyFy, placeholders: true);
        var bodySsp = BodySuffix(culture, bodyFx, bodyFy, placeholders: false);
        if (conn.Count == 3)
            return string.Create(culture,
                $"element tri31 {etag} {conn[0]} {conn[1]} {conn[2]} {thickness:G8} PlaneStrain {mid}{body3}");
        if (conn.Count != 4)
            throw new InvalidOperationException($"单元 {etag} 不支持 nnode={conn.Count}");
        return quad switch
        {
            // SSPquad 的签名是 `... matTag type thk b1 b2`，体力紧接厚度，没有 pressure/rho 占位。
            QuadKind.SspQuad => string.Create(culture,
                $"element SSPquad {etag} {conn[0]} {conn[1]} {conn[2]} {conn[3]} {mid} PlaneStrain {thickness:G8}{bodySsp}"),
            // enhancedQuad 只接受 `... thk type matTag`，没有体力位；调用方须保证两个分量为 0。
            QuadKind.EnhancedQuad => string.Create(culture,
                $"element enhancedQuad {etag} {conn[0]} {conn[1]} {conn[2]} {conn[3]} {thickness:G8} PlaneStrain {mid}"),
            _ => string.Create(culture,
                $"element quad {etag} {conn[0]} {conn[1]} {conn[2]} {conn[3]} {thickness:G8} PlaneStrain {mid}{body3}"),
        };
    }

    /// <summary>
    /// 体力分量后缀。两分量皆 0 时返回空串（保持旧行文与既有测试断言）。
    /// <paramref name="placeholders"/> 为真时补 <c>0.0 0.0</c> 占位 pressure 与 rho
    /// ——<c>quad</c> / <c>tri31</c> 的签名是 <c>... matTag pressure rho b1 b2</c>；
    /// <c>SSPquad</c> 是 <c>... thk b1 b2</c>，不需要占位。
    /// </summary>
    private static string BodySuffix(CultureInfo inv, double bodyFx, double bodyFy, bool placeholders)
    {
        if (bodyFx == 0.0 && bodyFy == 0.0) return string.Empty;
        return placeholders
            ? string.Create(inv, $" 0.0 0.0 {bodyFx:G8} {bodyFy:G8}")
            : string.Create(inv, $" {bodyFx:G8} {bodyFy:G8}");
    }
}
