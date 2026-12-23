using System.Globalization;
using System.IO;
using System.Text;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 弹性静力 Tcl 组装（对齐 Scripts/tcl_mech/elastic_static.py）。
/// 从 mesh_* 表 + 工程材料/旧包围盒边界/自重荷载写出 .tcl；可嵌入简单 bonded 结构与锚杆（可含预应力 InitStress；TclStructElems）。
/// </summary>
public sealed class TclElasticStaticWriter
{
    public const string DefaultElement = "SSPquad";
    public const string ScriptFileName = "elastic_static.tcl";
    public const string DispOutName = "elastic_disp.out";
    public const string StressOutName = "elastic_stress.out";
    public const string ForceOutName = "elastic_force.out";

    /// <summary>组装输入（已解析的节点/单元/材料/约束/节点力）。</summary>
    public sealed class Input
    {
        public Dictionary<int, (double X, double Y)> Points { get; } = new();
        /// <summary>单元：(tag, 节点连接, 区域Id)。</summary>
        public List<(int Tag, IReadOnlyList<int> Conn, long RegionId)> Cells { get; } = new();
        public Dictionary<long, (double E, double Nu, double Rho)> Materials { get; } = new();
        public Dictionary<long, long> RegionMaterialId { get; } = new();
        public Dictionary<int, (int FixUx, int FixUy)> Fix { get; } = new();
        public Dictionary<int, double> LoadsFx { get; } = new();
        public Dictionary<int, double> LoadsFy { get; } = new();
        /// <summary>集中力矩 Mz（梁 ndf=3 节点）。</summary>
        public Dictionary<int, double> LoadsMz { get; } = new();
        /// <summary>边界弹簧 (node,kx,ky)，对齐 build_constraints springs。</summary>
        public List<(int Node, double Kx, double Ky)> Springs { get; } = new();
        /// <summary>强制位移 (node,dof)->value，对齐 build_constraints disps。</summary>
        public Dictionary<(int Node, int Dof), double> Disps { get; } = new();
        public double Thickness { get; set; } = 1.0;
        /// <summary>与 fix 同向被跳过的弹簧说明，写出时 puts 到求解日志。</summary>
        public List<string> BoundaryWarnings { get; } = new();
        public int NSteps { get; set; } = 1;
        public string Element { get; set; } = DefaultElement;
        /// <summary>简单结构 plan；无构件时为 null。</summary>
        public TclStructElems.Plan? Structs { get; set; }
        public string ConvTest { get; set; } = TclConvergence.DefaultTest;
        public double ConvTol { get; set; } = TclConvergence.DefaultTol;
        public int ConvIter { get; set; } = TclConvergence.DefaultIter;
        /// <summary>工况准则偏离默认三元组时为真。</summary>
        public bool ConvExplicit { get; set; }
        /// <summary>零厚度接触。无接触时为 null。</summary>
        public ContactModel? Contact { get; set; }
    }

    /// <summary>
    /// 从工程 + 网格三表组装 Input。mesh_nodes/elements 为空则抛出明确错误。
    /// 最小集：弹性材料、包围盒 Boundaries、gravity 自重均分到单元节点；不做阶段/HS/渗流。
    /// </summary>
    public static Input BuildFromProject(ProjectData project, MeshTablesData mesh, double g = 9.81)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        g = TclMech.ResolveGravity(project, g);
        RemovedDruckerPrager.ThrowIfPresent(project);

        var prepared = ContactMesh.PrepareStatic(project, mesh);
        mesh = prepared.Mesh;
        TclMesh.RequireNonEmpty(mesh, "做弹性静力 Tcl 求解。");
        var mats = project.Materials.ToDictionary(m => m.Id);
        var regions = project.Regions.ToDictionary(r => r.Id);
        var input = new Input();
        input.Thickness = TclMech.ReadThickness(project);
        (input.ConvTest, input.ConvTol, input.ConvIter) = TclConvergence.Read(project);
        input.ConvExplicit = TclConvergence.IsExplicit(project);
        if (project.LoadSteps is int steps && steps > 0)
            input.NSteps = steps;
        TclMesh.FillPoints(input.Points, mesh);

        foreach (var e in mesh.Elements)
        {
            if (e.RegionId is not long rid || !regions.TryGetValue(rid, out var region))
                throw new InvalidOperationException($"单元 {e.Id} 缺少 region_id 或区域不存在，无法绑定材料。");
            if (region.MaterialId is not long mid || !mats.TryGetValue(mid, out var mat))
                throw new InvalidOperationException($"区域 R{rid} 未赋材料，无法写弹性静力 Tcl。");
            if (!IsElastic(mat))
                throw new InvalidOperationException(
                    $"材料 {mat.Name}（type={mat.Type}）非本步支持的弹性；MC/DP/HS 请仍走胖脚本或后续 Tcl 路径。");
            if (mat.E is not double E || mat.Nu is not double nu)
                throw new InvalidOperationException($"材料 {mat.Name} 缺少 E/ν。");

            input.RegionMaterialId[rid] = mid;
            if (!input.Materials.ContainsKey(mid))
                input.Materials[mid] = (E, nu, mat.Rho ?? 0.0);
            input.Cells.Add((e.Id, TclMesh.Conn(e, input.Points), rid));
        }

