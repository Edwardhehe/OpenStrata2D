using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>mesh_* 表与视口网格之间的转换。树和视口以库里的网格表为准。</summary>
public static class MeshTableGeometry
{
    /// <summary>
    /// 把 mesh_nodes / mesh_elements / mesh_edge_segs 转成视口和模型树使用的网格。
    /// 没有节点或没有有效单元时返回 null。
    /// </summary>
    public static MeshGeometryData? ToDisplay(MeshTablesData? tables)
    {
        if (tables == null || tables.Nodes.Count == 0 || tables.Elements.Count == 0)
            return null;

        var mesh = new MeshGeometryData();
        foreach (var n in tables.Nodes)
            mesh.Nodes[n.Id] = (n.X, n.Y, 0);

        foreach (var e in tables.Elements)
        {
            if (!mesh.Nodes.ContainsKey(e.N1) || !mesh.Nodes.ContainsKey(e.N2) || !mesh.Nodes.ContainsKey(e.N3))
                continue;
            if (e.N4 is int n4 && !mesh.Nodes.ContainsKey(n4))
                continue;
            mesh.Elements.Add((e.N1, e.N2, e.N3, e.N4));
            var ent = e.EntityTag ?? e.Id;
            mesh.ElementEntities.Add(ent);
            if (e.RegionId is long rid)
                mesh.SurfaceRegion[ent] = rid;
        }
        if (mesh.Elements.Count == 0)
            return null;

        var seen = new HashSet<(int, int)>();
        void AddEdge(int a, int b)
        {
            if (a > b) (a, b) = (b, a);
            if (a == b || !mesh.Nodes.ContainsKey(a) || !mesh.Nodes.ContainsKey(b)) return;
            if (seen.Add((a, b)))
                mesh.Edges.Add((a, b));
        }
        foreach (var el in mesh.Elements)
        {
            if (el.D is int d)
            {
                AddEdge(el.A, el.B);
                AddEdge(el.B, el.C);
                AddEdge(el.C, d);
                AddEdge(d, el.A);
            }
            else
            {
                AddEdge(el.A, el.B);
                AddEdge(el.B, el.C);
                AddEdge(el.C, el.A);
            }
        }
        foreach (var s in tables.EdgeSegs)
            AddEdge(s.N1, s.N2);
        return mesh;
    }

    /// <summary>
    /// 从 FE 三表删除属于指定网格组（或所属区域）的单元，并清理不再被单元引用的边段与节点。
    /// 返回删除的单元数与节点数。
    /// </summary>
    public static (int ElementsRemoved, int NodesRemoved) RemoveGroupFromTables(
        MeshTablesData tables, string groupName, IReadOnlyCollection<long> regionIds)
    {
        ArgumentNullException.ThrowIfNull(tables);
        var name = (groupName ?? "").Trim();
        var regions = regionIds as HashSet<long> ?? regionIds.ToHashSet();
        int elemBefore = tables.Elements.Count;
        tables.Elements.RemoveAll(e =>
            (!string.IsNullOrEmpty(name) && (e.MeshGroup ?? "") == name)
            || (e.RegionId is long rid && regions.Contains(rid)));
        int elemsRemoved = elemBefore - tables.Elements.Count;

        var used = new HashSet<int>();
        foreach (var e in tables.Elements)
        {
            used.Add(e.N1);
            used.Add(e.N2);
            used.Add(e.N3);
            if (e.N4 is int n4) used.Add(n4);
        }
        tables.EdgeSegs.RemoveAll(s => !used.Contains(s.N1) || !used.Contains(s.N2));
        int nodesBefore = tables.Nodes.Count;
        tables.Nodes.RemoveAll(n => !used.Contains(n.Id));
        return (elemsRemoved, nodesBefore - tables.Nodes.Count);
    }
}
