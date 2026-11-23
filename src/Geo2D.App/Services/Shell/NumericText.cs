using System.Globalization;

namespace Geo2D.App.Services;

/// <summary>
/// 界面数字文本：允许键入中的不完整小数（空、"."、"-"、"0." 等），确认时再严格解析。
/// 兼容中英文小数点（逗号/句点）。避免 TextBox 绑 double + PropertyChanged 时把 "0." 回写成 "0"。
/// </summary>
public static class NumericText
{
    public static string Normalize(string? text) => (text ?? "").Trim().Replace(',', '.');

    /// <summary>键入过程中尚未构成完整数字的中间态。</summary>
    public static bool IsIncomplete(string? text)
    {
        var t = Normalize(text);
        if (t.Length == 0) return true;
        if (t is "." or "-" or "+" or "-." or "+.") return true;
        // 末尾小数点： "0." / "-12." —— TryParse 常成功为整数，但 UI 仍需保留小数点
        if (t[^1] == '.' && t.Count(c => c == '.') == 1)
        {
            var body = t[..^1];
            if (body.Length == 0 || body is "-" or "+") return true;
            return double.TryParse(body, NumberStyles.Float, CultureInfo.InvariantCulture, out _);
        }
        return false;
    }

    public static bool TryParse(string? text, out double value)
    {
        value = 0;
        var t = Normalize(text);
        if (t.Length == 0 || IsIncomplete(t)) return false;
        if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            return false;
        // NaN/Infinity 与任何比较都为 false，会穿过材料校验并让撤销 JSON 抛异常。
        if (double.IsFinite(value)) return true;
        value = 0;
        return false;
    }

    public static string Fmt(double v) => v.ToString("0.########", CultureInfo.InvariantCulture);

    /// <summary>
    /// 草图/预览用：能解析则取解析值，否则保留 <paramref name="fallback"/>（键入中间态不打断预览）。
    /// </summary>
    public static double ParseOr(string? text, double fallback) =>
        TryParse(text, out var v) ? v : fallback;
}
