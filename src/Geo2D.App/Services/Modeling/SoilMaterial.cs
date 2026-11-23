using System.Globalization;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>土材料与结构材料（Notes=struct）的划分：赋面、剖分、求解只认土材料。</summary>
public static class SoilMaterial
{
    /// <summary>结构模板材料标记（截面库 Adopt / EnsureTemplates 写入）。</summary>
    public const string StructNote = "struct";

    /// <summary>是否为可赋给面的土材料（排除桩/墙/钢模板）。</summary>
    public static bool IsSoil(MaterialModel? m) => m != null && m.Notes != StructNote;

    /// <summary>材料表中第一条土材料。</summary>
    public static MaterialModel? First(IEnumerable<MaterialModel> mats) => mats.FirstOrDefault(IsSoil);

    /// <summary>赋面优先：所选若为土则用之，否则取第一条土材料。</summary>
    public static long? PreferredId(IEnumerable<MaterialModel> mats, MaterialModel? selected = null) =>
        IsSoil(selected) ? selected!.Id : First(mats)?.Id;

    /// <summary>按 id 或名称解析材料（名称不区分大小写）。</summary>
    public static MaterialModel? Resolve(IEnumerable<MaterialModel> mats, string token)
    {
        token = token.Trim();
        if (long.TryParse(token, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
            return mats.FirstOrDefault(m => m.Id == id);
        return mats.FirstOrDefault(m => string.Equals(m.Name, token, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>把土材料赋给所选面。结构材拒绝。返回修改的面数。</summary>
    public static int AssignToFaces(ProjectData p, IEnumerable<long> regionIds, long materialId)
    {
        var m = p.Materials.FirstOrDefault(x => x.Id == materialId) ?? throw new InvalidOperationException("材料不存在：" + materialId);
        if (!IsSoil(m)) throw new InvalidOperationException("结构材料不能赋给面：" + m.Name);
        int n = 0;
        foreach (var r in p.Regions.Where(r => regionIds.Contains(r.Id)))
        {
            r.MaterialId = m.Id;
            n++;
        }
        return n;
    }

    /// <summary>未赋土材料（缺材料或绑了结构材）的面名称，剖分/求解前拦截。</summary>
    /// <param name="onlyRegionIds">非空时只检查这些面（分批剖分：仅用户选中面）；null 检查全部。</param>
    public static IReadOnlyList<string> FacesMissingSoil(ProjectData p, IEnumerable<long>? onlyRegionIds = null)
    {
        HashSet<long>? gate = null;
        if (onlyRegionIds != null)
        {
            gate = onlyRegionIds as HashSet<long> ?? onlyRegionIds.ToHashSet();
            if (gate.Count == 0) gate = null; // 空集合与 null 同义：查全部
        }
        var bad = new List<string>();
        foreach (var r in p.Regions)
        {
            if (gate != null && !gate.Contains(r.Id)) continue;
            var m = r.MaterialId is long id ? p.Materials.FirstOrDefault(x => x.Id == id) : null;
            if (!IsSoil(m)) bad.Add(string.IsNullOrWhiteSpace(r.Name) ? $"R{r.Id}" : r.Name);
        }
        return bad;
    }
}
