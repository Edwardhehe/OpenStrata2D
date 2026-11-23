using System.Globalization;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 一维属性“显示截面”：按截面参数求视口中带宽（垂直于单元轴线的截面高度），勾选状态存 meta.section_display_tpl（逗号分隔模板 Id）。
/// 截面参数一律为 m；视口坐标按工程长度单位（meta.units：m 或 mm）换算。
/// </summary>
public static class SectionDisplay
{
    public const string MetaKey = "section_display_tpl";

    /// <summary>截面显示尺寸（m）。Depth = 平面内带宽；Width = 出平面宽（矩形 b，圆为 D）；Wall = 圆管壁厚（0 = 实心）。</summary>
    public readonly record struct Dims(string Kind, double Depth, double Width, double Wall);

    /// <summary>该模板的截面（SectionId 优先，否则用模板旧字段 D/T）。</summary>
    public static StructSection? SectionOf(ProjectData p, StructTemplate t) =>
        t.SectionId is long sid ? p.Sections.FirstOrDefault(s => s.Id == sid) : null;

    /// <summary>求截面显示尺寸；缺参数（如仅给面积 A 的旧截面）返回 false。</summary>
    public static bool TryGetDims(StructTemplate t, StructSection? s, out Dims d)
    {
        d = default;
        static bool Pos(double? v) => v is double x && x > 0 && double.IsFinite(x);
        if (s != null)
        {
            switch (s.Type)
            {
                case SectionLibrary.Rect when Pos(s.B) && Pos(s.H):
                    d = new Dims(SectionLibrary.Rect, s.H!.Value, s.B!.Value, 0); return true;
                case SectionLibrary.Circle or SectionLibrary.Pile when Pos(s.D):
                    d = new Dims(SectionLibrary.Circle, s.D!.Value, s.D!.Value, 0); return true;
                case SectionLibrary.Pipe when Pos(s.D):
                    var w = Pos(s.T) ? Math.Min(s.T!.Value, s.D!.Value / 2) : 0;
                    d = new Dims(SectionLibrary.Pipe, s.D!.Value, s.D!.Value, w); return true;
                case SectionLibrary.Wall when Pos(s.T):
                    d = new Dims(SectionLibrary.Wall, s.T!.Value, 1, 0); return true;
            }
        }
        if (t.Type == "pile" && Pos(t.D)) { d = new Dims(SectionLibrary.Circle, t.D!.Value, t.D!.Value, 0); return true; }
        if (t.Type == "wall" && Pos(t.T)) { d = new Dims(SectionLibrary.Wall, t.T!.Value, 1, 0); return true; }
        return false;
    }

    public static bool TryGetDims(ProjectData p, StructTemplate t, out Dims d) => TryGetDims(t, SectionOf(p, t), out d);

    /// <summary>1 m 等于多少个工程长度单位（m → 1，mm → 1000）。</summary>
    public static double LengthFactor(ProjectData? p)
    {
        var raw = p?.Meta.FirstOrDefault(m => string.Equals(m.Key, "units", StringComparison.OrdinalIgnoreCase))?.Value;
        return LengthFactor(string.IsNullOrWhiteSpace(raw) ? "m" : UnitDisplay.Map(raw).Length);
    }

    public static double LengthFactor(string lengthUnit) => lengthUnit.Trim().ToLowerInvariant() switch
    {
        "mm" => 1000,
        "cm" => 100,
        _ => 1
    };

    /// <summary>视口中的半带宽（工程长度单位）。</summary>
    public static double HalfDepthInModel(Dims d, double factor) => d.Depth * factor / 2;

    /// <summary>截面文字（mm）：矩形 b×h、圆 ΦD、管 ΦD×t、墙 t。</summary>
    public static string Describe(Dims d)
    {
        static string Mm(double m) => (m * 1000).ToString("0.#", CultureInfo.InvariantCulture);
        return d.Kind switch
        {
            SectionLibrary.Rect => $"{Mm(d.Width)}×{Mm(d.Depth)} mm",
            SectionLibrary.Pipe => $"Φ{Mm(d.Depth)}×{Mm(d.Wall)} mm",
            SectionLibrary.Wall => $"t={Mm(d.Depth)} mm",
            _ => $"Φ{Mm(d.Depth)} mm"
        };
    }

