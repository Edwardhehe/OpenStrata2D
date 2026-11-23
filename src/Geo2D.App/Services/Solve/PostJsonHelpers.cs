using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Geo2D.App.Services;

/// <summary>
/// post.json 字段拼装：与 PostData.Load / 胖脚本对齐（gp 为积分点数组，非 {sxx,syy,sxy} 对象）。
/// </summary>
public static class PostJsonHelpers
{
    /// <summary>单元形心（连接节点算术平均；缺节点则跳过）。</summary>
    public static (double Cx, double Cy) CellCentroid(
        IReadOnlyList<int> conn,
        IReadOnlyDictionary<int, (double X, double Y)> points)
    {
        double sx = 0, sy = 0;
        var n = 0;
        foreach (var id in conn)
        {
            if (!points.TryGetValue(id, out var p)) continue;
            sx += p.X;
            sy += p.Y;
            n++;
        }
        return n > 0 ? (sx / n, sy / n) : (0, 0);
    }

    /// <summary>一个积分点：[x, y, sxx, syy, txy, yield?]。</summary>
    public static JsonArray GpPoint(
        double x, double y, double sxx, double syy, double sxy, double? yield = null)
    {
        var pt = new JsonArray(x, y, sxx, syy, sxy);
        pt.Add(yield.HasValue ? JsonValue.Create(yield.Value) : null);
        return pt;
    }

    /// <summary>
    /// 单个单元的 gp 值：[[x,y,sxx,syy,txy,yield?], ...]（应力 recorder 为单元均值时写形心一点）。
    /// </summary>
    public static JsonArray GpListAt(
        double cx, double cy, double sxx, double syy, double sxy, double? yield = null)
        => new(GpPoint(cx, cy, sxx, syy, sxy, yield));

    /// <summary>
    /// 由单元连接与应力表拼装 targets.*.gp（键为单元号字符串）。
    /// </summary>
    public static JsonObject BuildGpObject(
        IReadOnlyDictionary<int, (double X, double Y)> points,
        IEnumerable<(int Tag, IReadOnlyList<int> Conn)> cells,
        IReadOnlyDictionary<int, (double Sxx, double Syy, double Sxy)> stress,
        IReadOnlyDictionary<int, double?>? yieldByElem = null)
    {
        var connByTag = cells.ToDictionary(c => c.Tag, c => c.Conn);
        var gp = new JsonObject();
        foreach (var (e, (sxx, syy, sxy)) in stress.OrderBy(k => k.Key))
        {
            double cx = 0, cy = 0;
            if (connByTag.TryGetValue(e, out var conn))
                (cx, cy) = CellCentroid(conn, points);
            double? yld = null;
            if (yieldByElem != null && yieldByElem.TryGetValue(e, out var y))
                yld = y;
            gp[e.ToString(CultureInfo.InvariantCulture)] = GpListAt(cx, cy, sxx, syy, sxy, yld);
        }
        return gp;
    }

    /// <summary>
    /// 把 double 列表收成 JsonArray（一律 JsonValue.Create，避免 JsonArray.Add(double)
    /// 走 object 序列化，在 STJ 9/10 上触发 TypeInfoResolver 只读异常）。
    /// </summary>
    public static JsonArray Doubles(IReadOnlyList<double> xs)
    {
        ArgumentNullException.ThrowIfNull(xs);
        var items = new JsonNode?[xs.Count];
        for (var i = 0; i < xs.Count; i++)
            items[i] = JsonValue.Create(xs[i]);
        return new JsonArray(items);
    }

    /// <summary>写出 JsonNode：补 TypeInfoResolver，避免 MakeReadOnly 时抛 TypeInfoResolver 异常。</summary>
    public static string ToText(JsonNode node, bool indented)
    {
        ArgumentNullException.ThrowIfNull(node);
        var opt = new JsonSerializerOptions
        {
            WriteIndented = indented,
            TypeInfoResolver = JsonSerializerOptions.Default.TypeInfoResolver
                ?? new DefaultJsonTypeInfoResolver(),
        };
        return node.ToJsonString(opt);
    }
}
