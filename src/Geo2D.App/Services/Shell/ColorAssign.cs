using System.Globalization;
using System.Windows.Media;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>材料/属性/网格组默认色分配与解析（深色背景下高对比）。</summary>
public static class ColorAssign
{
    /// <summary>高对比调色板（避开近黑）。</summary>
    public static readonly Color[] Palette =
    {
        Color.FromRgb(0x56, 0xB4, 0xE9), Color.FromRgb(0xE6, 0x9F, 0x00), Color.FromRgb(0x00, 0xC8, 0x53),
        Color.FromRgb(0xF0, 0xE4, 0x42), Color.FromRgb(0xCC, 0x79, 0xA7), Color.FromRgb(0xFF, 0x6E, 0x40),
        Color.FromRgb(0xB0, 0xA0, 0xFF), Color.FromRgb(0x40, 0xE0, 0xD0),
        Color.FromRgb(0xFF, 0xB3, 0x4D), Color.FromRgb(0x7E, 0xC8, 0xE3), Color.FromRgb(0x90, 0xEE, 0x90),
        Color.FromRgb(0xFF, 0x8A, 0x80)
    };

    public static readonly Color Ungrouped = Color.FromRgb(0x9A, 0xA8, 0xB8);
    public static readonly Color Missing = Colors.Gray;

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static Color ParseHex(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        var s = hex.Trim();
        if (s.StartsWith("#", StringComparison.Ordinal)) s = s[1..];
        if (s.Length == 6
            && byte.TryParse(s[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r)
            && byte.TryParse(s[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g)
            && byte.TryParse(s[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            return Color.FromRgb(r, g, b);
        return fallback;
    }

    public static Color ByIndex(int index)
    {
        if (Palette.Length == 0) return Missing;
        if (index < 0) index = 0;
        return Palette[index % Palette.Length];
    }

    public static string NextHex(IEnumerable<string?> used)
    {
        var set = new HashSet<string>(used.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim().ToUpperInvariant()), StringComparer.Ordinal);
        for (int i = 0; i < Palette.Length * 2; i++)
        {
            var h = ToHex(ByIndex(i)).ToUpperInvariant();
            if (!set.Contains(h)) return ToHex(ByIndex(i));
        }
        return ToHex(ByIndex(set.Count));
    }

    /// <summary>缺色时写入调色板颜色。返回是否新分配。</summary>
    public static bool EnsureMaterial(MaterialModel m, ProjectData p)
    {
        if (!string.IsNullOrWhiteSpace(m.ColorHex)) return false;
        m.ColorHex = NextHex(p.Materials.Where(x => x != m).Select(x => x.ColorHex));
        return true;
    }

    /// <summary>缺色时写入调色板颜色。返回是否新分配。</summary>
    public static bool EnsureFaceProp(FaceProp f, ProjectData p)
    {
        if (!string.IsNullOrWhiteSpace(f.ColorHex)) return false;
        f.ColorHex = NextHex(p.FaceProps.Where(x => x != f).Select(x => x.ColorHex));
        return true;
    }

    /// <summary>一维属性缺色时写入调色板颜色。返回是否新分配。</summary>
    public static bool EnsureTemplate(StructTemplate t, ProjectData p)
    {
        if (!string.IsNullOrWhiteSpace(t.ColorHex)) return false;
        t.ColorHex = NextHex(p.StructTemplates.Where(x => x != t).Select(x => x.ColorHex));
        return true;
    }

    public static string MeshGroupMetaKey(string name) => "mgcolor:" + name;

    public static Color MeshGroupColor(ProjectData p, string? groupName)
    {
        if (string.IsNullOrWhiteSpace(groupName)) return Ungrouped;
        var key = MeshGroupMetaKey(groupName.Trim());
        var ent = p.Meta.FirstOrDefault(m => m.Key == key);
        if (ent != null) return ParseHex(ent.Value, Ungrouped);
        // 自动分配并写入 meta
        var used = p.Meta.Where(m => m.Key.StartsWith("mgcolor:", StringComparison.Ordinal)).Select(m => m.Value);
        var hex = NextHex(used);
        p.Meta.Add(new MetaEntry { Key = key, Value = hex });
        return ParseHex(hex, Ungrouped);
    }

    public static void RenameMeshGroupColor(ProjectData p, string oldName, string newName)
    {
        var oldK = MeshGroupMetaKey(oldName);
        var newK = MeshGroupMetaKey(newName);
        var ent = p.Meta.FirstOrDefault(m => m.Key == oldK);
        if (ent == null) return;
        var clash = p.Meta.FirstOrDefault(m => m.Key == newK);
        if (clash != null) p.Meta.Remove(clash);
        ent.Key = newK;
    }

    /// <summary>删除网格组时移除其 meta 色标。</summary>
    public static void RemoveMeshGroupColor(ProjectData p, string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        var key = MeshGroupMetaKey(name.Trim());
        p.Meta.RemoveAll(m => m.Key == key);
    }

    public static Color MaterialColor(ProjectData p, long? materialId)
    {
        var m = p.Materials.FirstOrDefault(x => x.Id == materialId);
        if (m == null) return Missing;
        EnsureMaterial(m, p);
        return ParseHex(m.ColorHex, ByIndex(p.Materials.FindIndex(x => x.Id == materialId)));
    }

    public static Color FacePropColor(ProjectData p, long? facePropId)
    {
        var f = p.FaceProps.FirstOrDefault(x => x.Id == facePropId);
        if (f == null) return Missing;
        EnsureFaceProp(f, p);
        return ParseHex(f.ColorHex, ByIndex(p.FaceProps.FindIndex(x => x.Id == facePropId)));
    }

    /// <summary>一维属性显示色，与模型树色点、构件线相同。</summary>
    public static Color TemplateColor(ProjectData p, StructTemplate t)
    {
        EnsureTemplate(t, p);
        return ParseHex(t.ColorHex, ByIndex(Math.Max(0, p.StructTemplates.IndexOf(t))));
    }

    public static Color RegionFill(ProjectData p, RegionModel r, ViewportColorMode mode) => mode switch
    {
        ViewportColorMode.Property => FacePropColor(p, r.FacePropId),
        ViewportColorMode.MeshGroup => MeshGroupColor(p, r.MeshGroup),
        _ => MaterialColor(p, r.MaterialId),
    };

    public static SolidColorBrush BrushOf(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
