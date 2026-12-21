using System.Globalization;
using Geo2D.App.Services;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;

namespace Geo2D.App.Post;

/// <summary>把后处理状态画进 SceneModel：云图（变形后）、变形网格线、色阶图例。</summary>
public static class PostSceneBuilder
{
    public static void Apply(SceneModel scene, PostViewModel vm)
    {
        var d = vm.Data; var t = vm.Current;
        if (d == null || t == null || vm.Quantity == null) return;
        scene.PostMode = true;
        var q = vm.Quantity.Q;
        var field = PostService.NodalField(d, t, q);
        var (lo, hi) = vm.Range(field);
        var unit = PostService.Unit(q);
        // 渗流场无位移，强制 undeformed，避免零位移误开变形开关
        var sc = (t.IsSeepage || d.IsSeepage) ? 0 : vm.Scale();
        (double X, double Y) P(long n)
        {
            if (!d.Nodes.TryGetValue(n, out var p))
            {
                // 梁孪生节点不在土网格表里：落到对应土节点。
                if (n >= TclStructElems.StructNodeBase && n < TclStructElems.GenNodeBase)
                    d.Nodes.TryGetValue(n - TclStructElems.StructNodeBase, out p);
                else if (ContactIds.IsBridgeNode((int)n))
                    d.Nodes.TryGetValue(n - ContactIds.BridgeBase, out p);
                else if (ContactIds.IsSplitNode((int)n))
                    d.Nodes.TryGetValue(n - ContactIds.SplitNodeBase, out p);
                else
                    return (0, 0);
            }
            if (sc == 0 || !t.Disp.TryGetValue(n, out var u)) return p;
            return (p.X + sc * u.Ux, p.Y + sc * u.Uy);
        }
        var c = new SceneContour { Bands = PostService.LevelColors(vm.Levels) };
        var mesh = new SceneLineGroup { Color = Color.FromRgb(0x30, 0x30, 0x30), Thickness = 0.6 };
        foreach (var (_, conn, _) in d.Cells)
        {
            void V(long n) { var p = P(n); c.Positions.Add(new Point3D(p.X, p.Y, -0.01)); c.U.Add(PostService.ToU(field.GetValueOrDefault(n) * unit, lo, hi)); }
            for (int k = 1; k + 1 < conn.Length; k++) { V(conn[0]); V(conn[k]); V(conn[k + 1]); }
            if (vm.ShowMesh)
                for (int k = 0; k < conn.Length; k++)
                {
                    var a = P(conn[k]); var b = P(conn[(k + 1) % conn.Length]);
                    mesh.Points.Add(new Point3D(a.X, a.Y, 0.005)); mesh.Points.Add(new Point3D(b.X, b.Y, 0.005));
                }
        }
        if (vm.ShowContour) scene.Contours.Add(c);
        if (mesh.Points.Count > 0) scene.LineGroups.Add(mesh);
        if (!t.IsSeepage) PostDiagrams.Draw(scene, d, t, vm.Diagram, vm.DiagramScale(), vm.ShowMaxLabels);
        if (!t.IsSeepage && vm.ShowPlastic) PostPlastic.Draw(scene, d, t, n => P(n));
        PostStreamlines.Draw(scene, d, t, vm.ShowStreamlines && t.IsSeepage);
        if (vm.ViewBox is { } vb)
        {
            scene.Center = new Point3D((vb.X0 + vb.X1) / 2, (vb.Y0 + vb.Y1) / 2, 0);
            scene.BoundsWidth = Math.Abs(vb.X1 - vb.X0); scene.BoundsHeight = Math.Abs(vb.Y1 - vb.Y0);
            scene.Extent = Math.Max(scene.BoundsWidth, scene.BoundsHeight);
        }
        var yellow = Color.FromRgb(0xFF, 0xFF, 0x60);
        if (vm.ShowExtremes && PostQuery.Extremes(field) is { } ex)
        {
            var (mn, vmin, mx, vmax) = ex;
            string F(double v) => (v * unit).ToString("G5", CultureInfo.InvariantCulture);
            var pa = P(mn); var pb = P(mx);
            scene.Labels.Add(new SceneLabel(pa.X, pa.Y, "▼min " + F(vmin), Color.FromRgb(0x90, 0xD0, 0xFF)));
            scene.Labels.Add(new SceneLabel(pb.X, pb.Y, "▲max " + F(vmax), Color.FromRgb(0xFF, 0x90, 0x90)));
        }
        if (vm.QueryPoint is { } qpt && PostQuery.NearestResultNode(d, t, qpt.X, qpt.Y) is long qn)
        {
            var qp = P(qn);
            var tick = 0.006 * Math.Max(1, scene.Extent);
            var g = new SceneLineGroup { Color = yellow, Thickness = 2 };
            g.Points.Add(new Point3D(qp.X - tick, qp.Y, 0.03)); g.Points.Add(new Point3D(qp.X + tick, qp.Y, 0.03));
            g.Points.Add(new Point3D(qp.X, qp.Y - tick, 0.03)); g.Points.Add(new Point3D(qp.X, qp.Y + tick, 0.03));
            scene.LineGroups.Add(g);
            scene.Labels.Add(new SceneLabel(qp.X, qp.Y, Loc.Get("Post.Label.Node", qn, (field.GetValueOrDefault(qn) * unit).ToString("G5", CultureInfo.InvariantCulture)), yellow));
        }
        var cut = PostSection.Parse(vm.CutText);
        if (cut.Count > 0)
        {
            var g = new SceneLineGroup { Color = Color.FromRgb(0xFF, 0x30, 0xFF), Thickness = 2.4 };
            for (int i = 1; i < cut.Count; i++) { g.Points.Add(new Point3D(cut[i - 1].X, cut[i - 1].Y, 0.03)); g.Points.Add(new Point3D(cut[i].X, cut[i].Y, 0.03)); }
            var tick = 0.004 * Math.Max(1, scene.Extent);
            foreach (var p in cut) { g.Points.Add(new Point3D(p.X - tick, p.Y - tick, 0.03)); g.Points.Add(new Point3D(p.X + tick, p.Y + tick, 0.03)); g.Points.Add(new Point3D(p.X - tick, p.Y + tick, 0.03)); g.Points.Add(new Point3D(p.X + tick, p.Y - tick, 0.03)); }
            scene.LineGroups.Add(g);
            scene.Labels.Add(new SceneLabel(cut[0].X, cut[0].Y, "A", Color.FromRgb(0xFF, 0x30, 0xFF)));
            if (cut.Count > 1) scene.Labels.Add(new SceneLabel(cut[^1].X, cut[^1].Y, "B", Color.FromRgb(0xFF, 0x30, 0xFF)));
        }
        scene.Legend.Clear();
        var tname = d.StageOf(vm.Target) is { } st ? Loc.Get("Post.Label.Stage", st.Index, st.Name) : vm.Target;
        if (vm.ShowPlastic && PostPlastic.HasDp(t))
        {
            var (pe, pp, pn) = PostPlastic.Count(t);
            scene.Legend.Add(new SceneLegendItem { Name = Loc.Get("Post.Legend.Plastic", pe, pp), Brush = new SolidColorBrush(Color.FromRgb(0xFF, 0x00, 0xC0)) });
        }
        if (!vm.ShowContour)
        {
            scene.LegendTitle = vm.Diagram != DiagramKind.None ? $"{PostDiagrams.Label(vm.Diagram)}  [{tname}]" : tname;
            if (vm.TabIndex == 7) DrawContacts(scene, t);
            return;
        }
        scene.LegendTitle = $"{vm.Quantity.Label}  [{tname}]" + (sc > 0 ? Loc.Get("Post.Legend.Deform", sc.ToString("G4", CultureInfo.InvariantCulture)) : "");
        for (int i = c.Bands.Count - 1; i >= 0; i--)
        {
            double a = lo + (hi - lo) * i / c.Bands.Count, b = lo + (hi - lo) * (i + 1) / c.Bands.Count;
            scene.Legend.Add(new SceneLegendItem { Name = $"{a:G4} ~ {b:G4}", Brush = new SolidColorBrush(c.Bands[i]) });
        }
        if (vm.TabIndex == 7) DrawContacts(scene, t);
    }

