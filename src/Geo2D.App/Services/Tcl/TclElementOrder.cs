namespace Geo2D.App.Services;

/// <summary>
/// OpenSees 平面实体单元的节点顺序。
/// quad、SSPquad、enhancedQuad、tri31 的说明都要求 counter-clockwise。
/// <c>FourNodeQuad.cpp</c> 的形函数按 N1(-1,-1)、N2(+1,-1)、N3(+1,+1)、N4(-1,+1) 排列；
/// 官方算例 <c>EXAMPLES/ExampleScripts/patchtri31p.tcl</c> 的三角形也是这个绕向。
/// 在 x 向右、y 向上的坐标里，沿边界行走时单元内部应在左手边。
/// 网格给出的顺序若面积为负（顺时针），反向后写出，首节点保持不变：
/// 四节点 [a,b,c,d] 改为 [a,d,c,b]，三节点 [a,b,c] 改为 [a,c,b]。
/// 面积非负时原序不动。缺坐标时不改，交给后续写出时报错。
/// </summary>
public static class TclElementOrder
{
    /// <summary>把单元节点排成 OpenSees 要求的逆时针。</summary>
    public static int[] CounterClockwise(
        IReadOnlyList<int> nodeIds,
        IReadOnlyDictionary<int, (double X, double Y)> points)
    {
        var n = nodeIds.Count;
        if (n < 3)
            return nodeIds.ToArray();

        double area2 = 0;
        for (int i = 0; i < n; i++)
        {
            if (!points.TryGetValue(nodeIds[i], out var p0)
                || !points.TryGetValue(nodeIds[(i + 1) % n], out var p1))
                return nodeIds.ToArray();
            area2 += p0.X * p1.Y - p1.X * p0.Y;
        }
        if (area2 >= 0)
            return nodeIds.ToArray();

        var ccw = new int[n];
        ccw[0] = nodeIds[0];
        for (int i = 1; i < n; i++)
            ccw[i] = nodeIds[n - i];
        return ccw;
    }
}
