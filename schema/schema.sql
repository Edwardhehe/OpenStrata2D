-- Geo2D Phase 0 SQLite schema
-- Units: SI (m, N, Pa) by default; see meta table
-- Encoding: UTF-8

PRAGMA foreign_keys = ON;

CREATE TABLE IF NOT EXISTS meta (
    key   TEXT PRIMARY KEY NOT NULL,
    value TEXT NOT NULL
);

-- materials: ElasticIsotropic, MohrCoulomb, HardeningSoil. Legacy DruckerPrager rows may remain; solve rejects them.
-- element_family: 'quad' (default) | 'QuadUP' (placeholder)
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

-- Phase 2+ placeholders (EMPTY)
CREATE TABLE IF NOT EXISTS stage_sets (
    id          INTEGER PRIMARY KEY AUTOINCREMENT,
    name        TEXT,
    seq         INTEGER,
    group_type  TEXT NOT NULL DEFAULT 'stress',
    notes       TEXT
);

CREATE TABLE IF NOT EXISTS stages (
    id          INTEGER PRIMARY KEY AUTOINCREMENT,
    name        TEXT,
    seq         INTEGER,
    description TEXT
);

-- 稳态渗流第一期：材料列 materials.k + 阶段 stages.seepage；本表仍为占位（未用）
CREATE TABLE IF NOT EXISTS seepage (
    id          INTEGER PRIMARY KEY AUTOINCREMENT,
    name        TEXT,
    description TEXT
);

-- 分析工况：求解类型 + 阶段组，或激活的网格/边界/荷载组
CREATE TABLE IF NOT EXISTS analysis_cases (
    id                INTEGER PRIMARY KEY,
    name              TEXT NOT NULL,
    notes             TEXT,
    solution_type     TEXT NOT NULL DEFAULT 'static',
    stage_set_id      INTEGER,
    mesh_groups       TEXT,
    bound_groups      TEXT,
    load_groups       TEXT,
    independent_loads INTEGER NOT NULL DEFAULT 0,
    conv_test         TEXT,
    conv_tol          REAL,
    conv_iter         INTEGER,
    init_method       TEXT,
    srm_initial       REAL,
    srm_increment     REAL,
    srm_resolution    REAL,
    srm_max           REAL,
    eigen_modes       INTEGER,
    eigen_mass        TEXT,
    srm_u_limit       REAL,
    load_steps        INTEGER
);

-- 边坡稳定 SRM 第一期：参数存 meta（srm_*）+ analysis_mode=srm；本表仍为占位
CREATE TABLE IF NOT EXISTS strength_reduction (
    id          INTEGER PRIMARY KEY AUTOINCREMENT,
    name        TEXT,
    description TEXT
);

-- 几何实体 → 网格节点映射（运行时 ProjectDbService.GeoSql 已有；补进 schema 对齐）
CREATE TABLE IF NOT EXISTS geo_mesh_map (
    dim           INTEGER NOT NULL,           -- 0 点 / 1 边 / 2 区域 / 3 网格组
    geo_id        INTEGER NOT NULL,
    node_count    INTEGER NOT NULL,
    node_ids_json TEXT NOT NULL,
    PRIMARY KEY (dim, geo_id)
);

-- FE 节点（来自 GmshMeshReader / MeshGeometryData.Nodes）
CREATE TABLE IF NOT EXISTS mesh_nodes (
    id INTEGER PRIMARY KEY,
    x  REAL NOT NULL,
    y  REAL NOT NULL
);

-- 二维面单元（Elements + ElementEntities + SurfaceRegion；材料经 region_id 关联）
CREATE TABLE IF NOT EXISTS mesh_elements (
    id         INTEGER PRIMARY KEY,
    elem_type  TEXT NOT NULL,              -- tri | quad
    n1         INTEGER NOT NULL,
    n2         INTEGER NOT NULL,
    n3         INTEGER NOT NULL,
    n4         INTEGER,                   -- NULL=三角形
    entity_tag INTEGER,                   -- Gmsh 面实体 tag
    region_id  INTEGER,                   -- 几何区域
    mesh_group TEXT                       -- 网格组名快照（可空）
);

-- 网格边段（边界 / 1D 耦合）；geo_edge_id+seq 有序落在几何边上
CREATE TABLE IF NOT EXISTS mesh_edge_segs (
    id          INTEGER PRIMARY KEY,
    n1          INTEGER NOT NULL,
    n2          INTEGER NOT NULL,
    geo_edge_id INTEGER,
    seq         INTEGER
);

-- 结构构件模板（运行时表以 ProjectDbService 为准；此处与之对齐，含零厚度接触列）
CREATE TABLE IF NOT EXISTS struct_templates (
    id INTEGER PRIMARY KEY, name TEXT NOT NULL, type TEXT NOT NULL,
    e REAL NOT NULL, d REAL, t REAL, a REAL, i REAL, spacing REAL NOT NULL DEFAULT 1,
    prestress REAL, element TEXT, k REAL, free_length REAL,
    section_id INTEGER, material_id INTEGER, iface TEXT, color_hex TEXT,
    contact_mu REAL, contact_kn REAL, contact_kt REAL, contact_mu0_init INTEGER
);

