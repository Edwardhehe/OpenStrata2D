using System.Globalization;
using System.IO;
using System.Text;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;
using Xunit.Abstractions;

namespace Geo2D.Tests;

/// <summary>
/// 八类 Tcl 各一个算例：只用 C# Writer 写出脚本，用项目内 OpenSees.exe 求解，对照理论解。
/// 脚本、日志和 .out 留在仓库 tests/tcl_theory_e2e/。
/// </summary>
public class TclTheoryE2ETests
{
    const double G = 9.81;
    const double E = 30e6;
    const double Nu = 0.30;
    const double Rho = 1800;
    const double H = 4;
    const double B = 1;
    const int Ny = 4;

    readonly ITestOutputHelper _out;
    public TclTheoryE2ETests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void EachWriter_MatchesClosedForm()
    {
        var repo = RepoRoot();
        var exe = Path.Combine(repo, "artifacts", "solvers", "OpenSees.exe");
        Assert.True(File.Exists(exe), "项目内未找到 artifacts/solvers/OpenSees.exe");
        var keep = Path.Combine(repo, "tests", "tcl_theory_e2e");
        Directory.CreateDirectory(keep);
        var prev = Environment.GetEnvironmentVariable("GEO2D_OPENSEES_EXE");
        Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", exe);

        var rows = new List<string>();
        var failures = new List<string>();
        try
        {
            Run(keep, repo, "elastic_static", "TclElasticStaticWriter", ElasticTheory(), rows, failures, RunElastic);
            Run(keep, repo, "mc_static", "TclDpStaticWriter", McTheory(), rows, failures, RunMc);
            Run(keep, repo, "mixed_static", "TclMixedStaticWriter", MixedTheory(), rows, failures, RunMixed);
            Run(keep, repo, "hs_static", "TclHsStaticWriter", HsStaticTheory(), rows, failures, RunHsStatic);
            Run(keep, repo, "elastic_staged", "TclStagedWriter", StagedTheory(), rows, failures, RunStaged);
            Run(keep, repo, "hs_staged", "TclHsStagedWriter", HsStagedTheory(), rows, failures, RunHsStaged);
            Run(keep, repo, "seepage", "TclSeepageSteadyWriter", SeepageTheory(), rows, failures, RunSeepage);
            Run(keep, repo, "eigen", "TclEigenModalWriter", EigenTheory(), rows, failures, RunEigen);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", prev);
            var sb = new StringBuilder();
            sb.AppendLine("# Tcl 理论解端到端");
            sb.AppendLine();
            sb.AppendLine("脚本由 `src/Geo2D.App/Services/Tcl/` 的 C# Writer 写出，求解器用 `artifacts/solvers/OpenSees.exe`。");
            sb.AppendLine();
            sb.AppendLine("| 算例 | Writer | 结果 | 对照 |");
            sb.AppendLine("|---|---|---|---|");
            foreach (var row in rows)
                sb.AppendLine(row);
            if (failures.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("## 未通过");
                foreach (var f in failures)
                    sb.AppendLine("- " + f);
            }
            File.WriteAllText(Path.Combine(keep, "REPORT.md"), sb.ToString(), new UTF8Encoding(false));
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    void Run(string keep, string repo, string name, string writer, string theory,
        List<string> rows, List<string> failures, Action<string, string> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_theory_" + name);
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        var kept = Path.Combine(keep, name);
        try
        {
            body(dir, repo);
            File.WriteAllText(Path.Combine(dir, "theory.txt"), theory, new UTF8Encoding(false));
            CopyDir(dir, kept);
            rows.Add($"| `{name}` | `{writer}` | 通过 | {OneLine(theory)} |");
            _out.WriteLine("OK " + name);
        }
        catch (Exception ex)
        {
            try
            {
                File.WriteAllText(Path.Combine(dir, "error.txt"), ex.ToString(), new UTF8Encoding(false));
                File.WriteAllText(Path.Combine(dir, "theory.txt"), theory, new UTF8Encoding(false));
                CopyDir(dir, kept);
            }
            catch { /* 保留失败现场，不掩盖原错误 */ }
            failures.Add(name + ": " + ex.Message);
            _out.WriteLine("FAIL " + name + " " + ex.Message);
        }
    }

    static void RunElastic(string dir, string repo)
    {
        var (p, mesh) = ColumnProject("static");
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh, G);
        var tcl = new TclElasticStaticWriter().Write(input, Path.Combine(dir, TclElasticStaticWriter.ScriptFileName));
        CheckReactions(Exec(dir, repo, tcl, false, false, "ANALYZE_RC=0", "DISP_FILE_OK"), 0, 1e-8);
        var disp = ReadPairs(Path.Combine(dir, TclElasticStaticWriter.DispOutName));
        var stress = ReadTriples(Path.Combine(dir, TclElasticStaticWriter.StressOutName));
        CheckColumnMechanic(mesh, disp, stress, tensionPositive: true, dispTol: 0.08);
    }

    static void RunMc(string dir, string repo)
    {
        var (p, mesh) = ColumnProject("static");
        p.Materials[0].Type = "MohrCoulomb";
        p.Materials[0].C = 200e3;
        p.Materials[0].Phi = 30;
        p.Materials[0].Psi = 0;
        var input = TclDpStaticWriter.BuildFromProject(p, mesh, G);
        var tcl = new TclDpStaticWriter().Write(input, Path.Combine(dir, TclDpStaticWriter.ScriptFileName));
        CheckReactions(Exec(dir, repo, tcl, false, true, "ANALYZE_RC=0", "DISP_FILE_OK"), 0, 1e-8);
        var disp = ReadPairs(Path.Combine(dir, TclDpStaticWriter.DispOutName));
        var stress = ReadTriples(Path.Combine(dir, TclDpStaticWriter.StressOutName));
        CheckColumnMechanic(mesh, disp, stress, tensionPositive: true, dispTol: 0.12);
    }

    static void RunMixed(string dir, string repo)
    {
        var (p, mesh) = ColumnProject("static");
        p.Materials.Add(HsMaterial(2));
        foreach (var e in mesh.Elements)
            if (CentroidY(mesh, e) > H / 2) e.RegionId = 2;
        p.Regions.Add(new RegionModel { Id = 2, Name = "hs", MaterialId = 2 });
        var input = TclMixedStaticWriter.BuildFromProject(p, mesh, G);
        var tcl = new TclMixedStaticWriter().Write(input, Path.Combine(dir, TclMixedStaticWriter.ScriptFileName));
        CheckReactions(Exec(dir, repo, tcl, true, false, "ANALYZE_RC=0", "DISP_FILE_OK"), 0, 1e-8);
        var stress = ReadTriples(Path.Combine(dir, TclMixedStaticWriter.StressOutName));
        CheckVerticalEquilibrium(mesh, stress, 0.20);
    }

    static void RunHsStatic(string dir, string repo)
    {
        var (p, mesh) = ColumnProject("static");
        p.Materials[0] = HsMaterial(1);
        var input = TclHsStaticWriter.BuildFromProject(p, mesh, G);
        var tcl = new TclHsStaticWriter().Write(input, Path.Combine(dir, TclHsStaticWriter.ScriptFileName));
        // 静力写出器已不写 K0（见 docs/supported-calculations.md）：只要求分析成功并落盘位移。
        CheckReactions(Exec(dir, repo, tcl, true, false, "STATIC_OK", "DISP_FILE_OK"), 0, 0.02);
        var tclText = File.ReadAllText(tcl);
        // 不写 K0 时硬化土材料行只有 16 个参数 + 密度，不含初应力四列。
        Assert.DoesNotContain("K0_EQUILIBRATED_LOADCONST", tclText);
        var stress = ReadTriples(Path.Combine(dir, TclHsStaticWriter.StressOutName));
        CheckVerticalEquilibrium(mesh, stress, 0.20);
    }

    static void RunStaged(string dir, string repo)
    {
        var (p, mesh) = ColumnProject("staged");
        p.InitMethod = "k0";
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0 });
        p.Stages.Add(new StageModel { Id = 11, Name = "后续", Seq = 1 });
        var input = TclStagedWriter.BuildFromProject(p, mesh, g: G);
        Assert.Equal(TclGeostatic.Kind.Gravity, input.Geostatic!.Effective);
        Assert.Equal("material", input.Geostatic.Fallback);
        var tcl = new TclStagedWriter().Write(input, Path.Combine(dir, TclStagedWriter.ScriptFileName));
        var text = File.ReadAllText(tcl);
        if (!text.Contains("GEOSTATIC gravity fallback=material", StringComparison.Ordinal))
            throw new InvalidOperationException("弹性施工阶段应因材料不能写入 K0 而改重力加载");
        CheckReactions(Exec(dir, repo, tcl, false, false, "STAGED_OK", "STRESS_FILE_OK"), 0, 1e-8);
        var disp0 = ReadPairs(Path.Combine(dir, TclStagedWriter.DispOutName(0)));
        var stress0 = ReadTriples(Path.Combine(dir, TclStagedWriter.StressOutName(0)));
        CheckColumnMechanic(mesh, disp0, stress0, tensionPositive: true, dispTol: 0.12);

