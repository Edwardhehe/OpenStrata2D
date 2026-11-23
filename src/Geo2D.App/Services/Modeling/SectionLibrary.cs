using System.Diagnostics;
using System.Globalization;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 截面库：由规格计算截面量，并把旧模板上的几何拆成截面记录。
/// 每延米（与 StructService 一致）：桩 A=πD²/4/s、I=πD⁴/64/s；墙 A=t、I=t³/12；
/// 圆管按环形截面再除以间距 A=π(D²−d²)/4/s、I=π(D⁴−d⁴)/64/s，d=D−2t。
/// 矩形给出单根 A=b·h、I=b·h³/12，每延米由构件模板间距再除。面积型沿用已有单根 A、I。
/// </summary>
public static class SectionLibrary
{
    public const string Pile = "pile";
    public const string Wall = "wall";
    public const string Pipe = "pipe";
    public const string Rect = "rect";
    public const string Circle = "circle";
    public const string Area = "area";

    public readonly record struct SectionProps(double APerMeter, double IPerMeter, double ASingle, double ISingle, bool PerMeter);

    public static string TypeLabel(string t) => t switch
    {
        Pile => Loc.Get("Sec.Pile"), Wall => Loc.Get("Sec.Wall"), Pipe => Loc.Get("Sec.Pipe"),
        Rect => Loc.Get("Sec.Rect"), Circle => Loc.Get("Sec.Circle"), Area => Loc.Get("Sec.Area"), _ => t
    };

    public static string Describe(StructSection s) => s.Type switch
    {
        Pile => $"D={Fmt(s.D)} m, s={s.Spacing:G6} m",
        Wall => $"t={Fmt(s.T)} m",
        Pipe => $"D={Fmt(s.D)} m, t={Fmt(s.T)} m, s={s.Spacing:G6} m",
        Rect => $"{Fmt(s.B)}×{Fmt(s.H)} m",
        Circle => $"D={Fmt(s.D)} m",
        Area => s.I == 0 ? $"A={s.A:G6} m²" : $"A={s.A:G6} m², I={s.I:G6} m⁴",
        _ => s.Type
    };

    public static string Formula(string type) => type switch
    {
        Pile => Loc.Get("Sec.Formula.Pile"),
        Wall => Loc.Get("Sec.Formula.Wall"),
        Pipe => Loc.Get("Sec.Formula.Pipe"),
        Rect => Loc.Get("Sec.Formula.Rect"),
        Circle => Loc.Get("Sec.Formula.Circle"),
        Area => Loc.Get("Sec.Formula.Area"),
        _ => ""
    };

    public static bool TryCompute(string type, double? d, double? t, double? b, double? h, double spacing,
        double? area, double? inertia, out SectionProps props, out string error)
    {
        props = default;
        error = "";
        var s = spacing > 0 ? spacing : 0;
        switch (type)
        {
            case Pile:
                if (d is not double dia || dia <= 0) { error = Loc.Get("Sec.Err.D"); return false; }
                if (s <= 0) { error = Loc.Get("Sec.Err.S"); return false; }
                var a1 = Math.PI * dia * dia / 4;
                var i1 = Math.PI * Math.Pow(dia, 4) / 64;
                props = new(a1 / s, i1 / s, a1, i1, true);
                return true;
            case Wall:
                if (t is not double th || th <= 0) { error = Loc.Get("Sec.Err.T"); return false; }
                var iw = th * th * th / 12;
                props = new(th, iw, th, iw, true);
                return true;
            case Pipe:
                if (d is not double dout || dout <= 0) { error = Loc.Get("Sec.Err.DOut"); return false; }
                if (t is not double tw || tw <= 0) { error = Loc.Get("Sec.Err.Tw"); return false; }
                if (s <= 0) { error = Loc.Get("Sec.Err.S"); return false; }
                var di = dout - 2 * tw;
                if (di <= 0) { error = Loc.Get("Sec.Err.Inner"); return false; }
                var ap = Math.PI / 4 * (dout * dout - di * di);
                var ip = Math.PI / 64 * (Math.Pow(dout, 4) - Math.Pow(di, 4));
                props = new(ap / s, ip / s, ap, ip, true);
                return true;
            case Rect:
                if (b is not double bw || bw <= 0) { error = Loc.Get("Sec.Err.B"); return false; }
                if (h is not double hh || hh <= 0) { error = Loc.Get("Sec.Err.H"); return false; }
                var ar = bw * hh;
                var ir = bw * hh * hh * hh / 12;
                props = new(ar, ir, ar, ir, false);
                return true;
            case Circle:
                if (d is not double dc || dc <= 0) { error = Loc.Get("Sec.Err.D"); return false; }
                var ac = Math.PI * dc * dc / 4;
                var ic = Math.PI * Math.Pow(dc, 4) / 64;
                props = new(ac, ic, ac, ic, false);
                return true;
            case Area:
                if (area is not double ag || ag <= 0) { error = Loc.Get("Sec.Err.Area"); return false; }
                var ig = inertia ?? 0;
                if (ig < 0) { error = Loc.Get("Sec.Err.Inertia"); return false; }
                props = new(ag, ig, ag, ig, false);
                return true;
            default:
                error = Loc.Get("Sec.Err.Type");
                return false;
        }
    }

