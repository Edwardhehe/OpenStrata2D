using System.IO;
using System.Text.Json;

namespace Geo2D.App.Services;

/// <summary>最近工程路径、视口首次提示、算例目录。存 %APPDATA%/Geo2D/recent.json。</summary>
public static class RecentStore
{
    public const int MaxRecent = 12;

    /// <summary>最近打开的 project.db 或工程文件夹。</summary>
    public static List<string> Paths { get; } = new();

    /// <summary>是否已关掉视口长说明。</summary>
    public static bool HintDismissed { get; set; }

    /// <summary>工具窗位置：name → [left, top, width, height]。</summary>
    public static Dictionary<string, double[]> Windows { get; } = new(StringComparer.OrdinalIgnoreCase);

    static RecentStore() => Load();

    /// <summary>记录一次打开/保存。未命名临时目录不写入。</summary>
    public static void Remember(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        var full = Path.GetFullPath(path);
        if (full.Contains(Path.Combine("Geo2D", "untitled"), StringComparison.OrdinalIgnoreCase)) return;
        Paths.RemoveAll(p => string.Equals(p, full, StringComparison.OrdinalIgnoreCase));
        Paths.Insert(0, full);
        while (Paths.Count > MaxRecent) Paths.RemoveAt(Paths.Count - 1);
        Save();
    }

    public static void DismissHint()
    {
        HintDismissed = true;
        Save();
    }

    /// <summary>仓库或安装目录下的 examples/ 子文件夹。</summary>
    public static List<(string Name, string Folder)> Examples()
    {
        var list = new List<(string, string)>();
        foreach (var root in ExampleRoots())
        {
            if (!Directory.Exists(root)) continue;
            foreach (var dir in Directory.GetDirectories(root))
            {
                var name = Path.GetFileName(dir);
                if (string.IsNullOrEmpty(name) || name.StartsWith('.')) continue;
                list.Add((name, dir));
            }
            if (list.Count > 0) break;
        }
        return list;
    }

    static IEnumerable<string> ExampleRoots()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
            yield return Path.Combine(dir.FullName, "examples");
    }

    static string FilePath
    {
        get
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Geo2D");
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "recent.json");
        }
    }

    /// <summary>记住工具窗位置。</summary>
    public static void SaveWindow(string name, double left, double top, double width, double height)
    {
        if (string.IsNullOrWhiteSpace(name) || width < 80 || height < 80) return;
        Windows[name] = new[] { left, top, width, height };
        Save();
    }

    /// <summary>恢复工具窗位置。成功返回 true。</summary>
    public static bool TryWindow(string name, out double left, out double top, out double width, out double height)
    {
        left = top = width = height = 0;
        if (!Windows.TryGetValue(name, out var a) || a is not { Length: >= 4 }) return false;
        left = a[0]; top = a[1]; width = a[2]; height = a[3];
        return width >= 80 && height >= 80;
    }

    static void Load()
    {
        Paths.Clear();
        Windows.Clear();
        HintDismissed = false;
        try
        {
            if (!File.Exists(FilePath)) return;
            using var doc = JsonDocument.Parse(File.ReadAllText(FilePath));
            var root = doc.RootElement;
            if (root.TryGetProperty("hintDismissed", out var h)) HintDismissed = h.GetBoolean();
            if (root.TryGetProperty("paths", out var arr) && arr.ValueKind == JsonValueKind.Array)
                foreach (var x in arr.EnumerateArray())
                    if (x.GetString() is { Length: > 0 } s) Paths.Add(s);
            if (root.TryGetProperty("windows", out var win) && win.ValueKind == JsonValueKind.Object)
                foreach (var p in win.EnumerateObject())
                {
                    if (p.Value.ValueKind != JsonValueKind.Array) continue;
                    var a = p.Value.EnumerateArray().Select(x => x.GetDouble()).ToArray();
                    if (a.Length >= 4) Windows[p.Name] = a;
                }
        }
        catch (Exception) { /* 损坏则当空 */ }
    }

    static void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(new { hintDismissed = HintDismissed, paths = Paths, windows = Windows },
                new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FilePath, json);
        }
        catch (IOException) { /* 忽略占用 */ }
        catch (UnauthorizedAccessException) { /* 忽略只读或受限配置目录 */ }
    }
}
