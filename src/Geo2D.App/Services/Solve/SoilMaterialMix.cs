using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 土体本构搭配：弹性可与任意一种非线性本构同场；
/// 摩尔-库仑、硬化土彼此不能同时出现。材料库里的 Drucker-Prager 由 <see cref="RemovedDruckerPrager"/> 在求解前拒绝。
/// </summary>
public static class SoilMaterialMix
{
    /// <summary>区域上出现了两种及以上非线性本构时抛错。</summary>
    public static void ThrowIfMultipleNonlinear(ProjectData project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var names = NonlinearNames(project);
        if (names.Count <= 1) return;
        throw new InvalidOperationException(
            "非线性本构只能与弹性配合，不能与另一种非线性本构同时使用："
            + string.Join("、", names) + "。");
    }

    /// <summary>区域材料里出现的非线性本构名称（摩尔-库仑、已移除的 Drucker-Prager、硬化土）。</summary>
    public static List<string> NonlinearNames(ProjectData project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var mats = project.Materials.ToDictionary(m => m.Id);
        var found = new List<string>();
        void Add(string name)
        {
            if (!found.Contains(name)) found.Add(name);
        }
        foreach (var r in project.Regions)
        {
            if (r.MaterialId is not long mid || !mats.TryGetValue(mid, out var mat))
                continue;
            if (HardeningSoilProps.IsHs(mat.Type)) Add("硬化土");
            else if (TclDpStaticWriter.IsMohrCoulomb(mat)) Add("摩尔-库仑");
            else if (TclDpStaticWriter.IsExplicitDruckerPrager(mat)) Add("Drucker-Prager");
        }
        return found;
    }

    /// <summary>有区域使用弹性土。</summary>
    public static bool HasElasticSoil(ProjectData project)
    {
        ArgumentNullException.ThrowIfNull(project);
        var mats = project.Materials.ToDictionary(m => m.Id);
        foreach (var r in project.Regions)
        {
            if (r.MaterialId is not long mid || !mats.TryGetValue(mid, out var mat))
                continue;
            if (TclDpStaticWriter.IsElastic(mat))
                return true;
        }
        return false;
    }

    /// <summary>强度折减的土体必须是非线性本构。弹性只允许出现在梁、桁架等结构上。</summary>
    public static void ThrowIfElasticSoilForSrm(ProjectData project)
    {
        if (!HasElasticSoil(project)) return;
        throw new InvalidOperationException(
            "强度折减的土体不能使用弹性。弹性只能用于梁、桁架等结构单元。");
    }
}
