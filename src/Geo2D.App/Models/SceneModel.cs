using System.Windows.Media;
using System.Windows.Media.Media3D;
using Geo2D.App.Services;

namespace Geo2D.App.Models;

/// <summary>一组同色线段（成对点）。</summary>
public sealed class SceneLineGroup
{
    public Point3DCollection Points { get; } = new();
    public Color Color { get; set; } = Colors.White;
    public double Thickness { get; set; } = 1.0;
}

/// <summary>一组同色三角形（每 3 点一个三角形），用于区域着色。</summary>
public sealed class SceneFillGroup
{
    public Point3DCollection Triangles { get; } = new();
    public Color Color { get; set; } = Colors.Gray;
}

/// <summary>云图：三角形顶点 + 色阶参数 u∈[0,1]（每顶点），离散色带颜色。</summary>
public sealed class SceneContour
{
    public Point3DCollection Positions { get; } = new();
    public List<double> U { get; } = new();
    public List<Color> Bands { get; set; } = new();
}

/// <summary>视口文字标注（最大/最小值、内力峰值等）。</summary>
public sealed record SceneLabel(double X, double Y, string Text, Color Color);

public sealed class SceneLegendItem
{
    public string Name { get; set; } = "";
    public SolidColorBrush Brush { get; set; } = Brushes.Gray;
}

/// <summary>视口数据。包围盒供相机自动缩放。</summary>
public sealed class SceneModel
{
    public Point3DCollection RegionLines { get; } = new();
    public Point3DCollection MeshLines { get; } = new();
    public Point3DCollection WaterLines { get; } = new();
    public Point3DCollection GeoPoints { get; } = new();
    public List<SceneLineGroup> LineGroups { get; } = new();
    public List<SceneFillGroup> FillGroups { get; } = new();
    public List<SceneContour> Contours { get; } = new();
    public List<SceneLabel> Labels { get; } = new();
    /// <summary>后处理填充（内力图等，后处理模式下也绘制）。</summary>
    public List<SceneFillGroup> PostFills { get; } = new();
    /// <summary>后处理模式：隐藏原始网格线/区域填充（由后处理自绘变形网格）。</summary>
    public bool PostMode { get; set; }
    public string? LegendTitle { get; set; }
    /// <summary>图例：材料名 → 颜色。</summary>
    public List<SceneLegendItem> Legend { get; } = new();
    public Point3D? Center { get; set; }
    public double Extent { get; set; } = 20;
    public double BoundsWidth { get; set; } = 20;
    public double BoundsHeight { get; set; } = 20;
    public string StatusText { get; set; } = Loc.Get("Scene.Unloaded");
    /// <summary>true = 视口按包围盒重新缩放（打开工程/全图）；编辑线时为 false，保持当前视图。</summary>
    public bool Fit { get; set; } = true;
}
