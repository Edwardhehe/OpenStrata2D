using System.IO;

namespace Geo2D.App.Services;

/// <summary>
/// 安装包零依赖：在启动时把 {app}\solvers 下的 OpenSees / HardeningSoil / MohrCoulomb
/// 写入环境变量，并前置 PATH，使 Tcl 求解与本构插件无需系统预装。
/// 开发机无 solvers 目录时保持原有查找逻辑（tools/、GEO2D_*、PATH）。
/// </summary>
public static class RuntimeBootstrap
{
    public static void Apply()
    {
        var appDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GEO2D_ROOT")))
            Environment.SetEnvironmentVariable("GEO2D_ROOT", appDir);

        var tclLib = Path.Combine(appDir, "lib", "tcl8.6");
        if (Directory.Exists(tclLib) && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TCL_LIBRARY")))
            Environment.SetEnvironmentVariable("TCL_LIBRARY", tclLib);

        var solvers = Path.Combine(appDir, "solvers");
        if (!Directory.Exists(solvers))
            return;

        var osExe = Path.Combine(solvers, "OpenSees.exe");
        if (File.Exists(osExe) && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GEO2D_OPENSEES_EXE")))
            Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", osExe);

        var hsDll = Path.Combine(solvers, "HardeningSoil.dll");
        if (!File.Exists(hsDll))
            hsDll = Path.Combine(appDir, "plugins", "HardeningSoil", "build", "windows", "HardeningSoil.dll");
        if (File.Exists(hsDll))
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GEO2D_HS_PLUGIN")))
                Environment.SetEnvironmentVariable("GEO2D_HS_PLUGIN", hsDll);
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GEO2D_HS_DLL")))
                Environment.SetEnvironmentVariable("GEO2D_HS_DLL", hsDll);
        }

        var mcDll = Path.Combine(solvers, "MohrCoulomb.dll");
        if (!File.Exists(mcDll))
            mcDll = Path.Combine(appDir, "plugins", "MohrCoulomb", "build", "windows", "MohrCoulomb.dll");
        if (File.Exists(mcDll)
            && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GEO2D_MC_PLUGIN")))
            Environment.SetEnvironmentVariable("GEO2D_MC_PLUGIN", mcDll);

        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        if (!path.Split(Path.PathSeparator).Any(p =>
                string.Equals(p.TrimEnd('\\', '/'), solvers, StringComparison.OrdinalIgnoreCase)))
        {
            Environment.SetEnvironmentVariable("PATH", solvers + Path.PathSeparator + path);
        }
    }
}