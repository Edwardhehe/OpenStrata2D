using System.IO;

namespace Geo2D.App.Services;

/// <summary>
/// 查找 MohrCoulomb.dll（真 Mohr–Coulomb nDMaterial 插件）。
/// 对齐 <see cref="HsDllLocator"/>：GEO2D_MC_PLUGIN → 程序目录上溯 → GEO2D_ROOT。不搜索工程目录。
/// </summary>
public static class McDllLocator
{
    public const string DllFileName = "MohrCoulomb.dll";

    /// <summary>找到则返回绝对路径；否则 null。</summary>
    public static string? FindDll(string? hintDir = null, IEnumerable<string>? extraBases = null)
    {
        var cands = new List<string>();
        void Add(params string[] parts)
        {
            try { cands.Add(Path.Combine(parts)); } catch { /* ignore */ }
        }

        var env = Environment.GetEnvironmentVariable("GEO2D_MC_PLUGIN");
        if (!string.IsNullOrWhiteSpace(env))
        {
            var p = env.Trim();
            if (p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                cands.Add(p);
            else
                Add(p, DllFileName);
        }

        // 不从工程目录上溯。插件只认程序目录、其上级（开发树）和 GEO2D_ROOT / GEO2D_MC_PLUGIN。
        _ = hintDir;
        foreach (var start in new[] { AppContext.BaseDirectory })
        {
            if (string.IsNullOrWhiteSpace(start)) continue;
            var dir = new DirectoryInfo(start);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                Add(dir.FullName, "plugins", "MohrCoulomb", "build", "windows", DllFileName);
                Add(dir.FullName, "artifacts", "plugins", "MohrCoulomb", "build", "windows", DllFileName);
                Add(dir.FullName, "solvers", DllFileName);
                Add(dir.FullName, "artifacts", "solvers", DllFileName);
            }
        }

        var groot = Environment.GetEnvironmentVariable("GEO2D_ROOT");
        if (!string.IsNullOrWhiteSpace(groot))
        {
            Add(groot, "solvers", DllFileName);
            Add(groot, "plugins", "MohrCoulomb", "build", "windows", DllFileName);
            Add(groot, "artifacts", "solvers", DllFileName);
        }

        if (extraBases != null)
        {
            foreach (var b in extraBases)
            {
                if (string.IsNullOrWhiteSpace(b)) continue;
                Add(b, "solvers", DllFileName);
                Add(b, "plugins", "MohrCoulomb", "build", "windows", DllFileName);
            }
        }

        foreach (var c in cands)
        {
            try
            {
                if (File.Exists(c))
                    return Path.GetFullPath(c);
            }
            catch { /* ignore */ }
        }

        return null;
    }

    /// <summary>未找到则抛中文 FileNotFoundException。</summary>
    public static string RequireDll(string? hintDir = null, IEnumerable<string>? extraBases = null)
    {
        var found = FindDll(hintDir, extraBases);
        if (found != null) return found;
        throw new FileNotFoundException(
            "未找到 MohrCoulomb.dll。请编译 plugins/MohrCoulomb/build/windows/，或设置 GEO2D_MC_PLUGIN。");
    }

    /// <summary>
    /// 启动 OpenSees 时需前置的 PATH：DLL 目录 + MinGW 运行库（与 HS 共用，避免缺 libgcc/winpthread）。
    /// </summary>
    public static IReadOnlyList<string> RuntimePathDirs(string dllPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dllPath);
        var dirs = new List<string>();
        try
        {
            var dllDir = Path.GetDirectoryName(Path.GetFullPath(dllPath));
            if (!string.IsNullOrWhiteSpace(dllDir) && Directory.Exists(dllDir))
                dirs.Add(dllDir);
        }
        catch { /* ignore */ }
        foreach (var m in HsDllLocator.MingwRuntimeDirs())
            if (!dirs.Exists(d => string.Equals(d, m, StringComparison.OrdinalIgnoreCase)))
                dirs.Add(m);
        return dirs;
    }

    /// <summary>合并 HS/MC 插件 PATH（去重，保持顺序）。</summary>
    public static IReadOnlyList<string> MergeRuntimePaths(
        string? hintDir, bool needHs, bool needMc)
    {
        var dirs = new List<string>();
        void Append(IEnumerable<string> src)
        {
            foreach (var d in src)
            {
                if (string.IsNullOrWhiteSpace(d)) continue;
                if (!dirs.Exists(x => string.Equals(x, d, StringComparison.OrdinalIgnoreCase)))
                    dirs.Add(d);
            }
        }
        if (needHs)
            Append(HsDllLocator.RuntimePathDirs(HsDllLocator.RequireDll(hintDir)));
        if (needMc)
            Append(RuntimePathDirs(RequireDll(hintDir)));
        return dirs;
    }
}