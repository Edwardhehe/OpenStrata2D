using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>属性列表：重新编号、复制辅助（对齐列表窗右侧按钮）。</summary>
public static class PropertyListService
{
    /// <summary>
    /// 将结构模板与二维属性按当前顺序重排为 1..n，并改写构件 TemplateId 与区域 FacePropId。
    /// 返回属性列表中可见项数量（1D 桁架/梁 + 2D）。
    /// </summary>
    public static int Renumber(
        IList<StructTemplate> templates,
        IList<FaceProp> faceProps,
        IEnumerable<StructMember>? members = null,
        IEnumerable<RegionModel>? regions = null)
    {
        var mapTpl = new Dictionary<long, long>();
        for (int i = 0; i < templates.Count; i++)
        {
            long neu = i + 1;
            mapTpl[templates[i].Id] = neu;
            templates[i].Id = neu;
        }
        if (members != null)
        {
            foreach (var m in members)
            {
                if (mapTpl.TryGetValue(m.TemplateId, out var neu))
                    m.TemplateId = neu;
            }
        }
        var mapFace = new Dictionary<long, long>();
        for (int i = 0; i < faceProps.Count; i++)
        {
            long neu = i + 1;
            mapFace[faceProps[i].Id] = neu;
            faceProps[i].Id = neu;
        }
        if (regions != null)
        {
            foreach (var r in regions)
            {
                if (r.FacePropId is long old && mapFace.TryGetValue(old, out var neu))
                    r.FacePropId = neu;
            }
        }

        int visible = templates.Count(t => t.Type is "strut" or "beam") + faceProps.Count;
        return visible;
    }

    /// <summary>深拷贝截面字段（新 Id 由调用方分配）。</summary>
    public static StructSection CloneSection(StructSection src) => new()
    {
        Name = src.Name,
        Type = src.Type,
        D = src.D,
        T = src.T,
        B = src.B,
        H = src.H,
        Spacing = src.Spacing,
        A = src.A,
        I = src.I,
        PerMeter = src.PerMeter
    };

    /// <summary>深拷贝结构模板字段（新 Id / SectionId 由调用方分配）。</summary>
    public static StructTemplate CloneTemplate(StructTemplate src) => new()
    {
        Name = src.Name,
        Type = src.Type,
        SectionId = src.SectionId,
        MaterialId = src.MaterialId,
        E = src.E,
        D = src.D,
        T = src.T,
        A = src.A,
        I = src.I,
        Spacing = src.Spacing,
        Prestress = src.Prestress,
        Element = src.Element,
        K = src.K,
        FreeLength = src.FreeLength,
        Interface = src.Interface,
        ContactMu = src.ContactMu,
        ContactKn = src.ContactKn,
        ContactKt = src.ContactKt,
        ContactIgnoreFrictionInit = src.ContactIgnoreFrictionInit,
        ColorHex = src.ColorHex
    };

    /// <summary>深拷贝二维属性（新 Id / Name 由调用方分配）。</summary>
    public static FaceProp CloneFaceProp(FaceProp src) => new()
    {
        Name = src.Name,
        MaterialId = src.MaterialId
    };

    /// <summary>
    /// 属性↔材料挂钩：把已挂指定二维属性的面（Region）材料快照同步为新材料。
    /// 划分网格时 MaterialId 写入 Region 为快照；编辑 FaceProp.MaterialId 后须级联，导出与视口着色才立即生效。
    /// 返回实际改写的面数。
    /// </summary>
    public static int CascadeFacePropMaterial(IEnumerable<RegionModel> regions, long facePropId, long? materialId)
    {
        int n = 0;
        foreach (var r in regions)
        {
            if (r.FacePropId != facePropId) continue;
            if (r.MaterialId == materialId) continue;
            r.MaterialId = materialId;
            n++;
        }
        return n;
    }

    /// <summary>对工程内 Regions 级联。</summary>
    public static int CascadeFacePropMaterial(ProjectData p, long facePropId, long? materialId) =>
        CascadeFacePropMaterial(p.Regions, facePropId, materialId);

    /// <summary>
    /// 1D 属性↔材料：构件经 TemplateId 实时引用模板，无独立 MaterialId 快照；
    /// 将模板 E 与挂钩材料同步，使 Equivalent / ScriptGenerator 导出立即用新材料。
    /// 返回是否改写了 E。
    /// </summary>
    public static bool SyncLinePropMaterial(StructTemplate template, IEnumerable<MaterialModel> materials)
    {
        if (template.MaterialId is not long mid) return false;
        var mat = materials.FirstOrDefault(m => m.Id == mid);
        if (mat?.E is not double e) return false;
        if (template.E == e) return false;
        template.E = e;
        return true;
    }
}
