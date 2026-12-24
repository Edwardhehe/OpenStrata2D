using System.Globalization;
using System.IO;
using System.Windows;

namespace Geo2D.App.Services;

/// <summary>
/// 界面语言服务：ResourceDictionary 语言包 + 运行时切换，偏好写入 %AppData%/Geo2D/ui-culture。
/// 无已保存偏好时默认跟随操作系统 UI 语言（zh* → 中文，否则英语）；用户手动切换后仍尊重已保存偏好。
/// XAML 用 {DynamicResource Key}；代码用 <see cref="Get(string)"/> / <see cref="Get(string, object[])"/>。
/// </summary>
public static class Loc
{
    /// <summary>简体中文文化名。</summary>
    public const string ZhCn = "zh-CN";

    /// <summary>美式英文文化名。</summary>
    public const string EnUs = "en-US";

    // pack:// URIs are created lazily so Loc type init works in non-WPF unit tests (Resolve* only).
    private static Uri? _zhUri;
    private static Uri? _enUri;
    private static Uri ZhUri => _zhUri ??= new Uri("pack://application:,,,/Resources/Strings.zh-CN.xaml");
    private static Uri EnUri => _enUri ??= new Uri("pack://application:,,,/Resources/Strings.en-US.xaml");

    /// <summary>当前 UI 文化名（如 zh-CN）。</summary>
    public static string Current { get; private set; } = ZhCn;

    /// <summary>语言切换后触发（刷新非 DynamicResource 绑定的文案时订阅）。</summary>
    public static event Action? CultureChanged;

    /// <summary>启动时加载偏好并合并语言包；无已保存偏好时跟随系统 UI 语言。</summary>
    public static void Initialize()
    {
        Apply(ResolveStartupCulture(LoadPreference()), persist: false);
    }

    /// <summary>
    /// 无用户显式语言偏好时的默认：系统 UI culture 名以 zh 开头 → zh-CN，否则 en-US。
    /// </summary>
    /// <param name="systemUiCultureName">系统 UI 文化名；null 时用 CultureInfo.CurrentUICulture.Name。</param>
    public static string ResolveDefaultCulture(string? systemUiCultureName = null)
    {
        var name = systemUiCultureName ?? CultureInfo.CurrentUICulture.Name;
        return name.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? ZhCn : EnUs;
    }

    /// <summary>
    /// 启动语言：已保存偏好优先；否则按系统 UI 语言判定默认。
    /// </summary>
    public static string ResolveStartupCulture(string? savedPreference, string? systemUiCultureName = null)
    {
        if (!string.IsNullOrWhiteSpace(savedPreference))
            return Normalize(savedPreference);
        return ResolveDefaultCulture(systemUiCultureName);
    }

    /// <summary>切换界面语言；默认持久化到 ui-culture，persist:false 时仅本次会话（供 --lang）。</summary>
    /// <param name="culture">zh-CN 或 en-US。</param>
    /// <param name="persist">true 写入 %AppData%/Geo2D/ui-culture；false 不覆盖已保存偏好。</param>
    public static void SetCulture(string culture, bool persist = true) => Apply(Normalize(culture), persist);

    private static Dictionary<string, string>? _pack;
    private static string _packCulture = "";
    private static readonly object PackLock = new();

    /// <summary>按 key 取字符串；优先当前 Application 资源，其次程序集语言包；缺失时返回 key 本身。</summary>
    public static string Get(string key)
    {
        if (Application.Current?.TryFindResource(key) is string live && live.Length > 0)
            return live;
        return PackDict().TryGetValue(key, out var s) && s.Length > 0 ? s : key;
    }

    /// <summary>按 key 取格式串并用当前 UI 文化格式化。</summary>
    public static string Get(string key, params object?[] args)
    {
        var fmt = Get(key);
        return args.Length == 0 ? fmt : string.Format(CultureInfo.CurrentUICulture, fmt, args);
    }

    /// <summary>从程序集加载当前语言包并摊成字典（避免并行测试里 BAML 惰性创建竞态）。</summary>
    private static Dictionary<string, string> PackDict()
    {
        if (_pack != null && _packCulture == Current) return _pack;
        lock (PackLock)
        {
            if (_pack != null && _packCulture == Current) return _pack;
            var flat = new Dictionary<string, string>(StringComparer.Ordinal);
            try
            {
                var name = Current.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "Strings.en-US.xaml" : "Strings.zh-CN.xaml";
                var loaded = (ResourceDictionary)Application.LoadComponent(
                    new Uri($"/OpenStrata2D;component/Resources/{name}", UriKind.Relative));
                foreach (var key in loaded.Keys)
                    if (key is string k && loaded[k] is string v && v.Length > 0)
                        flat[k] = v;
            }
            catch { /* 无 Application 的极端环境：Get 回退为 key */ }
            _pack = flat;
            _packCulture = Current;
            return _pack;
        }
    }

    private static void Apply(string culture, bool persist)
    {
        Current = culture;
        lock (PackLock) { _pack = null; _packCulture = ""; }
        var ci = new CultureInfo(culture);
        CultureInfo.CurrentUICulture = ci;
        CultureInfo.DefaultThreadCurrentUICulture = ci;

        var app = Application.Current;
        if (app != null)
        {
            var merged = app.Resources.MergedDictionaries;
            for (int i = merged.Count - 1; i >= 0; i--)
            {
                if (IsLocPack(merged[i]))
                    merged.RemoveAt(i);
            }
            merged.Insert(0, new ResourceDictionary { Source = PackUri(culture) });
        }

        if (persist) SavePreference(culture);
        CultureChanged?.Invoke();
    }

    private static Uri PackUri(string culture) =>
        culture.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? EnUri : ZhUri;

    private static bool IsLocPack(ResourceDictionary d)
    {
        var s = d.Source?.OriginalString;
        return s != null && (s.Contains("Strings.zh-CN.xaml", StringComparison.OrdinalIgnoreCase)
                             || s.Contains("Strings.en-US.xaml", StringComparison.OrdinalIgnoreCase));
    }

    private static string Normalize(string culture) =>
        culture.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? EnUs : ZhCn;

    private static string PrefPath() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Geo2D", "ui-culture");

    private static string? LoadPreference()
    {
        try
        {
            var p = PrefPath();
            if (!File.Exists(p)) return null;
            var t = File.ReadAllText(p).Trim();
            return string.IsNullOrEmpty(t) ? null : Normalize(t);
        }
        catch { return null; }
    }

    private static void SavePreference(string culture)
    {
        try
        {
            var p = PrefPath();
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, culture);
        }
        catch { /* 忽略写失败，不影响切换 */ }
    }
}
