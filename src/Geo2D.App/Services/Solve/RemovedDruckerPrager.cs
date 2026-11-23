using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 已从产品移除的 Drucker-Prager。旧工程可以打开并保留类型字符串；
/// 求解必须拒绝，不能改成摩尔-库仑或弹性。
/// </summary>
public static class RemovedDruckerPrager
{
    /// <summary>材料表里的类型键。</summary>
    public const string TypeName = "DruckerPrager";

    /// <summary>类型字符串是否为已移除的 Drucker-Prager。</summary>
    public static bool IsType(string? type) =>
        string.Equals((type ?? "").Trim(), TypeName, StringComparison.OrdinalIgnoreCase);

    /// <summary>工程材料库里是否还有 Drucker-Prager。</summary>
    public static bool Present(ProjectData? project) =>
        project?.Materials.Any(m => IsType(m.Type)) == true;

    /// <summary>
    /// 材料库含 Drucker-Prager 时抛出中文错误。不改材料类型。
    /// </summary>
    public static void ThrowIfPresent(ProjectData? project) =>
        ThrowIfPresent(project?.Materials);

    /// <summary>
    /// 给定材料含 Drucker-Prager 时抛出中文错误。不改材料类型。
    /// </summary>
    public static void ThrowIfPresent(IEnumerable<MaterialModel>? materials)
    {
        if (materials == null) return;
        var names = materials
            .Where(m => m != null && IsType(m.Type))
            .Select(m => string.IsNullOrWhiteSpace(m.Name) ? "#" + m.Id : m.Name)
            .ToList();
        if (names.Count == 0) return;
        throw new InvalidOperationException(
            "材料「" + string.Join("、", names) + "」的类型为 Drucker-Prager，产品已移除该本构，无法求解。"
            + "请删除后改用摩尔-库仑、弹性或硬化土。程序不会把它自动换成其它本构。");
    }
}
