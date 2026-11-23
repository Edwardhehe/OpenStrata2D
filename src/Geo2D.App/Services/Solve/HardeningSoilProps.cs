using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// HardeningSoil（numgeo HS-MN-Bricks）参数读写。
/// 顺序：E50,Eoed,Eur,m,c,phi,psi,nu,pref,K0nc,Rf,Ei,alpha,Hpp,gamma07,G0（始终 16 参）。
/// useSmallStrain：缺省/false = 普通 HS；按官方令 G0=Gur_ref=Eur/(2(1+ν)) 关闭小应变扩展（禁止 G0=0）。
/// K0nc 默认 Jaky 1−sin(φ°)，夹到 (0,1)；无 φ 时才回退 0.5。
/// </summary>
public static class HardeningSoilProps
{
    public const string TypeName = "HardeningSoil";

    public static bool IsHs(string? type) =>
        string.Equals(type, TypeName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(type, "HardeningSoilMNBricks", StringComparison.OrdinalIgnoreCase);

    /// <summary>工程/脚本字段：勾选才按小应变（才用用户 G0、γ0.7）。缺省视为 false。</summary>
    public const string UseSmallStrainKey = "useSmallStrain";

    /// <summary>官方：Gur_ref = Eur / (2(1+ν))。令 G0=Gur_ref 即关闭小应变扩展。</summary>
    public static double GurRef(double eur, double nu) => eur / (2.0 * (1.0 + nu));

    /// <summary>旧工程无字段或非 true → false（普通 HS）。</summary>
    public static bool IsUseSmallStrain(JsonObject? o)
    {
        if (o is null) return false;
        var n = o[UseSmallStrainKey] ?? o["UseSmallStrain"];
        if (n is null) return false;
        if (n is JsonValue jv)
        {
            if (jv.TryGetValue<bool>(out var b)) return b;
            if (jv.TryGetValue<string>(out var s))
                return s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1";
            if (jv.TryGetValue<int>(out var i)) return i != 0;
        }
        var t = (n.ToString() ?? "").Trim();
        return t.Equals("true", StringComparison.OrdinalIgnoreCase) || t == "1";
    }

    public static bool IsUseSmallStrain(MaterialModel m)
    {
        if (string.IsNullOrWhiteSpace(m.PropsJson)) return false;
        try
        {
            return IsUseSmallStrain(JsonNode.Parse(m.PropsJson) as JsonObject);
        }
        catch { return false; }
    }

    public static JsonObject Defaults() => new()
    {
        ["E50"] = 3.0e7,
        ["Eoed"] = 3.0e7,
        ["Eur"] = 9.0e7,
        ["m"] = 0.5,
        ["pref"] = 1.0e5,
        // 不写死 K0nc=0.5；由 ResolveK0nc / Jaky(φ) 填充
        ["Rf"] = 0.9,
        ["Ei"] = 9.0e7,
        ["alpha"] = 0.0,
        ["Hpp"] = 0.0,
        [UseSmallStrainKey] = false,
        // 默认普通 HS：G0=Gur（官方关闭小应变）；勾选后再改用户 G0/γ0.7
        ["gamma07"] = 1.0e-4,
        ["G0"] = 9.0e7 / (2.0 * (1.0 + 0.2))
    };

    /// <summary>Jaky 正常固结 K0nc = 1−sin(φ°)，夹到开区间 (0, 1)。</summary>
    public static double JakyK0nc(double phiDeg)
    {
        var k = 1.0 - Math.Sin(phiDeg * Math.PI / 180.0);
        return Clamp01Open(k);
    }

    /// <summary>
    /// 解析 K0nc：显式数值（K0nc / k0 / materials.k0）优先；
    /// 空、缺省或 "auto" 时用 Jaky(φ)；无 φ 时回退 0.5。
    /// </summary>
    public static double ResolveK0nc(JsonObject o, double? materialK0 = null)
    {
        if (TryExplicitK0(materialK0, out var fromMat))
            return fromMat;
        if (TryExplicitNode(o["K0nc"], out var fromNc))
            return fromNc;
        if (TryExplicitNode(o["k0"], out var fromK0))
            return fromK0;
        var phi = D(o, "phi");
        if (phi is double p)
            return JakyK0nc(p);
        return 0.5;
    }

    public static JsonObject Parse(MaterialModel m)
    {
        var o = Defaults();
        if (!string.IsNullOrWhiteSpace(m.PropsJson))
        {
            try
            {
                var n = JsonNode.Parse(m.PropsJson) as JsonObject;
                if (n != null)
                    foreach (var kv in n)
                        o[kv.Key] = kv.Value?.DeepClone();
            }
            catch { /* keep defaults */ }
        }
        if (m.E is double e) o["Eur"] = e;
        if (m.C is double c) o["c"] = c;
        if (m.Phi is double phi) o["phi"] = phi;
        if (m.Psi is double psi) o["psi"] = psi;
        if (m.Nu is double nu) o["nu"] = nu;
        // materials.k0 显式同步；否则按 Jaky(φ) / 已有 props
        o["K0nc"] = ResolveK0nc(o, m.K0);
        return o;
    }

    public static string ToJson(JsonObject o) =>
        o.ToJsonString(new JsonSerializerOptions { WriteIndented = false });

    public static void ApplyToMaterial(MaterialModel m, JsonObject o)
    {
        m.Type = TypeName;
        m.E = D(o, "Eur") ?? D(o, "E50");
        m.Nu = D(o, "nu");
        m.C = D(o, "c");
        m.Phi = D(o, "phi");
        m.Psi = D(o, "psi");
        m.K0 = D(o, "K0nc") ?? ResolveK0nc(o, null);
        // 持久化开关；缺省 false。未勾选时按官方把 G0 写成 Gur_ref（不臆造 G0=0）
        var useSs = IsUseSmallStrain(o);
        o[UseSmallStrainKey] = useSs;
        var eur = D(o, "Eur") ?? D(o, "E50") ?? 9.0e7;
        var nu = D(o, "nu") ?? 0.2;
        if (!useSs)
        {
            o["G0"] = GurRef(eur, nu);
            if (o["gamma07"] is null) o["gamma07"] = 1.0e-4;
        }
        m.PropsJson = ToJson(o);
    }

    /// <summary>
    /// 对齐 hs_opensees_nd.hs_props16：始终 16 参（E50…G0）。
    /// 未勾选小应变时 G0=Gur_ref、gamma07≥1e-4（禁止 G0=0）。
    /// </summary>
    public static double[] Props16(MaterialModel m)
    {
        var o = Parse(m);
        double Get(string key, double fallback = 0.0)
        {
            var v = D(o, key);
            return v ?? fallback;
        }

        var e50 = Get("E50");
        if (e50 == 0.0) e50 = 3.0e7;
        var eoed = Get("Eoed");
        if (eoed == 0.0) eoed = e50;
        var eur = Get("Eur");
        if (eur == 0.0) eur = 3.0 * e50;
        var nu = Get("nu");
        if (nu == 0.0) nu = 0.2;
        var k0nc = ResolveK0nc(o, m.K0);
        var outArr = new[]
        {
            e50,
            eoed,
            eur,
            Get("m"),
            Get("c", m.C ?? 0.0),
            Get("phi", m.Phi ?? 0.0),
            Get("psi", m.Psi ?? 0.0),
            nu,
            Get("pref", 1.0e5),
            k0nc,
            Get("Rf", 0.9),
            Get("Ei", eur),
            Get("alpha"),
            Get("Hpp"),
            Get("gamma07"),
            Get("G0"),
        };
        var gur = GurRef(eur, nu);
        if (!IsUseSmallStrain(o))
        {
            outArr[14] = outArr[14] > 0 ? outArr[14] : 1.0e-4;
            // G8/短格式往返后 G0 可能略小于 Fortran 侧重算的 Gur_ref → error stop。
            // 官方「G0=Gur 关闭小应变」在浮点下用极小上浮保证 G0 >= Gur。
            outArr[15] = gur * (1.0 + 1e-12);
        }
        else
        {
            if (outArr[15] == 0.0) outArr[15] = gur;
            if (outArr[14] == 0.0) outArr[14] = 1.0e-4;
        }
        return outArr;
    }

    public static void AddToScriptJson(JsonObject target, MaterialModel m)
    {
        if (!IsHs(m.Type)) return;
        var o = Parse(m);
        var useSs = IsUseSmallStrain(o);
        target[UseSmallStrainKey] = useSs;
        foreach (var key in new[] { "E50", "Eoed", "Eur", "m", "pref", "K0nc", "Rf", "Ei", "alpha", "Hpp" })
            if (o[key] != null) target[key] = o[key]?.DeepClone();
        // 官方：始终 16 参。未勾选小应变 → G0=Gur_ref（退化普通 HS）；勾选才传用户 G0/γ0.7
        var eur = D(o, "Eur") ?? D(o, "E50") ?? 9.0e7;
        var nu = D(o, "nu") ?? m.Nu ?? 0.2;
        var gur = GurRef(eur, nu);
        if (useSs)
        {
            if (o["gamma07"] != null) target["gamma07"] = o["gamma07"]?.DeepClone();
            if (o["G0"] != null) target["G0"] = o["G0"]?.DeepClone();
        }
        else
        {
            target["gamma07"] = 1.0e-4;
            target["G0"] = gur;
        }
    }

    private static bool TryExplicitK0(double? v, out double k0)
    {
        k0 = 0;
        if (v is not double d || double.IsNaN(d)) return false;
        k0 = Clamp01Open(d);
        return true;
    }

    private static bool TryExplicitNode(JsonNode? n, out double k0)
    {
        k0 = 0;
        if (n is null) return false;
        if (n is JsonValue jv)
        {
            if (jv.TryGetValue<string>(out var s))
            {
                s = (s ?? "").Trim();
                if (s.Length == 0 || s.Equals("auto", StringComparison.OrdinalIgnoreCase))
                    return false;
                if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var x))
                {
                    k0 = Clamp01Open(x);
                    return true;
                }
                return false;
            }
            if (jv.TryGetValue<double>(out var d))
            {
                k0 = Clamp01Open(d);
                return true;
            }
        }
        if (double.TryParse(n.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var p))
        {
            k0 = Clamp01Open(p);
            return true;
        }
        return false;
    }

    private static double Clamp01Open(double k)
    {
        if (double.IsNaN(k) || k <= 0) return 1e-12;
        if (k >= 1) return 1.0 - 1e-12;
        return k;
    }

    private static double? D(JsonObject o, string key)
    {
        var n = o[key];
        if (n is null) return null;
        if (n is JsonValue v && v.TryGetValue<double>(out var d)) return d;
        if (double.TryParse(n.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) return x;
        return null;
    }
}