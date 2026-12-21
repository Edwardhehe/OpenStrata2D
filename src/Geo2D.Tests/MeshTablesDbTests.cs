using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Geo2D.Tests;

/// <summary>网格三表 DDL + 读写 API（不进 Undo）；含旧库迁移。</summary>
public class MeshTablesDbTests
{
    [Fact]
    public void CreateNew_Has_MeshTables_And_GeoMeshMap()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_meshddl_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            AssertTablesExist(p.DbPath, "geo_mesh_map", "mesh_nodes", "mesh_elements", "mesh_edge_segs");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void RoundTrip_Nodes_Elements_EdgeSegs_And_MeshMap()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_meshrt_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);

            var mesh = new MeshTablesData
            {
                Nodes =
                {
                    new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                    new MeshNodeRow { Id = 2, X = 2, Y = 0 },
                    new MeshNodeRow { Id = 3, X = 2, Y = 1 },
                    new MeshNodeRow { Id = 4, X = 0, Y = 1 },
                },
                Elements =
                {
                    new MeshElementRow
                    {
                        Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4,
                        EntityTag = 42, RegionId = 7, MeshGroup = "soil"
                    },
                    new MeshElementRow
                    {
                        Id = 2, ElemType = "tri", N1 = 1, N2 = 2, N3 = 3, N4 = null,
                        EntityTag = 43, RegionId = 8, MeshGroup = null
                    },
                },
                EdgeSegs =
                {
                    new MeshEdgeSegRow { Id = 1, N1 = 1, N2 = 2, GeoEdgeId = 10, Seq = 0 },
                    new MeshEdgeSegRow { Id = 2, N1 = 2, N2 = 3, GeoEdgeId = 11, Seq = 0 },
                    new MeshEdgeSegRow { Id = 3, N1 = 1, N2 = 3 }, // 内部边，无几何边
                }
            };
            db.SaveMeshTables(p.DbPath, mesh);

            p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = 10, NodeCount = 2, NodeIdsJson = "[1,2]" });
            p.MeshMap.Add(new GeoMeshMap { Dim = 2, GeoId = 7, NodeCount = 4, NodeIdsJson = "[1,2,3,4]" });
            db.SaveMeshMap(p);

            var loaded = db.LoadMeshTables(p.DbPath);
            Assert.Equal(4, loaded.Nodes.Count);
            Assert.Equal((0.0, 0.0), (loaded.Nodes[0].X, loaded.Nodes[0].Y));
            Assert.Equal(2, loaded.Elements.Count);
            var quad = loaded.Elements[0];
            Assert.Equal("quad", quad.ElemType);
            Assert.Equal(4, quad.N4);
            Assert.Equal(42, quad.EntityTag);
            Assert.Equal(7, quad.RegionId);
            Assert.Equal("soil", quad.MeshGroup);
            var tri = loaded.Elements[1];
            Assert.Equal("tri", tri.ElemType);
            Assert.Null(tri.N4);
            Assert.Null(tri.MeshGroup);
            Assert.Equal(3, loaded.EdgeSegs.Count);
            Assert.Equal(10, loaded.EdgeSegs[0].GeoEdgeId);
            Assert.Equal(0, loaded.EdgeSegs[0].Seq);
            Assert.Null(loaded.EdgeSegs[2].GeoEdgeId);

            var proj = db.Load(p.DbPath);
            Assert.Equal(2, proj.MeshMap.Count);
            Assert.Contains(proj.MeshMap, m => m.Dim == 1 && m.GeoId == 10 && m.NodeCount == 2);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void OldDb_Without_MeshTables_Migrates_On_Open()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_meshmig_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            // 模拟升级前旧库：有工程表，但缺 geo_mesh_map 与网格三表
            using (var conn = new SqliteConnection($"Data Source={p.DbPath}"))
            {
                conn.Open();
                foreach (var tname in new[] { "mesh_edge_segs", "mesh_elements", "mesh_nodes", "geo_mesh_map" })
                {
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = $"DROP TABLE IF EXISTS {tname}";
                    cmd.ExecuteNonQuery();
                }
            }
            Assert.False(TableExists(p.DbPath, "mesh_nodes"));
            Assert.False(TableExists(p.DbPath, "geo_mesh_map"));

            _ = db.Load(p.DbPath); // GeoSql + MeshTablesSql 补表
            AssertTablesExist(p.DbPath, "geo_mesh_map", "mesh_nodes", "mesh_elements", "mesh_edge_segs");

            db.SaveMeshTables(p.DbPath, new MeshTablesData
            {
                Nodes = { new MeshNodeRow { Id = 9, X = 1.5, Y = -2.5 } }
            });
            var m = db.LoadMeshTables(p.DbPath);
            Assert.Single(m.Nodes);
            Assert.Equal(9, m.Nodes[0].Id);
            Assert.Equal(1.5, m.Nodes[0].X);
            Assert.Equal(-2.5, m.Nodes[0].Y);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void FromMeshGeometry_Maps_Reader_Fields()
    {
        var mesh = new MeshGeometryData();
        mesh.Nodes[1] = (0, 0, 0);
        mesh.Nodes[2] = (1, 0, 0);
        mesh.Nodes[3] = (0, 1, 0);
        mesh.Elements.Add((1, 2, 3, null));
        mesh.ElementEntities.Add(5);
        mesh.SurfaceRegion[5] = 100;
        mesh.Edges.Add((1, 2));
        mesh.Edges.Add((2, 3));
        mesh.Edges.Add((3, 1));

        var groups = new Dictionary<long, string?> { [100] = "clay" };
        var rows = ProjectDbService.FromMeshGeometry(mesh, groups);
        Assert.Equal(3, rows.Nodes.Count);
        var el = Assert.Single(rows.Elements);
        Assert.Equal("tri", el.ElemType);
        Assert.Equal(5, el.EntityTag);
        Assert.Equal(100, el.RegionId);
        Assert.Equal("clay", el.MeshGroup);
        Assert.Equal(3, rows.EdgeSegs.Count);
    }

    [Fact]
    public void ClearMeshTables_Keeps_GeoMeshMap()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_meshclr_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            db.SaveMeshTables(p.DbPath, new MeshTablesData
            {
                Nodes = { new MeshNodeRow { Id = 1, X = 0, Y = 0 } },
                Elements = { new MeshElementRow { Id = 1, ElemType = "tri", N1 = 1, N2 = 1, N3 = 1 } },
                EdgeSegs = { new MeshEdgeSegRow { Id = 1, N1 = 1, N2 = 1 } }
            });
            p.MeshMap.Add(new GeoMeshMap { Dim = 0, GeoId = 1, NodeCount = 1, NodeIdsJson = "[1]" });
            db.SaveMeshMap(p);

            db.ClearMeshTables(p.DbPath);
            var empty = db.LoadMeshTables(p.DbPath);
            Assert.Empty(empty.Nodes);
            Assert.Empty(empty.Elements);
            Assert.Empty(empty.EdgeSegs);
            var proj = db.Load(p.DbPath);
            Assert.Single(proj.MeshMap);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }


    [Fact]
    public void AssignEdgeSegGeoIds_Fills_When_Mapped_Else_Null()
    {
        var data = new MeshTablesData
        {
            EdgeSegs =
            {
                new MeshEdgeSegRow { Id = 1, N1 = 1, N2 = 2 },
                new MeshEdgeSegRow { Id = 2, N1 = 2, N2 = 3 },
                new MeshEdgeSegRow { Id = 3, N1 = 1, N2 = 3 }, // 内部对角，无几何边
            }
        };
        var geoEdges = new Dictionary<long, IReadOnlyList<int>>
        {
            [10] = new List<int> { 1, 2 },
            [11] = new List<int> { 3, 2 }, // 反向也应匹配
        };
        ProjectDbService.AssignEdgeSegGeoIds(data, geoEdges);
        Assert.Equal(10, data.EdgeSegs[0].GeoEdgeId);
        Assert.Equal(0, data.EdgeSegs[0].Seq);
        Assert.Equal(11, data.EdgeSegs[1].GeoEdgeId);
        Assert.Equal(0, data.EdgeSegs[1].Seq);
        Assert.Equal((3, 2), (data.EdgeSegs[1].N1, data.EdgeSegs[1].N2));
        Assert.Null(data.EdgeSegs[2].GeoEdgeId);
        Assert.Null(data.EdgeSegs[2].Seq);
    }

    [Fact]
    public void ImportMeshAfterMeshing_Writes_ThreeTables_And_MeshMap()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_meshimp_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            p.Regions.Add(new RegionModel { Id = 7, MeshGroup = "soil" });

            var mesh = new MeshGeometryData();
            mesh.Nodes[1] = (0, 0, 0);
            mesh.Nodes[2] = (2, 0, 0);
            mesh.Nodes[3] = (2, 1, 0);
            mesh.Nodes[4] = (0, 1, 0);
            mesh.Elements.Add((1, 2, 3, 4));
            mesh.ElementEntities.Add(42);
            mesh.SurfaceRegion[42] = 7;
            mesh.Edges.Add((1, 2));
            mesh.Edges.Add((2, 3));
            mesh.Edges.Add((3, 4));
            mesh.Edges.Add((4, 1));
            mesh.Edges.Add((1, 3)); // 内部边

            var msh = Path.Combine(dir, "mesh.msh");
            File.WriteAllText(msh, "$MeshFormat\n2.2 0 8\n$EndMeshFormat\n"); // 占位；走 preloaded
            File.WriteAllText(Path.Combine(dir, "entity_map.json"),
                """
                {
                  "points": { "1": [1], "2": [2] },
                  "edges": { "10": [1, 2], "11": [2, 3] },
                  "regions": { "7": [1, 2, 3, 4] },
                  "surface_region": { "42": 7 }
                }
                """);

            var summary = db.ImportMeshAfterMeshing(p, msh, mesh);
            Assert.NotNull(summary);
            Assert.Equal(4, summary.Value.Nodes);
            Assert.Equal(1, summary.Value.Elements);
            Assert.Equal(5, summary.Value.EdgeSegs);
            // points2 + edges2 + region1 + group(dim3)1
            Assert.Equal(6, summary.Value.MeshMapRows);
            Assert.Equal(6, p.MeshMap.Count);

            var tables = db.LoadMeshTables(p.DbPath);
            Assert.Equal(4, tables.Nodes.Count);
            Assert.Equal((0.0, 0.0), (tables.Nodes[0].X, tables.Nodes[0].Y));
            var el = Assert.Single(tables.Elements);
            Assert.Equal("quad", el.ElemType);
            Assert.Equal(42, el.EntityTag);
            Assert.Equal(7, el.RegionId);
            Assert.Equal("soil", el.MeshGroup);
            Assert.Equal(5, tables.EdgeSegs.Count);
            Assert.Equal(10, tables.EdgeSegs[0].GeoEdgeId);
            Assert.Equal(0, tables.EdgeSegs[0].Seq);
            Assert.Equal(11, tables.EdgeSegs[1].GeoEdgeId);
            Assert.Null(tables.EdgeSegs[4].GeoEdgeId); // 内部边

            var proj = db.Load(p.DbPath);
            Assert.Contains(proj.MeshMap, m => m.Dim == 0 && m.GeoId == 1);
            Assert.Contains(proj.MeshMap, m => m.Dim == 1 && m.GeoId == 10 && m.NodeCount == 2);
            Assert.Contains(proj.MeshMap, m => m.Dim == 2 && m.GeoId == 7 && m.NodeCount == 4);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ImportMeshAfterMeshing_Without_EntityMap_Still_Writes_MeshTables()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_meshnomap_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            var mesh = new MeshGeometryData();
            mesh.Nodes[1] = (0, 0, 0);
            mesh.Nodes[2] = (1, 0, 0);
            mesh.Nodes[3] = (0, 1, 0);
            mesh.Elements.Add((1, 2, 3, null));
            mesh.Edges.Add((1, 2));

            var msh = Path.Combine(dir, "only.msh");
            File.WriteAllText(msh, "placeholder");
            p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = 77, NodeCount = 2, NodeIdsJson = "[100,101]" });
            db.SaveMeshMap(p);

            var summary = db.ImportMeshAfterMeshing(p, msh, mesh);
            Assert.NotNull(summary);
            Assert.Equal(3, summary.Value.Nodes);
            Assert.Equal(1, summary.Value.Elements);
            Assert.Equal(1, summary.Value.EdgeSegs);
            Assert.Equal(0, summary.Value.MeshMapRows);
            Assert.Empty(p.MeshMap);

            var tables = db.LoadMeshTables(p.DbPath);
            Assert.Equal(3, tables.Nodes.Count);
            Assert.Single(tables.Elements);
            Assert.Single(tables.EdgeSegs);
            Assert.Null(tables.EdgeSegs[0].GeoEdgeId);
            Assert.Empty(db.Load(p.DbPath).MeshMap);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Theory]
    [InlineData("sql")]
    [InlineData("element")]
    [InlineData("coordinate")]
    [InlineData("map")]
    [InlineData("empty")]
    public void FailedImportPreservesMeshAndMapInMemoryAndOnDisk(string failure)
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_atomicmesh_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            var msh = Path.Combine(dir, "model.msh");
            var map = Path.Combine(dir, "entity_map.json");
            File.WriteAllText(msh, "preloaded");
            File.WriteAllText(map, """{"edges":{"7":[1,2]}}""");
            var mesh = new MeshGeometryData
            {
                Nodes = { [1] = (0, 0, 0), [2] = (1, 0, 0), [3] = (0, 1, 0) },
                Elements = { (1, 2, 3, null) },
                Edges = { (1, 2) }
            };
            db.ImportMeshAfterMeshing(p, msh, mesh);
            File.WriteAllText(map, """{"edges":{"9":[1,2]}}""");
            mesh.Nodes[1] = (-1, 0, 0);
            switch (failure)
            {
                case "sql":
                    using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = p.DbPath, Pooling = false }.ToString()))
                    {
                        conn.Open();
                        using var cmd = conn.CreateCommand();
                        cmd.CommandText = "CREATE TRIGGER refuse BEFORE INSERT ON mesh_elements BEGIN SELECT RAISE(ABORT, 'test failure'); END";
                        cmd.ExecuteNonQuery();
                    }
                    break;
                case "element": mesh.Elements[0] = (1, 2, 99, null); break;
                case "coordinate": mesh.Nodes[1] = (double.NaN, 0, 0); break;
                case "map": File.WriteAllText(map, """{"edges":{"9":[1,99]}}"""); break;
                case "empty": mesh.Elements.Clear(); break;
            }
            if (failure == "sql")
                Assert.Throws<SqliteException>(() => db.ImportMeshAfterMeshing(p, msh, mesh));
            else
                Assert.Throws<InvalidDataException>(() => db.ImportMeshAfterMeshing(p, msh, mesh));
            Assert.Equal(7, Assert.Single(p.MeshMap).GeoId);
            Assert.Equal(7, Assert.Single(db.Load(p.DbPath).MeshMap).GeoId);
            var previous = db.LoadMeshTables(p.DbPath);
            Assert.Equal(0, previous.Nodes.Single(n => n.Id == 1).X);
            Assert.Equal(7, Assert.Single(previous.EdgeSegs).GeoEdgeId);
            Assert.Equal(3, Assert.Single(previous.Elements).N3);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    private static void AssertTablesExist(string dbPath, params string[] tables)
    {
        foreach (var t in tables)
            Assert.True(TableExists(dbPath, t), $"missing table {t}");
    }

    private static bool TableExists(string dbPath, string table)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$n";
        cmd.Parameters.AddWithValue("$n", table);
        return cmd.ExecuteScalar() != null;
    }


    [Fact]
    public void RemoveGroupFromTables_PrunesElementsAndOrphans()
    {
        var tables = new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 1, Y = 0 },
                new MeshNodeRow { Id = 3, X = 0, Y = 1 },
                new MeshNodeRow { Id = 4, X = 2, Y = 0 },
                new MeshNodeRow { Id = 5, X = 3, Y = 0 },
                new MeshNodeRow { Id = 6, X = 2, Y = 1 },
            },
            Elements =
            {
                new MeshElementRow { Id = 1, ElemType = "tri", N1 = 1, N2 = 2, N3 = 3, RegionId = 7, MeshGroup = "土体" },
                new MeshElementRow { Id = 2, ElemType = "tri", N1 = 4, N2 = 5, N3 = 6, RegionId = 8, MeshGroup = "岩体" },
            },
            EdgeSegs =
            {
                new MeshEdgeSegRow { Id = 1, N1 = 1, N2 = 2, GeoEdgeId = 1 },
                new MeshEdgeSegRow { Id = 2, N1 = 4, N2 = 5, GeoEdgeId = 2 },
            }
        };
        var (elems, nodes) = MeshTableGeometry.RemoveGroupFromTables(tables, "土体", new long[] { 7 });
        Assert.Equal(1, elems);
        Assert.Equal(3, nodes);
        Assert.Single(tables.Elements);
        Assert.Equal("岩体", tables.Elements[0].MeshGroup);
        Assert.Equal(3, tables.Nodes.Count);
        Assert.Single(tables.EdgeSegs);
        Assert.Equal(4, tables.EdgeSegs[0].N1);
    }

}
