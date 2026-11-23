using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// Status-bar units. Prefer meta.units; otherwise solver SI (m, N, Pa).
/// Known: SI / m-N -> m,N,Pa; kN-m -> m,kN,kPa; N-mm -> mm,N,MPa; kN-mm -> mm,kN,GPa.
/// </summary>
public static class UnitDisplay
{
    public static string Format(ProjectData? project)
    {
        var raw = project?.Meta.FirstOrDefault(m => string.Equals(m.Key, "units", StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
        if (string.IsNullOrEmpty(raw))
            return Loc.Get("Unit.Bare", "m", "N", "Pa");
        var (len, force, stress) = Map(raw);
        return Loc.Get("Unit.Named", raw, len, force, stress);
    }

    /// <summary>工程长度单位文案（位移 ux/uy 旁标），与 meta.units / 状态栏一致。</summary>
    public static string LengthOf(ProjectData? project)
    {
        var raw = project?.Meta.FirstOrDefault(m => string.Equals(m.Key, "units", StringComparison.OrdinalIgnoreCase))?.Value?.Trim();
        if (string.IsNullOrEmpty(raw)) return "m";
        return Map(raw).Length;
    }

    public static (string Length, string Force, string Stress) Map(string raw) =>
        raw.Trim().ToUpperInvariant() switch
        {
            "SI" or "M-N" or "N-M" or "M_N" => ("m", "N", "Pa"),
            "KN-M" or "KN_M" or "KNM" or "M-KN" or "M_KN" => ("m", "kN", "kPa"),
            "N-MM" or "MM-N" or "N_MM" => ("mm", "N", "MPa"),
            "KN-MM" or "MM-KN" or "KN_MM" => ("mm", "kN", "GPa"),
            _ => ("m", "N", "Pa")
        };

    /// <summary>Compose meta.units from force/length dropdowns.</summary>
    public static string Compose(string force, string length) =>
        (NormForce(force), NormLen(length)) switch
        {
            ("N", "m") => "SI",
            ("KN", "m") => "kN-m",
            ("N", "mm") => "N-mm",
            ("KN", "mm") => "kN-mm",
            _ => "SI"
        };

    public static string StressOf(string force, string length) => Map(Compose(force, length)).Stress;

    static string NormForce(string f) => (f ?? "").Trim().ToUpperInvariant() switch
    {
        "KN" or "KN." => "KN",
        _ => "N"
    };

    static string NormLen(string l) => (l ?? "").Trim().ToLowerInvariant() switch
    {
        "mm" => "mm",
        _ => "m"
    };
}
