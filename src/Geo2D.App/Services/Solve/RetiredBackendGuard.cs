namespace Geo2D.App.Services;

/// <summary>
/// 已退役求解后端的环境变量门禁。OpenSeesPy 与自研 Python 渗流已移除，求解只走 OpenSees.exe。
/// 空值、tcl、opensees 及其他值视为未设置退役后端。
/// </summary>
public static class RetiredBackendGuard
{
    /// <summary>
    /// 读取 GEO2D_MECH_BACKEND 与 GEO2D_SEEPAGE_BACKEND。去空白后若分别为 openseespy、python（忽略大小写），抛出 InvalidOperationException。
    /// </summary>
    public static void ThrowIfRetired()
    {
        var mech = Environment.GetEnvironmentVariable("GEO2D_MECH_BACKEND");
        if (IsRetired(mech, "openseespy"))
        {
            throw new InvalidOperationException(
                "GEO2D_MECH_BACKEND 设为 openseespy：OpenSeesPy 后端已移除，求解只走 OpenSees.exe。");
        }

        var seepage = Environment.GetEnvironmentVariable("GEO2D_SEEPAGE_BACKEND");
        if (IsRetired(seepage, "python"))
        {
            throw new InvalidOperationException(
                "GEO2D_SEEPAGE_BACKEND 设为 python：Python 渗流后端已移除，求解只走 OpenSees.exe。");
        }
    }

    /// <summary>去空白后与退役值相等（忽略大小写）则为 true。空值不是退役后端。</summary>
    private static bool IsRetired(string? value, string retired)
    {
        if (string.IsNullOrWhiteSpace(value)) return false;
        return string.Equals(value.Trim(), retired, StringComparison.OrdinalIgnoreCase);
    }
}
