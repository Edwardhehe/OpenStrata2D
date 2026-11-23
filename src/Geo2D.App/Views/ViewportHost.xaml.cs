using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using HelixToolkit.Wpf;

using Geo2D.App.Services;

namespace Geo2D.App.Views;

/// <summary>
/// 视口绑定辅助（仅视图层）：Scene → 可视对象；Overlay（橡皮筋/捕捉/选择）单独快速重绘；
/// 鼠标按正交相机换算为世界坐标后转发给 DrawingController。滚轮缩放、中键平移由 Helix 处理。
/// </summary>
public partial class ViewportHost : UserControl
{
    public static readonly DependencyProperty SceneProperty =
        DependencyProperty.Register(nameof(Scene), typeof(SceneModel), typeof(ViewportHost),
            new PropertyMetadata(null, (d, e) => ((ViewportHost)d).ApplyScene()));

    public static readonly DependencyProperty OverlayProperty =
        DependencyProperty.Register(nameof(Overlay), typeof(OverlayModel), typeof(ViewportHost),
            new PropertyMetadata(null, (d, e) => ((ViewportHost)d).ApplyOverlay()));

    public static readonly DependencyProperty DrawingProperty =
        DependencyProperty.Register(nameof(Drawing), typeof(DrawingController), typeof(ViewportHost), new PropertyMetadata(null));

    private readonly List<Visual3D> _visuals = new();
    private readonly List<Visual3D> _overlay = new();
    private bool _fitted;

    public SceneModel? Scene { get => (SceneModel?)GetValue(SceneProperty); set => SetValue(SceneProperty, value); }
    public OverlayModel? Overlay { get => (OverlayModel?)GetValue(OverlayProperty); set => SetValue(OverlayProperty, value); }
    public DrawingController? Drawing { get => (DrawingController?)GetValue(DrawingProperty); set => SetValue(DrawingProperty, value); }

    public ViewportHost()
    {
        InitializeComponent();
        Loaded += (_, _) => ApplyScene();
        Viewport.SizeChanged += (_, _) => { if (Scene != null && !_fitted) FitCamera(Scene); };
        Viewport.PreviewMouseLeftButtonDown += OnLeftDown;
        Viewport.PreviewMouseLeftButtonUp += OnLeftUp;
        Viewport.PreviewMouseRightButtonDown += OnRightDown;
        Viewport.PreviewMouseMove += OnMove;
    }

    // ------------------------------------------------------------ 鼠标 → 世界坐标 → 控制器
    private double PixelSize => Viewport.Camera is OrthographicCamera oc ? oc.Width / Math.Max(Viewport.ActualWidth, 1) : 0.05;

    private V2 World(MouseEventArgs e)
    {
        var pos = e.GetPosition(Viewport);
        if (Viewport.Camera is not OrthographicCamera oc) return new V2(pos.X, -pos.Y);
        var s = PixelSize;
        return new V2(oc.Position.X + (pos.X - Viewport.ActualWidth / 2) * s,
                      oc.Position.Y - (pos.Y - Viewport.ActualHeight / 2) * s);
    }

    private void Sync() { if (Drawing != null) Drawing.PixelSize = PixelSize; }

