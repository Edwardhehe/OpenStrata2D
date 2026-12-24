using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Geo2D.App.Geometry;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

public sealed class SceneBuilder
{
    /// <summary>截面带状填充的 z 层（区域之上、线之下）。</summary>
    public const double SectionZ = 0.03;

    /// <summary>材料调色板（按材料在列表中的顺序取色）。</summary>
    public static readonly Color[] Palette =
    {
        Color.FromRgb(0xE6, 0x9F, 0x00), Color.FromRgb(0x56, 0xB4, 0xE9), Color.FromRgb(0x00, 0x9E, 0x73),
        Color.FromRgb(0xF0, 0xE4, 0x42), Color.FromRgb(0xCC, 0x79, 0xA7), Color.FromRgb(0xD5, 0x5E, 0x00),
        Color.FromRgb(0x99, 0x99, 0xFF), Color.FromRgb(0x88, 0xCC, 0x88)
    };

    /// <summary>全部几何（点/线/面线框）统一浅蓝，深色背景下可见。</summary>
    public static readonly Color GeomLightBlue = Color.FromRgb(0x7E, 0xC8, 0xE3);

    /// <summary>网格组填充调色板：避开近黑，保证深色视口对比。</summary>
    public static readonly Color[] MeshGroupPalette =
    {
        Color.FromRgb(0x56, 0xB4, 0xE9), Color.FromRgb(0xE6, 0x9F, 0x00), Color.FromRgb(0x00, 0xC8, 0x53),
        Color.FromRgb(0xF0, 0xE4, 0x42), Color.FromRgb(0xCC, 0x79, 0xA7), Color.FromRgb(0xFF, 0x6E, 0x40),
        Color.FromRgb(0xB0, 0xA0, 0xFF), Color.FromRgb(0x40, 0xE0, 0xD0)
    };

    /// <summary>未编入网格组的面填充色（偏亮灰蓝）。</summary>
    public static readonly Color MeshUngrouped = Color.FromRgb(0x9A, 0xA8, 0xB8);

    public static Color MeshGroupColor(ProjectData p, string? groupName)
    {
        if (string.IsNullOrWhiteSpace(groupName)) return MeshUngrouped;
        var names = Groups(p).Select(g => g.Name).ToList();
        var i = names.FindIndex(n => n == groupName);
        if (i < 0)
            i = Math.Abs(StringComparer.Ordinal.GetHashCode(groupName.Trim())) % MeshGroupPalette.Length;
        else
            i %= MeshGroupPalette.Length;
        return MeshGroupPalette[i];
    }

    static List<(string Name, List<long> Regions)> Groups(ProjectData p) => MeshControlService.Groups(p);


    public static List<(double X, double Y)> Outline(RegionModel r)
    {
        var pts = new List<(double, double)>();
        if (r.GeomType == "rectangle" && r.X0 is double x0 && r.Y0 is double y0 && r.Width is double w && r.Height is double h)
        {
            pts.Add((x0, y0)); pts.Add((x0 + w, y0)); pts.Add((x0 + w, y0 + h)); pts.Add((x0, y0 + h));
        }
        else if (!string.IsNullOrWhiteSpace(r.PolygonJson))
        {
            try
            {
                var arr = JsonSerializer.Deserialize<double[][]>(r.PolygonJson);
                if (arr != null) pts.AddRange(arr.Where(a => a.Length >= 2).Select(a => (a[0], a[1])));
            }
            catch { }
        }
        return pts;
    }

    public static Color MaterialColor(ProjectData p, long? materialId) => ColorAssign.MaterialColor(p, materialId);

