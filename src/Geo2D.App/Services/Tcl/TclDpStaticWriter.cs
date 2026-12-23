using System.Globalization;
using System.IO;
using System.Text;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 摩尔-库仑静力 Tcl 组装。土体 MohrCoulomb 写自制 nDMaterial MohrCoulomb。
/// 脚本文件名仍为 dp_static.tcl（历史文件名）。Drucker-Prager 已移除，遇到该类型直接拒绝，不换算、不改成摩尔-库仑或弹性。
/// 四节点 quad，三角 tri31；可混入弹性面（SSPquad）；可嵌入简单 bonded 结构与锚杆。产品入口见 DpStaticCsharpSolve。
/// </summary>
public sealed class TclDpStaticWriter
{
    public const string ScriptFileName = "dp_static.tcl";
    public const string DispOutName = "dp_disp.out";
    public const string StressOutName = "dp_stress.out";
    public const string PlasticOutName = "dp_plastic.out";
    public const string ForceOutName = "dp_force.out";

    public sealed class DpMat
    {
        public double K { get; init; }
        public double G { get; init; }
        public double SigY { get; init; }
        public double Rho { get; init; }
        public double RhoBar { get; init; }
        public bool IsDp { get; init; }
        /// <summary>界面 MohrCoulomb，求解加载自制 MohrCoulomb.dll。</summary>
        public bool UseTrueMc { get; init; }
        /// <summary>真 MC：粘聚力 c（与 E 同量纲）。</summary>
        public double C { get; init; }
        /// <summary>真 MC：内摩擦角 φ（度）。</summary>
        public double PhiDeg { get; init; }
        /// <summary>真 MC：剪胀角 ψ（度）。</summary>
        public double PsiDeg { get; init; }
        /// <summary>弹性混入 / 真 MC 用 E/ν。</summary>
        public double E { get; init; }
        public double Nu { get; init; }
        public double Density { get; init; }
        /// <summary>历史字段。摩尔-库仑路径保持 0，不再写出内置 Drucker-Prager。</summary>
        public double Kinf { get; init; }
        public double Ko { get; init; }
        public double Delta1 { get; init; }
        public double Delta2 { get; init; }
        public double H { get; init; }
        public double Theta { get; init; }
    }

    public sealed class Input
    {
        public Dictionary<int, (double X, double Y)> Points { get; } = new();
        public List<(int Tag, IReadOnlyList<int> Conn, long RegionId)> Cells { get; } = new();
        public Dictionary<long, DpMat> Materials { get; } = new();
        public Dictionary<long, long> RegionMaterialId { get; } = new();
        public Dictionary<int, (int FixUx, int FixUy)> Fix { get; } = new();
        public Dictionary<int, double> LoadsFx { get; } = new();
        public Dictionary<int, double> LoadsFy { get; } = new();
        /// <summary>集中力矩 Mz（梁 ndf=3 节点）。</summary>
        public Dictionary<int, double> LoadsMz { get; } = new();
        /// <summary>边界弹簧 (node,kx,ky)。</summary>
        public List<(int Node, double Kx, double Ky)> Springs { get; } = new();
        /// <summary>强制位移 (node,dof)->value。</summary>
        public Dictionary<(int Node, int Dof), double> Disps { get; } = new();
        public double Thickness { get; set; } = 1.0;
        /// <summary>与 fix 同向被跳过的弹簧说明，写出时 puts 到求解日志。</summary>
        public List<string> BoundaryWarnings { get; } = new();
        public int NSteps { get; set; } = 10;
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

