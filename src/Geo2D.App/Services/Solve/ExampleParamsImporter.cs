using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 把算例脚本里的参数 JSON 写入工程，再走与界面相同的剖分和 C# Tcl 求解。
/// 几何、材料、荷载、约束、施工阶段和结构都进工程库，不生成 model_template.py。
/// </summary>
public static class ExampleParamsImporter
{
    /// <summary>用参数 JSON 覆盖空工程里的模型数据。调用方负责保存。</summary>
    public static void Apply(ProjectData project, string json)
    {
        ArgumentNullException.ThrowIfNull(project);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("算例参数必须是 JSON 对象。");

        if (TryNum(root, "g", out var g))
            SetMeta(project, "g", g.ToString(CultureInfo.InvariantCulture));
        var mode = Str(root, "analysis");
        if (!string.IsNullOrWhiteSpace(mode))
            project.AnalysisMode = mode;
        var target = Str(root, "solve_target");
        if (!string.IsNullOrWhiteSpace(target))
            project.SolveTarget = target;
        if (root.TryGetProperty("init", out var initTop) && initTop.ValueKind == JsonValueKind.String)
            project.InitMethod = initTop.GetString() ?? project.InitMethod;
        if (root.TryGetProperty("srm", out var srm) && srm.ValueKind == JsonValueKind.Object)
        {
            if (TryNum(srm, "initial_factor", out var f0)) project.SrmInitialFactor = f0;
            if (TryNum(srm, "factor_increment", out var df)) project.SrmFactorIncrement = df;
            if (TryNum(srm, "resolution", out var rs)) project.SrmResolution = rs;
            if (TryNum(srm, "max_factor", out var fm)) project.SrmMaxFactor = fm;
        }

        project.Materials = ReadArray(root, "materials").Select(ReadMaterial).ToList();
        project.Points = ReadArray(root, "points").Select(p => new GeoPoint
        {
            Id = Long(p, "id"),
            X = Num(p, "x") ?? 0,
            Y = Num(p, "y") ?? 0,
            Name = Str(p, "name"),
        }).ToList();
        project.Edges = ReadArray(root, "edges").Select(ReadEdge).ToList();
        project.Regions = ReadArray(root, "regions").Select(ReadRegion).ToList();
        project.Loops = BuildLoops(root);
        project.EmbeddedLines = ReadArray(root, "embedded_lines").Select(e => new GeoEmbeddedLine
        {
            Id = Long(e, "id"),
            EdgeId = Long(e, "edge_id"),
            RegionId = LongOpt(e, "region_id"),
            Kind = Str(e, "kind") ?? "beam",
        }).ToList();
        project.Boundaries = ReadArray(root, "boundaries").Select(b => new BoundaryModel
        {
            Id = Long(b, "id"),
            Name = Str(b, "name") ?? "",
            Edge = Str(b, "edge") ?? "",
            FixUx = (int)(Num(b, "fix_ux") ?? 0),
            FixUy = (int)(Num(b, "fix_uy") ?? 0),
            Notes = Str(b, "notes"),
        }).ToList();
        project.Loads = ReadArray(root, "loads").Select(ReadLoad).ToList();
        project.Constraints = ReadArray(root, "constraints").Select(ReadConstraint).ToList();
        project.Cases = ReadArray(root, "cases").Select(c => new LoadCaseModel
        {
            Id = Long(c, "id"),
            Name = Str(c, "name") ?? "",
            Stage = (int)(Num(c, "stage") ?? 1),
        }).ToList();
        var caseIds = project.Cases.Select(c => c.Id).ToHashSet();
        project.Combos = ReadArray(root, "combos").Select(c =>
        {
            var id = Long(c, "id");
            var items = new List<string>();
            foreach (var pair in ReadArray(c, "items"))
            {
                if (pair.ValueKind != JsonValueKind.Array || pair.GetArrayLength() != 2 ||
                    pair[0].ValueKind != JsonValueKind.Number || !pair[0].TryGetInt64(out var caseId) ||
                    !caseIds.Contains(caseId) || pair[1].ValueKind != JsonValueKind.Number ||
                    !pair[1].TryGetDouble(out var factor) || !double.IsFinite(factor))
                    throw new JsonException(Loc.Get("Combo.InvalidItem", id));
                items.Add(FormattableString.Invariant($"C{caseId}*{factor:R}").Replace("E+", "E"));
            }
            if (items.Count == 0) throw new JsonException(Loc.Get("Combo.InvalidItem", id));
            return new LoadComboModel { Id = id, Name = Str(c, "name") ?? "", ItemsText = string.Join("+", items) };
        }).ToList();
        project.Refinements = ReadArray(root, "refinements").Select((r, i) => new MeshRefinementModel
        {
            Id = LongOpt(r, "id") ?? (i + 1),
            Target = Str(r, "target") ?? "edge",
            Name = Str(r, "name") ?? "",
            Lc = Num(r, "lc") ?? 0.5,
        }).ToList();
        ReadStructs(project, root);
        ReadStages(project, root);
        ReadMesh(project, root);
    }