    public static HashSet<long> Parse(string? text)
    {
        var set = new HashSet<long>();
        foreach (var part in (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (long.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) set.Add(id);
        return set;
    }

    public static string Format(IEnumerable<long> ids) =>
        string.Join(",", ids.Distinct().OrderBy(x => x).Select(x => x.ToString(CultureInfo.InvariantCulture)));

    /// <summary>读取工程中已勾选的模板 Id（已删除的模板忽略）。</summary>
    public static HashSet<long> Read(ProjectData? p)
    {
        if (p == null) return new();
        var set = Parse(p.Meta.FirstOrDefault(m => m.Key == MetaKey)?.Value);
        set.IntersectWith(p.StructTemplates.Select(t => t.Id));
        return set;
    }

    public static bool IsOn(ProjectData? p, long templateId) => Read(p).Contains(templateId);

    /// <summary>设置勾选状态并写回 meta（随工程保存进 SQLite）。返回是否有变化。</summary>
    public static bool Set(ProjectData p, long templateId, bool on)
    {
        var set = Parse(p.Meta.FirstOrDefault(m => m.Key == MetaKey)?.Value);
        var changed = on ? set.Add(templateId) : set.Remove(templateId);
        if (!changed) return false;
        var e = p.Meta.FirstOrDefault(m => m.Key == MetaKey);
        if (e == null) p.Meta.Add(e = new MetaEntry { Key = MetaKey });
        e.Value = Format(set);
        return true;
    }

    /// <summary>沿折线两侧偏移 ±half 得带状四边形（每段一个，返回 4 角点：左起、左终、右终、右起）。</summary>
    public static List<(double X, double Y)[]> Band(IReadOnlyList<(double X, double Y)> pts, double half)
    {
        var res = new List<(double X, double Y)[]>();
        for (int i = 0; i + 1 < pts.Count; i++)
        {
            double dx = pts[i + 1].X - pts[i].X, dy = pts[i + 1].Y - pts[i].Y, L = Math.Sqrt(dx * dx + dy * dy);
            if (L < 1e-12) continue;
            double nx = -dy / L * half, ny = dx / L * half;
            res.Add(new[]
            {
                (pts[i].X + nx, pts[i].Y + ny), (pts[i + 1].X + nx, pts[i + 1].Y + ny),
                (pts[i + 1].X - nx, pts[i + 1].Y - ny), (pts[i].X - nx, pts[i].Y - ny)
            });
        }
        return res;
    }

    /// <summary>按边上网格节点排序后的轴点列（模型坐标）；无网格或不足 2 点返回 null。</summary>
    public static List<(double X, double Y)>? MeshAxis(ProjectData p, MeshGeometryData? mesh, long edgeId)
    {
        if (mesh == null) return null;
        var mm = p.MeshMap.FirstOrDefault(x => x.Dim == 1 && x.GeoId == edgeId);
        if (mm == null || mm.NodeCount < 2) return null;
        List<int> ids;
        try { ids = System.Text.Json.JsonSerializer.Deserialize<List<int>>(mm.NodeIdsJson) ?? new(); }
        catch { return null; }
        var raw = new List<(double X, double Y)>();
        foreach (var id in ids)
            if (mesh.Nodes.TryGetValue(id, out var n))
                raw.Add((n.X, n.Y));
        if (raw.Count < 2) return null;
        var e = p.Edges.FirstOrDefault(x => x.Id == edgeId);
        var curve = e == null ? null : LineEditService.CurveOf(p, e);
        if (curve != null)
            return raw.OrderBy(pt => curve.ParamOf(new Geometry.V2(pt.X, pt.Y))).ToList();
        if (e != null && p.Points.FirstOrDefault(q => q.Id == e.StartId) is { } s)
            return raw.OrderBy(pt => (pt.X - s.X) * (pt.X - s.X) + (pt.Y - s.Y) * (pt.Y - s.Y)).ToList();
        return raw;
    }

    /// <summary>按相邻轴点拆成多段（每段 2 点），供截面在网格节点处断开绘制。</summary>
    public static IEnumerable<List<(double X, double Y)>> Segments(IReadOnlyList<(double X, double Y)> axis)
    {
        for (int i = 0; i + 1 < axis.Count; i++)
            yield return new List<(double X, double Y)> { axis[i], axis[i + 1] };
    }

}