    public static bool IsDpOrMc(MaterialModel m)
    {
        var t = (m.Type ?? "").Trim();
        return t.Equals("DruckerPrager", StringComparison.OrdinalIgnoreCase)
               || t.Equals("MohrCoulomb", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsElastic(MaterialModel m)
    {
        var t = (m.Type ?? "").Trim();
        return t.Length == 0
               || t.Equals("ElasticIsotropic", StringComparison.OrdinalIgnoreCase)
               || t.Equals("elastic", StringComparison.OrdinalIgnoreCase)
               || t.Equals("Elastic", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>界面类型为 MohrCoulomb（不含显式 DruckerPrager）。</summary>
    public static bool IsMohrCoulomb(MaterialModel m)
    {
        var t = (m.Type ?? "").Trim();
        return t.Equals("MohrCoulomb", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>已移除的 Drucker-Prager 类型。求解路径应拒绝，不要写出。</summary>
    public static bool IsExplicitDruckerPrager(MaterialModel m) =>
        RemovedDruckerPrager.IsType(m.Type);

    /// <summary>摩尔-库仑一律走自制 DLL。不再按环境变量回退到内置 Drucker-Prager。</summary>
    public static bool PreferTrueMcPlugin(MaterialModel m) => IsMohrCoulomb(m);

    /// <summary>Tcl 行：nDMaterial MohrCoulomb …</summary>
    public static string FormatMcNdmLine(
        long mid, double c, double phiDeg, double psiDeg, double E, double nu, double density)
        => FormatMcNdmLine(mid, c, phiDeg, psiDeg, E, nu, density, null);

    /// <summary>带可选初应力（OpenSees 拉正）的摩尔-库仑行。</summary>
    public static string FormatMcNdmLine(
        long mid, double c, double phiDeg, double psiDeg, double E, double nu, double density,
        (double Sxx, double Syy, double Szz, double Sxy)? stress)
    {
        var inv = CultureInfo.InvariantCulture;
        var line = string.Create(inv,
            $"nDMaterial MohrCoulomb {mid} {c:G8} {phiDeg:G8} {psiDeg:G8} {E:G8} {nu:G8} {density:G8}");
        if (stress is { } s)
            line += string.Create(inv, $" {s.Sxx:G8} {s.Syy:G8} {s.Szz:G8} {s.Sxy:G8}");
        return line;
    }

    /// <summary>
    /// 从工程 + mesh_* 组装。至少有一个摩尔-库仑；允许混入弹性面。
    /// 空网格 / 硬化土不支持；简单结构经 TclStructElems 嵌入。
    /// 材料库含 Drucker-Prager 时拒绝，不写出、不改类型。
    /// </summary>
    public static Input BuildFromProject(ProjectData project, MeshTablesData mesh, double g = 9.81)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        g = TclMech.ResolveGravity(project, g);
        RemovedDruckerPrager.ThrowIfPresent(project);
        SoilMaterialMix.ThrowIfMultipleNonlinear(project);
        var prepared = ContactMesh.PrepareStatic(project, mesh);
        mesh = prepared.Mesh;
        TclMesh.RequireNonEmpty(mesh, "做摩尔-库仑静力 Tcl 求解。");

        var mats = project.Materials.ToDictionary(m => m.Id);
        var regions = project.Regions.ToDictionary(r => r.Id);
        var input = new Input();
        input.Thickness = TclMech.ReadThickness(project);
        (input.ConvTest, input.ConvTol, input.ConvIter) = TclConvergence.Read(project);
        input.ConvExplicit = TclConvergence.IsExplicit(project);
        if (project.LoadSteps is int steps && steps > 0)
            input.NSteps = steps;
        TclMesh.FillPoints(input.Points, mesh);

        var anyDp = false;
        foreach (var e in mesh.Elements)
        {
            if (e.RegionId is not long rid || !regions.TryGetValue(rid, out var region))
                throw new InvalidOperationException($"单元 {e.Id} 缺少 region_id 或区域不存在，无法绑定材料。");
            if (region.MaterialId is not long mid || !mats.TryGetValue(mid, out var mat))
                throw new InvalidOperationException($"区域 R{rid} 未赋材料，无法写摩尔-库仑静力 Tcl。");

            if (IsDpOrMc(mat))
            {
                anyDp = true;
                if (mat.E is not double E || mat.Nu is not double nu)
                    throw new InvalidOperationException($"材料 {mat.Name} 缺少 E/ν。");
                input.RegionMaterialId[rid] = mid;
                if (!input.Materials.ContainsKey(mid))
                {
                    if (IsExplicitDruckerPrager(mat))
                        RemovedDruckerPrager.ThrowIfPresent(new[] { mat });
                    var c = mat.C ?? 0.0;
                    var phi = mat.Phi ?? 30.0;
                    var psi = mat.Psi ?? 0.0;
                    input.Materials[mid] = new DpMat
                    {
                        IsDp = true,
                        UseTrueMc = true,
                        C = c, PhiDeg = phi, PsiDeg = psi,
                        E = E, Nu = nu, Density = mat.Rho ?? 0.0
                    };
                }
            }
            else if (IsElastic(mat))
            {
                if (mat.E is not double E || mat.Nu is not double nu)
                    throw new InvalidOperationException($"材料 {mat.Name} 缺少 E/ν。");
                input.RegionMaterialId[rid] = mid;
                if (!input.Materials.ContainsKey(mid))
                {
                    input.Materials[mid] = new DpMat
                    {
                        IsDp = false, E = E, Nu = nu, Density = mat.Rho ?? 0.0
                    };
                }
            }
            else
            {
                throw new InvalidOperationException(
                    $"材料 {mat.Name}（type={mat.Type}）不是摩尔-库仑或弹性。硬化土请走对应求解器。");
            }

            input.Cells.Add((e.Id, TclMesh.Conn(e, input.Points), rid));
        }

        if (!anyDp)
            throw new InvalidOperationException(
                "网格所用材料中无 MohrCoulomb；请用弹性求解器或检查材料类型。");

        var hasContact = prepared.Model.HasGeometry;
        input.Structs = TclMech.ApplyStaticBcsAndLoads(
            project, mesh, input.Points, input.Cells, input.RegionMaterialId,
            input.Fix, input.Springs, input.Disps,
            input.LoadsFx, input.LoadsFy, input.LoadsMz,
            input.Thickness, g, mid => input.Materials[mid].Density, input.BoundaryWarnings,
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

    public string Write(Input input, string tclPath,
        string? dispOutName = null, string? stressOutName = null, string? plasticOutName = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Points.Count == 0 || input.Cells.Count == 0)
            throw new InvalidOperationException("Input 无节点或单元。");

        var dir = Path.GetDirectoryName(Path.GetFullPath(tclPath))!;
        Directory.CreateDirectory(dir);
        dispOutName ??= DispOutName;
        stressOutName ??= StressOutName;
        plasticOutName ??= PlasticOutName;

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
        sb.AppendLine("model basic -ndm 2 -ndf 2");
        foreach (var mid in used.OrderBy(x => x))
        {
            var m = input.Materials[mid];
            if (m.IsDp && m.UseTrueMc)
            {
                sb.AppendLine(FormatMcNdmLine(mid, m.C, m.PhiDeg, m.PsiDeg, m.E, m.Nu, m.Density));
            }
            else if (m.IsDp)
            {
                throw new InvalidOperationException(
                    "求解记录要求写出 Drucker-Prager，产品已移除该本构，无法求解，也不会改为摩尔-库仑或弹性。");
            }
            else
            {
                sb.AppendLine(string.Create(inv,
                    $"nDMaterial ElasticIsotropic {mid} {m.E:G8} {m.Nu:G8} {m.Density:G8}"));
            }
        }

        TclMesh.EmitNodes(sb, input.Points, inv);

        var soilEles = new List<int>();
        foreach (var (etag, conn, rid) in input.Cells)
        {
            var mid = input.RegionMaterialId[rid];
            var m = input.Materials[mid];
            soilEles.Add(etag);
            var quad = m.IsDp ? TclMesh.QuadKind.Quad : TclMesh.QuadKind.SspQuad;
            TclMesh.EmitSolidElement(sb, etag, conn, input.Thickness, (int)mid, quad, inv);
        }

        TclMech.EmitFixes(sb, input.Fix, input.BoundaryWarnings);
        ContactLife.EmitWarnings(sb, input.Contact);
        TclMech.EmitSupports(sb, input.Structs, input.Springs, input.Points);
        ContactLife.Create(input.Contact)?.EmitStaticBirth(sb);
        TclMech.EmitLoadPattern(sb, "Linear", input.LoadsFx, input.LoadsFy, input.LoadsMz, input.Disps, inv);

        var nsteps = Math.Max(input.NSteps, 1);
        var dl0 = 1.0 / nsteps;
        sb.AppendLine(TclMixedDof.SystemLine(input.Contact?.NeedsUmfPack(null) == true));
        sb.AppendLine("numberer RCM");
        sb.AppendLine(TclMixedDof.ConstraintsLine(
            input.Structs, springsOrDisps: input.Springs.Count > 0 || input.Disps.Count > 0));
        var convLine = TclMixedDof.SolveTestLine(
            TclMixedDof.HasMixedNdf(input.Structs), input.ConvExplicit, input.ConvTest, input.ConvTol, input.ConvIter);
        sb.AppendLine(string.Create(inv, $"integrator LoadControl {dl0:G8}"));
        sb.AppendLine(convLine);
        sb.AppendLine("algorithm Newton");
        sb.AppendLine("analysis Static");

        sb.AppendLine($"set ok [analyze {nsteps}]");
        TclConvergence.EmitStopUnlessConverged(sb);

        sb.AppendLine("set geo2dSoilEles {" + string.Join(" ", soilEles) + "}");
        sb.AppendLine($"set fp [open \"{dispOutName}\" w]");
        sb.AppendLine("foreach n [getNodeTags] {");
        sb.AppendLine("  puts $fp \"$n [nodeDisp $n 1] [nodeDisp $n 2]\"");
        sb.AppendLine("}");
        sb.AppendLine("close $fp");
        sb.AppendLine("puts DISP_FILE_OK");

        // 土体应力/塑性状态与 TclResultDump 的共享写出等价（结构单元 stresses 返回空表、被守卫跳过），
        // 不再内联重复实现，避免两份逻辑漂移。
        TclResultDump.EmitAveragedStress(sb, stressOutName);
        TclResultDump.EmitPlastic(sb, plasticOutName);
        TclResultDump.EmitLocalForces(sb, ForceOutName);
        ContactLife.EmitDump(sb, "contact.out", input.Contact);
        TclReactions.Emit(sb, input.Springs);
        sb.AppendLine("exit");

        File.WriteAllText(tclPath, sb.ToString(), new UTF8Encoding(false));
        return tclPath;
    }

    /// <summary>
    /// 读 mesh_* 写出 results/dp_static.tcl。
    /// DpStaticCsharpSolve.RunAsync 调用 Write / OpenSeesRunner。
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
}
