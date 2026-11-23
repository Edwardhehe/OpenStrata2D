using System.IO;
using System.Linq;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

public class UserManualTests
{
    [Fact]
    public void TryFindUserManual_Zh_FindsChineseChm()
    {
        var path = MainViewModel.TryFindUserManual(Loc.ZhCn);
        Assert.NotNull(path);
        Assert.True(File.Exists(path));
        Assert.EndsWith("用户说明书.chm", path!, System.StringComparison.OrdinalIgnoreCase);
        Assert.True(new FileInfo(path!).Length > 100_000);
    }

    [Fact]
    public void TryFindUserManual_En_FindsEnglishChm()
    {
        var path = MainViewModel.TryFindUserManual(Loc.EnUs);
        Assert.NotNull(path);
        Assert.True(File.Exists(path));
        Assert.EndsWith("OpenStrata2D_User_Manual.chm", path!, System.StringComparison.OrdinalIgnoreCase);
        Assert.True(new FileInfo(path!).Length > 50_000);
    }

    [Fact]
    public void CandidateUserManualPaths_LanguageSwitch_PrefersMatchingFile()
    {
        var zh = MainViewModel.CandidateUserManualPaths(Loc.ZhCn).ToList();
        var en = MainViewModel.CandidateUserManualPaths(Loc.EnUs).ToList();
        Assert.Contains(zh, p => p.EndsWith("OpenStrata2D用户说明书.chm", System.StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(zh, p => p.EndsWith("OpenStrata2D_User_Manual.chm", System.StringComparison.OrdinalIgnoreCase));
        Assert.Contains(en, p => p.EndsWith("OpenStrata2D_User_Manual.chm", System.StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(en, p => p.Contains("用户说明书", System.StringComparison.Ordinal));
        Assert.True(MainViewModel.IsChineseUi(Loc.ZhCn));
        Assert.True(MainViewModel.IsChineseUi("zh-TW"));
        Assert.False(MainViewModel.IsChineseUi(Loc.EnUs));
        Assert.False(MainViewModel.IsChineseUi("en-GB"));
    }

    [Fact]
    public void Loc_UserManualKeys_PresentInBothCultures()
    {
        Loc.SetCulture(Loc.ZhCn, persist: false);
        Assert.Equal("用户手册", Loc.Get("Help.Manual.Title"));
        Assert.Contains("用户手册", Loc.Get("Menu.Help.UserManual"));
        Assert.Contains("{0}", Loc.Get("Help.Manual.NotFound"));
        Assert.Contains("User_Manual", Loc.Get("Help.Manual.NotFound"));
        Assert.Contains("CHM", Loc.Get("Help.Manual.NotFound"));

        Loc.SetCulture(Loc.EnUs, persist: false);
        Assert.Equal("User Manual", Loc.Get("Help.Manual.Title"));
        Assert.Contains("User Manual", Loc.Get("Menu.Help.UserManual"));
        Assert.Contains("{0}", Loc.Get("Help.Manual.NotFound"));
        Assert.Contains("User_Manual", Loc.Get("Help.Manual.NotFound"));
        Assert.Contains("CHM", Loc.Get("Help.Manual.NotFound"));

        Loc.SetCulture(Loc.ZhCn, persist: false);
    }
}
