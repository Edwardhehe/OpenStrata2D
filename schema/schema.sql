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
    k0              REAL,
    k               REAL,
    props_json      TEXT,
    color_hex       TEXT,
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
    water_line    TEXT,
    layer         TEXT,
    face_prop_id  INTEGER,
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
    id          INTEGER PRIMARY KEY AUTOINCREMENT,
    name        TEXT NOT NULL UNIQUE,
    type        TEXT NOT NULL DEFAULT 'gravity',
    gx          REAL DEFAULT 0.0,
    gy          REAL DEFAULT -9.81,
    magnitude   REAL,
    region_id   INTEGER REFERENCES regions(id),
    notes       TEXT,
    case_id     INTEGER,
    target      TEXT,
    target_kind TEXT,
    target_id   INTEGER,
    q1          REAL,
    q2          REAL,
    direction   TEXT,
    dx          REAL,
    dy          REAL,
    fx          REAL,
    fy          REAL,
    kh          REAL,
    kv          REAL,
    water_y     REAL,
    gamma_w     REAL,
    box_x0      REAL,
    box_y0      REAL,
    box_x1      REAL,
    box_y1      REAL,
    grp         TEXT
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

CREATE TABLE IF NOT EXISTS stage_sets (
    id          INTEGER PRIMARY KEY AUTOINCREMENT,
    name        TEXT,
    seq         INTEGER,
    group_type  TEXT NOT NULL DEFAULT 'stress',
    notes       TEXT
);

CREATE TABLE IF NOT EXISTS stages (
    id           INTEGER PRIMARY KEY AUTOINCREMENT,
    name         TEXT,
    seq          INTEGER,
    description  TEXT,
    reset_disp   INTEGER NOT NULL DEFAULT 0,
    water_y      REAL,
    steps        INTEGER,
    notes        TEXT,
    seepage      INTEGER NOT NULL DEFAULT 0,
    srm          INTEGER NOT NULL DEFAULT 0,
    sam          INTEGER NOT NULL DEFAULT 0,
    sub_type     TEXT,
    stage_set_id INTEGER,
    ldf_json     TEXT
);

CREATE TABLE IF NOT EXISTS stage_items (
    stage_id    INTEGER NOT NULL,
    seq         INTEGER NOT NULL DEFAULT 0,
    kind        TEXT NOT NULL,
    target_id   INTEGER,
    target_name TEXT,
    action      TEXT NOT NULL,
    value       REAL,
    data        TEXT
);

CREATE TABLE IF NOT EXISTS constraints (
    id           INTEGER PRIMARY KEY,
    name         TEXT NOT NULL,
    target       TEXT NOT NULL,
    target_kind  TEXT NOT NULL,
    target_id    INTEGER,
    type         TEXT NOT NULL,
    ux           REAL,
    uy           REAL,
    kx           REAL,
    ky           REAL,
    case_id      INTEGER,
    box_x0       REAL,
    box_y0       REAL,
    box_x1       REAL,
    box_y1       REAL,
    notes        TEXT,
    grp          TEXT,
    spring_frame TEXT
);

CREATE TABLE IF NOT EXISTS load_cases (
    id           INTEGER PRIMARY KEY,
    name         TEXT NOT NULL,
    stage        INTEGER NOT NULL DEFAULT 1,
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
    box_x0      REAL,
    box_y0      REAL,
    box_x1      REAL,
    box_y1      REAL,
    notes       TEXT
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

-- 几何内核表
CREATE TABLE IF NOT EXISTS geo_points (
    id   INTEGER PRIMARY KEY,
    x    REAL NOT NULL,
    y    REAL NOT NULL,
    name TEXT
);

CREATE TABLE IF NOT EXISTS geo_edges (
    id        INTEGER PRIMARY KEY,
    kind      TEXT NOT NULL DEFAULT 'line',
    start_id  INTEGER NOT NULL,
    end_id    INTEGER NOT NULL,
    cx        REAL,
    cy        REAL,
    data_json TEXT,
    name      TEXT,
    source    TEXT,
    layer     TEXT
);

CREATE TABLE IF NOT EXISTS geo_loops (
    id         INTEGER PRIMARY KEY,
    region_id  INTEGER NOT NULL,
    role       TEXT NOT NULL DEFAULT 'outer',
    seq        INTEGER NOT NULL DEFAULT 0,
    edges_json TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS geo_embedded_lines (
    id         INTEGER PRIMARY KEY,
    edge_id    INTEGER NOT NULL,
    region_id  INTEGER,
    kind       TEXT NOT NULL DEFAULT 'beam',
    props_json TEXT
);

CREATE TABLE IF NOT EXISTS struct_sections (
    id        INTEGER PRIMARY KEY,
    name      TEXT NOT NULL,
    type      TEXT NOT NULL,
    d         REAL,
    t         REAL,
    b         REAL,
    h         REAL,
    spacing   REAL NOT NULL DEFAULT 1,
    a         REAL NOT NULL DEFAULT 0,
    i         REAL NOT NULL DEFAULT 0,
    per_meter INTEGER NOT NULL DEFAULT 0
);

CREATE TABLE IF NOT EXISTS face_props (
    id          INTEGER PRIMARY KEY,
    name        TEXT NOT NULL,
    material_id INTEGER,
    color_hex   TEXT
);

CREATE TABLE IF NOT EXISTS struct_members (
    id              INTEGER PRIMARY KEY,
    name            TEXT NOT NULL,
    template_id     INTEGER NOT NULL,
    grp             TEXT,
    edges_json      TEXT NOT NULL DEFAULT '[]',
    bond_edges_json TEXT NOT NULL DEFAULT '[]',
    chain_json      TEXT,
    fix_start       TEXT NOT NULL DEFAULT 'free',
    fix_end         TEXT NOT NULL DEFAULT 'free'
);

CREATE TABLE IF NOT EXISTS mesh_controls (
    kind         TEXT NOT NULL,
    target_id    INTEGER NOT NULL,
    lc           REAL,
    element_type TEXT,
    mesh_group   TEXT,
    seed_count   INTEGER,
    seed_size    REAL,
    seed_bias    REAL,
    PRIMARY KEY (kind, target_id)
);

-- 几何实体 → 网格节点映射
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

