using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Geo2D.App.Views;

/// <summary>
/// 截面草图。矩形拖出宽和高，圆形拖出直径；滚轮缩放。尺寸与绑定的米制属性双向同步。
/// </summary>
public class SectionSketch : FrameworkElement
{
    public static readonly DependencyProperty ShapeProperty = DependencyProperty.Register(
        nameof(Shape), typeof(string), typeof(SectionSketch),
        new FrameworkPropertyMetadata("rect", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty WidthMProperty = DependencyProperty.Register(
        nameof(WidthM), typeof(double), typeof(SectionSketch),
        new FrameworkPropertyMetadata(0.3, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HeightMProperty = DependencyProperty.Register(
        nameof(HeightM), typeof(double), typeof(SectionSketch),
        new FrameworkPropertyMetadata(0.5, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty DiameterMProperty = DependencyProperty.Register(
        nameof(DiameterM), typeof(double), typeof(SectionSketch),
        new FrameworkPropertyMetadata(0.4, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault | FrameworkPropertyMetadataOptions.AffectsRender));

    private double _zoom = 1;
    private double _frozenPpm;
    private Point _down;

    public SectionSketch()
    {
        Cursor = Cursors.Cross;
        Focusable = true;
        ClipToBounds = true;
    }

    /// <summary>rect 或 circle。</summary>
    public string Shape
    {
        get => (string)GetValue(ShapeProperty);
        set => SetValue(ShapeProperty, value);
    }

    /// <summary>矩形宽（m）。</summary>
    public double WidthM
    {
        get => (double)GetValue(WidthMProperty);
        set => SetValue(WidthMProperty, value);
    }

    /// <summary>矩形高（m）。</summary>
    public double HeightM
    {
        get => (double)GetValue(HeightMProperty);
        set => SetValue(HeightMProperty, value);
    }

    /// <summary>圆直径（m）。</summary>
    public double DiameterM
    {
        get => (double)GetValue(DiameterMProperty);
        set => SetValue(DiameterMProperty, value);
    }

    protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters) =>
        new PointHitTestResult(this, hitTestParameters.HitPoint);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        _down = e.GetPosition(this);
        _frozenPpm = PixelsPerMeter();
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!IsMouseCaptured) return;
        var p = e.GetPosition(this);
        var ppm = _frozenPpm > 1 ? _frozenPpm : PixelsPerMeter();
        if (Shape == "circle")
        {
            var dx = p.X - _down.X;
            var dy = p.Y - _down.Y;
            DiameterM = Clamp(Math.Sqrt(dx * dx + dy * dy) / ppm);
        }
        else
        {
            WidthM = Clamp(Math.Abs(p.X - _down.X) / ppm);
            HeightM = Clamp(Math.Abs(p.Y - _down.Y) / ppm);
        }
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (IsMouseCaptured) ReleaseMouseCapture();
        _frozenPpm = 0;
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.12 : 1 / 1.12), 0.15, 30);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var w = ActualWidth;
        var h = ActualHeight;
        if (w < 2 || h < 2) return;
        dc.DrawRectangle(Brushes.White, new Pen(Brushes.LightGray, 1), new Rect(0, 0, w, h));
        var ppm = IsMouseCaptured && _frozenPpm > 1 ? _frozenPpm : PixelsPerMeter();
        var cx = w / 2;
        var cy = h / 2;
        DrawGrid(dc, cx, cy, ppm, w, h);
        var fill = new SolidColorBrush(Color.FromArgb(210, 70, 130, 180));
        fill.Freeze();
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(20, 70, 110)), 1.4);
        pen.Freeze();
        if (Shape == "circle")
        {
            var r = Math.Max(0.01, DiameterM) / 2 * ppm;
            dc.DrawEllipse(fill, pen, new Point(cx, cy), r, r);
            DrawDim(dc, cx - r, cy, cx + r, cy, $"D={DiameterM:G4}");
        }
        else
        {
            var hw = Math.Max(0.01, WidthM) / 2 * ppm;
            var hh = Math.Max(0.01, HeightM) / 2 * ppm;
            dc.DrawRectangle(fill, pen, new Rect(cx - hw, cy - hh, hw * 2, hh * 2));
            DrawDim(dc, cx - hw, cy + hh + 14, cx + hw, cy + hh + 14, $"b={WidthM:G4}");
            DrawDim(dc, cx + hw + 8, cy + hh, cx + hw + 8, cy - hh, $"h={HeightM:G4}");
        }
    }

    private double PixelsPerMeter()
    {
        var side = Math.Max(40, Math.Min(ActualWidth, ActualHeight));
        var span = Shape == "circle" ? DiameterM : Math.Max(WidthM, HeightM);
        span = Math.Max(0.2, span * 1.8) / _zoom;
        return side / span;
    }

    private static double Clamp(double m) => Math.Clamp(m, 0.01, 100);

    private static void DrawGrid(DrawingContext dc, double cx, double cy, double ppm, double w, double h)
    {
        var step = NiceStep(40 / ppm);
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(230, 230, 230)), 1);
        pen.Freeze();
        var reach = Math.Max(w, h) / ppm;
        for (var m = 0.0; m <= reach; m += step)
        {
            var px = m * ppm;
            dc.DrawLine(pen, new Point(cx - px, 0), new Point(cx - px, h));
            dc.DrawLine(pen, new Point(cx + px, 0), new Point(cx + px, h));
            dc.DrawLine(pen, new Point(0, cy - px), new Point(w, cy - px));
            dc.DrawLine(pen, new Point(0, cy + px), new Point(w, cy + px));
        }
    }

    private static double NiceStep(double raw)
    {
        if (raw <= 0.02) return 0.05;
        if (raw <= 0.08) return 0.1;
        if (raw <= 0.3) return 0.2;
        if (raw <= 0.8) return 0.5;
        return 1;
    }

    private void DrawDim(DrawingContext dc, double x1, double y1, double x2, double y2, string text)
    {
        var pen = new Pen(Brushes.DimGray, 1);
        dc.DrawLine(pen, new Point(x1, y1), new Point(x2, y2));
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 11, Brushes.Black, dpi);
        dc.DrawText(ft, new Point((x1 + x2) / 2 - ft.Width / 2, (y1 + y2) / 2 - ft.Height - 1));
    }
}
