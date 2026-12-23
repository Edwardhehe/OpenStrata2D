using System.Globalization;
using System.IO;
using System.Text;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 特征/模态 Tcl 组装（对齐 Scripts/tcl_mech/eigen_modal.py，并扩展结构/约束/HS）。
/// mesh_* + 弹性或 HS（Eur/E50→ElasticIsotropic，ρ>0）+ 包围盒/Constraints + 简单结构 → eigen N；荷载忽略。
/// 强制位移按固定自由度处理（模态）；边界弹簧进入刚度；结构 pins + Emit（对齐胖脚本 pins，并补刚度）。
/// consistent→enhancedQuad；lumped→SSPquad/quad；三角→tri31（集中质量）。
/// </summary>
public sealed class TclEigenModalWriter
{
    public const string DefaultElement = "SSPquad";
    public const string ScriptFileName = "eigen_modal.tcl";
    public const string EigenValuesOutName = "eigen_values.out";
    public const string EigenModesOutName = "eigen_modes.out";
    public const string MassConsistent = "consistent";
    public const string MassLumped = "lumped";

    public sealed class Input
    {
        public Dictionary<int, (double X, double Y)> Points { get; } = new();
        public List<(int Tag, IReadOnlyList<int> Conn, long RegionId)> Cells { get; } = new();
        public Dictionary<long, (double E, double Nu, double Rho)> Materials { get; } = new();
        public Dictionary<long, long> RegionMaterialId { get; } = new();
        public Dictionary<int, (int FixUx, int FixUy)> Fix { get; } = new();
        /// <summary>边界弹簧 (node,kx,ky)。</summary>
        public List<(int Node, double Kx, double Ky)> Springs { get; } = new();
        /// <summary>强制位移已并入 Fix；保留供诊断。</summary>
        public Dictionary<(int Node, int Dof), double> Disps { get; } = new();
        /// <summary>简单结构 plan；无构件时为 null。</summary>
        public TclStructElems.Plan? Structs { get; set; }
        public double Thickness { get; set; } = 1.0;
        /// <summary>与 fix 同向被跳过的弹簧说明，写出时 puts 到求解日志。</summary>
        public List<string> BoundaryWarnings { get; } = new();
        public int NumModes { get; set; } = 5;
        public string MassModel { get; set; } = MassConsistent;
        public string Element { get; set; } = DefaultElement;
    }

    public static string NormalizeMassModel(string? massModel)
    {
        var s = (massModel ?? MassConsistent).Trim().ToLowerInvariant();
        if (s is "lumped" or "material_rho_lumped" or "ssp" or "sspquad")
            return MassLumped;
        return MassConsistent;
    }

    public static string MassModelTag(string? massModel) =>
        NormalizeMassModel(massModel) == MassLumped
            ? "material_rho_lumped"
            : "material_rho_consistent";

    /// <summary>从工程 + mesh_* 组装 Input。材料密度须 ρ>0。</summary>
    public static Input BuildFromProject(ProjectData project, MeshTablesData mesh)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        RemovedDruckerPrager.ThrowIfPresent(project);
        SoilMaterialMix.ThrowIfMultipleNonlinear(project);
        ContactGuard.ThrowIfUnknown(project);
        if (ContactGuard.HasContactMember(project))
            throw new InvalidOperationException(Loc.Get("Contact.Err.Eigen"));
        TclMesh.RequireNonEmpty(mesh, "做特征/模态 Tcl。");

        var mats = project.Materials.ToDictionary(m => m.Id);
        var regions = project.Regions.ToDictionary(r => r.Id);
        var input = new Input
        {
            NumModes = Math.Max(1, project.EigenNumModes),
            MassModel = NormalizeMassModel(project.EigenMassModel),
            Thickness = TclMech.ReadThickness(project),
            Element = DefaultElement,
        };

        TclMesh.FillPoints(input.Points, mesh);

