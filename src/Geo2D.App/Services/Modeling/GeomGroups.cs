using System.Linq;
using Geo2D.App.Models;



namespace Geo2D.App.Services;



/// <summary>

/// 工作树「几何组」：线存 Edge.Layer，面存 Region.Layer（与 MeshGroup 网格组分离）；空名归入默认组。

/// 与生成对话框「几何组」下拉一致。

/// </summary>

public static class GeomGroups

{

    public const string Default = "几何组-1";



    /// <summary>Tree/UI label for a group id (default group is localized).</summary>

    public static string DisplayName(string? name)

    {

        var n = Normalize(name);

        return n == Default ? Loc.Get("Geom.Group.Default") : n;

    }



    public static string Normalize(string? name) =>

        string.IsNullOrWhiteSpace(name) ? Default : name.Trim();



    /// <summary>工程中出现过的几何组名（含默认），按名排序。</summary>

    public static List<string> Names(ProjectData p)

    {

        var set = new SortedSet<string>(StringComparer.Ordinal) { Default };

        foreach (var e in p.Edges)

            if (!string.IsNullOrWhiteSpace(e.Layer)) set.Add(e.Layer.Trim());

        foreach (var r in p.Regions)

            if (!string.IsNullOrWhiteSpace(r.Layer)) set.Add(r.Layer.Trim());

        return set.ToList();

    }



    public static bool EdgeIn(GeoEdge e, string group) =>

        Normalize(e.Layer) == group;



    public static bool FaceIn(RegionModel r, string group) =>

        Normalize(r.Layer) == group;



    /// <summary>属于该组的点：组内边的端点；无边的孤立点仅归入默认组。</summary>

    public static HashSet<long> PointIdsIn(ProjectData p, string group)

    {

        var ids = new HashSet<long>();

        foreach (var e in p.Edges)

        {

            if (!EdgeIn(e, group)) continue;

            ids.Add(e.StartId);

            ids.Add(e.EndId);

        }

        if (group == Default)

        {

            var used = new HashSet<long>();

            foreach (var e in p.Edges) { used.Add(e.StartId); used.Add(e.EndId); }

            foreach (var q in p.Points)

                if (!used.Contains(q.Id)) ids.Add(q.Id);

        }

        return ids;

    }



    public static List<GeoEdge> EdgesIn(ProjectData p, string group) =>

        p.Edges.Where(e => EdgeIn(e, group)).ToList();



    public static List<RegionModel> FacesIn(ProjectData p, string group) =>

        p.Regions.Where(r => FaceIn(r, group)).ToList();



    public static List<GeoPoint> PointsIn(ProjectData p, string group)

    {

        var set = PointIdsIn(p, group);

        return p.Points.Where(q => set.Contains(q.Id)).ToList();

    }


    /// <summary>
    /// 旧工程把几何组名误写入 Region.MeshGroup：无网格控制/无二维属性时迁到 Layer 并清空 MeshGroup。
    /// </summary>
    /// <summary>重命名几何组：更新 Edge.Layer / Region.Layer；空名失败；与现有名冲突返回 Error。</summary>
    public static (bool Ok, string? Error, int Count) Rename(ProjectData p, string? oldName, string? newName)
    {
        var oldN = Normalize(oldName);
        if (string.IsNullOrWhiteSpace(newName))
            return (false, "Tree.Rename.Empty", 0);
        var newN = newName.Trim();
        if (newN == oldN) return (true, null, 0);
        if (Names(p).Any(n => n == newN))
            return (false, "Tree.Rename.Conflict", 0);
        int n = 0;
        foreach (var e in p.Edges)
        {
            if (!EdgeIn(e, oldN)) continue;
            e.Layer = newN;
            n++;
        }
        foreach (var r in p.Regions)
        {
            if (!FaceIn(r, oldN)) continue;
            r.Layer = newN;
            n++;
        }
        return (true, null, n);
    }

    public static int MigrateFaceLayersFromMeshGroup(ProjectData p)
    {
        int n = 0;
        foreach (var r in p.Regions)
        {
            if (!string.IsNullOrWhiteSpace(r.Layer)) continue;
            if (string.IsNullOrWhiteSpace(r.MeshGroup)) continue;
            if (r.MeshLc != null || r.MeshElement != null || r.FacePropId != null) continue;
            r.Layer = r.MeshGroup.Trim();
            r.MeshGroup = null;
            n++;
        }
        return n;
    }

    /// <summary>旧面直接挂 MaterialId：补二维属性并写 FacePropId（GTS：属性→材料）。</summary>
    public static int MigrateFacePropsFromMaterial(ProjectData p)
    {
        int n = 0;
        foreach (var r in p.Regions)
        {
            if (r.FacePropId != null || r.MaterialId is not long mid) continue;
            var exist = p.FaceProps.FirstOrDefault(f => f.MaterialId == mid);
            if (exist == null)
            {
                var matName = p.Materials.FirstOrDefault(m => m.Id == mid)?.Name ?? $"mat_{mid}";
                exist = new FaceProp
                {
                    Id = p.FaceProps.Count == 0 ? 1 : p.FaceProps.Max(f => f.Id) + 1,
                    Name = matName,
                    MaterialId = mid
                };
                p.FaceProps.Add(exist);
            }
            r.FacePropId = exist.Id;
            n++;
        }
        return n;
    }
}
