using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 文档化「折线」含「线」时 TextMatch 双向 Contains 会误匹配；FindButton 已改为精确优先。
/// </summary>
public class UiClickExactMatchTests
{
    [Fact]
    public void TextMatch_line_vs_polyline_is_ambiguous()
    {
        // 旧行为陷阱：期望「折线」时，短文案「线」也会 TextMatch 成功。
        Assert.True(UiClick.TextMatch("线", "折线"));
        Assert.True(UiClick.TextMatch("折线", "线"));
        // 精确比较则能区分
        Assert.False(UiClick.Norm("线").Equals(UiClick.Norm("折线"), System.StringComparison.OrdinalIgnoreCase));
        Assert.True(UiClick.Norm("折线").Equals(UiClick.Norm("折线"), System.StringComparison.OrdinalIgnoreCase));
    }
}