        var hasContact = prepared.Model.HasGeometry;
        input.Structs = TclMech.ApplyStaticBcsAndLoads(
            project, mesh, input.Points, input.Cells, input.RegionMaterialId,
            input.Fix, input.Springs, input.Disps,
            input.LoadsFx, input.LoadsFy, input.LoadsMz,
            input.Thickness, g, mid => input.Materials[mid].Rho, input.BoundaryWarnings,
            includePointForces: !hasContact);
        input.Contact = hasContact ? prepared.Model : null;
        if (input.Contact != null)
        {
            ContactMesh.CopySupports(input.Contact, input.Fix, input.Springs, input.Disps);
            TclMech.ApplyContactPointLoads(input.Contact, mesh, project, input.Points, input.LoadsFx, input.LoadsFy);
            ContactLife.NoteUserFrictionInInitial(input.Contact, initialStep: true, activeStructs: null);
        }
        return input;
    }

    /// <summary>写出 Tcl；位移/应力输出与 Tcl 同目录（basename，兼容 OpenSees 中文路径）。</summary>
    public string Write(Input input, string tclPath, string? dispOutName = null, string? stressOutName = null, string? forceOutName = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Points.Count == 0 || input.Cells.Count == 0)
            throw new InvalidOperationException("Input 无节点或单元。");

        var dir = Path.GetDirectoryName(Path.GetFullPath(tclPath))!;
        Directory.CreateDirectory(dir);
        dispOutName ??= DispOutName;
        stressOutName ??= StressOutName;
        forceOutName ??= ForceOutName;

        var used = new HashSet<long>();
        foreach (var (_, _, rid) in input.Cells)
        {
            if (!input.RegionMaterialId.TryGetValue(rid, out var mid))
                throw new InvalidOperationException($"区域 {rid} 无材料映射。");
            used.Add(mid);
        }

        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("wipe");
        sb.AppendLine("model BasicBuilder -ndm 2 -ndf 2");
        foreach (var mid in used.OrderBy(x => x))
        {
            var (E, nu, rho) = input.Materials[mid];
            sb.AppendLine(string.Create(inv, $"nDMaterial ElasticIsotropic {mid} {E:G8} {nu:G8} {rho:G8}"));
        }
        TclMesh.EmitNodes(sb, input.Points, inv);

        var ele = input.Element is "SSPquad" or "quad" ? input.Element : DefaultElement;
        var quad = ele == "SSPquad" ? TclMesh.QuadKind.SspQuad : TclMesh.QuadKind.Quad;
        foreach (var (etag, conn, rid) in input.Cells)
            TclMesh.EmitSolidElement(sb, etag, conn, input.Thickness, (int)input.RegionMaterialId[rid], quad, inv);

        TclMech.EmitFixes(sb, input.Fix, input.BoundaryWarnings);
        ContactLife.EmitWarnings(sb, input.Contact);
        TclMech.EmitSupports(sb, input.Structs, input.Springs, input.Points);
        ContactLife.Create(input.Contact)?.EmitStaticBirth(sb);
        TclMech.EmitLoadPattern(sb, "Linear", input.LoadsFx, input.LoadsFy, input.LoadsMz, input.Disps, inv);

        var nsteps = Math.Max(input.NSteps, 1);
        sb.AppendLine(TclMixedDof.SystemLine(input.Contact?.NeedsUmfPack(null) == true));
        sb.AppendLine("numberer RCM");
        sb.AppendLine(TclMixedDof.ConstraintsLine(
            input.Structs, springsOrDisps: input.Springs.Count > 0 || input.Disps.Count > 0));
        var convLine = TclMixedDof.SolveTestLine(
            TclMixedDof.HasMixedNdf(input.Structs), input.ConvExplicit, input.ConvTest, input.ConvTol, input.ConvIter);
        sb.AppendLine(string.Create(inv, $"integrator LoadControl {1.0 / nsteps:G8}"));
        sb.AppendLine(convLine);
        sb.AppendLine("algorithm Newton");
        sb.AppendLine("analysis Static");
        TclMixedDof.EmitAnalyze(sb, nsteps);
        TclConvergence.EmitStopUnlessConverged(sb);
        sb.AppendLine($"set fp [open \"{dispOutName}\" w]");
        sb.AppendLine("foreach n [getNodeTags] {");
        sb.AppendLine("  puts $fp \"$n [nodeDisp $n 1] [nodeDisp $n 2]\"");
        sb.AppendLine("}");
        sb.AppendLine("close $fp");
        sb.AppendLine("puts DISP_FILE_OK");
        TclResultDump.EmitAveragedStress(sb, stressOutName);
        TclResultDump.EmitLocalForces(sb, forceOutName);
        ContactLife.EmitDump(sb, "contact.out", input.Contact);
        TclReactions.Emit(sb, input.Springs);
        sb.AppendLine("exit");

        File.WriteAllText(tclPath, sb.ToString(), new UTF8Encoding(false));
        return tclPath;
    }

    /// <summary>
    /// 从工程路径读 mesh_* 表并写出 results/elastic_static.tcl。
    /// 下一步 SolveAsync（仅 ElasticStatic）可接此方法 + OpenSeesRunner.RunTcl。
    /// </summary>
    public string WriteFromProject(ProjectData project, ProjectDbService? db = null, string? outDir = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (string.IsNullOrWhiteSpace(project.DbPath) && string.IsNullOrWhiteSpace(project.ProjectPath))
            throw new InvalidOperationException("工程路径未知，无法读取 mesh_* 表。");

        db ??= new ProjectDbService();
        var mesh = db.LoadMeshTables(project.DbPath ?? project.ProjectPath);
        var input = BuildFromProject(project, mesh);
        var dir = outDir ?? Path.Combine(project.ProjectPath, "results");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, ScriptFileName);
        return Write(input, path);
    }

    private static bool IsElastic(MaterialModel m)
    {
        var t = (m.Type ?? "").Trim();
        return t.Length == 0
               || t.Equals("ElasticIsotropic", StringComparison.OrdinalIgnoreCase)
               || t.Equals("elastic", StringComparison.OrdinalIgnoreCase)
               || t.Equals("Elastic", StringComparison.OrdinalIgnoreCase);
    }

}
