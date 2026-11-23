using System.IO;

namespace Geo2D.App.Services;

/// <summary>
/// 查找 HardeningSoil.dll，对齐 hs_opensees_nd.find_hs_dll：
/// GEO2D_HS_PLUGIN → plugins/HardeningSoil/build/windows → GEO2D_ROOT/solvers → hint 上溯。
/// </summary>
public static class HsDllLocator
{
    public const string DllFileName = "HardeningSoil.dll";

    /// <summary>找到则返回绝对路径；否则 null（调用方可抛中文错误）。</summary>
    public static string? FindDll(string? hintDir = null, IEnumerable<string>? extraBases = null)
    {
        var cands = new List<string>();
        void Add(params string[] parts)
        {
            try { cands.Add(Path.Combine(parts)); } catch { /* ignore */ }
        }

        var env = Environment.GetEnvironmentVariable("GEO2D_HS_PLUGIN");
        if (!string.IsNullOrWhiteSpace(env))
        {
            var p = env.Trim();
            if (p.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                cands.Add(p);
            else
                Add(p, DllFileName);
        }

        // 不从工程目录上溯。插件只认程序目录、其上级（开发树）和 GEO2D_ROOT / GEO2D_HS_PLUGIN。
        _ = hintDir;
        foreach (var start in new[] { AppContext.BaseDirectory })
        {
            if (string.IsNullOrWhiteSpace(start)) continue;
            var dir = new DirectoryInfo(start);
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                Add(dir.FullName, "plugins", "HardeningSoil", "build", "windows", DllFileName);
                Add(dir.FullName, "artifacts", "plugins", "HardeningSoil", "build", "windows", DllFileName);
                Add(dir.FullName, "solvers", DllFileName);
                Add(dir.FullName, "artifacts", "solvers", DllFileName);
            }
        }

        var groot = Environment.GetEnvironmentVariable("GEO2D_ROOT");
        if (!string.IsNullOrWhiteSpace(groot))
        {
            Add(groot, "solvers", DllFileName);
            Add(groot, "plugins", "HardeningSoil", "build", "windows", DllFileName);
            Add(groot, "artifacts", "solvers", DllFileName);
        }

        if (extraBases != null)
        {
            foreach (var b in extraBases)
            {
                if (string.IsNullOrWhiteSpace(b)) continue;
                Add(b, "solvers", DllFileName);
                Add(b, "plugins", "HardeningSoil", "build", "windows", DllFileName);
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
            "未找到 HardeningSoil.dll。请放在 plugins/HardeningSoil/build/windows/，或设置 GEO2D_HS_PLUGIN。");
    }

    /// <summary>
    /// MinGW/gfortran 运行库目录（HardeningSoil.dll 依赖 libgfortran 等）。
    /// GEO2D_MINGW_BIN → C:\msys64\ucrt64\bin → C:\msys64\mingw64\bin。
    /// 与 Python hs_opensees_nd / 安装包 solvers 旁拷贝的运行库对齐。
    /// </summary>
    public static IReadOnlyList<string> MingwRuntimeDirs()
    {
        var dirs = new List<string>();
        void Add(string? p)
        {
            if (string.IsNullOrWhiteSpace(p)) return;
            try
            {
                var full = Path.GetFullPath(p.Trim());
                if (!Directory.Exists(full)) return;
                if (!dirs.Exists(d => string.Equals(d, full, StringComparison.OrdinalIgnoreCase)))
                    dirs.Add(full);
            }
            catch { /* ignore */ }
        }
        Add(Environment.GetEnvironmentVariable("GEO2D_MINGW_BIN"));
        Add(@"C:\msys64\ucrt64\bin");
        Add(@"C:\msys64\mingw64\bin");
        return dirs;
    }

    /// <summary>
    /// 启动 OpenSees 时需前置的 PATH：DLL 所在目录 + MinGW 运行库。
    /// 仅把插件目录加入 PATH 不够，LoadLibrary(HardeningSoil) 会因缺少 libgfortran 返回 126。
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
        foreach (var m in MingwRuntimeDirs())
            if (!dirs.Exists(d => string.Equals(d, m, StringComparison.OrdinalIgnoreCase)))
                dirs.Add(m);
        return dirs;
    }
}
