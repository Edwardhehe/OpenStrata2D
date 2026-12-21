namespace Geo2D.App.Models;

/// <summary>
/// 结构构件属性模板（表 struct_templates，可编辑）。Type：pile 支护桩 | wall 地连墙 | strut 内支撑 | anchor 锚杆 | beam 一般梁。
/// 单位：E Pa；D、T、FreeLength、Spacing m；A m²；I m⁴；K N/m；Prestress N（每根，内支撑预加力=压力为正，锚杆预应力=拉力为正）。
/// 平面应变按每延米折算（见 StructService.Equivalent）。
/// </summary>
public sealed class StructTemplate
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = "pile";
    /// <summary>截面库 Id。空 = 仍用本行的 D/t/A/I。</summary>
    public long? SectionId { get; set; }
    /// <summary>材料 Id。空 = 仍用本行的 E。结构材料只提供 E、ν、重度。</summary>
    public long? MaterialId { get; set; }
    public double E { get; set; } = 30e9;
    /// <summary>桩径（pile）。</summary>
    public double? D { get; set; }
    /// <summary>墙厚（wall）。</summary>
    public double? T { get; set; }
    /// <summary>单根截面积（strut/anchor/beam）。</summary>
    public double? A { get; set; }
    /// <summary>单根惯性矩（beam）。</summary>
    public double? I { get; set; }
    /// <summary>水平间距（每延米折算除以间距；wall 忽略）。</summary>
    public double Spacing { get; set; } = 1.0;
    public double? Prestress { get; set; }
    /// <summary>strut：truss | truss_c（仅受压，受拉退出工作）| spring。其它类型自动（pile/wall/beam=beam，anchor=truss）。</summary>
    public string Element { get; set; } = "truss";
    /// <summary>spring 内支撑单根刚度。</summary>
    public double? K { get; set; }
    /// <summary>锚杆自由段长度（自锚头起）。</summary>
    public double? FreeLength { get; set; }
    /// <summary>
    /// 桩/墙/梁与土的连接：bonded 完全粘结（默认 equalDOF）；spring 为 p-y 弹簧（K = 节点水平刚度 N/m）；
    /// contact 为零厚度墙土接触（μ、Kn、Kt，不复用 K）。
    /// </summary>
    public string Interface { get; set; } = "bonded";
    /// <summary>接触摩擦系数 μ。空则求解用默认 0.4。打开对话框不写回。</summary>
    public double? ContactMu { get; set; }
    /// <summary>接触法向分布刚度 Kn，N/m³。空则求解用 1e9（界面 1e6 kN/m³）。</summary>
    public double? ContactKn { get; set; }
    /// <summary>接触切向分布刚度 Kt，N/m³。空则求解用 Kn 默认的 1/10。</summary>
    public double? ContactKt { get; set; }
    /// <summary>初应力步（K0 或自重）忽略摩擦。空则求解当作勾选。</summary>
    public bool? ContactIgnoreFrictionInit { get; set; }
    /// <summary>显示色 #RRGGBB。模型树色点和构件线用同一值；空则按列表序自动分配并落库。</summary>
    public string? ColorHex { get; set; }
}

/// <summary>
/// 结构构件（表 struct_members）：挂在几何线（geo_edges）或网格节点链（ChainJson 折线）上，重剖时由脚本按几何自动重新析取。
/// FixStart/FixEnd：free | pin | fixed（首/末节点约束；fixed 对梁另约束转角）。
/// </summary>
public sealed class StructMember
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public long TemplateId { get; set; }
    public string? Group { get; set; }
    /// <summary>主线（梁/桁架；锚杆=自由段）有向边 ID 序列。</summary>
    public string EdgesJson { get; set; } = "[]";
    /// <summary>锚杆锚固段（与土共节点的嵌入线）。</summary>
    public string BondEdgesJson { get; set; } = "[]";
    /// <summary>网格节点链：[[x,y],...]，沿折线取网格节点。</summary>
    public string? ChainJson { get; set; }
    public string FixStart { get; set; } = "free";
    public string FixEnd { get; set; } = "free";
}

/// <summary>
/// 可复用截面（表 struct_sections）。Type：pile 圆桩 | wall 地连墙 | pipe 圆管 | rect 矩形 | area 面积（旧数据）。
/// 桩/墙/管的 A、I 为每延米（PerMeter）；矩形和面积为单根，由构件模板间距再除。
/// </summary>
public sealed class StructSection
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Type { get; set; } = "pile";
    /// <summary>圆桩直径，或圆管外径（m）。</summary>
    public double? D { get; set; }
    /// <summary>地连墙厚度，或圆管壁厚（m）。</summary>
    public double? T { get; set; }
    /// <summary>矩形宽（m）。</summary>
    public double? B { get; set; }
    /// <summary>矩形高（m）。</summary>
    public double? H { get; set; }
    /// <summary>圆桩/圆管的水平间距（m）。墙、矩形、面积不参与本截面公式。</summary>
    public double Spacing { get; set; } = 1;
    /// <summary>每延米或单根面积，由规格自动计算。</summary>
    public double A { get; set; }
    /// <summary>每延米或单根惯性矩，由规格自动计算。</summary>
    public double I { get; set; }
    /// <summary>true：A、I 已是每延米，模板不再除间距。</summary>
    public bool PerMeter { get; set; }
    public string TypeLabel => Geo2D.App.Services.SectionLibrary.TypeLabel(Type);
    public string SpecText => Geo2D.App.Services.SectionLibrary.Describe(this);
    public string Reduction => PerMeter ? Geo2D.App.Services.Loc.Get("Sec.PerMeter") : Geo2D.App.Services.Loc.Get("Sec.Reduction.One");
}
