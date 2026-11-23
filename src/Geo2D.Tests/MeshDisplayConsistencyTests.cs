using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>Undo 后网格与几何脱节时，视口/树显示层应隐藏陈旧网格（mesh 表仍不进 Undo）。</summary>
public class MeshDisplayConsistencyTests
{
    static ProjectData ProjWithRegion(long id)
    {
        var p = new ProjectData();
        p.Regions.Add(new RegionModel { Id = id, Name = "r" + id });
        return p;
    }

    static MeshGeometryData MeshBoundTo(params long[] regionIds)
    {
        var m = new MeshGeometryData();
        m.Nodes[1] = (0, 0, 0);
        m.Nodes[2] = (1, 0, 0);
        m.Nodes[3] = (0, 1, 0);
        m.Elements.Add((1, 2, 3, null));
        m.ElementEntities.Add(10);
        for (int i = 0; i < regionIds.Length; i++)
            m.SurfaceRegion[10 + i] = regionIds[i];
        return m;
    }

    [Fact]
    public void Matches_When_Null_Mesh_Or_Empty_SurfaceRegion()
    {
        var p = ProjWithRegion(7);
        Assert.True(MeshDisplayConsistency.MatchesGeometry(p, null));
        var bare = new MeshGeometryData();
        bare.Nodes[1] = (0, 0, 0);
        bare.Elements.Add((1, 1, 1, null));
        Assert.True(MeshDisplayConsistency.MatchesGeometry(p, bare));
        Assert.Same(bare, MeshDisplayConsistency.ForDisplay(p, bare));
    }

    [Fact]
    public void Matches_When_All_SurfaceRegion_Ids_Present()
    {
        var p = ProjWithRegion(7);
        p.Regions.Add(new RegionModel { Id = 8, Name = "r8" });
        var mesh = MeshBoundTo(7, 8);
        Assert.True(MeshDisplayConsistency.MatchesGeometry(p, mesh));
        Assert.Same(mesh, MeshDisplayConsistency.ForDisplay(p, mesh));
    }

    [Fact]
    public void ForDisplay_Null_When_Orphan_Region_After_Geometry_Undo()
    {
        var p = ProjWithRegion(1);
        var mesh = MeshBoundTo(7);
        Assert.False(MeshDisplayConsistency.MatchesGeometry(p, mesh));
        Assert.Null(MeshDisplayConsistency.ForDisplay(p, mesh));
        Assert.Equal(3, mesh.NodeCount);
        Assert.Equal(7, mesh.SurfaceRegion[10]);
    }

    [Fact]
    public void ForDisplay_Returns_Mesh_Again_When_Region_Restored()
    {
        var mesh = MeshBoundTo(7);
        Assert.Null(MeshDisplayConsistency.ForDisplay(ProjWithRegion(1), mesh));
        Assert.Same(mesh, MeshDisplayConsistency.ForDisplay(ProjWithRegion(7), mesh));
    }

    [Fact]
    public void SceneBuilder_Skips_Mesh_Lines_When_Gated()
    {
        var p = ProjWithRegion(1);
        var mesh = MeshBoundTo(99);
        var display = MeshDisplayConsistency.ForDisplay(p, mesh);
        Assert.Null(display);
        var scene = new SceneBuilder().Build(p, display);
        Assert.Empty(scene.MeshLines);
    }

    [Fact]
    public void SceneBuilder_Draws_Mesh_When_Consistent()
    {
        var p = ProjWithRegion(7);
        var mesh = MeshBoundTo(7);
        mesh.Edges.Add((1, 2));
        mesh.Edges.Add((2, 3));
        mesh.Edges.Add((3, 1));
        var scene = new SceneBuilder().Build(p, MeshDisplayConsistency.ForDisplay(p, mesh));
        Assert.True(scene.MeshLines.Count > 0);
    }
}