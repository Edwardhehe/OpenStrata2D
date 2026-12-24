using System.IO;
using Geo2D.App.Models;
using Microsoft.Data.Sqlite;

namespace Geo2D.App.Services;

public sealed class ProjectDbService
{
    private static readonly string SchemaSql = """
        PRAGMA foreign_keys = ON;

        CREATE TABLE IF NOT EXISTS meta (
            key   TEXT PRIMARY KEY NOT NULL,
            value TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS materials (
            id              INTEGER PRIMARY KEY AUTOINCREMENT,
            name            TEXT NOT NULL UNIQUE,
            type            TEXT NOT NULL DEFAULT 'ElasticIsotropic',
            E               REAL,
            nu              REAL,
            rho             REAL,
            c               REAL,
            phi             REAL,
            psi             REAL,
            element_family  TEXT NOT NULL DEFAULT 'quad',
            notes           TEXT
        );

        CREATE TABLE IF NOT EXISTS regions (
            id            INTEGER PRIMARY KEY AUTOINCREMENT,
            name          TEXT NOT NULL UNIQUE,
            material_id   INTEGER REFERENCES materials(id),
            geom_type     TEXT NOT NULL DEFAULT 'rectangle',
            x0            REAL,
            y0            REAL,
            width         REAL,
            height        REAL,
            polygon_json  TEXT,
            water_table_y REAL,
            notes         TEXT
        );

        CREATE TABLE IF NOT EXISTS boundaries (
            id     INTEGER PRIMARY KEY AUTOINCREMENT,
            name   TEXT NOT NULL UNIQUE,
            edge   TEXT NOT NULL,
            fix_ux INTEGER NOT NULL DEFAULT 0,
            fix_uy INTEGER NOT NULL DEFAULT 0,
            notes  TEXT
        );

        CREATE TABLE IF NOT EXISTS loads (
            id        INTEGER PRIMARY KEY AUTOINCREMENT,
            name      TEXT NOT NULL UNIQUE,
            type      TEXT NOT NULL DEFAULT 'gravity',
            gx        REAL DEFAULT 0.0,
            gy        REAL DEFAULT -9.81,
            magnitude REAL,
            region_id INTEGER REFERENCES regions(id),
            notes     TEXT
        );

        CREATE TABLE IF NOT EXISTS mesh_settings (
            id           INTEGER PRIMARY KEY AUTOINCREMENT,
            name         TEXT NOT NULL UNIQUE DEFAULT 'default',
            engine       TEXT NOT NULL DEFAULT 'auto',
            lc           REAL NOT NULL DEFAULT 1.0,
            nx           INTEGER,
            ny           INTEGER,
            element_type TEXT NOT NULL DEFAULT 'quad',
            notes        TEXT
        );

        CREATE TABLE IF NOT EXISTS mesh_refinements (
            id     INTEGER PRIMARY KEY AUTOINCREMENT,
            target TEXT NOT NULL DEFAULT 'edge',
            name   TEXT NOT NULL,
            lc     REAL NOT NULL
        );

        CREATE TABLE IF NOT EXISTS stages (
            id          INTEGER PRIMARY KEY AUTOINCREMENT,
            name        TEXT,
            seq         INTEGER,
            description TEXT
        );

        CREATE TABLE IF NOT EXISTS seepage (
            id          INTEGER PRIMARY KEY AUTOINCREMENT,
            name        TEXT,
            description TEXT
        );

        CREATE TABLE IF NOT EXISTS strength_reduction (
            id          INTEGER PRIMARY KEY AUTOINCREMENT,
            name        TEXT,
            description TEXT
        );
        """;

    public ProjectData Load(string dbOrFolderPath)
    {
        var dbPath = ResolveDbPath(dbOrFolderPath);
        if (!File.Exists(dbPath))
            throw new FileNotFoundException("未找到 project.db", dbPath);

        var projectDir = Path.GetDirectoryName(dbPath)!;
        var data = new ProjectData
        {
            ProjectPath = projectDir,
            DbPath = dbPath
        };

        using var conn = Open(dbPath);
        using (var tx = conn.BeginTransaction())
        {
            EnsureGeo2DDatabase(conn, dbPath);
            Exec(conn, RefinementSql);
            Exec(conn, GeoSql);
            EnsureMeshTables(conn);
            EnsureStep2Schema(conn);
            tx.Commit();
        }
        data.Meta = ReadMeta(conn);
        data.Materials = ReadMaterials(conn);
        data.Regions = ReadRegions(conn);
        data.Boundaries = ReadBoundaries(conn);
        data.Loads = ReadLoads(conn);
        data.MeshSettings = ReadMeshSettings(conn);
        data.Refinements = ReadRefinements(conn);
        ReadGeometry(conn, data);
        ReadStep2(conn, data);
        return data;
    }

    public ProjectData CreateNew(string folderPath)
    {
        Directory.CreateDirectory(folderPath);
        foreach (var sub in new[] { "mesh", "scripts", "results", "schema" })
            Directory.CreateDirectory(Path.Combine(folderPath, sub));

        var dbPath = Path.Combine(folderPath, "project.db");
        if (File.Exists(dbPath))
            File.Delete(dbPath);

        using (var conn = Open(dbPath))
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = SchemaSql;
            cmd.ExecuteNonQuery();

            Exec(conn, "INSERT INTO meta(key,value) VALUES('version','0.1.0-phase1')");
            Exec(conn, "INSERT INTO meta(key,value) VALUES('units','SI')");
            Exec(conn, "INSERT INTO meta(key,value) VALUES('g','9.81')");
            Exec(conn, "INSERT INTO meta(key,value) VALUES('description','OpenStrata2D new project')");
            Exec(conn, "INSERT INTO mesh_settings(name,engine,lc,element_type) VALUES('default','auto',1.0,'quad')");
        }

