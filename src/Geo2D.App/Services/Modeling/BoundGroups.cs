using System;
using System.Collections.Generic;
using System.Linq;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>Bound groups for constraints; empty Group maps to Default.</summary>
public static class BoundGroups
{
    public const string Default = "边界组-1";

    public static string DisplayName(string? name)
    {
        var n = Normalize(name);
        return n == Default ? Loc.Get("Bound.Group.Default") : n;
    }

    public static string Normalize(string? name) =>
        string.IsNullOrWhiteSpace(name) ? Default : name.Trim();

    public static List<string> Names(ProjectData p)
    {
        var set = new SortedSet<string>(StringComparer.Ordinal) { Default };
        foreach (var c in p.Constraints)
            if (!string.IsNullOrWhiteSpace(c.Group)) set.Add(c.Group.Trim());
        return set.ToList();
    }

    public static int EnsureAssigned(ProjectData p)
    {
        int n = 0;
        foreach (var c in p.Constraints)
        {
            if (!string.IsNullOrWhiteSpace(c.Group)) continue;
            c.Group = Default;
            n++;
        }
        return n;
    }
}