    public static void Apply(StructSection target, SectionProps props)
    {
        target.PerMeter = props.PerMeter;
        target.A = props.PerMeter ? props.APerMeter : props.ASingle;
        target.I = props.PerMeter ? props.IPerMeter : props.ISingle;
    }

    /// <summary>旧模板的几何拆成截面；模板改为指向截面，并配一条只含 E、ν、重度的结构材料。间距与预加力留在模板上。重复调用不新增。</summary>
    public static void Adopt(ProjectData p)
    {
        foreach (var t in p.StructTemplates)
        {
            if (t.SectionId is not long sid || p.Sections.All(s => s.Id != sid))
            {
                if (FromLegacy(t) is { } made)
                {
                    var hit = p.Sections.FirstOrDefault(s => Same(s, made));
                    if (hit == null)
                    {
                        made.Id = GeometryService.NextId(p.Sections.Select(s => s.Id));
                        p.Sections.Add(made);
                        hit = made;
                    }
                    t.SectionId = hit.Id;
                }
            }
            EnsureMaterial(p, t);
        }
    }

    public static StructSection? FromLegacy(StructTemplate t)
    {
        if (t.Type == Pile && t.D is double d && d > 0)
        {
            var spacing = t.Spacing > 0 ? t.Spacing : 1;
            if (!TryCompute(Pile, d, null, null, null, spacing, null, null, out var props, out _)) return null;
            var s = new StructSection { Name = t.Name, Type = Pile, D = d, Spacing = spacing };
            Apply(s, props);
            return s;
        }
        if (t.Type == Wall)
        {
            // 旧 params 的墙往往只给每延米 A（矩形墙 A=厚度）和 I，不写 T。
            var fromArea = !(t.T is double existingT && existingT > 0);
            double? th = t.T is double tv && tv > 0 ? tv
                : t.A is double av && av > 0 ? av
                : null;
            if (th is double wallT)
            {
                if (!TryCompute(Wall, null, wallT, null, null, 1, null, null, out var props, out _)) return null;
                var s = new StructSection { Name = t.Name, Type = Wall, T = wallT, Spacing = 1 };
                Apply(s, props);
                if (fromArea)
                {
                    Trace.WriteLine($"[SectionLibrary.Adopt] wall '{t.Name}': T inferred from A={wallT:g} m");
                    if (t.I is double givenI && givenI > 0)
                        s.I = givenI;
                }
                return s;
            }
        }
        if (t.A is double a && a > 0 && t.Type is "strut" or "anchor" or "beam")
        {
            var ig = t.I ?? 0;
            return new StructSection { Name = t.Name, Type = Area, A = a, I = ig, PerMeter = false, Spacing = 1 };
        }
        return null;
    }

    private static void EnsureMaterial(ProjectData p, StructTemplate t)
    {
        if (t.E <= 0) return;
        if (t.MaterialId is long id && p.Materials.FirstOrDefault(m => m.Id == id) is { } linked)
        {
            if (linked.E is double e) t.E = e;
            return;
        }
        var exist = p.Materials.FirstOrDefault(m => m.Notes == "struct" && m.E is double ev && Close(ev, t.E));
        if (exist == null)
        {
            bool steel = t.E >= 100e9;
            var name = t.E >= 190e9 && t.E < 200e9 ? "钢绞线" : steel ? "钢材" : "C30";
            if (p.Materials.Any(m => m.Name == name)) name += "（结构）";
            exist = new MaterialModel
            {
                Id = GeometryService.NextId(p.Materials.Select(m => m.Id)),
                Name = name,
                Type = "ElasticIsotropic",
                E = t.E,
                Nu = steel ? 0.3 : 0.2,
                Rho = steel ? 7850 : 2500,
                ElementFamily = "quad",
                Notes = "struct"
            };
            p.Materials.Add(exist);
        }
        t.MaterialId = exist.Id;
        if (exist.E is double ee) t.E = ee;
    }

    private static bool Same(StructSection a, StructSection b) =>
        a.Type == b.Type && a.PerMeter == b.PerMeter && Close(a.Spacing, b.Spacing)
        && CloseN(a.D, b.D) && CloseN(a.T, b.T) && CloseN(a.B, b.B) && CloseN(a.H, b.H)
        && Close(a.A, b.A) && Close(a.I, b.I);

    private static bool Close(double a, double b) => Math.Abs(a - b) <= 1e-9 * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));
    private static bool CloseN(double? a, double? b) => a is null && b is null || a is double x && b is double y && Close(x, y);
    private static string Fmt(double? v) => v is double x ? x.ToString("G6") : "?";
}