        return Load(dbPath);
    }

    public void Save(ProjectData data)
    {
        if (string.IsNullOrWhiteSpace(data.DbPath))
            throw new InvalidOperationException("当前没有打开的工程。");

        TryBackup(data.DbPath);
        using var conn = Open(data.DbPath);
        using var tx = conn.BeginTransaction();
        EnsureGeo2DDatabase(conn, data.DbPath);
        EnsureStep2Schema(conn);

        Exec(conn, "DELETE FROM loads");
        Exec(conn, "DELETE FROM regions");
        Exec(conn, "DELETE FROM boundaries");
        Exec(conn, "DELETE FROM materials");
        Exec(conn, "DELETE FROM mesh_settings");
        Exec(conn, "DELETE FROM meta");
        Exec(conn, RefinementSql);
        Exec(conn, "DELETE FROM mesh_refinements");
        foreach (var rf in data.Refinements)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO mesh_refinements(id,target,name,lc) VALUES($id,$t,$n,$lc)";
            cmd.Parameters.AddWithValue("$id", rf.Id);
            cmd.Parameters.AddWithValue("$t", rf.Target);
            cmd.Parameters.AddWithValue("$n", rf.Name);
            cmd.Parameters.AddWithValue("$lc", rf.Lc);
            cmd.ExecuteNonQuery();
        }

        foreach (var m in data.Meta)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO meta(key,value) VALUES($k,$v)";
            cmd.Parameters.AddWithValue("$k", m.Key);
            cmd.Parameters.AddWithValue("$v", m.Value);
            cmd.ExecuteNonQuery();
        }

        foreach (var m in data.Materials)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO materials(id,name,type,E,nu,rho,c,phi,psi,element_family,notes)
                VALUES($id,$name,$type,$E,$nu,$rho,$c,$phi,$psi,$ef,$notes)
                """;
            cmd.Parameters.AddWithValue("$id", m.Id);
            cmd.Parameters.AddWithValue("$name", m.Name);
            cmd.Parameters.AddWithValue("$type", m.Type);
            AddNullable(cmd, "$E", m.E);
            AddNullable(cmd, "$nu", m.Nu);
            AddNullable(cmd, "$rho", m.Rho);
            AddNullable(cmd, "$c", m.C);
            AddNullable(cmd, "$phi", m.Phi);
            AddNullable(cmd, "$psi", m.Psi);
            cmd.Parameters.AddWithValue("$ef", m.ElementFamily);
            AddNullable(cmd, "$notes", m.Notes);
            cmd.ExecuteNonQuery();
        }

        foreach (var r in data.Regions)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO regions(id,name,material_id,geom_type,x0,y0,width,height,polygon_json,water_table_y,notes)
                VALUES($id,$name,$mid,$gt,$x0,$y0,$w,$h,$pj,$wt,$notes)
                """;
            cmd.Parameters.AddWithValue("$id", r.Id);
            cmd.Parameters.AddWithValue("$name", r.Name);
            AddNullable(cmd, "$mid", r.MaterialId);
            cmd.Parameters.AddWithValue("$gt", r.GeomType);
            AddNullable(cmd, "$x0", r.X0);
            AddNullable(cmd, "$y0", r.Y0);
            AddNullable(cmd, "$w", r.Width);
            AddNullable(cmd, "$h", r.Height);
            AddNullable(cmd, "$pj", r.PolygonJson);
            AddNullable(cmd, "$wt", r.WaterTableY);
            AddNullable(cmd, "$notes", r.Notes);
            cmd.ExecuteNonQuery();
        }

        foreach (var b in data.Boundaries)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO boundaries(id,name,edge,fix_ux,fix_uy,notes)
                VALUES($id,$name,$edge,$ux,$uy,$notes)
                """;
            cmd.Parameters.AddWithValue("$id", b.Id);
            cmd.Parameters.AddWithValue("$name", b.Name);
            cmd.Parameters.AddWithValue("$edge", b.Edge);
            cmd.Parameters.AddWithValue("$ux", b.FixUx);
            cmd.Parameters.AddWithValue("$uy", b.FixUy);
            AddNullable(cmd, "$notes", b.Notes);
            cmd.ExecuteNonQuery();
        }

        foreach (var l in data.Loads)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO loads(id,name,type,gx,gy,magnitude,region_id,notes)
                VALUES($id,$name,$type,$gx,$gy,$mag,$rid,$notes)
                """;
            cmd.Parameters.AddWithValue("$id", l.Id);
            cmd.Parameters.AddWithValue("$name", l.Name);
            cmd.Parameters.AddWithValue("$type", l.Type);
            AddNullable(cmd, "$gx", l.Gx);
            AddNullable(cmd, "$gy", l.Gy);
            AddNullable(cmd, "$mag", l.Magnitude);
            AddNullable(cmd, "$rid", l.RegionId);
            AddNullable(cmd, "$notes", l.Notes);
            cmd.ExecuteNonQuery();
        }

        foreach (var m in data.MeshSettings)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO mesh_settings(id,name,engine,lc,nx,ny,element_type,notes)
                VALUES($id,$name,$engine,$lc,$nx,$ny,$et,$notes)
                """;
            cmd.Parameters.AddWithValue("$id", m.Id);
            cmd.Parameters.AddWithValue("$name", m.Name);
            cmd.Parameters.AddWithValue("$engine", m.Engine);
            cmd.Parameters.AddWithValue("$lc", m.Lc);
            AddNullable(cmd, "$nx", m.Nx);
            AddNullable(cmd, "$ny", m.Ny);
            cmd.Parameters.AddWithValue("$et", m.ElementType);
            AddNullable(cmd, "$notes", m.Notes);
            cmd.ExecuteNonQuery();
        }

        SaveStep2(conn, data);
        SaveGeometry(conn, data);
        tx.Commit();
    }

    /// <summary>几何内核表（第 1 步新增；旧工程打开时自动建表并由 GeometryService 迁移）。</summary>
    private const string GeoSql = """
        CREATE TABLE IF NOT EXISTS geo_points (
            id   INTEGER PRIMARY KEY,
            x    REAL NOT NULL,
            y    REAL NOT NULL,
            name TEXT
        );
        CREATE TABLE IF NOT EXISTS geo_edges (
            id        INTEGER PRIMARY KEY,
            kind      TEXT NOT NULL DEFAULT 'line',   -- line | arc | spline(预留)
            start_id  INTEGER NOT NULL,
            end_id    INTEGER NOT NULL,
            cx        REAL,                           -- arc 圆心
            cy        REAL,
            data_json TEXT,                           -- spline 控制点等
            name      TEXT,
            source    TEXT,                           -- region | draw | dxf | edit（线来源）
            layer     TEXT
        );
        CREATE TABLE IF NOT EXISTS geo_loops (
            id         INTEGER PRIMARY KEY,
            region_id  INTEGER NOT NULL,
            role       TEXT NOT NULL DEFAULT 'outer', -- outer | hole
            seq        INTEGER NOT NULL DEFAULT 0,
            edges_json TEXT NOT NULL                  -- 有向边 ID 序列，负号=反向
        );
        CREATE TABLE IF NOT EXISTS geo_embedded_lines (
            id         INTEGER PRIMARY KEY,
            edge_id    INTEGER NOT NULL,
            region_id  INTEGER,
            kind       TEXT NOT NULL DEFAULT 'beam',  -- beam | truss（预留）
            props_json TEXT
        );
        CREATE TABLE IF NOT EXISTS struct_templates (
            id INTEGER PRIMARY KEY, name TEXT NOT NULL, type TEXT NOT NULL,   -- pile | wall | strut | anchor | beam
            e REAL NOT NULL, d REAL, t REAL, a REAL, i REAL, spacing REAL NOT NULL DEFAULT 1,
            prestress REAL, element TEXT, k REAL, free_length REAL,
            section_id INTEGER, material_id INTEGER, iface TEXT, color_hex TEXT,
            contact_mu REAL, contact_kn REAL, contact_kt REAL, contact_mu0_init INTEGER
        );
        CREATE TABLE IF NOT EXISTS struct_sections (
            id INTEGER PRIMARY KEY,
            name TEXT NOT NULL,
            type TEXT NOT NULL,
            d REAL, t REAL, b REAL, h REAL,
            spacing REAL NOT NULL DEFAULT 1,
            a REAL NOT NULL DEFAULT 0,
            i REAL NOT NULL DEFAULT 0,
            per_meter INTEGER NOT NULL DEFAULT 0
        );
        CREATE TABLE IF NOT EXISTS face_props (
            id          INTEGER PRIMARY KEY,
            name        TEXT NOT NULL,
            material_id INTEGER
        );
        CREATE TABLE IF NOT EXISTS struct_members (
            id INTEGER PRIMARY KEY, name TEXT NOT NULL, template_id INTEGER NOT NULL, grp TEXT,
            edges_json TEXT NOT NULL DEFAULT '[]', bond_edges_json TEXT NOT NULL DEFAULT '[]', chain_json TEXT,
            fix_start TEXT NOT NULL DEFAULT 'free', fix_end TEXT NOT NULL DEFAULT 'free'
        );
        CREATE TABLE IF NOT EXISTS mesh_controls (
            kind         TEXT NOT NULL,               -- face（target_id=区域）| seed（target_id=几何边）
            target_id    INTEGER NOT NULL,
            lc           REAL,
            element_type TEXT,                        -- quad | tri | NULL=全局
            mesh_group   TEXT,
            seed_count   INTEGER,
            seed_size    REAL,
            seed_bias    REAL,
            PRIMARY KEY (kind, target_id)
        );
        CREATE TABLE IF NOT EXISTS geo_mesh_map (
            dim           INTEGER NOT NULL,           -- 0 点 / 1 边 / 2 区域
            geo_id        INTEGER NOT NULL,
            node_count    INTEGER NOT NULL,
            node_ids_json TEXT NOT NULL,
            PRIMARY KEY (dim, geo_id)
        );
        """;

    /// <summary>FE 网格表 DDL（mesh_nodes / mesh_elements / mesh_edge_segs）；与 geo_mesh_map 一并确保存在，不进 Undo。</summary>
    private const string MeshTablesSql = """
        CREATE TABLE IF NOT EXISTS mesh_nodes (
            id INTEGER PRIMARY KEY,
            x  REAL NOT NULL,
            y  REAL NOT NULL
        );
        CREATE TABLE IF NOT EXISTS mesh_elements (
            id         INTEGER PRIMARY KEY,
            elem_type  TEXT NOT NULL,
            n1         INTEGER NOT NULL,
            n2         INTEGER NOT NULL,
            n3         INTEGER NOT NULL,
            n4         INTEGER,
            entity_tag INTEGER,
            region_id  INTEGER,
            mesh_group TEXT
        );
        CREATE TABLE IF NOT EXISTS mesh_edge_segs (
            id          INTEGER PRIMARY KEY,
            n1          INTEGER NOT NULL,
            n2          INTEGER NOT NULL,
            geo_edge_id INTEGER,
            seq         INTEGER
        );
        """;

    private static void EnsureMeshTables(SqliteConnection conn)
    {
        Exec(conn, MeshTablesSql);
    }

    private static void ReadGeometry(SqliteConnection conn, ProjectData d)
    {
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "SELECT id,x,y,name FROM geo_points ORDER BY id";
            using var r = c.ExecuteReader();
            while (r.Read()) d.Points.Add(new GeoPoint { Id = r.GetInt64(0), X = r.GetDouble(1), Y = r.GetDouble(2), Name = GetNullString(r, 3) });
        }
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "SELECT id,kind,start_id,end_id,cx,cy,data_json,name,source,layer FROM geo_edges ORDER BY id";
            using var r = c.ExecuteReader();
            while (r.Read()) d.Edges.Add(new GeoEdge { Id = r.GetInt64(0), Kind = r.GetString(1), StartId = r.GetInt64(2), EndId = r.GetInt64(3),
                Cx = GetNullDouble(r, 4), Cy = GetNullDouble(r, 5), DataJson = GetNullString(r, 6), Name = GetNullString(r, 7), Source = GetNullString(r, 8), Layer = GetNullString(r, 9) });
        }
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "SELECT id,region_id,role,seq,edges_json FROM geo_loops ORDER BY region_id,seq";
            using var r = c.ExecuteReader();
            while (r.Read()) d.Loops.Add(new GeoLoop { Id = r.GetInt64(0), RegionId = r.GetInt64(1), Role = r.GetString(2), Seq = r.GetInt32(3), EdgesJson = r.GetString(4) });
        }
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "SELECT id,edge_id,region_id,kind,props_json FROM geo_embedded_lines ORDER BY id";
            using var r = c.ExecuteReader();
            while (r.Read()) d.EmbeddedLines.Add(new GeoEmbeddedLine { Id = r.GetInt64(0), EdgeId = r.GetInt64(1), RegionId = GetNullLong(r, 2), Kind = r.GetString(3), PropsJson = GetNullString(r, 4) });
        }
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "SELECT dim,geo_id,node_count,node_ids_json FROM geo_mesh_map ORDER BY dim,geo_id";
            using var r = c.ExecuteReader();
            while (r.Read()) d.MeshMap.Add(new GeoMeshMap { Dim = r.GetInt32(0), GeoId = r.GetInt64(1), NodeCount = r.GetInt32(2), NodeIdsJson = r.GetString(3) });
        }
        using (var c = conn.CreateCommand())
        {
            var tplHasColor = TableCols(conn, "struct_templates").Contains("color_hex");
            c.CommandText = tplHasColor
                ? "SELECT id,name,type,e,d,t,a,i,spacing,prestress,element,k,free_length,section_id,material_id,iface,color_hex,contact_mu,contact_kn,contact_kt,contact_mu0_init FROM struct_templates ORDER BY id"
                : "SELECT id,name,type,e,d,t,a,i,spacing,prestress,element,k,free_length,section_id,material_id,iface FROM struct_templates ORDER BY id";
            using var r = c.ExecuteReader();
            while (r.Read()) d.StructTemplates.Add(new StructTemplate { Id = r.GetInt64(0), Name = r.GetString(1), Type = r.GetString(2), E = r.GetDouble(3),
                D = GetNullDouble(r, 4), T = GetNullDouble(r, 5), A = GetNullDouble(r, 6), I = GetNullDouble(r, 7), Spacing = r.GetDouble(8),
                Prestress = GetNullDouble(r, 9), Element = GetNullString(r, 10) ?? "truss", K = GetNullDouble(r, 11), FreeLength = GetNullDouble(r, 12),
                SectionId = GetNullLong(r, 13), MaterialId = GetNullLong(r, 14),
                Interface = r.FieldCount > 15 ? (GetNullString(r, 15) ?? "bonded") : "bonded",
                ColorHex = tplHasColor && r.FieldCount > 16 ? GetNullString(r, 16) : null,
                ContactMu = tplHasColor && r.FieldCount > 17 ? GetNullDouble(r, 17) : null,
                ContactKn = tplHasColor && r.FieldCount > 18 ? GetNullDouble(r, 18) : null,
                ContactKt = tplHasColor && r.FieldCount > 19 ? GetNullDouble(r, 19) : null,
                ContactIgnoreFrictionInit = tplHasColor && r.FieldCount > 20 && !r.IsDBNull(20) ? r.GetInt64(20) != 0 : null });
        }
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "SELECT id,name,type,d,t,b,h,spacing,a,i,per_meter FROM struct_sections ORDER BY id";
            using var r = c.ExecuteReader();
            while (r.Read()) d.Sections.Add(new StructSection { Id = r.GetInt64(0), Name = r.GetString(1), Type = r.GetString(2),
                D = GetNullDouble(r, 3), T = GetNullDouble(r, 4), B = GetNullDouble(r, 5), H = GetNullDouble(r, 6), Spacing = r.GetDouble(7),
                A = r.GetDouble(8), I = r.GetDouble(9), PerMeter = !r.IsDBNull(10) && r.GetInt64(10) != 0 });
        }
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "SELECT id,name,template_id,grp,edges_json,bond_edges_json,chain_json,fix_start,fix_end FROM struct_members ORDER BY id";
            using var r = c.ExecuteReader();
            while (r.Read()) d.StructMembers.Add(new StructMember { Id = r.GetInt64(0), Name = r.GetString(1), TemplateId = r.GetInt64(2), Group = GetNullString(r, 3),
                EdgesJson = r.GetString(4), BondEdgesJson = r.GetString(5), ChainJson = GetNullString(r, 6), FixStart = r.GetString(7), FixEnd = r.GetString(8) });
        }
        using (var c = conn.CreateCommand())
        {
            var fpCols = TableCols(conn, "face_props");
            var fpHasColor = fpCols.Contains("color_hex");
            c.CommandText = fpHasColor
                ? "SELECT id,name,material_id,color_hex FROM face_props ORDER BY id"
                : "SELECT id,name,material_id FROM face_props ORDER BY id";
            using var r = c.ExecuteReader();
            while (r.Read()) d.FaceProps.Add(new FaceProp {
                Id = r.GetInt64(0), Name = r.GetString(1), MaterialId = GetNullLong(r, 2),
                ColorHex = fpHasColor && r.FieldCount > 3 ? GetNullString(r, 3) : null
            });
        }
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "SELECT kind,target_id,lc,element_type,mesh_group,seed_count,seed_size,seed_bias FROM mesh_controls";
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetInt64(1);
                if (r.GetString(0) == "face" && d.Regions.FirstOrDefault(x => x.Id == id) is { } rg)
                { rg.MeshLc = GetNullDouble(r, 2); rg.MeshElement = GetNullString(r, 3); rg.MeshGroup = GetNullString(r, 4); }
                else if (r.GetString(0) == "seed" && d.Edges.FirstOrDefault(x => x.Id == id) is { } e)
                { e.SeedCount = r.IsDBNull(5) ? null : r.GetInt32(5); e.SeedSize = GetNullDouble(r, 6); e.SeedBias = GetNullDouble(r, 7); }
            }
        }
    }

    // ======================================================= 第 2 步：约束 / 荷载扩展 / 工况 / 组合
    private const string Step2Sql = """
        CREATE TABLE IF NOT EXISTS constraints (
            id          INTEGER PRIMARY KEY,
            name        TEXT NOT NULL,
            target      TEXT NOT NULL,              -- E<id> / P<id> / BOX
            target_kind TEXT NOT NULL,              -- edge / point / box
            target_id   INTEGER,                    -- 几何 ID（box 为空）
            type        TEXT NOT NULL,              -- fixed / fix_ux / fix_uy / disp / spring
            ux REAL, uy REAL, kx REAL, ky REAL,
            case_id     INTEGER,                    -- disp 所属工况
            box_x0 REAL, box_y0 REAL, box_x1 REAL, box_y1 REAL,
            notes       TEXT
        );
        CREATE TABLE IF NOT EXISTS load_cases (
            id           INTEGER PRIMARY KEY,
            name         TEXT NOT NULL,
            stage        INTEGER NOT NULL DEFAULT 1,      -- 预留：多步加载顺序
            notes        TEXT,
            stage_set_id INTEGER
        );
        CREATE TABLE IF NOT EXISTS load_combos (
            id   INTEGER PRIMARY KEY,
            name TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS load_combo_items (
            combo_id INTEGER NOT NULL,
            case_id  INTEGER NOT NULL,
            factor   REAL NOT NULL,
            seq      INTEGER NOT NULL DEFAULT 0
        );
        CREATE TABLE IF NOT EXISTS stage_sets (
            id INTEGER PRIMARY KEY,
            name TEXT,
            seq INTEGER,
            group_type TEXT NOT NULL DEFAULT 'stress',
            notes TEXT
        );
        CREATE TABLE IF NOT EXISTS stage_items (
            stage_id    INTEGER NOT NULL,
            seq         INTEGER NOT NULL DEFAULT 0,
            kind        TEXT NOT NULL,              -- region | group | struct | constraint | load | case
            target_id   INTEGER,
            target_name TEXT,
            action      TEXT NOT NULL,              -- activate | deactivate
            value       REAL                        -- 构件预加力覆盖值（N/m）
        );
        CREATE TABLE IF NOT EXISTS seepage_bcs (
            id          INTEGER PRIMARY KEY,
            name        TEXT NOT NULL,
            kind        TEXT NOT NULL,
            target      TEXT NOT NULL,
            target_kind TEXT NOT NULL,
            target_id   INTEGER,
            value       REAL,
            head_type   TEXT NOT NULL DEFAULT 'total',
            q_zero      INTEGER NOT NULL DEFAULT 0,
            grp         TEXT,
            box_x0 REAL, box_y0 REAL, box_x1 REAL, box_y1 REAL,
            notes       TEXT
        );
        """;

    /// <summary>第二期施工阶段：stages 表补列。</summary>
    private static readonly (string Col, string Type)[] StageExtraCols =
    {
        ("reset_disp", "INTEGER NOT NULL DEFAULT 0"), ("water_y", "REAL"), ("steps", "INTEGER"), ("notes", "TEXT"), ("seepage", "INTEGER NOT NULL DEFAULT 0"), ("srm", "INTEGER NOT NULL DEFAULT 0"), ("sam", "INTEGER NOT NULL DEFAULT 0"), ("sub_type", "TEXT"), ("stage_set_id", "INTEGER"), ("ldf_json", "TEXT")
    };

    private static readonly (string Col, string Type)[] LoadExtraCols =
    {
        ("case_id", "INTEGER"), ("target", "TEXT"), ("target_kind", "TEXT"), ("target_id", "INTEGER"),
        ("q1", "REAL"), ("q2", "REAL"), ("direction", "TEXT"), ("dx", "REAL"), ("dy", "REAL"),
        ("fx", "REAL"), ("fy", "REAL"), ("kh", "REAL"), ("kv", "REAL"), ("water_y", "REAL"), ("gamma_w", "REAL"),
        ("box_x0", "REAL"), ("box_y0", "REAL"), ("box_x1", "REAL"), ("box_y1", "REAL")
    };

    /// <summary>建第 2 步表；旧 loads 表补列（ALTER TABLE ADD COLUMN）。</summary>
    private static void EnsureStep2Schema(SqliteConnection conn)
    {
        Exec(conn, Step2Sql);
        Exec(conn, GeoSql);
        EnsureMeshTables(conn);
        var ecols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "PRAGMA table_info(geo_edges)";
            using var r = c.ExecuteReader();
            while (r.Read()) ecols.Add(r.GetString(1));
        }
        if (!ecols.Contains("source")) Exec(conn, "ALTER TABLE geo_edges ADD COLUMN source TEXT");
        if (!ecols.Contains("layer")) Exec(conn, "ALTER TABLE geo_edges ADD COLUMN layer TEXT");
        var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "PRAGMA table_info(loads)";
            using var r = c.ExecuteReader();
            while (r.Read()) cols.Add(r.GetString(1));
        }
        foreach (var (col, type) in LoadExtraCols)
            if (!cols.Contains(col)) Exec(conn, $"ALTER TABLE loads ADD COLUMN {col} {type}");
        var scols = TableCols(conn, "stages");
        foreach (var (col, type) in StageExtraCols)
            if (!scols.Contains(col)) Exec(conn, $"ALTER TABLE stages ADD COLUMN {col} {type}");
        if (!TableCols(conn, "load_cases").Contains("stage_set_id"))
            Exec(conn, "ALTER TABLE load_cases ADD COLUMN stage_set_id INTEGER");
        if (!TableCols(conn, "materials").Contains("k0")) Exec(conn, "ALTER TABLE materials ADD COLUMN k0 REAL");
        if (!TableCols(conn, "materials").Contains("k")) Exec(conn, "ALTER TABLE materials ADD COLUMN k REAL");
        if (!TableCols(conn, "materials").Contains("props_json")) Exec(conn, "ALTER TABLE materials ADD COLUMN props_json TEXT");
        if (!TableCols(conn, "materials").Contains("color_hex")) Exec(conn, "ALTER TABLE materials ADD COLUMN color_hex TEXT");
        if (!TableCols(conn, "face_props").Contains("color_hex")) Exec(conn, "ALTER TABLE face_props ADD COLUMN color_hex TEXT");
        // 存档 10.7：区域测压线、阶段条目附加数据（水位条目的测压线）
        if (!TableCols(conn, "regions").Contains("water_line")) Exec(conn, "ALTER TABLE regions ADD COLUMN water_line TEXT");
        if (!TableCols(conn, "regions").Contains("layer")) Exec(conn, "ALTER TABLE regions ADD COLUMN layer TEXT");
        if (!TableCols(conn, "regions").Contains("face_prop_id")) Exec(conn, "ALTER TABLE regions ADD COLUMN face_prop_id INTEGER");
        if (!TableCols(conn, "stage_items").Contains("data")) Exec(conn, "ALTER TABLE stage_items ADD COLUMN data TEXT");
        // 边界组 / 荷载组（施工阶段按组拖入激活/钝化）
        if (!TableCols(conn, "constraints").Contains("grp")) Exec(conn, "ALTER TABLE constraints ADD COLUMN grp TEXT");
        if (!TableCols(conn, "constraints").Contains("spring_frame")) Exec(conn, "ALTER TABLE constraints ADD COLUMN spring_frame TEXT");
        if (!TableCols(conn, "loads").Contains("grp")) Exec(conn, "ALTER TABLE loads ADD COLUMN grp TEXT");
        var tcols = TableCols(conn, "struct_templates");
        if (tcols.Count > 0 && !tcols.Contains("section_id")) Exec(conn, "ALTER TABLE struct_templates ADD COLUMN section_id INTEGER");
        if (tcols.Count > 0 && !tcols.Contains("material_id")) Exec(conn, "ALTER TABLE struct_templates ADD COLUMN material_id INTEGER");
        if (tcols.Count > 0 && !tcols.Contains("iface")) Exec(conn, "ALTER TABLE struct_templates ADD COLUMN iface TEXT");
        if (tcols.Count > 0 && !tcols.Contains("color_hex")) Exec(conn, "ALTER TABLE struct_templates ADD COLUMN color_hex TEXT");
        if (tcols.Count > 0 && !tcols.Contains("contact_mu")) Exec(conn, "ALTER TABLE struct_templates ADD COLUMN contact_mu REAL");
        if (tcols.Count > 0 && !tcols.Contains("contact_kn")) Exec(conn, "ALTER TABLE struct_templates ADD COLUMN contact_kn REAL");
        if (tcols.Count > 0 && !tcols.Contains("contact_kt")) Exec(conn, "ALTER TABLE struct_templates ADD COLUMN contact_kt REAL");
        if (tcols.Count > 0 && !tcols.Contains("contact_mu0_init")) Exec(conn, "ALTER TABLE struct_templates ADD COLUMN contact_mu0_init INTEGER");
        Exec(conn, AnalysisCaseSql);
        EnsureAnalysisCaseConvColumns(conn);
    }

    private static HashSet<string> TableCols(SqliteConnection conn, string table)
    {
        var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var c = conn.CreateCommand();
        c.CommandText = $"PRAGMA table_info({table})";
        using var r = c.ExecuteReader();
        while (r.Read()) cols.Add(r.GetString(1));
        return cols;
    }

    public static (string Kind, long? Id) ParseTarget(string? t)
    {
        t = (t ?? "").Trim().ToUpperInvariant();
        if (t is "" or "*" or "ALL") return ("all", null);
        if (t == "BOX") return ("box", null);
        var kind = t[0] switch { 'E' => "edge", 'P' => "point", 'R' => "region", 'S' => "struct", 'N' => "node", _ => "?" };
        return long.TryParse(t[1..], out var id) ? (kind, id) : ("?", null);
    }

    /// <summary>Multi targets for edge pressure/hydro: "E1,E2" / "E1+E2" / whitespace.</summary>
    public static IReadOnlyList<(string Kind, long? Id)> ParseTargets(string? target)
    {
        var raw = (target ?? "").Trim();
        if (raw.Length == 0) return Array.Empty<(string, long?)>();
        if (raw.IndexOfAny(new[] { ',', '+', ' ', ';' }) < 0)
            return new[] { ParseTarget(raw) };
        var list = new List<(string, long?)>();
        foreach (var part in raw.Split(new[] { ',', '+', ' ', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            list.Add(ParseTarget(part));
        return list;
    }

    private static void ReadStep2(SqliteConnection conn, ProjectData d)
    {
        var byId = d.Loads.ToDictionary(l => l.Id);
        using (var c = conn.CreateCommand())
        {
            var loadCols = TableCols(conn, "loads");
            var hasGrp = loadCols.Contains("grp");
            var hasBox = loadCols.Contains("box_x0");
            c.CommandText = hasGrp && hasBox
                ? "SELECT id,case_id,target,q1,q2,direction,dx,dy,fx,fy,kh,kv,water_y,gamma_w,grp,box_x0,box_y0,box_x1,box_y1 FROM loads"
                : hasGrp
                ? "SELECT id,case_id,target,q1,q2,direction,dx,dy,fx,fy,kh,kv,water_y,gamma_w,grp FROM loads"
                : "SELECT id,case_id,target,q1,q2,direction,dx,dy,fx,fy,kh,kv,water_y,gamma_w FROM loads";
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                if (!byId.TryGetValue(r.GetInt64(0), out var l)) continue;
                l.CaseId = GetNullLong(r, 1); l.Target = GetNullString(r, 2) ?? (l.RegionId is long rid ? $"R{rid}" : "*");
                l.Q1 = GetNullDouble(r, 3); l.Q2 = GetNullDouble(r, 4); l.Direction = GetNullString(r, 5) ?? "normal";
                l.Dx = GetNullDouble(r, 6); l.Dy = GetNullDouble(r, 7); l.Fx = GetNullDouble(r, 8); l.Fy = GetNullDouble(r, 9);
                l.Kh = GetNullDouble(r, 10); l.Kv = GetNullDouble(r, 11); l.WaterY = GetNullDouble(r, 12); l.GammaW = GetNullDouble(r, 13);
                if (hasGrp && r.FieldCount > 14) l.Group = GetNullString(r, 14);
                if (hasBox)
                {
                    int o = hasGrp ? 15 : 14;
                    l.BoxX0 = GetNullDouble(r, o); l.BoxY0 = GetNullDouble(r, o + 1);
                    l.BoxX1 = GetNullDouble(r, o + 2); l.BoxY1 = GetNullDouble(r, o + 3);
                }
            }
        }
        using (var c = conn.CreateCommand())
        {
            var ccols = TableCols(conn, "constraints");
            var hasGrp = ccols.Contains("grp");
            var hasFrame = ccols.Contains("spring_frame");
            c.CommandText = "SELECT id,name,target,type,ux,uy,kx,ky,case_id,box_x0,box_y0,box_x1,box_y1,notes"
                + (hasGrp ? ",grp" : "")
                + (hasFrame ? ",spring_frame" : "")
                + " FROM constraints ORDER BY id";
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                var idx = 14;
                string? grp = null;
                if (hasGrp) grp = GetNullString(r, idx++);
                var frame = "global";
                if (hasFrame)
                {
                    var raw = GetNullString(r, idx);
                    if (!string.IsNullOrWhiteSpace(raw)) frame = raw;
                }
                d.Constraints.Add(new ConstraintModel
                {
                    Id = r.GetInt64(0), Name = r.GetString(1), Target = r.GetString(2), Type = r.GetString(3),
                    Ux = GetNullDouble(r, 4), Uy = GetNullDouble(r, 5), Kx = GetNullDouble(r, 6), Ky = GetNullDouble(r, 7),
                    CaseId = GetNullLong(r, 8), BoxX0 = GetNullDouble(r, 9), BoxY0 = GetNullDouble(r, 10),
                    BoxX1 = GetNullDouble(r, 11), BoxY1 = GetNullDouble(r, 12), Notes = GetNullString(r, 13),
                    Group = grp,
                    SpringFrame = frame
                });
            }
        }
        
            d.SeepageBcs.Clear();
            {
                using var cSeep = conn.CreateCommand();
                cSeep.CommandText = "SELECT id,name,kind,target,value,head_type,q_zero,grp,box_x0,box_y0,box_x1,box_y1,notes FROM seepage_bcs ORDER BY id";
                using var rSeep = cSeep.ExecuteReader();
                while (rSeep.Read())
                    d.SeepageBcs.Add(new SeepageBcModel
                    {
                        Id = rSeep.GetInt64(0), Name = rSeep.GetString(1), Kind = rSeep.GetString(2), Target = rSeep.GetString(3),
                        Value = GetNullDouble(rSeep, 4), HeadType = rSeep.IsDBNull(5) ? "total" : rSeep.GetString(5),
                        QZeroWhenBelow = !rSeep.IsDBNull(6) && rSeep.GetInt64(6) != 0,
                        Group = rSeep.IsDBNull(7) ? null : rSeep.GetString(7),
                        BoxX0 = GetNullDouble(rSeep, 8), BoxY0 = GetNullDouble(rSeep, 9),
                        BoxX1 = GetNullDouble(rSeep, 10), BoxY1 = GetNullDouble(rSeep, 11),
                        Notes = rSeep.IsDBNull(12) ? null : rSeep.GetString(12)
                    });
            }
            using (var c = conn.CreateCommand())
        {
            var lcCols = TableCols(conn, "load_cases");
            var hasSet = lcCols.Contains("stage_set_id");
            c.CommandText = "SELECT id,name,stage,notes" + (hasSet ? ",stage_set_id" : "") + " FROM load_cases ORDER BY id";
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                var lc = new LoadCaseModel { Id = r.GetInt64(0), Name = r.GetString(1), Stage = r.GetInt32(2), Notes = GetNullString(r, 3) };
                if (hasSet) lc.StageSetId = GetNullLong(r, 4);
                d.Cases.Add(lc);
            }
        }
        var items = new List<(long Combo, long Case, double F)>();
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "SELECT combo_id,case_id,factor FROM load_combo_items ORDER BY combo_id,seq";
            using var r = c.ExecuteReader();
            while (r.Read()) items.Add((r.GetInt64(0), r.GetInt64(1), r.GetDouble(2)));
        }
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "SELECT id,name FROM load_combos ORDER BY id";
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetInt64(0);
                d.Combos.Add(new LoadComboModel
                {
                    Id = id, Name = r.GetString(1),
                    ItemsText = string.Join(" + ", items.Where(i => i.Combo == id).Select(i => $"C{i.Case}*{i.F.ToString("R", System.Globalization.CultureInfo.InvariantCulture)}"))
                });
            }
        }
        d.SolveTarget = d.Meta.FirstOrDefault(m => m.Key == "solve_target")?.Value ?? "all";
        d.InitMethod = d.Meta.FirstOrDefault(m => m.Key == "init_method")?.Value ?? "k0";
        d.AnalysisMode = d.Meta.FirstOrDefault(m => m.Key == "analysis_mode")?.Value ?? "static";
        d.SrmInitialFactor = ParseMetaDouble(d, "srm_initial_factor", 1.0);
        d.SrmFactorIncrement = ParseMetaDouble(d, "srm_factor_increment", 0.1);
        d.SrmResolution = ParseMetaDouble(d, "srm_resolution", 0.01);
        d.SrmMaxFactor = ParseMetaDouble(d, "srm_max_factor", 3.0);
        d.SrmULimitRatio = ParseMetaDouble(d, "srm_u_limit", 0.05);
        {
            var stepsText = d.Meta.FirstOrDefault(m => m.Key == "load_steps")?.Value;
            d.LoadSteps = int.TryParse(stepsText, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var steps) && steps > 0
                ? steps : null;
        }
        d.EigenNumModes = Math.Max(1, (int)ParseMetaDouble(d, "eigen_num_modes", 5.0));
        {
            var mm = d.Meta.FirstOrDefault(m => m.Key == "eigen_mass_model")?.Value;
            d.EigenMassModel = string.Equals(mm, "lumped", StringComparison.OrdinalIgnoreCase) ? "lumped" : "consistent";
        }
        var mats = d.Materials.ToDictionary(m => m.Id);
        using (var c = conn.CreateCommand())
        {
            var matCols = TableCols(conn, "materials");
            var hasColor = matCols.Contains("color_hex");
            c.CommandText = hasColor
                ? "SELECT id,k0,k,props_json,color_hex FROM materials"
                : "SELECT id,k0,k,props_json FROM materials";
            using var r = c.ExecuteReader();
            while (r.Read()) if (mats.TryGetValue(r.GetInt64(0), out var m))
            {
                m.K0 = GetNullDouble(r, 1);
                m.Permeability = GetNullDouble(r, 2);
                if (r.FieldCount > 3) m.PropsJson = GetNullString(r, 3);
                if (hasColor && r.FieldCount > 4) m.ColorHex = GetNullString(r, 4);
            }
        }
        var regs = d.Regions.ToDictionary(x => x.Id);
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "SELECT id,water_line FROM regions";
            using var r = c.ExecuteReader();
            while (r.Read()) if (regs.TryGetValue(r.GetInt64(0), out var rg)) rg.WaterLineJson = GetNullString(r, 1);
        }
        if (TableCols(conn, "regions").Contains("layer"))
        {
            using var cL = conn.CreateCommand();
            cL.CommandText = "SELECT id,layer,face_prop_id FROM regions";
            using var rL = cL.ExecuteReader();
            while (rL.Read())
                if (regs.TryGetValue(rL.GetInt64(0), out var rgL))
                {
                    rgL.Layer = GetNullString(rL, 1);
                    rgL.FacePropId = GetNullLong(rL, 2);
                }
        }
        Exec(conn, "CREATE TABLE IF NOT EXISTS stage_sets (id INTEGER PRIMARY KEY, name TEXT, seq INTEGER, group_type TEXT NOT NULL DEFAULT 'stress', notes TEXT)");
        using (var cSet = conn.CreateCommand())
        {
            cSet.CommandText = "SELECT id,name,seq,group_type,notes FROM stage_sets ORDER BY seq,id";
            using var rSet = cSet.ExecuteReader();
            while (rSet.Read())
                d.StageSets.Add(new StageSetModel {
                    Id = rSet.GetInt64(0), Name = GetNullString(rSet, 1) ?? "", Seq = rSet.IsDBNull(2) ? 0 : rSet.GetInt32(2),
                    GroupType = GetNullString(rSet, 3) ?? StageSetGroupTypes.Stress, Notes = GetNullString(rSet, 4)
                });
        }
        {
            var mv = d.Meta.FirstOrDefault(m => m.Key == "selected_stage_set_id")?.Value;
            d.SelectedStageSetId = long.TryParse(mv, out var ssid) ? ssid : null;
        }
        using (var c = conn.CreateCommand())
        {
            var sc = TableCols(conn, "stages");
            var hasSeep = sc.Contains("seepage"); var hasSrm = sc.Contains("srm");
            var hasSam = sc.Contains("sam"); var hasSub = sc.Contains("sub_type"); var hasSet = sc.Contains("stage_set_id"); var hasLdf = sc.Contains("ldf_json");
            c.CommandText = "SELECT id,name,seq,description,reset_disp,water_y,steps,notes"
                + (hasSeep ? ",seepage" : "") + (hasSrm ? ",srm" : "") + (hasSam ? ",sam" : "") + (hasSub ? ",sub_type" : "")
                + (hasSet ? ",stage_set_id" : "") + (hasLdf ? ",ldf_json" : "")
                + " FROM stages ORDER BY seq,id";
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                var stg = new StageModel
                {
                    Id = r.GetInt64(0), Name = GetNullString(r, 1) ?? "", Seq = r.IsDBNull(2) ? 0 : r.GetInt32(2), Description = GetNullString(r, 3),
                    ResetDisp = !r.IsDBNull(4) && r.GetInt64(4) != 0, WaterY = GetNullDouble(r, 5), Steps = r.IsDBNull(6) ? null : r.GetInt32(6), Notes = GetNullString(r, 7),
                };
                int col = 8;
                if (hasSeep) { stg.Seepage = !r.IsDBNull(col) && r.GetInt64(col) != 0; col++; }
                if (hasSrm) { stg.Srm = !r.IsDBNull(col) && r.GetInt64(col) != 0; col++; }
                if (hasSam) { stg.Sam = !r.IsDBNull(col) && r.GetInt64(col) != 0; col++; }
                if (hasSub) { stg.SubType = GetNullString(r, col) ?? StageSubTypes.FromSeepage(stg.Seepage); col++; }
                else stg.SubType = StageSubTypes.FromSeepage(stg.Seepage);
                if (hasSet) { stg.StageSetId = GetNullLong(r, col); col++; }
                if (hasLdf) { stg.LdfJson = GetNullString(r, col); col++; }
                d.Stages.Add(stg);
            }
        }
        var sById = d.Stages.ToDictionary(s => s.Id);
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "SELECT stage_id,kind,target_id,target_name,action,value,data FROM stage_items ORDER BY stage_id,seq";
            using var r = c.ExecuteReader();
            while (r.Read())
                if (sById.TryGetValue(r.GetInt64(0), out var s))
                    s.Items.Add(new StageItemModel { StageId = s.Id, Kind = r.GetString(1), TargetId = GetNullLong(r, 2), TargetName = GetNullString(r, 3), Action = r.GetString(4),
                        Value = GetNullDouble(r, 5), Data = GetNullString(r, 6) });
        }
        StageSetService.EnsureDefaultSet(d);
        Exec(conn, AnalysisCaseSql);
        EnsureAnalysisCaseConvColumns(conn);
        using (var cAc = conn.CreateCommand())
        {
            cAc.CommandText = """
                SELECT id,name,notes,solution_type,stage_set_id,mesh_groups,bound_groups,load_groups,independent_loads,
                       conv_test,conv_tol,conv_iter,init_method,srm_initial,srm_increment,srm_resolution,srm_max,eigen_modes,eigen_mass,
                       srm_u_limit,load_steps
                FROM analysis_cases ORDER BY id
                """;
            using var rAc = cAc.ExecuteReader();
            while (rAc.Read())
                d.AnalysisCases.Add(new AnalysisCaseModel
                {
                    Id = rAc.GetInt64(0),
                    Name = rAc.GetString(1),
                    Notes = GetNullString(rAc, 2),
                    SolutionType = rAc.IsDBNull(3) ? "static" : rAc.GetString(3),
                    StageSetId = GetNullLong(rAc, 4),
                    MeshGroupsJson = GetNullString(rAc, 5),
                    BoundGroupsJson = GetNullString(rAc, 6),
                    LoadGroupsJson = GetNullString(rAc, 7),
                    IndependentLoadGroups = !rAc.IsDBNull(8) && rAc.GetInt64(8) != 0,
                    ConvTest = rAc.IsDBNull(9) ? "NormDispIncr" : rAc.GetString(9),
                    ConvTol = rAc.IsDBNull(10) ? TclConvergence.DefaultTol : rAc.GetDouble(10),
                    ConvIter = rAc.IsDBNull(11) ? 100 : (int)rAc.GetInt64(11),
                    InitMethod = GetNullString(rAc, 12),
                    SrmInitialFactor = GetNullDouble(rAc, 13),
                    SrmFactorIncrement = GetNullDouble(rAc, 14),
                    SrmResolution = GetNullDouble(rAc, 15),
                    SrmMaxFactor = GetNullDouble(rAc, 16),
                    EigenNumModes = rAc.IsDBNull(17) ? null : (int)rAc.GetInt64(17),
                    EigenMassModel = GetNullString(rAc, 18),
                    SrmULimitRatio = GetNullDouble(rAc, 19),
                    LoadSteps = rAc.IsDBNull(20) ? null : (int)rAc.GetInt64(20)
                });
        }
        {
            var av = d.Meta.FirstOrDefault(m => m.Key == "active_analysis_case_id")?.Value;
            d.ActiveAnalysisCaseId = long.TryParse(av, out var acid) && d.AnalysisCases.Any(c => c.Id == acid) ? acid : null;
        }
    }

    private static void SaveStep2(SqliteConnection conn, ProjectData d)
    {
        EnsureStep2Schema(conn);
        foreach (var t in new[] { "constraints", "seepage_bcs", "load_cases", "load_combos", "load_combo_items" })
            Exec(conn, $"DELETE FROM {t}");
        foreach (var l in d.Loads)
        {
            var pts = ParseTargets(l.Target);
            var (kind, tid) = pts.Count > 0 ? pts[0] : ParseTarget(l.Target);
            Ins(conn, "UPDATE loads SET case_id=$a,target=$b,target_kind=$c,target_id=$d,q1=$e,q2=$f,direction=$g,dx=$h,dy=$i,fx=$j,fy=$k,kh=$l,kv=$m,water_y=$n,gamma_w=$o,grp=$p,box_x0=$q,box_y0=$r,box_x1=$s,box_y1=$t WHERE id=$u",
                l.CaseId, l.Target, kind, tid, l.Q1, l.Q2, l.Direction, l.Dx, l.Dy, l.Fx, l.Fy, l.Kh, l.Kv, l.WaterY, l.GammaW, l.Group, l.BoxX0, l.BoxY0, l.BoxX1, l.BoxY1, l.Id);
        }
        foreach (var c in d.Constraints)
        {
            var cpts = ParseTargets(c.Target);
            var (kind, tid) = cpts.Count > 0 ? cpts[0] : ParseTarget(c.Target);
            Ins(conn, "INSERT INTO constraints(id,name,target,target_kind,target_id,type,ux,uy,kx,ky,case_id,box_x0,box_y0,box_x1,box_y1,notes,grp,spring_frame) VALUES($a,$b,$c,$d,$e,$f,$g,$h,$i,$j,$k,$l,$m,$n,$o,$p,$q,$r)",
                c.Id, c.Name, c.Target, kind, tid, c.Type, c.Ux, c.Uy, c.Kx, c.Ky, c.CaseId, c.BoxX0, c.BoxY0, c.BoxX1, c.BoxY1, c.Notes, c.Group,
                string.IsNullOrWhiteSpace(c.SpringFrame) ? "global" : c.SpringFrame);
        }
        foreach (var s in d.SeepageBcs)
        {
            var spts = ParseTargets(s.Target);
            var (skind, stid) = spts.Count > 0 ? spts[0] : ParseTarget(s.Target);
            Ins(conn, "INSERT INTO seepage_bcs(id,name,kind,target,target_kind,target_id,value,head_type,q_zero,grp,box_x0,box_y0,box_x1,box_y1,notes) VALUES($a,$b,$c,$d,$e,$f,$g,$h,$i,$j,$k,$l,$m,$n,$o)",
                s.Id, s.Name, s.Kind, s.Target, skind, stid, s.Value, s.HeadType ?? "total", s.QZeroWhenBelow ? 1 : 0,
                s.Group, s.BoxX0, s.BoxY0, s.BoxX1, s.BoxY1, s.Notes);
        }
        {
            var lc = TableCols(conn, "load_cases");
            if (!lc.Contains("stage_set_id")) Exec(conn, "ALTER TABLE load_cases ADD COLUMN stage_set_id INTEGER");
        }
        foreach (var c in d.Cases)
            Ins(conn, "INSERT INTO load_cases(id,name,stage,notes,stage_set_id) VALUES($a,$b,$c,$d,$e)", c.Id, c.Name, c.Stage, c.Notes, c.StageSetId);
        foreach (var cb in d.Combos)
        {
            Ins(conn, "INSERT INTO load_combos(id,name) VALUES($a,$b)", cb.Id, cb.Name);
            int k = 0;
            foreach (var (cid, f) in cb.ParseItems())
                Ins(conn, "INSERT INTO load_combo_items(combo_id,case_id,factor,seq) VALUES($a,$b,$c,$d)", cb.Id, cid, f, k++);
        }
        Ins(conn, "INSERT OR REPLACE INTO meta(key,value) VALUES($a,$b)", "solve_target", d.SolveTarget);
        Ins(conn, "INSERT OR REPLACE INTO meta(key,value) VALUES($a,$b)", "init_method", d.InitMethod);
        Ins(conn, "INSERT OR REPLACE INTO meta(key,value) VALUES($a,$b)", "analysis_mode", d.AnalysisMode);
        Ins(conn, "INSERT OR REPLACE INTO meta(key,value) VALUES($a,$b)", "srm_initial_factor", d.SrmInitialFactor.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Ins(conn, "INSERT OR REPLACE INTO meta(key,value) VALUES($a,$b)", "srm_factor_increment", d.SrmFactorIncrement.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Ins(conn, "INSERT OR REPLACE INTO meta(key,value) VALUES($a,$b)", "srm_resolution", d.SrmResolution.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Ins(conn, "INSERT OR REPLACE INTO meta(key,value) VALUES($a,$b)", "srm_max_factor", d.SrmMaxFactor.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Ins(conn, "INSERT OR REPLACE INTO meta(key,value) VALUES($a,$b)", "srm_u_limit", d.SrmULimitRatio.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Ins(conn, "INSERT OR REPLACE INTO meta(key,value) VALUES($a,$b)", "load_steps", d.LoadSteps is int ls && ls > 0 ? ls.ToString(System.Globalization.CultureInfo.InvariantCulture) : "");
        Ins(conn, "INSERT OR REPLACE INTO meta(key,value) VALUES($a,$b)", "eigen_num_modes", d.EigenNumModes.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Ins(conn, "INSERT OR REPLACE INTO meta(key,value) VALUES($a,$b)", "eigen_mass_model",
            string.Equals(d.EigenMassModel, "lumped", StringComparison.OrdinalIgnoreCase) ? "lumped" : "consistent");
        foreach (var m in d.Materials)
        {
            Ins(conn, "UPDATE materials SET k0=$a WHERE id=$b", m.K0, m.Id);
            Ins(conn, "UPDATE materials SET k=$a WHERE id=$b", m.Permeability, m.Id);
            Ins(conn, "UPDATE materials SET props_json=$a WHERE id=$b", m.PropsJson, m.Id);
            Ins(conn, "UPDATE materials SET color_hex=$a WHERE id=$b", m.ColorHex, m.Id);
        }
        foreach (var r in d.Regions)
        {
            Ins(conn, "UPDATE regions SET water_line=$a WHERE id=$b", r.WaterLineJson, r.Id);
            Ins(conn, "UPDATE regions SET layer=$a, face_prop_id=$b WHERE id=$c", r.Layer, r.FacePropId, r.Id);
        }
        Ins(conn, "INSERT OR REPLACE INTO meta(key,value) VALUES($a,$b)", "selected_stage_set_id", d.SelectedStageSetId?.ToString() ?? "");
        Exec(conn, "CREATE TABLE IF NOT EXISTS stage_sets (id INTEGER PRIMARY KEY, name TEXT, seq INTEGER, group_type TEXT NOT NULL DEFAULT 'stress', notes TEXT)");
        Exec(conn, "DELETE FROM stage_sets");
        foreach (var g in d.StageSets)
            Ins(conn, "INSERT INTO stage_sets(id,name,seq,group_type,notes) VALUES($a,$b,$c,$d,$e)", g.Id, g.Name, g.Seq, g.GroupType, g.Notes);
        Exec(conn, "DELETE FROM stage_items");
        Exec(conn, "DELETE FROM stages");
        foreach (var s in d.Stages)
        {
            Ins(conn, "INSERT INTO stages(id,name,seq,description,reset_disp,water_y,steps,notes,seepage,srm,sam,sub_type,stage_set_id,ldf_json) VALUES($a,$b,$c,$d,$e,$f,$g,$h,$i,$j,$k,$l,$m,$n)",
                s.Id, s.Name, s.Seq, s.Description, s.ResetDisp ? 1 : 0, s.WaterY, s.Steps, s.Notes, s.Seepage ? 1 : 0, s.Srm ? 1 : 0, s.Sam ? 1 : 0, string.IsNullOrEmpty(s.SubType) ? StageSubTypes.FromSeepage(s.Seepage) : s.SubType, s.StageSetId, s.LdfJson);
            int k = 0;
            foreach (var it in s.Items)
                Ins(conn, "INSERT INTO stage_items(stage_id,seq,kind,target_id,target_name,action,value,data) VALUES($a,$b,$c,$d,$e,$f,$g,$h)",
                    s.Id, k++, it.Kind, it.TargetId, it.TargetName, it.Action, it.Value, it.Data);
        }
        Exec(conn, AnalysisCaseSql);
        EnsureAnalysisCaseConvColumns(conn);
        Exec(conn, "DELETE FROM analysis_cases");
        foreach (var ac in d.AnalysisCases)
            Ins(conn, "INSERT INTO analysis_cases(id,name,notes,solution_type,stage_set_id,mesh_groups,bound_groups,load_groups,independent_loads,conv_test,conv_tol,conv_iter,init_method,srm_initial,srm_increment,srm_resolution,srm_max,eigen_modes,eigen_mass,srm_u_limit,load_steps) VALUES($a,$b,$c,$d,$e,$f,$g,$h,$i,$j,$k,$l,$m,$n,$o,$p,$q,$r,$s,$t,$u)",
                ac.Id, ac.Name, ac.Notes, string.IsNullOrWhiteSpace(ac.SolutionType) ? "static" : ac.SolutionType,
                ac.StageSetId, ac.MeshGroupsJson, ac.BoundGroupsJson, ac.LoadGroupsJson, ac.IndependentLoadGroups ? 1 : 0,
                string.IsNullOrWhiteSpace(ac.ConvTest) ? "NormDispIncr" : ac.ConvTest, ac.ConvTol, ac.ConvIter,
                ac.InitMethod, ac.SrmInitialFactor, ac.SrmFactorIncrement, ac.SrmResolution, ac.SrmMaxFactor,
                ac.EigenNumModes, ac.EigenMassModel, ac.SrmULimitRatio, ac.LoadSteps);
        Ins(conn, "INSERT OR REPLACE INTO meta(key,value) VALUES($a,$b)", "active_analysis_case_id", d.ActiveAnalysisCaseId?.ToString() ?? "");
    }

    private const string AnalysisCaseSql = """
        CREATE TABLE IF NOT EXISTS analysis_cases (
            id                INTEGER PRIMARY KEY,
            name              TEXT NOT NULL,
            notes             TEXT,
            solution_type     TEXT NOT NULL DEFAULT 'static',
            stage_set_id      INTEGER,
            mesh_groups       TEXT,
            bound_groups      TEXT,
            load_groups       TEXT,
            independent_loads INTEGER NOT NULL DEFAULT 0
        );
        """;

    /// <summary>旧库补收敛准则三列。新建表由 ALTER 补齐，避免 CREATE IF NOT EXISTS 跳过已有表。</summary>
    private static void EnsureAnalysisCaseConvColumns(SqliteConnection conn)
    {
        if (!TableCols(conn, "analysis_cases").Contains("conv_test"))
            Exec(conn, "ALTER TABLE analysis_cases ADD COLUMN conv_test TEXT");
        if (!TableCols(conn, "analysis_cases").Contains("conv_tol"))
            Exec(conn, "ALTER TABLE analysis_cases ADD COLUMN conv_tol REAL");
        if (!TableCols(conn, "analysis_cases").Contains("conv_iter"))
            Exec(conn, "ALTER TABLE analysis_cases ADD COLUMN conv_iter INTEGER");
        if (!TableCols(conn, "analysis_cases").Contains("init_method"))
            Exec(conn, "ALTER TABLE analysis_cases ADD COLUMN init_method TEXT");
        if (!TableCols(conn, "analysis_cases").Contains("srm_initial"))
            Exec(conn, "ALTER TABLE analysis_cases ADD COLUMN srm_initial REAL");
        if (!TableCols(conn, "analysis_cases").Contains("srm_increment"))
            Exec(conn, "ALTER TABLE analysis_cases ADD COLUMN srm_increment REAL");
        if (!TableCols(conn, "analysis_cases").Contains("srm_resolution"))
            Exec(conn, "ALTER TABLE analysis_cases ADD COLUMN srm_resolution REAL");
        if (!TableCols(conn, "analysis_cases").Contains("srm_max"))
            Exec(conn, "ALTER TABLE analysis_cases ADD COLUMN srm_max REAL");
        if (!TableCols(conn, "analysis_cases").Contains("eigen_modes"))
            Exec(conn, "ALTER TABLE analysis_cases ADD COLUMN eigen_modes INTEGER");
        if (!TableCols(conn, "analysis_cases").Contains("eigen_mass"))
            Exec(conn, "ALTER TABLE analysis_cases ADD COLUMN eigen_mass TEXT");
        if (!TableCols(conn, "analysis_cases").Contains("srm_u_limit"))
            Exec(conn, "ALTER TABLE analysis_cases ADD COLUMN srm_u_limit REAL");
        if (!TableCols(conn, "analysis_cases").Contains("load_steps"))
            Exec(conn, "ALTER TABLE analysis_cases ADD COLUMN load_steps INTEGER");
    }

    private static void SaveGeometry(SqliteConnection conn, ProjectData d)
    {
        Exec(conn, GeoSql);
        EnsureMeshTables(conn);
        foreach (var t in new[] { "geo_points", "geo_edges", "geo_loops", "geo_embedded_lines", "geo_mesh_map" })
            Exec(conn, $"DELETE FROM {t}");
        foreach (var q in d.Points)
            Ins(conn, "INSERT INTO geo_points(id,x,y,name) VALUES($a,$b,$c,$d)", q.Id, q.X, q.Y, q.Name);
        foreach (var e in d.Edges)
            Ins(conn, "INSERT INTO geo_edges(id,kind,start_id,end_id,cx,cy,data_json,name,source,layer) VALUES($a,$b,$c,$d,$e,$f,$g,$h,$i,$j)",
                e.Id, e.Kind, e.StartId, e.EndId, e.Cx, e.Cy, e.DataJson, e.Name, e.Source, e.Layer);
        foreach (var l in d.Loops)
            Ins(conn, "INSERT INTO geo_loops(id,region_id,role,seq,edges_json) VALUES($a,$b,$c,$d,$e)", l.Id, l.RegionId, l.Role, l.Seq, l.EdgesJson);
        foreach (var l in d.EmbeddedLines)
            Ins(conn, "INSERT INTO geo_embedded_lines(id,edge_id,region_id,kind,props_json) VALUES($a,$b,$c,$d,$e)", l.Id, l.EdgeId, l.RegionId, l.Kind, l.PropsJson);
        SaveMeshMapRows(conn, d.MeshMap);
        Exec(conn, "DELETE FROM struct_sections");
        Exec(conn, "DELETE FROM struct_templates");
        Exec(conn, "DELETE FROM struct_members");
        Exec(conn, "DELETE FROM face_props");
        foreach (var f in d.FaceProps)
            Ins(conn, "INSERT INTO face_props(id,name,material_id,color_hex) VALUES($a,$b,$c,$d)", f.Id, f.Name, f.MaterialId, f.ColorHex);
        foreach (var s in d.Sections)
            Ins(conn, "INSERT INTO struct_sections(id,name,type,d,t,b,h,spacing,a,i,per_meter) VALUES($a,$b,$c,$d,$e,$f,$g,$h,$i,$j,$k)",
                s.Id, s.Name, s.Type, s.D, s.T, s.B, s.H, s.Spacing, s.A, s.I, s.PerMeter ? 1 : 0);
        foreach (var t in d.StructTemplates)
            Ins(conn, "INSERT INTO struct_templates(id,name,type,e,d,t,a,i,spacing,prestress,element,k,free_length,section_id,material_id,iface,color_hex,contact_mu,contact_kn,contact_kt,contact_mu0_init) VALUES($a,$b,$c,$d,$e,$f,$g,$h,$i,$j,$k,$l,$m,$n,$o,$p,$q,$r,$s,$t,$u)",
                t.Id, t.Name, t.Type, t.E, t.D, t.T, t.A, t.I, t.Spacing, t.Prestress, t.Element, t.K, t.FreeLength, t.SectionId, t.MaterialId,
                string.IsNullOrWhiteSpace(t.Interface) ? "bonded" : t.Interface, t.ColorHex,
                t.ContactMu, t.ContactKn, t.ContactKt,
                t.ContactIgnoreFrictionInit is null ? null : (t.ContactIgnoreFrictionInit.Value ? 1 : 0));
        foreach (var m in d.StructMembers)
            Ins(conn, "INSERT INTO struct_members(id,name,template_id,grp,edges_json,bond_edges_json,chain_json,fix_start,fix_end) VALUES($a,$b,$c,$d,$e,$f,$g,$h,$i)",
                m.Id, m.Name, m.TemplateId, m.Group, m.EdgesJson, m.BondEdgesJson, m.ChainJson, m.FixStart, m.FixEnd);
        Exec(conn, "DELETE FROM mesh_controls");
        foreach (var r in d.Regions.Where(r => r.MeshLc != null || r.MeshElement != null || r.MeshGroup != null))
            Ins(conn, "INSERT INTO mesh_controls(kind,target_id,lc,element_type,mesh_group) VALUES('face',$a,$b,$c,$d)", r.Id, r.MeshLc, r.MeshElement, r.MeshGroup);
        foreach (var e in d.Edges.Where(e => e.HasSeed))
            Ins(conn, "INSERT INTO mesh_controls(kind,target_id,seed_count,seed_size,seed_bias) VALUES('seed',$a,$b,$c,$d)", e.Id, e.SeedCount, e.SeedSize, e.SeedBias);
    }

    private static void SaveMeshMapRows(SqliteConnection conn, IEnumerable<GeoMeshMap> rows)
    {
        foreach (var m in rows)
            Ins(conn, "INSERT OR REPLACE INTO geo_mesh_map(dim,geo_id,node_count,node_ids_json) VALUES($a,$b,$c,$d)", m.Dim, m.GeoId, m.NodeCount, m.NodeIdsJson);
    }

    /// <summary>剖分后单独刷新网格映射表。</summary>
    public void SaveMeshMap(ProjectData d)
    {
        using var conn = Open(d.DbPath);
        using var tx = conn.BeginTransaction();
        EnsureGeo2DDatabase(conn, d.DbPath);
        Exec(conn, GeoSql);
        EnsureMeshTables(conn);
        Exec(conn, "DELETE FROM geo_mesh_map");
        SaveMeshMapRows(conn, d.MeshMap);
        tx.Commit();
    }

    /// <summary>读取 FE 网格三表（mesh_nodes / mesh_elements / mesh_edge_segs）；表不存在时先确保创建。</summary>
    public MeshTablesData LoadMeshTables(string dbOrFolderPath)
    {
        var dbPath = ResolveDbPath(dbOrFolderPath);
        using var conn = Open(dbPath);
        EnsureGeo2DDatabase(conn, dbPath);
        Exec(conn, GeoSql);
        EnsureMeshTables(conn);
        return ReadMeshTables(conn);
    }

    /// <summary>整表替换写入 FE 网格三表（不改 geo_mesh_map，不进 Undo）。</summary>
    public void SaveMeshTables(string dbOrFolderPath, MeshTablesData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var dbPath = ResolveDbPath(dbOrFolderPath);
        using var conn = Open(dbPath);
        using var tx = conn.BeginTransaction();
        EnsureGeo2DDatabase(conn, dbPath);
        Exec(conn, GeoSql);
        EnsureMeshTables(conn);
        WriteMeshTables(conn, data);
        tx.Commit();
    }

    /// <summary>清空 FE 网格三表（保留 geo_mesh_map）。</summary>
    public void ClearMeshTables(string dbOrFolderPath)
    {
        var dbPath = ResolveDbPath(dbOrFolderPath);
        using var conn = Open(dbPath);
        using var tx = conn.BeginTransaction();
        EnsureGeo2DDatabase(conn, dbPath);
        EnsureMeshTables(conn);
        Exec(conn, "DELETE FROM mesh_edge_segs");
        Exec(conn, "DELETE FROM mesh_elements");
        Exec(conn, "DELETE FROM mesh_nodes");
        tx.Commit();
    }

    /// <summary>从 MeshGeometryData 组装入库行（本步仅转换；真正落库留给后续 Import）。</summary>
    public static MeshTablesData FromMeshGeometry(MeshGeometryData mesh, IReadOnlyDictionary<long, string?>? regionMeshGroup = null)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        var data = new MeshTablesData();
        foreach (var (id, xyz) in mesh.Nodes.OrderBy(kv => kv.Key))
            data.Nodes.Add(new MeshNodeRow { Id = id, X = xyz.X, Y = xyz.Y });

        for (int i = 0; i < mesh.Elements.Count; i++)
        {
            var el = mesh.Elements[i];
            int? entity = i < mesh.ElementEntities.Count ? mesh.ElementEntities[i] : null;
            long? regionId = null;
            string? group = null;
            if (entity is int et && mesh.SurfaceRegion.TryGetValue(et, out var rid))
            {
                regionId = rid;
                if (regionMeshGroup != null && regionMeshGroup.TryGetValue(rid, out var g))
                    group = g;
            }
            data.Elements.Add(new MeshElementRow
            {
                Id = i + 1,
                ElemType = el.D is null ? "tri" : "quad",
                N1 = el.A,
                N2 = el.B,
                N3 = el.C,
                N4 = el.D,
                EntityTag = entity,
                RegionId = regionId,
                MeshGroup = group
            });
        }

        for (int i = 0; i < mesh.Edges.Count; i++)
        {
            var e = mesh.Edges[i];
            data.EdgeSegs.Add(new MeshEdgeSegRow { Id = i + 1, N1 = e.A, N2 = e.B });
        }
        return data;
    }

    /// <summary>
    /// 按 entity_map 的边→节点有序列表，给边段填 geo_edge_id/seq；
    /// 仅当无序节点对出现在某几何边相邻节点中时填写，否则保持 null（不硬编）。
    /// </summary>
    public static void AssignEdgeSegGeoIds(
        MeshTablesData data,
        IReadOnlyDictionary<long, IReadOnlyList<int>> geoEdgeNodes)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (geoEdgeNodes == null || geoEdgeNodes.Count == 0) return;

        var hit = new Dictionary<(int A, int B), (long GeoId, int Seq)>();
        foreach (var (geoId, nodes) in geoEdgeNodes)
        {
            if (nodes == null || nodes.Count < 2) continue;
            for (int i = 0; i + 1 < nodes.Count; i++)
            {
                int a = nodes[i], b = nodes[i + 1];
                if (a == b) continue;
                var key = a < b ? (a, b) : (b, a);
                if (!hit.ContainsKey(key))
                    hit[key] = (geoId, i);
            }
        }

        foreach (var seg in data.EdgeSegs)
        {
            var key = seg.N1 < seg.N2 ? (seg.N1, seg.N2) : (seg.N2, seg.N1);
            if (hit.TryGetValue(key, out var info))
            {
                seg.GeoEdgeId = info.GeoId;
                seg.Seq = info.Seq;
                var chain = geoEdgeNodes[info.GeoId];
                seg.N1 = chain[info.Seq];
                seg.N2 = chain[info.Seq + 1];
            }
        }
    }

    /// <summary>
    /// 剖分完成后入库：读 msh（或用已读 MeshGeometryData）→ mesh_nodes/elements/edge_segs + geo_mesh_map。
    /// 映射和网格三表在同一事务中替换，提交后才发布内存映射。
    /// </summary>
    /// <returns>写入的网格表行数摘要（节点/单元/边段）；无 msh 文件时返回 null。</returns>
    public (int Nodes, int Elements, int EdgeSegs, int MeshMapRows)? ImportMeshAfterMeshing(
        ProjectData project, string mshPath, MeshGeometryData? preloaded = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (string.IsNullOrWhiteSpace(mshPath) || !File.Exists(mshPath))
            return null;

        MeshGeometryData mesh;
        try { mesh = preloaded ?? new GmshMeshReader().Read(mshPath); }
        catch (Exception ex)
        {
            throw new InvalidDataException("网格文件无法读取：" + mshPath + "（" + ex.Message + "）", ex);
        }
        ValidateImportedMesh(mesh);

        var raw = GmshMeshReader.ReadEntityMapRaw(mshPath);
        var map = new List<GeoMeshMap>();
        if (raw != null)
        {
            foreach (var (key, dim) in new[] { ("points", 0), ("edges", 1), ("regions", 2) })
            {
                if (!raw.TryGetValue(key, out var dict)) continue;
                foreach (var kv in dict)
                {
                    if (!long.TryParse(kv.Key, out var geoId) || kv.Value.Any(n => !mesh.Nodes.ContainsKey(n)))
                        throw new InvalidDataException($"网格映射 {key}/{kv.Key} 与当前网格不一致。");
                    map.Add(new GeoMeshMap
                    {
                        Dim = dim,
                        GeoId = geoId,
                        NodeCount = kv.Value.Count,
                        NodeIdsJson = System.Text.Json.JsonSerializer.Serialize(kv.Value)
                    });
                }
            }
            MeshControlService.BuildGroupMap(project, map);
        }

        var groups = project.Regions.ToDictionary(r => r.Id, r => r.MeshGroup);
        var tables = FromMeshGeometry(mesh, groups);
        if (raw != null && raw.TryGetValue("edges", out var edges) && edges.Count > 0)
        {
            var edgeNodes = new Dictionary<long, IReadOnlyList<int>>();
            foreach (var kv in edges)
                if (long.TryParse(kv.Key, out var eid))
                    edgeNodes[eid] = kv.Value;
            AssignEdgeSegGeoIds(tables, edgeNodes);
        }
        using var conn = Open(project.DbPath);
        using var tx = conn.BeginTransaction();
        EnsureGeo2DDatabase(conn, project.DbPath);
        Exec(conn, GeoSql);
        EnsureMeshTables(conn);
        Exec(conn, "DELETE FROM geo_mesh_map");
        SaveMeshMapRows(conn, map);
        WriteMeshTables(conn, tables);
        tx.Commit();
        project.MeshMap = map;
        return (tables.Nodes.Count, tables.Elements.Count, tables.EdgeSegs.Count, map.Count);
    }

    /// <summary>导入失败时保留旧网格，避免写入断开的单元、缺失的节点或无效坐标。</summary>
    private static void ValidateImportedMesh(MeshGeometryData mesh)
    {
        if (mesh.NodeCount == 0 || mesh.ElementCount == 0)
            throw new InvalidDataException("剖分未产生有效的二维单元。");
        foreach (var (id, p) in mesh.Nodes)
            if (!double.IsFinite(p.X) || !double.IsFinite(p.Y))
                throw new InvalidDataException($"网格节点 {id} 的坐标无效。");
        for (var i = 0; i < mesh.Elements.Count; i++)
        {
            var (a, b, c, d) = mesh.Elements[i];
            if (!mesh.Nodes.ContainsKey(a) || !mesh.Nodes.ContainsKey(b) || !mesh.Nodes.ContainsKey(c)
                || a == b || b == c || a == c
                || (d is int n && (!mesh.Nodes.ContainsKey(n) || n == a || n == b || n == c)))
                throw new InvalidDataException($"网格单元 {i + 1} 引用了缺失或重复的节点。");
        }
        foreach (var (a, b) in mesh.Edges)
            if (a == b || !mesh.Nodes.ContainsKey(a) || !mesh.Nodes.ContainsKey(b))
                throw new InvalidDataException($"网格边段 {a}–{b} 引用了缺失或重复的节点。");
    }

    private static MeshTablesData ReadMeshTables(SqliteConnection conn)
    {
        var data = new MeshTablesData();
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "SELECT id,x,y FROM mesh_nodes ORDER BY id";
            using var r = c.ExecuteReader();
            while (r.Read())
                data.Nodes.Add(new MeshNodeRow { Id = r.GetInt32(0), X = r.GetDouble(1), Y = r.GetDouble(2) });
        }
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "SELECT id,elem_type,n1,n2,n3,n4,entity_tag,region_id,mesh_group FROM mesh_elements ORDER BY id";
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                data.Elements.Add(new MeshElementRow
                {
                    Id = r.GetInt32(0),
                    ElemType = r.GetString(1),
                    N1 = r.GetInt32(2),
                    N2 = r.GetInt32(3),
                    N3 = r.GetInt32(4),
                    N4 = r.IsDBNull(5) ? null : r.GetInt32(5),
                    EntityTag = r.IsDBNull(6) ? null : r.GetInt32(6),
                    RegionId = r.IsDBNull(7) ? null : r.GetInt64(7),
                    MeshGroup = r.IsDBNull(8) ? null : r.GetString(8)
                });
            }
        }
        using (var c = conn.CreateCommand())
        {
            c.CommandText = "SELECT id,n1,n2,geo_edge_id,seq FROM mesh_edge_segs ORDER BY id";
            using var r = c.ExecuteReader();
            while (r.Read())
            {
                data.EdgeSegs.Add(new MeshEdgeSegRow
                {
                    Id = r.GetInt32(0),
                    N1 = r.GetInt32(1),
                    N2 = r.GetInt32(2),
                    GeoEdgeId = r.IsDBNull(3) ? null : r.GetInt64(3),
                    Seq = r.IsDBNull(4) ? null : r.GetInt32(4)
                });
            }
        }
        return data;
    }

    private static void WriteMeshTables(SqliteConnection conn, MeshTablesData data)
    {
        Exec(conn, "DELETE FROM mesh_edge_segs");
        Exec(conn, "DELETE FROM mesh_elements");
        Exec(conn, "DELETE FROM mesh_nodes");
        foreach (var n in data.Nodes)
            Ins(conn, "INSERT INTO mesh_nodes(id,x,y) VALUES($a,$b,$c)", n.Id, n.X, n.Y);
        foreach (var e in data.Elements)
            Ins(conn, "INSERT INTO mesh_elements(id,elem_type,n1,n2,n3,n4,entity_tag,region_id,mesh_group) VALUES($a,$b,$c,$d,$e,$f,$g,$h,$i)",
                e.Id, e.ElemType, e.N1, e.N2, e.N3, e.N4, e.EntityTag, e.RegionId, e.MeshGroup);
        foreach (var s in data.EdgeSegs)
            Ins(conn, "INSERT INTO mesh_edge_segs(id,n1,n2,geo_edge_id,seq) VALUES($a,$b,$c,$d,$e)",
                s.Id, s.N1, s.N2, s.GeoEdgeId, s.Seq);
    }


    private static void Ins(SqliteConnection conn, string sql, params object?[] vals)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        for (int i = 0; i < vals.Length; i++) cmd.Parameters.AddWithValue("$" + (char)('a' + i), vals[i] ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    private const string RefinementSql = """
        CREATE TABLE IF NOT EXISTS mesh_refinements (
            id     INTEGER PRIMARY KEY AUTOINCREMENT,
            target TEXT NOT NULL DEFAULT 'edge',
            name   TEXT NOT NULL,
            lc     REAL NOT NULL
        );
        """;

    private static List<MeshRefinementModel> ReadRefinements(SqliteConnection conn)
    {
        var list = new List<MeshRefinementModel>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,target,name,lc FROM mesh_refinements ORDER BY id";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new MeshRefinementModel { Id = r.GetInt64(0), Target = r.GetString(1), Name = r.GetString(2), Lc = r.GetDouble(3) });
        return list;
    }

    public static string ResolveDbPath(string dbOrFolderPath)
    {
        if (Directory.Exists(dbOrFolderPath))
            return Path.Combine(dbOrFolderPath, "project.db");
        return dbOrFolderPath;
    }

    /// <summary>全表重写前留一份 bak。最多每分钟一次，避免每次编辑都复制大库。</summary>
    private static void TryBackup(string dbPath)
    {
        try
        {
            var full = Path.GetFullPath(dbPath);
            if (!File.Exists(full)) return;
            var now = DateTime.UtcNow;
            lock (BackupAt)
            {
                if (BackupAt.TryGetValue(full, out var at) && now - at < TimeSpan.FromSeconds(60))
                    return;
            }
            File.Copy(full, full + ".bak", overwrite: true);
            lock (BackupAt)
                BackupAt[full] = now;
        }
        catch
        {
            // 备份失败不阻断保存；事务本身仍会回滚未提交的重写。
        }
    }

    private static readonly Dictionary<string, DateTime> BackupAt = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>拒绝把任意 SQLite 文件当成工程并执行建表/改表。</summary>
    private static void EnsureGeo2DDatabase(SqliteConnection conn, string dbPath)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='meta' LIMIT 1";
        if (cmd.ExecuteScalar() is null)
            throw new InvalidDataException("不是 OpenStrata2D 工程数据库（缺少 meta 表）：" + dbPath);
    }

    private static SqliteConnection Open(string dbPath)
    {
        if (string.IsNullOrWhiteSpace(dbPath))
            throw new InvalidOperationException("工程数据库路径为空。");
        var full = Path.GetFullPath(dbPath);
        var cs = new SqliteConnectionStringBuilder
        {
            DataSource = full,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false
        }.ToString();
        var conn = new SqliteConnection(cs);
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys = ON;";
        pragma.ExecuteNonQuery();
        return conn;
    }

    private static void Exec(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void AddNullable(SqliteCommand cmd, string name, object? value)
    {
        cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
    }

    private static List<MetaEntry> ReadMeta(SqliteConnection conn)
    {
        var list = new List<MetaEntry>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT key, value FROM meta ORDER BY key";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            list.Add(new MetaEntry { Key = r.GetString(0), Value = r.GetString(1) });
        return list;
    }

    private static List<MaterialModel> ReadMaterials(SqliteConnection conn)
    {
        var list = new List<MaterialModel>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,name,type,E,nu,rho,c,phi,psi,element_family,notes FROM materials ORDER BY id";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new MaterialModel
            {
                Id = r.GetInt64(0),
                Name = r.GetString(1),
                Type = r.GetString(2),
                E = GetNullDouble(r, 3),
                Nu = GetNullDouble(r, 4),
                Rho = GetNullDouble(r, 5),
                C = GetNullDouble(r, 6),
                Phi = GetNullDouble(r, 7),
                Psi = GetNullDouble(r, 8),
                ElementFamily = r.IsDBNull(9) ? "quad" : r.GetString(9),
                Notes = GetNullString(r, 10)
            });
        }
        return list;
    }

    private static List<RegionModel> ReadRegions(SqliteConnection conn)
    {
        var list = new List<RegionModel>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,name,material_id,geom_type,x0,y0,width,height,polygon_json,water_table_y,notes FROM regions ORDER BY id";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new RegionModel
            {
                Id = r.GetInt64(0),
                Name = r.GetString(1),
                MaterialId = GetNullLong(r, 2),
                GeomType = r.GetString(3),
                X0 = GetNullDouble(r, 4),
                Y0 = GetNullDouble(r, 5),
                Width = GetNullDouble(r, 6),
                Height = GetNullDouble(r, 7),
                PolygonJson = GetNullString(r, 8),
                WaterTableY = GetNullDouble(r, 9),
                Notes = GetNullString(r, 10)
            });
        }
        return list;
    }

    private static List<BoundaryModel> ReadBoundaries(SqliteConnection conn)
    {
        var list = new List<BoundaryModel>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,name,edge,fix_ux,fix_uy,notes FROM boundaries ORDER BY id";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new BoundaryModel
            {
                Id = r.GetInt64(0),
                Name = r.GetString(1),
                Edge = r.GetString(2),
                FixUx = r.GetInt32(3),
                FixUy = r.GetInt32(4),
                Notes = GetNullString(r, 5)
            });
        }
        return list;
    }

    private static List<LoadModel> ReadLoads(SqliteConnection conn)
    {
        var list = new List<LoadModel>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,name,type,gx,gy,magnitude,region_id,notes FROM loads ORDER BY id";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new LoadModel
            {
                Id = r.GetInt64(0),
                Name = r.GetString(1),
                Type = r.GetString(2),
                Gx = GetNullDouble(r, 3),
                Gy = GetNullDouble(r, 4),
                Magnitude = GetNullDouble(r, 5),
                RegionId = GetNullLong(r, 6),
                Notes = GetNullString(r, 7)
            });
        }
        return list;
    }

    private static List<MeshSettingsModel> ReadMeshSettings(SqliteConnection conn)
    {
        var list = new List<MeshSettingsModel>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id,name,engine,lc,nx,ny,element_type,notes FROM mesh_settings ORDER BY id";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new MeshSettingsModel
            {
                Id = r.GetInt64(0),
                Name = r.GetString(1),
                Engine = r.GetString(2),
                Lc = r.GetDouble(3),
                Nx = GetNullInt(r, 4),
                Ny = GetNullInt(r, 5),
                ElementType = r.GetString(6),
                Notes = GetNullString(r, 7)
            });
        }
        return list;
    }

private static double ParseMetaDouble(ProjectData d, string key, double fallback)
    {
        var v = d.Meta.FirstOrDefault(m => m.Key == key)?.Value;
        return double.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x) ? x : fallback;
    }

    private static double? GetNullDouble(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetDouble(i);
    private static long? GetNullLong(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt64(i);
    private static int? GetNullInt(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt32(i);
    private static string? GetNullString(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}
