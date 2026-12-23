namespace Geo2D.App.Services;

/// <summary>工程库 UNIQUE 名称的统一去重。</summary>
public static class NameUtil
{
    /// <summary>
    /// 在已有名称集合中生成不冲突的名字。空名回落为 <c>Item</c>；冲突时追加 <c>_2</c>、<c>_3</c>…
    /// 比较忽略大小写，与 SQLite 默认 UNIQUE 行为一致。
    /// </summary>
    public static string UniqueName(string? desired, IEnumerable<string> existing)
    {
        ArgumentNullException.ThrowIfNull(existing);
        var set = new HashSet<string>(existing.Where(s => s != null)!, StringComparer.OrdinalIgnoreCase);
        var baseName = string.IsNullOrWhiteSpace(desired) ? "Item" : desired.Trim();
        if (!set.Contains(baseName)) return baseName;
        for (var k = 2; ; k++)
        {
            var cand = $"{baseName}_{k}";
            if (!set.Contains(cand)) return cand;
        }
    }
}
