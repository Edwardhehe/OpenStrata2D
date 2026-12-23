using System.Globalization;
using System.IO;
using System.Text;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// HS 静力 Tcl。不写 K0；K0 只属于施工阶段。
/// 节点力来自当前荷载组：组里有自重才有自重，有边压才有边压。这些力从 0 加到 1，每步用分析工况上的收敛准则。
/// 可嵌入简单 bonded 结构（TclStructElems）。产品路径由 HsOpenseesCsharpSolve 调用。
/// </summary>
public sealed class TclHsStaticWriter
{
    public const string ScriptFileName = "hs_static.tcl";
    public const string DispOutName = "hs_disp.out";
    public const string StressOutName = "hs_stress.out";
    public const string ForceOutName = "hs_force.out";
    public const double DefaultG = 9.81;

    public sealed class HsMat
    {
        public double[] Props16 { get; init; } = Array.Empty<double>();
        public double Rho { get; init; }
        public double K0nc { get; init; }
    }

    public sealed class Input
    {
        public Dictionary<int, (double X, double Y)> Points { get; } = new();
        public List<(int Tag, IReadOnlyList<int> Conn, long RegionId)> Cells { get; } = new();
        public Dictionary<long, HsMat> Materials { get; } = new();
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
        public double G { get; set; } = DefaultG;
        /// <summary>静力不用 K0，恒为 false。保留字段以免旧结果键失效。</summary>
        public bool K0Ic { get; set; }
        /// <summary>简单结构 plan；无构件时为 null。</summary>
        public TclStructElems.Plan? Structs { get; set; }
        /// <summary>分析工况上的收敛准则。静力全程使用，不另放宽。</summary>
        public string ConvTest { get; set; } = TclConvergence.DefaultTest;
        public double ConvTol { get; set; } = TclConvergence.DefaultTol;
        public int ConvIter { get; set; } = TclConvergence.DefaultIter;
        /// <summary>工况准则偏离默认三元组时为真。</summary>
        public bool ConvExplicit { get; set; }
        /// <summary>零厚度接触。无接触时为 null。</summary>
        public ContactModel? Contact { get; set; }
    }

    public static Input BuildFromProject(ProjectData project, MeshTablesData mesh, double g = DefaultG)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        g = TclMech.ResolveGravity(project, g, DefaultG);
        RemovedDruckerPrager.ThrowIfPresent(project);
        var prepared = ContactMesh.PrepareStatic(project, mesh);
        mesh = prepared.Mesh;
        TclMesh.RequireNonEmpty(mesh, "做 HS 静力 Tcl 求解。");

        var mats = project.Materials.ToDictionary(m => m.Id);
        var regions = project.Regions.ToDictionary(r => r.Id);
        var input = new Input { G = g, K0Ic = false };
        input.Thickness = TclMech.ReadThickness(project);
        (input.ConvTest, input.ConvTol, input.ConvIter) = TclConvergence.Read(project);
        input.ConvExplicit = TclConvergence.IsExplicit(project);
        TclMesh.FillPoints(input.Points, mesh);

