using System.Windows.Media.Media3D;

namespace Geo2D.App.Geometry;

/// <summary>
/// 视口面淡色填充：外环耳切三角化后，对与孔相交的三角形递归细分并丢弃孔内片，
/// 使圆孔等边界贴合折线（无粗网格锯齿）。极端失败时回退加密网格。
/// </summary>
public static class PolygonFill
{
    private const int MaxSubdivDepth = 8;

    /// <summary>外环 + 孔 → 三角形顶点序列（每 3 点一个三角形）。</summary>
    public static List<Point3D> Triangulate(IReadOnlyList<V2> outer, IEnumerable<IReadOnlyList<V2>>? holes = null, double z = -0.015)
    {
        var poly = Clean(outer);
        if (poly.Count < 3) return new();
        var holeList = holes?.Select(Clean).Where(h => h.Count >= 3).ToList() ?? new();

        var baseTris = EarClip(EnsureWinding(poly, ccw: true), z);
        if (baseTris.Count < 3) return TriangulateGrid(poly, holeList, z);
        if (holeList.Count == 0) return baseTris;

        var outTris = new List<Point3D>();
        for (int i = 0; i + 2 < baseTris.Count; i += 3)
        {
            var a = new V2(baseTris[i].X, baseTris[i].Y);
            var b = new V2(baseTris[i + 1].X, baseTris[i + 1].Y);
            var c = new V2(baseTris[i + 2].X, baseTris[i + 2].Y);
            SubtractHoles(a, b, c, holeList, outTris, z, 0);
        }
        return outTris.Count >= 3 ? outTris : TriangulateGrid(poly, holeList, z);
    }

    private static void SubtractHoles(V2 a, V2 b, V2 c, List<List<V2>> holes, List<Point3D> dst, double z, int depth)
    {
        bool InAnyHole(V2 p) => holes.Any(h => FaceFinder.PointInPolygon(p, h));
        bool OverlapAny() => holes.Any(h => TriOverlapsHole(a, b, c, h));

        bool ia = InAnyHole(a), ib = InAnyHole(b), ic = InAnyHole(c);
        if (ia && ib && ic) return; // 整片在孔内
        if (!ia && !ib && !ic && !OverlapAny())
        {
            Emit(dst, a, b, c, z);
            return;
        }

        // 与孔相交：细分直至贴合孔折线
        if (depth >= MaxSubdivDepth)
        {
            var m = new V2((a.X + b.X + c.X) / 3, (a.Y + b.Y + c.Y) / 3);
            if (!InAnyHole(m)) Emit(dst, a, b, c, z);
            return;
        }

        var ab = Mid(a, b); var bc = Mid(b, c); var ca = Mid(c, a);
        SubtractHoles(a, ab, ca, holes, dst, z, depth + 1);
        SubtractHoles(ab, b, bc, holes, dst, z, depth + 1);
        SubtractHoles(ca, bc, c, holes, dst, z, depth + 1);
        SubtractHoles(ab, bc, ca, holes, dst, z, depth + 1);
    }

    private static bool TriOverlapsHole(V2 a, V2 b, V2 c, List<V2> hole)
    {
        // 孔顶点落入三角，或三角顶点落入孔，或孔中心在三角内，或边相交
        for (int i = 0; i < hole.Count; i++)
            if (PointInTri(hole[i], a, b, c)) return true;
        if (FaceFinder.PointInPolygon(a, hole) || FaceFinder.PointInPolygon(b, hole) || FaceFinder.PointInPolygon(c, hole))
            return true;
        double hx = 0, hy = 0;
        foreach (var p in hole) { hx += p.X; hy += p.Y; }
        var hc = new V2(hx / hole.Count, hy / hole.Count);
        if (PointInTri(hc, a, b, c)) return true;
        for (int i = 0; i < hole.Count; i++)
        {
            var p = hole[i]; var q = hole[(i + 1) % hole.Count];
            if (SegmentsIntersect(a, b, p, q) || SegmentsIntersect(b, c, p, q) || SegmentsIntersect(c, a, p, q))
                return true;
        }
        return false;
    }

    private static V2 Mid(V2 a, V2 b) => new((a.X + b.X) * 0.5, (a.Y + b.Y) * 0.5);

    private static List<Point3D> EarClip(List<V2> poly, double z)
    {
        var tris = new List<Point3D>();
        var verts = new List<V2>(poly);
        int guard = verts.Count * verts.Count + 8;
        while (verts.Count > 3 && guard-- > 0)
        {
            bool clipped = false;
            int n = verts.Count;
            for (int i = 0; i < n; i++)
            {
                int i0 = (i - 1 + n) % n, i1 = i, i2 = (i + 1) % n;
                var a = verts[i0]; var b = verts[i1]; var c = verts[i2];
                if ((b - a).Cross(c - a) <= 1e-14) continue;
                if (EarContainsOther(verts, i0, i1, i2)) continue;
                Emit(tris, a, b, c, z);
                verts.RemoveAt(i1);
                clipped = true;
                break;
            }
            if (!clipped) break;
        }
        if (verts.Count != 3) return new();
        Emit(tris, verts[0], verts[1], verts[2], z);
        return tris;
    }

