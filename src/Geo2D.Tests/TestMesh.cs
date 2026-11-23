using Geo2D.App.Models;

namespace Geo2D.Tests;

/// <summary>单测用：给工程挂上最小有效 MeshMap，使 HasValidFeMesh / Open* CanExecute 为 true。</summary>
internal static class TestMesh
{
    public static void SeedMinimal(ProjectData p)
    {
        if (p.MeshMap.Any(m => m.NodeCount > 0)) return;
        p.MeshMap.Add(new GeoMeshMap
        {
            Dim = 2,
            GeoId = 1,
            NodeCount = 4,
            NodeIdsJson = "[1,2,3,4]",
        });
    }
}