    private void OnLeftDown(object sender, MouseButtonEventArgs e)
    {
        if (Drawing == null) return;
        Focus(); Sync();
        var w = World(e);
        if (e.ClickCount == 2) Drawing.DoubleClick(w);
        else Drawing.LeftDown(w, Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        Viewport.CaptureMouse();
        e.Handled = true;
    }

    private void OnLeftUp(object sender, MouseButtonEventArgs e)
    {
        if (Drawing == null) return;
        Viewport.ReleaseMouseCapture();
        Sync();
        Drawing.LeftUp(World(e), Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
        e.Handled = true;
    }

    private void OnRightDown(object sender, MouseButtonEventArgs e)
    {
        if (Drawing == null) return;
        Drawing.RightClick();
        e.Handled = true;
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (Drawing == null || e.MiddleButton == MouseButtonState.Pressed) return;
        Sync();
        Drawing.MouseMove(World(e));
    }

    // ------------------------------------------------------------ 场景
    private void ApplyScene()
    {
        if (!IsLoaded) return;
        foreach (var v in _visuals) Viewport.Children.Remove(v);
        _visuals.Clear();
        var s = Scene;
        if (s == null) return;

        if (!s.PostMode) foreach (var f in s.FillGroups) AddFill(f);
        foreach (var f in s.PostFills) AddFill(f);
        foreach (var c in s.Contours) AddContour(c);
        foreach (var l in s.Labels)
        {
            var tv = new BillboardTextVisual3D { Text = l.Text, Position = new Point3D(l.X, l.Y, 0.3), Foreground = new SolidColorBrush(l.Color),
                                                 Background = new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)), FontSize = 12 };
            Viewport.Children.Add(tv); _visuals.Add(tv);
        }
        if (!s.PostMode) AddLines(s.MeshLines, s.FillGroups.Count > 0 ? Color.FromRgb(0x20, 0x20, 0x20) : Colors.DeepSkyBlue, 0.8);
        if (s.LineGroups.Count > 0)
            foreach (var g in s.LineGroups) AddLines(g.Points, g.Color, g.Thickness);
        else
            AddLines(s.RegionLines, SceneBuilder.GeomLightBlue, 2.5);
        AddLines(s.WaterLines, Colors.Cyan, 2.0);
        if (s.GeoPoints.Count > 0)
        {
            var pv = new PointsVisual3D { Color = SceneBuilder.GeomLightBlue, Size = 5, Points = new Point3DCollection(s.GeoPoints) };
            Viewport.Children.Add(pv); _visuals.Add(pv);
        }
        LegendList.ItemsSource = s.Legend;
        LegendTitle.Text = s.LegendTitle ?? "";
        LegendTitle.Visibility = string.IsNullOrEmpty(s.LegendTitle) ? Visibility.Collapsed : Visibility.Visible;
        if (s.Fit || !_fitted) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => FitCamera(s));
    }

    private void AddFill(SceneFillGroup f)
    {
        if (f.Triangles.Count == 0) return;
        var mg = new MeshGeometry3D { Positions = new Point3DCollection(f.Triangles) };
        for (int i = 0; i < f.Triangles.Count; i++) mg.TriangleIndices.Add(i);
        var c = Color.FromArgb(0xB0, f.Color.R, f.Color.G, f.Color.B);
        var mat = new EmissiveMaterial(new SolidColorBrush(c));
        var mv = new ModelVisual3D { Content = new GeometryModel3D(mg, mat) { BackMaterial = mat } };
        Viewport.Children.Add(mv);
        _visuals.Add(mv);
    }

    /// <summary>云图：离散色带位图（1×N 像素，最近邻采样）作纹理，纹理坐标 u = 色阶参数。</summary>
    private void AddContour(SceneContour c)
    {
        if (c.Positions.Count == 0 || c.Bands.Count == 0) return;
        int n = c.Bands.Count;
        var px = new byte[n * 4];
        for (int i = 0; i < n; i++) { px[4 * i] = c.Bands[i].B; px[4 * i + 1] = c.Bands[i].G; px[4 * i + 2] = c.Bands[i].R; px[4 * i + 3] = 255; }
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(n, 1, 96, 96, PixelFormats.Bgra32, null, px, n * 4);
        var brush = new ImageBrush(bmp) { ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(0, 0, 1, 1), Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.NearestNeighbor);
        var mg = new MeshGeometry3D { Positions = new Point3DCollection(c.Positions) };
        for (int i = 0; i < c.Positions.Count; i++) { mg.TriangleIndices.Add(i); mg.TextureCoordinates.Add(new Point(c.U[i], 0.5)); }
        var mat = new EmissiveMaterial(brush);
        var mv = new ModelVisual3D { Content = new GeometryModel3D(mg, mat) { BackMaterial = mat } };
        Viewport.Children.Add(mv); _visuals.Add(mv);
    }

    private void AddLines(Point3DCollection pts, Color color, double thick, List<Visual3D>? into = null)
    {
        if (pts.Count == 0) return;
        var v = new LinesVisual3D { Color = color, Thickness = thick, Points = new Point3DCollection(pts) };
        Viewport.Children.Add(v);
        (into ?? _visuals).Add(v);
    }

    // ------------------------------------------------------------ 叠加层
    private void AddOverlayFill(IEnumerable<V2[]> tris, Color color, byte alpha = 0x90)
    {
        var positions = new Point3DCollection();
        foreach (var t in tris)
        {
            if (t is not { Length: >= 3 }) continue;
            positions.Add(new Point3D(t[0].X, t[0].Y, 0.15));
            positions.Add(new Point3D(t[1].X, t[1].Y, 0.15));
            positions.Add(new Point3D(t[2].X, t[2].Y, 0.15));
        }
        if (positions.Count == 0) return;
        var mg = new MeshGeometry3D { Positions = positions };
        for (int i = 0; i < positions.Count; i++) mg.TriangleIndices.Add(i);
        var c = Color.FromArgb(alpha, color.R, color.G, color.B);
        var mat = new EmissiveMaterial(new SolidColorBrush(c));
        var mv = new ModelVisual3D { Content = new GeometryModel3D(mg, mat) { BackMaterial = mat } };
        Viewport.Children.Add(mv);
        _overlay.Add(mv);
    }

    private void ApplyOverlay()
    {
        if (!IsLoaded) return;
        foreach (var v in _overlay) Viewport.Children.Remove(v);
        _overlay.Clear();
        var o = Overlay;
        if (o == null) return;
        const double z = 0.2;
        Point3DCollection Segs(IEnumerable<V2[]> polys)
        {
            var c = new Point3DCollection();
            foreach (var pl in polys)
                for (int i = 0; i + 1 < pl.Length; i++) { c.Add(new Point3D(pl[i].X, pl[i].Y, z)); c.Add(new Point3D(pl[i + 1].X, pl[i + 1].Y, z)); }
            return c;
        }
        // 选中面半透明橙填充（在线之下）
        if (o.SelectedFills.Count > 0)
            AddOverlayFill(o.SelectedFills, Color.FromRgb(0xFF, 0xA0, 0x20), 0xA0);
        // 选中线/面边框：亮橙加粗，一目了然
        AddLines(Segs(o.Selected), Color.FromRgb(0xFF, 0x8C, 0x00), 5.0, _overlay);
        AddLines(Segs(o.Hover), Color.FromRgb(0x00, 0xFF, 0xFF), 3.0, _overlay);
        AddLines(Segs(o.Preview), Color.FromRgb(0xFF, 0xFF, 0x80), 1.5, _overlay);
        if (o.SelectedPoints.Count > 0)
        {
            var marks = new List<V2[]>();
            var r = 10 * PixelSize;
            var pts = new Point3DCollection();
            foreach (var qp in o.SelectedPoints)
            {
                // 方框 + 十字，比原先小十字更醒目
                marks.Add(new[] { new V2(qp.X - r, qp.Y - r), new V2(qp.X + r, qp.Y - r), new V2(qp.X + r, qp.Y + r), new V2(qp.X - r, qp.Y + r), new V2(qp.X - r, qp.Y - r) });
                marks.Add(new[] { new V2(qp.X - r, qp.Y), new V2(qp.X + r, qp.Y) });
                marks.Add(new[] { new V2(qp.X, qp.Y - r), new V2(qp.X, qp.Y + r) });
                pts.Add(new Point3D(qp.X, qp.Y, z));
            }
            AddLines(Segs(marks), Color.FromRgb(0xFF, 0x8C, 0x00), 3.0, _overlay);
            var pv = new PointsVisual3D { Color = Color.FromRgb(0xFF, 0xD7, 0x00), Size = 8, Points = pts };
            Viewport.Children.Add(pv); _overlay.Add(pv);
        }
        if (o.BoxA is V2 a && o.BoxB is V2 b)
        {
            // 交叉选亮绿 / 窗选亮蓝；加粗描边 + 外框双线，拖动时清晰可见
            var boxColor = o.Crossing ? Color.FromRgb(0x20, 0xFF, 0x40) : Color.FromRgb(0x40, 0xA0, 0xFF);
            var box = new[] { a, new V2(b.X, a.Y), b, new V2(a.X, b.Y), a };
            AddLines(Segs(new[] { box }), boxColor, 2.6, _overlay);
            var inset = 2.5 * PixelSize;
            double minX = Math.Min(a.X, b.X) + inset, maxX = Math.Max(a.X, b.X) - inset;
            double minY = Math.Min(a.Y, b.Y) + inset, maxY = Math.Max(a.Y, b.Y) - inset;
            if (maxX > minX && maxY > minY)
            {
                var inner = new[] { new V2(minX, minY), new V2(maxX, minY), new V2(maxX, maxY), new V2(minX, maxY), new V2(minX, minY) };
                AddLines(Segs(new[] { inner }), boxColor, 1.2, _overlay);
            }
            if (o.BoxDecor.Count > 0)
                AddLines(Segs(o.BoxDecor), boxColor, 1.4, _overlay);
        }
        if (!string.IsNullOrEmpty(o.MeasureText) && o.MeasureLabelAt is V2 ml)
        {
            var tv = new BillboardTextVisual3D
            {
                Text = o.MeasureText,
                Position = new Point3D(ml.X, ml.Y, 0.25),
                Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0x80)),
                Background = new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)),
                FontSize = 13
            };
            Viewport.Children.Add(tv); _overlay.Add(tv);
        }
        if (o.Snap is V2 sp)
        {
            var r = 7 * PixelSize;
            var mk = new List<V2[]>();
            switch (o.SnapKind)
            {
                case SnapKind.End: mk.Add(new[] { new V2(sp.X - r, sp.Y - r), new V2(sp.X + r, sp.Y - r), new V2(sp.X + r, sp.Y + r), new V2(sp.X - r, sp.Y + r), new V2(sp.X - r, sp.Y - r) }); break;
                case SnapKind.Mid: mk.Add(new[] { new V2(sp.X - r, sp.Y - r), new V2(sp.X + r, sp.Y - r), new V2(sp.X, sp.Y + r), new V2(sp.X - r, sp.Y - r) }); break;
                case SnapKind.Intersection: mk.Add(new[] { new V2(sp.X - r, sp.Y - r), new V2(sp.X + r, sp.Y + r) }); mk.Add(new[] { new V2(sp.X - r, sp.Y + r), new V2(sp.X + r, sp.Y - r) }); break;
                case SnapKind.Center:
                    mk.Add(Enumerable.Range(0, 17).Select(k => new V2(sp.X + r * Math.Cos(k * Math.PI / 8), sp.Y + r * Math.Sin(k * Math.PI / 8))).ToArray()); break;
                case SnapKind.Nearest:
                    mk.Add(new[] { new V2(sp.X, sp.Y - r), new V2(sp.X + r, sp.Y), new V2(sp.X, sp.Y + r), new V2(sp.X - r, sp.Y), new V2(sp.X, sp.Y - r) }); break;
                default: mk.Add(new[] { new V2(sp.X - r, sp.Y), new V2(sp.X + r, sp.Y) }); mk.Add(new[] { new V2(sp.X, sp.Y - r), new V2(sp.X, sp.Y + r) }); break;
            }
            AddLines(Segs(mk), Color.FromRgb(0x00, 0xFF, 0x00), 2.0, _overlay);
        }
    }

    /// <summary>正交相机按包围盒与视口宽高比设置宽度，保证全图可见并居中。</summary>
    private void FitCamera(SceneModel s)
    {
        var c = s.Center ?? new Point3D();
        double aw = Math.Max(Viewport.ActualWidth, 1), ah = Math.Max(Viewport.ActualHeight, 1);
        double width = Math.Max(s.BoundsWidth, s.BoundsHeight * aw / ah) * 1.20;
        double dist = Math.Max(s.Extent * 3, 10);
        Viewport.Camera = new OrthographicCamera
        {
            Position = new Point3D(c.X, c.Y, dist),
            LookDirection = new Vector3D(0, 0, -dist),
            UpDirection = new Vector3D(0, 1, 0),
            Width = width,
            NearPlaneDistance = 0.001,
            FarPlaneDistance = dist * 100
        };
        _fitted = Viewport.ActualWidth > 1;
        Sync();
        ApplyOverlay();
    }
}