    // ------------------------------------------------------------ 约束符号 / 荷载箭头
    private static bool InsideRegions(ProjectData p, double x, double y)
    {
        foreach (var r in p.Regions)
        {
            bool inside = false;
            foreach (var l in p.Loops.Where(l => l.RegionId == r.Id))
            {
                var poly = GeometryService.TessellateLoop(p, l, 16);
                bool c = false;
                for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
                    if ((poly[i].Y > y) != (poly[j].Y > y) && x < (poly[j].X - poly[i].X) * (y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X) c = !c;
                if (l.Role == "outer") inside = c; else if (c) { inside = false; break; }
            }
            if (inside) return true;
        }
        return false;
    }

    /// <summary>沿几何边取样点，并给出每点指向土体内部的单位法向。</summary>
    private static List<(double X, double Y, double Nx, double Ny)> EdgeSamples(ProjectData p, long edgeId, double step)
    {
        var e = p.Edges.FirstOrDefault(x => x.Id == edgeId);
        var res = new List<(double, double, double, double)>();
        if (e == null) return res;
        var poly = GeometryService.TessellateEdge(p, e, 32);
        double total = 0; for (int i = 1; i < poly.Count; i++) total += Dist(poly[i - 1], poly[i]);
        int n = Math.Max(2, (int)Math.Round(total / step)) ;
        for (int k = 0; k <= n; k++)
        {
            double s = total * k / n, acc = 0;
            for (int i = 1; i < poly.Count; i++)
            {
                var L = Dist(poly[i - 1], poly[i]);
                if (acc + L >= s - 1e-12 || i == poly.Count - 1)
                {
                    var t = L > 0 ? Math.Clamp((s - acc) / L, 0, 1) : 0;
                    var x = poly[i - 1].X + (poly[i].X - poly[i - 1].X) * t; var y = poly[i - 1].Y + (poly[i].Y - poly[i - 1].Y) * t;
                    double tx = (poly[i].X - poly[i - 1].X) / Math.Max(L, 1e-12), ty = (poly[i].Y - poly[i - 1].Y) / Math.Max(L, 1e-12);
                    double nx = -ty, ny = tx, d = step * 0.05;
                    if (!InsideRegions(p, (poly[i - 1].X + poly[i].X) / 2 + nx * d, (poly[i - 1].Y + poly[i].Y) / 2 + ny * d)) { nx = -nx; ny = -ny; }
                    res.Add((x, y, nx, ny));
                    break;
                }
                acc += L;
            }
        }
        return res;
    }

    private static double Dist((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static void Arrow(SceneLineGroup g, double tipX, double tipY, double dx, double dy, double len)
    {
        var n = Math.Sqrt(dx * dx + dy * dy);
        if (!double.IsFinite(n) || n < 1e-15 || !double.IsFinite(len) || len <= 0) return;
        dx /= n; dy /= n;
        double sx = tipX - dx * len, sy = tipY - dy * len, h = Math.Min(len * 0.35, len), w = h * 0.45;
        void L(double a, double b, double c, double d) { g.Points.Add(new Point3D(a, b, 0.05)); g.Points.Add(new Point3D(c, d, 0.05)); }
        L(sx, sy, tipX, tipY);
        L(tipX, tipY, tipX - dx * h - dy * w, tipY - dy * h + dx * w);
        L(tipX, tipY, tipX - dx * h + dy * w, tipY - dy * h - dx * w);
    }


    /// <summary>典型网格边长（中位数）；无网格时回退为模型特征尺寸的一小部分。</summary>
    private static double TypicalMeshEdge(MeshGeometryData? mesh, double fallback)
    {
        if (mesh == null || mesh.Nodes.Count == 0) return fallback;
        var lens = new List<double>();
        void AddLen(int a, int b)
        {
            if (!mesh.Nodes.TryGetValue(a, out var na) || !mesh.Nodes.TryGetValue(b, out var nb)) return;
            var L = Math.Sqrt((na.X - nb.X) * (na.X - nb.X) + (na.Y - nb.Y) * (na.Y - nb.Y));
            if (L > 1e-12) lens.Add(L);
        }
        if (mesh.Edges.Count > 0)
        {
            foreach (var (a, b) in mesh.Edges) AddLen(a, b);
        }
        else
        {
            int n = Math.Min(mesh.Elements.Count, 400);
            for (int i = 0; i < n; i++)
            {
                var e = mesh.Elements[i];
                AddLen(e.A, e.B); AddLen(e.B, e.C); AddLen(e.C, e.D ?? e.A);
                if (e.D is int d) AddLen(d, e.A);
            }
        }
        if (lens.Count == 0) return fallback;
        lens.Sort();
        return lens[lens.Count / 2];
    }

    /// <summary>
    /// 结构力学标准链杆示意：两端铰（菱形近似铰圈）+ 沿轴线杆身 + 远端支座阴影。
    /// 一根链杆只约束沿其轴线方向的位移；只限 UX 画水平链杆，只限 UY 画竖向链杆。
    /// </summary>
    private static void ChainRod(SceneLineGroup g, double x, double y, double ax, double ay, double sz)
    {
        var n = Math.Sqrt(ax * ax + ay * ay); if (n < 1e-15 || sz <= 0) return;
        ax /= n; ay /= n;
        double px = -ay, py = ax; // 垂直方向
        double len = sz * 2.0;
        double r = Math.Max(sz * 0.16, 1e-9);
        void Seg(double a, double b, double c, double d)
        {
            g.Points.Add(new Point3D(a, b, 0.05));
            g.Points.Add(new Point3D(c, d, 0.05));
        }
        void Hinge(double cx, double cy)
        {
            Seg(cx, cy + r, cx + r, cy);
            Seg(cx + r, cy, cx, cy - r);
            Seg(cx, cy - r, cx - r, cy);
            Seg(cx - r, cy, cx, cy + r);
        }
        Hinge(x, y);
        double fx = x + ax * len, fy = y + ay * len;
        Seg(x + ax * r, y + ay * r, fx - ax * r, fy - ay * r);
        Hinge(fx, fy);
        // 远端支座横档 + 斜线阴影（与固定铰三角楔区分）
        double gx = fx + ax * r * 1.15, gy = fy + ay * r * 1.15;
        double hw = sz * 0.32;
        Seg(gx - px * hw, gy - py * hw, gx + px * hw, gy + py * hw);
        for (int i = -2; i <= 2; i++)
        {
            double t = i / 2.0 * hw * 0.9;
            double sx = gx + px * t, sy = gy + py * t;
            Seg(sx, sy, sx + (ax * 0.45 + px * 0.22) * sz * 0.55, sy + (ay * 0.45 + py * 0.22) * sz * 0.55);
        }
    }

    /// <summary>
    /// 绘制边界约束/荷载/渗流符号。符号相对土体外法向朝外；
    /// <paramref name="includeInBounds"/> 把符号点并入场景包围盒，保证 FitCamera/缩放适配后仍可见。
    /// </summary>
    private void AddBcLoadGlyphs(ProjectData p, SceneModel scene, MeshGeometryData? mesh, double w, double h, ViewportVisibility? vis, Action<double, double>? includeInBounds = null)
    {
        // 符号尺寸随典型单元/边长缩放，并相对模型包络钳制，避免过大盖住网格或过小难辨
        double extent = Math.Max(Math.Max(w, h), 1e-9);
        double edge = TypicalMeshEdge(mesh, 0.04 * extent);
        double sz = Math.Clamp(edge * 0.42, 0.01 * extent, 0.045 * extent);
        var gFix = new SceneLineGroup { Color = Color.FromRgb(0xFF, 0x40, 0xFF), Thickness = 1.5 };
        var gSpring = new SceneLineGroup { Color = Colors.Yellow, Thickness = 1.5 };
        var gDisp = new SceneLineGroup { Color = Color.FromRgb(0x00, 0xD4, 0xC8), Thickness = 2.4 };
        var gLoad = new SceneLineGroup { Color = Color.FromRgb(0xFF, 0x30, 0x30), Thickness = 1.8 };
        var gWater = new SceneLineGroup { Color = Color.FromRgb(0x30, 0x90, 0xFF), Thickness = 1.8 };
        var gHead = new SceneLineGroup { Color = Color.FromRgb(0x20, 0xB0, 0xFF), Thickness = 2.0 };
        var gSeep = new SceneLineGroup { Color = Color.FromRgb(0x40, 0xE0, 0xA0), Thickness = 1.8 };
        // 预应力：紫（避开红=荷载、橙=嵌入线、品红=约束、青=位移、蓝=水头、绿=渗流）
        var gPre = new SceneLineGroup { Color = Color.FromRgb(0xCC, 0x79, 0xA7), Thickness = 1.8 };
        void L(SceneLineGroup g, double a, double b, double c, double d) { g.Points.Add(new Point3D(a, b, 0.05)); g.Points.Add(new Point3D(c, d, 0.05)); }

        static List<int> MapNodeIds(ProjectData proj, int dim, long geoId)
        {
            var mm = proj.MeshMap.FirstOrDefault(m => m.Dim == dim && m.GeoId == geoId);
            if (mm == null) return new List<int>();
            try { return System.Text.Json.JsonSerializer.Deserialize<List<int>>(mm.NodeIdsJson) ?? new List<int>(); }
            catch { return new List<int>(); }
        }

        // Bound glyphs land on FE nodes: BOX=nodes in box; P/E via MeshMap; else geometry fallback.
        // MeshMap supplies FE coords; EdgeSamples supply outward normals.
        static (double Nx, double Ny) NearestNormal(List<(double X, double Y, double Nx, double Ny)> samples, double x, double y)
        {
            if (samples.Count == 0) return (0, 1);
            var best = samples[0];
            var bd = double.MaxValue;
            foreach (var s in samples)
            {
                var d = (s.X - x) * (s.X - x) + (s.Y - y) * (s.Y - y);
                if (d < bd) { bd = d; best = s; }
            }
            return (best.Nx, best.Ny);
        }

        List<(double X, double Y, double Nx, double Ny)> Positions(string target, double step)
        {
            var list = new List<(double X, double Y, double Nx, double Ny)>();
            foreach (var (k, id) in ProjectDbService.ParseTargets(target))
            {
                if (k == "edge" && id is long eid)
                {
                    var samples = EdgeSamples(p, eid, step);
                    var nids = MapNodeIds(p, 1, eid);
                    var added = 0;
                    if (mesh != null && nids.Count > 0)
                    {
                        foreach (var nid in nids)
                        {
                            if (!mesh.Nodes.TryGetValue(nid, out var n)) continue;
                            var (nx, ny) = NearestNormal(samples, n.X, n.Y);
                            list.Add((n.X, n.Y, nx, ny));
                            added++;
                        }
                    }
                    if (added == 0)
                        list.AddRange(samples);
                }
                else if (k == "point" && id is long pid)
                {
                    var nids = MapNodeIds(p, 0, pid);
                    var added = 0;
                    if (mesh != null && nids.Count > 0)
                    {
                        foreach (var nid in nids)
                        {
                            if (!mesh.Nodes.TryGetValue(nid, out var n)) continue;
                            list.Add((n.X, n.Y, 0, 1));
                            added++;
                        }
                    }
                    if (added == 0 && p.Points.FirstOrDefault(q => q.Id == pid) is GeoPoint q)
                        list.Add((q.X, q.Y, 0, 1));
                }
                else if (k == "node" && id is long meshId && mesh != null && mesh.Nodes.TryGetValue((int)meshId, out var mn))
                    list.Add((mn.X, mn.Y, 0, 1));
                else if (k == "box")
                {
                    // constraint BOX: markers on FE nodes only (caller fills via FeNodesInBox)
                }
            }
            return list;
        }

        List<(double X, double Y, double Nx, double Ny)> FeNodesInBox(double x0, double y0, double x1, double y1)
        {
            var list = new List<(double X, double Y, double Nx, double Ny)>();
            if (mesh == null || mesh.Nodes.Count == 0) return list;
            double loX = Math.Min(x0, x1), hiX = Math.Max(x0, x1);
            double loY = Math.Min(y0, y1), hiY = Math.Max(y0, y1);
            foreach (var (_, n) in mesh.Nodes)
                if (n.X >= loX && n.X <= hiX && n.Y >= loY && n.Y <= hiY)
                    list.Add((n.X, n.Y, 0, 1));
            return list;
        }

        foreach (var c in p.Constraints)
        {
            if (vis != null && !vis.IsConstraintVisible(c.Id)) continue;
            var pos = Positions(c.Target, sz * 2);
            if (c.Target.Equals("BOX", StringComparison.OrdinalIgnoreCase) && c.BoxX0 is double bx0 && c.BoxY0 is double by0 && c.BoxX1 is double bx1 && c.BoxY1 is double by1)
            {
                // node pick: markers on FE nodes inside box, not floating selection rect
                pos = FeNodesInBox(bx0, by0, bx1, by1);
            }
            foreach (var (x, y, nx, ny) in pos)
            {
                double ox = -nx, oy = -ny; // 指向土体外侧
                switch (c.Type)
                {
                    case "fixed":
                    case "hinge": // same UX+UY triangle as fixed (continuum)
                        { double ax = x + ox * sz, ay = y + oy * sz, tx = -oy * sz * 0.6, ty = ox * sz * 0.6;
                          L(gFix, x, y, ax + tx, ay + ty); L(gFix, x, y, ax - tx, ay - ty); L(gFix, ax + tx, ay + ty, ax - tx, ay - ty); }
                        break;
                    case "no_rot": // continuum has no RZ: draw a small ring mark
                        {
                            double r = sz * 0.35;
                            int seg = 8;
                            for (int i = 0; i < seg; i++)
                            {
                                double a0 = 2 * Math.PI * i / seg, a1 = 2 * Math.PI * (i + 1) / seg;
                                L(gFix, x + r * Math.Cos(a0), y + r * Math.Sin(a0), x + r * Math.Cos(a1), y + r * Math.Sin(a1));
                            }
                        }
                        break;
                    case "fix_ux": // 只限 X：水平链杆（轴线=约束方向）
                        {
                            double sx = Math.Abs(ox) > 0.15 ? Math.Sign(ox) : -1;
                            ChainRod(gFix, x, y, sx, 0, sz);
                            break;
                        }
                    case "fix_uy": // 只限 Y：竖向链杆
                        {
                            double sy = Math.Abs(oy) > 0.15 ? Math.Sign(oy) : -1;
                            ChainRod(gFix, x, y, 0, sy, sz);
                            break;
                        }
                    case "spring":
                    case "line_spring": // 沿线集总的全球线弹性，图形仍画在边上
                        { double ax = x, ay = y; int nz = 6;
                          for (int i = 0; i < nz; i++)
                          {
                              double t0 = (double)i / nz, t1 = (double)(i + 1) / nz, s0 = (i % 2 == 0 ? 1 : -1) * 0.3 * sz;
                              L(gSpring, x + ox * sz * t0 + (-oy) * (i == 0 ? 0 : -s0), y + oy * sz * t0 + ox * (i == 0 ? 0 : -s0),
                                         x + ox * sz * t1 + (-oy) * (i == nz - 1 ? 0 : s0), y + oy * sz * t1 + ox * (i == nz - 1 ? 0 : s0));
                          } }
                        break;
                    case "disp":
                        {
                            // 强制位移主图形=链杆（非箭头）：有值的自由度画对应方向链杆；数值旁标
                            // 空 ux/uy = 该向不限制：只为有值的自由度画链杆（双空则无杆）
                            bool hasX = c.Ux.HasValue, hasY = c.Uy.HasValue;
                            double sx = Math.Abs(ox) > 0.15 ? Math.Sign(ox) : -1;
                            double sy = Math.Abs(oy) > 0.15 ? Math.Sign(oy) : -1;
                            if (hasX) ChainRod(gDisp, x, y, sx, 0, sz);
                            if (hasY) ChainRod(gDisp, x, y, 0, sy, sz);
                            break;
                        }
                }
            }
            // 位移数值标注（取中点节点，避免边节点过密）
            if (c.Type == "disp" && pos.Count > 0)
            {
                var (mx, my, _, _) = pos[pos.Count / 2];
                var parts = new System.Collections.Generic.List<string>();
                if (c.Ux.HasValue) parts.Add($"ux={c.Ux.Value:G3}");
                if (c.Uy.HasValue) parts.Add($"uy={c.Uy.Value:G3}");
                if (parts.Count > 0)
                    scene.Labels.Add(new SceneLabel(mx + sz * 0.4, my + sz * 0.45,
                        string.Join(" ", parts), Color.FromRgb(0x00, 0xD4, 0xC8)));
            }
            if (string.Equals(c.Type, "line_spring", StringComparison.OrdinalIgnoreCase) && pos.Count > 0)
            {
                var (mx, my, _, _) = pos[pos.Count / 2];
                scene.Labels.Add(new SceneLabel(mx + sz * 0.4, my + sz * 0.45,
                    $"kh={SiUnit.ToKpa(c.Kx)} kv={SiUnit.ToKpa(c.Ky)}", Colors.Yellow));
            }
        }


        foreach (var s in p.SeepageBcs)
        {
            if (vis != null && !vis.IsSeepageVisible(s.Id)) continue;
            var pos = Positions(s.Target, sz * 2);
            if (s.Target.Equals("BOX", StringComparison.OrdinalIgnoreCase) && s.BoxX0 is double hx0 && s.BoxY0 is double hy0 && s.BoxX1 is double hx1 && s.BoxY1 is double hy1)
                pos = FeNodesInBox(hx0, hy0, hx1, hy1);
            var kind = (s.Kind ?? "").Trim().ToLowerInvariant();
            for (int i = 0; i < pos.Count; i++)
            {
                var (x, y, nx, ny) = pos[i];
                if (kind == "seepage_face")
                {
                    // 渗流面：沿外法向短箭头（排水方向感）。EdgeSamples 给的 nx,ny 指向土体内部，取反才是外侧
                    Arrow(gSeep, x, y, -nx, -ny, sz * 1.6);
                }
                else
                {
                    // 节点水头：菱形标记 + 竖向短线（与约束三角/位移方框区分）
                    double r = sz * 0.32;
                    L(gHead, x, y + r, x + r, y);
                    L(gHead, x + r, y, x, y - r);
                    L(gHead, x, y - r, x - r, y);
                    L(gHead, x - r, y, x, y + r);
                    L(gHead, x, y - r, x, y - r - sz * 0.7);
                }
            }
            if (pos.Count > 0)
            {
                var (mx, my, _, _) = pos[pos.Count / 2];
                if (kind == "seepage_face")
                    scene.Labels.Add(new SceneLabel(mx + sz * 0.35, my + sz * 0.4, "SF", Color.FromRgb(0x40, 0xE0, 0xA0)));
                else
                    scene.Labels.Add(new SceneLabel(mx + sz * 0.35, my + sz * 0.4,
                        $"H={(s.Value ?? 0).ToString("G3")}", Color.FromRgb(0x20, 0xB0, 0xFF)));
            }
        }

        double qmax = Math.Max(1e-12, p.Loads.Where(l => l.Type == "edge_pressure").Select(l => Math.Max(Math.Abs(l.Q1 ?? 0), Math.Abs(l.Q2 ?? l.Q1 ?? 0)))
            .Concat(p.Loads.Where(l => l.Type == "hydrostatic").Select(l => (l.GammaW ?? 9810) * Math.Max(0, (l.WaterY ?? 0) - (p.Points.Count > 0 ? p.Points.Min(q => q.Y) : 0))))
            .DefaultIfEmpty(1).Max());
        double fmax = Math.Max(1e-12, p.Loads.Where(l => l.Type == "point_force").Select(l => Math.Sqrt((l.Fx ?? 0) * (l.Fx ?? 0) + (l.Fy ?? 0) * (l.Fy ?? 0))).DefaultIfEmpty(1).Max());
        foreach (var l in p.Loads)
        {
            if (vis != null && !vis.IsLoadVisible(l.Id)) continue;
            switch (l.Type)
            {
                case "edge_pressure":
                    {
                        var pos = Positions(l.Target, sz * 1.2);
                        for (int i = 0; i < pos.Count; i++)
                        {
                            var (x, y, nx, ny) = pos[i];
                            double t = pos.Count > 1 ? (double)i / (pos.Count - 1) : 0, q = (l.Q1 ?? 0) + ((l.Q2 ?? l.Q1 ?? 0) - (l.Q1 ?? 0)) * t;
                            double dx = l.Direction == "global" ? l.Dx ?? 0 : nx, dy = l.Direction == "global" ? l.Dy ?? 0 : ny;
                            Arrow(gLoad, x, y, dx * Math.Sign(q), dy * Math.Sign(q), sz * 2.2 * Math.Abs(q) / qmax);
                        }
                        break;
                    }
                case "prestress":
                    {
                        // 原位符号：沿构件轴线总长 1/3、2/3 各画一对背向短箭头（张拉感）；中点留给构件局部坐标轴
                        // 沿轴线折线取总长位置 s 处的点与该处切向（边界归下一段，避免接缝重复）
                        static (V2 P, V2 T) Along(List<Curve> axes, double s)
                        {
                            double walk = 0;
                            for (int i = 0; i < axes.Count; i++)
                            {
                                var a = axes[i];
                                if (s < walk + a.Length - 1e-12 || i == axes.Count - 1)
                                {
                                    double t = Math.Clamp((s - walk) / Math.Max(a.Length, 1e-12), 0, 1);
                                    return (a.At(t), (a.At(Math.Min(1, t + 0.02)) - a.At(Math.Max(0, t - 0.02))).Unit);
                                }
                                walk += a.Length;
                            }
                            return (new V2(0, 0), new V2(0, 0));
                        }
                        foreach (var tid in ProjectDbService.ParseTargets(l.Target)
                                     .Where(q => q.Kind == "struct" && q.Id is long).Select(q => q.Id!.Value).Distinct())
                        {
                            var m = p.StructMembers.FirstOrDefault(x => x.Id == tid);
                            if (m == null) continue;
                            var axes = new List<Curve>();
                            foreach (var eid in StructService.Edges(m.EdgesJson))
                                if (p.Edges.FirstOrDefault(e => e.Id == eid) is { } ee && LineEditService.CurveOf(p, ee) is { } cx)
                                    axes.Add(cx);
                            if (m.ChainJson != null)
                            {
                                try
                                {
                                    var ch = JsonSerializer.Deserialize<double[][]>(m.ChainJson) ?? Array.Empty<double[]>();
                                    for (int i = 0; i + 1 < ch.Length; i++)
                                        axes.Add(new Curve(new(ch[i][0], ch[i][1]), new(ch[i + 1][0], ch[i + 1][1])));
                                }
                                catch { }
                            }
                            double total = axes.Sum(a => a.Length);
                            if (axes.Count == 0 || total <= 1e-12) continue; // 没有轴线就跳过
                            foreach (double frac in new[] { 1.0 / 3.0, 2.0 / 3.0 })
                            {
                                var (pp, dir) = Along(axes, total * frac);
                                if (dir.Len < 0.5) continue;
                                // 张拉：两个箭头自该点离开，沿切向相反
                                Arrow(gPre, pp.X + dir.X * sz * 1.6, pp.Y + dir.Y * sz * 1.6, dir.X, dir.Y, sz * 1.1);
                                Arrow(gPre, pp.X - dir.X * sz * 1.6, pp.Y - dir.Y * sz * 1.6, -dir.X, -dir.Y, sz * 1.1);
                            }
                            // 数值只在构件中点旁标一次
                            var (mp, _) = Along(axes, total * 0.5);
                            var pcol = Color.FromRgb(0xCC, 0x79, 0xA7);
                            var mark = l.Magnitude is double mag
                                ? Loc.Get("Load.Prestress.Mark", mag.ToString("G3", CultureInfo.InvariantCulture))
                                : Loc.Get("Load.Prestress.Mark", "").TrimEnd('=', ' '); // 无值：只标符号名、不标数字
                            scene.Labels.Add(new SceneLabel(mp.X + sz * 0.5, mp.Y + sz * 0.8, mark, pcol));
                        }
                        break;
                    }
                case "hydrostatic":
                    foreach (var (x, y, nx, ny) in Positions(l.Target, sz * 1.2))
                    {
                        var q = (l.GammaW ?? 9810) * Math.Max(0, (l.WaterY ?? 0) - y);
                        Arrow(gWater, x, y, nx, ny, sz * 2.2 * q / qmax);
                    }
                    break;
                case "point_force":
                case "point_moment":
                    if (l.Target.Equals("BOX", StringComparison.OrdinalIgnoreCase) && l.BoxX0 is double lx0 && l.BoxY0 is double ly0 && l.BoxX1 is double lx1 && l.BoxY1 is double ly1)
                    {
                        L(gLoad, lx0, ly0, lx1, ly0); L(gLoad, lx1, ly0, lx1, ly1); L(gLoad, lx1, ly1, lx0, ly1); L(gLoad, lx0, ly1, lx0, ly0);
                        Arrow(gLoad, (lx0 + lx1) / 2, (ly0 + ly1) / 2, l.Fx ?? 0, l.Type == "point_moment" ? 0 : (l.Fy ?? 0), sz * 2.2);
                    }
                    else
                    {
                        foreach (var (x, y, _, _) in Positions(l.Target, sz))
                        {
                            if (l.Type == "point_force")
                                Arrow(gLoad, x, y, l.Fx ?? 0, l.Fy ?? 0, sz * 2.8 * Math.Sqrt((l.Fx ?? 0) * (l.Fx ?? 0) + (l.Fy ?? 0) * (l.Fy ?? 0)) / fmax);
                            else
                                Arrow(gLoad, x, y, 0, 1, sz * 2); // moment marker
                        }
                    }
                    break;
                case "body":
                case "gravity":
                    var gparts = ProjectDbService.ParseTargets(l.Target);
                    var gregions = gparts.Where(x => x.Kind == "region" && x.Id is long).Select(x => x.Id!.Value).ToHashSet();
                    var gall = gparts.Count == 0 || gparts.Any(x => x.Kind == "all");
                    foreach (var r in p.Regions)
                    {
                        if (vis != null && !vis.IsRegionVisible(r)) continue;
                        if (!gall && !gregions.Contains(r.Id)) continue;
                        var outer = p.Loops.FirstOrDefault(x => x.RegionId == r.Id && x.Role == "outer");
                        if (outer == null) continue;
                        var v = GeometryService.TessellateLoop(p, outer, 8);
                        if (v.Count == 0) continue;
                        double cx = v.Average(q => q.X), cy = v.Average(q => q.Y);
                        if (l.Type == "gravity") Arrow(gLoad, cx, cy - sz, l.Gx ?? 0, l.Gy ?? -9.81, sz * 2);
                        else Arrow(gLoad, cx + sz * 2, cy, l.Kh ?? 0, -(l.Kv ?? 0), sz * 2);
                    }
                    break;
            }
        }
        foreach (var g in new[] { gFix, gSpring, gDisp, gLoad, gWater, gHead, gSeep, gPre })
        {
            if (g.Points.Count == 0) continue;
            scene.LineGroups.Add(g);
            // 符号画在土体外侧，须计入 Fit/ZoomExtents 包围盒，否则缩放适配后粉红三角/滚轴会落在视口外「消失」
            if (includeInBounds != null)
                foreach (var pt in g.Points)
                    includeInBounds(pt.X, pt.Y);
        }
    }

    public SceneModel Build(ProjectData project, MeshGeometryData? mesh, IReadOnlyCollection<int>? badElements = null, ViewportVisibility? visibility = null, ViewportColorMode colorMode = ViewportColorMode.Material)
    {
        var vis = visibility;
        var tab = vis?.WorkTab ?? WorkTabLayers.Geom;
        var scene = new SceneModel();
        double minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        bool has = false;

        void Acc(double x, double y)
        {
            has = true;
            minX = Math.Min(minX, x); minY = Math.Min(minY, y);
            maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
        }
        void Add(Point3DCollection c, double x0, double y0, double x1, double y1, bool acc = true, double z = 0)
        {
            c.Add(new Point3D(x0, y0, z)); c.Add(new Point3D(x1, y1, z));
            if (acc) { Acc(x0, y0); Acc(x1, y1); }
        }

        // 填充色按着色模式；几何线框统一浅蓝
        var regionColor = project.Regions.ToDictionary(r => r.Id, r => ColorAssign.RegionFill(project, r, colorMode));
        scene.Legend.Clear();
        switch (colorMode)
        {
            case ViewportColorMode.Property:
                foreach (var f in project.FaceProps)
                    scene.Legend.Add(new SceneLegendItem { Name = f.Name, Brush = ColorAssign.BrushOf(ColorAssign.FacePropColor(project, f.Id)) });
                scene.LegendTitle = Loc.Get("ColorMode.Property");
                break;
            case ViewportColorMode.MeshGroup:
                foreach (var g in MeshControlService.Groups(project))
                    scene.Legend.Add(new SceneLegendItem { Name = Loc.Get("Tree.MeshGroupLegend", g.Name, g.Regions.Count), Brush = ColorAssign.BrushOf(ColorAssign.MeshGroupColor(project, g.Name)) });
                if (project.Regions.Any(r => string.IsNullOrWhiteSpace(r.MeshGroup)))
                    scene.Legend.Add(new SceneLegendItem { Name = Loc.Get("Tree.Ungrouped"), Brush = ColorAssign.BrushOf(ColorAssign.Ungrouped) });
                scene.LegendTitle = Loc.Get("ColorMode.MeshGroup");
                break;
            default:
                foreach (var m in project.Materials)
                    if (project.Regions.Any(r => r.MaterialId == m.Id))
                        scene.Legend.Add(new SceneLegendItem { Name = $"{m.Name} (M{m.Id})", Brush = ColorAssign.BrushOf(ColorAssign.MaterialColor(project, m.Id)) });
                scene.LegendTitle = Loc.Get("ColorMode.Material");
                break;
        }

        // 区域：由几何环（含圆弧、孔）绘制，颜色=材料（尊重网格组/区域显隐）
        foreach (var r in project.Regions)
        {
            if (vis != null && !vis.IsRegionVisible(r)) continue;
            var g = new SceneLineGroup { Color = GeomLightBlue, Thickness = 2.5 };
            var loops = project.Loops.Where(l => l.RegionId == r.Id).ToList();
            double wxMin = double.PositiveInfinity, wxMax = double.NegativeInfinity;
            void Seg((double X, double Y) a, (double X, double Y) b)
            {
                Add(g.Points, a.X, a.Y, b.X, b.Y, true, 0.02);
                Add(scene.RegionLines, a.X, a.Y, b.X, b.Y, false);
                wxMin = Math.Min(wxMin, Math.Min(a.X, b.X)); wxMax = Math.Max(wxMax, Math.Max(a.X, b.X));
            }
            if (loops.Count == 0)
            {
                var pts = Outline(r);
                for (int i = 0; i < pts.Count; i++) Seg(pts[i], pts[(i + 1) % pts.Count]);
            }
            else
            {
                foreach (var loop in loops)
                    foreach (var signed in GeometryService.ParseEdges(loop.EdgesJson))
                    {
                        var eid = Math.Abs(signed);
                        if (project.Edges.FirstOrDefault(e => e.Id == eid) is not { } ee) continue;
                        var pts = GeometryService.TessellateEdge(project, ee);
                        if (signed < 0) pts.Reverse();
                        for (int i = 0; i < pts.Count; i++)
                        { wxMin = Math.Min(wxMin, pts[i].X); wxMax = Math.Max(wxMax, pts[i].X); }
                        if (vis != null && !vis.IsEdgeVisible(eid)) continue;
                        for (int i = 0; i + 1 < pts.Count; i++) Seg(pts[i], pts[i + 1]);
                    }
            }
            if (g.Points.Count > 0) scene.LineGroups.Add(g);
            if (WaterService.ParseLine(r.WaterLineJson) is { } wl && wxMax > wxMin)
            {
                var xs = new List<double> { wxMin, wxMax };
                xs.AddRange(wl.Select(p => p.X).Where(x => x > wxMin && x < wxMax));
                xs.Sort();
                for (int i = 0; i + 1 < xs.Count; i++)
                    Add(scene.WaterLines, xs[i], WaterService.LineAt(wl, xs[i]), xs[i + 1], WaterService.LineAt(wl, xs[i + 1]), false);
            }
            else if (r.WaterTableY is double wy && wxMax > wxMin)
                Add(scene.WaterLines, wxMin, wy, wxMax, wy, false);
        }

        // 未剖分时对面做淡色填充（含孔剔除），视口可看出已生成面
        if (mesh == null || !WorkTabLayers.ShowMesh(tab) || mesh.Elements.Count == 0)
        {
            var paleFills = new Dictionary<Color, SceneFillGroup>();
            foreach (var r in project.Regions)
            {
                if (vis != null && !vis.IsRegionVisible(r)) continue;
                var baseCol = regionColor[r.Id];
                // 淡色：向白混合约一半
                var col = Color.FromRgb(
                    (byte)(baseCol.R + (255 - baseCol.R) / 2),
                    (byte)(baseCol.G + (255 - baseCol.G) / 2),
                    (byte)(baseCol.B + (255 - baseCol.B) / 2));
                var outerLoop = project.Loops.FirstOrDefault(l => l.RegionId == r.Id && l.Role == "outer");
                List<V2> outerPts;
                if (outerLoop != null)
                    outerPts = GeometryService.TessellateLoop(project, outerLoop, 64).Select(v => new V2(v.X, v.Y)).ToList();
                else
                {
                    var outline = Outline(r);
                    if (outline.Count < 3) continue;
                    outerPts = outline.Select(p => new V2(p.X, p.Y)).ToList();
                }
                if (outerPts.Count < 3) continue;
                var holes = project.Loops.Where(l => l.RegionId == r.Id && l.Role == "hole")
                    .Select(l => (IReadOnlyList<V2>)GeometryService.TessellateLoop(project, l, 64).Select(v => new V2(v.X, v.Y)).ToList())
                    .ToList();
                var tris = PolygonFill.Triangulate(outerPts, holes);
                if (tris.Count == 0) continue;
                if (!paleFills.TryGetValue(col, out var fg)) paleFills[col] = fg = new SceneFillGroup { Color = col };
                foreach (var pt in tris) fg.Triangles.Add(pt);
            }
            scene.FillGroups.AddRange(paleFills.Values);
        }

        var loopEdges = LineEditService.LoopEdgeIds(project);
        var gFree = new SceneLineGroup { Color = GeomLightBlue, Thickness = 1.6 };
        var gDxf = new SceneLineGroup { Color = GeomLightBlue, Thickness = 1.6 };
        foreach (var e in project.Edges.Where(e => !loopEdges.Contains(e.Id)))
        {
            if (vis != null && !vis.IsEdgeVisible(e.Id)) continue;
            var pts = GeometryService.TessellateEdge(project, e);
            var g = e.Source == "dxf" ? gDxf : gFree;
            for (int i = 0; i + 1 < pts.Count; i++) Add(g.Points, pts[i].X, pts[i].Y, pts[i + 1].X, pts[i + 1].Y, true, 0.025);
        }
        // 嵌入线（橙色粗线）与播种边（品红，按播种段数画刻度）
        var gEmb = new SceneLineGroup { Color = Color.FromRgb(0xFF, 0x8C, 0x00), Thickness = 2.4 };
        foreach (var em in project.EmbeddedLines)
            if ((vis == null || vis.IsEdgeVisible(em.EdgeId)) && project.Edges.FirstOrDefault(e => e.Id == em.EdgeId) is { } ee)
            {
                var pts = GeometryService.TessellateEdge(project, ee);
                for (int i = 0; i + 1 < pts.Count; i++) Add(gEmb.Points, pts[i].X, pts[i].Y, pts[i + 1].X, pts[i + 1].Y, true, 0.03);
            }
        if (gEmb.Points.Count > 0) scene.LineGroups.Add(gEmb);
        var gSeed = new SceneLineGroup { Color = Color.FromRgb(0xFF, 0x40, 0xFF), Thickness = 1.8 };
        foreach (var se in project.Edges.Where(e => e.HasSeed && WorkTabLayers.ShowSeed(tab)))
        {
            if (vis != null && !vis.IsEdgeVisible(se.Id)) continue;
            var c = LineEditService.CurveOf(project, se); if (c == null) continue;
            var n = MeshControlService.ExpectedSegments(se, c.Length) ?? 1;
            var r = se.SeedBias ?? 1.0;
            double tot = 0; var w = new double[n]; for (int i = 0; i < n; i++) { w[i] = Math.Pow(r, i); tot += w[i]; }
            double acc = 0; var tick = Math.Max(c.Length, 1) * 0.01 + 0.05;
            for (int i = 0; i <= n; i++)
            {
                var pt = c.At(acc / tot); if (i < n) acc += w[i];
                var dvec = (c.At(Math.Min(1, acc / tot + 1e-3)) - c.At(Math.Max(0, acc / tot - 1e-3))).Unit;
                var nn = new Geometry.V2(-dvec.Y, dvec.X) * tick;
                Add(gSeed.Points, pt.X - nn.X, pt.Y - nn.Y, pt.X + nn.X, pt.Y + nn.Y, false, 0.035);
            }
        }
        if (gSeed.Points.Count > 0) scene.LineGroups.Add(gSeed);
        // 结构构件（第 5 步）：粗线 + 截面轮廓（±h/2）+ 局部坐标轴（x' 红 沿构件起→终，y' 绿）
        var memberStrokes = new Dictionary<string, SceneLineGroup>();
        SceneLineGroup MemberStroke(StructTemplate tpl, double thickness)
        {
            var color = ColorAssign.TemplateColor(project, tpl);
            var key = color.ToString() + ":" + thickness.ToString(CultureInfo.InvariantCulture);
            if (!memberStrokes.TryGetValue(key, out var g))
            {
                g = new SceneLineGroup { Color = color, Thickness = thickness };
                memberStrokes[key] = g;
            }
            return g;
        }
        var gSect = new SceneLineGroup { Color = Color.FromRgb(0x60, 0x80, 0xFF), Thickness = 1.2 };
        var gBond = new SceneLineGroup { Color = Color.FromRgb(0x8B, 0x45, 0x13), Thickness = 4.0 };
        var gAx = new SceneLineGroup { Color = Color.FromRgb(0xE0, 0x10, 0x10), Thickness = 2.0 };
        var gAy = new SceneLineGroup { Color = Color.FromRgb(0x10, 0xB0, 0x10), Thickness = 2.0 };
        double span = Math.Max(1.0, project.Points.Count > 0 ? Math.Max(project.Points.Max(q => q.X) - project.Points.Min(q => q.X), project.Points.Max(q => q.Y) - project.Points.Min(q => q.Y)) : 1);
        var secShown = SectionDisplay.Read(project);
        double secFactor = SectionDisplay.LengthFactor(project);
        SectionDisplay.Dims secDims = default;
        var gSecEdge = new SceneLineGroup { Color = Color.FromRgb(0x10, 0x20, 0x60), Thickness = 1.4 };
        var secFills = new Dictionary<Color, SceneFillGroup>();
        void AddSectionBand(List<(double X, double Y)> axis, Color c)
        {
            double half = SectionDisplay.HalfDepthInModel(secDims, secFactor);
            if (half <= 0) return;
            var fc = Color.FromArgb(0xA0, c.R, c.G, c.B);
            if (!secFills.TryGetValue(fc, out var fg)) secFills[fc] = fg = new SceneFillGroup { Color = fc };
            var quads = SectionDisplay.Band(axis, half);
            foreach (var q in quads)
            {
                foreach (var k in new[] { 0, 1, 2, 0, 2, 3 }) fg.Triangles.Add(new Point3D(q[k].X, q[k].Y, SectionZ));
                Add(gSecEdge.Points, q[0].X, q[0].Y, q[1].X, q[1].Y, false, 0.046);
                Add(gSecEdge.Points, q[3].X, q[3].Y, q[2].X, q[2].Y, false, 0.046);
            }
            if (quads.Count == 0) return;
            var a = quads[0]; var z = quads[^1];
            Add(gSecEdge.Points, a[0].X, a[0].Y, a[3].X, a[3].Y, false, 0.046);
            Add(gSecEdge.Points, z[1].X, z[1].Y, z[2].X, z[2].Y, false, 0.046);
            if (secDims.Kind == SectionLibrary.Pipe && secDims.Wall > 0 && secDims.Wall * 2 < secDims.Depth)
                foreach (var q in SectionDisplay.Band(axis, half - secDims.Wall * secFactor))
                {
                    Add(gSecEdge.Points, q[0].X, q[0].Y, q[1].X, q[1].Y, false, 0.046);
                    Add(gSecEdge.Points, q[3].X, q[3].Y, q[2].X, q[2].Y, false, 0.046);
                }
        }
        foreach (var m in project.StructMembers)
        {
            if (!WorkTabLayers.ShowStruct(tab)) break;
            var t = project.StructTemplates.FirstOrDefault(x => x.Id == m.TemplateId); if (t == null) continue;
            bool beam = t.Type is "pile" or "wall" or "beam";
            var h = t.Type == "pile" ? t.D ?? 0 : t.Type == "wall" ? t.T ?? 0 : 0;
            // 勾选“显示截面”：按实际截面高度画实宽带（m → 工程长度单位）
            bool meshOn = vis == null || vis.IsMeshOfMemberVisible(m);

            bool showSec = meshOn && secShown.Contains(t.Id) && SectionDisplay.TryGetDims(project, t, out secDims);
            if (showSec) h = 0;
            var lines = new List<(Geometry.Curve C, SceneLineGroup G, long? EdgeId)>();
            foreach (var id in StructService.Edges(m.EdgesJson))
                if (project.Edges.FirstOrDefault(e => e.Id == id) is { } ee && LineEditService.CurveOf(project, ee) is { } cc)
                    lines.Add((cc, MemberStroke(t, beam ? 4.5 : t.Type == "anchor" ? 2.0 : 3.5), id));
            foreach (var id in StructService.Edges(m.BondEdgesJson))
                if (project.Edges.FirstOrDefault(e => e.Id == id) is { } ee && LineEditService.CurveOf(project, ee) is { } cc)
                    lines.Add((cc, gBond, id));
            if (m.ChainJson != null)
            {
                double[][] ch;
                try { ch = System.Text.Json.JsonSerializer.Deserialize<double[][]>(m.ChainJson) ?? Array.Empty<double[]>(); }
                catch { ch = Array.Empty<double[]>(); }
                for (int i = 0; i + 1 < ch.Length; i++)
                {
                    if (ch[i] is { Length: >= 2 } a && ch[i + 1] is { Length: >= 2 } b)
                        lines.Add((new Geometry.Curve(new(a[0], a[1]), new(b[0], b[1])), MemberStroke(t, 4.5), null));
                }
            }
            foreach (var (c, g, eid) in lines)
            {
                var pts = c.Tessellate(16);
                if (showSec && g != gBond)
                {
                    List<(double X, double Y)>? meshAxis = eid is long edgeId ? SectionDisplay.MeshAxis(project, mesh, edgeId) : null;
                    if (meshAxis is { Count: >= 2 })
                    {
                        foreach (var seg in SectionDisplay.Segments(meshAxis))
                            AddSectionBand(seg, g.Color);
                    }
                    else
                        AddSectionBand(pts.Select(q => (q.X, q.Y)).ToList(), g.Color);
                }
                for (int i = 0; i + 1 < pts.Count; i++) Add(g.Points, pts[i].X, pts[i].Y, pts[i + 1].X, pts[i + 1].Y, true, 0.045);
                if (h > 0)
                    for (int i = 0; i + 1 < pts.Count; i++)
                    {
                        var d = (pts[i + 1] - pts[i]).Unit; var nrm = new Geometry.V2(-d.Y, d.X) * (h / 2);
                        Add(gSect.Points, pts[i].X + nrm.X, pts[i].Y + nrm.Y, pts[i + 1].X + nrm.X, pts[i + 1].Y + nrm.Y, false, 0.044);
                        Add(gSect.Points, pts[i].X - nrm.X, pts[i].Y - nrm.Y, pts[i + 1].X - nrm.X, pts[i + 1].Y - nrm.Y, false, 0.044);
                    }
            }
            if (lines.Count > 0)
            {
                var c0 = lines[lines.Count / 2].C; var mid = c0.Mid;
                var dx = (c0.At(0.51) - c0.At(0.49)).Unit; var dy = new Geometry.V2(-dx.Y, dx.X);
                var L = span * 0.04;
                void Arrow(SceneLineGroup g, Geometry.V2 dir)
                {
                    var tip = mid + dir * L; var bk = new Geometry.V2(-dir.Y, dir.X) * (L * 0.2);
                    Add(g.Points, mid.X, mid.Y, tip.X, tip.Y, false, 0.05);
                    var b1 = tip - dir * (L * 0.3) + bk; var b2 = tip - dir * (L * 0.3) - bk;
                    Add(g.Points, tip.X, tip.Y, b1.X, b1.Y, false, 0.05); Add(g.Points, tip.X, tip.Y, b2.X, b2.Y, false, 0.05);
                }
                Arrow(gAx, dx); Arrow(gAy, dy);
            }
        }
        scene.FillGroups.AddRange(secFills.Values.Where(f => f.Triangles.Count > 0));
        if (gSecEdge.Points.Count > 0) scene.LineGroups.Add(gSecEdge);
        foreach (var g in memberStrokes.Values)
            if (g.Points.Count > 0) scene.LineGroups.Add(g);
        foreach (var g in new[] { gSect, gBond, gAx, gAy })
            if (g.Points.Count > 0) scene.LineGroups.Add(g);
        if (gFree.Points.Count > 0) scene.LineGroups.Add(gFree);
        if (gDxf.Points.Count > 0) scene.LineGroups.Add(gDxf);
        foreach (var q in project.Points)
        {
            if (!WorkTabLayers.ShowPoints(tab)) break;
            if (vis != null && !vis.IsPointVisible(q.Id)) continue;
            scene.GeoPoints.Add(new Point3D(q.X, q.Y, 0.03)); Acc(q.X, q.Y);
        }

        if (mesh != null && WorkTabLayers.ShowMesh(tab))
        {
            // 网格组显隐：只画「至少一侧单元仍可见」的边。旧逻辑把隐藏组全部节点打进集合，
            // 再丢弃触碰这些节点的边 → 两组合界共享边/节点被整条丢掉（视口交界缺线）。
            var visibleMeshNodes = new HashSet<int>();
            // tree hide OR stage activation filter: either triggers mesh-line clipping (fills already use IsMeshOfRegionVisible)
            var filterMeshByGroup = vis != null && (vis.HiddenMeshGroups.Count > 0 || vis.HasStageFilter || vis.HasCasePreview);
            if (filterMeshByGroup)
            {
                var seenEdges = new HashSet<(int, int)>();
                void AddMeshEdge(int a, int b)
                {
                    if (a > b) (a, b) = (b, a);
                    if (a == b || !seenEdges.Add((a, b))) return;
                    if (mesh.Nodes.TryGetValue(a, out var na) && mesh.Nodes.TryGetValue(b, out var nb))
                        Add(scene.MeshLines, na.X, na.Y, nb.X, nb.Y);
                }
                for (int k = 0; k < mesh.Elements.Count; k++)
                {
                    var ent = k < mesh.ElementEntities.Count ? mesh.ElementEntities[k] : 0;
                    if (mesh.SurfaceRegion.TryGetValue(ent, out var hidRid)
                        && project.Regions.FirstOrDefault(r => r.Id == hidRid) is { } hr && !vis!.IsMeshOfRegionVisible(hr))
                        continue;
                    var el = mesh.Elements[k];
                    var ids = el.D is int d ? new[] { el.A, el.B, el.C, d } : new[] { el.A, el.B, el.C };
                    if (!ids.All(mesh.Nodes.ContainsKey)) continue;
                    for (int i = 0; i < ids.Length; i++)
                        AddMeshEdge(ids[i], ids[(i + 1) % ids.Length]);
                    foreach (var nid in ids) visibleMeshNodes.Add(nid);
                }
                // 1D 杆系边不在 Elements 里：仅当两端都属可见构件网格时保留
                var visible1d = new HashSet<int>();
                foreach (var mem in project.StructMembers.Where(mem => vis!.IsMeshOfMemberVisible(mem)))
                    foreach (var eid in StructService.Edges(mem.EdgesJson).Concat(StructService.Edges(mem.BondEdgesJson)))
                        if (project.MeshMap.FirstOrDefault(mm => mm.Dim == 1 && mm.GeoId == eid) is { } mm1)
                            foreach (var nid in (System.Text.Json.JsonSerializer.Deserialize<List<int>>(mm1.NodeIdsJson) ?? new()))
                                visible1d.Add(nid);
                foreach (var nid in visible1d) visibleMeshNodes.Add(nid);
                foreach (var (a, b) in mesh.Edges)
                {
                    var key = a <= b ? (a, b) : (b, a);
                    if (seenEdges.Contains(key)) continue;
                    if (visible1d.Count > 0 && visible1d.Contains(a) && visible1d.Contains(b))
                        AddMeshEdge(a, b);
                }
            }
            else
            {
                foreach (var (a, b) in mesh.Edges)
                {
                    if (mesh.Nodes.TryGetValue(a, out var na) && mesh.Nodes.TryGetValue(b, out var nb))
                        Add(scene.MeshLines, na.X, na.Y, nb.X, nb.Y);
                }
            }
            // 单元按区域材料着色
            var fills = new Dictionary<Color, SceneFillGroup>();
            for (int k = 0; k < mesh.Elements.Count; k++)
            {
                var ent = k < mesh.ElementEntities.Count ? mesh.ElementEntities[k] : 0;
                if (vis != null && mesh.SurfaceRegion.TryGetValue(ent, out var hidRid)
                    && project.Regions.FirstOrDefault(r => r.Id == hidRid) is { } hr && !vis.IsMeshOfRegionVisible(hr)) continue;
                var col = mesh.SurfaceRegion.TryGetValue(ent, out var rid) && regionColor.TryGetValue(rid, out var c) ? c : Colors.DimGray;
                if (!fills.TryGetValue(col, out var fg)) fills[col] = fg = new SceneFillGroup { Color = col };
                var el = mesh.Elements[k];
                var ids = el.D is int d ? new[] { el.A, el.B, el.C, d } : new[] { el.A, el.B, el.C };
                if (!ids.All(mesh.Nodes.ContainsKey)) continue;
                var p = ids.Select(i => mesh.Nodes[i]).ToArray();
                for (int t = 1; t + 1 < p.Length; t++)
                {
                    fg.Triangles.Add(new Point3D(p[0].X, p[0].Y, -0.01));
                    fg.Triangles.Add(new Point3D(p[t].X, p[t].Y, -0.01));
                    fg.Triangles.Add(new Point3D(p[t + 1].X, p[t + 1].Y, -0.01));
                }
            }
            scene.FillGroups.AddRange(fills.Values);
            // 畸形单元：红色粗框
            if (badElements is { Count: > 0 })
            {
                var gBad = new SceneLineGroup { Color = Colors.Red, Thickness = 3.0 };
                foreach (var k in badElements)
                {
                    if (k < 0 || k >= mesh.Elements.Count) continue;
                    var el = mesh.Elements[k];
                    var ids = el.D is int d ? new[] { el.A, el.B, el.C, d } : new[] { el.A, el.B, el.C };
                    if (!ids.All(mesh.Nodes.ContainsKey)) continue;
                    for (int i = 0; i < ids.Length; i++)
                    {
                        var a = mesh.Nodes[ids[i]]; var b = mesh.Nodes[ids[(i + 1) % ids.Length]];
                        Add(gBad.Points, a.X, a.Y, b.X, b.Y, false, 0.04);
                    }
                }
                scene.LineGroups.Add(gBad);
            }

            // 节点/单元编号与搜索高亮
            if (vis is { ShowNodeNumbers: true } || vis?.HighlightNodeId is int)
            {
                var hiN = vis?.HighlightNodeId;
                foreach (var (nid, n) in mesh.Nodes)
                {
                    if (filterMeshByGroup && !visibleMeshNodes.Contains(nid)) continue;
                    if (vis is { ShowNodeNumbers: true })
                        scene.Labels.Add(new SceneLabel(n.X, n.Y, nid.ToString(CultureInfo.InvariantCulture),
                            Color.FromRgb(0xFF, 0xE0, 0x80)));
                    if (hiN == nid)
                    {
                        var r = Math.Max(Math.Max(maxX - minX, maxY - minY) * 0.012, 0.05);
                        var g = new SceneLineGroup { Color = Color.FromRgb(0xFF, 0x40, 0xFF), Thickness = 2.5 };
                        Add(g.Points, n.X - r, n.Y - r, n.X + r, n.Y + r, false, 0.05);
                        Add(g.Points, n.X - r, n.Y + r, n.X + r, n.Y - r, false, 0.05);
                        scene.LineGroups.Add(g);
                        scene.Labels.Add(new SceneLabel(n.X, n.Y + r * 1.5, "N" + nid.ToString(CultureInfo.InvariantCulture),
                            Color.FromRgb(0xFF, 0x80, 0xFF)));
                    }
                }
            }
            if (vis is { ShowElementNumbers: true } || vis?.HighlightElementIndex is int)
            {
                var hiE = vis?.HighlightElementIndex;
                for (int k = 0; k < mesh.Elements.Count; k++)
                {
                    var ent = k < mesh.ElementEntities.Count ? mesh.ElementEntities[k] : 0;
                    if (vis != null && mesh.SurfaceRegion.TryGetValue(ent, out var hidRid2)
                        && project.Regions.FirstOrDefault(r => r.Id == hidRid2) is { } hr2 && !vis.IsMeshOfRegionVisible(hr2)) continue;
                    var el = mesh.Elements[k];
                    var ids = el.D is int d2 ? new[] { el.A, el.B, el.C, d2 } : new[] { el.A, el.B, el.C };
                    if (!ids.All(mesh.Nodes.ContainsKey)) continue;
                    var cx = ids.Average(i => mesh.Nodes[i].X);
                    var cy = ids.Average(i => mesh.Nodes[i].Y);
                    if (vis is { ShowElementNumbers: true })
                        scene.Labels.Add(new SceneLabel(cx, cy, (k + 1).ToString(CultureInfo.InvariantCulture),
                            Color.FromRgb(0x80, 0xE0, 0xFF)));
                    if (hiE == k)
                    {
                        var g = new SceneLineGroup { Color = Color.FromRgb(0xFF, 0x40, 0xFF), Thickness = 3.0 };
                        for (int i = 0; i < ids.Length; i++)
                        {
                            var a = mesh.Nodes[ids[i]]; var b = mesh.Nodes[ids[(i + 1) % ids.Length]];
                            Add(g.Points, a.X, a.Y, b.X, b.Y, false, 0.05);
                        }
                        scene.LineGroups.Add(g);
                        scene.Labels.Add(new SceneLabel(cx, cy, "E" + (k + 1).ToString(CultureInfo.InvariantCulture),
                            Color.FromRgb(0xFF, 0x80, 0xFF)));
                    }
                }
            }
        }

        if (has && WorkTabLayers.ShowBcLoad(tab)) AddBcLoadGlyphs(project, scene, mesh, maxX - minX, maxY - minY, vis, Acc);

        if (has)
        {
            scene.Center = new Point3D((minX + maxX) / 2, (minY + maxY) / 2, 0);
            scene.BoundsWidth = Math.Max(maxX - minX, 1e-3);
            scene.BoundsHeight = Math.Max(maxY - minY, 1e-3);
            scene.Extent = Math.Max(scene.BoundsWidth, scene.BoundsHeight);
        }
        else
        {
            scene.Center = new Point3D(0, 0, 0);
        }

                AddGuides(scene, vis, has ? scene.Extent : 20);

var meshInfo = mesh == null ? Loc.Get("Scene.NoMesh")
            : Loc.Get("Scene.Mesh", Path.GetFileName(mesh.SourcePath), mesh.NodeCount, mesh.ElementCount);
        var legend = string.Join("  ", scene.Legend.Select(l => l.Name));
        scene.StatusText = Loc.Get("Scene.Status",
            Path.GetFileName(project.ProjectPath.TrimEnd('\\', '/')),
            project.Regions.Count, project.Points.Count, project.Edges.Count,
            project.Edges.Count(e => !loopEdges.Contains(e.Id)), meshInfo, legend);
        return scene;
    }

    /// <summary>视口栅格与原点（不计入包围盒）。栅格间距随模型尺度取整；原点为红 X / 绿 Y 轴 + O 标注。</summary>
    private static void AddGuides(SceneModel scene, ViewportVisibility? vis, double extent)
    {
        bool showGrid = vis?.ShowGrid ?? true;
        bool showOrigin = vis?.ShowOrigin ?? false;
        if (!showGrid && !showOrigin) return;

        double half = Math.Max(extent * 1.6, 20);
        double rough = half / 10;
        double mag = Math.Pow(10, Math.Floor(Math.Log10(Math.Max(rough, 1e-9))));
        double norm = rough / mag;
        double step = norm < 1.5 ? mag : norm < 3.5 ? 2 * mag : norm < 7.5 ? 5 * mag : 10 * mag;
        double majorStep = step * 5;
        double lim = Math.Ceiling(half / majorStep) * majorStep;
        const double z = -0.02;

        if (showGrid)
        {
            var minor = new SceneLineGroup { Color = Color.FromRgb(0x3A, 0x3A, 0x42), Thickness = 0.5 };
            var major = new SceneLineGroup { Color = Color.FromRgb(0x55, 0x55, 0x60), Thickness = 0.9 };
            for (double x = -lim; x <= lim + step * 0.5; x += step)
            {
                double ax = Math.Abs(x);
                bool isMajor = Math.Abs(ax / majorStep - Math.Round(ax / majorStep)) < 1e-9;
                if (ax < step * 0.01) continue;
                var g = isMajor ? major : minor;
                g.Points.Add(new Point3D(x, -lim, z));
                g.Points.Add(new Point3D(x, lim, z));
            }
            for (double y = -lim; y <= lim + step * 0.5; y += step)
            {
                double ay = Math.Abs(y);
                bool isMajor = Math.Abs(ay / majorStep - Math.Round(ay / majorStep)) < 1e-9;
                if (ay < step * 0.01) continue;
                var g = isMajor ? major : minor;
                g.Points.Add(new Point3D(-lim, y, z));
                g.Points.Add(new Point3D(lim, y, z));
            }
            if (minor.Points.Count > 0) scene.LineGroups.Add(minor);
            if (major.Points.Count > 0) scene.LineGroups.Add(major);
        }

        if (showOrigin)
        {
            double axis = Math.Max(lim, majorStep * 2);
            var xAxis = new SceneLineGroup { Color = Color.FromRgb(0xE0, 0x55, 0x55), Thickness = 1.8 };
            var yAxis = new SceneLineGroup { Color = Color.FromRgb(0x55, 0xC0, 0x55), Thickness = 1.8 };
            xAxis.Points.Add(new Point3D(-axis, 0, z));
            xAxis.Points.Add(new Point3D(axis, 0, z));
            yAxis.Points.Add(new Point3D(0, -axis, z));
            yAxis.Points.Add(new Point3D(0, axis, z));
            double a = Math.Max(step * 0.6, axis * 0.03);
            xAxis.Points.Add(new Point3D(axis, 0, z));
            xAxis.Points.Add(new Point3D(axis - a, a * 0.5, z));
            xAxis.Points.Add(new Point3D(axis, 0, z));
            xAxis.Points.Add(new Point3D(axis - a, -a * 0.5, z));
            yAxis.Points.Add(new Point3D(0, axis, z));
            yAxis.Points.Add(new Point3D(a * 0.5, axis - a, z));
            yAxis.Points.Add(new Point3D(0, axis, z));
            yAxis.Points.Add(new Point3D(-a * 0.5, axis - a, z));
            scene.LineGroups.Add(xAxis);
            scene.LineGroups.Add(yAxis);
            scene.Labels.Add(new SceneLabel(axis + a * 0.3, 0, "X", Color.FromRgb(0xE0, 0x55, 0x55)));
            scene.Labels.Add(new SceneLabel(0, axis + a * 0.3, "Y", Color.FromRgb(0x55, 0xC0, 0x55)));
            scene.Labels.Add(new SceneLabel(-a * 1.2, -a * 1.2, "O", Color.FromRgb(0xFF, 0xD7, 0x00)));
        }
    }
}
