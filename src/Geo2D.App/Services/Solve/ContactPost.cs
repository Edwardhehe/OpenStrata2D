using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using Geo2D.App.Post;

namespace Geo2D.App.Services;

/// <summary>
/// 把接触单元结果写成 post.json 的 contacts 数组，并格式化界面文字。
/// OpenSees 的 gap 侵入为正；界面张开为正，等于 −gap。
/// 力是含厚度和影响长度的节点力（N）。每延米 kN/m 为 F/t/1000。
/// </summary>
public static class ContactPost
{
    /// <summary>读 contact.out，按接触对几何补法向和影响长度。文件还没有时返回空数组。</summary>
    public static JsonArray ToJson(string? path, ContactModel? model)
    {
        var arr = new JsonArray();
        if (model == null || model.Pairs.Count == 0 || string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return arr;
        var inv = CultureInfo.InvariantCulture;
        foreach (var line in File.ReadAllLines(path))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5 || !int.TryParse(parts[0], inv, out var tag)) continue;
            var pair = model.Pairs.FirstOrDefault(x => x.Tag == tag);
            if (pair == null) continue;
            if (!double.TryParse(parts[1], inv, out var fx) || !double.TryParse(parts[2], inv, out var fy)
                || !double.TryParse(parts[3], inv, out var gap) || !double.TryParse(parts[4], inv, out var pressure))
                continue;
            if (!double.IsFinite(fx) || !double.IsFinite(fy) || !double.IsFinite(gap) || !double.IsFinite(pressure))
                continue;
            arr.Add(new JsonObject
            {
                ["tag"] = tag,
                ["x"] = pair.X,
                ["y"] = pair.Y,
                ["nx"] = pair.Nx,
                ["ny"] = pair.Ny,
                ["tx"] = pair.Tx,
                ["ty"] = pair.Ty,
                ["fn_n"] = pressure,
                ["ft_n"] = fx * pair.Tx + fy * pair.Ty,
                ["gap_m"] = gap,
                ["thickness"] = model.Thickness,
                ["trib"] = pair.Trib,
                ["soil"] = pair.SoilNode,
            });
        }
        return arr;
    }

    /// <summary>每延米法向力，kN/m。t≤0 时按 1 m。</summary>
    public static double FnPerMetre(ContactSample c) => c.FnN / Math.Max(c.Thickness, 1e-12) / 1000.0;

    /// <summary>每延米切向力，kN/m。</summary>
    public static double FtPerMetre(ContactSample c) => c.FtN / Math.Max(c.Thickness, 1e-12) / 1000.0;

    /// <summary>张开间隙，mm。OpenSees 侵入为正，这里取相反数。</summary>
    public static double OpeningMm(ContactSample c) => -c.GapM * 1000.0;

    /// <summary>接触页一行。</summary>
    public static string FormatLine(ContactSample c) =>
        Loc.Get("Post.Contact.Line",
            c.Tag,
            FnPerMetre(c).ToString("G4", CultureInfo.InvariantCulture),
            FtPerMetre(c).ToString("G4", CultureInfo.InvariantCulture),
            OpeningMm(c).ToString("G4", CultureInfo.InvariantCulture));
}
