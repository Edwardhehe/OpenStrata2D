using System.Globalization;
using System.IO;
using System.Text;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 硬化土与弹性混区静力 Tcl（独立强度折减试算）。
/// 胖脚本拒绝混区连续体；本 Writer 提供合理 C# 路径：分材料写 nDMaterial，
/// 重力用 Linear 时间序列，一次 Newton。混区不写 HS K0。
/// 不使用 OpenSeesPy。
/// </summary>
public sealed class TclMixedStaticWriter
{
    public const string ScriptFileName = "mixed_static.tcl";
    public const string DispOutName = "mixed_disp.out";
    public const string StressOutName = "mixed_stress.out";
    public const string ForceOutName = "mixed_force.out";
    public const string PlasticOutName = "mixed_plastic.out";
    public const double DefaultG = 9.81;

    public enum Kind { Hs, Dp, Mc, Elastic }

    public sealed class SoilMat
    {
        public Kind Kind { get; init; }
        public double[] HsProps16 { get; init; } = Array.Empty<double>();
        /// <summary>质量密度（重力用）。</summary>
        public double Density { get; init; }
        public double E { get; init; }
        public double Nu { get; init; }
        public double C { get; init; }
        public double PhiDeg { get; init; }
        public double PsiDeg { get; init; }
    }

    public sealed class Input
    {
        public Dictionary<int, (double X, double Y)> Points { get; } = new();
        public List<(int Tag, IReadOnlyList<int> Conn, long RegionId)> Cells { get; } = new();
        public Dictionary<long, SoilMat> Materials { get; } = new();
        public Dictionary<long, long> RegionMaterialId { get; } = new();
        public Dictionary<int, (int FixUx, int FixUy)> Fix { get; } = new();
        public Dictionary<int, double> LoadsFx { get; } = new();
        public Dictionary<int, double> LoadsFy { get; } = new();
        public Dictionary<int, double> LoadsMz { get; } = new();
        public List<(int Node, double Kx, double Ky)> Springs { get; } = new();
        public Dictionary<(int Node, int Dof), double> Disps { get; } = new();
        public double Thickness { get; set; } = 1.0;
        /// <summary>与 fix 同向被跳过的弹簧说明，写出时 puts 到求解日志。</summary>
        public List<string> BoundaryWarnings { get; } = new();
        public double G { get; set; } = DefaultG;
        /// <summary>静力荷载步数。空工程为 1；分析控制填了步数时覆盖。</summary>
        public int NSteps { get; set; } = 1;
        public TclStructElems.Plan? Structs { get; set; }
        public bool HasHs { get; set; }
        public bool HasDp { get; set; }
        public bool HasMc { get; set; }
        public bool HasElastic { get; set; }
        public string ConvTest { get; set; } = TclConvergence.DefaultTest;
        public double ConvTol { get; set; } = TclConvergence.DefaultTol;
        public int ConvIter { get; set; } = TclConvergence.DefaultIter;
        /// <summary>工况准则偏离默认三元组时为真。</summary>
        public bool ConvExplicit { get; set; }
        /// <summary>零厚度接触。无接触时为 null。</summary>
        public ContactModel? Contact { get; set; }
    }