    /// <summary>接触页：法向箭头指向该侧土，切向箭头沿切向。长度含影响长度，图例说明每延米要再除厚度。</summary>
    private static void DrawContacts(SceneModel scene, PostTarget t)
    {
        var fn = new SceneLineGroup { Color = Color.FromRgb(0xC0, 0x20, 0x20), Thickness = 1.6 };
        var ft = new SceneLineGroup { Color = Color.FromRgb(0x20, 0x60, 0xC0), Thickness = 1.2 };
        var scale = Math.Max(scene.Extent, 1) * 0.04;
        foreach (var c in t.Contacts)
        {
            var len = scale * Math.Min(1.5, Math.Abs(ContactPost.FnPerMetre(c)) / 100.0 + 0.25);
            fn.Points.Add(new Point3D(c.X, c.Y, 0.04));
            fn.Points.Add(new Point3D(c.X + c.Nx * len, c.Y + c.Ny * len, 0.04));
            var tlen = scale * 0.6 * Math.Min(1.5, Math.Abs(ContactPost.FtPerMetre(c)) / 100.0 + 0.15);
            var sign = Math.Sign(c.FtN);
            if (sign == 0) sign = 1;
            ft.Points.Add(new Point3D(c.X, c.Y, 0.04));
            ft.Points.Add(new Point3D(c.X + c.Tx * tlen * sign, c.Y + c.Ty * tlen * sign, 0.04));
            scene.Labels.Add(new SceneLabel(c.X, c.Y, ContactPost.FormatLine(c), Color.FromRgb(0x40, 0x20, 0x20)));
        }
        if (fn.Points.Count > 0) scene.LineGroups.Add(fn);
        if (ft.Points.Count > 0) scene.LineGroups.Add(ft);
        scene.Legend.Insert(0, new SceneLegendItem
        {
            Name = Loc.Get("Post.Contact.Hint"),
            Brush = new SolidColorBrush(Color.FromRgb(0xC0, 0x20, 0x20)),
        });
    }
}
