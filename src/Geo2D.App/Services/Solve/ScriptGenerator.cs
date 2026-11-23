using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>由工程数据生成剖分薄脚本 geo2d_mesh.py，并导出求解参数 JSON（不再生成 geo2d_model.py）。</summary>
public sealed class ScriptGenerator
{
    /// <summary>求解参数 JSON。界面求解由 C# 写 Tcl，不读这份文本。</summary>
    public string ParamsJson(ProjectData p)
    {
        var g = 9.81;
        var gMeta = p.Meta.FirstOrDefault(m => m.Key == "g")?.Value;
        if (double.TryParse(gMeta, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var gv))
            g = gv;

        var scope = AnalysisCaseService.Scope(p);
        var loadSrc = scope.Loads ?? p.Loads;
        var conSrc = scope.Constraints ?? p.Constraints;
        var seepSrc = scope.SeepageBcs ?? p.SeepageBcs;
        var memSrc = scope.StructMembers ?? p.StructMembers;
        IReadOnlyList<long>? meshFilter;
        if (p.MeshRegionFilter is { Count: > 0 } sel)
            meshFilter = MeshControlService.ResolveMeshRegionIds(p, sel);
        else
            meshFilter = scope.MeshRegionIds;

        var ms = p.MeshSettings.FirstOrDefault() ?? new MeshSettingsModel();
        var root = new JsonObject
        {
            ["g"] = g,
            ["mesh_region_ids"] = meshFilter == null
                ? null
                : new JsonArray(meshFilter.Select(id => (JsonNode)id).ToArray()),
            ["materials"] = new JsonArray(p.Materials.Select(m =>
            {
                var jo = new JsonObject
                {
                    ["id"] = m.Id, ["name"] = m.Name, ["type"] = m.Type,
                    ["E"] = m.E, ["nu"] = m.Nu, ["rho"] = m.Rho,
                    ["c"] = m.C, ["phi"] = m.Phi, ["psi"] = m.Psi, ["k0"] = m.K0, ["k"] = m.Permeability
                };
                HardeningSoilProps.AddToScriptJson(jo, m);
                return (JsonNode)jo;
            }).ToArray()),
            ["regions"] = new JsonArray(p.Regions.Select(r => (JsonNode)new JsonObject
            {
                ["id"] = r.Id,
                ["name"] = r.Name,
                ["outer"] = LoopJson(p, r.Id, "outer").FirstOrDefault(),
                ["holes"] = new JsonArray(LoopJson(p, r.Id, "hole").ToArray()),
                ["material_id"] = r.MaterialId ?? SoilMaterial.PreferredId(p.Materials),
                ["geom_type"] = r.GeomType,
                ["x0"] = r.X0, ["y0"] = r.Y0, ["width"] = r.Width, ["height"] = r.Height,
                ["polygon"] = string.IsNullOrWhiteSpace(r.PolygonJson) ? null : JsonNode.Parse(r.PolygonJson),
                ["water_table_y"] = r.WaterTableY,
                ["water_line"] = WaterService.ToJson(WaterService.ParseLine(r.WaterLineJson)) is { } wl ? JsonNode.Parse(wl) : null,
                ["mesh_lc"] = r.MeshLc, ["element_type"] = r.MeshElement, ["mesh_group"] = r.MeshGroup
            }).ToArray()),
            ["boundaries"] = new JsonArray(p.Boundaries.Select(b => (JsonNode)new JsonObject
            {
                ["name"] = b.Name, ["edge"] = b.Edge, ["fix_ux"] = b.FixUx, ["fix_uy"] = b.FixUy
            }).ToArray()),
            ["loads"] = new JsonArray(loadSrc.Select(l => (JsonNode)new JsonObject
            {
                ["id"] = l.Id, ["name"] = l.Name, ["type"] = l.Type, ["case_id"] = l.CaseId, ["target"] = l.Target, ["group"] = l.Group,
                ["gx"] = l.Gx, ["gy"] = l.Gy, ["q1"] = l.Q1, ["q2"] = l.Q2, ["direction"] = l.Direction, ["dx"] = l.Dx, ["dy"] = l.Dy,
                ["fx"] = l.Fx, ["fy"] = l.Fy, ["kh"] = l.Kh, ["kv"] = l.Kv, ["water_y"] = l.WaterY, ["gamma_w"] = l.GammaW, ["mz"] = l.Magnitude,
                ["box"] = l.Target.Equals("BOX", StringComparison.OrdinalIgnoreCase)
                    ? new JsonArray(l.BoxX0 ?? 0, l.BoxY0 ?? 0, l.BoxX1 ?? 0, l.BoxY1 ?? 0) : null
            }).ToArray()),
            ["constraints"] = new JsonArray(conSrc.Select(c => (JsonNode)new JsonObject
            {
                ["id"] = c.Id, ["name"] = c.Name, ["target"] = c.Target, ["type"] = c.Type, ["group"] = c.Group,
                ["ux"] = c.Ux, ["uy"] = c.Uy, ["kx"] = c.Kx, ["ky"] = c.Ky, ["case_id"] = c.CaseId,
                ["spring_frame"] = string.IsNullOrWhiteSpace(c.SpringFrame) ? "global" : c.SpringFrame,
                ["box"] = c.Target.Equals("BOX", StringComparison.OrdinalIgnoreCase)
                    ? new JsonArray(c.BoxX0 ?? 0, c.BoxY0 ?? 0, c.BoxX1 ?? 0, c.BoxY1 ?? 0) : null
            }).ToArray()),
            ["seepage_bcs"] = new JsonArray(seepSrc.Select(s => (JsonNode)new JsonObject
            {
                ["id"] = s.Id, ["name"] = s.Name, ["kind"] = s.Kind, ["target"] = s.Target,
                ["value"] = s.Value, ["head_type"] = s.HeadType ?? "total",
                ["q_zero"] = s.QZeroWhenBelow, ["group"] = s.Group,
                ["box"] = s.Target.Equals("BOX", StringComparison.OrdinalIgnoreCase)
                    ? new JsonArray(s.BoxX0 ?? 0, s.BoxY0 ?? 0, s.BoxX1 ?? 0, s.BoxY1 ?? 0) : null
            }).ToArray()),
            ["cases"] = new JsonArray(p.Cases.Select(c => (JsonNode)new JsonObject { ["id"] = c.Id, ["name"] = c.Name, ["stage"] = c.Stage }).ToArray()),
            ["combos"] = new JsonArray(p.Combos.Select(c => (JsonNode)new JsonObject
            {
                ["id"] = c.Id, ["name"] = c.Name,
                ["items"] = new JsonArray(c.ParseItems().Select(i => (JsonNode)new JsonArray(i.CaseId, i.Factor)).ToArray())
            }).ToArray()),
            ["solve_target"] = p.SolveTarget,
            ["analysis"] = IsEigen(p) ? "eigen" : IsSeepage(p) ? "seepage" : IsSrm(p) ? "srm" : (IsStaged(p) ? "staged" : "static"),
            ["srm"] = new JsonObject
            {
                ["initial_factor"] = p.SrmInitialFactor,
                ["factor_increment"] = p.SrmFactorIncrement,
                ["resolution"] = p.SrmResolution,
                ["max_factor"] = p.SrmMaxFactor,
            },
            ["eigen"] = new JsonObject
            {
                ["num_modes"] = p.EigenNumModes < 1 ? 5 : p.EigenNumModes,
                ["mass_model"] = string.Equals(p.EigenMassModel, "lumped", StringComparison.OrdinalIgnoreCase)
                    ? "lumped" : "consistent",
            },
            ["stages"] = StagesJson(p),
            ["mesh"] = new JsonObject { ["lc"] = ms.Lc, ["nx"] = ms.Nx, ["ny"] = ms.Ny, ["element_type"] = ms.ElementType },
            ["points"] = new JsonArray(p.Points.Select(q => (JsonNode)new JsonObject { ["id"] = q.Id, ["x"] = q.X, ["y"] = q.Y }).ToArray()),
            ["edges"] = new JsonArray(p.Edges.Select(e => (JsonNode)new JsonObject
            {
                ["id"] = e.Id, ["kind"] = e.Kind, ["start"] = e.StartId, ["end"] = e.EndId, ["cx"] = e.Cx, ["cy"] = e.Cy, ["name"] = e.Name,
                ["seed_count"] = e.SeedCount, ["seed_size"] = e.SeedSize, ["seed_bias"] = e.SeedBias
            }).ToArray()),
            ["embedded_lines"] = new JsonArray(p.EmbeddedLines.Select(l => (JsonNode)new JsonObject
            {
                ["id"] = l.Id, ["edge_id"] = l.EdgeId, ["region_id"] = l.RegionId, ["kind"] = l.Kind
            }).ToArray()),
            ["structs"] = new JsonArray(memSrc.Select(m =>
            {
                var t = p.StructTemplates.First(x => x.Id == m.TemplateId);
                var q = StructService.Equivalent(p, t);
                return (JsonNode)new JsonObject
                {
                    ["id"] = m.Id, ["name"] = m.Name, ["type"] = t.Type, ["template"] = t.Name, ["group"] = m.Group,
                    ["element"] = q.Element, ["E"] = q.E, ["A"] = q.A, ["I"] = q.I, ["k"] = q.K, ["prestress"] = q.Prestress,
                    ["nu"] = q.Nu, ["rho"] = q.Rho,
                    ["interface"] = string.IsNullOrWhiteSpace(t.Interface) ? "bonded" : t.Interface,
                    ["py_k"] = t.K,
                    ["edges"] = new JsonArray(GeometryService.ParseEdges(m.EdgesJson).Select(v => (JsonNode)JsonValue.Create(v)!).ToArray()),
                    ["bond_edges"] = new JsonArray(GeometryService.ParseEdges(m.BondEdgesJson).Select(v => (JsonNode)JsonValue.Create(v)!).ToArray()),
                    ["chain"] = string.IsNullOrWhiteSpace(m.ChainJson) ? null : JsonNode.Parse(m.ChainJson),
                    ["fix_start"] = m.FixStart, ["fix_end"] = m.FixEnd
                };
            }).ToArray()),
            ["refinements"] = new JsonArray(p.Refinements.Select(rf => (JsonNode)new JsonObject
            {
                ["target"] = rf.Target, ["name"] = rf.Name, ["lc"] = rf.Lc
            }).ToArray())
        };

        if (scope.Case is { } acase)
        {
            root["analysis_case"] = new JsonObject
            {
                ["id"] = acase.Id,
                ["name"] = acase.Name,
                ["solution"] = acase.SolutionType,
                ["stage_set_id"] = acase.StageSetId,
                ["independent_load_groups"] = acase.IndependentLoadGroups,
                ["mesh_groups"] = acase.MeshGroupsJson,
                ["bound_groups"] = acase.BoundGroupsJson,
                ["load_groups"] = acase.LoadGroupsJson,
            };
        }

        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>施工阶段模式：analysis_mode = staged 且至少一个阶段。</summary>
    public static bool IsStaged(ProjectData p) => p.AnalysisMode == "staged" && p.Stages.Count > 0;

    /// <summary>边坡稳定 SRM：analysis_mode = srm。</summary>
    public static bool IsSrm(ProjectData p) => string.Equals(p.AnalysisMode, "srm", StringComparison.OrdinalIgnoreCase);

    /// <summary>独立稳态渗流：analysis_mode = seepage（OpenSees seepage-tcl，无需施工阶段组）。</summary>
    public static bool IsSeepage(ProjectData p) => string.Equals(p.AnalysisMode, "seepage", StringComparison.OrdinalIgnoreCase);

    /// <summary>Eigenvalue / modal: analysis_mode = eigen (OpenSees eigen Tcl).</summary>
    public static bool IsEigen(ProjectData p) => string.Equals(p.AnalysisMode, "eigen", StringComparison.OrdinalIgnoreCase);

    /// <summary>PARAMS["stages"] = {init:{method}, list:[{id,name,seq,reset_disp,water_y,steps,items:[{kind,target_id,target_name,action,value}]}]}</summary>
    public static JsonObject StagesJson(ProjectData p) => new()
    {
        ["init"] = new JsonObject { ["method"] = p.InitMethod },
        ["list"] = new JsonArray(StageSetService.ActiveStages(p).Select(s => (JsonNode)new JsonObject
        {
            ["id"] = s.Id, ["name"] = s.Name, ["seq"] = s.Seq, ["reset_disp"] = s.ResetDisp, ["water_y"] = s.WaterY, ["steps"] = s.Steps, ["seepage"] = s.Seepage, ["srm"] = s.Srm, ["sub_type"] = s.SubType, ["sam"] = s.Sam,
            ["items"] = new JsonArray(s.Items.Select(i => (JsonNode)new JsonObject
            {
                ["kind"] = i.Kind, ["target_id"] = i.TargetId, ["target_name"] = i.TargetName, ["action"] = i.Action, ["value"] = i.Value,
                ["line"] = WaterService.ToJson(WaterService.ParseLine(i.Data)) is { } wl ? JsonNode.Parse(wl) : null
            }).ToArray())
        }).ToArray())
    };

    private static IEnumerable<JsonNode> LoopJson(ProjectData p, long regionId, string role) =>
        p.Loops.Where(l => l.RegionId == regionId && l.Role == role).OrderBy(l => l.Seq)
            .Select(l => (JsonNode)new JsonArray(GeometryService.ParseEdges(l.EdgesJson).Select(v => (JsonNode)JsonValue.Create(v)!).ToArray()));


    /// <summary>剖分薄脚本文件名（相对工程 scripts/）。</summary>
    public const string MeshScriptName = "geo2d_mesh.py";

    /// <summary>旁路剖分参数 JSON（与薄脚本同目录，便于检视；薄脚本仍以嵌入 __MESH_PARAMS__ 为准）。</summary>
    public const string MeshParamsFileName = "mesh_params.json";

    /// <summary>
    /// 只序列化剖分所需字段（几何/尺寸/播种/细化/嵌入线/分批面 id；不含材料、荷载、阶段、约束等）。
    /// 键集对齐 model_template.build_mesh 实际读取项。
    /// </summary>
    public static JsonObject MeshParamsJson(ProjectData p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var ms = p.MeshSettings.FirstOrDefault() ?? new MeshSettingsModel();
        var scope = AnalysisCaseService.Scope(p);
        var memSrc = scope.StructMembers ?? p.StructMembers;
        // 分批：Filter 存用户选中面；写出时 ∪ 已剖分面，保证共享边共节点。土材料门控仍只查选中面。
        IReadOnlyList<long>? meshFilter;
        if (p.MeshRegionFilter is { Count: > 0 } sel)
            meshFilter = MeshControlService.ResolveMeshRegionIds(p, sel);
        else
            meshFilter = scope.MeshRegionIds;

        // structs：build_mesh 仅用 element/edges/bond_edges 做桁架端点嵌入，不写材料与刚度
        var structs = new JsonArray(memSrc.Select(m =>
        {
            var t = p.StructTemplates.FirstOrDefault(x => x.Id == m.TemplateId);
            var elem = t == null ? "beam" : StructService.Equivalent(p, t).Element;
            return (JsonNode)new JsonObject
            {
                ["id"] = m.Id,
                ["element"] = elem,
                ["edges"] = new JsonArray(GeometryService.ParseEdges(m.EdgesJson).Select(v => (JsonNode)JsonValue.Create(v)!).ToArray()),
                ["bond_edges"] = new JsonArray(GeometryService.ParseEdges(m.BondEdgesJson).Select(v => (JsonNode)JsonValue.Create(v)!).ToArray()),
            };
        }).ToArray());

        return new JsonObject
        {
            ["mesh_region_ids"] = meshFilter == null
                ? null
                : new JsonArray(meshFilter.Select(id => (JsonNode)id).ToArray()),
            ["mesh"] = new JsonObject
            {
                ["lc"] = ms.Lc,
                ["nx"] = ms.Nx,
                ["ny"] = ms.Ny,
                ["element_type"] = ms.ElementType
            },
            ["points"] = new JsonArray(p.Points.Select(q => (JsonNode)new JsonObject
            {
                ["id"] = q.Id, ["x"] = q.X, ["y"] = q.Y
            }).ToArray()),
            ["edges"] = new JsonArray(p.Edges.Select(e => (JsonNode)new JsonObject
            {
                ["id"] = e.Id, ["kind"] = e.Kind, ["start"] = e.StartId, ["end"] = e.EndId,
                ["cx"] = e.Cx, ["cy"] = e.Cy, ["name"] = e.Name,
                ["seed_count"] = e.SeedCount, ["seed_size"] = e.SeedSize, ["seed_bias"] = e.SeedBias
            }).ToArray()),
            ["regions"] = new JsonArray(p.Regions.Select(r => (JsonNode)new JsonObject
            {
                ["id"] = r.Id,
                ["name"] = r.Name,
                ["outer"] = LoopJson(p, r.Id, "outer").FirstOrDefault(),
                ["holes"] = new JsonArray(LoopJson(p, r.Id, "hole").ToArray()),
                ["mesh_lc"] = r.MeshLc,
                ["element_type"] = r.MeshElement,
                ["mesh_group"] = r.MeshGroup
            }).ToArray()),
            ["embedded_lines"] = new JsonArray(p.EmbeddedLines.Select(l => (JsonNode)new JsonObject
            {
                ["id"] = l.Id, ["edge_id"] = l.EdgeId, ["region_id"] = l.RegionId, ["kind"] = l.Kind
            }).ToArray()),
            ["refinements"] = new JsonArray(p.Refinements.Select(rf => (JsonNode)new JsonObject
            {
                ["target"] = rf.Target, ["name"] = rf.Name, ["lc"] = rf.Lc
            }).ToArray()),
            ["structs"] = structs
        };
    }

    /// <summary>
    /// 写出薄剖分脚本 scripts/geo2d_mesh.py + mesh_params.json。
    /// 产品剖分入口 MeshAsync → RunScriptAsync(meshOnly:true) 已调用本方法。
    /// </summary>
    /// <returns>薄脚本绝对路径。</returns>
    public string GenerateMeshOnly(ProjectData p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var root = MeshParamsJson(p);
        var json = root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        var template = LoadMeshTemplate();
        if (!template.Contains("__MESH_PARAMS__", StringComparison.Ordinal))
            throw new InvalidOperationException("mesh_only_template.py missing __MESH_PARAMS__ marker");
        var script = template.Replace("__MESH_PARAMS__", json);

        var dir = Path.Combine(p.ProjectPath, "scripts");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, MeshScriptName);
        File.WriteAllText(path, script, new System.Text.UTF8Encoding(false));
        File.WriteAllText(Path.Combine(dir, MeshParamsFileName), json, new System.Text.UTF8Encoding(false));
        return path;
    }

    private static string LoadMeshTemplate()
    {
        var asm = Assembly.GetExecutingAssembly();
        var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("mesh_only_template.py", StringComparison.Ordinal))
                   ?? throw new InvalidOperationException("embedded mesh_only_template.py not found");
        using var s = asm.GetManifestResourceStream(name)!;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}
