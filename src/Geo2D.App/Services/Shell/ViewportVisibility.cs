namespace Geo2D.App.Services;

/// <summary>
/// 前处理视口显隐状态（会话内，对齐 MIDAS GTS NX 树勾选/右键显示隐藏）。
/// 覆盖几何边/点/面、网格组、边界约束、荷载；可选施工阶段累计激活过滤（仅施工阶段编辑上下文，与树 Hidden* 取交集）。
/// 分析工况对话框打开时再按该工况的激活组过滤。
/// </summary>
public sealed class ViewportVisibility
{
    public HashSet<long> HiddenEdges { get; } = new();
    public HashSet<long> HiddenPoints { get; } = new();
    public HashSet<long> HiddenRegions { get; } = new();
    public HashSet<string> HiddenMeshGroups { get; } = new(StringComparer.Ordinal);
    public HashSet<long> HiddenConstraints { get; } = new();
    public HashSet<long> HiddenSeepage { get; } = new();
    public HashSet<long> HiddenLoads { get; } = new();

    /// <summary>施工阶段预览：非 null 时仅画累计激活的区域网格；与 HiddenMeshGroups 取交集。</summary>
    public HashSet<long>? StageActiveRegions { get; private set; }
    /// <summary>施工阶段预览：非 null 时仅画累计激活的构件网格。</summary>
    public HashSet<long>? StageActiveStructs { get; private set; }
    /// <summary>施工阶段预览：非 null 时仅画累计激活的边界符号。</summary>
    public HashSet<long>? StageActiveConstraints { get; private set; }
    /// <summary>施工阶段预览：非 null 时仅画累计激活的荷载符号。</summary>
    public HashSet<long>? StageActiveLoads { get; private set; }

    /// <summary>分析工况预览：非 null 时只画该工况激活的区域。</summary>
    public HashSet<long>? CaseActiveRegions { get; private set; }
    /// <summary>分析工况预览：非 null 时只画该工况激活的构件。</summary>
    public HashSet<long>? CaseActiveStructs { get; private set; }
    /// <summary>分析工况预览：非 null 时只画该工况激活的力学约束。</summary>
    public HashSet<long>? CaseActiveConstraints { get; private set; }
    /// <summary>分析工况预览：非 null 时只画该工况激活的荷载。</summary>
    public HashSet<long>? CaseActiveLoads { get; private set; }
    /// <summary>分析工况预览：非 null 时只画该工况激活的渗流边界。</summary>
    public HashSet<long>? CaseActiveSeepage { get; private set; }

    /// <summary>当前是否按施工阶段过滤视口（与树勾选并存）。</summary>
    public bool HasStageFilter => StageActiveRegions != null;

    /// <summary>当前是否按分析工况激活组过滤视口。</summary>
    public bool HasCasePreview => CaseActiveRegions != null;

    /// <summary>当前工作页，与 <see cref="WorkTabLayers"/> 一致；几何/网格已不再按页隐藏，仅保留字段供工具栏等读取。</summary>
    public int WorkTab { get; set; } = WorkTabLayers.Geom;

    /// <summary>显示背景 XY 栅格（会话偏好，默认开）。</summary>
    public bool ShowGrid { get; set; } = true;
    /// <summary>显示原点标记（X/Y 轴与 O 标注，会话偏好，默认关；菜单可打开）。</summary>
    public bool ShowOrigin { get; set; } = false;

    /// <summary>显示网格节点号。</summary>
    public bool ShowNodeNumbers { get; set; }
    /// <summary>显示网格单元号（1-based）。</summary>
    public bool ShowElementNumbers { get; set; }
    /// <summary>高亮的网格节点 ID（Gmsh tag）；null = 无。</summary>
    public int? HighlightNodeId { get; set; }
    /// <summary>高亮的单元下标（0-based）；null = 无。</summary>
    public int? HighlightElementIndex { get; set; }

    /// <summary>几何面是否应绘制。分析工况预览打开时，未激活的面不画。</summary>
    public bool IsRegionVisible(Models.RegionModel r)
    {
        if (HiddenRegions.Contains(r.Id)) return false;
        if (CaseActiveRegions != null && !CaseActiveRegions.Contains(r.Id)) return false;
        return true;
    }

    /// <summary>区域网格是否应绘制：树隐藏的网格组不画；阶段或分析工况未激活的区域也不画。</summary>
    public bool IsMeshOfRegionVisible(Models.RegionModel r)
    {
        if (!string.IsNullOrEmpty(r.MeshGroup) && HiddenMeshGroups.Contains(r.MeshGroup))
            return false;
        if (StageActiveRegions != null && !StageActiveRegions.Contains(r.Id))
            return false;
        if (CaseActiveRegions != null && !CaseActiveRegions.Contains(r.Id))
            return false;
        return true;
    }

    /// <summary>1D member mesh visible by StructMember.Group (empty = visible) and stage or analysis-case activation.</summary>
    public bool IsMeshOfMemberVisible(Models.StructMember m)
    {
        if (!string.IsNullOrEmpty(m.Group) && HiddenMeshGroups.Contains(m.Group))
            return false;
        if (StageActiveStructs != null && !StageActiveStructs.Contains(m.Id))
            return false;
        if (CaseActiveStructs != null && !CaseActiveStructs.Contains(m.Id))
            return false;
        return true;
    }

