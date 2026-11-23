using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>界面语言默认跟随系统 UI；已保存偏好优先。</summary>
public class LocTests
{
    [Theory]
    [InlineData("zh-CN", Loc.ZhCn)]
    [InlineData("zh-Hans", Loc.ZhCn)]
    [InlineData("zh-TW", Loc.ZhCn)]
    [InlineData("zh", Loc.ZhCn)]
    [InlineData("ZH-cn", Loc.ZhCn)]
    [InlineData("en-US", Loc.EnUs)]
    [InlineData("en", Loc.EnUs)]
    [InlineData("ja-JP", Loc.EnUs)]
    [InlineData("fr-FR", Loc.EnUs)]
    [InlineData("de-DE", Loc.EnUs)]
    public void ResolveDefaultCulture_FollowsSystemUiLanguage(string systemUi, string expected)
    {
        Assert.Equal(expected, Loc.ResolveDefaultCulture(systemUi));
    }

    [Fact]
    public void ResolveStartupCulture_SavedPreferenceWinsOverSystem()
    {
        Assert.Equal(Loc.EnUs, Loc.ResolveStartupCulture("en-US", "zh-CN"));
        Assert.Equal(Loc.ZhCn, Loc.ResolveStartupCulture("zh-CN", "en-US"));
        Assert.Equal(Loc.EnUs, Loc.ResolveStartupCulture("en", "zh-TW"));
        Assert.Equal(Loc.ZhCn, Loc.ResolveStartupCulture("zh", "ja-JP"));
    }

    [Fact]
    public void ResolveStartupCulture_NoPreference_UsesSystemDefault()
    {
        Assert.Equal(Loc.ZhCn, Loc.ResolveStartupCulture(null, "zh-CN"));
        Assert.Equal(Loc.ZhCn, Loc.ResolveStartupCulture("", "zh-Hans"));
        Assert.Equal(Loc.ZhCn, Loc.ResolveStartupCulture("   ", "zh-TW"));
        Assert.Equal(Loc.EnUs, Loc.ResolveStartupCulture(null, "en-US"));
        Assert.Equal(Loc.EnUs, Loc.ResolveStartupCulture(null, "ja-JP"));
    }
}
