namespace Geo2D.App.Models;

/// <summary>几何点（稳定 ID，表 geo_points）。</summary>
public sealed class GeoPoint
{
    public long Id { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public string? Name { get; set; }
}

/// <summary>几何边（表 geo_edges）。Kind: line | arc | spline（预留）。
/// arc：从 StartId 到 EndId、圆心 (Cx,Cy) 的小于 180° 圆弧（逆/顺时针由三点自动决定，取短弧）。
/// spline：DataJson 存控制点 [[x,y],...]（第 1 步不剖分，仅预留）。</summary>
public sealed class GeoEdge
{
    public long Id { get; set; }
    public string Kind { get; set; } = "line";
    public long StartId { get; set; }
    public long EndId { get; set; }
    public double? Cx { get; set; }
    public double? Cy { get; set; }
    public string? DataJson { get; set; }
    public string? Name { get; set; }
    /// <summary>线来源：null/region = 区域参数自动生成（无引用时回收）；draw = 鼠标/键盘绘制；dxf = DXF 导入；edit = 编辑产生。
    /// 非 region 来源的线是独立几何实体，即使不属于任何区域也会保留（第 3 步“线生成面”的输入）。</summary>
    public string? Source { get; set; }
    /// <summary>图层（DXF 图层名或用户图层）。</summary>
    public string? Layer { get; set; }
    // ---- 线上播种（第 4 步，表 mesh_controls kind=seed）
    /// <summary>分段数（优先于 SeedSize）。</summary>
    public int? SeedCount { get; set; }
    /// <summary>按尺寸播种：分段数 = ceil(长度 / 尺寸)。</summary>
    public double? SeedSize { get; set; }
    /// <summary>偏置：相邻段长度公比（Gmsh Progression，沿起点→终点；1 或 null = 均匀）。</summary>
    public double? SeedBias { get; set; }
    public bool HasSeed => SeedCount is > 0 || SeedSize is > 0;
}

/// <summary>闭合环（表 geo_loops）。Role: outer | hole。EdgesJson: 有向边 ID 序列，负号表示反向。</summary>
public sealed class GeoLoop
{
    public long Id { get; set; }
    public long RegionId { get; set; }
    public string Role { get; set; } = "outer";
    public int Seq { get; set; }
    public string EdgesJson { get; set; } = "[]";
}

/// <summary>嵌入线（表 geo_embedded_lines）。Kind=embed：面内的线参与剖分（网格节点落在线上，第 4 步）；beam/truss 预留给第 5 步结构单元。</summary>
public sealed class GeoEmbeddedLine
{
    public long Id { get; set; }
    public long EdgeId { get; set; }
    public long? RegionId { get; set; }
    public string Kind { get; set; } = "beam";
    public string? PropsJson { get; set; }
}

/// <summary>剖分后几何实体→网格节点映射（表 geo_mesh_map）。Dim: 0 点 / 1 边 / 2 区域 / 3 网格组（GeoId = 组序号，按组名排序，从 1 起）。</summary>
public sealed class GeoMeshMap
{
    public int Dim { get; set; }
    public long GeoId { get; set; }
    public int NodeCount { get; set; }
    public string NodeIdsJson { get; set; } = "[]";
}

/// <summary>有限元节点（表 mesh_nodes），对应 MeshGeometryData.Nodes。</summary>
public sealed class MeshNodeRow
{
    public int Id { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
}

/// <summary>二维面单元（表 mesh_elements），对应 MeshGeometryData.Elements / ElementEntities / SurfaceRegion。</summary>
public sealed class MeshElementRow
{
    public int Id { get; set; }
    /// <summary>单元类型：tri | quad。</summary>
    public string ElemType { get; set; } = "quad";
    public int N1 { get; set; }
    public int N2 { get; set; }
    public int N3 { get; set; }
    /// <summary>四边形第四节点；三角形为 null。</summary>
    public int? N4 { get; set; }
    /// <summary>Gmsh 面实体 tag（ElementEntities）。</summary>
    public int? EntityTag { get; set; }
    /// <summary>所属几何区域 Id（SurfaceRegion 解析）。</summary>
    public long? RegionId { get; set; }
    /// <summary>网格组名快照（来自区域 mesh_controls）；可空。</summary>
    public string? MeshGroup { get; set; }
}

/// <summary>网格边段（表 mesh_edge_segs），服务边界约束与 1D 耦合。</summary>
public sealed class MeshEdgeSegRow
{
    public int Id { get; set; }
    public int N1 { get; set; }
    public int N2 { get; set; }
    /// <summary>所属几何边 Id；内部边或未映射时为 null。</summary>
    public long? GeoEdgeId { get; set; }
    /// <summary>沿几何边次序；无序时为 null。</summary>
    public int? Seq { get; set; }
}

/// <summary>三张网格表的读写载体（不进 UndoService / ProjectData 快照）。</summary>
public sealed class MeshTablesData
{
    public List<MeshNodeRow> Nodes { get; set; } = new();
    public List<MeshElementRow> Elements { get; set; } = new();
    public List<MeshEdgeSegRow> EdgeSegs { get; set; } = new();
}
