using System.Globalization;
using System.IO;
using System.Text;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;
using Xunit.Abstractions;

namespace Geo2D.Tests;

/// <summary>
/// 施工阶段开挖/弹簧的 P0 回归：
/// 开挖后应力对理论（此前 loadConst 把基线 pattern 冻结在因子 0，坑底出现拉应力）；
/// 非开挖阶段自重不得丢失或按时间放大；无孤立节点的中心开挖对照静力基准；
/// 两条 spring 命中同一节点须合并；弹簧在被挖边上不得悬空 FATAL；HS staged 开挖 sane。
/// </summary>
public class TclStagedExcavationRegressionTests
{
    const double G = 9.81;
    const double E = 30e6;
    const double Nu = 0.30;
    const double Rho = 1800;

    readonly ITestOutputHelper _out;
    public TclStagedExcavationRegressionTests(ITestOutputHelper output) => _out = output;

    // --- 基础工程/网格 -------------------------------------------------

    static ProjectData BaseStaged()
    {
        var p = new ProjectData { AnalysisMode = "staged", ProjectPath = Path.GetTempPath(), InitMethod = "k0" };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = E, Nu = Nu, Rho = Rho,
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "keep", MaterialId = 1, MeshGroup = "keep" });
        p.Regions.Add(new RegionModel { Id = 2, Name = "exc", MaterialId = 1, MeshGroup = "exc" });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
        p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gx = 0, Gy = -G, Target = "*" });
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0 });
        return p;
    }

    /// <summary>两单元竖直堆叠土柱：R1 (y∈[0,1]) 常驻、R2 (y∈[1,2]) 将被挖，各 1×1 m。</summary>
    static MeshTablesData Column2() => new()
    {
        Nodes =
        {
            new MeshNodeRow { Id = 1, X = 0, Y = 0 },
            new MeshNodeRow { Id = 2, X = 1, Y = 0 },
            new MeshNodeRow { Id = 3, X = 1, Y = 1 },
            new MeshNodeRow { Id = 4, X = 0, Y = 1 },
            new MeshNodeRow { Id = 5, X = 1, Y = 2 },
            new MeshNodeRow { Id = 6, X = 0, Y = 2 },
        },
        Elements =
        {
            new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 },
            new MeshElementRow { Id = 2, ElemType = "quad", N1 = 4, N2 = 3, N3 = 5, N4 = 6, RegionId = 2 },
        }
    };

    /// <summary>nx×ny 网格；区域按 regionOfCell(row, col)。</summary>
    static MeshTablesData Grid(int nx, int ny, Func<int, int, long> regionOfCell)
    {
        var mesh = new MeshTablesData();
        var id = 1;
        for (var r = 0; r <= ny; r++)
            for (var c = 0; c <= nx; c++)
                mesh.Nodes.Add(new MeshNodeRow { Id = id++, X = c, Y = r });
        var eid = 1;
        for (var r = 0; r < ny; r++)
            for (var c = 0; c < nx; c++)
                mesh.Elements.Add(new MeshElementRow
                {
                    Id = eid++,
                    ElemType = "quad",
                    N1 = r * (nx + 1) + c + 1,
                    N2 = r * (nx + 1) + c + 2,
                    N3 = (r + 1) * (nx + 1) + c + 2,
                    N4 = (r + 1) * (nx + 1) + c + 1,
                    RegionId = regionOfCell(r, c),
                });
        return mesh;
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "OpenStrata2D.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("找不到仓库根目录");
    }

    /// <summary>跑 Writer 生成的 tcl，返回完整输出；标记缺失时抛错。</summary>
    OpenSeesRunner.RunResult Exec(string dir, string tclPath, bool hs, bool mc, params string[] markers)
    {
        var repo = RepoRoot();
        var prev = Environment.GetEnvironmentVariable("GEO2D_OPENSEES_EXE");
        Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", Path.Combine(repo, "artifacts", "solvers", "OpenSees.exe"));
        try
        {
            var extra = (hs || mc)
                ? McDllLocator.MergeRuntimePaths(repo, needHs: hs, needMc: mc)
                : null;
            var log = new StringBuilder();
            var run = new OpenSeesRunner().RunTcl(tclPath, l => log.AppendLine(l), markers, repo,
                extra is { Count: > 0 } ? extra : null);
            _out.WriteLine(run.Output);
            return run;
        }
        finally { Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", prev); }
    }

    static Dictionary<int, (double Sxx, double Syy, double Sxy)> ReadStress(string path)
    {
        var d = new Dictionary<int, (double, double, double)>();
        foreach (var line in File.ReadAllLines(path))
        {
            var p = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 4 || !int.TryParse(p[0], out var tag)) continue;
            d[tag] = (
                double.Parse(p[1], CultureInfo.InvariantCulture),
                double.Parse(p[2], CultureInfo.InvariantCulture),
                double.Parse(p[3], CultureInfo.InvariantCulture));
        }
        return d;
    }

    static void Rel(double got, double expect, double rel, string what)
    {
        var tol = Math.Max(Math.Abs(expect) * rel, 1.0);
        Assert.True(Math.Abs(got - expect) <= tol, $"{what}={got:G6}，理论 {expect:G6}（容差 {tol:G4}）");
    }

    static string TempDir(string name)
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_regress_" + name + "_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    // --- 回归用例 -----------------------------------------------------

    /// <summary>挖掉上单元后剩余 1 m 土柱：σyy=−ρg(1−y)，形心平均 −8829 Pa（此前 bug 为 +17658 拉应力）。</summary>
    [Fact]
    public void Staged_ExcavateTop_RemainingStress_MatchesTheory()
    {
        var p = BaseStaged();
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "开挖", Seq = 1,
            Items = { new StageItemModel { StageId = 11, Kind = "group", TargetName = "exc", Action = "deactivate" } },
        });
        var mesh = Column2();
        var input = TclStagedWriter.BuildFromProject(p, mesh, g: G);
        var dir = TempDir("exc_top");
        try
        {
            var tcl = new TclStagedWriter().Write(input, Path.Combine(dir, TclStagedWriter.ScriptFileName));
            Exec(dir, tcl, hs: false, mc: false, "STAGED_OK", "STRESS_FILE_OK");

            var s0 = ReadStress(Path.Combine(dir, TclStagedWriter.StressOutName(0)));
            var s1 = ReadStress(Path.Combine(dir, TclStagedWriter.StressOutName(1)));
            Assert.True(s1.ContainsKey(1), "阶段 1 应力文件缺少剩余单元 1");
            // 阶段 0：2 m 土柱，单元 1 形心 y=0.5 → σyy = −ρg(2−0.5)
            Rel(s0[1].Syy, -Rho * G * 1.5, 0.03, "阶段0 单元1 σyy");
            // 阶段 1：1 m 土柱 → σyy = −ρg(1−0.5)，σxx = ν/(1−ν)·σyy
            Rel(s1[1].Syy, -Rho * G * 0.5, 0.03, "阶段1 单元1 σyy");
            Rel(s1[1].Sxx, Nu / (1 - Nu) * (-Rho * G * 0.5), 0.06, "阶段1 单元1 σxx");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>3 阶段非开挖：逐阶段激活超载，σyy 必须线性叠加（此前自重在 si>0 被清零或按 t 放大）。</summary>
    [Fact]
    public void Staged_NonDig_ThreeStages_SuperposesGravityAndSurcharge()
    {
        const double H = 4;
        const double q1 = 10e3;
        const double q2 = 20e3;

        var p = BaseStaged();
        p.Regions.RemoveAt(1); // 单区域
        p.Stages.Clear();
        for (var i = 0; i < 2; i++)
        {
            var qi = i == 0 ? q1 : q2;
            p.Loads.Add(new LoadModel
            {
                Id = 10 + i, Name = $"q{i + 1}", Type = "point_force", Group = $"q{i + 1}",
                Target = "BOX", Fx = 0, Fy = -qi / 2,
                BoxX0 = -0.05, BoxY0 = H - 1e-4, BoxX1 = 1.05, BoxY1 = H + 1e-4,
            });
        }
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "超载1", Seq = 1,
            Items = { new StageItemModel { StageId = 11, Kind = "load", TargetName = "q1", Action = "activate" } },
        });
        p.Stages.Add(new StageModel
        {
            Id = 12, Name = "超载2", Seq = 2,
            Items = { new StageItemModel { StageId = 12, Kind = "load", TargetName = "q2", Action = "activate" } },
        });

        var mesh = Grid(1, 4, (_, _) => 1);
        var input = TclStagedWriter.BuildFromProject(p, mesh, g: G);
        var dir = TempDir("nondig3");
        try
        {
            var tcl = new TclStagedWriter().Write(input, Path.Combine(dir, TclStagedWriter.ScriptFileName));
            Exec(dir, tcl, hs: false, mc: false, "STAGED_OK", "STRESS_FILE_OK");

            // 侧限土柱：底部单元形心 y=0.5，σyy = −ρg(H−y) − Σq（逐阶段激活）。
            var depth = H - 0.5;
            for (var si = 0; si < 3; si++)
            {
                var s = ReadStress(Path.Combine(dir, TclStagedWriter.StressOutName(si)));
                var q = si switch { 0 => 0.0, 1 => q1, _ => q1 + q2 };
                Rel(s[1].Syy, -Rho * G * depth - q, 0.03, $"阶段{si} 底单元 σyy");
            }
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>3×3 挖中心单元（无孤立节点）：弹性终态应与同网格静力基准一致。</summary>
    [Fact]
    public void Staged_CenterDig_NoOrphan_MatchesStaticReference()
    {
        var stagedMesh = Grid(3, 3, (r, c) => r == 1 && c == 1 ? 2L : 1L);

        var p = BaseStaged();
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "开挖", Seq = 1,
            Items = { new StageItemModel { StageId = 11, Kind = "group", TargetName = "exc", Action = "deactivate" } },
        });
        var input = TclStagedWriter.BuildFromProject(p, stagedMesh, g: G);

        // 静力基准：同网格去掉中心单元，仅自重。
        var pStatic = new ProjectData { AnalysisMode = "static", ProjectPath = Path.GetTempPath() };
        pStatic.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = E, Nu = Nu, Rho = Rho,
        });
        pStatic.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        pStatic.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        pStatic.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
        pStatic.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
        pStatic.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gx = 0, Gy = -G, Target = "*" });
        var staticMesh = Grid(3, 3, (_, _) => 1L);
        staticMesh.Elements.RemoveAll(e => e.Id == 5); // 中心单元 = 第 2 行第 2 列 → tag 5
        var staticInput = TclElasticStaticWriter.BuildFromProject(pStatic, staticMesh, G);

        var dir = TempDir("center");
        try
        {
            var stagedTcl = new TclStagedWriter().Write(input, Path.Combine(dir, TclStagedWriter.ScriptFileName));
            Exec(dir, stagedTcl, hs: false, mc: false, "STAGED_OK", "STRESS_FILE_OK");
            var staticTcl = new TclElasticStaticWriter().Write(staticInput, Path.Combine(dir, "ref_static.tcl"));
            Exec(dir, staticTcl, hs: false, mc: false, "ANALYZE_RC=0", "STRESS_FILE_OK");

            var s1 = ReadStress(Path.Combine(dir, TclStagedWriter.StressOutName(1)));
            var refd = ReadStress(Path.Combine(dir, TclElasticStaticWriter.StressOutName));
            Assert.Equal(8, s1.Count);
            foreach (var (tag, s) in s1)
            {
                Assert.True(refd.ContainsKey(tag), $"基准缺少单元 {tag}");
                var tol = Math.Max(Math.Abs(refd[tag].Syy) * 0.03, 150.0);
                Assert.True(Math.Abs(s.Syy - refd[tag].Syy) <= tol,
                    $"单元 {tag} σyy staged={s.Syy:G6} vs 静力基准 {refd[tag].Syy:G6}");
            }
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>两条 spring 约束命中同一节点：合并为一条 zeroLength（并联相加），不再重复 node 行。</summary>
    [Fact]
    public void Static_TwoSpringsSameNode_Merged_NoDuplicateNodeLine()
    {
        var p = new ProjectData { AnalysisMode = "static", ProjectPath = Path.GetTempPath() };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = E, Nu = Nu, Rho = Rho,
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gx = 0, Gy = -G, Target = "*" });
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "ks1", Type = "spring", Target = "BOX",
            Kx = 1e6, Ky = 1e6, BoxX0 = 0.5, BoxY0 = 0.5, BoxX1 = 1.5, BoxY1 = 1.5,
        });
        p.Constraints.Add(new ConstraintModel
        {
            Id = 2, Name = "ks2", Type = "spring", Target = "BOX",
            Kx = 2e6, Ky = 2e6, BoxX0 = 0.6, BoxY0 = 0.6, BoxX1 = 1.4, BoxY1 = 1.4,
        });
        var mesh = Grid(1, 1, (_, _) => 1L);

        var input = TclElasticStaticWriter.BuildFromProject(p, mesh, G);
        var dir = TempDir("spr_dup");
        try
        {
            var tcl = new TclElasticStaticWriter().Write(input, Path.Combine(dir, TclElasticStaticWriter.ScriptFileName));
            var text = File.ReadAllText(tcl);
            // Grid(1,1) 中节点 4=(1,1)：两条约束的 BOX 只含它 → 合并为一条 zeroLength，无重复 node 行。
            Assert.Equal(1, CountOccurrences(text, "node 60000004 "));
            Assert.Contains("3000000", text); // 1e6 + 2e6 并联
            Exec(dir, tcl, hs: false, mc: false, "ANALYZE_RC=0", "DISP_FILE_OK");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        static int CountOccurrences(string s, string sub)
        {
            var n = 0;
            for (var i = s.IndexOf(sub, StringComparison.Ordinal); i >= 0; i = s.IndexOf(sub, i + 1, StringComparison.Ordinal))
                n++;
            return n;
        }
    }

    /// <summary>弹簧在被挖区域的边上：土节点必须保留（此前 remove node 后 zeroLength 悬空 FATAL）。</summary>
    [Fact]
    public void Staged_SpringOnExcavatedEdge_NodeKept_NoFatal()
    {
        var p = BaseStaged();
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "开挖", Seq = 1,
            Items = { new StageItemModel { StageId = 11, Kind = "group", TargetName = "exc", Action = "deactivate" } },
        });
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "kstop", Type = "spring", Target = "E10", Kx = 1e7, Ky = 1e7,
        });
        var mesh = Column2();
        // E10 = 被挖单元顶边 (5,6)：约束须能解析目标节点。
        mesh.EdgeSegs.Add(new MeshEdgeSegRow { Id = 1, N1 = 5, N2 = 6, GeoEdgeId = 10, Seq = 0 });

        var input = TclStagedWriter.BuildFromProject(p, mesh, g: G);
        Assert.Equal(2, input.Springs.Count); // 节点 5、6 各一条

        var dir = TempDir("spr_exc");
        try
        {
            var tcl = new TclStagedWriter().Write(input, Path.Combine(dir, TclStagedWriter.ScriptFileName));
            var text = File.ReadAllText(tcl);
            Assert.DoesNotContain("remove node 5", text);
            Assert.DoesNotContain("remove node 6", text);
            Assert.Contains("zeroLength", text);
            Exec(dir, tcl, hs: false, mc: false, "STAGED_OK", "STRESS_FILE_OK");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>
    /// 墙先激活、随后再激活端点落在这堵墙土节点上的支撑：
    /// 生成的 Tcl 里每个 <c>node</c> 只能创建一次（此前支撑阶段会因「端点是土节点 5」
    /// 把墙的孪生 10000005 再抄进子集并重写，撞 <c>already exists</c>）。
    /// </summary>
    [Fact]
    public void Staged_StrutOnWallSoilNode_TwinNodeEmittedOnce()
    {
        var (p, mesh) = WallStrutThreeStage();

        var input = TclStagedWriter.BuildFromProject(p, mesh, g: G);
        Assert.NotNull(input.Structs);
        Assert.True(input.Structs!.Twins.ContainsKey(5), "墙应把土节点 5 变成孪生");

        var dir = TempDir("twin_once");
        try
        {
            var tcl = new TclStagedWriter().Write(input, Path.Combine(dir, TclStagedWriter.ScriptFileName));
            var text = File.ReadAllText(tcl);
            // 孪生 10000005 只能被建一次。
            Assert.Equal(1, CountNodeLines(text, 10_000_005));
            // 土节点 5 本身也只建一次。
            Assert.Equal(1, CountNodeLines(text, 5));
            Assert.Contains("STAGED_OK", text);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>
    /// 支撑端点被上一阶段开挖删掉的土节点必须在激活阶段补建：
    /// 断言 truss 之前出现该节点的 <c>node</c>，且整个脚本有 STAGED_OK。
    /// </summary>
    [Fact]
    public void Staged_StrutEndRemovedByExcavation_NodeRecreatedBeforeTruss()
    {
        var (p, mesh) = WallStrutThreeStage();

        var input = TclStagedWriter.BuildFromProject(p, mesh, g: G);
        var dir = TempDir("strut_end_recreate");
        try
        {
            var tcl = new TclStagedWriter().Write(input, Path.Combine(dir, TclStagedWriter.ScriptFileName));
            var text = File.ReadAllText(tcl).Replace("\r\n", "\n");
            // 支撑端点 6=(2,1) 只被开挖区单元使用 → 开挖阶段会被 remove node 6。
            Assert.Contains("catch {remove node 6}", text);
            // 支撑激活阶段（阶段序号 3）必须把这个节点重新建出来，且在建 truss 之前。
            var block = StageBlock(text, 3);
            var trussAt = block.IndexOf("element Truss", StringComparison.Ordinal);
            Assert.True(trussAt >= 0, "支撑激活阶段应写出 element Truss");
            var nodeAt = block.IndexOf("node 6 ", StringComparison.Ordinal);
            Assert.True(nodeAt >= 0 && nodeAt < trussAt,
                "土节点 6 须在建 truss 之前补建（否则 OpenSees 报 no Node 6 exists）");
            // 每个 node 行在整份脚本里都不得重复创建同一 tag。
            foreach (var tag in new[] { 2, 5, 8, 10_000_002, 10_000_005, 10_000_008 })
                Assert.Equal(1, CountNodeLines(text, tag));
            // 真跑一遍：补建的节点必须能让 truss 建上，四个阶段都要收敛（含 STAGED_OK）。
            var run = Exec(dir, tcl, hs: false, mc: false, "STAGED_OK", "STAGE_END=3");
            Assert.Contains("STAGE_END=3", run.Output);
            Assert.Contains("STAGED_OK", text);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>
    /// 统计脚本里「创建节点」的次数：计入裸 <c>node tag x y</c> 与守卫式
    /// <c>if {…} { node tag x y }</c>，排除 <c>remove node tag</c>。
    /// </summary>
    static int CountNodeLines(string tcl, int tag)
    {
        var needle = $"node {tag} ";
        var n = 0;
        for (var i = tcl.IndexOf(needle, StringComparison.Ordinal); i >= 0;
             i = tcl.IndexOf(needle, i + 1, StringComparison.Ordinal))
        {
            var isRemove = i >= "remove ".Length
                           && string.CompareOrdinal(tcl, i - "remove ".Length, "remove ", 0, "remove ".Length) == 0;
            if (!isRemove) n++;
        }
        return n;
    }

    /// <summary>取 <c>STAGE_BEGIN=si:</c> 到 <c>STAGE_END=si</c> 之间的脚本体。</summary>
    static string StageBlock(string tcl, int si)
    {
        var begin = tcl.IndexOf($"STAGE_BEGIN={si}:", StringComparison.Ordinal);
        var end = tcl.IndexOf($"STAGE_END={si}", StringComparison.Ordinal);
        Assert.True(begin >= 0 && end > begin, $"找不到阶段 {si} 的标记");
        return tcl.Substring(begin, end - begin);
    }

    /// <summary>
    /// 2×2 单元网格（3×3 节点）：x∈[0,2]、y∈[0,2]。
    /// 节点：1=(0,0) 2=(1,0) 3=(2,0) 4=(0,1) 5=(1,1) 6=(2,1) 7=(0,2) 8=(1,2) 9=(2,2)。
    /// 单元：1=(1,2,5,4) keep 下层左；2=(2,3,6,5) exc 下层右；3=(4,5,8,7) keep 上层左；4=(5,6,9,8) exc 上层右。
    /// 墙沿 x=1（y 0→2，节点 2,5,8）；支撑从 (2,1)=节点 6 指向墙土节点 5。
    /// 阶段：0 初始 → 1 激活墙 → 2 开挖上层右（删节点 6,8,9 中的孤儿 6、9）→ 3 激活支撑（端点 6 已删）。
    /// </summary>
    static (ProjectData Project, MeshTablesData Mesh) WallStrutThreeStage()
    {
        var p = new ProjectData { AnalysisMode = "staged", ProjectPath = Path.GetTempPath() };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = E, Nu = Nu, Rho = Rho,
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "keep", MaterialId = 1, MeshGroup = "keep" });
        p.Regions.Add(new RegionModel { Id = 2, Name = "exc", MaterialId = 1, MeshGroup = "exc" });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
        p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gx = 0, Gy = -G, Target = "*" });

        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "wall", Type = "wall", E = 30e9, T = 0.8, Interface = "bonded"
        });
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 2, Name = "strut0", Type = "strut", Element = "truss", E = 206e9, A = 0.005, Spacing = 1.0
        });
        // 墙沿 x=1 从 y=0 到 y=2（孪生 2、5、8 的土节点）。
        p.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "W1", TemplateId = 1,
            ChainJson = System.Text.Json.JsonSerializer.Serialize(new[]
                { new[] { 1.0, 0.0 }, new[] { 1.0, 1.0 }, new[] { 1.0, 2.0 } })
        });
        // 支撑：(2,1) 节点 6 → 墙土节点 5=(1,1)。
        p.StructMembers.Add(new StructMember
        {
            Id = 2, Name = "S1", TemplateId = 2,
            ChainJson = System.Text.Json.JsonSerializer.Serialize(new[] { new[] { 2.0, 1.0 }, new[] { 1.0, 1.0 } })
        });

        p.Stages.Clear();
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "墙", Seq = 1,
            Items = { new StageItemModel { StageId = 11, Kind = "struct", TargetId = 1, Action = "activate" } }
        });
        p.Stages.Add(new StageModel
        {
            Id = 12, Name = "开挖上右", Seq = 2,
            Items = { new StageItemModel { StageId = 12, Kind = "group", TargetName = "exc", Action = "deactivate" } }
        });
        p.Stages.Add(new StageModel
        {
            Id = 13, Name = "支撑", Seq = 3,
            Items = { new StageItemModel { StageId = 13, Kind = "struct", TargetId = 2, Action = "activate" } }
        });

        var mesh = new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 1, Y = 0 },
                new MeshNodeRow { Id = 3, X = 2, Y = 0 },
                new MeshNodeRow { Id = 4, X = 0, Y = 1 },
                new MeshNodeRow { Id = 5, X = 1, Y = 1 },
                new MeshNodeRow { Id = 6, X = 2, Y = 1 },
                new MeshNodeRow { Id = 7, X = 0, Y = 2 },
                new MeshNodeRow { Id = 8, X = 1, Y = 2 },
                new MeshNodeRow { Id = 9, X = 2, Y = 2 },
            },
            Elements =
            {
                new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 5, N4 = 4, RegionId = 1 },
                new MeshElementRow { Id = 2, ElemType = "quad", N1 = 2, N2 = 3, N3 = 6, N4 = 5, RegionId = 2 },
                new MeshElementRow { Id = 3, ElemType = "quad", N1 = 4, N2 = 5, N3 = 8, N4 = 7, RegionId = 1 },
                new MeshElementRow { Id = 4, ElemType = "quad", N1 = 5, N2 = 6, N3 = 9, N4 = 8, RegionId = 2 },
            }
        };
        return (p, mesh);
    }

    /// <summary>HS staged 开挖：剩余 1 m 土柱须回到压应力（此前基线被 loadConst 清零、应力≈0 或受拉）。</summary>
    [Fact]
    public void HsStaged_ExcavateTop_RemainingStress_Compressive()
    {
        var p = BaseStaged();
        p.Materials[0] = new MaterialModel
        {
            Id = 1, Name = "hs", Type = "HardeningSoil", Rho = Rho, Phi = 30, C = 200e3,
            PropsJson = """{"E50":3.0e7,"Eoed":3.0e7,"Eur":9.0e7,"m":0.5,"c":200000,"phi":30,"psi":0,"nu":0.2,"pref":1.0e5}""",
        };
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "开挖", Seq = 1,
            Items = { new StageItemModel { StageId = 11, Kind = "group", TargetName = "exc", Action = "deactivate" } },
        });
        var mesh = Column2();
        var input = TclHsStagedWriter.BuildFromProject(p, mesh, g: G);
        Assert.True(input.K0Ic);

        var dir = TempDir("hs_exc");
        try
        {
            var tcl = new TclHsStagedWriter().Write(input, Path.Combine(dir, TclHsStagedWriter.ScriptFileName));
            Exec(dir, tcl, hs: true, mc: false, "STAGED_OK", "K0_PRESCRIBED");

            var s0 = ReadStress(Path.Combine(dir, TclHsStagedWriter.StressOutName(0)));
            var s1 = ReadStress(Path.Combine(dir, TclHsStagedWriter.StressOutName(1)));
            Assert.True(s1.ContainsKey(1), "阶段 1 应力文件缺少剩余单元 1");
            // K0 处方：2 m 柱形心 σv = ρg·1.5 = 26487 Pa。单元侧拉为正，压应力为负。
            Assert.True(s0[1].Syy < 0, $"阶段0 σyy={s0[1].Syy:G6}，拉正约定下应为压应力");
            var mag0 = Math.Abs(s0[1].Syy);
            Assert.True(Math.Abs(mag0 - Rho * G * 1.5) <= Math.Max(2000.0, 0.10 * Rho * G * 1.5),
                $"阶段0 K0 |σyy|={mag0:G6}，应≈{Rho * G * 1.5:G6}");
            // 开挖后 1 m 柱：|σyy| ≈ ρg·0.5 = 8829；bug 态为 ≈0（基线被清零）或 ≈2×8829（外力错误）。
            Assert.True(s1[1].Syy < 0, $"阶段1 σyy={s1[1].Syy:G6}，拉正约定下应为压应力");
            var mag1 = Math.Abs(s1[1].Syy);
            Assert.True(mag1 >= 0.6 * Rho * G * 0.5 && mag1 <= 1.6 * Rho * G * 0.5,
                $"阶段1 |σyy|={mag1:G6}，应≈{Rho * G * 0.5:G6}");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
