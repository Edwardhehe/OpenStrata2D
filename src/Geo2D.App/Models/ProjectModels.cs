using System.Text.Json.Serialization;

namespace Geo2D.App.Models;

public sealed class MetaEntry
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}

public sealed class MaterialModel
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = "ElasticIsotropic";
    public double? E { get; set; }
    public double? Nu { get; set; }
    public double? Rho { get; set; }
    public double? C { get; set; }
    public double? Phi { get; set; }
    public double? Psi { get; set; }
    /// <summary>静止侧压力系数（K0 法初始地应力）；空 = 1−sinφ（无 φ 的弹性材料取 ν/(1−ν)）。</summary>
    public double? K0 { get; set; }
    /// <summary>渗透系数 k（m/s），稳态渗流用；空 = 求解时用默认 1e-5 并提示。</summary>
    public double? Permeability { get; set; }
    public string ElementFamily { get; set; } = "quad";
    /// <summary>扩展参数 JSON（HardeningSoil 的 E50/Eoed/Eur/m/pref/…）。</summary>
    public string? PropsJson { get; set; }
    public string? Notes { get; set; }
    /// <summary>显示色 #RRGGBB；空则按列表序自动分配。</summary>
    public string? ColorHex { get; set; }
}

/// <summary>二维属性。平面应变下面只绑定一种土材料。</summary>
public sealed class FaceProp
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public long? MaterialId { get; set; }
    /// <summary>显示色 #RRGGBB；空则按列表序自动分配。</summary>
    public string? ColorHex { get; set; }
}

public sealed class RegionModel
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public long? MaterialId { get; set; }
    /// <summary>二维属性 Id（GTS：网格组↔属性↔材料）。null=未赋属性。</summary>
    public long? FacePropId { get; set; }
    /// <summary>几何组（同 Edge.Layer）；与 MeshGroup 分离，勿把几何组名写入网格组。</summary>
    public string? Layer { get; set; }
    public string GeomType { get; set; } = "rectangle";
    public double? X0 { get; set; }
    public double? Y0 { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    public string? PolygonJson { get; set; }
    public double? WaterTableY { get; set; }
    /// <summary>测压线（折线 JSON [[x,y],…]；非空时优先于 WaterTableY，仅施工阶段分析使用，存档 10.7）。</summary>
    public string? WaterLineJson { get; set; }
    /// <summary>测压线编辑文本 x1,y1; x2,y2; …（空 = 无；格式错误抛出，表格显示校验错误）。</summary>
    [JsonIgnore]
    public string WaterLineText
    {
        get => Geo2D.App.Services.WaterService.Format(WaterLineJson);
        set => WaterLineJson = Geo2D.App.Services.WaterService.Normalize(value);
    }
    public string? Notes { get; set; }
    // ---- 网格控制（第 4 步，表 mesh_controls kind=face）
    /// <summary>面网格尺寸（null = 全局 lc）。</summary>
    public double? MeshLc { get; set; }
    /// <summary>面单元类型 quad | tri（null = 全局设置）。</summary>
    public string? MeshElement { get; set; }
    /// <summary>网格组名（null = 不分组）。</summary>
    public string? MeshGroup { get; set; }
}

public sealed class BoundaryModel
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Edge { get; set; } = "";
    public int FixUx { get; set; }
    public int FixUy { get; set; }
    public string? Notes { get; set; }
}

