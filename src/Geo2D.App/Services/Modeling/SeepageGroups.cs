using System;
using System.Collections.Generic;
using System.Linq;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>渗流边界组。未填写的 Group 归入默认「渗流组-1」，与 <see cref="BoundGroups"/> 相同。</summary>
public static class SeepageGroups
{
    /// <summary>库存的默认组名。界面显示走 <see cref="DisplayName"/>。</summary>
    public const string Default = "渗流组-1";

    /// <summary>默认组显示为当前语言的文案，其它组名原样。</summary>
    public static string DisplayName(string? name)
    {
        var n = Normalize(name);
        return n == Default ? Loc.Get("Bound.Seepage.Group.Default") : n;
    }

    /// <summary>空白视为默认组。</summary>
    public static string Normalize(string? name) =>
        string.IsNullOrWhiteSpace(name) ? Default : name.Trim();

    /// <summary>下拉与树用的组名。始终包含默认组。</summary>
    public static List<string> Names(ProjectData p)
    {
        var set = new SortedSet<string>(StringComparer.Ordinal) { Default };
        foreach (var s in p.SeepageBcs)
            if (!string.IsNullOrWhiteSpace(s.Group)) set.Add(s.Group.Trim());
        return set.ToList();
    }

    /// <summary>把空 Group 写成默认渗流组。返回改动条数。</summary>
    public static int EnsureAssigned(ProjectData p)
    {
        int n = 0;
        foreach (var s in p.SeepageBcs)
        {
            if (!string.IsNullOrWhiteSpace(s.Group)) continue;
            s.Group = Default;
            n++;
        }
        return n;
    }
}
