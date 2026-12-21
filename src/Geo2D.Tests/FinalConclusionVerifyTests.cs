using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 逐条核对《施工阶段求解行为最终结论》。断言的是当前写出结果，不跑 OpenSees。
/// </summary>
public class FinalConclusionVerifyTests
{
    /// <summary>2.1 勾选后写基线，位移文件减去这组基线。</summary>
    [Fact]
    public void S21_GeneralResetDisp_WritesBaseline_OutputKeepsNodeDisp()
    {
        var (p, mesh) = Elastic();
        p.Stages[1].ResetDisp = true;
        var on = Norm(WriteStaged(TclStagedWriter.BuildFromProject(p, mesh)));
        p.Stages[1].ResetDisp = false;
        var off = Norm(WriteStaged(TclStagedWriter.BuildFromProject(p, mesh)));

        Assert.Contains("STAGE_RESET_DISP", on);
        Assert.Contains("set _rstUx($n) [nodeDisp $n 1]", on);
        Assert.Contains("_ux - $_rstUx", on);
        Assert.DoesNotContain("STAGE_RESET_DISP", off);
        Assert.DoesNotContain("_rstUx", off);
        Assert.DoesNotContain("\nreset\n", on);
    }

    /// <summary>2.1 硬化土混区的重力基线先减 _geo，再减位移清零基线。</summary>
    [Fact]
    public void S21_HsElasticGravityBaseline_SubtractsGeo_NotReset()
    {
        var (p, mesh) = Elastic();
        p.Materials.Add(new MaterialModel
        {
            Id = 2, Name = "hs", Type = "HardeningSoil", Rho = 1800,
            PropsJson = HsProps,
        });
        p.Regions[1].MaterialId = 2;
        p.Stages[1].ResetDisp = true;
        var tcl = Norm(WriteStaged(TclStagedWriter.BuildFromProject(p, mesh)));
        var seg = Slice(tcl, "STAGE_BEGIN=1:");
        var disp = seg[seg.IndexOf("set fp [open", StringComparison.Ordinal)..];
        Assert.Contains("_geoUx", disp);
        Assert.Contains("_ux - $_rstUx", disp);
    }

    /// <summary>2.2 硬化土勾选位移清零只改位移参考；水平 K0 的 reset 与字段无关。</summary>
    [Fact]
    public void S22_HsResetDisp_DoesNotChangeScript_ResetComesFromK0()
    {
        var (p, mesh) = Hs();
        var off = Norm(WriteHs(TclHsStagedWriter.BuildFromProject(p, mesh)));
        p.Stages[1].ResetDisp = true;
        var onInput = TclHsStagedWriter.BuildFromProject(p, mesh);
        Assert.True(onInput.Stages[1].ResetDisp);
        var on = Norm(WriteHs(onInput));
        Assert.NotEqual(off, on);
        Assert.Contains("STAGE_RESET_DISP", on);
        Assert.Contains("_ux - $_rstUx", on);
        Assert.DoesNotContain("STAGE_RESET_DISP", off);
        Assert.Contains("\nreset\n", off);
        Assert.Contains("\nreset\n", on);
        Assert.Contains("puts $fp \"$n 0.0 0.0\"", on);
    }