        var disp1 = ReadPairs(Path.Combine(dir, TclStagedWriter.DispOutName(1)));
        Assert.Equal(disp0.Keys.Order(), disp1.Keys.Order());
        Assert.All(disp1.Values, u => Assert.True(Math.Abs(u.Ux) < 1e-10 && Math.Abs(u.Uy) < 1e-10));
        var stress1 = ReadTriples(Path.Combine(dir, TclStagedWriter.StressOutName(1)));
        foreach (var (tag, s) in stress0)
        {
            if (!stress1.TryGetValue(tag, out var s1))
                throw new InvalidOperationException($"阶段1 应力文件缺少单元 {tag}");
            if (Math.Abs(s.Syy - s1.Syy) > Math.Max(1e-3 * Math.Abs(s.Syy), 100.0))
                throw new InvalidOperationException($"阶段1 单元{tag} σyy 由 {s.Syy:G6} 变为 {s1.Syy:G6}，无变化阶段不应漂移");
        }
    }

    static void RunHsStaged(string dir, string repo)
    {
        var (p, mesh) = ColumnProject("staged");
        p.Materials[0] = HsMaterial(1);
        p.InitMethod = "k0";
        const double q = 20e3;
        var nTop = 2;
        p.Loads.Add(new LoadModel
        {
            Id = 2, Name = "q", Type = "point_force", Group = "surch", Target = "BOX",
            Fx = 0, Fy = -q * B / nTop,
            BoxX0 = -0.05, BoxY0 = H - 1e-4, BoxX1 = B + 0.05, BoxY1 = H + 1e-4,
        });
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "超载", Seq = 1,
            Items = { new StageItemModel { StageId = 11, Kind = "load", TargetName = "surch", Action = "activate" } },
        });
        var input = TclHsStagedWriter.BuildFromProject(p, mesh, g: G);
        Assert.Equal(TclGeostatic.Kind.K0, input.Geostatic!.Effective);
        var tcl = new TclHsStagedWriter().Write(input, Path.Combine(dir, TclHsStagedWriter.ScriptFileName));
        CheckReactions(Exec(dir, repo, tcl, true, false, "STAGED_OK", "K0_PRESCRIBED"), q, 0.02);
        var stress0 = ReadTriples(Path.Combine(dir, TclHsStagedWriter.StressOutName(0)));
        CheckK0Stress(mesh, stress0, phiDeg: 30, rel: 0.05);
        var disp0 = ReadPairs(Path.Combine(dir, TclHsStagedWriter.DispOutName(0)));
        if (disp0.Values.Any(u => Math.Abs(u.Uy) > 1e-12))
            throw new InvalidOperationException("K0 过程阶段 0 的位移文件应为 0");
        var stress1 = ReadTriples(Path.Combine(dir, TclHsStagedWriter.StressOutName(1)));
        CheckSurcharge(mesh, stress1, q, 0.03);
    }

    static void RunSeepage(string dir, string repo)
    {
        const double length = 4;
        const double headL = 10;
        const double headR = 0;
        var mesh = Grid(length, 1, 4, 1, _ => 1);
        var p = BaseProject("seepage");
        p.Materials[0].Permeability = 1e-4;
        p.SeepageBcs.Add(BoxHead(1, "L", headL, -0.05, -0.05, 0.05, 1.05));
        p.SeepageBcs.Add(BoxHead(2, "R", headR, length - 0.05, -0.05, length + 0.05, 1.05));
        var input = TclSeepageSteadyWriter.BuildFromProject(p, mesh);
        var tcl = new TclSeepageSteadyWriter().Write(input, Path.Combine(dir, TclSeepageSteadyWriter.ScriptFileName));
        Exec(dir, repo, tcl, false, false, "ANALYZE_RC=0", "HEAD_FILE_OK");
        var head = ReadScalars(Path.Combine(dir, TclSeepageSteadyWriter.HeadOutName));
        foreach (var n in mesh.Nodes)
        {
            var theory = headL + (headR - headL) * (n.X / length);
            var got = head[n.Id];
            if (Math.Abs(got - theory) > 1e-6)
                throw new InvalidOperationException($"节点 {n.Id} 水头 {got:G6}，理论 {theory:G6}");
        }
    }

    static void RunEigen(string dir, string repo)
    {
        var (p, mesh) = ColumnProject("eigen");
        p.EigenNumModes = 1;
        p.EigenMassModel = "consistent";
        var input = TclEigenModalWriter.BuildFromProject(p, mesh);
        var tcl = new TclEigenModalWriter().Write(input, Path.Combine(dir, TclEigenModalWriter.ScriptFileName));
        Exec(dir, repo, tcl, false, false, "EIGEN_OK", "EIGEN_FILE_OK");
        var line = File.ReadAllLines(Path.Combine(dir, TclEigenModalWriter.EigenValuesOutName))
            .First(s => !string.IsNullOrWhiteSpace(s));
        var lam = double.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1], CultureInfo.InvariantCulture);
        var theory = FirstAxialLambda();
        var err = Math.Abs(lam - theory) / theory;
        if (err > 0.08)
            throw new InvalidOperationException($"λ1={lam:G6}，固端自由杆理论 {theory:G6}，相对误差 {err:P0}");
    }

    static void CheckColumnMechanic(
        MeshTablesData mesh,
        Dictionary<int, (double Ux, double Uy)> disp,
        Dictionary<int, (double Sxx, double Syy, double Sxy)> stress,
        bool tensionPositive, double dispTol)
    {
        var sign = tensionPositive ? -1.0 : 1.0;
        foreach (var e in mesh.Elements)
        {
            var yc = CentroidY(mesh, e);
            var depth = H - yc;
            var syy = sign * Rho * G * depth;
            var sxx = Nu / (1 - Nu) * syy;
            var got = stress[e.Id];
            Rel(got.Syy, syy, 0.08, $"单元 {e.Id} σyy");
            Rel(got.Sxx, sxx, 0.12, $"单元 {e.Id} σxx");
        }
        Rel(TopUy(mesh, disp), TopSettlement(), dispTol, "顶面 uy");
    }

    /// <summary>材料行末尾四个数是初应力，应等于各单元的 K0 场。</summary>
    static void CheckPrescribedK0(string tcl, MeshTablesData mesh, double phiDeg)
    {
        var k0 = 1.0 - Math.Sin(phiDeg * Math.PI / 180.0);
        var found = new List<(double Sh, double Sv)>();
        foreach (var line in tcl.Split('\n'))
        {
            if (!line.StartsWith("nDMaterial HardeningSoil ", StringComparison.Ordinal)) continue;
            var nums = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (nums.Length < 4) continue;
            found.Add((
                double.Parse(nums[^4], CultureInfo.InvariantCulture),
                double.Parse(nums[^3], CultureInfo.InvariantCulture)));
        }
        foreach (var e in mesh.Elements)
        {
            var sigV = Rho * G * (H - CentroidY(mesh, e));
            var sigH = k0 * sigV;
            if (!found.Any(s => Math.Abs(s.Sv - sigV) < 1.0 && Math.Abs(s.Sh - sigH) < 1.0))
                throw new InvalidOperationException($"材料行没有单元 {e.Id} 的 K0 应力 σv={sigV:G6}、σh={sigH:G6}");
        }
    }

    static void CheckSurcharge(
        MeshTablesData mesh, Dictionary<int, (double Sxx, double Syy, double Sxy)> stress, double q, double rel)
    {
        foreach (var e in mesh.Elements)
        {
            var expect = -(Rho * G * (H - CentroidY(mesh, e)) + q);
            Rel(stress[e.Id].Syy, expect, rel, $"超载后单元 {e.Id} σyy");
        }
    }

    static void CheckVerticalEquilibrium(
        MeshTablesData mesh, Dictionary<int, (double Sxx, double Syy, double Sxy)> stress, double rel)
    {
        foreach (var e in mesh.Elements)
        {
            var depth = H - CentroidY(mesh, e);
            var mag = Rho * G * depth;
            var got = stress[e.Id].Syy;
            var errT = Math.Abs(got - (-mag));
            var errC = Math.Abs(got - mag);
            var tol = Math.Max(2e3, rel * mag);
            if (Math.Min(errT, errC) > tol)
                throw new InvalidOperationException(
                    $"单元 {e.Id} σyy={got:G6}，竖向平衡应为 ±{mag:G6} Pa");
        }
    }

    static void CheckK0Stress(
        MeshTablesData mesh, Dictionary<int, (double Sxx, double Syy, double Sxy)> stress, double phiDeg, double rel)
    {
        var k0 = 1.0 - Math.Sin(phiDeg * Math.PI / 180.0);
        foreach (var e in mesh.Elements)
        {
            var depth = H - CentroidY(mesh, e);
            var sigV = Rho * G * depth;
            var got = stress[e.Id];
            var errV = Math.Min(Math.Abs(got.Syy - sigV), Math.Abs(got.Syy + sigV));
            if (errV > Math.Max(2e3, rel * sigV))
                throw new InvalidOperationException($"单元 {e.Id} σyy={got.Syy:G6}，K0 竖向应为 ±{sigV:G6}");
            var sigH = k0 * sigV;
            if (Math.Abs(Math.Abs(got.Sxx) - sigH) > Math.Max(2e3, rel * sigH))
                throw new InvalidOperationException($"单元 {e.Id} σxx={got.Sxx:G6}，K0·σv 应为 ±{sigH:G6}");
        }
    }

    /// <summary>侧限土柱总竖向支反力等于自重及顶面超载，水平合力应为零。</summary>
    static void CheckReactions(string output, double surcharge, double tolerance)
    {
        var result = new System.Text.Json.Nodes.JsonObject();
        TclReactions.AddTo(result, output, false);
        Rel(result["reaction_Rx"]!.GetValue<double>(), 0, 0, "ΣRx");
        Rel(result["reaction_Ry"]!.GetValue<double>(), (Rho * G * H + surcharge) * B, tolerance, "ΣRy");
    }

    static string Exec(string dir, string repo, string tcl, bool hs, bool mc, params string[] markers)
    {
        var extra = (hs || mc) ? McDllLocator.MergeRuntimePaths(repo, hs, mc) : null;
        var log = new StringBuilder();
        var run = new OpenSeesRunner().RunTcl(tcl, line => log.AppendLine(line), markers, repo, extra);
        File.WriteAllText(Path.Combine(dir, "opensees.log"), log.ToString(), new UTF8Encoding(false));
        if (run.ExitCode != 0)
            throw new InvalidOperationException($"OpenSees 退出码 {run.ExitCode}。日志末尾：\n" + Tail(run.Output));
        return run.Output;
    }

    static (ProjectData Project, MeshTablesData Mesh) ColumnProject(string mode)
    {
        var p = BaseProject(mode);
        var mesh = Grid(B, H, 1, Ny, _ => 1L);
        return (p, mesh);
    }

    static ProjectData BaseProject(string mode)
    {
        var p = new ProjectData { AnalysisMode = mode, ProjectPath = Path.GetTempPath() };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = E, Nu = Nu, Rho = Rho,
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
        p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
        if (mode is "static" or "staged")
            p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gx = 0, Gy = -G, Target = "*" });
        return p;
    }

    static MaterialModel HsMaterial(long id) => new()
    {
        Id = id,
        Name = "hs",
        Type = "HardeningSoil",
        Rho = Rho,
        Phi = 30,
        C = 200e3,
        PropsJson = """{"E50":3.0e7,"Eoed":3.0e7,"Eur":9.0e7,"m":0.5,"c":200000,"phi":30,"psi":0,"nu":0.2,"pref":1.0e5}""",
    };

    static SeepageBcModel BoxHead(long id, string name, double head, double x0, double y0, double x1, double y1) =>
        new()
        {
            Id = id, Name = name, Kind = "nodal_head", Target = "BOX", Value = head, HeadType = "total",
            BoxX0 = x0, BoxY0 = y0, BoxX1 = x1, BoxY1 = y1,
        };

    static MeshTablesData Grid(double width, double height, int nx, int ny, Func<int, long> regionOfRow)
    {
        var mesh = new MeshTablesData();
        var nodeAt = new int[ny + 1, nx + 1];
        var id = 1;
        for (var j = 0; j <= ny; j++)
        {
            var y = height * j / ny;
            for (var i = 0; i <= nx; i++)
            {
                mesh.Nodes.Add(new MeshNodeRow { Id = id, X = width * i / nx, Y = y });
                nodeAt[j, i] = id++;
            }
        }
        var eid = 1;
        for (var j = 0; j < ny; j++)
        for (var i = 0; i < nx; i++)
        {
            mesh.Elements.Add(new MeshElementRow
            {
                Id = eid++,
                ElemType = "quad",
                N1 = nodeAt[j, i],
                N2 = nodeAt[j, i + 1],
                N3 = nodeAt[j + 1, i + 1],
                N4 = nodeAt[j + 1, i],
                RegionId = regionOfRow(j),
            });
        }
        return mesh;
    }

    /// <summary>侧限、平面应变、自重：uy(y)=−ρg M (H y − y²/2) / E，M=(1+ν)(1−2ν)/(1−ν)。</summary>
    static double TopSettlement()
    {
        var m = (1 + Nu) * (1 - 2 * Nu) / (1 - Nu);
        return -Rho * G * m * H * H / (2 * E);
    }

    /// <summary>底固定、顶自由杆，轴向模量取侧限模量，λ1=[π/(2H)]² M/ρ。</summary>
    static double FirstAxialLambda()
    {
        var moed = E * (1 - Nu) / ((1 + Nu) * (1 - 2 * Nu));
        var omega = Math.PI / (2 * H) * Math.Sqrt(moed / Rho);
        return omega * omega;
    }

    static string ElasticTheory() =>
        "侧限土柱自重。平面应变 εx=εz=0，σyy=−ρg(H−y)，σxx=ν/(1−ν)σyy，" +
        $"顶面 uy={TopSettlement():G6} m。";

    static string McTheory() =>
        "同弹性土柱。c=200 kPa，自重应力在屈服面内，摩尔-库仑退化为同一弹性解。";

    static string MixedTheory() =>
        "下半弹性、上半硬化土，侧限土柱。竖向平衡与本构无关：σyy 的绝对值等于 ρg(H−y)。水平应力不对照。";

    static string HsStaticTheory() =>
        "静力从零初应力加载自重，积分点竖向应力绝对值与 ρg(H−y) 对照，竖向反力与土柱自重对照。";

    static string StagedTheory() =>
        "弹性土选 K0 时自动改重力加载。阶段 0 与弹性土柱的位移、应力相同。";

    static string HsStagedTheory() =>
        "阶段 0 位移为 0，应力为 K0 场。阶段 1 加均布 q=20 kPa 后，竖向平衡给出 σyy=−(ρg(H−y)+q)。";

    static string SeepageTheory() =>
        "水平稳态渗流，左右水头 10 m 与 0，上下不透水。总水头 h=10(1−x/L)。";

    static string EigenTheory() =>
        $"底固定顶自由、侧向约束土柱的一阶轴向特征值 λ=[π/(2H)]² M/ρ = {FirstAxialLambda():G6}，M 为侧限模量。";

    static double CentroidY(MeshTablesData mesh, MeshElementRow e)
    {
        var ys = new[] { e.N1, e.N2, e.N3, e.N4 ?? e.N3 }
            .Select(id => mesh.Nodes.First(n => n.Id == id).Y);
        return ys.Average();
    }

    static double TopUy(MeshTablesData mesh, Dictionary<int, (double Ux, double Uy)> disp)
    {
        var top = mesh.Nodes.Where(n => Math.Abs(n.Y - H) < 1e-8).Select(n => disp[n.Id].Uy);
        return top.Average();
    }

    static void Rel(double got, double expect, double rel, string what)
    {
        var tol = Math.Max(Math.Abs(expect) * rel, 1e-6);
        if (Math.Abs(got - expect) > tol)
            throw new InvalidOperationException($"{what}={got:G6}，理论 {expect:G6}");
    }

    static Dictionary<int, (double Ux, double Uy)> ReadPairs(string path)
    {
        var d = new Dictionary<int, (double, double)>();
        foreach (var line in File.ReadAllLines(path))
        {
            var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 3 || !int.TryParse(p[0], out var id)) continue;
            d[id] = (
                double.Parse(p[1], CultureInfo.InvariantCulture),
                double.Parse(p[2], CultureInfo.InvariantCulture));
        }
        return d;
    }

    static Dictionary<int, (double Sxx, double Syy, double Sxy)> ReadTriples(string path)
    {
        var d = new Dictionary<int, (double, double, double)>();
        foreach (var line in File.ReadAllLines(path))
        {
            var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 4 || !int.TryParse(p[0], out var id)) continue;
            d[id] = (
                double.Parse(p[1], CultureInfo.InvariantCulture),
                double.Parse(p[2], CultureInfo.InvariantCulture),
                double.Parse(p[3], CultureInfo.InvariantCulture));
        }
        return d;
    }

    static Dictionary<int, double> ReadScalars(string path)
    {
        var d = new Dictionary<int, double>();
        foreach (var line in File.ReadAllLines(path))
        {
            var p = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 2 || !int.TryParse(p[0], out var id)) continue;
            d[id] = double.Parse(p[1], CultureInfo.InvariantCulture);
        }
        return d;
    }

    static void CopyDir(string from, string to)
    {
        if (Directory.Exists(to)) Directory.Delete(to, true);
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)), true);
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "OpenStrata2D.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("找不到仓库根目录");
    }

    static string OneLine(string s) => s.Replace("\r", " ").Replace("\n", " ");
    static string Tail(string s) => s.Length > 1500 ? s[^1500..] : s;
}