    private static bool EarContainsOther(List<V2> verts, int i0, int i1, int i2)
    {
        var a = verts[i0]; var b = verts[i1]; var c = verts[i2];
        for (int j = 0; j < verts.Count; j++)
        {
            if (j == i0 || j == i1 || j == i2) continue;
            if (PointInTri(verts[j], a, b, c)) return true;
        }
        return false;
    }

    private static bool PointInTri(V2 p, V2 a, V2 b, V2 c)
    {
        var c1 = (b - a).Cross(p - a);
        var c2 = (c - b).Cross(p - b);
        var c3 = (a - c).Cross(p - c);
        bool hasNeg = c1 < -1e-14 || c2 < -1e-14 || c3 < -1e-14;
        bool hasPos = c1 > 1e-14 || c2 > 1e-14 || c3 > 1e-14;
        return !(hasNeg && hasPos);
    }

    private static List<Point3D> TriangulateGrid(List<V2> poly, List<List<V2>> holeList, double z)
    {
        var tris = new List<Point3D>();
        double minX = poly.Min(p => p.X), maxX = poly.Max(p => p.X);
        double minY = poly.Min(p => p.Y), maxY = poly.Max(p => p.Y);
        double w = Math.Max(1e-12, maxX - minX), h = Math.Max(1e-12, maxY - minY);
        double longSide = Math.Max(w, h);

        double feature = longSide;
        foreach (var hole in holeList)
        {
            double hw = hole.Max(p => p.X) - hole.Min(p => p.X);
            double hh = hole.Max(p => p.Y) - hole.Min(p => p.Y);
            feature = Math.Min(feature, Math.Max(hw, hh));
        }
        int target = (int)Math.Ceiling(longSide / Math.Max(feature / 32.0, longSide / 128.0));
        int nx = Math.Clamp((int)Math.Ceiling(target * w / longSide), 12, 256);
        int ny = Math.Clamp((int)Math.Ceiling(target * h / longSide), 12, 256);
        double dx = w / nx, dy = h / ny;

        bool Inside(V2 q) =>
            FaceFinder.PointInPolygon(q, poly) && !holeList.Any(hole => FaceFinder.PointInPolygon(q, hole));

        for (int iy = 0; iy < ny; iy++)
        for (int ix = 0; ix < nx; ix++)
        {
            var x0 = minX + ix * dx; var x1 = x0 + dx;
            var y0 = minY + iy * dy; var y1 = y0 + dy;
            var p00 = new V2(x0, y0); var p10 = new V2(x1, y0);
            var p11 = new V2(x1, y1); var p01 = new V2(x0, y1);
            int insideCorners = (Inside(p00) ? 1 : 0) + (Inside(p10) ? 1 : 0) + (Inside(p11) ? 1 : 0) + (Inside(p01) ? 1 : 0);
            if (insideCorners == 4)
            {
                Emit(tris, p00, p10, p11, z);
                Emit(tris, p00, p11, p01, z);
            }
            else if (insideCorners >= 1 && Inside(new V2((x0 + x1) * 0.5, (y0 + y1) * 0.5)))
            {
                double mx = (x0 + x1) * 0.5, my = (y0 + y1) * 0.5;
                TryCell(tris, x0, y0, mx, my, z, Inside);
                TryCell(tris, mx, y0, x1, my, z, Inside);
                TryCell(tris, x0, my, mx, y1, z, Inside);
                TryCell(tris, mx, my, x1, y1, z, Inside);
            }
        }
        return tris;
    }

    private static void TryCell(List<Point3D> tris, double x0, double y0, double x1, double y1, double z, Func<V2, bool> inside)
    {
        var c = new V2((x0 + x1) * 0.5, (y0 + y1) * 0.5);
        if (!inside(c)) return;
        Emit(tris, new V2(x0, y0), new V2(x1, y0), new V2(x1, y1), z);
        Emit(tris, new V2(x0, y0), new V2(x1, y1), new V2(x0, y1), z);
    }

    private static void Emit(List<Point3D> tris, V2 a, V2 b, V2 c, double z)
    {
        tris.Add(new Point3D(a.X, a.Y, z));
        tris.Add(new Point3D(b.X, b.Y, z));
        tris.Add(new Point3D(c.X, c.Y, z));
    }

    private static List<V2> EnsureWinding(List<V2> pts, bool ccw)
    {
        double a = 0;
        for (int i = 0; i < pts.Count; i++)
        {
            var p = pts[i]; var q = pts[(i + 1) % pts.Count];
            a += p.X * q.Y - q.X * p.Y;
        }
        if ((a > 0) == ccw) return new List<V2>(pts);
        var r = new List<V2>(pts);
        r.Reverse();
        return r;
    }

    private static bool SegmentsIntersect(V2 a, V2 b, V2 c, V2 d)
    {
        double o1 = Orient(a, b, c), o2 = Orient(a, b, d), o3 = Orient(c, d, a), o4 = Orient(c, d, b);
        return o1 * o2 < 0 && o3 * o4 < 0;
    }

    private static double Orient(V2 a, V2 b, V2 c) => (b - a).Cross(c - a);

    private static List<V2> Clean(IReadOnlyList<V2> pts)
    {
        var r = new List<V2>();
        foreach (var p in pts)
        {
            if (r.Count > 0 && r[^1].Dist(p) < 1e-12) continue;
            r.Add(p);
        }
        if (r.Count > 1 && r[0].Dist(r[^1]) < 1e-12) r.RemoveAt(r.Count - 1);
        return r;
    }
}