    private static void ReadMesh(ProjectData project, JsonElement root)
    {
        if (!root.TryGetProperty("mesh", out var mesh) || mesh.ValueKind != JsonValueKind.Object)
            return;
        var ms = project.MeshSettings.FirstOrDefault() ?? new MeshSettingsModel { Id = 1, Name = "default" };
        if (TryNum(mesh, "lc", out var lc)) ms.Lc = lc;
        ms.Nx = IntOpt(mesh, "nx");
        ms.Ny = IntOpt(mesh, "ny");
        var et = Str(mesh, "element_type");
        if (!string.IsNullOrWhiteSpace(et)) ms.ElementType = et;
        project.MeshSettings = new List<MeshSettingsModel> { ms };
    }

    private static void ReadStages(ProjectData project, JsonElement root)
    {
        if (!root.TryGetProperty("stages", out var stages))
            return;
        project.Stages = new List<StageModel>();
        if (stages.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in stages.EnumerateArray())
                project.Stages.Add(ReadStage(s));
            return;
        }
        if (stages.ValueKind != JsonValueKind.Object)
            return;
        if (stages.TryGetProperty("init", out var init) && init.ValueKind == JsonValueKind.Object)
        {
            var method = Str(init, "method");
            if (!string.IsNullOrWhiteSpace(method))
                project.InitMethod = method;
        }
        if (stages.TryGetProperty("list", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var s in list.EnumerateArray())
                project.Stages.Add(ReadStage(s));
    }