    /// <summary>2.3 硬化土标记顺序，以及一般路径 STAGE_BEGIN 在分析之前。</summary>
    [Fact]
    public void S23_MarkerOrder()
    {
        var (p, mesh) = Hs();
        var tcl = Norm(WriteHs(TclHsStagedWriter.BuildFromProject(p, mesh)));
        var s0 = Slice(tcl, "STAGE_SOLVE=0:");
        var s1 = Slice(tcl, "STAGE_SOLVE=1:");
        Assert.Contains(@"STAGE_SOLVE=0:\u521d\u59cb test=NormDispIncr tol=0.0001 iter=100", s0);
        Assert.True(Index(s0, "STAGE_SOLVE=0:") < Index(s0, "set ok [analyze"));
        Assert.True(Index(s0, "set ok [analyze") < Index(s0, "STAGE_BEGIN=0:"));
        Assert.True(Index(s0, "STAGE_BEGIN=0:") < Index(s0, "open \"hs_stage_0_disp.out\""));

        Assert.DoesNotContain("loadConst", s1);
        Assert.True(Index(s1, "EXC_DEACTIVATE") < Index(s1, "setTime 0.0"));
        Assert.True(Index(s1, "setTime 0.0") < Index(s1, "pattern Plain"));
        Assert.True(Index(s1, "EXC_DEACTIVATE") < Index(s1, "pattern Plain"));

        var (quietP, quietMesh) = Hs();
        quietP.Regions.RemoveAt(1);
        quietP.Stages[1].Items.Clear();
        quietMesh.Elements.RemoveAll(e => e.RegionId == 2);
        var quiet = Norm(WriteHs(TclHsStagedWriter.BuildFromProject(quietP, quietMesh)));
        var q1 = Slice(quiet, "STAGE_SOLVE=1:");
        Assert.Contains("loadConst -time 0.0", q1);
        Assert.True(Index(q1, "loadConst -time 0.0") < Index(q1, "STAGE_BEGIN=1:"));
        Assert.DoesNotContain("set ok [analyze", q1);
        Assert.DoesNotContain("EXC_DEACTIVATE", q1);

        var (gP, gMesh) = Elastic();
        var general = Norm(WriteStaged(TclStagedWriter.BuildFromProject(gP, gMesh)));
        Assert.True(Index(general, "STAGE_BEGIN=0:") < Index(general, "set ok [analyze"));
        Assert.True(Index(general, "STAGE_BEGIN=0:") < Index(general, "EXC_DEACTIVATE"));
    }

