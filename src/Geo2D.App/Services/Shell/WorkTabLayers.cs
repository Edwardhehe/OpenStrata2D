namespace Geo2D.App.Services;

/// <summary>
/// 主工具条工作步：0 几何 / 1 网格 / 2 边界 / 3 分析 / 4 结果。
/// 工作步只切换工具/命令上下文；工程树改由左侧 SideTreeLayers（模型/分析/结果）分页过滤，视口仍全显。
/// </summary>
public static class WorkTabLayers
{
    public const int Geom = 0, Mesh = 1, Bound = 2, Analysis = 3, Result = 4;

    /// <summary>工程树不过滤：任意工作步均显示全部类别（实际分页见 SideTreeLayers）。</summary>
    public static bool ShowTree(string category, int tab) => true;

    /// <summary>网格填充与网格线：全显。</summary>
    public static bool ShowMesh(int tab) => true;

    /// <summary>支护构件轮廓：全显。</summary>
    public static bool ShowStruct(int tab) => true;

    /// <summary>边界/荷载符号：全显。</summary>
    public static bool ShowBcLoad(int tab) => true;

    /// <summary>几何点：全显。</summary>
    public static bool ShowPoints(int tab) => true;

    /// <summary>播种刻度：全显。</summary>
    public static bool ShowSeed(int tab) => true;

    /// <summary>后处理云图：全显（是否叠加以 Post.Active 为准）。</summary>
    public static bool ShowPost(int tab) => true;
}
