using System.Globalization;
using System.Text.Json;

namespace Geo2D.App.Services;

/// <summary>区域水头（存档 10.7）：水位 y 或测压线（折线，按 x 线性插值、两端外水平延伸）。</summary>
public sealed record RegionWater(double? Level, IReadOnlyList<(double X, double Y)>? Line)
{
    public bool IsDry => Level is null && Line is null;
    public double? HeadAt(double x) => Line is { Count: >= 2 } ? WaterService.LineAt(Line, x) : Level;
    public string Describe() => Line is { Count: >= 2 } ? Loc.Get("Water.Piezo", WaterService.Format(Line)) : Level is double v ? Loc.Get("Water.Y", v.ToString("G4")) : Loc.Get("Water.Dry");
}

/// <summary>测压线解析 / 格式化 / 插值。</summary>
public static class WaterService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>接受 JSON <c>[[x,y],…]</c> 或文本 <c>x1,y1; x2,y2; …</c>；少于 2 点或格式错误返回 null；结果按 x 升序。</summary>
    public static List<(double X, double Y)>? ParseLine(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var pts = new List<(double, double)>();
        s = s.Trim();
        try
        {
            if (s.StartsWith('['))
            {
                using var doc = JsonDocument.Parse(s);
                foreach (var p in doc.RootElement.EnumerateArray()) pts.Add((p[0].GetDouble(), p[1].GetDouble()));
            }
            else
                foreach (var part in s.Split(new[] { ';', '；', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var xy = part.Split(new[] { ',', '，', ' ' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                    if (xy.Length != 2) return null;
                    pts.Add((double.Parse(xy[0], Inv), double.Parse(xy[1], Inv)));
                }
        }
        catch (Exception) { return null; }
        return pts.Count >= 2 && pts.All(p => double.IsFinite(p.Item1) && double.IsFinite(p.Item2))
            ? pts.OrderBy(p => p.Item1).ToList() : null;
    }

    public static string? ToJson(IEnumerable<(double X, double Y)>? pts) =>
        pts is null ? null : "[" + string.Join(",", pts.Select(p => $"[{p.X.ToString("R", Inv)},{p.Y.ToString("R", Inv)}]")) + "]";

    /// <summary>规范化：任意可解析格式 -> JSON；空 -> null；无效 -> 抛出。</summary>
    public static string? Normalize(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        return ToJson(ParseLine(s) ?? throw new FormatException(Loc.Get("Water.ErrFormat", s)));
    }

    public static string Format(IEnumerable<(double X, double Y)> pts) =>
        string.Join("; ", pts.Select(p => string.Create(Inv, $"{p.X:G6},{p.Y:G6}")));
    public static string Format(string? json) => ParseLine(json) is { } l ? Format(l) : "";

    public static double LineAt(IReadOnlyList<(double X, double Y)> l, double x)
    {
        if (x <= l[0].X) return l[0].Y;
        for (int i = 1; i < l.Count; i++)
            if (x <= l[i].X)
                return l[i].X > l[i - 1].X ? l[i - 1].Y + (x - l[i - 1].X) * (l[i].Y - l[i - 1].Y) / (l[i].X - l[i - 1].X) : l[i].Y;
        return l[^1].Y;
    }

    /// <summary>区域静态水头（属性）。</summary>
    public static RegionWater Of(Models.RegionModel r) => new(r.WaterTableY, ParseLine(r.WaterLineJson));
}