/// <summary>
/// 荷载（表 loads，第 2 步扩展列）。Type：
///   gravity       自重（gx, gy；水位以下浮重度）；Target = * 或 R&lt;id&gt;
///   body          区域体力系数 kh（+x）、kv（向下为正），F = k·ρgA
///   edge_pressure 边分布荷载 q1→q2（Pa，沿几何边起点→终点线性），Direction = normal（q&gt;0 压向土体）| global（Dx,Dy）
///   hydrostatic   边静水压力：WaterY 水位高程、GammaW 水重度（N/m³），法向压向土体
///   point_force   点集中力 Fx, Fy（N/m）；Target = P&lt;id&gt;
///   point_moment  集中力矩 Mz（Magnitude，N·m/m）；2D 仅 Mz
///   prestress     预应力（Magnitude，N/m）；目标 S&lt;memberId&gt;，仅桁架/梁；Apply 同步模板 Prestress
/// </summary>
public sealed class LoadModel
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = "gravity";
    public double? Gx { get; set; }
    public double? Gy { get; set; }
    public double? Magnitude { get; set; }
    public long? RegionId { get; set; }
    public string? Notes { get; set; }
    /// <summary>荷载组名（施工阶段按组激活/钝化；空 = 未编组）。</summary>
    public string? Group { get; set; }
    public long? CaseId { get; set; } = 1;
    /// <summary>E&lt;id&gt; / P&lt;id&gt; / R&lt;id&gt; / *</summary>
    public string Target { get; set; } = "*";
    public double? Q1 { get; set; }
    public double? Q2 { get; set; }
    public string Direction { get; set; } = "normal";
    public double? Dx { get; set; }
    public double? Dy { get; set; }
    public double? Fx { get; set; }
    public double? Fy { get; set; }
    public double? Kh { get; set; }
    public double? Kv { get; set; }
    public double? WaterY { get; set; }
    public double? GammaW { get; set; }
    /// <summary>Target=BOX 时框选网格节点范围。</summary>
    public double? BoxX0 { get; set; }
    public double? BoxY0 { get; set; }
    public double? BoxX1 { get; set; }
    public double? BoxY1 { get; set; }

    /// <summary>浅拷贝（字段均为值/字符串）。对话框工作副本用，避免直接改动已入库对象。</summary>
    public LoadModel Clone() => (LoadModel)MemberwiseClone();

    /// <summary>按 id 从 <paramref name="src"/> 抄回字段（不改 Id）。</summary>
    /// <param name="src">同类型的来源对象。</param>
    public void CopyFrom(LoadModel src)
    {
        Id = src.Id;
        Name = src.Name;
        Type = src.Type;
        Gx = src.Gx;
        Gy = src.Gy;
        Magnitude = src.Magnitude;
        RegionId = src.RegionId;
        Notes = src.Notes;
        Group = src.Group;
        CaseId = src.CaseId;
        Target = src.Target;
        Q1 = src.Q1;
        Q2 = src.Q2;
        Direction = src.Direction;
        Dx = src.Dx;
        Dy = src.Dy;
        Fx = src.Fx;
        Fy = src.Fy;
        Kh = src.Kh;
        Kv = src.Kv;
        WaterY = src.WaterY;
        GammaW = src.GammaW;
        BoxX0 = src.BoxX0;
        BoxY0 = src.BoxY0;
        BoxX1 = src.BoxX1;
        BoxY1 = src.BoxY1;
    }
}

/// <summary>
/// 约束（表 constraints，绑定几何 ID）。Type：fixed | fix_ux（水平滚动）| fix_uy（竖向滚动）| disp（强制位移 Ux/Uy，属于工况 CaseId）| spring（Kx/Ky：边为 N/m/m 按节点影响长度分配且不乘厚度，点/框为每节点 N/m）| line_spring（Kx/Ky 存全球基床系数 kh/kv，内部 N/m³）。
/// Target：E&lt;id&gt; / P&lt;id&gt; / BOX（坐标范围 BoxX0..BoxX1 × BoxY0..BoxY1 内的网格节点）。
/// </summary>
public sealed class ConstraintModel
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Target { get; set; } = "E1";
    public string Type { get; set; } = "fixed";
    public double? Ux { get; set; }
    public double? Uy { get; set; }
    public double? Kx { get; set; }
    public double? Ky { get; set; }
    public long? CaseId { get; set; }
    public double? BoxX0 { get; set; }
    public double? BoxY0 { get; set; }
    public double? BoxX1 { get; set; }
    public double? BoxY1 { get; set; }
    public string? Notes { get; set; }
    /// <summary>边界组名（施工阶段按组激活/钝化；空 = 未编组）。</summary>
    public string? Group { get; set; }
    /// <summary>线弹性方向列。第一期只有 global；列名 spring_frame，避免与荷载 direction 冲突。</summary>
    public string SpringFrame { get; set; } = "global";

    /// <summary>浅拷贝（字段均为值/字符串）。对话框工作副本用，避免直接改动已入库对象。</summary>
    public ConstraintModel Clone() => (ConstraintModel)MemberwiseClone();

    /// <summary>按 id 从 <paramref name="src"/> 抄回字段（不改 Id）。</summary>
    /// <param name="src">同类型的来源对象。</param>
    public void CopyFrom(ConstraintModel src)
    {
        Id = src.Id;
        Name = src.Name;
        Target = src.Target;
        Type = src.Type;
        Ux = src.Ux;
        Uy = src.Uy;
        Kx = src.Kx;
        Ky = src.Ky;
        CaseId = src.CaseId;
        BoxX0 = src.BoxX0;
        BoxY0 = src.BoxY0;
        BoxX1 = src.BoxX1;
        BoxY1 = src.BoxY1;
        Notes = src.Notes;
        Group = src.Group;
        SpringFrame = string.IsNullOrWhiteSpace(src.SpringFrame) ? "global" : src.SpringFrame;
    }
}

