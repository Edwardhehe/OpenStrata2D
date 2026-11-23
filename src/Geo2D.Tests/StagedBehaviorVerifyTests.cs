using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 施工阶段行为核对验证（2026-11-19 最大强度复核的 8 个行为点）。
/// 这些测试断言的是【当前实际行为】，把「文档描述」与「代码行为」对齐锁定：
/// 若未来有人修好了 ResetDisp / SRM 初应力 / change_mat 等，这些测试的名字会提示「行为已被修正」，届时同步更新文档。
/// </summary>
public class StagedBehaviorVerifyTests
{
    // ---------- 公共构造（对齐既有测试风格） ----------

    /// <summary>弹性两区域两单元: keep 常驻、exc 第二阶段 deactivate。</summary>
    private static (ProjectData Project, MeshTablesData Mesh) MiniTwoStageElastic()
    {
        var p = new ProjectData { AnalysisMode = "staged" };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "keep", MaterialId = 1, MeshGroup = "keep" });
        p.Regions.Add(new RegionModel { Id = 2, Name = "exc", MaterialId = 1, MeshGroup = "exc" });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
        p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gx = 0, Gy = -9.81, Target = "*" });
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "开挖", Seq = 1,
            Items = { new StageItemModel { StageId = 11, Kind = "group", TargetName = "exc", Action = "deactivate" } }
        });
        var mesh = new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 1, Y = 0 },
                new MeshNodeRow { Id = 3, X = 1, Y = 1 },
                new MeshNodeRow { Id = 4, X = 0, Y = 1 },
                new MeshNodeRow { Id = 5, X = 2, Y = 0 },
                new MeshNodeRow { Id = 6, X = 2, Y = 1 },
            },
            Elements =
            {
                new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 },
                new MeshElementRow { Id = 2, ElemType = "quad", N1 = 2, N2 = 5, N3 = 6, N4 = 3, RegionId = 2 },
            }
        };
        return (p, mesh);
    }

    /// <summary>HS 两阶段两单元（对齐 HsStagedCsharpSolveTests.MiniTwoStageHs）。</summary>
    private static (ProjectData Project, MeshTablesData Mesh) MiniTwoStageHs()
    {
        var p = new ProjectData { AnalysisMode = "staged" };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "HS", Type = "HardeningSoil", Rho = 1800,
            PropsJson = """{"E50":3.0e7,"Eoed":3.0e7,"Eur":9.0e7,"m":0.5,"c":1000,"phi":30,"psi":0,"nu":0.2,"pref":1.0e5}""",
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "keep", MaterialId = 1, MeshGroup = "keep" });
        p.Regions.Add(new RegionModel { Id = 2, Name = "exc", MaterialId = 1, MeshGroup = "exc" });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
        p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "G", Type = "gravity", Gy = -9.81, Target = "*" });
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "开挖", Seq = 1,
            Items = { new StageItemModel { StageId = 11, Kind = "group", TargetName = "exc", Action = "deactivate" } }
        });
        var mesh = new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 1, Y = 0 },
                new MeshNodeRow { Id = 3, X = 1, Y = 1 },
                new MeshNodeRow { Id = 4, X = 0, Y = 1 },
                new MeshNodeRow { Id = 5, X = 2, Y = 0 },
                new MeshNodeRow { Id = 6, X = 2, Y = 1 },
            },
            Elements =
            {
                new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 },
                new MeshElementRow { Id = 2, ElemType = "quad", N1 = 2, N2 = 5, N3 = 6, N4 = 3, RegionId = 2 },
            }
        };
        return (p, mesh);
    }

    private static string WriteGeneralTcl(TclStagedWriter.Input input)
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_verify_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclStagedWriter.ScriptFileName);
            new TclStagedWriter().Write(input, path);
            return File.ReadAllText(path);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    private static string WriteHsTcl(TclHsStagedWriter.Input input)
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_verify_hs_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStagedWriter.ScriptFileName);
            new TclHsStagedWriter().Write(input, path);
            return File.ReadAllText(path);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    private static string Normalize(string s) => s.Replace("\r\n", "\n");

    // ========== 1. 一般路径 ResetDisp：写基线并在位移文件中减去 ==========

    [Fact]
    public void General_ResetDisp_True_WritesBaseline_AndSubtracts()
    {
        var (p, mesh) = MiniTwoStageElastic();
        p.Stages[1].ResetDisp = true; // 开挖阶段勾选「位移清零」

        var input = TclStagedWriter.BuildFromProject(p, mesh);
        Assert.True(input.Stages[1].ResetDisp);

        var tcl = Normalize(WriteGeneralTcl(input));

        // 基线确实写了（STAGE_RESET_DISP 标记 + _rstUx 数组）
        Assert.Contains("STAGE_RESET_DISP", tcl);
        Assert.Contains("set _rstUx($n) [nodeDisp $n 1]", tcl);
        Assert.Contains("_ux - $_rstUx", tcl);
        Assert.Contains("_uy - $_rstUy", tcl);
    }

    [Fact]
    public void General_EmitResetSubtract_IsCalledFromWriters()
    {
        var tclDir = Path.Combine(FindSrcRoot(), "Geo2D.App", "Services", "Tcl");
        var files = Directory.GetFiles(tclDir, "*.cs", SearchOption.TopDirectoryOnly);
        var callers = 0;
        foreach (var f in files)
            callers += Regex.Matches(File.ReadAllText(f), @"EmitResetSubtract\s*\(").Count;
        Assert.True(callers >= 3, $"EmitResetSubtract 出现 {callers} 次");
    }

    // ========== 2. HS 路径 ResetDisp：阶段循环减基线，不额外调用 Domain::reset ==========

    [Fact]
    public void Hs_ResetDisp_True_SubtractsBaseline_WithoutExtraDomainReset()
    {
        var (p, mesh) = MiniTwoStageHs();
        p.Stages[1].ResetDisp = true;

        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        Assert.True(input.Stages[1].ResetDisp);

        var tcl = Normalize(WriteHsTcl(input));

        Assert.Contains("STAGE_RESET_DISP", tcl);
        Assert.Contains("_ux - $_rstUx", tcl);
        var resetCount = Regex.Matches(tcl, @"^\s*reset\s*$", RegexOptions.Multiline).Count;
        Assert.Equal(1, resetCount);
    }

    [Fact]
    public void Hs_ResetDisp_ExistingTest_ResetComesFrom_K0Flow_NotField()
    {
        // 现有同名测试断言 "\nreset\n" 通过，是因为 K0 流程（EmitClearDisp）本身就有 reset。
        // 这里证明：ResetDisp=false 时同样出现 reset —— 即 reset 与字段无关。
        var (p, mesh) = MiniTwoStageHs();
        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        Assert.False(input.Stages[0].ResetDisp);
        var tcl = Normalize(WriteHsTcl(input));
        // reset 出现在（重置后）换行即结尾的行 —— K0 流程 EmitClearDisp 的 sb.AppendLine("reset")
        Assert.Contains("\nreset\n", tcl);
    }

    // ========== 3. HS 标记时序 ==========

    [Fact]
    public void Hs_MarkerTiming_STAGE_SOLVE_Before_ANALYZE_STAGE_BEGIN_After()
    {
        var (p, mesh) = MiniTwoStageHs();
        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        var tcl = Normalize(WriteHsTcl(input));

        // 阶段 1 片段：从 STAGE_SOLVE=1 到下一个 STAGE_SOLVE= 或文件尾
        var seg = SliceFrom(tcl, "STAGE_SOLVE=1:");

        // 阶段体最开头：STAGE_SOLVE（analyze 前）
        var solveIdx = seg.IndexOf("STAGE_SOLVE=1:", StringComparison.Ordinal);
        // STAGE_BEGIN 在分析完成后、结果文件写前（STAGE_END 前）
        var beginIdx = seg.IndexOf("STAGE_BEGIN=1:", StringComparison.Ordinal);
        var endIdx = seg.IndexOf("STAGE_END=1", StringComparison.Ordinal);
        var dispFileOkIdx = seg.IndexOf("DISP_FILE_OK", StringComparison.Ordinal);

        Assert.True(solveIdx >= 0, "阶段 1 缺 STAGE_SOLVE=1:");
        Assert.True(beginIdx >= 0, "阶段 1 缺 STAGE_BEGIN=1:");
        Assert.True(endIdx >= 0, "阶段 1 缺 STAGE_END=1");
        Assert.True(solveIdx < beginIdx, $"阶段内 STAGE_SOLVE({solveIdx}) 应在 STAGE_BEGIN({beginIdx}) 前");
        Assert.True(beginIdx < endIdx, $"阶段内 STAGE_BEGIN({beginIdx}) 应在 STAGE_END({endIdx}) 前");
        Assert.True(beginIdx < dispFileOkIdx, $"阶段内 STAGE_BEGIN({beginIdx}) 应在 DISP_FILE_OK({dispFileOkIdx}) 前");
    }

    [Fact]
    public void Hs_ExCDeactivate_InsideSolveBlock_OrphanCaseSkipsLoadConst()
    {
        var (p, mesh) = MiniTwoStageHs();
        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        var tcl = Normalize(WriteHsTcl(input));

        // 阶段 1 开挖产生孤儿节点（节点 5,6 被删）→ 回调已重建 Constant 基线并归零时间，
        // 因此【不】loadConst（否则会把未 analyze 的新基线冻结在因子 0）。EXC_DEACTIVATE 在求解块内。
        var seg = SliceFrom(tcl, "STAGE_SOLVE=1:");
        var excIdx = seg.IndexOf("EXC_DEACTIVATE", StringComparison.Ordinal);
        var setTimeIdx = seg.IndexOf("setTime 0.0", StringComparison.Ordinal);
        var stageSolveIdx = seg.IndexOf("STAGE_SOLVE=1:", StringComparison.Ordinal);
        Assert.True(stageSolveIdx >= 0, "阶段 1 缺 STAGE_SOLVE");
        Assert.True(excIdx >= 0, "阶段 1 缺 EXC_DEACTIVATE");
        // 孤儿场景存在 setTime 0.0 但无 loadConst 冻结
        Assert.DoesNotContain("loadConst", seg);
        // EXC_DEACTIVATE 在阶段体中部（求解块开头）而非 STAGE_SOLVE 最开头
        Assert.True(setTimeIdx >= 0, "孤儿场景应有 setTime 0.0");
        Assert.True(stageSolveIdx < excIdx, "STAGE_SOLVE 应在 EXC_DEACTIVATE 前");
        Assert.True(excIdx < setTimeIdx, "EXC_DEACTIVATE 应早于 setTime 0.0（removed 先标记、基线后重建）");
    }

    [Fact]
    public void Hs_StageAdvance_NoOrphan_LoadConstFreezesBeforeSolve()
    {
        // 无孤儿场景（阶段 2 无开挖）：loadConst -time 0.0 在阶段 0 求解后、阶段 1 求解前出现。
        var (p, mesh) = MiniTwoStageHsNoExcave();
        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        var tcl = Normalize(WriteHsTcl(input));

        var seg = SliceFrom(tcl, "STAGE_SOLVE=1:");
        var loadConstIdx = seg.IndexOf("loadConst -time 0.0", StringComparison.Ordinal);
        var stageSolveIdx = seg.IndexOf("STAGE_SOLVE=1:", StringComparison.Ordinal);
        Assert.True(stageSolveIdx >= 0, "阶段 1 缺 STAGE_SOLVE");
        Assert.True(loadConstIdx >= 0, "无孤儿场景应 loadConst -time 0.0");
        Assert.True(stageSolveIdx < loadConstIdx, "STAGE_SOLVE 应在 loadConst 前");
    }

    /// <summary>从 anchor 处切到下一个 STAGE_SOLVE= 或文件尾（阶段体片段）。</summary>
    private static string SliceFrom(string tcl, string anchor)
    {
        var start = tcl.IndexOf(anchor, StringComparison.Ordinal);
        Assert.True(start >= 0, $"未找到锚点 {anchor}");
        var next = tcl.IndexOf("STAGE_SOLVE=", start + anchor.Length, StringComparison.Ordinal);
        return next >= 0 ? tcl.Substring(start, next - start) : tcl.Substring(start);
    }

    // ========== 4. SRM 试算不携带阶段末应力 ==========

    [Fact]
    public void Srm_CloneForTrial_IsFreshStatic_NoStageStressCarryOver()
    {
        var (p, mesh) = MiniTwoStageElastic();
        var activeStructs = new HashSet<long>();

        // CloneForTrial 没有「阶段末应力」入口 —— 试算从零开始（无 initStress/初应力载体）
        var trial = StagedSrmCoupling.CloneForTrial(p, 1.25, activeStructs);
        Assert.Equal("static", trial.AnalysisMode); // 静态 Writer，非 staged
        Assert.Equal(p.Regions.Count, trial.Regions.Count);
        // 签名为 (project, srf, activeStructs) —— 无应力载体参数
        var m = typeof(StagedSrmCoupling).GetMethod(nameof(StagedSrmCoupling.CloneForTrial))!;
        Assert.DoesNotContain(m.GetParameters(), x => x.Name is "stress" or "disp" or "initStress");
        Assert.Contains(m.GetParameters(), x => x.Name == "activeLoadIds");
    }

    [Fact]
    public void Srm_ReduceStrength_OnlyTouchesShape_NotStressState()
    {
        // ReduceStrength 只折减 c/phi/psi 材料参数，不携带任何应力状态
        var m = new MaterialModel
        {
            Id = 1, Name = "mc", Type = "MohrCoulomb",
            E = 3e7, Nu = 0.3, Rho = 2000, C = 20e3, Phi = 30, Psi = 0,
        };
        var r = StagedSrmCoupling.ReduceStrength(m, 2.0);
        Assert.Equal(10e3, r.C!.Value, 3);
        // 输出材料无应力字段（类型只有弹性/强度参数）
        var props = typeof(MaterialModel).GetProperties().Select(x => x.Name).ToArray();
        Assert.DoesNotContain("Sxx", props);
    }

    // ========== 5. change_mat 未被求解消费 ==========

    [Fact]
    public void ChangeMat_StageState_AccumulatedBut_WritersNeverConsume()
    {
        var (p, mesh) = MiniTwoStageElastic();
        // 明确用意：StageService.States 累计 ChangeMat（供界面描述），但两个 Writer 从不读取。
        var stagedSrc = File.ReadAllText(
            Path.Combine(FindSrcRoot(), "Geo2D.App", "Services", "Tcl", "TclStagedWriter.cs"));
        var hsSrc = File.ReadAllText(
            Path.Combine(FindSrcRoot(), "Geo2D.App", "Services", "Tcl", "TclHsStagedWriter.cs"));

        Assert.DoesNotContain("ChangeMat", stagedSrc);
        Assert.DoesNotContain("ChangeMat", hsSrc);
    }

    // ========== 6. 混自由度施工阶段：无显式工况准则时用 MixedTestLine ==========

    [Fact]
    public void MixedDof_Staged_UsesMixedTestLine_WhenNoExplicitCriterion()
    {
        var (p, mesh) = MiniTwoStageElastic();
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "wall", Type = "wall", E = 30e9, T = 0.8, Interface = "bonded"
        });
        p.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "W1", TemplateId = 1,
            ChainJson = System.Text.Json.JsonSerializer.Serialize(new[] { new[] { 0.0, 0.0 }, new[] { 0.0, 1.0 } })
        });
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Structs);
        Assert.True(input.Structs!.HasTwins);
        input.Stages[1].ActiveStructs.Add(1);

        var tcl = Normalize(WriteGeneralTcl(input));
        // 无显式工况准则时，非混自由度阶段用默认 NormDispIncr，混自由度阶段用 MixedTestLine
        Assert.Contains("test NormDispIncr 0.0001 100 0", tcl);
        Assert.Contains(TclMixedDof.MixedTestLine, tcl);
    }

    // ========== 8. SRM 二分搜索 + 软判据（既有覆盖，这里再钉一次收敛语义） ==========

    [Fact]
    public void Srm_Search_Semantics_ConvergedWhen_UmaxLeq5pctDomainHeight()
    {
        // 软判据语义：umax ≤ 5%×域高视为收敛 —— 由调用方在 trial 回调里实现，Search 只做递增+二分。
        var cfg = new StagedSrmCoupling.Cfg
        {
            InitialFactor = 1.0, FactorIncrement = 0.2, Resolution = 0.05, MaxFactor = 2.0,
        };
        var r = StagedSrmCoupling.Search(cfg, srf => srf <= 1.35 + 1e-12, 0, "cut", 4);
        Assert.NotNull(r.Fs);
        Assert.InRange(r.Fs!.Value, 1.30, 1.40);
    }

    // ---------- 辅助 ----------

    private static (ProjectData Project, MeshTablesData Mesh) MiniTwoStageHsNoExcave()
    {
        var (p, mesh) = MiniTwoStageHs();
        p.Regions.Clear();
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1, MeshGroup = "soil" });
        p.Stages.Clear();
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0 });
        p.Stages.Add(new StageModel { Id = 11, Name = "后续", Seq = 1 });
        return (p, new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 1, Y = 0 },
                new MeshNodeRow { Id = 3, X = 1, Y = 1 },
                new MeshNodeRow { Id = 4, X = 0, Y = 1 },
            },
            Elements =
            {
                new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 },
            }
        });
    }

    private static string FindSrcRoot()
    {
        // 源码根 = 向上查找含 Geo2D.Tests.csproj 的目录的上一级（即 src/）
        var dir = new DirectoryInfo(typeof(StagedBehaviorVerifyTests).Assembly.Location);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Geo2D.Tests.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.GetFullPath(Path.Combine(dir!.FullName, "..")); // .../src/
    }
}