        foreach (var e in mesh.Elements)
        {
            if (e.RegionId is not long rid || !regions.TryGetValue(rid, out var region))
                throw new InvalidOperationException($"单元 {e.Id} 缺少 region_id 或区域不存在，无法绑定材料。");
            if (region.MaterialId is not long mid || !mats.TryGetValue(mid, out var mat))
                throw new InvalidOperationException($"区域 {rid} 未绑定有效材料，无法写特征/模态 Tcl。");

            input.RegionMaterialId[rid] = mid;
            if (!input.Materials.ContainsKey(mid))
                input.Materials[mid] = ResolveEigenProps(mat);
            input.Cells.Add((e.Id, TclMesh.Conn(e, input.Points), rid));
        }

        ValidateDensity(input);
        TclMech.ApplyBoundaries(
            input.Fix, input.Springs, input.Disps, project, mesh, input.Points, input.Thickness, input.BoundaryWarnings);
        // 模态：强制位移 → 固定自由度（不做 sp）
        foreach (var ((n, dof), _) in input.Disps)
        {
            var cur = input.Fix.GetValueOrDefault(n);
            if (dof == 1) input.Fix[n] = (1, cur.FixUy);
            else if (dof == 2) input.Fix[n] = (cur.FixUx, 1);
        }
        if (project.StructMembers.Count > 0)
        {
            input.Structs = TclStructElems.BuildFromProject(project, mesh);
            // no_rot 落在梁孪生上时锁孪生 rz（土体节点无转角自由度，由 Apply 按约定跳过）。
            TclConstraints.ApplyNoRotToPlan(project, mesh, input.Points, input.Structs);
            if (input.Structs is { } plan)
            {
                foreach (var n in plan.Pins)
                {
                    // GEN 节点尚未创建，且 ndf 可能为 3；交给 TclStructElems.Emit 在建点后按自由度施加。
                    if (plan.Gen.ContainsKey(n)) continue;
                    if (!input.Points.ContainsKey(n)) continue;
                    input.Fix[n] = (1, 1);
                }
            }
        }
        return input;
    }

    /// <summary>弹性、摩尔-库仑直接取 E/ν/ρ；硬化土用 Eur（缺则 E50）+ ν + ρ。Drucker-Prager 在组装前拒绝，不换成弹性。</summary>
    public static (double E, double Nu, double Rho) ResolveEigenProps(MaterialModel mat)
    {
        ArgumentNullException.ThrowIfNull(mat);
        var rho = mat.Rho ?? 0.0;
        if (HardeningSoilProps.IsHs(mat.Type))
        {
            var props = HardeningSoilProps.Props16(mat);
            var E = mat.E is > 0 ? mat.E.Value : (props[2] > 0 ? props[2] : props[0]);
            var nu = mat.Nu is double n ? n : props[7];
            return (E, nu, rho);
        }
        return (mat.E ?? 0.0, mat.Nu ?? 0.0, rho);
    }

    public static void ValidateDensity(Input input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var used = new HashSet<long>();
        foreach (var (_, _, rid) in input.Cells)
        {
            if (input.RegionMaterialId.TryGetValue(rid, out var mid))
                used.Add(mid);
        }

        var bad = new List<string>();
        foreach (var mid in used.OrderBy(x => x))
        {
            if (!input.Materials.TryGetValue(mid, out var m))
            {
                bad.Add($"material {mid} missing");
                continue;
            }
            if (!(m.Rho > 0.0))
                bad.Add($"id={mid} rho={m.Rho}");
        }
        if (bad.Count > 0)
            throw new InvalidOperationException(
                "特征值分析需要材料密度 ρ>0（kg/m3），以下材料无效: " + string.Join("; ", bad));
    }

    /// <summary>写出 eigen_modal.tcl；特征值/振型输出与 Tcl 同目录（basename）。</summary>
    public string Write(Input input, string tclPath,
        string? eigenOutName = null, string? modesOutName = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Points.Count == 0 || input.Cells.Count == 0)
            throw new InvalidOperationException("Input 无节点或单元。");
        ValidateDensity(input);

        var nModes = Math.Max(1, input.NumModes);
        var mm = NormalizeMassModel(input.MassModel);
        var inv = CultureInfo.InvariantCulture;
        var dir = Path.GetDirectoryName(Path.GetFullPath(tclPath))!;
        Directory.CreateDirectory(dir);
        eigenOutName ??= EigenValuesOutName;
        modesOutName ??= EigenModesOutName;

        var used = new HashSet<long>();
        foreach (var (_, _, rid) in input.Cells)
        {
            if (input.RegionMaterialId.TryGetValue(rid, out var mid))
                used.Add(mid);
        }

        var sb = new StringBuilder();
        sb.AppendLine("wipe");
        sb.AppendLine("model basic -ndm 2 -ndf 2");
        foreach (var mid in used.OrderBy(x => x))
        {
            var (E, nu, rho) = input.Materials[mid];
            sb.AppendLine(string.Create(inv,
                $"nDMaterial ElasticIsotropic {mid} {E:G8} {nu:G8} {rho:G8}"));
        }
        TclMesh.EmitNodes(sb, input.Points, inv);

        foreach (var (etag, conn, rid) in input.Cells)
        {
            if (!input.RegionMaterialId.TryGetValue(rid, out var mid))
                throw new InvalidOperationException($"单元 {etag} 区域 {rid} 无材料映射。");
            if (conn.Count == 4)
                sb.AppendLine(QuadElementLine(etag, conn, mid, input.Thickness, mm, input.Element));
            else
                TclMesh.EmitSolidElement(sb, etag, conn, input.Thickness, (int)mid, TclMesh.QuadKind.Quad, inv);
        }

        TclMech.EmitFixes(sb, input.Fix, input.BoundaryWarnings);
        TclMech.EmitSupports(sb, input.Structs, input.Springs, input.Points);

        sb.AppendLine("system BandGeneral");
        sb.AppendLine("numberer RCM");
        sb.AppendLine(TclMixedDof.ConstraintsLine(
            input.Structs, springsOrDisps: input.Springs.Count > 0));
        sb.AppendLine($"set numModes {nModes}");
        sb.AppendLine("set lambda [eigen $numModes]");
        sb.AppendLine("puts EIGEN_OK");
        sb.AppendLine("puts \"EIGEN_LAMBDA $lambda\"");

        sb.AppendLine($"set fe [open \"{eigenOutName}\" w]");
        sb.AppendLine("set i 1");
        sb.AppendLine("foreach lam $lambda {");
        sb.AppendLine("  set omega [expr {sqrt($lam)}]");
        sb.AppendLine("  set freq [expr {$omega / (2.0 * acos(-1.0))}]");
        sb.AppendLine("  set period [expr {($freq > 0.0) ? (1.0 / $freq) : 0.0}]");
        sb.AppendLine("  puts $fe \"$i $lam $omega $freq $period\"");
        sb.AppendLine("  incr i");
        sb.AppendLine("}");
        sb.AppendLine("close $fe");
        sb.AppendLine("puts EIGEN_FILE_OK");

        sb.AppendLine($"set fm [open \"{modesOutName}\" w]");
        sb.AppendLine("puts $fm \"mode node ux uy\"");
        sb.AppendLine("for {set m 1} {$m <= $numModes} {incr m} {");
        sb.AppendLine("  foreach n [getNodeTags] {");
        sb.AppendLine("    set ux [nodeEigenvector $n $m 1]");
        sb.AppendLine("    set uy [nodeEigenvector $n $m 2]");
        sb.AppendLine("    puts $fm \"$m $n $ux $uy\"");
        sb.AppendLine("  }");
        sb.AppendLine("}");
        sb.AppendLine("close $fm");
        sb.AppendLine("puts MODE_FILE_OK");
        sb.AppendLine("exit");

        File.WriteAllText(tclPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return tclPath;
    }

    public static string QuadElementLine(
        int etag, IReadOnlyList<int> n, long mid, double thickness,
        string massModel, string element)
    {
        var mm = NormalizeMassModel(massModel);
        if (mm == MassConsistent)
            return TclMesh.SolidElementLine(etag, n, thickness, (int)mid, TclMesh.QuadKind.EnhancedQuad);

        var ele = element is "SSPquad" or "quad" ? element : "SSPquad";
        var kind = ele == "SSPquad" ? TclMesh.QuadKind.SspQuad : TclMesh.QuadKind.Quad;
        return TclMesh.SolidElementLine(etag, n, thickness, (int)mid, kind);
    }
}