    public bool IsEdgeVisible(long id) => !HiddenEdges.Contains(id);
    public bool IsPointVisible(long id) => !HiddenPoints.Contains(id);
    public bool IsConstraintVisible(long id) =>
        !HiddenConstraints.Contains(id)
        && (StageActiveConstraints == null || StageActiveConstraints.Contains(id))
        && (CaseActiveConstraints == null || CaseActiveConstraints.Contains(id));
    /// <summary>渗流边界符号是否绘制。树勾选隐藏后不再画水头或渗流面；分析工况预览再按激活组过滤。</summary>
    public bool IsSeepageVisible(long id) =>
        !HiddenSeepage.Contains(id)
        && (CaseActiveSeepage == null || CaseActiveSeepage.Contains(id));
    public bool IsLoadVisible(long id) =>
        !HiddenLoads.Contains(id)
        && (StageActiveLoads == null || StageActiveLoads.Contains(id))
        && (CaseActiveLoads == null || CaseActiveLoads.Contains(id));
    /// <summary>树勾选态：仅 HiddenLoads，不含施工阶段过滤（对齐网格组 HiddenMeshGroups）。</summary>
    public bool IsLoadTreeVisible(long id) => !HiddenLoads.Contains(id);
    /// <summary>树勾选态：仅 HiddenConstraints，不含施工阶段过滤。</summary>
    public bool IsConstraintTreeVisible(long id) => !HiddenConstraints.Contains(id);
    /// <summary>树勾选态：仅 HiddenSeepage，不含分析工况过滤。</summary>
    public bool IsSeepageTreeVisible(long id) => !HiddenSeepage.Contains(id);
    public bool IsMeshGroupVisible(string name) => !HiddenMeshGroups.Contains(name);

    /// <summary>应用阶段累计激活状态到视口过滤；传 null 清除阶段过滤。</summary>
    public void SetStageFilter(StageState? state)
    {
        if (state == null)
        {
            ClearStageFilter();
            return;
        }
        StageActiveRegions = new HashSet<long>(state.Regions);
        StageActiveStructs = new HashSet<long>(state.Structs);
        StageActiveConstraints = new HashSet<long>(state.Constraints);
        StageActiveLoads = new HashSet<long>(state.Loads);
    }

    /// <summary>按分析工况对话框里的激活组过滤视口。传 null 则清除。</summary>
    public void SetCasePreview(AnalysisCasePreview? preview)
    {
        if (preview == null)
        {
            ClearCasePreview();
            return;
        }
        CaseActiveRegions = preview.Regions;
        CaseActiveStructs = preview.Structs;
        CaseActiveConstraints = preview.Constraints;
        CaseActiveLoads = preview.Loads;
        CaseActiveSeepage = preview.Seepage;
    }

    /// <summary>清除分析工况视口过滤。返回此前是否有过滤。</summary>
    public bool ClearCasePreview()
    {
        if (!HasCasePreview) return false;
        CaseActiveRegions = null;
        CaseActiveStructs = null;
        CaseActiveConstraints = null;
        CaseActiveLoads = null;
        CaseActiveSeepage = null;
        return true;
    }

    /// <summary>清除施工阶段视口过滤。返回此前是否有过滤。</summary>
    public bool ClearStageFilter()
    {
        if (!HasStageFilter) return false;
        StageActiveRegions = null;
        StageActiveStructs = null;
        StageActiveConstraints = null;
        StageActiveLoads = null;
        return true;
    }

    /// <summary>切换边显隐，返回切换后是否可见。</summary>
    public bool ToggleEdge(long id) => Toggle(HiddenEdges, id);
    public bool TogglePoint(long id) => Toggle(HiddenPoints, id);
    public bool ToggleRegion(long id) => Toggle(HiddenRegions, id);
    public bool ToggleMeshGroup(string name)
    {
        if (HiddenMeshGroups.Remove(name)) return true;
        HiddenMeshGroups.Add(name);
        return false;
    }

    public void SetMeshGroupVisible(string name, bool visible)
    {
        if (visible) HiddenMeshGroups.Remove(name);
        else HiddenMeshGroups.Add(name);
    }

    public void SetEdgeVisible(long id, bool visible)
    {
        if (visible) HiddenEdges.Remove(id);
        else HiddenEdges.Add(id);
    }

    public void SetPointVisible(long id, bool visible)
    {
        if (visible) HiddenPoints.Remove(id);
        else HiddenPoints.Add(id);
    }

    public void SetRegionVisible(long id, bool visible)
    {
        if (visible) HiddenRegions.Remove(id);
        else HiddenRegions.Add(id);
    }
    public void SetConstraintVisible(long id, bool visible)
    {
        if (visible) HiddenConstraints.Remove(id);
        else HiddenConstraints.Add(id);
    }
    /// <summary>设置一条渗流边界在视口中是否可见。</summary>
    public void SetSeepageVisible(long id, bool visible)
    {
        if (visible) HiddenSeepage.Remove(id);
        else HiddenSeepage.Add(id);
    }
    public void SetLoadVisible(long id, bool visible)
    {
        if (visible) HiddenLoads.Remove(id);
        else HiddenLoads.Add(id);
    }
    public bool ToggleConstraint(long id) => Toggle(HiddenConstraints, id);
    /// <summary>切换一条渗流边界的显隐，返回切换后是否可见。</summary>
    public bool ToggleSeepage(long id) => Toggle(HiddenSeepage, id);
    public bool ToggleLoad(long id) => Toggle(HiddenLoads, id);

    private static bool Toggle(HashSet<long> set, long id)
    {
        if (set.Remove(id)) return true;
        set.Add(id);
        return false;
    }

    public void Clear()
    {
        HiddenEdges.Clear(); HiddenPoints.Clear(); HiddenRegions.Clear();
        HiddenMeshGroups.Clear(); HiddenConstraints.Clear(); HiddenSeepage.Clear(); HiddenLoads.Clear();
        ClearStageFilter();
        ClearCasePreview();
        HighlightNodeId = null; HighlightElementIndex = null;
        // 编号/栅格/原点保留为会话偏好，Clear 时不改
    }
}