/// <summary>工况（表 load_cases）。Stage 预留多步加载（先自重再其它）。</summary>

/// <summary>
/// 渗流边界（对标 GTS「渗流边界」：节点水头 / 渗流面）。
/// 与力学 ConstraintModel 分表、分树节点；存库表 seepage_bcs。
/// Kind: nodal_head | seepage_face；HeadType: total=总水头 | pressure=压力水头（h=value+y）。
/// </summary>
public sealed class SeepageBcModel
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>nodal_head | seepage_face</summary>
    public string Kind { get; set; } = "nodal_head";
    public string Target { get; set; } = "E1";
    /// <summary>水头值（m）；渗流面可空。</summary>
    public double? Value { get; set; }
    /// <summary>total | pressure</summary>
    public string HeadType { get; set; } = "total";
    /// <summary>GTS：总水头&lt;位置水头时 Q=0（不施加该节点 Dirichlet）。</summary>
    public bool QZeroWhenBelow { get; set; }
    /// <summary>渗流边界组名（与力学边界组分开）。</summary>
    public string? Group { get; set; }
    public double? BoxX0 { get; set; }
    public double? BoxY0 { get; set; }
    public double? BoxX1 { get; set; }
    public double? BoxY1 { get; set; }
    public string? Notes { get; set; }

    /// <summary>浅拷贝（字段均为值/字符串）。对话框工作副本用，避免直接改动已入库对象。</summary>
    public SeepageBcModel Clone() => (SeepageBcModel)MemberwiseClone();

    /// <summary>按 id 从 <paramref name="src"/> 抄回字段（不改 Id）。</summary>
    /// <param name="src">同类型的来源对象。</param>
    public void CopyFrom(SeepageBcModel src)
    {
        Id = src.Id;
        Name = src.Name;
        Kind = src.Kind;
        Target = src.Target;
        Value = src.Value;
        HeadType = src.HeadType;
        QZeroWhenBelow = src.QZeroWhenBelow;
        Group = src.Group;
        BoxX0 = src.BoxX0;
        BoxY0 = src.BoxY0;
        BoxX1 = src.BoxX1;
        BoxY1 = src.BoxY1;
        Notes = src.Notes;
    }
}