    /// <summary>2.4 试算不带阶段末应力，边压与几何点荷载落不上，节点号和包围盒点力仍在。</summary>
    [Fact]
    public void S24_SrmTrial_DropsEdgeAndPointGeometry_KeepsNodalForces_NoInitStress()
    {
        var (p, mesh) = Elastic();
        mesh.EdgeSegs.Add(new MeshEdgeSegRow { Id = 1, N1 = 4, N2 = 3, GeoEdgeId = 1, Seq = 0 });
        p.Points.Add(new GeoPoint { Id = 9, X = 0, Y = 1 });
        p.Loads.Add(new LoadModel
        {
            Id = 2, Name = "edge", Type = "edge_pressure", Target = "E1", Q1 = 1000, Direction = "x", Dx = 1, Dy = 0,
        });
        p.Loads.Add(new LoadModel
        {
            Id = 3, Name = "surcharge", Type = "surcharge", Target = "E1", Q1 = 500, Direction = "x", Dx = 1, Dy = 0,
        });
        p.Loads.Add(new LoadModel
        {
            Id = 4, Name = "hydro", Type = "hydrostatic", Target = "E1", WaterY = 2, GammaW = 1000,
        });
        p.Loads.Add(new LoadModel { Id = 5, Name = "n", Type = "point_force", Target = "N2", Fx = 111 });
        p.Loads.Add(new LoadModel { Id = 6, Name = "p", Type = "point_force", Target = "P9", Fx = 222 });
        p.Loads.Add(new LoadModel
        {
            Id = 7, Name = "box", Type = "point_force", Target = "BOX", Fx = 333,
            BoxX0 = 0.9, BoxY0 = 0.9, BoxX1 = 1.1, BoxY1 = 1.1,
        });
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "edgeFix", Target = "E1", Type = "fixed" });
        p.Constraints.Add(new ConstraintModel { Id = 2, Name = "pointFix", Target = "P9", Type = "fixed" });
        p.Stages[1].Srm = true;

        var states = StageService.States(p, p.Stages);
        Assert.DoesNotContain(5L, states[0].Loads);
        Assert.DoesNotContain(7L, states[0].Loads);

        var active = new HashSet<int> { 1 };
        var sub = StagedSrmCoupling.FilterMesh(mesh, active);
        Assert.NotEmpty(sub.EdgeSegs);
        Assert.Equal(4, sub.Nodes.Count);

        var keptLoads = new HashSet<long> { 5, 7 };
        var trial = StagedSrmCoupling.CloneForTrial(p, 1.2, new HashSet<long>(), keptLoads, new HashSet<long>());
        Assert.Equal("static", trial.AnalysisMode);
        Assert.NotEmpty(trial.Points);
        Assert.Equal(3, trial.Loads.Count);
        Assert.Empty(trial.Constraints);
        Assert.NotSame(p.Materials[0], trial.Materials[0]);
        Assert.Same(p.Loads[0], trial.Loads[0]);

        var full = TclElasticStaticWriter.BuildFromProject(p, mesh);
        var slim = TclElasticStaticWriter.BuildFromProject(trial, sub);
        Assert.Equal(111, slim.LoadsFx[2], 6);
        Assert.Equal(333, slim.LoadsFx[3], 6);
        Assert.False(slim.LoadsFx.TryGetValue(4, out var fx4) && Math.Abs(fx4) > 1);
        Assert.True(full.LoadsFx[4] > 222);
        Assert.True(full.LoadsFy.Values.Any(v => Math.Abs(v) > 1));
        Assert.True(slim.LoadsFy.Values.Any(v => v < 0));
        Assert.Equal(1, full.Fix[4].FixUy);
        Assert.Equal(1, full.Fix[3].FixUy);
        Assert.Equal(0, slim.Fix[4].FixUy);
        Assert.Equal(0, slim.Fix[3].FixUy);

        var edgeTrial = StagedSrmCoupling.CloneForTrial(p, 1.2, new HashSet<long>(), new HashSet<long> { 2 }, new HashSet<long>());
        var edgeIn = TclElasticStaticWriter.BuildFromProject(edgeTrial, sub);
        Assert.True(edgeIn.LoadsFx[4] > 1);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_final_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var name = "trial_" + 1.2.ToString("0.######", CultureInfo.InvariantCulture).Replace(".", "p") + ".tcl";
            var path = Path.Combine(dir, name);
            new TclElasticStaticWriter().Write(slim, path);
            var tcl = Norm(File.ReadAllText(path));
            Assert.Equal("trial_1p2.tcl", name);
            Assert.Contains(" load ", tcl);
            Assert.DoesNotContain("initStress", tcl);
            Assert.Matches(@"element SSPquad 1 1 2 3 4 1 PlaneStrain 1\n", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        var staged = Norm(WriteStaged(TclStagedWriter.BuildFromProject(p, mesh)));
        Assert.Matches(@"element SSPquad 1 1 2 3 4 1 PlaneStrain 1 -?\d", staged);

        var hsTrial = StagedSrmCoupling.CloneForTrial(Hs().Project, 1.5, new HashSet<long>());
        var hsMesh = Hs().Mesh;
        var hsIn = TclHsStaticWriter.BuildFromProject(hsTrial, hsMesh);
        var hsTcl = Norm(WriteRaw(path => new TclHsStaticWriter().Write(hsIn, path)));
        var mat = hsTcl.Split('\n').First(l => l.StartsWith("nDMaterial HardeningSoil ", StringComparison.Ordinal));
        Assert.Equal(20, mat.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);

        var mc = Elastic();
        mc.Project.Materials[0].Type = "MohrCoulomb";
        mc.Project.Materials[0].C = 20e3;
        mc.Project.Materials[0].Phi = 30;
        mc.Project.Materials[0].Psi = 0;
        var mcIn = TclDpStaticWriter.BuildFromProject(
            StagedSrmCoupling.CloneForTrial(mc.Project, 1.1, new HashSet<long>()), mc.Mesh);
        var mcTcl = Norm(WriteRaw(path => new TclDpStaticWriter().Write(mcIn, path)));
        Assert.Matches(@"nDMaterial MohrCoulomb 1 \S+ \S+ \S+ \S+ \S+ \S+\n", mcTcl);
    }

    /// <summary>2.4 有激活构件时试算先因缺模板失败；模板还在且边段为空时才报未知几何边。</summary>
    [Fact]
    public void S24_ActiveStruct_MissingTemplate_BeforeUnknownEdge()
    {
        var (p, mesh) = Elastic();
        p.StructMembers.Add(new StructMember { Id = 7, Name = "W", TemplateId = 99, EdgesJson = "[1]" });
        var trial = StagedSrmCoupling.CloneForTrial(p, 1.0, new HashSet<long> { 7 });
        var missing = Assert.Throws<InvalidOperationException>(() => TclElasticStaticWriter.BuildFromProject(trial, mesh));
        Assert.Contains("缺模板 TemplateId=99", missing.Message);
        Assert.DoesNotContain("未知几何边", missing.Message);

        p.StructTemplates.Add(new StructTemplate
        {
            Id = 99, Name = "tr", Type = "strut", Element = "truss", E = 2e11, A = 0.01,
        });
        var copied = StagedSrmCoupling.CloneForTrial(p, 1.0, new HashSet<long> { 7 });
        var unknown = Assert.Throws<InvalidOperationException>(() => TclElasticStaticWriter.BuildFromProject(copied, mesh));
        Assert.Contains("未知几何边 E1", unknown.Message);
        Assert.DoesNotContain("缺模板", unknown.Message);
    }

    /// <summary>2.4 初始折减系数不收敛时先向下找。</summary>
    [Fact]
    public void S24_Search_StepsDownBeforeIncreasing()
    {
        var cfg = new StagedSrmCoupling.Cfg
        {
            InitialFactor = 1.0, FactorIncrement = 0.25, Resolution = 0.05, MaxFactor = 2.0,
        };
        var seen = new List<double>();
        var result = StagedSrmCoupling.Search(cfg, srf =>
        {
            seen.Add(srf);
            return srf <= 0.5 + 1e-12;
        }, 0, "cut", 1);
        Assert.Equal(new[] { 1.0, 0.75, 0.5 }, seen.Take(3));
        Assert.NotNull(result.Fs);
        Assert.InRange(result.Fs!.Value, 0.5, 0.75);
    }

    /// <summary>2.5 换材料记在累计状态里，两条施工阶段脚本仍用原区域材料。</summary>
    [Fact]
    public void S25_ChangeMat_Recorded_NotWritten()
    {
        var (p, mesh) = Elastic();
        p.Materials.Add(new MaterialModel
        {
            Id = 2, Name = "other", Type = "ElasticIsotropic", E = 1e6, Nu = 0.2, Rho = 1600,
        });
        p.Stages[1].Items.Add(new StageItemModel
        {
            StageId = 11, Kind = "change_mat", TargetId = 1, Action = "activate", Value = 2,
        });
        var states = StageService.States(p, p.Stages);
        Assert.Equal(2, states[1].ChangeMat[1]);
        Assert.Empty(states[0].ChangeMat);
        var tcl = Norm(WriteStaged(TclStagedWriter.BuildFromProject(p, mesh)));
        Assert.Contains("nDMaterial ElasticIsotropic 1 ", tcl);
        Assert.Contains("GRAVITY_DISP_BASELINE", tcl);
        Assert.DoesNotContain("ElasticIsotropic 2 ", tcl);
        Assert.DoesNotContain("100002", tcl);

        var (hsP, hsMesh) = Hs();
        hsP.Materials.Add(new MaterialModel
        {
            Id = 2, Name = "other", Type = "HardeningSoil", Rho = 1600, PropsJson = HsProps,
        });
        hsP.Stages[1].Items.Add(new StageItemModel
        {
            StageId = 11, Kind = "change_mat", TargetId = 1, Action = "activate", Value = 2,
        });
        var hsTcl = Norm(WriteHs(TclHsStagedWriter.BuildFromProject(hsP, hsMesh)));
        Assert.DoesNotContain("HardeningSoil 2 ", hsTcl);
        Assert.Contains("nDMaterial HardeningSoil 100000 ", hsTcl);
    }

    /// <summary>2.6 混自由度且工况无显式准则时写出 MixedTestLine；用户写了工况准则或非混自由度时仍用工况准则。</summary>
    [Fact]
    public void S26_ProductPaths_UseMixedTestLine_WhenNoExplicitCriterion()
    {
        var (readTest, readTol, readIter) = TclConvergence.Read(new ProjectData());
        var gated = TclMixedDof.TestLine(new TclStructElems.Plan(), null, null, null);
        Assert.Equal(TclMixedDof.DispIncrTestLine, gated);
        var withCase = TclMixedDof.TestLine(null, readTest, readTol, readIter);
        Assert.Equal("test NormDispIncr 0.0001 100 0", withCase);
        Assert.NotEqual(TclMixedDof.MixedTestLine, withCase);

        var (p, mesh) = Elastic();
        AddWall(p);
        p.Stages[1].Items.Add(new StageItemModel { StageId = 11, Kind = "struct", TargetId = 1, Action = "activate" });
        var staged = Norm(WriteStaged(TclStagedWriter.BuildFromProject(p, mesh)));
        Assert.Contains(TclMixedDof.MixedTestLine, staged);
        Assert.Contains("test NormDispIncr 0.0001 100 0", staged);

        var elasticStatic = Norm(WriteRaw(path =>
            new TclElasticStaticWriter().Write(TclElasticStaticWriter.BuildFromProject(p, mesh), path)));
        Assert.Contains(TclMixedDof.MixedTestLine, elasticStatic);
        Assert.DoesNotContain("test NormDispIncr 0.0001 100 0", elasticStatic);

        p.Materials[0].Type = "MohrCoulomb";
        p.Materials[0].C = 10e3;
        p.Materials[0].Phi = 25;
        p.Materials[0].Psi = 0;
        var mcStatic = Norm(WriteRaw(path =>
            new TclDpStaticWriter().Write(TclDpStaticWriter.BuildFromProject(p, mesh), path)));
        Assert.Contains(TclMixedDof.MixedTestLine, mcStatic);
        Assert.DoesNotContain("test NormDispIncr 0.0001 100 0", mcStatic);

        var (mix, mixMesh) = Elastic();
        mix.Materials.Add(new MaterialModel
        {
            Id = 2, Name = "hs", Type = "HardeningSoil", Rho = 1800, PropsJson = HsProps,
        });
        mix.Regions[1].MaterialId = 2;
        AddWall(mix);
        var mixed = Norm(WriteRaw(path =>
            new TclMixedStaticWriter().Write(TclMixedStaticWriter.BuildFromProject(mix, mixMesh), path)));
        Assert.Contains(TclMixedDof.MixedTestLine, mixed);
        Assert.DoesNotContain("test NormDispIncr 0.0001 100 0", mixed);

        var (hsP, hsMesh) = Hs();
        AddWall(hsP);
        hsP.Stages[1].Items.Add(new StageItemModel { StageId = 11, Kind = "struct", TargetId = 1, Action = "activate" });
        var hs = Norm(WriteHs(TclHsStagedWriter.BuildFromProject(hsP, hsMesh)));
        Assert.Contains(TclMixedDof.MixedTestLine, hs);
        Assert.Contains("test NormDispIncr 0.0001 100 0", hs);
        Assert.Contains(TclMixedDof.PenaltyLine, hs);
    }

    /// <summary>3 空步数：摩尔-库仑 50，弹性 1，硬化土后续阶段 8。</summary>
    [Fact]
    public void S3_DefaultSteps()
    {
        var (eP, eMesh) = Elastic();
        var elastic = TclStagedWriter.BuildFromProject(eP, eMesh);
        Assert.Equal(1, elastic.Stages[0].NSteps);
        Assert.Contains("set ok [analyze 1]", Norm(WriteStaged(elastic)));

        var (mP, mMesh) = Elastic();
        mP.Materials[0].Type = "MohrCoulomb";
        mP.Materials[0].C = 10e3;
        mP.Materials[0].Phi = 20;
        mP.Materials[0].Psi = 0;
        var mc = TclStagedWriter.BuildFromProject(mP, mMesh);
        Assert.All(mc.Stages, s => Assert.Equal(50, s.NSteps));
        Assert.Contains("set ok [analyze 50]", Norm(WriteStaged(mc)));

        var hs = TclHsStagedWriter.BuildFromProject(Hs().Project, Hs().Mesh);
        Assert.Equal(8, hs.Stages[1].NSteps);
        Assert.Contains("set ok [analyze 8]", Norm(WriteHs(hs)));

        var stagedSrc = File.ReadAllText(Src("Geo2D.App", "Services", "Tcl", "TclStagedWriter.cs"));
        var stageSrc = File.ReadAllText(Src("Geo2D.App", "Models", "StageModels.cs"));
        Assert.Contains("摩尔-库仑默认 50 子步", stagedSrc);
        Assert.Contains("摩尔-库仑 50 步", stageSrc);
        Assert.Contains("?50:1", stagedSrc.Replace(" ", ""));
    }

    /// <summary>3 坡道因子从 1 收到 0，节点力是残差反号。</summary>
    [Fact]
    public void S3_RampFactor_StartsAtOne()
    {
        var tcl = Norm(WriteHs(TclHsStagedWriter.BuildFromProject(Hs().Project, Hs().Mesh)));
        Assert.Contains("timeSeries Path $seriesTag -time 0.0 1.0 1.0e12 -values 1.0 0.0 0.0", tcl);
        Assert.Contains("set bx [expr {-1.0 * $_relx($n)}]", tcl);
        var src = File.ReadAllText(Src("Geo2D.App", "Services", "Tcl", "TclStageRamp.cs"));
        Assert.Contains("因子为 1 时抵消拓扑残差，因子收到 0 时放完", src);
    }

    /// <summary>硬化土施工阶段脚本写出塑性文件，一般路径同样写出。</summary>
    [Fact]
    public void S3_HsScript_WritesPlasticFile()
    {
        var hs = Norm(WriteHs(TclHsStagedWriter.BuildFromProject(Hs().Project, Hs().Mesh)));
        Assert.Contains("hs_stage_0_plastic.out", hs);
        Assert.Equal("hs_stage_0_plastic.out", TclHsStagedWriter.PlasticOutName(0));
        var general = Norm(WriteStaged(TclStagedWriter.BuildFromProject(Elastic().Project, Elastic().Mesh)));
        Assert.Contains("stage_0_plastic.out", general);
        var solve = File.ReadAllText(Src("Geo2D.App", "Services", "Solve", "HsStagedCsharpSolve.cs"));
        Assert.Contains("PlasticOutName", solve);
        Assert.Contains("File.Exists(plasticPath)", solve);
    }

    /// <summary>3 全零位移：斜坡两条路径都跳过；阶段 0 有节点外力或强制位移时也走 NilStep，不写全零。</summary>
    [Fact]
    public void S3_Stage0ZeroDisp_NilStepConditions()
    {
        var level = Mc();
        var levelIn = TclStagedWriter.BuildFromProject(level.Project, level.Mesh);
        Assert.False(levelIn.Geostatic!.NilStep);
        Assert.Contains("puts $fp \"$n 0.0 0.0\"", Norm(WriteStaged(levelIn)));

        var slope = Mc();
        slope.Mesh.Nodes[2].Y = 3;
        slope.Mesh.Nodes[3].Y = 1;
        var slopeIn = TclStagedWriter.BuildFromProject(slope.Project, slope.Mesh);
        Assert.True(slopeIn.Geostatic!.NilStep);
        Assert.DoesNotContain("puts $fp \"$n 0.0 0.0\"", Norm(WriteStaged(slopeIn)));

        var loaded = Mc();
        loaded.Project.Loads.Add(new LoadModel { Id = 2, Name = "p", Type = "point_force", Target = "N3", Fx = 100 });
        loaded.Project.Stages[0].Items.Add(new StageItemModel
        {
            StageId = 10, Kind = "load", TargetId = 2, Action = "activate",
        });
        var loadedIn = TclStagedWriter.BuildFromProject(loaded.Project, loaded.Mesh);
        Assert.False(loadedIn.Geostatic!.NilStep);
        var loadedTcl = Norm(WriteStaged(loadedIn));
        Assert.DoesNotContain("puts $fp \"$n 0.0 0.0\"", loadedTcl);
        Assert.Contains("K0_NIL_STEP", loadedTcl);

        var hsSlope = Hs();
        hsSlope.Mesh.Nodes[2].Y = 3;
        hsSlope.Mesh.Nodes[3].Y = 1;
        Assert.DoesNotContain("puts $fp \"$n 0.0 0.0\"",
            Norm(WriteHs(TclHsStagedWriter.BuildFromProject(hsSlope.Project, hsSlope.Mesh))));

        var hsLoad = Hs();
        hsLoad.Project.Loads.Add(new LoadModel { Id = 2, Name = "p", Type = "point_force", Target = "N3", Fx = 100 });
        hsLoad.Project.Stages[0].Items.Add(new StageItemModel
        {
            StageId = 10, Kind = "load", TargetId = 2, Action = "activate",
        });
        var hsLoaded = Norm(WriteHs(TclHsStagedWriter.BuildFromProject(hsLoad.Project, hsLoad.Mesh)));
        Assert.DoesNotContain("puts $fp \"$n 0.0 0.0\"", hsLoaded);
        Assert.DoesNotContain("\nreset\n", hsLoaded);
    }

    /// <summary>3 硬化土无变化的后续阶段不分析；一般路径每个阶段都分析。</summary>
    [Fact]
    public void S3_AnalyzeOnlyWhenHsStageChanges()
    {
        var (p, mesh) = Hs();
        p.Regions.RemoveAt(1);
        p.Stages[1].Items.Clear();
        mesh.Elements.RemoveAll(e => e.Id == 2);
        var hs = Norm(WriteHs(TclHsStagedWriter.BuildFromProject(p, mesh)));
        Assert.Contains("set ok [analyze", Slice(hs, "STAGE_SOLVE=0:"));
        Assert.DoesNotContain("set ok [analyze", Slice(hs, "STAGE_SOLVE=1:"));

        var general = Norm(WriteStaged(TclStagedWriter.BuildFromProject(Elastic().Project, Elastic().Mesh)));
        Assert.Equal(2, Regex.Matches(general, @"set ok \[analyze").Count);
    }

    /// <summary>两个写出器都应指出缺失模板的构件及模板编号。</summary>
    [Fact]
    public void S3_ErrorText_IsTwoStructSentences()
    {
        var (p, mesh) = Elastic();
        p.Stages.Clear();
        var noStage = Assert.Throws<InvalidOperationException>(() => TclStagedWriter.BuildFromProject(p, mesh));
        Assert.Equal("工程无施工阶段，无法组装 staged Tcl。", noStage.Message);

        var (hsP, hsMesh) = Hs();
        hsP.Stages.Clear();
        var noHs = Assert.Throws<InvalidOperationException>(() => TclHsStagedWriter.BuildFromProject(hsP, hsMesh));
        Assert.Equal("工程无施工阶段，无法组装 HS staged Tcl。", noHs.Message);

        var (bad, badMesh) = Hs();
        bad.Materials[0].Type = "ElasticIsotropic";
        bad.Materials[0].E = 1e7;
        bad.Materials[0].Nu = 0.3;
        var mix = Assert.Throws<InvalidOperationException>(() => TclHsStagedWriter.BuildFromProject(bad, badMesh));
        Assert.Contains("非 HardeningSoil；HS staged 要求全土 HS。", mix.Message);

        var (g, gMesh) = Elastic();
        g.StructMembers.Add(new StructMember { Id = 1, Name = "W", TemplateId = 9 });
        var staged = Assert.Throws<InvalidOperationException>(() => TclStagedWriter.BuildFromProject(g, gMesh));
        Assert.Contains("构件 W(id=1) 缺模板 TemplateId=9", staged.Message);

        var (h, hMesh) = Hs();
        h.StructMembers.Add(new StructMember { Id = 1, Name = "W", TemplateId = 9 });
        var hs = Assert.Throws<InvalidOperationException>(() => TclHsStagedWriter.BuildFromProject(h, hMesh));
        Assert.Equal(staged.Message, hs.Message);
    }

    /// <summary>3 环境变量门禁在进入施工阶段求解之前，网格过滤在求解函数内部。</summary>
    [Fact]
    public void S3_GuardPrecedesMeshFilter()
    {
        var main = File.ReadAllText(Src("Geo2D.App", "ViewModels", "MainViewModel.cs"));
        var body = main[(main.IndexOf("private async Task<bool> RunScriptAsync", StringComparison.Ordinal))..];
        var guard = body.IndexOf("RetiredBackendGuard.ThrowIfRetired()", StringComparison.Ordinal);
        var staged = body.IndexOf("StagedCsharpSolve.RunAsync", StringComparison.Ordinal);
        var hs = body.IndexOf("HsStagedCsharpSolve.RunAsync", StringComparison.Ordinal);
        Assert.True(guard >= 0 && guard < staged && guard < hs);

        var solver = File.ReadAllText(Src("Geo2D.App", "Services", "Solve", "StagedCsharpSolve.cs"));
        var run = solver[(solver.IndexOf("public static async Task RunAsync", StringComparison.Ordinal))..];
        var load = run.IndexOf("LoadMeshTables", StringComparison.Ordinal);
        var filter = run.IndexOf("AnalysisSolveFilter.Apply", StringComparison.Ordinal);
        Assert.True(load >= 0 && load < filter);
        Assert.DoesNotContain("ThrowIfRetired", solver);

        var hsSolver = File.ReadAllText(Src("Geo2D.App", "Services", "Solve", "HsStagedCsharpSolve.cs"));
        Assert.Contains("AnalysisSolveFilter.Apply", hsSolver);
        Assert.DoesNotContain("ThrowIfRetired", hsSolver);
    }

    const string HsProps = """{"E50":3.0e7,"Eoed":3.0e7,"Eur":9.0e7,"m":0.5,"c":1000,"phi":30,"psi":0,"nu":0.2,"pref":1.0e5}""";

    /// <summary>弹性两阶段：右侧单元在第二阶段挖除。</summary>
    private static (ProjectData Project, MeshTablesData Mesh) Elastic() => Box("ElasticIsotropic");

    /// <summary>摩尔-库仑两阶段，几何与弹性算例相同。</summary>
    private static (ProjectData Project, MeshTablesData Mesh) Mc()
    {
        var (p, mesh) = Elastic();
        p.Materials[0].Type = "MohrCoulomb";
        p.Materials[0].C = 20e3;
        p.Materials[0].Phi = 30;
        p.Materials[0].Psi = 0;
        return (p, mesh);
    }

    /// <summary>全土硬化土两阶段。</summary>
    private static (ProjectData Project, MeshTablesData Mesh) Hs()
    {
        var (p, mesh) = Box("HardeningSoil");
        p.Materials[0].PropsJson = HsProps;
        p.Materials[0].E = null;
        p.Materials[0].Nu = null;
        return (p, mesh);
    }

    /// <summary>两个正方形单元。节点 1–4 为左侧，5、6 补右侧。</summary>
    private static (ProjectData Project, MeshTablesData Mesh) Box(string soilType)
    {
        var p = new ProjectData { AnalysisMode = "staged" };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = soilType, E = 30e6, Nu = 0.3, Rho = 1800,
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
            Items = { new StageItemModel { StageId = 11, Kind = "group", TargetName = "exc", Action = "deactivate" } },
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
            },
        };
        return (p, mesh);
    }

    /// <summary>沿左侧网格边放一道地连墙。</summary>
    private static void AddWall(ProjectData p)
    {
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "wall", Type = "wall", E = 30e9, T = 0.8, Interface = "bonded",
        });
        p.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "W1", TemplateId = 1,
            ChainJson = System.Text.Json.JsonSerializer.Serialize(new[] { new[] { 0.0, 0.0 }, new[] { 0.0, 1.0 } }),
        });
    }

    /// <summary>写出一般路径脚本并读回。</summary>
    private static string WriteStaged(TclStagedWriter.Input input) =>
        WriteRaw(path => new TclStagedWriter().Write(input, path));

    /// <summary>写出硬化土施工阶段脚本并读回。</summary>
    private static string WriteHs(TclHsStagedWriter.Input input) =>
        WriteRaw(path => new TclHsStagedWriter().Write(input, path));

    /// <summary>在临时目录写出一份脚本。</summary>
    private static string WriteRaw(Action<string> write)
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_final_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "out.tcl");
            write(path);
            return File.ReadAllText(path);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>统一成换行符 \n。</summary>
    private static string Norm(string s) => s.Replace("\r\n", "\n");

    /// <summary>从锚点切到下一条 STAGE_SOLVE。</summary>
    private static string Slice(string tcl, string anchor)
    {
        var start = Index(tcl, anchor);
        var next = tcl.IndexOf("STAGE_SOLVE=", start + anchor.Length, StringComparison.Ordinal);
        return next >= 0 ? tcl[start..next] : tcl[start..];
    }

    /// <summary>找不到锚点时直接失败。</summary>
    private static int Index(string tcl, string anchor)
    {
        var i = tcl.IndexOf(anchor, StringComparison.Ordinal);
        Assert.True(i >= 0, "缺少 " + anchor);
        return i;
    }

    /// <summary>从测试输出目录向上找到 src 下的源文件。</summary>
    private static string Src(params string[] parts)
    {
        var dir = new DirectoryInfo(typeof(FinalConclusionVerifyTests).Assembly.Location);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Geo2D.Tests.csproj")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.GetFullPath(Path.Combine(new[] { dir!.FullName, ".." }.Concat(parts).ToArray()));
    }
}
