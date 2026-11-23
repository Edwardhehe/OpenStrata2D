namespace Geo2D.App.Models;

/// <summary>2D mesh in XY plane (Z=0).</summary>
public sealed class MeshGeometryData
{
    public Dictionary<int, (double X, double Y, double Z)> Nodes { get; } = new();
    public List<(int A, int B, int C, int? D)> Elements { get; } = new();
    public List<(int A, int B)> Edges { get; } = new();
    /// <summary>与 Elements 平行：单元所在 Gmsh 面实体 tag（MSH4；MSH2 为物理号）。</summary>
    public List<int> ElementEntities { get; } = new();
    /// <summary>面实体 tag → 区域 ID（来自 mesh/entity_map.json）。</summary>
    public Dictionary<int, long> SurfaceRegion { get; } = new();
    public string? SourcePath { get; set; }
    public int NodeCount => Nodes.Count;
    public int ElementCount => Elements.Count;
    public int EdgeCount => Edges.Count;
}
