using System;
using System.Collections.Generic;
using System.Linq;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>荷载组：空 Group 归入默认「荷载组-1」，对齐 BoundGroups。</summary>
public static class LoadGroups
{
    public const string Default = "荷载组-1";

    public static string DisplayName(string? name)
    {
        var n = Normalize(name);
        return n == Default ? Loc.Get("Load.Group.Default") : n;
    }

    public static string Normalize(string? name) =>
        string.IsNullOrWhiteSpace(name) ? Default : name.Trim();

    /// <summary>下拉与树用的组名列表（始终含默认组）。</summary>
    public static List<string> Names(ProjectData p)
    {
        var set = new SortedSet<string>(StringComparer.Ordinal) { Default };
        foreach (var l in p.Loads)
            if (!string.IsNullOrWhiteSpace(l.Group)) set.Add(l.Group.Trim());
        return set.ToList();
    }

    /// <summary>空 Group 赋默认荷载组；返回改动条数。</summary>
    public static int EnsureAssigned(ProjectData p)
    {
        int n = 0;
        foreach (var l in p.Loads)
        {
            if (!string.IsNullOrWhiteSpace(l.Group)) continue;
            l.Group = Default;
            n++;
        }
        return n;
    }
}