    public static bool IsMixedSupported(ProjectData project)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (project.Regions.Count == 0) return false;
        var mats = project.Materials.ToDictionary(m => m.Id);
        var anyHs = false;
        var anyElastic = false;
        var anyOtherNonlinear = false;
        foreach (var r in project.Regions)
        {
            if (r.MaterialId is not long mid || !mats.TryGetValue(mid, out var mat))
                return false;
            if (HardeningSoilProps.IsHs(mat.Type))
                anyHs = true;
            else if (TclDpStaticWriter.IsElastic(mat))
                anyElastic = true;
            else if (TclDpStaticWriter.IsDpOrMc(mat))
                anyOtherNonlinear = true;
            else
                return false;
        }
        // 硬化土只能配弹性，不能配摩尔-库仑。
        return anyHs && anyElastic && !anyOtherNonlinear;
    }

    public static Input BuildFromProject(ProjectData project, MeshTablesData mesh, double g = DefaultG)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        g = TclMech.ResolveGravity(project, g, DefaultG);
        RemovedDruckerPrager.ThrowIfPresent(project);
        SoilMaterialMix.ThrowIfMultipleNonlinear(project);
        var prepared = ContactMesh.PrepareStatic(project, mesh);
        mesh = prepared.Mesh;
        TclMesh.RequireNonEmpty(mesh, "做混区 Tcl 求解。");

        var mats = project.Materials.ToDictionary(m => m.Id);
        var regions = project.Regions.ToDictionary(r => r.Id);
        var input = new Input { G = g };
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
                throw new InvalidOperationException($"区域 R{rid} 未赋材料，无法写混区 Tcl。");

            input.RegionMaterialId[rid] = mid;
            if (!input.Materials.ContainsKey(mid))
                input.Materials[mid] = FromMaterial(mat);

            input.Cells.Add((e.Id, TclMesh.Conn(e, input.Points), rid));
        }

        input.HasHs = input.Materials.Values.Any(m => m.Kind == Kind.Hs);
        input.HasDp = input.Materials.Values.Any(m => m.Kind == Kind.Dp);
        input.HasMc = input.Materials.Values.Any(m => m.Kind == Kind.Mc);
        input.HasElastic = input.Materials.Values.Any(m => m.Kind == Kind.Elastic);
        if (!input.HasHs || !(input.HasDp || input.HasMc || input.HasElastic))
            throw new InvalidOperationException(
                "混区 Writer 要求硬化土与弹性同场；摩尔-库仑不能与硬化土一起用。全硬化土请走 TclHsStaticWriter。");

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

    public static SoilMat FromMaterial(MaterialModel mat)
    {
        if (HardeningSoilProps.IsHs(mat.Type))
        {
            var props = HardeningSoilProps.Props16(mat);
            return new SoilMat
            {
                Kind = Kind.Hs,
                HsProps16 = props,
                Density = mat.Rho ?? 0.0,
            };
        }
        if (TclDpStaticWriter.IsExplicitDruckerPrager(mat))
            RemovedDruckerPrager.ThrowIfPresent(new[] { mat });
        if (TclDpStaticWriter.PreferTrueMcPlugin(mat))
        {
            return new SoilMat
            {
                Kind = Kind.Mc,
                C = mat.C ?? 0.0,
                PhiDeg = mat.Phi ?? 30.0,
                PsiDeg = mat.Psi ?? 0.0,
                E = mat.E ?? 0.0,
                Nu = mat.Nu ?? 0.3,
                Density = mat.Rho ?? 0.0,
            };
        }
        if (TclDpStaticWriter.IsElastic(mat))
        {
            return new SoilMat
            {
                Kind = Kind.Elastic,
                E = mat.E ?? 0.0,
                Nu = mat.Nu ?? 0.3,
                Density = mat.Rho ?? 0.0,
            };
        }
        throw new InvalidOperationException(
            $"材料 {mat.Name}（type={mat.Type}）不是硬化土、摩尔-库仑或弹性，混区 Writer 不支持。");
    }

    public string Write(Input input, string tclPath, string? dispOutName = null, string? stressOutName = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Points.Count == 0 || input.Cells.Count == 0)
            throw new InvalidOperationException("Input 无节点或单元。");

        var dir = Path.GetDirectoryName(Path.GetFullPath(tclPath))!;
        Directory.CreateDirectory(dir);
        dispOutName ??= DispOutName;
        stressOutName ??= StressOutName;
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        void L(string s) => sb.AppendLine(s);

        L("wipe");
        L("fconfigure stdout -buffering line");
        L("fconfigure stderr -buffering line");
        L("model basic -ndm 2 -ndf 2");

        foreach (var mid in input.Materials.Keys.OrderBy(x => x))
        {
            var m = input.Materials[mid];
            switch (m.Kind)
            {
                case Kind.Hs:
                {
                    var args = string.Join(" ", m.HsProps16.Select(x => x.ToString("G17", inv)));
                    L($"nDMaterial HardeningSoil {mid} {args} {m.Density.ToString("G8", inv)}");
                    break;
                }
                case Kind.Mc:
                    L(TclDpStaticWriter.FormatMcNdmLine(mid, m.C, m.PhiDeg, m.PsiDeg, m.E, m.Nu, m.Density));
                    break;
                case Kind.Dp:
                    throw new InvalidOperationException(
                        "求解记录要求写出 Drucker-Prager，产品已移除该本构，无法求解，也不会改为摩尔-库仑或弹性。");
                default:
                    L(string.Create(inv,
                        $"nDMaterial ElasticIsotropic {mid} {m.E:G8} {m.Nu:G8} {m.Density:G8}"));
                    break;
            }
        }

        TclMesh.EmitNodes(sb, input.Points, inv);

        foreach (var (etag, conn, rid) in input.Cells)
        {
            var mid = input.RegionMaterialId[rid];
            var mat = input.Materials[mid];
            var quad = mat.Kind == Kind.Elastic ? TclMesh.QuadKind.SspQuad : TclMesh.QuadKind.Quad;
            TclMesh.EmitSolidElement(sb, etag, conn, input.Thickness, (int)mid, quad, inv);
        }

        TclMech.EmitFixes(sb, input.Fix, input.BoundaryWarnings);
        ContactLife.EmitWarnings(sb, input.Contact);
        TclMech.EmitSupports(sb, input.Structs, input.Springs, input.Points);
        ContactLife.Create(input.Contact)?.EmitStaticBirth(sb);
        TclMech.EmitLoadPattern(sb, "Linear", input.LoadsFx, input.LoadsFy, input.LoadsMz, input.Disps, inv);

        L("numberer RCM");
        L("system UmfPack");
        L(TclMixedDof.ConstraintsLine(
            input.Structs, springsOrDisps: input.Springs.Count > 0 || input.Disps.Count > 0));
        var convLine = TclMixedDof.SolveTestLine(
            TclMixedDof.HasMixedNdf(input.Structs), input.ConvExplicit, input.ConvTest, input.ConvTol, input.ConvIter);
        var nsteps = Math.Max(input.NSteps, 1);
        L(string.Create(inv, $"integrator LoadControl {1.0 / nsteps:G8}"));
        L(convLine);
        L("algorithm Newton");
        L("analysis Static");
        TclMixedDof.EmitAnalyze(sb, nsteps);
        TclConvergence.EmitStopUnlessConverged(sb);

        var od = Path.GetFileName(dispOutName).Replace("\\", "/");
        L($"set fp [open \"{od}\" w]");
        L("foreach n [getNodeTags] {");
        L("  puts $fp \"$n [nodeDisp $n 1] [nodeDisp $n 2]\"");
        L("}");
        L("close $fp");
        L("puts DISP_FILE_OK");
        TclResultDump.EmitAveragedStress(sb, Path.GetFileName(stressOutName).Replace("\\", "/"));
        TclResultDump.EmitLocalForces(sb, Path.GetFileName(ForceOutName).Replace("\\", "/"));
        TclResultDump.EmitPlastic(sb, Path.GetFileName(PlasticOutName).Replace("\\", "/"));
        ContactLife.EmitDump(sb, "contact.out", input.Contact);
        TclReactions.Emit(sb, input.Springs);
        L("exit");

        File.WriteAllText(tclPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return tclPath;
    }
}