/// <summary>
/// 分析工况。求解类型为施工阶段时只绑定施工阶段组；
/// 其它类型用网格组 / 边界组 / 荷载组的激活列表（JSON 字符串数组，空串键 = 未分组网格）。
/// </summary>
public sealed class AnalysisCaseModel
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string? Notes { get; set; }
    /// <summary>static | staged | srm | seepage | eigen</summary>
    public string SolutionType { get; set; } = "static";
    public long? StageSetId { get; set; }
    /// <summary>激活的网格组。null = 全部；"[]" = 一个都不激活。</summary>
    public string? MeshGroupsJson { get; set; }
    /// <summary>激活的边界组（渗流工况为渗流边界组）。</summary>
    public string? BoundGroupsJson { get; set; }
    /// <summary>激活的荷载组。渗流与施工阶段不使用。</summary>
    public string? LoadGroupsJson { get; set; }
    /// <summary>独立计算各荷载组（随工况保存；求解仍按已激活荷载组一次性计算）。</summary>
    public bool IndependentLoadGroups { get; set; }
    /// <summary>OpenSees 绝对收敛准则：NormUnbalance、NormDispIncr、EnergyIncr。</summary>
    public string ConvTest { get; set; } = "NormDispIncr";
    /// <summary>收敛容差。位移增量默认 0.0001。</summary>
    public double ConvTol { get; set; } = 0.0001;
    /// <summary>每荷载步最大迭代次数。</summary>
    public int ConvIter { get; set; } = 100;
    /// <summary>初始地应力：k0、gravity、none。空则求解时沿用工程当前值。</summary>
    public string? InitMethod { get; set; }
    public double? SrmInitialFactor { get; set; }
    public double? SrmFactorIncrement { get; set; }
    public double? SrmResolution { get; set; }
    public double? SrmMaxFactor { get; set; }
    /// <summary>强度折减位移软判据：最大位移超过该比例乘域高则判失稳。空则 0.05。</summary>
    public double? SrmULimitRatio { get; set; }
    /// <summary>非施工阶段静力的荷载步数。空则弹性与混区 1 步，摩尔-库仑 10 步。</summary>
    public int? LoadSteps { get; set; }
    public int? EigenNumModes { get; set; }
    /// <summary>consistent 或 lumped。</summary>
    public string? EigenMassModel { get; set; }
}

public sealed class LoadCaseModel
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public int Stage { get; set; } = 1;
    /// <summary>绑定的施工阶段组 Id（空 = 未绑组；对齐 GTS Analysis Case → Stage Set）。</summary>
    public long? StageSetId { get; set; }
    public string? Notes { get; set; }
}

