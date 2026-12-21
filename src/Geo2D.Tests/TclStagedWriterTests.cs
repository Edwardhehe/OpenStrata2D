using System.Globalization;
using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>施工阶段 Tcl 组装骨架（不接 Solve）。</summary>
public class TclStagedWriterTests
{
    /// <summary>两区域两单元：R1 常驻、R2 属网格组 exc；两阶段（初始全开 → 钝化 exc）。</summary>
    private static (ProjectData Project, MeshTablesData Mesh) MiniTwoStage()
    {
        var p = new ProjectData();
        p.AnalysisMode = "staged";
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
            Items =
            {
                new StageItemModel { StageId = 11, Kind = "group", TargetName = "exc", Action = "deactivate" }
            }
        });

        // 左单元 R1 (0,0)-(1,0)-(1,1)-(0,1)；右单元 R2 (1,0)-(2,0)-(2,1)-(1,1)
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

    [Fact]
    public void ResolveMeshGroups_Null_MeansAll_EmptyArray_MeansNone()
    {
        var catalog = new List<string> { "keep", "exc", "other" };
        var all = TclStagedWriter.ResolveMeshGroups(null, catalog);
        Assert.Equal(3, all.Count);
        Assert.Contains("keep", all);
        Assert.Contains("exc", all);

        var none = TclStagedWriter.ResolveMeshGroups("[]", catalog);
        Assert.Empty(none);

        var blank = TclStagedWriter.ResolveMeshGroups("  ", catalog);
        Assert.Equal(3, blank.Count); // 空白同 null → 全部
    }

    [Fact]
    public void Write_ActiveCaseConv_IsEmittedOnPureSoilNewton()
    {
        var (p, mesh) = MiniTwoStage();
        p.AnalysisCases.Add(new AnalysisCaseModel
        {
            Id = 3, Name = "开挖", SolutionType = "staged",
            ConvTest = "EnergyIncr", ConvTol = 1e-4, ConvIter = 40
        });
        p.ActiveAnalysisCaseId = 3;
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_conv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var tclPath = Path.Combine(dir, "staged.tcl");
        new TclStagedWriter().Write(input, tclPath);
        var tcl = File.ReadAllText(tclPath);
        Assert.Contains("test EnergyIncr 0.0001 40 0", tcl);
        Directory.Delete(dir, true);
    }

    [Fact]
    public void BuildFromProject_TwoStages_ActiveElements_Follow_GroupDeactivate()
    {
        var (p, mesh) = MiniTwoStage();
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        Assert.Equal(2, input.Stages.Count);
        Assert.Equal(new[] { 1, 2 }, input.Stages[0].ActiveElements.OrderBy(x => x));
        Assert.Equal(new[] { 1 }, input.Stages[1].ActiveElements.OrderBy(x => x));
        Assert.Equal(2, input.Cells.Count);
    }

    [Fact]
    public void BuildFromProject_SeepageHeads_Carry_Until_Next_Field()
    {
        var (p, mesh) = MiniTwoStage();
        var heads = new Dictionary<int, IReadOnlyDictionary<int, double>>
        {
            [0] = new Dictionary<int, double> { [1] = 0.4 }
        };
        var input = TclStagedWriter.BuildFromProject(p, mesh, stageSeepHeads: heads);
        Assert.Equal(0.4, input.Stages[0].SeepHeads![1]);
        Assert.Equal(0.4, input.Stages[1].SeepHeads![1]);
    }

    /// <summary>
    /// 选中第二阶段组时，SeepHeads 按裁剪后序号查找：活动组第 0 阶段用键 0，
    /// 不用它在全量 Ordered 列表里的序号。
    /// </summary>
    [Fact]
    public void BuildFromProject_SecondStageSet_SeepHeads_UseCroppedIndex()
    {
        var (p, mesh) = MiniTwoStage();
        p.StageSets.Add(new StageSetModel { Id = 1, Name = "A", Seq = 0, GroupType = StageSetGroupTypes.Stress });
        p.StageSets.Add(new StageSetModel { Id = 2, Name = "B", Seq = 1, GroupType = StageSetGroupTypes.StressSeepageSlope });
        foreach (var s in p.Stages)
            s.StageSetId = 1;
        // 全量 Ordered：Id10(seq0) → Id20(seq0) → Id11(seq1)。选中组 B 只有 Id20，裁剪序号是 0，全量序号是 1。
        p.Stages.Add(new StageModel
        {
            Id = 20, Name = "渗流B", Seq = 0, StageSetId = 2, Seepage = true
        });
        p.SelectedStageSetId = 2;

        var heads = new Dictionary<int, IReadOnlyDictionary<int, double>>
        {
            [0] = new Dictionary<int, double> { [1] = 4.2 },
            [1] = new Dictionary<int, double> { [1] = 99.0 }
        };
        var input = TclStagedWriter.BuildFromProject(p, mesh, stageSeepHeads: heads);
        var stage = Assert.Single(input.Stages);
        Assert.Equal("渗流B", stage.Name);
        Assert.Equal(4.2, stage.SeepHeads![1]);
        Assert.DoesNotContain(99.0, stage.SeepHeads.Values);
    }

    /// <summary>
    /// 阶段 1 钝化强制位移后，阶段 1 本体只用本阶段 spec.Disps，不再写全量 input.Disps。
    /// 窗口是 STAGE_BEGIN=1 到 STAGE_END=1；STAGE_END=0 与 STAGE_BEGIN=1 之间没有阶段体。
    /// </summary>
    [Fact]
    public void Write_DeactivatedDisp_LaterStageOmitsSp()
    {
        var (p, mesh) = MiniTwoStage();
        p.Constraints.Add(DispOnNode4());
        p.Stages[1].Items.Add(new StageItemModel
        {
            StageId = 11, Kind = "constraint", TargetId = 7, Action = "deactivate"
        });

        var input = TclStagedWriter.BuildFromProject(p, mesh);
        Assert.Contains(input.Disps.Keys, k => k.Node == 4 && k.Dof == 2);
        Assert.Contains(input.Stages[0].Disps.Keys, k => k.Node == 4 && k.Dof == 2);
        Assert.DoesNotContain(input.Stages[1].Disps.Keys, k => k.Node == 4);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_disp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclStagedWriter.ScriptFileName);
            new TclStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path).Replace("\r\n", "\n");
            var begin0 = tcl.IndexOf("STAGE_BEGIN=0:", StringComparison.Ordinal);
            var end0 = tcl.IndexOf("STAGE_END=0", StringComparison.Ordinal);
            var begin1 = tcl.IndexOf("STAGE_BEGIN=1:", StringComparison.Ordinal);
            var end1 = tcl.IndexOf("STAGE_END=1", StringComparison.Ordinal);
            Assert.True(begin0 >= 0 && end0 > begin0);
            Assert.True(begin1 > 0 && end1 > begin1);
            // 行首 sp，避开 catch {remove sp N}（孤儿删节点也会写出 remove sp）。
            Assert.Contains(tcl.Substring(begin0, end0 - begin0).Split('\n'),
                line => line.TrimStart().StartsWith("sp 4 2", StringComparison.Ordinal));
            Assert.DoesNotContain(tcl.Substring(begin1, end1 - begin1).Split('\n'),
                line => line.TrimStart().StartsWith("sp 4 ", StringComparison.Ordinal));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>
    /// 与钝化用例同一位移约束，但阶段 1 保持激活：两阶段 Disps 都含 node4/dof2，
    /// 阶段 1 本体必须写出行首 sp 4 2。
    /// </summary>
    [Fact]
    public void Write_ActiveDisp_Stage1StillHasSp()
    {
        var (p, mesh) = MiniTwoStage();
        p.Constraints.Add(DispOnNode4());

        var input = TclStagedWriter.BuildFromProject(p, mesh);
        Assert.Contains(input.Stages[0].Disps.Keys, k => k.Node == 4 && k.Dof == 2);
        Assert.Contains(input.Stages[1].Disps.Keys, k => k.Node == 4 && k.Dof == 2);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_disp_on_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclStagedWriter.ScriptFileName);
            new TclStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path).Replace("\r\n", "\n");
            var begin1 = tcl.IndexOf("STAGE_BEGIN=1:", StringComparison.Ordinal);
            var end1 = tcl.IndexOf("STAGE_END=1", StringComparison.Ordinal);
            Assert.True(begin1 > 0 && end1 > begin1);
            Assert.Contains(tcl.Substring(begin1, end1 - begin1).Split('\n'),
                line => line.TrimStart().StartsWith("sp 4 2", StringComparison.Ordinal));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>包围盒落在节点 4 上的竖向强制位移（dof 2）。</summary>
    private static ConstraintModel DispOnNode4() => new()
    {
        Id = 7,
        Name = "push",
        Type = "disp",
        Target = "BOX",
        Uy = -0.02,
        BoxX0 = -0.1,
        BoxY0 = 0.9,
        BoxX1 = 0.1,
        BoxY1 = 1.1
    };

    [Fact]
    public void BuildFromProject_EmptyMeshGroupsJson_Yields_NoCells_EmptyActive()
    {
        var (p, mesh) = MiniTwoStage();
        var input = TclStagedWriter.BuildFromProject(p, mesh, meshGroupsJson: "[]");
        Assert.Empty(input.Cells);
        Assert.Equal(2, input.Stages.Count);
        Assert.Empty(input.Stages[0].ActiveElements);
        Assert.Empty(input.Stages[1].ActiveElements);
    }

    [Fact]
    public void Write_TwoStageMini_Contains_StageMarkers_And_Remove()
    {
        var (p, mesh) = MiniTwoStage();
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_staged_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclStagedWriter.ScriptFileName);
            new TclStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("STAGE_BEGIN=0:", tcl);
            Assert.Contains("STAGE_BEGIN=1:", tcl);
            Assert.Contains("STAGE_END=0", tcl);
            Assert.Contains("STAGE_END=1", tcl);
            Assert.Contains("STAGED_OK", tcl);
            Assert.Contains("stage_0_stress.out", tcl);
            Assert.Contains("stage_1_stress.out", tcl);
            Assert.Contains("stage_0_force.out", tcl);
            Assert.Contains("eleResponse $e stresses", tcl);
            Assert.Contains("STRESS_FILE_OK", tcl);
            Assert.Contains("FORCE_FILE_OK", tcl);
            Assert.Contains("eleResponse $e localForce", tcl);
            Assert.DoesNotContain("eleResponse $e localForces", tcl);
            Assert.Contains("PLASTIC_FILE_OK", tcl);
            Assert.Contains("stage_0_plastic.out", tcl);
            Assert.Contains("remove element 2", tcl); // 开挖钝化右单元
            Assert.DoesNotContain("BORN_STRAIN_FREE", tcl);
            Assert.Contains("EXC_DEACTIVATE", tcl);
            // 自重写在单元体力上（对齐官方 excavation.tcl）：开挖靠删单元自然释放，
            // 不再生成抵抗力捕获 / 释放力坡道（eleForce 仅 K0 的 EmitClearDisp 里记录单元力）。
            Assert.DoesNotContain("EXC_CAPTURE_RESISTING", tcl);
            Assert.DoesNotContain("EXC_RAMP_FROM_COMMITTED", tcl);
            Assert.Contains("remove loadPattern 1", tcl);
            Assert.Contains("catch {remove node 5}", tcl);
            Assert.Contains("catch {remove node 6}", tcl);
            Assert.DoesNotContain("catch {remove node 1}", tcl);
            Assert.DoesNotContain("catch {remove node 2}", tcl);
            Assert.DoesNotContain("catch {remove node 3}", tcl);
            Assert.DoesNotContain("catch {remove node 4}", tcl);
            Assert.Contains("element SSPquad 1", tcl);
            Assert.Contains("element SSPquad 2", tcl);
            // 自重落在单元体力上：SSPquad ... thick b1 b2，b2 = −ρg = −1800×9.81。
            Assert.Contains("-17658", tcl);
            Assert.Contains("nDMaterial ElasticIsotropic", tcl);
            Assert.DoesNotContain("InitialStateAnalysis", tcl);
            Assert.Contains("GRAVITY_DISP_BASELINE", tcl);
            Assert.Contains("analysis Static", tcl);
            Assert.DoesNotContain("HardeningSoil", tcl, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("openseespy", tcl, StringComparison.OrdinalIgnoreCase);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Write_EmptyMeshGroups_Still_Emits_StageMarkers()
    {
        var (p, mesh) = MiniTwoStage();
        var input = TclStagedWriter.BuildFromProject(p, mesh, meshGroupsJson: "[]");
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_staged_empty_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclStagedWriter.ScriptFileName);
            new TclStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("STAGE_BEGIN=0:", tcl);
            Assert.Contains("STAGE_BEGIN=1:", tcl);
            Assert.Contains("STAGED_OK", tcl);
            Assert.DoesNotContain("element SSPquad", tcl);
            Assert.DoesNotContain("remove element", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void BuildFromProject_DpSoil_Accepted()
    {
        var (p, mesh) = MiniTwoStage();
        p.Materials[0].Type = "MohrCoulomb";
        p.Materials[0].C = 10e3;
        p.Materials[0].Phi = 30;
        p.Materials[0].Psi = 0;
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        Assert.True(input.HasMc);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_staged_dp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclStagedWriter.ScriptFileName);
            new TclStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("nDMaterial MohrCoulomb", tcl);
            Assert.Contains("element quad ", tcl);
            Assert.Contains("STAGED_OK", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void BuildFromProject_NoStages_Throws()
    {
        var (p, mesh) = MiniTwoStage();
        p.Stages.Clear();
        var ex = Assert.Throws<InvalidOperationException>(() =>
            TclStagedWriter.BuildFromProject(p, mesh));
        Assert.Contains("施工阶段", ex.Message);
    }

    [Fact]
    public void BuildFromProject_SeepageSteady_Accepted_AppliesBuoyancy_NoThrow()
    {
        var (proj, mesh) = MiniTwoStage();
        proj.Regions[0].WaterTableY = 0.8;
        proj.Regions[1].WaterTableY = 0.8;
        proj.Materials[0].Permeability = 1e-5;
        proj.Stages[0].Seepage = true;
        proj.Stages[0].SubType = StageSubTypes.SeepageSteady;

        var dry = TclStagedWriter.BuildFromProject(CloneMiniWithoutWater(), mesh);
        var wet = TclStagedWriter.BuildFromProject(proj, mesh);

        Assert.True(wet.Stages[0].Seepage);
        Assert.False(wet.Stages[0].WaterReg[1].IsDry);
        // 浮力已折算进单元体力 b2：干土体力 = −ρg，浸水土体 = −ρg − ρw·g（更负 = 更轻）。
        var byDry = dry.Stages[0].Body.Values.Sum(b => b.By);
        var byWet = wet.Stages[0].Body.Values.Sum(b => b.By);
        Assert.True(byWet > byDry, $"expect buoyancy lift: wet={byWet} dry={byDry}");
    }

    [Fact]
    public void Write_SeepageStage_Contains_STAGE_SEEPAGE_NoFakeConv()
    {
        var (proj, mesh) = MiniTwoStage();
        proj.Regions[0].WaterTableY = 0.8;
        proj.Regions[1].WaterTableY = 0.8;
        proj.Materials[0].Permeability = 1e-5;
        proj.Stages[0].Seepage = true;
        proj.Stages[0].SubType = StageSubTypes.SeepageSteady;

        var input = TclStagedWriter.BuildFromProject(proj, mesh);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_staged_seep_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclStagedWriter.ScriptFileName);
            new TclStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("STAGE_SEEPAGE=0", tcl);
            Assert.Contains("STAGE_BEGIN=0:", tcl);
            Assert.Contains("STAGED_OK", tcl);
            Assert.DoesNotContain("NormUnbalance 1e8", tcl);
            Assert.DoesNotContain("1.0e8", tcl);
            Assert.DoesNotContain("100000000", tcl);
            Assert.DoesNotContain("openseespy", tcl, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ctypes", tcl, StringComparison.OrdinalIgnoreCase);
            // 合法 timeSeries Linear 允许；禁假收敛 Linear+1e8
            Assert.DoesNotContain("Linear 1e8", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void BuildFromProject_TransientSeepage_Accepted_LikeSteady_NoFakeConv()
    {
        var (proj, mesh) = MiniTwoStage();
        proj.Regions[0].WaterTableY = 0.8;
        proj.Regions[1].WaterTableY = 0.8;
        proj.Materials[0].Permeability = 1e-5;
        proj.Stages[0].SubType = StageSubTypes.SeepageTransient;
        StageSubTypes.ApplyToStage(proj.Stages[0], StageSubTypes.SeepageTransient);

        var input = TclStagedWriter.BuildFromProject(proj, mesh);
        Assert.True(input.Stages[0].Seepage);
        Assert.True(StagedSeepageCoupling.IsCoupledSeepage(proj.Stages[0]));
        Assert.False(StagedSeepageCoupling.IsStillExcluded(proj.Stages[0]));

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_staged_tr_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclStagedWriter.ScriptFileName);
            new TclStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("STAGE_SEEPAGE=0", tcl);
            Assert.DoesNotContain("NormUnbalance 1e8", tcl);
            Assert.DoesNotContain("1.0e8", tcl);
            Assert.DoesNotContain("100000000", tcl);
            Assert.DoesNotContain("openseespy", tcl, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("ctypes", tcl, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Linear 1e8", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Write_StageSrm_Contains_STAGE_SRM_NoFakeConv()
    {
        var (proj, mesh) = MiniTwoStage();
        proj.Stages[1].Srm = true;
        var input = TclStagedWriter.BuildFromProject(proj, mesh);
        Assert.True(input.Stages[1].Srm);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_srm_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "staged.tcl");
            new TclStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("STAGE_SRM=1", tcl);
            Assert.DoesNotContain("NormUnbalance 1e8", tcl);
            Assert.DoesNotContain("Linear 1e8", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Write_WithWall_ExcavateUsesSetNodeDisp_And_NormUnbalance()
    {
        var (p, mesh) = MiniTwoStage();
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
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_st_wall_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclStagedWriter.ScriptFileName);
            new TclStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("elasticBeamColumn", tcl);
            Assert.Contains("setNodeDisp", tcl);
            Assert.Contains("-commit", tcl);
            Assert.Contains("equalDOF", tcl);
            Assert.Contains("test NormDispIncr 0.0001 100 0", tcl);
            Assert.Contains(TclMixedDof.MixedTestLine, tcl);
            Assert.DoesNotContain("ANALYZE_RETRY", tcl);
            Assert.DoesNotContain("ModifiedNewton", tcl);
            Assert.DoesNotContain("KrylovNewton", tcl);
            Assert.Contains("ANALYZE_FAILED=$ok", tcl);
            Assert.Contains("STAGED_OK", tcl);
            Assert.DoesNotContain("NormUnbalance 1.0e4", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Write_ActivateSecondStage_MatchesNewNodeDisp()
    {
        var (p, mesh) = MiniTwoStage();
        p.Stages.Clear();
        p.Stages.Add(new StageModel
        {
            Id = 10, Name = "初始", Seq = 0,
            Items = { new StageItemModel { StageId = 10, Kind = "group", TargetName = "exc", Action = "deactivate" } }
        });
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "填土", Seq = 1,
            Items = { new StageItemModel { StageId = 11, Kind = "group", TargetName = "exc", Action = "activate" } }
        });
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        Assert.Equal(new[] { 1 }, input.Stages[0].ActiveElements.OrderBy(x => x));
        Assert.Equal(new[] { 1, 2 }, input.Stages[1].ActiveElements.OrderBy(x => x));
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_born_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclStagedWriter.ScriptFileName);
            new TclStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("proc geo2d_born_match", tcl);
            Assert.Contains("BORN_STRAIN_FREE", tcl);
            Assert.Contains("geo2d_born_match [list {2 5 6 3}] [list 1 2 3 4]", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>
    /// 两单元、三阶段（全在 → 只留一个 → 两个都在）：回填与剩余单元共边时，
    /// 过程与调用一起写出。
    /// </summary>
    [Fact]
    public void Write_ExcavateThenBackfill_EmitsBornMatchProcAndCall()
    {
        var (p, mesh) = MiniTwoStage();
        p.Stages.Add(new StageModel
        {
            Id = 12, Name = "回填", Seq = 2,
            Items =
            {
                new StageItemModel { StageId = 12, Kind = "group", TargetName = "exc", Action = "activate" }
            }
        });
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        Assert.Equal(new[] { 1, 2 }, input.Stages[0].ActiveElements.OrderBy(x => x));
        Assert.Equal(new[] { 1 }, input.Stages[1].ActiveElements.OrderBy(x => x));
        Assert.Equal(new[] { 1, 2 }, input.Stages[2].ActiveElements.OrderBy(x => x));
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_backfill_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclStagedWriter.ScriptFileName);
            new TclStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("proc geo2d_born_match", tcl);
            Assert.Contains("geo2d_born_match [list {2 5 6 3}] [list 1 2 3 4]", tcl);
            Assert.Contains("if {[info exists _geoUx($n)] && [info exists _geoUy($n)]}", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>阶段 0 就激活墙时，model basic 之后必须重新声明 timeSeries 1，且出现在第一个 pattern 之前。</summary>
    [Fact]
    public void Write_Stage0Wall_RedeclaresTimeSeriesBeforePattern()
    {
        var (p, mesh) = MiniTwoStage();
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
        input.Stages[0].ActiveStructs.Add(1);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_st0_wall_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclStagedWriter.ScriptFileName);
            new TclStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path).Replace("\r\n", "\n");
            AssertSeriesBeforePattern(tcl, "timeSeries Linear 1");
            Assert.Contains("ANALYZE_FAIL test=", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>每一处 model basic 到下一处 pattern Plain 之间都要有序列声明。</summary>
    private static void AssertSeriesBeforePattern(string tcl, string seriesLine)
    {
        var search = 0;
        var saw = false;
        while (true)
        {
            var mb = tcl.IndexOf("model basic", search, StringComparison.Ordinal);
            if (mb < 0) break;
            saw = true;
            var nextPat = tcl.IndexOf("pattern Plain", mb, StringComparison.Ordinal);
            Assert.True(nextPat > mb, "model basic 之后应有 pattern Plain");
            Assert.Contains(seriesLine, tcl.Substring(mb, nextPat - mb));
            search = mb + "model basic".Length;
        }
        Assert.True(saw);
    }

    private static ProjectData CloneMiniWithoutWater()
    {
        var (p, _) = MiniTwoStage();
        p.Materials[0].Permeability = 1e-5;
        return p;
    }

    /// <summary>
    /// Eur = 6e7 Pa、ν = 0.3、不开小应变。K0 材料行和重力基础材料行都用写出的字符串解析，G0 ≥ Gur。
    /// </summary>
    [Fact]
    public void Write_HsProps_G17_ParsedG0NotBelowGur()
    {
        var (p, mesh) = MiniTwoStage();
        var hs = p.Materials[0];
        hs.Type = "HardeningSoil";
        hs.E = null;
        hs.Nu = 0.3;
        hs.PropsJson = "{\"Eur\":6.0e7,\"nu\":0.3,\"useSmallStrain\":false,\"E50\":2.0e7}";
        p.Regions[1].MaterialId = 1;

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_st_g17_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var k0 = TclStagedWriter.BuildFromProject(p, mesh);
            Assert.Equal(TclGeostatic.Kind.K0, k0.Geostatic!.Effective);
            var k0Path = Path.Combine(dir, "k0.tcl");
            new TclStagedWriter().Write(k0, k0Path);
            AssertHsG0AtLeastGur(File.ReadAllText(k0Path));

            p.InitMethod = "gravity";
            var grav = TclStagedWriter.BuildFromProject(p, mesh);
            Assert.Equal(TclGeostatic.Kind.Gravity, grav.Geostatic!.Effective);
            var gravPath = Path.Combine(dir, "grav.tcl");
            new TclStagedWriter().Write(grav, gravPath);
            AssertHsG0AtLeastGur(File.ReadAllText(gravPath));
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    /// <summary>
    /// HS 与弹性同场、重力初始化：不写 InitialStateAnalysis，后续阶段位移减去阶段 0 基线。
    /// 弹性材料也不再包 wrapper，避免只保住 HS、把弹性阶段 0 应力留在会被 revert 清掉的路径上。
    /// </summary>
    [Fact]
    public void Write_HsGravity_OmitsInitialStateAnalysis_SubtractsStage0Disp()
    {
        var (p, mesh) = MiniTwoStage();
        p.InitMethod = "gravity";
        var hs = p.Materials[0];
        hs.Type = "HardeningSoil";
        hs.E = null;
        hs.Nu = 0.3;
        hs.PropsJson = "{\"Eur\":6.0e7,\"nu\":0.3,\"useSmallStrain\":false,\"E50\":2.0e7}";
        p.Materials.Add(new MaterialModel
        {
            Id = 2, Name = "el", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800
        });
        p.Regions[1].MaterialId = 2;

        var input = TclStagedWriter.BuildFromProject(p, mesh);
        Assert.True(input.HasHs);
        Assert.True(input.HasElastic);
        Assert.Equal(TclGeostatic.Kind.Gravity, input.Geostatic!.Effective);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_st_hsgrav_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclStagedWriter.ScriptFileName);
            new TclStagedWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.DoesNotContain("InitialStateAnalysis", tcl);
            Assert.Contains("nDMaterial HardeningSoil", tcl);
            Assert.Contains("nDMaterial ElasticIsotropic 2 ", tcl);
            Assert.Contains("element quad", tcl);
            Assert.Contains("element SSPquad", tcl);
            Assert.Contains("[nodeDisp $n 1] - $_geoUx($n)", tcl);
            Assert.Contains("[nodeDisp $n 2] - $_geoUy($n)", tcl);
            Assert.Contains("set _geoUx($n) [nodeDisp $n 1]", tcl);
            Assert.Contains("set _geoUy($n) [nodeDisp $n 2]", tcl);
            Assert.Contains("GRAVITY_DISP_BASELINE", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    /// <summary>从写出的 HardeningSoil 行解析 Eur、ν、G0，断言 G0 ≥ Eur/(2(1+ν))。</summary>
    private static void AssertHsG0AtLeastGur(string tcl)
    {
        var inv = CultureInfo.InvariantCulture;
        var found = false;
        foreach (var raw in tcl.Split('\n'))
        {
            var line = raw.Trim();
            if (!line.StartsWith("nDMaterial HardeningSoil ", StringComparison.Ordinal))
                continue;
            var tok = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            Assert.True(tok.Length >= 20, line);
            var eur = double.Parse(tok[5], inv);
            var nu = double.Parse(tok[10], inv);
            var g0 = double.Parse(tok[18], inv);
            var gur = eur / (2.0 * (1.0 + nu));
            Assert.True(g0 >= gur, $"G0 {g0.ToString("R", inv)} < Gur {gur.ToString("R", inv)} :: {line}");
            found = true;
        }
        Assert.True(found, "脚本里没有 nDMaterial HardeningSoil");
    }

    /// <summary>
    /// 水平地基加阶段 1 路堤。K0 分支要定义不带初应力的基础材料，
    /// 后填单元引用它，材料号小于 100000；阶段 0 单元仍用带初应力的材料。
    /// </summary>
    [Fact]
    public void Write_K0LaterFill_DefinesBaseMaterial()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_k0_fill_mat_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            AssertLaterFillMaterials(dir, "mc.tcl", MohrCoulombFill());
            AssertLaterFillMaterials(dir, "hs.tcl", HardeningSoilFill());
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    /// <summary>写出路堤脚本，核对每个单元材料号都有 nDMaterial，且单元 3 不播种 K0。</summary>
    private static void AssertLaterFillMaterials(
        string dir, string fileName, (ProjectData Project, MeshTablesData Mesh) model)
    {
        var input = TclStagedWriter.BuildFromProject(model.Project, model.Mesh);
        Assert.Equal(TclGeostatic.Kind.K0, input.Geostatic!.Effective);
        Assert.False(input.K0Field.ContainsKey(3));
        Assert.Contains(3, input.Stages[1].ActiveElements);
        var baseMid = (int)input.RegionMaterialId[2];
        Assert.True(baseMid < 100000);

        var path = Path.Combine(dir, fileName);
        new TclStagedWriter().Write(input, path);
        var defined = new HashSet<int>();
        var elements = new List<(int Etag, int Mid)>();
        foreach (var raw in File.ReadAllText(path).Split('\n'))
        {
            var line = raw.Trim();
            var tok = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tok.Length >= 3 && tok[0] == "nDMaterial")
            {
                defined.Add(int.Parse(tok[2], CultureInfo.InvariantCulture));
                continue;
            }
            if (tok.Length < 3 || tok[0] != "element") continue;
            if (tok[1] is not ("quad" or "SSPquad" or "tri31")) continue;
            var etag = int.Parse(tok[2], CultureInfo.InvariantCulture);
            int mid;
            if (tok[1] == "SSPquad")
                mid = int.Parse(tok[7], CultureInfo.InvariantCulture);
            else
            {
                var plane = Array.IndexOf(tok, "PlaneStrain");
                Assert.True(plane >= 0 && plane + 1 < tok.Length, line);
                mid = int.Parse(tok[plane + 1], CultureInfo.InvariantCulture);
            }
            elements.Add((etag, mid));
        }

        Assert.NotEmpty(elements);
        foreach (var (_, mid) in elements)
            Assert.Contains(mid, defined);
        var fill = elements.Where(e => e.Etag == 3).Select(e => e.Mid).ToList();
        Assert.NotEmpty(fill);
        Assert.All(fill, mid => Assert.Equal(baseMid, mid));
        Assert.Contains(elements, e => e.Etag is 1 or 2 && e.Mid >= 100000);

        var baseLine = File.ReadAllLines(path)
            .Select(l => l.Trim())
            .First(l => l.StartsWith($"nDMaterial ", StringComparison.Ordinal)
                        && l.Split(' ', StringSplitOptions.RemoveEmptyEntries)[2] == baseMid.ToString(CultureInfo.InvariantCulture));
        var baseTok = baseLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (baseTok[1] == "MohrCoulomb")
            Assert.Equal(9, baseTok.Length);
        else
        {
            Assert.Equal("HardeningSoil", baseTok[1]);
            Assert.Equal(20, baseTok.Length);
        }
    }

    /// <summary>摩尔-库仑水平地基，上方路堤只在阶段 1 激活。</summary>
    private static (ProjectData Project, MeshTablesData Mesh) MohrCoulombFill()
    {
        var (p, mesh) = LaterFillMesh();
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "MC", Type = "MohrCoulomb",
            E = 30e6, Nu = 0.3, Rho = 2000, C = 10e3, Phi = 30, Psi = 0
        });
        return (p, mesh);
    }

    /// <summary>纯硬化土水平地基，上方路堤只在阶段 1 激活。</summary>
    private static (ProjectData Project, MeshTablesData Mesh) HardeningSoilFill()
    {
        var (p, mesh) = LaterFillMesh();
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "HS", Type = "HardeningSoil", Rho = 2000, Nu = 0.3,
            PropsJson = """{"E50":3.0e7,"Eoed":3.0e7,"Eur":9.0e7,"m":0.5,"phi":30,"nu":0.3,"useSmallStrain":false}"""
        });
        return (p, mesh);
    }

    /// <summary>单元 1、2 为阶段 0 地基，单元 3 为阶段 1 路堤。两区共用材料 1。</summary>
    private static (ProjectData Project, MeshTablesData Mesh) LaterFillMesh()
    {
        var p = new ProjectData { AnalysisMode = "staged" };
        p.Regions.Add(new RegionModel { Id = 1, Name = "fdn", MaterialId = 1, MeshGroup = "fdn" });
        p.Regions.Add(new RegionModel { Id = 2, Name = "fill", MaterialId = 1, MeshGroup = "fill" });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
        p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "G", Type = "gravity", Gy = -9.81, Target = "*" });
        p.Stages.Add(new StageModel
        {
            Id = 10, Name = "初始", Seq = 0,
            Items = { new StageItemModel { StageId = 10, Kind = "group", TargetName = "fill", Action = "deactivate" } }
        });
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "填筑", Seq = 1,
            Items = { new StageItemModel { StageId = 11, Kind = "group", TargetName = "fill", Action = "activate" } }
        });
        var mesh = new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 2, Y = 0 },
                new MeshNodeRow { Id = 3, X = 2, Y = 1 },
                new MeshNodeRow { Id = 4, X = 0, Y = 1 },
                new MeshNodeRow { Id = 5, X = 4, Y = 0 },
                new MeshNodeRow { Id = 6, X = 4, Y = 1 },
                new MeshNodeRow { Id = 7, X = 2, Y = 3 },
                new MeshNodeRow { Id = 8, X = 0, Y = 2 },
            },
            Elements =
            {
                new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 },
                new MeshElementRow { Id = 2, ElemType = "quad", N1 = 2, N2 = 5, N3 = 6, N4 = 3, RegionId = 1 },
                new MeshElementRow { Id = 3, ElemType = "quad", N1 = 4, N2 = 3, N3 = 7, N4 = 8, RegionId = 2 },
            }
        };
        return (p, mesh);
    }

}
