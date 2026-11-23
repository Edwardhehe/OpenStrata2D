using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 网格显示与当前几何对齐：mesh_* / MeshMap 不进 Undo，
/// Undo 回滚几何后 SurfaceRegion 可能指向已不存在的面 → 视口变灰但树仍显示网格。
/// 显示层在不一致时按「无网格」处理（不改 DB / 不丢内存 _mesh，Redo 恢复几何后可再显示）。
/// </summary>
public static class MeshDisplayConsistency
{
    /// <summary>内存网格的 SurfaceRegion 是否都能在当前 Regions 中找到。</summary>
    public static bool MatchesGeometry(ProjectData? project, MeshGeometryData? mesh)
    {
        if (mesh == null) return true;
        if (project == null) return false;
        if (mesh.SurfaceRegion.Count == 0) return true;
        var ids = new HashSet<long>();
        foreach (var r in project.Regions) ids.Add(r.Id);
        foreach (var rid in mesh.SurfaceRegion.Values)
            if (!ids.Contains(rid)) return false;
        return true;
    }

    /// <summary>供视口 SceneBuilder / 工程树使用的网格；不一致时返回 null。</summary>
    public static MeshGeometryData? ForDisplay(ProjectData? project, MeshGeometryData? mesh)
        => MatchesGeometry(project, mesh) ? mesh : null;
}