/// <summary>组合（表 load_combos + load_combo_items）。ItemsText 形如 "C1*1.0 + C2*1.5"。</summary>
public sealed class LoadComboModel
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string ItemsText { get; set; } = "";

    public List<(long CaseId, double Factor)> ParseItems()
    {
        var list = new List<(long, double)>();
        foreach (var raw in ItemsText.Split(new[] { '+', ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var t = raw.Trim();
            if (t.Length == 0) continue;
            var parts = t.Split('*');
            var c = parts[0].Trim().TrimStart('C', 'c');
            var f = parts.Length > 1 ? double.Parse(parts[1].Trim(), System.Globalization.CultureInfo.InvariantCulture) : 1.0;
            list.Add((long.Parse(c), f));
        }
        return list;
    }
}

public sealed class MeshSettingsModel
{
    public long Id { get; set; }
    public string Name { get; set; } = "default";
    public string Engine { get; set; } = "auto";
    public double Lc { get; set; } = 1.0;
    public int? Nx { get; set; }
    public int? Ny { get; set; }
    public string ElementType { get; set; } = "quad";
    public string? Notes { get; set; }
}

public sealed class MeshRefinementModel
{
    public long Id { get; set; }
    /// <summary>region | edge</summary>
    public string Target { get; set; } = "edge";
    /// <summary>区域名；或边 bottom/top/left/right（包围盒边）、E&lt;id&gt;（几何边 ID）、几何边名称</summary>
    public string Name { get; set; } = "top";
    public double Lc { get; set; } = 0.5;
}

public sealed class ProjectData
{
    public string ProjectPath { get; set; } = "";
    public string DbPath { get; set; } = "";
    public List<MetaEntry> Meta { get; set; } = new();
    public List<MaterialModel> Materials { get; set; } = new();
    public List<RegionModel> Regions { get; set; } = new();
    public List<BoundaryModel> Boundaries { get; set; } = new();
    public List<LoadModel> Loads { get; set; } = new();
    public List<MeshSettingsModel> MeshSettings { get; set; } = new();
    public List<MeshRefinementModel> Refinements { get; set; } = new();
    // ---- 几何内核（第 1 步）
    public List<GeoPoint> Points { get; set; } = new();
    public List<GeoEdge> Edges { get; set; } = new();
    public List<GeoLoop> Loops { get; set; } = new();
    public List<GeoEmbeddedLine> EmbeddedLines { get; set; } = new();
    public List<GeoMeshMap> MeshMap { get; set; } = new();
    /// <summary>
    /// 分批剖分的用户选中面 ID；null = 全部面。
    /// 土材料门控只查这些选中面；写出 mesh 脚本时再 ∪ 已有 dim=2 网格面（共享边共节点）。脚本生成后清空。不落库。
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public List<long>? MeshRegionFilter { get; set; }
    // ---- 结构构件（第 5 步）
    public List<StructTemplate> StructTemplates { get; set; } = new();
    public List<StructSection> Sections { get; set; } = new();
    /// <summary>二维属性（名称 + 土材料）。赋给面时写入区域的材料。</summary>
    public List<FaceProp> FaceProps { get; set; } = new();
    public List<StructMember> StructMembers { get; set; } = new();
    // ---- 边界/荷载（第 2 步）
    public List<ConstraintModel> Constraints { get; set; } = new();
    /// <summary>渗流边界（节点水头/渗流面），与力学约束分开。</summary>
    public List<SeepageBcModel> SeepageBcs { get; set; } = new();
    public List<LoadCaseModel> Cases { get; set; } = new();
    public List<LoadComboModel> Combos { get; set; } = new();
    /// <summary>分析工况（求解类型 + 施工阶段组或激活的网格/边界/荷载组）。</summary>
    public List<AnalysisCaseModel> AnalysisCases { get; set; } = new();
    /// <summary>当前求解采用的分析工况；空 = 不按工况过滤组。</summary>
    public long? ActiveAnalysisCaseId { get; set; }
    /// <summary>all | case:N | combo:N（存 meta.solve_target）</summary>
    public string SolveTarget { get; set; } = "all";
    // ---- 施工阶段（第二期）
    /// <summary>施工阶段组 / Stage Set（GTS NX 施工阶段组）。</summary>
    public List<StageSetModel> StageSets { get; set; } = new();
    public List<StageModel> Stages { get; set; } = new();
    /// <summary>当前分析绑定的阶段组（meta.active_stage_group_id）。</summary>
    public long? SelectedStageSetId { get; set; }
    /// <summary>初始地应力方法 none | k0 | gravity（meta.init_method）</summary>
    public string InitMethod { get; set; } = "k0";
    /// <summary>static | staged | srm（meta.analysis_mode）。srm = GTS NX Slope Stability (SRM)。</summary>
    public string AnalysisMode { get; set; } = "static";
    /// <summary>SRM 初始安全系数（GTS：Initial Factor），默认 1.0；允许 < 1。</summary>
    public double SrmInitialFactor { get; set; } = 1.0;
    /// <summary>SRM 安全系数增量（GTS：Factor Increment）。</summary>
    public double SrmFactorIncrement { get; set; } = 0.1;
    /// <summary>SRM 安全系数精度（GTS：Resolution of Safety Factor）；0.05/0.01/0.005。</summary>
    public double SrmResolution { get; set; } = 0.01;
    /// <summary>SRM 搜索上限。</summary>
    public double SrmMaxFactor { get; set; } = 3.0;
    /// <summary>SRM 位移软判据，最大位移 / 域高。默认 0.05。</summary>
    public double SrmULimitRatio { get; set; } = 0.05;
    /// <summary>非施工阶段静力荷载步数。空则各写出器保持自己的默认步数。</summary>
    public int? LoadSteps { get; set; }
    /// <summary>Eigen modal count N (meta.eigen_num_modes), default 5, >=1.</summary>
    public int EigenNumModes { get; set; } = 5;
    /// <summary>Eigen continuum mass: consistent (default, enhancedQuad) or lumped (SSPquad). meta.eigen_mass_model.</summary>
    public string EigenMassModel { get; set; } = "consistent";
    public string? LoadedMeshPath { get; set; }

    /// <summary>浅拷贝。列表仍与原对象共享，调用方要隔离时再替换自己的列表。</summary>
    public ProjectData ShallowCopy() => (ProjectData)MemberwiseClone();
}