        foreach (var e in mesh.Elements)
        {
            if (e.RegionId is not long rid || !regions.TryGetValue(rid, out var region))
                throw new InvalidOperationException($"单元 {e.Id} 缺少 region_id 或区域不存在，无法绑定材料。");
            if (region.MaterialId is not long mid || !mats.TryGetValue(mid, out var mat))
                throw new InvalidOperationException($"区域 R{rid} 未赋材料，无法写 HS 静力 Tcl。");
            if (!HardeningSoilProps.IsHs(mat.Type))
                throw new InvalidOperationException(
                    $"材料 {mat.Name}（type={mat.Type}）非 HardeningSoil；本路径要求全土 HS。");

            input.RegionMaterialId[rid] = mid;
            if (!input.Materials.ContainsKey(mid))
            {
                var props = HardeningSoilProps.Props16(mat);
                input.Materials[mid] = new HsMat
                {
                    Props16 = props,
                    Rho = mat.Rho ?? 0.0,
                    K0nc = props[9],
                };
            }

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

    /// <summary>写出 Tcl（basename 输出文件，兼容 OpenSees 中文路径）。</summary>
    public string Write(Input input, string tclPath, string? dispOutName = null, string? stressOutName = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Points.Count == 0 || input.Cells.Count == 0)
            throw new InvalidOperationException("Input 无节点或单元。");

        var dir = Path.GetDirectoryName(Path.GetFullPath(tclPath))!;
        Directory.CreateDirectory(dir);
        dispOutName ??= DispOutName;
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();

        void L(string s) => sb.AppendLine(s);

        L("wipe");
        L("fconfigure stdout -buffering line");
        L("fconfigure stderr -buffering line");
        L("model basic -ndm 2 -ndf 2");

        var eleMid = new Dictionary<int, int>();
        foreach (var mid in input.Materials.Keys.OrderBy(x => x))
            EmitHsMaterial(sb, (int)mid, input.Materials[mid], null, inv);
        foreach (var (etag, _, rid) in input.Cells)
            eleMid[etag] = (int)input.RegionMaterialId[rid];

        TclMesh.EmitNodes(sb, input.Points, inv);

        foreach (var (etag, conn, _) in input.Cells)
            TclMesh.EmitSolidElement(sb, etag, conn, input.Thickness, eleMid[etag], TclMesh.QuadKind.Quad, inv);

        TclMech.EmitFixes(sb, input.Fix, input.BoundaryWarnings);
        ContactLife.EmitWarnings(sb, input.Contact);
        TclMech.EmitSupports(sb, input.Structs, input.Springs, input.Points);
        ContactLife.Create(input.Contact)?.EmitStaticBirth(sb);
        // 荷载组已经筛进 Loads*：有自重才有节点自重，没有就不加。
        TclMech.EmitLoadPattern(
            sb, "Linear",
            input.LoadsFx, input.LoadsFy, input.LoadsMz, input.Disps, inv);

        EmitAnalysisBlock(
            sb, TclMixedDof.HasMixedNdf(input.Structs), input.ConvExplicit,
            input.ConvTest, input.ConvTol, input.ConvIter,
            input.Contact?.NeedsUmfPack(null) == true);
        var od = Path.GetFileName(dispOutName).Replace("\\", "/");
        L($"set fp [open \"{od}\" w]");
        L("foreach n [getNodeTags] {");
        L("  puts $fp \"$n [nodeDisp $n 1] [nodeDisp $n 2]\"");
        L("}");
        L("close $fp");
        L("puts DISP_FILE_OK");
        TclResultDump.EmitAveragedStress(sb, Path.GetFileName(stressOutName ?? StressOutName).Replace("\\", "/"));
        TclResultDump.EmitLocalForces(sb, Path.GetFileName(ForceOutName).Replace("\\", "/"));
        ContactLife.EmitDump(sb, "contact.out", input.Contact);
        TclReactions.Emit(sb, input.Springs);
        L("exit");

        File.WriteAllText(tclPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return tclPath;
    }

    public static (double Sxx, double Syy, double S33, double Sxy) K0StressForCell(
        IReadOnlyDictionary<int, (double X, double Y)> points,
        IReadOnlyList<int> conn,
        HsMat mat,
        double g = DefaultG,
        double? yTop = null)
    {
        var ys = conn.Select(n => points[n].Y).ToList();
        var yc = ys.Average();
        var top = yTop ?? points.Values.Max(p => p.Y);
        var depth = Math.Max(top - yc, 0.0);
        var sigV = mat.Rho * g * depth;
        var k0 = mat.K0nc;
        var sigH = k0 * sigV;
        return (sigH, sigV, sigH, 0.0);
    }

    private static void EmitHsMaterial(
        StringBuilder sb, int mid, HsMat mat,
        (double Sxx, double Syy, double S33, double Sxy)? init,
        CultureInfo inv)
    {
        var args = string.Join(" ", mat.Props16.Select(x => x.ToString("G17", inv)));
        var rho = mat.Rho.ToString("G8", inv);
        if (init is { } s && (Math.Abs(s.Sxx) > 0 || Math.Abs(s.Syy) > 0 || Math.Abs(s.S33) > 0 || Math.Abs(s.Sxy) > 0))
        {
            sb.AppendLine(
                $"nDMaterial HardeningSoil {mid} {args} {rho} " +
                $"{s.Sxx.ToString("G8", inv)} {s.Syy.ToString("G8", inv)} " +
                $"{s.S33.ToString("G8", inv)} {s.Sxy.ToString("G8", inv)}");
        }
        else
        {
            sb.AppendLine($"nDMaterial HardeningSoil {mid} {args} {rho}");
        }
    }

    /// <summary>
    /// 把当前荷载一次加到 1。只用分析工况上的准则和 Newton。
    /// 荷载组里没有力时，空荷载模式同样走到 1。
    /// </summary>
    private static void EmitAnalysisBlock(
        StringBuilder sb, bool mixedNdf, bool explicitConv, string convTest, double convTol, int convIter,
        bool asymmetricContact = false)
    {
        void L(string s) => sb.AppendLine(s);
        var convLine = TclMixedDof.SolveTestLine(mixedNdf, explicitConv, convTest, convTol, convIter);
        var cstr = mixedNdf ? TclMixedDof.PenaltyLine : TclMixedDof.TransformationLine;
        L(asymmetricContact || !mixedNdf ? "system UmfPack" : TclMixedDof.MixedSystemLine);
        L(mixedNdf ? TclMixedDof.MixedNumbererLine : "numberer RCM");
        L(cstr);
        L(convLine);
        L("algorithm Newton");
        L("integrator LoadControl 1.0");
        L("analysis Static");
        L("set ok [analyze 1]");
        TclConvergence.EmitStopUnlessConverged(sb);
        L("puts {STATIC_OK}");
    }
}
