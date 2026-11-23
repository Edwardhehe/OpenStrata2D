namespace Geo2D.App.Models;

/// <summary>视口面填充着色模式（几何线框仍统一浅蓝）。</summary>
public enum ViewportColorMode
{
    /// <summary>按材料颜色。</summary>
    Material = 0,
    /// <summary>按二维属性颜色。</summary>
    Property = 1,
    /// <summary>按网格组颜色。</summary>
    MeshGroup = 2,
}
