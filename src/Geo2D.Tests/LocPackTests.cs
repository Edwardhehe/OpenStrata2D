using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Geo2D.Tests;

/// <summary>中英资源包键集合一致、无空值。</summary>
public class LocPackTests
{
    private static readonly Regex KeyRe = new(@"x:Key=""([^""]+)""", RegexOptions.Compiled);

    private static string PackPath(string culture)
    {
        // 测试程序集旁的 Content 不一定复制语言包；从源码树相对路径读取。
        var dir = AppContext.BaseDirectory;
        for (var i = 0; i < 8; i++)
        {
            var candidate = Path.GetFullPath(Path.Combine(dir, string.Concat(Enumerable.Repeat("..\\", i))) +
                                             $"src\\Geo2D.App\\Resources\\Strings.{culture}.xaml");
            if (File.Exists(candidate)) return candidate;
        }
        // 仓库根（部分 runner 的 cwd）
        var cwd = Path.GetFullPath(Path.Combine("src", "Geo2D.App", "Resources", $"Strings.{culture}.xaml"));
        if (File.Exists(cwd)) return cwd;
        throw new FileNotFoundException($"Strings.{culture}.xaml not found from {dir}");
    }

    private static Dictionary<string, string> Load(string culture)
    {
        var text = File.ReadAllText(PackPath(culture));
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        // sys:String entries
        foreach (Match m in Regex.Matches(text,
                     @"<sys:String\s+x:Key=""([^""]+)"">(.*?)</sys:String>",
                     RegexOptions.Singleline))
        {
            map[m.Groups[1].Value] = m.Groups[2].Value;
        }
        foreach (Match m in Regex.Matches(text, @"<sys:String\s+x:Key=""([^""]+)""\s*/>"))
            map[m.Groups[1].Value] = "";
        return map;
    }

    [Fact]
    public void ZhAndEn_HaveSameKeys_NoEmptyValues()
    {
        var zh = Load("zh-CN");
        var en = Load("en-US");
        Assert.NotEmpty(zh);
        Assert.Equal(zh.Count, en.Count);
        var onlyZh = zh.Keys.Except(en.Keys).OrderBy(k => k).ToList();
        var onlyEn = en.Keys.Except(zh.Keys).OrderBy(k => k).ToList();
        Assert.True(onlyZh.Count == 0, "only in zh-CN: " + string.Join(", ", onlyZh.Take(20)));
        Assert.True(onlyEn.Count == 0, "only in en-US: " + string.Join(", ", onlyEn.Take(20)));
        var emptyZh = zh.Where(kv => string.IsNullOrWhiteSpace(kv.Value)).Select(kv => kv.Key).ToList();
        var emptyEn = en.Where(kv => string.IsNullOrWhiteSpace(kv.Value)).Select(kv => kv.Key).ToList();
        Assert.True(emptyZh.Count == 0, "empty zh: " + string.Join(", ", emptyZh.Take(20)));
        Assert.True(emptyEn.Count == 0, "empty en: " + string.Join(", ", emptyEn.Take(20)));
    }
}