    private static StageModel ReadStage(JsonElement s)
    {
        var stage = new StageModel
        {
            Id = Long(s, "id"),
            Name = Str(s, "name") ?? "",
            Seq = (int)(Num(s, "seq") ?? 0),
            ResetDisp = Flag(s, "reset_disp"),
            WaterY = Num(s, "water_y"),
            Steps = IntOpt(s, "steps"),
            Seepage = Flag(s, "seepage"),
            Srm = Flag(s, "srm"),
            Sam = Flag(s, "sam"),
            SubType = Str(s, "sub_type") ?? StageSubTypes.Stress,
        };
        if (s.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
        {
            foreach (var it in items.EnumerateArray())
            {
                stage.Items.Add(new StageItemModel
                {
                    StageId = stage.Id,
                    Kind = Str(it, "kind") ?? "region",
                    TargetId = LongOpt(it, "target_id"),
                    TargetName = Str(it, "target_name"),
                    Action = Str(it, "action") ?? "activate",
                    Value = Num(it, "value"),
                    Data = it.TryGetProperty("line", out var line) && line.ValueKind == JsonValueKind.Array
                        ? line.GetRawText()
                        : Str(it, "data"),
                });
            }
        }
        return stage;
    }

    private static void ReadStructs(ProjectData project, JsonElement root)
    {
        JsonElement arr = default;
        var has = (root.TryGetProperty("structs", out arr) || root.TryGetProperty("members", out arr))
            && arr.ValueKind == JsonValueKind.Array;
        if (!has)
            return;
        project.StructTemplates = new List<StructTemplate>();
        project.StructMembers = new List<StructMember>();
        foreach (var m in arr.EnumerateArray())
        {
            var id = Long(m, "id");
            project.StructTemplates.Add(new StructTemplate
            {
                Id = id,
                Name = Str(m, "name") ?? ("S" + id),
                Type = Str(m, "type") ?? "beam",
                Element = Str(m, "element") ?? "beam",
                E = Num(m, "E") ?? 30e9,
                A = Num(m, "A"),
                I = Num(m, "I"),
                D = Num(m, "D"),
                T = Num(m, "T"),
                Spacing = Num(m, "spacing") ?? 1,
                Prestress = Num(m, "prestress"),
                K = Num(m, "k"),
                FreeLength = Num(m, "free_length"),
                Interface = Str(m, "interface") ?? "bonded",
            });
            project.StructMembers.Add(new StructMember
            {
                Id = id,
                Name = Str(m, "name") ?? ("S" + id),
                TemplateId = id,
                Group = Str(m, "group"),
                EdgesJson = IdListJson(m, "edges"),
                BondEdgesJson = IdListJson(m, "bond"),
                ChainJson = m.TryGetProperty("chain", out var chain) && chain.ValueKind == JsonValueKind.Array
                    ? chain.GetRawText()
                    : null,
                FixStart = Str(m, "fix_start") ?? "free",
                FixEnd = Str(m, "fix_end") ?? "free",
            });
        }
    }

    private static List<GeoLoop> BuildLoops(JsonElement root)
    {
        var loops = new List<GeoLoop>();
        long id = 1;
        foreach (var r in ReadArray(root, "regions"))
        {
            var regionId = Long(r, "id");
            if (r.TryGetProperty("outer", out var outer) && outer.ValueKind == JsonValueKind.Array && outer.GetArrayLength() > 0)
                loops.Add(new GeoLoop { Id = id++, RegionId = regionId, Role = "outer", Seq = 0, EdgesJson = IdListJson(outer) });
            if (!r.TryGetProperty("holes", out var holes) || holes.ValueKind != JsonValueKind.Array)
                continue;
            var seq = 0;
            foreach (var hole in holes.EnumerateArray())
            {
                if (hole.ValueKind != JsonValueKind.Array || hole.GetArrayLength() == 0)
                    continue;
                loops.Add(new GeoLoop { Id = id++, RegionId = regionId, Role = "hole", Seq = ++seq, EdgesJson = IdListJson(hole) });
            }
        }
        return loops;
    }

    private static MaterialModel ReadMaterial(JsonElement m)
    {
        var mat = new MaterialModel
        {
            Id = Long(m, "id"),
            Name = Str(m, "name") ?? "",
            Type = Str(m, "type") ?? "ElasticIsotropic",
            E = Num(m, "E"),
            Nu = Num(m, "nu"),
            Rho = Num(m, "rho"),
            C = Num(m, "c"),
            Phi = Num(m, "phi"),
            Psi = Num(m, "psi"),
            K0 = Num(m, "k0"),
            Permeability = Num(m, "k"),
            ElementFamily = Str(m, "element_family") ?? "quad",
        };
        if (!HardeningSoilProps.IsHs(mat.Type))
            return mat;
        var o = new JsonObject();
        foreach (var key in new[] { "E50", "Eoed", "Eur", "m", "pref", "K0nc", "Rf", "Ei", "alpha", "Hpp", "gamma07", "G0", "useSmallStrain" })
        {
            if (!m.TryGetProperty(key, out var v) || v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                continue;
            o[key] = JsonNode.Parse(v.GetRawText());
        }
        if (mat.Nu is double nu) o["nu"] = nu;
        if (mat.C is double c) o["c"] = c;
        if (mat.Phi is double phi) o["phi"] = phi;
        if (mat.Psi is double psi) o["psi"] = psi;
        var rho = mat.Rho;
        var k = mat.Permeability;
        var k0 = mat.K0;
        HardeningSoilProps.ApplyToMaterial(mat, o);
        mat.Rho = rho;
        mat.Permeability = k;
        if (k0 is double k0v) mat.K0 = k0v;
        return mat;
    }

    private static GeoEdge ReadEdge(JsonElement e) => new()
    {
        Id = Long(e, "id"),
        Kind = Str(e, "kind") ?? "line",
        StartId = Long(e, "start"),
        EndId = Long(e, "end"),
        Cx = Num(e, "cx"),
        Cy = Num(e, "cy"),
        Name = Str(e, "name"),
        Source = "draw",
        SeedCount = IntOpt(e, "seed_count"),
        SeedSize = Num(e, "seed_size"),
        SeedBias = Num(e, "seed_bias"),
    };

    private static RegionModel ReadRegion(JsonElement r) => new()
    {
        Id = Long(r, "id"),
        Name = Str(r, "name") ?? "",
        MaterialId = LongOpt(r, "material_id"),
        GeomType = Str(r, "geom_type") ?? "polygon",
        X0 = Num(r, "x0"),
        Y0 = Num(r, "y0"),
        Width = Num(r, "width"),
        Height = Num(r, "height"),
        PolygonJson = r.TryGetProperty("polygon", out var poly) && poly.ValueKind is JsonValueKind.Array or JsonValueKind.String
            ? (poly.ValueKind == JsonValueKind.String ? poly.GetString() : poly.GetRawText())
            : null,
        WaterTableY = Num(r, "water_table_y"),
        WaterLineJson = r.TryGetProperty("water_line", out var wl) && wl.ValueKind == JsonValueKind.Array ? wl.GetRawText() : null,
        MeshLc = Num(r, "mesh_lc"),
        MeshElement = Str(r, "element_type"),
        MeshGroup = Str(r, "mesh_group"),
    };

    private static LoadModel ReadLoad(JsonElement l)
    {
        var load = new LoadModel
        {
            Id = Long(l, "id"),
            Name = Str(l, "name") ?? "",
            Type = Str(l, "type") ?? "gravity",
            CaseId = LongOpt(l, "case_id") ?? 1,
            Target = Str(l, "target") ?? "*",
            Group = Str(l, "group"),
            Gx = Num(l, "gx"),
            Gy = Num(l, "gy"),
            Q1 = Num(l, "q1"),
            Q2 = Num(l, "q2"),
            Direction = Str(l, "direction") ?? "normal",
            Dx = Num(l, "dx"),
            Dy = Num(l, "dy"),
            Fx = Num(l, "fx"),
            Fy = Num(l, "fy"),
            Kh = Num(l, "kh"),
            Kv = Num(l, "kv"),
            WaterY = Num(l, "water_y"),
            GammaW = Num(l, "gamma_w"),
            Magnitude = Num(l, "mz") ?? Num(l, "magnitude"),
        };
        ReadBox(l, out var x0, out var y0, out var x1, out var y1);
        load.BoxX0 = x0; load.BoxY0 = y0; load.BoxX1 = x1; load.BoxY1 = y1;
        return load;
    }

    private static ConstraintModel ReadConstraint(JsonElement c)
    {
        var con = new ConstraintModel
        {
            Id = Long(c, "id"),
            Name = Str(c, "name") ?? "",
            Target = Str(c, "target") ?? "E1",
            Type = Str(c, "type") ?? "fixed",
            Ux = Num(c, "ux"),
            Uy = Num(c, "uy"),
            Kx = Num(c, "kx"),
            Ky = Num(c, "ky"),
            CaseId = LongOpt(c, "case_id"),
            Group = Str(c, "group"),
            SpringFrame = string.IsNullOrWhiteSpace(Str(c, "spring_frame")) ? "global" : Str(c, "spring_frame")!,
        };
        ReadBox(c, out var x0, out var y0, out var x1, out var y1);
        con.BoxX0 = x0; con.BoxY0 = y0; con.BoxX1 = x1; con.BoxY1 = y1;
        return con;
    }

    private static void ReadBox(JsonElement e, out double? x0, out double? y0, out double? x1, out double? y1)
    {
        x0 = y0 = x1 = y1 = null;
        if (!e.TryGetProperty("box", out var box) || box.ValueKind != JsonValueKind.Array || box.GetArrayLength() < 4)
            return;
        x0 = box[0].GetDouble();
        y0 = box[1].GetDouble();
        x1 = box[2].GetDouble();
        y1 = box[3].GetDouble();
    }

    private static IEnumerable<JsonElement> ReadArray(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array)
            yield break;
        foreach (var item in arr.EnumerateArray())
            yield return item;
    }

    private static string IdListJson(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var arr) || arr.ValueKind != JsonValueKind.Array)
            return "[]";
        return IdListJson(arr);
    }

    private static string IdListJson(JsonElement arr) =>
        JsonSerializer.Serialize(arr.EnumerateArray().Select(x => x.GetInt64()).ToArray());

    private static void SetMeta(ProjectData project, string key, string value)
    {
        var hit = project.Meta.FirstOrDefault(m => m.Key == key);
        if (hit == null)
            project.Meta.Add(new MetaEntry { Key = key, Value = value });
        else
            hit.Value = value;
    }

    private static string? Str(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var p) || p.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return null;
        return p.ValueKind == JsonValueKind.String ? p.GetString() : p.ToString();
    }

    private static bool TryNum(JsonElement e, string name, out double value)
    {
        value = 0;
        if (!e.TryGetProperty(name, out var p) || p.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return false;
        if (p.ValueKind == JsonValueKind.Number)
        {
            value = p.GetDouble();
            return true;
        }
        return double.TryParse(p.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    private static double? Num(JsonElement e, string name) =>
        TryNum(e, name, out var v) ? v : null;

    private static long Long(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt64() : 0;

    private static long? LongOpt(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt64() : null;

    private static int? IntOpt(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : null;

    private static bool Flag(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var p) || p.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return false;
        if (p.ValueKind == JsonValueKind.True) return true;
        if (p.ValueKind == JsonValueKind.False) return false;
        if (p.ValueKind == JsonValueKind.Number) return p.GetDouble() != 0;
        var s = p.ToString();
        return s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1";
    }
}
