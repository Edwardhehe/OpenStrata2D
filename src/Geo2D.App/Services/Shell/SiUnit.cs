using System.Globalization;

namespace Geo2D.App.Services;

/// <summary>
/// 界面输入用 kPa，工程库与求解器仍用 SI（Pa、N）。
/// 1 kPa = 1000 Pa。脚本/数据库数值一律为 Pa。
/// </summary>
public static class SiUnit
{
    public const double PaPerKpa = 1000;

    /// <summary>Pa → 界面 kPa 文本。</summary>
    public static string ToKpa(double? pa) =>
        pa is double x ? (x / PaPerKpa).ToString("0.########", CultureInfo.InvariantCulture) : "";

    /// <summary>界面 kPa 文本 → Pa。空字符串返回 null。</summary>
    public static bool TryKpa(string? text, out double? pa)
    {
        pa = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!NumericText.TryParse(text, out var kpa))
            return false;
        pa = kpa * PaPerKpa;
        return true;
    }

    /// <summary>必须有值的 kPa → Pa。</summary>
    public static bool TryKpaRequired(string? text, out double pa)
    {
        pa = 0;
        if (!TryKpa(text, out var v) || v is null) return false;
        pa = v.Value;
        return true;
    }

    /// <summary>
    /// 界面 kN/m³ → N/m³。倍数与 <see cref="TryKpa"/> 相同（1000），但不是应力。
    /// 接触 Kn/Kt 用这一入口，不要把它写成 kPa。
    /// </summary>
    public static bool TryKnPerM3(string? text, out double? nPerM3) => TryKpa(text, out nPerM3);

    /// <summary>N/m³ → 界面 kN/m³ 文本。不是应力。</summary>
    public static string ToKnPerM3(double? nPerM3) => ToKpa(nPerM3);
}
