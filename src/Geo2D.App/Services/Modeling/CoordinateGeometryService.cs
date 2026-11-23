using System.Globalization;
using Geo2D.App.Geometry;

namespace Geo2D.App.Services;

/// <summary>坐标对话框要生成的几何种类。</summary>
public enum CoordGeomKind { Line, Polyline, Circle, Arc3P, ArcCse, Rect }

/// <summary>坐标输入。圆弧 CSE 时 (X2,Y2) 为圆心、(X3,Y3) 为终点方向。</summary>
public sealed class CoordGeomRequest
{
    public CoordGeomKind Kind { get; init; }
    public double X1 { get; init; }
    public double Y1 { get; init; }
    public double X2 { get; init; }
    public double Y2 { get; init; }
    public double X3 { get; init; }
    public double Y3 { get; init; }
    public double Radius { get; init; }
    public bool Ccw { get; init; } = true;
    /// <summary>多段线：x,y; x,y; …</summary>
    public string? Polyline { get; init; }
}

/// <summary>把坐标输入变成曲线（不写工程；写入与撤销由 <see cref="LineEditService"/> 完成）。</summary>
public static class CoordinateGeometryService
{
    public static List<Curve> Build(CoordGeomRequest r) => r.Kind switch
    {
        CoordGeomKind.Line => new() { new Curve(new V2(r.X1, r.Y1), new V2(r.X2, r.Y2)) },
        CoordGeomKind.Rect => BuildRect(r),
        CoordGeomKind.Circle => BuildCircle(r),
        CoordGeomKind.Arc3P => Geom.Arc3P(new V2(r.X1, r.Y1), new V2(r.X2, r.Y2), new V2(r.X3, r.Y3))
            ?? throw new ArgumentException(Loc.Get("Err.Colinear")),
        CoordGeomKind.ArcCse => Geom.ArcCSE(new V2(r.X1, r.Y1), new V2(r.X2, r.Y2), new V2(r.X3, r.Y3), r.Ccw)
            ?? throw new ArgumentException(Loc.Get("Err.Arc")),
        CoordGeomKind.Polyline => BuildPolyline(r.Polyline),
        _ => throw new ArgumentOutOfRangeException(nameof(r))
    };

    private static List<Curve> BuildRect(CoordGeomRequest r)
    {
        if (Math.Abs(r.X2 - r.X1) < 1e-9 || Math.Abs(r.Y2 - r.Y1) < 1e-9)
            throw new ArgumentException(Loc.Get("Err.RectFlat"));
        return Geom.Rect(new V2(r.X1, r.Y1), new V2(r.X2, r.Y2));
    }

    private static List<Curve> BuildCircle(CoordGeomRequest r)
    {
        if (r.Radius <= 0) throw new ArgumentException(Loc.Get("Err.Radius"));
        return Geom.Circle(new V2(r.X1, r.Y1), r.Radius);
    }

    public static List<(double X, double Y)> ParsePoints(string? text)
    {
        var list = new List<(double X, double Y)>();
        if (string.IsNullOrWhiteSpace(text)) return list;
        foreach (var raw in text.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var p = raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (p.Length != 2) throw new FormatException(Loc.Get("Err.PtFmt", raw));
            list.Add((Num(p[0], "x"), Num(p[1], "y")));
        }
        return list;
    }

    public static double Num(string? s, string name)
    {
        var t = (s ?? "").Trim();
        if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) return v;
        if (double.TryParse(t, NumberStyles.Float, CultureInfo.CurrentCulture, out v)) return v;
        throw new FormatException(Loc.Get("Err.NotNum", name, s ?? ""));
    }

    private static List<Curve> BuildPolyline(string? text)
    {
        var pts = ParsePoints(text);
        if (pts.Count < 2) throw new FormatException(Loc.Get("Err.Poly2"));
        var curves = new List<Curve>();
        for (int i = 1; i < pts.Count; i++)
            curves.Add(new Curve(new V2(pts[i - 1].X, pts[i - 1].Y), new V2(pts[i].X, pts[i].Y)));
        return curves;
    }
}