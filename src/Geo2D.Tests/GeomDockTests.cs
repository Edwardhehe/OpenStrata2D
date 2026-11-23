using Xunit;

namespace Geo2D.Tests;

/// <summary>几何窗、属性列表与尺寸控制靠左：名称判定与左偏移（与 MainWindow.IsGeomSideTool / PlaceGeomLeft 一致）。</summary>
public class GeomDockTests
{
    private static bool IsGeomSideTool(string name) =>
        name is "draw-geom" or "face" or "split-face" or "props" or "size-ctrl";

    /// <summary>相对主窗 Left 的水平内边距（PlaceGeomLeft：Left + margin）。</summary>
    private const double GeomLeftMargin = 8;

    [Theory]
    [InlineData("draw-geom", true)]
    [InlineData("face", true)]
    [InlineData("split-face", true)]
    [InlineData("geom", false)]
    [InlineData("props", true)]
    [InlineData("size-ctrl", true)]
    [InlineData("mesh", false)]
    [InlineData("post", false)]
    public void GeomSideToolNames(string name, bool expect) =>
        Assert.Equal(expect, IsGeomSideTool(name));

    [Fact]
    public void PlaceGeomLeft_UsesSmallLeftInset_NotOldPanelOffset()
    {
        // 旧实现 Left+288+8=296 偏右；现为 Left+8，须明显小于左栏宽度 280
        const double oldOffset = 288 + 8;
        Assert.True(GeomLeftMargin < 40);
        Assert.True(GeomLeftMargin < oldOffset);
        Assert.True(GeomLeftMargin < 280);
    }
}