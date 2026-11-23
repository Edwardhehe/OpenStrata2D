using System.Globalization;
using System.Text.Json;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 把当前分析工况的激活组应用到求解。
/// 施工阶段、未选工况、或求解类型与分析窗不一致时不裁剪。不改传入的工程。
/// </summary>
public static class AnalysisSolveFilter
{
    /// <summary>
    /// 返回求解应使用的工程与网格。无过滤时返回原引用。
    /// 激活网格组里既没有单元也没有构件时抛错。
    /// </summary>
    public static (ProjectData Project, MeshTablesData Mesh) Apply(
        ProjectData project,
        MeshTablesData mesh,
        Action<string>? log = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        var scope = AnalysisCaseService.Scope(project);
        if (scope.MeshRegionIds == null
            && scope.StructMembers == null
            && scope.Constraints == null
            && scope.SeepageBcs == null
            && scope.Loads == null)
            return (project, mesh);

        var copy = project.ShallowCopy();
        if (scope.StructMembers != null) copy.StructMembers = scope.StructMembers.ToList();
        if (scope.Constraints != null) copy.Constraints = scope.Constraints.ToList();
        if (scope.SeepageBcs != null) copy.SeepageBcs = scope.SeepageBcs.ToList();
        if (scope.Loads != null) copy.Loads = scope.Loads.ToList();

        var meshOut = mesh;
        if (scope.MeshRegionIds != null)
        {
            var ids = scope.MeshRegionIds.ToHashSet();
            var elements = mesh.Elements.Where(e => e.RegionId is long rid && ids.Contains(rid)).ToList();
            var nodeIds = new HashSet<int>();
            foreach (var e in elements)
            {
                nodeIds.Add(e.N1);
                nodeIds.Add(e.N2);
                nodeIds.Add(e.N3);
                if (e.N4 is int n4) nodeIds.Add(n4);
            }
            var members = scope.StructMembers ?? project.StructMembers;
            foreach (var m in members)
                AddMemberNodes(project, m, nodeIds);

            var structsLeft = members.Count;
            if (elements.Count == 0 && structsLeft == 0)
            {
                var name = scope.Case?.Name ?? "";
                throw new InvalidOperationException(
                    $"分析工况「{name}」的激活网格组里没有单元，无法求解。");
            }

            meshOut = new MeshTablesData
            {
                Nodes = mesh.Nodes.Where(n => nodeIds.Contains(n.Id)).ToList(),
                Elements = elements,
                EdgeSegs = mesh.EdgeSegs.Where(s => nodeIds.Contains(s.N1) && nodeIds.Contains(s.N2)).ToList()
            };
        }

        var name2 = scope.Case?.Name ?? "";
        log?.Invoke(string.Create(CultureInfo.InvariantCulture,
            $"[case] 分析工况「{name2}」按激活组计算：单元 {meshOut.Elements.Count}/{mesh.Elements.Count}"));
        return (copy, meshOut);
    }

    /// <summary>保留激活构件在网格映射里的节点，避免构件节点被随土体单元一起丢掉。</summary>
    static void AddMemberNodes(ProjectData project, StructMember member, HashSet<int> nodeIds)
    {
        foreach (var eid in StructService.Edges(member.EdgesJson).Concat(StructService.Edges(member.BondEdgesJson)))
        {
            var mm = project.MeshMap.FirstOrDefault(x => x.Dim == 1 && x.GeoId == eid);
            if (mm == null || string.IsNullOrWhiteSpace(mm.NodeIdsJson)) continue;
            try
            {
                foreach (var n in JsonSerializer.Deserialize<List<int>>(mm.NodeIdsJson) ?? new List<int>())
                    nodeIds.Add(n);
            }
            catch (JsonException)
            {
                /* 映射损坏时跳过，求解器会按自己的规则报错 */
            }
        }
    }
}
