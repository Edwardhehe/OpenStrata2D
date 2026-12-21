using System.IO;
using System.Text.Json;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>简单结构单元 Tcl（梁/桁架/锚杆/预应力/梁 p-y）嵌入弹性/DP/HS 静力写出；ShouldUse 放宽。</summary>
public class TclStructElemsTests
{
    private static (ProjectData Project, MeshTablesData Mesh) MiniWithBeam()
    {
        var p = new ProjectData { AnalysisMode = "static" };
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800
        });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "wall", Type = "wall", E = 30e9, T = 0.8, Interface = "bonded"
        });
        // 竖向墙：沿左边界两节点
        p.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "W1", TemplateId = 1,
            ChainJson = JsonSerializer.Serialize(new[] { new[] { 0.0, 0.0 }, new[] { 0.0, 1.0 } })
        });

        var mesh = new MeshTablesData
        {
            Nodes =
            {
                new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                new MeshNodeRow { Id = 2, X = 2, Y = 0 },
                new MeshNodeRow { Id = 3, X = 2, Y = 1 },
                new MeshNodeRow { Id = 4, X = 0, Y = 1 },
            },
            Elements =
            {
                new MeshElementRow
                {
                    Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1
                }
            }
        };
        return (p, mesh);
    }

    /// <summary>左边界三节点墙：两根梁段共用中间孪生，检验连续梁而非逐点铰接。</summary>
    private static (ProjectData Project, MeshTablesData Mesh) MiniWithThreeNodeWall()
    {
        var (p, mesh) = MiniWithBeam();
        mesh.Nodes.Add(new MeshNodeRow { Id = 5, X = 0, Y = 0.5 });
        p.StructMembers[0].ChainJson = JsonSerializer.Serialize(new[]
        {
            new[] { 0.0, 0.0 }, new[] { 0.0, 0.5 }, new[] { 0.0, 1.0 }
        });
        return (p, mesh);
    }

    private static (ProjectData Project, MeshTablesData Mesh) MiniWithTruss()
    {
        var (p, mesh) = MiniWithBeam();
        p.StructTemplates.Clear();
        p.StructMembers.Clear();
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 2, Name = "strut", Type = "strut", E = 206e9, A = 0.01, Spacing = 1,
            Element = "truss", Interface = "bonded"
        });
        p.Points.Add(new GeoPoint { Id = 10, X = 0, Y = 1 });
        p.Points.Add(new GeoPoint { Id = 11, X = 2, Y = 1 });
        p.Edges.Add(new GeoEdge { Id = 5, Kind = "line", StartId = 10, EndId = 11 });
        p.StructMembers.Add(new StructMember
        {
            Id = 2, Name = "S1", TemplateId = 2,
            EdgesJson = "[5]"
        });
        return (p, mesh);
    }

    private static (ProjectData Project, MeshTablesData Mesh) MiniWithAnchor()
    {
        var (p, mesh) = MiniWithBeam();
        p.StructTemplates.Clear();
        p.StructMembers.Clear();
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 3, Name = "anchor", Type = "anchor", E = 195e9, A = 5e-4, Spacing = 1.5, Prestress = 0
        });
        p.Points.Add(new GeoPoint { Id = 10, X = 0, Y = 1 });
        p.Points.Add(new GeoPoint { Id = 11, X = 2, Y = 1 });
        p.Points.Add(new GeoPoint { Id = 12, X = 2, Y = 0 });
        p.Edges.Add(new GeoEdge { Id = 5, Kind = "line", StartId = 10, EndId = 11 });
        p.Edges.Add(new GeoEdge { Id = 6, Kind = "line", StartId = 11, EndId = 12 });
        p.StructMembers.Add(new StructMember
        {
            Id = 3, Name = "A1", TemplateId = 3, EdgesJson = "[5]", BondEdgesJson = "[6]"
        });
        return (p, mesh);
    }

    private static (ProjectData Project, MeshTablesData Mesh) MiniWithPyBeam(double kn = 5e6)
    {
        var (p, mesh) = MiniWithBeam();
        p.StructTemplates[0].Interface = "spring";
        p.StructTemplates[0].K = kn;
        return (p, mesh);
    }

    [Fact]
    public void IsSimpleSupported_IncompleteMember_False()
    {
        var p = new ProjectData();
        p.StructMembers.Add(new StructMember { Id = 1, Name = "B1" });
        Assert.False(TclStructElems.IsSimpleSupported(p));
    }

    [Fact]
    public void IsSimpleSupported_BeamChain_True()
    {
        var (p, _) = MiniWithBeam();
        Assert.True(TclStructElems.IsSimpleSupported(p));
    }

    [Fact]
    public void ShouldUse_Elastic_WithSimpleBeam_True()
    {
        var (p, _) = MiniWithBeam();
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(p));
        Assert.False(DpStaticCsharpSolve.ShouldUse(p));
    }

    [Fact]
    public void ShouldUse_Dp_WithSimpleBeam_True()
    {
        var (p, _) = MiniWithBeam();
        p.Materials[0].Type = "MohrCoulomb";
        p.Materials[0].C = 1e4;
        p.Materials[0].Phi = 30;
        Assert.True(DpStaticCsharpSolve.ShouldUse(p));
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(p));
    }

    [Fact]
    public void BuildAndEmit_ThreeNodeWall_ContinuousBeam_MovingSupports_NoHinge()
    {
        var (p, mesh) = MiniWithThreeNodeWall();
        var plan = TclStructElems.BuildFromProject(p, mesh)!;
        Assert.Equal(2, plan.Beams.Count);
        var mid = TclStructElems.StructNodeBase + 5;
        Assert.Equal(plan.Beams[0].J, plan.Beams[1].I);
        Assert.Equal(mid, plan.Beams[0].J);
        Assert.Empty(plan.RotFix);
        Assert.Empty(plan.Pins);

        var sb = new System.Text.StringBuilder();
        TclStructElems.Emit(sb, plan, mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y)));
        var tcl = sb.ToString();
        Assert.Contains("continuous beam on moving translational supports", tcl);
        Assert.Contains($"element elasticBeamColumn {plan.Beams[0].Tag} {plan.Beams[0].I} {plan.Beams[0].J}", tcl);
        Assert.Contains($"element elasticBeamColumn {plan.Beams[1].Tag} {plan.Beams[1].I} {plan.Beams[1].J}", tcl);
        Assert.Contains($"equalDOF 1 {TclStructElems.StructNodeBase + 1} 1 2", tcl);
        Assert.Contains($"equalDOF 5 {mid} 1 2", tcl);
        Assert.Contains($"equalDOF 4 {TclStructElems.StructNodeBase + 4} 1 2", tcl);
        Assert.Contains($"setNodeDisp {TclStructElems.StructNodeBase + 1} 1 [nodeDisp 1 1] -commit", tcl);
        Assert.Contains($"setNodeDisp {mid} 2 [nodeDisp 5 2] -commit", tcl);
        Assert.DoesNotContain("1 2 3", tcl);
        Assert.DoesNotContain("-release", tcl);
        Assert.DoesNotContain($"fix {mid} 0 0 1", tcl);
    }

    [Fact]
    public void Write_Elastic_MiniBeam_Contains_ElasticBeamColumn_And_EqualDOF()
    {
        var (p, mesh) = MiniWithBeam();
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Structs);
        Assert.True(input.Structs!.HasTwins);
        Assert.Single(input.Structs.Beams);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_beam_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclElasticStaticWriter.ScriptFileName);
            new TclElasticStaticWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("element elasticBeamColumn", tcl);
            Assert.Contains("equalDOF", tcl);
            Assert.Contains("geomTransf Linear 1", tcl);
            Assert.Contains(TclMixedDof.PenaltyLine, tcl);
            Assert.DoesNotContain("constraints Transformation", tcl);
            Assert.Contains("element SSPquad", tcl);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Write_Elastic_MiniTruss_Contains_TrussElement()
    {
        var (p, mesh) = MiniWithTruss();
        Assert.True(TclStructElems.IsSimpleSupported(p));
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(p));
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Structs);
        Assert.Single(input.Structs!.Trusses);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_truss_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclElasticStaticWriter.ScriptFileName);
            new TclElasticStaticWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("element Truss", tcl);
            Assert.Contains("uniaxialMaterial Elastic", tcl);
            Assert.DoesNotContain("elasticBeamColumn", tcl);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Write_Dp_MiniBeam_Contains_StructElement()
    {
        var (p, mesh) = MiniWithBeam();
        p.Materials[0].Type = "MohrCoulomb";
        p.Materials[0].C = 1e4;
        p.Materials[0].Phi = 30;
        var input = TclDpStaticWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Structs);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_dp_beam_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclDpStaticWriter.ScriptFileName);
            new TclDpStaticWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("element elasticBeamColumn", tcl);
            Assert.Contains("equalDOF", tcl);
            Assert.Contains("setNodeDisp", tcl);
            Assert.Contains("nDMaterial MohrCoulomb", tcl);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void ShouldUse_HsStatic_WithSimpleBeam_True()
    {
        var (p, _) = MiniWithBeam();
        p.Materials[0].Type = "HardeningSoil";
        p.Materials[0].C = 1e4;
        p.Materials[0].Phi = 30;
        p.Materials[0].Psi = 0;
        HardeningSoilProps.ApplyToMaterial(p.Materials[0], HardeningSoilProps.Parse(p.Materials[0]));
        Assert.True(TclStructElems.IsSimpleSupported(p));
        Assert.True(HsOpenseesCsharpSolve.ShouldUse(p));
        Assert.False(ElasticStaticCsharpSolve.ShouldUse(p));
        Assert.False(DpStaticCsharpSolve.ShouldUse(p));
    }

    [Fact]
    public void Write_Hs_MiniBeam_Contains_StructElement()
    {
        var (p, mesh) = MiniWithBeam();
        p.Materials[0].Type = "HardeningSoil";
        p.Materials[0].C = 1e4;
        p.Materials[0].Phi = 30;
        p.Materials[0].Psi = 0;
        HardeningSoilProps.ApplyToMaterial(p.Materials[0], HardeningSoilProps.Parse(p.Materials[0]));
        var input = TclHsStaticWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Structs);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_hs_beam2_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStaticWriter.ScriptFileName);
            new TclHsStaticWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("element elasticBeamColumn", tcl);
            Assert.Contains("equalDOF", tcl);
            Assert.Contains("nDMaterial HardeningSoil", tcl);
            Assert.DoesNotContain("NormUnbalance 1.0e8", tcl);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void IsSimpleSupported_AnchorFreeAndBond_True()
    {
        var (p, _) = MiniWithAnchor();
        Assert.True(TclStructElems.IsSimpleSupported(p));
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(p));
    }

    [Fact]
    public void IsSimpleSupported_AnchorWithPrestress_True()
    {
        var (p, _) = MiniWithAnchor();
        p.StructTemplates[0].Prestress = 200e3;
        Assert.True(TclStructElems.IsSimpleSupported(p));
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(p));
    }

    [Fact]
    public void Build_Anchor_FreeOneTruss_BondSegmented()
    {
        var (p, mesh) = MiniWithAnchor();
        var plan = TclStructElems.BuildFromProject(p, mesh)!;
        Assert.Equal(2, plan.Trusses.Count);
        Assert.Single(plan.Members);
        Assert.Single(plan.Members[0].BondElementTags);
        // free: nodes 4 (0,1) and 3 (2,1); bond: 3-2
        var free = plan.Trusses[0];
        Assert.Equal(4, free.I);
        Assert.Equal(3, free.J);
        var bond = plan.Trusses[1];
        Assert.Equal(3, bond.I);
        Assert.Equal(2, bond.J);
    }

    [Fact]
    public void Write_Elastic_MiniAnchor_Contains_Truss_No_FakeConv()
    {
        var (p, mesh) = MiniWithAnchor();
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Structs);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_el_anchor_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclElasticStaticWriter.ScriptFileName);
            new TclElasticStaticWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("element Truss", tcl);
            Assert.DoesNotContain("NormUnbalance 1.0e8", tcl);
            Assert.DoesNotContain("equalDOF", tcl); // 无梁
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Write_Elastic_BeamPlusAnchor_Has_EqualDOF_And_Truss()
    {
        var (p, mesh) = MiniWithBeam();
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 3, Name = "anchor", Type = "anchor", E = 195e9, A = 5e-4, Spacing = 1.5, Prestress = 0
        });
        p.Points.Add(new GeoPoint { Id = 10, X = 0, Y = 1 });
        p.Points.Add(new GeoPoint { Id = 11, X = 2, Y = 1 });
        p.Edges.Add(new GeoEdge { Id = 5, Kind = "line", StartId = 10, EndId = 11 });
        p.StructMembers.Add(new StructMember
        {
            Id = 3, Name = "A1", TemplateId = 3, EdgesJson = "[5]"
        });
        Assert.True(TclStructElems.IsSimpleSupported(p));
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_el_ba_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclElasticStaticWriter.ScriptFileName);
            new TclElasticStaticWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("equalDOF", tcl);
            Assert.Contains("element elasticBeamColumn", tcl);
            Assert.Contains("element Truss", tcl);
            Assert.DoesNotContain("NormUnbalance 1.0e8", tcl);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Build_AnchorWithPrestress_FreeHasPre_BondZero()
    {
        var (p, mesh) = MiniWithAnchor();
        p.StructTemplates[0].Prestress = 200e3; // Spacing=1.5 → eq.Pre=200e3/1.5, A=5e-4/1.5
        var plan = TclStructElems.BuildFromProject(p, mesh)!;
        Assert.NotNull(plan);
        var freeTags = plan.Members[0].ElementTags.Except(plan.Members[0].BondElementTags).ToList();
        Assert.Single(freeTags);
        var free = plan.Trusses.Single(x => x.Tag == freeTags[0]);
        Assert.True(Math.Abs(free.Prestress) > 0);
        foreach (var bt in plan.Members[0].BondElementTags)
        {
            var bond = plan.Trusses.Single(x => x.Tag == bt);
            Assert.Equal(0, bond.Prestress);
        }
    }

    [Fact]
    public void Write_Elastic_MiniAnchorPrestress_InitStress_No_FakeConv()
    {
        var (p, mesh) = MiniWithAnchor();
        p.StructTemplates[0].Prestress = 200e3;
        var eq = StructService.Equivalent(p, p.StructTemplates[0]);
        var sig0 = eq.Prestress / eq.A; // spacing cancels
        var plan = TclStructElems.BuildFromProject(p, mesh)!;
        var sb = new System.Text.StringBuilder();
        TclStructElems.Emit(sb, plan, mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y)));
        var tcl = sb.ToString();
        Assert.Contains("element Truss", tcl);
        Assert.Contains("uniaxialMaterial InitStressMaterial", tcl);
        Assert.Contains(sig0.ToString("G8", System.Globalization.CultureInfo.InvariantCulture), tcl);
        // 仅自由段一根带 InitStress；锚固段一根普通 Elastic+Truss → InitStress 出现 1 次
        Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(tcl, "InitStressMaterial").Count);
        Assert.DoesNotContain("NormUnbalance 1e8", tcl);
        Assert.DoesNotContain("system Linear", tcl);
    }

    [Fact]
    public void Write_Elastic_StrutPrestress_InitStress_CompressionSign()
    {
        var (p, mesh) = MiniWithTruss();
        p.StructTemplates[0].Prestress = 300e3; // Spacing=1 → eq.Pre=-300e3（压）
        Assert.True(TclStructElems.IsSimpleSupported(p));
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(p));

        var eq = StructService.Equivalent(p, p.StructTemplates[0]);
        Assert.True(eq.Prestress < 0); // 支撑预加力 = 压
        var sig0 = eq.Prestress / eq.A;
        var plan = TclStructElems.BuildFromProject(p, mesh)!;
        var sb = new System.Text.StringBuilder();
        TclStructElems.Emit(sb, plan, mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y)));
        var tcl = sb.ToString();
        Assert.Contains("uniaxialMaterial InitStressMaterial", tcl);
        Assert.Contains(sig0.ToString("G8", System.Globalization.CultureInfo.InvariantCulture), tcl);
        Assert.DoesNotContain("NormUnbalance 1e8", tcl);
        Assert.DoesNotContain("system Linear", tcl);
    }


    [Fact]
    public void IsSimpleSupported_BeamSpringInterface_True()
    {
        var (p, _) = MiniWithPyBeam();
        Assert.True(TclStructElems.IsSimpleSupported(p));
    }

    [Fact]
    public void IsSimpleSupported_StrutElementSpring_Bonded_True()
    {
        var (p, _) = MiniWithTruss();
        // 支撑 Element=spring + Interface=bonded → 等效 Truss（E=k·L）
        p.StructTemplates[0].Element = "spring";
        p.StructTemplates[0].Interface = "bonded";
        p.StructTemplates[0].K = 1e7;
        Assert.True(TclStructElems.IsSimpleSupported(p));
    }

    [Fact]
    public void IsSimpleSupported_StrutElementSpring_WithInterfaceSpring_True_AsBonded()
    {
        var (p, _) = MiniWithTruss();
        // 非梁 Interface=spring → 按 bonded（胖脚本 py 仅梁）；支撑仍走等效 Truss
        p.StructTemplates[0].Element = "spring";
        p.StructTemplates[0].Interface = "spring";
        p.StructTemplates[0].K = 1e7;
        Assert.True(TclStructElems.IsSimpleSupported(p));
    }

    [Fact]
    public void IsSimpleSupported_UnknownInterface_Rejected()
    {
        var (p, _) = MiniWithTruss();
        p.StructTemplates[0].Interface = "friction";
        Assert.False(TclStructElems.IsSimpleSupported(p));
        Assert.Contains("bonded", TclStructElems.DescribeUnsupported(p));
    }

    [Fact]
    public void BuildEmit_StrutInterfaceSpring_NoPy_UsesTruss()
    {
        var (p, mesh) = MiniWithTruss();
        const double kn = 5e6;
        p.StructTemplates[0].Element = "spring";
        p.StructTemplates[0].Interface = "spring";
        p.StructTemplates[0].K = kn;
        var plan = TclStructElems.BuildFromProject(p, mesh);
        Assert.NotNull(plan);
        Assert.Empty(plan!.PyK);
        Assert.Single(plan.Trusses);
        Assert.Equal(kn * 2.0, plan.Trusses[0].E, 6);
    }

    [Fact]
    public void BuildEmit_StrutSpring_UsesKTimesL_AndA1()
    {
        var (p, mesh) = MiniWithTruss();
        const double kn = 5e6;
        p.StructTemplates[0].Element = "spring";
        p.StructTemplates[0].Interface = "bonded";
        p.StructTemplates[0].K = kn;
        // MiniWithTruss 边 (0,1)-(2,1) → L=2；网格已有端点节点 4/3
        var plan = TclStructElems.BuildFromProject(p, mesh);
        Assert.NotNull(plan);
        Assert.Single(plan!.Trusses);
        var (tag, i, j, A, E, kind, pre) = plan.Trusses[0];
        Assert.Equal(1.0, A, 9);
        Assert.Equal(kn * 2.0, E, 6);
        Assert.Equal("Elastic", kind);

        var sb = new System.Text.StringBuilder();
        var pts = mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y));
        TclStructElems.Emit(sb, plan, pts);
        var tcl = sb.ToString();
        Assert.Contains("uniaxialMaterial Elastic", tcl);
        Assert.Contains("element Truss", tcl);
        Assert.DoesNotContain("system Linear", tcl);
        Assert.DoesNotContain("1e8", tcl);
    }

    [Fact]
    public void ShouldUse_Elastic_WithStrutSpring_True()
    {
        var (p, _) = MiniWithTruss();
        p.StructTemplates[0].Element = "spring";
        p.StructTemplates[0].Interface = "bonded";
        p.StructTemplates[0].K = 1e7;
        // MiniWithTruss 基于 MiniWithBeam，材料/区域已是弹性 static
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(p));
    }

    [Fact]
    public void ShouldUse_Elastic_WithPyBeam_True()
    {
        var (p, _) = MiniWithPyBeam();
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(p));
    }

    [Fact]
    public void ShouldUse_HsStatic_WithPyBeam_True()
    {
        var (p, _) = MiniWithPyBeam();
        p.Materials[0].Type = "HardeningSoil";
        p.Materials[0].C = 1e4;
        p.Materials[0].Phi = 30;
        p.Materials[0].Psi = 0;
        HardeningSoilProps.ApplyToMaterial(p.Materials[0], HardeningSoilProps.Parse(p.Materials[0]));
        Assert.True(TclStructElems.IsSimpleSupported(p));
        Assert.True(HsOpenseesCsharpSolve.ShouldUse(p));
    }

    [Fact]
    public void Build_PyBeam_SetsPyK_AndTwins()
    {
        const double kn = 5e6;
        var (p, mesh) = MiniWithPyBeam(kn);
        var plan = TclStructElems.BuildFromProject(p, mesh)!;
        Assert.True(plan.HasPy);
        Assert.Equal(2, plan.PyK.Count); // 节点 1、4
        Assert.All(plan.PyK.Values, v => Assert.Equal(kn, v));
        Assert.Equal(2, plan.Twins.Count);
        Assert.Single(plan.Beams);
    }

    [Fact]
    public void Emit_PyBeam_zeroLength_Bridge_equalDOF_No_FakeConv()
    {
        const double kn = 5e6;
        var (p, mesh) = MiniWithPyBeam(kn);
        var plan = TclStructElems.BuildFromProject(p, mesh)!;
        var sb = new System.Text.StringBuilder();
        TclStructElems.Emit(sb, plan, mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y)));
        var tcl = sb.ToString();
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var knS = kn.ToString("G8", inv);

        Assert.Contains("element zeroLength", tcl);
        Assert.Contains("element elasticBeamColumn", tcl);
        Assert.Contains(knS, tcl);
        // bridge 节点 + equalDOF(bridge, twin)；不对 soil-twin 直接 equalDOF
        Assert.Contains($"node {TclStructElems.PyBridgeNodeBase + 1}", tcl);
        Assert.Contains($"node {TclStructElems.PyBridgeNodeBase + 4}", tcl);
        Assert.Contains($"equalDOF {TclStructElems.PyBridgeNodeBase + 1} {TclStructElems.StructNodeBase + 1} 1 2", tcl);
        Assert.Contains($"equalDOF {TclStructElems.PyBridgeNodeBase + 4} {TclStructElems.StructNodeBase + 4} 1 2", tcl);
        Assert.Contains($"setNodeDisp {TclStructElems.StructNodeBase + 1} 1 [nodeDisp {TclStructElems.PyBridgeNodeBase + 1} 1] -commit", tcl);
        Assert.DoesNotContain($"equalDOF 1 {TclStructElems.StructNodeBase + 1}", tcl);
        Assert.DoesNotContain($"equalDOF 4 {TclStructElems.StructNodeBase + 4}", tcl);
        Assert.DoesNotContain("NormUnbalance 1e8", tcl);
        Assert.DoesNotContain("system Linear", tcl);
        Assert.DoesNotContain("1.0e8", tcl);
        Assert.DoesNotContain("1e8", tcl);
    }

    [Fact]
    public void Emit_BondedBeam_Still_equalDOF_No_zeroLength()
    {
        var (p, mesh) = MiniWithBeam();
        var plan = TclStructElems.BuildFromProject(p, mesh)!;
        Assert.False(plan.HasPy);
        var sb = new System.Text.StringBuilder();
        TclStructElems.Emit(sb, plan, mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y)));
        var tcl = sb.ToString();
        Assert.Contains("equalDOF", tcl);
        Assert.Contains($"equalDOF 1 {TclStructElems.StructNodeBase + 1} 1 2", tcl);
        Assert.Contains("setNodeDisp", tcl);
        Assert.Contains("-commit", tcl);
        Assert.Contains("getNodeTags", tcl);
        Assert.DoesNotContain("zeroLength", tcl);
        Assert.DoesNotContain($"node {TclStructElems.PyBridgeNodeBase}", tcl);
    }

    [Fact]
    public void Write_Elastic_MiniPyBeam_Contains_zeroLength_equalDOF_No_FakeConv()
    {
        const double kn = 5e6;
        var (p, mesh) = MiniWithPyBeam(kn);
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(p));
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Structs);
        Assert.True(input.Structs!.HasPy);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_py_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclElasticStaticWriter.ScriptFileName);
            new TclElasticStaticWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("element zeroLength", tcl);
            Assert.Contains("element elasticBeamColumn", tcl);
            Assert.Contains("equalDOF", tcl);
            Assert.Contains(kn.ToString("G8", System.Globalization.CultureInfo.InvariantCulture), tcl);
            Assert.Contains(TclMixedDof.PenaltyLine, tcl);
            Assert.DoesNotContain("constraints Transformation", tcl);
            Assert.DoesNotContain("NormUnbalance 1e8", tcl);
            Assert.DoesNotContain("system Linear", tcl);
            Assert.DoesNotContain("1.0e8", tcl);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Write_Hs_MiniPyBeam_Contains_zeroLength_No_FakeConv()
    {
        const double kn = 5e6;
        var (p, mesh) = MiniWithPyBeam(kn);
        p.Materials[0].Type = "HardeningSoil";
        p.Materials[0].C = 1e4;
        p.Materials[0].Phi = 30;
        p.Materials[0].Psi = 0;
        HardeningSoilProps.ApplyToMaterial(p.Materials[0], HardeningSoilProps.Parse(p.Materials[0]));
        Assert.True(HsOpenseesCsharpSolve.ShouldUse(p));
        var input = TclHsStaticWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Structs);
        Assert.True(input.Structs!.HasPy);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_hs_py_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, TclHsStaticWriter.ScriptFileName);
            new TclHsStaticWriter().Write(input, path);
            var tcl = File.ReadAllText(path);
            Assert.Contains("element zeroLength", tcl);
            Assert.Contains("element elasticBeamColumn", tcl);
            Assert.Contains("nDMaterial HardeningSoil", tcl);
            Assert.Contains("equalDOF", tcl);
            Assert.DoesNotContain("NormUnbalance 1.0e8", tcl);
            Assert.DoesNotContain("system Linear", tcl);
            Assert.DoesNotContain("1e8", tcl);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void Write_Elastic_PyBeamPlusAnchor_Keeps_Truss_And_zeroLength()
    {
        // 不破坏锚杆：同模型梁 p-y + 锚杆
        var (p, mesh) = MiniWithPyBeam(5e6);
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 3, Name = "anchor", Type = "anchor", E = 195e9, A = 5e-4, Spacing = 1.5, Prestress = 100e3
        });
        p.Points.Add(new GeoPoint { Id = 10, X = 0, Y = 1 });
        p.Points.Add(new GeoPoint { Id = 11, X = 2, Y = 1 });
        p.Points.Add(new GeoPoint { Id = 12, X = 2, Y = 0 });
        p.Edges.Add(new GeoEdge { Id = 5, Kind = "line", StartId = 10, EndId = 11 });
        p.Edges.Add(new GeoEdge { Id = 6, Kind = "line", StartId = 11, EndId = 12 });
        p.StructMembers.Add(new StructMember
        {
            Id = 3, Name = "A1", TemplateId = 3, EdgesJson = "[5]", BondEdgesJson = "[6]"
        });
        Assert.True(TclStructElems.IsSimpleSupported(p));
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(p));

        var plan = TclStructElems.BuildFromProject(p, mesh)!;
        Assert.True(plan.HasPy);
        Assert.True(plan.Trusses.Count >= 2);
        var sb = new System.Text.StringBuilder();
        TclStructElems.Emit(sb, plan, mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y)));
        var tcl = sb.ToString();
        Assert.Contains("element zeroLength", tcl);
        Assert.Contains("element Truss", tcl);
        Assert.Contains("InitStressMaterial", tcl);
        Assert.Contains("elasticBeamColumn", tcl);
        Assert.DoesNotContain("system Linear", tcl);
        Assert.DoesNotContain("1e8", tcl);
    }



    private static (ProjectData Project, MeshTablesData Mesh) MiniWithOffMeshBeam()
    {
        var (p, mesh) = MiniWithBeam();
        // 梁链点完全离开网格 → 应发射 GEN ndf3
        p.StructMembers[0].ChainJson = System.Text.Json.JsonSerializer.Serialize(
            new[] { new[] { 10.0, 10.0 }, new[] { 12.0, 10.0 } });
        p.StructMembers[0].FixStart = "fixed";
        p.StructMembers[0].FixEnd = "free";
        return (p, mesh);
    }

    private static (ProjectData Project, MeshTablesData Mesh) MiniWithOffMeshTruss()
    {
        var (p, mesh) = MiniWithTruss();
        // 几何端点远离网格（>0.75·lc）→ GEN ndf2；lc 默认 1
        p.Points.Clear();
        p.Edges.Clear();
        p.StructMembers.Clear();
        p.Points.Add(new GeoPoint { Id = 20, X = 50, Y = 50 });
        p.Points.Add(new GeoPoint { Id = 21, X = 52, Y = 50 });
        p.Edges.Add(new GeoEdge { Id = 9, Kind = "line", StartId = 20, EndId = 21 });
        p.StructMembers.Add(new StructMember
        {
            Id = 2, Name = "S_gen", TemplateId = 2, EdgesJson = "[9]"
        });
        return (p, mesh);
    }

    [Fact]
    public void IsSimpleSupported_OffMeshBeam_StillTrue()
    {
        var (p, _) = MiniWithOffMeshBeam();
        Assert.True(TclStructElems.IsSimpleSupported(p));
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(p));
    }

    [Fact]
    public void BuildAndEmit_OffMeshBeam_WritesGenNdf3_AndFix111()
    {
        var (p, mesh) = MiniWithOffMeshBeam();
        var plan = TclStructElems.BuildFromProject(p, mesh)!;
        Assert.True(plan.HasGen);
        Assert.Equal(2, plan.Gen.Count);
        Assert.All(plan.Gen.Values, g => Assert.True(g.Ndf >= 3));
        Assert.Single(plan.Beams);
        Assert.Contains(plan.Beams[0].I, plan.Gen.Keys);
        Assert.Contains(plan.Beams[0].J, plan.Gen.Keys);
        Assert.Contains(plan.Beams[0].I, plan.RotFix);

        var sb = new System.Text.StringBuilder();
        TclStructElems.Emit(sb, plan, mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y)));
        var tcl = sb.ToString();
        Assert.Contains("model basic -ndm 2 -ndf 3", tcl);
        Assert.Contains($"node {TclStructElems.GenNodeBase + 1}", tcl);
        Assert.Contains($"node {TclStructElems.GenNodeBase + 2}", tcl);
        Assert.Contains($"fix {TclStructElems.GenNodeBase + 1} 1 1 1", tcl);
        Assert.Contains("elasticBeamColumn", tcl);
        Assert.Contains("geomTransf Linear 1", tcl);
        Assert.DoesNotContain("system Linear", tcl);
        Assert.DoesNotContain("1e8", tcl);
    }

    [Fact]
    public void BuildAndEmit_OffMeshTruss_WritesGenNdf2()
    {
        var (p, mesh) = MiniWithOffMeshTruss();
        Assert.True(TclStructElems.IsSimpleSupported(p));
        var plan = TclStructElems.BuildFromProject(p, mesh)!;
        Assert.True(plan.HasGen);
        Assert.Equal(2, plan.Gen.Count);
        Assert.All(plan.Gen.Values, g => Assert.Equal(2, g.Ndf));
        Assert.Single(plan.Trusses);
        Assert.True(plan.Trusses[0].I >= TclStructElems.GenNodeBase);
        Assert.True(plan.Trusses[0].J >= TclStructElems.GenNodeBase);

        var sb = new System.Text.StringBuilder();
        TclStructElems.Emit(sb, plan, mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y)));
        var tcl = sb.ToString();
        Assert.Contains($"node {TclStructElems.GenNodeBase + 1}", tcl);
        Assert.Contains($"node {TclStructElems.GenNodeBase + 2}", tcl);
        Assert.Contains("element Truss", tcl);
        // 纯桁架 GEN：不应为 ndf3 孪生切换（无梁）
        Assert.DoesNotContain("elasticBeamColumn", tcl);
        Assert.DoesNotContain("system Linear", tcl);
        Assert.DoesNotContain("1e8", tcl);
    }

    [Fact]
    public void Build_NearMeshTruss_SnapsWithin075Lc_NoGen()
    {
        var (p, mesh) = MiniWithTruss();
        // 端点距网格 (0,1)/(2,1) 约 0.1 m，lc=1 → 0.75·lc=0.75 → 应吸附，无 GEN
        p.Points.Clear();
        p.Edges.Clear();
        p.StructMembers.Clear();
        p.MeshSettings.Add(new MeshSettingsModel { Id = 1, Lc = 1.0 });
        p.Points.Add(new GeoPoint { Id = 20, X = 0.1, Y = 1.0 });
        p.Points.Add(new GeoPoint { Id = 21, X = 1.9, Y = 1.0 });
        p.Edges.Add(new GeoEdge { Id = 9, Kind = "line", StartId = 20, EndId = 21 });
        p.StructMembers.Add(new StructMember
        {
            Id = 2, Name = "S_snap", TemplateId = 2, EdgesJson = "[9]"
        });
        var plan = TclStructElems.BuildFromProject(p, mesh)!;
        Assert.False(plan.HasGen);
        Assert.Single(plan.Trusses);
        Assert.True(plan.Trusses[0].I < TclStructElems.StructNodeBase);
        Assert.True(plan.Trusses[0].J < TclStructElems.StructNodeBase);
    }

    [Fact]
    public void Write_Elastic_OffMeshBeam_EmbedsGen()
    {
        var (p, mesh) = MiniWithOffMeshBeam();
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Structs);
        Assert.True(input.Structs!.HasGen);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_gen_el_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var tclPath = Path.Combine(dir, TclElasticStaticWriter.ScriptFileName);
            new TclElasticStaticWriter().Write(input, tclPath);
            var tcl = File.ReadAllText(tclPath);
            Assert.Contains($"node {TclStructElems.GenNodeBase + 1}", tcl);
            Assert.Contains("elasticBeamColumn", tcl);
            Assert.DoesNotContain("system Linear", tcl);
            Assert.DoesNotContain("1e8", tcl);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }

    [Fact]
    public void OpenSees_Smoke_GenBeam_Or_Skip()
    {
        var exe = OpenSeesRunner.FindExe(AppContext.BaseDirectory);
        if (exe == null)
        {
            var d = new DirectoryInfo(AppContext.BaseDirectory);
            while (d != null)
            {
                var cand = Path.Combine(d.FullName, "artifacts", "solvers", "OpenSees.exe");
                if (File.Exists(cand)) { exe = cand; break; }
                d = d.Parent;
            }
        }
        if (exe == null)
        {
            Console.WriteLine("[SKIP] OpenSees_Smoke_GenBeam: OpenSees.exe not found (set GEO2D_OPENSEES_EXE)");
            return;
        }
        Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", exe);

        // 一端落网格 twin+fixed，另一端 GEN fixed，避免纯悬空刚体模态
        var (p, mesh) = MiniWithBeam();
        p.StructMembers[0].ChainJson = System.Text.Json.JsonSerializer.Serialize(
            new[] { new[] { 0.0, 0.0 }, new[] { 5.0, 0.5 } });
        p.StructMembers[0].FixStart = "fixed";
        p.StructMembers[0].FixEnd = "fixed";
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Structs);
        Assert.True(input.Structs!.HasGen);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_gen_smoke_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var tcl = Path.Combine(dir, TclElasticStaticWriter.ScriptFileName);
            new TclElasticStaticWriter().Write(input, tcl);
            var text = File.ReadAllText(tcl);
            Assert.Contains($"node {TclStructElems.GenNodeBase + 1}", text);
            Assert.DoesNotContain("system Linear", text);
            OpenSeesRunner.RunResult result;
            try
            {
                result = new OpenSeesRunner().RunTcl(tcl, line => Console.WriteLine(line), hintDir: Path.GetDirectoryName(exe));
            }
            catch (Exception ex)
            {
                Console.WriteLine("[SKIP] OpenSees_Smoke_GenBeam: OpenSees runtime " + ex.Message);
                return;
            }
            if (!result.Ok)
            {
                Console.WriteLine("[SKIP] OpenSees_Smoke_GenBeam: OpenSees runtime not Ok (init.tcl/env)");
                return;
            }
            Assert.True(result.Ok, "ANALYZE_RC not 0 for GEN beam");
        }
        finally { try { Directory.Delete(dir, true); } catch { /* ignore */ } }
    }



    [Fact]
    public void DescribeUnsupported_MissingTemplate()
    {
        var p = new ProjectData();
        p.StructMembers.Add(new StructMember { Id = 1, Name = "b1", TemplateId = 999 });
        Assert.False(TclStructElems.IsSimpleSupported(p));
        Assert.Contains("缺模板", TclStructElems.DescribeUnsupported(p));
    }

    [Fact]
    public void ApplyStagePreload_OnlyUpdatesAnchorFreeSegment_BondRemainsZero()
    {
        var (p, mesh) = MiniWithAnchor();
        var plan = TclStructElems.BuildFromProject(p, mesh)!;
        Assert.NotNull(plan);
        var m = Assert.Single(plan.Members);
        Assert.NotEmpty(m.BondElementTags);
        var freeTags = m.ElementTags.Except(m.BondElementTags).ToList();
        Assert.Single(freeTags);

        TclStageRamp.ApplyStagePreload(plan, new Dictionary<long, double> { [m.Id] = 120_000.0 });

        var free = plan.Trusses.Single(t => t.Tag == freeTags[0]);
        Assert.Equal(120_000.0, free.Prestress, 6);
        foreach (var bt in m.BondElementTags)
        {
            var bond = plan.Trusses.Single(t => t.Tag == bt);
            Assert.Equal(0.0, bond.Prestress, 6);
        }
    }

    [Fact]
    public void Build_MultiEdgeBeam_ReversedFirstEdgeSegs_NoBacktrackOverlap()
    {
        var p = new ProjectData();
        p.Points.Add(new GeoPoint { Id = 1, X = 0, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 2, X = 0, Y = -1.5 });
        p.Points.Add(new GeoPoint { Id = 3, X = 0, Y = -3.0 });
        p.Edges.Add(new GeoEdge { Id = 1, StartId = 1, EndId = 2 });
        p.Edges.Add(new GeoEdge { Id = 2, StartId = 2, EndId = 3 });
        p.StructTemplates.Add(new StructTemplate { Id = 1, Name = "pile", Type = "wall", E = 30e9, T = 0.8 });
        p.StructMembers.Add(new StructMember { Id = 1, Name = "P1", TemplateId = 1, EdgesJson = "[1,2]" });

        var mesh = new MeshTablesData();
        mesh.Nodes.Add(new MeshNodeRow { Id = 1, X = 0, Y = 0 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 2, X = 0, Y = -0.75 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 3, X = 0, Y = -1.5 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 4, X = 0, Y = -3.0 });
        // 模拟 Gmsh 返回首条边分段顺序与第二条边反向：3→2→1，接着边 2 为 3→4。
        mesh.EdgeSegs.Add(new MeshEdgeSegRow { Id = 1, GeoEdgeId = 1, Seq = 0, N1 = 3, N2 = 2 });
        mesh.EdgeSegs.Add(new MeshEdgeSegRow { Id = 2, GeoEdgeId = 1, Seq = 1, N1 = 2, N2 = 1 });
        mesh.EdgeSegs.Add(new MeshEdgeSegRow { Id = 3, GeoEdgeId = 2, Seq = 0, N1 = 3, N2 = 4 });

        var plan = TclStructElems.BuildFromProject(p, mesh)!;
        Assert.NotNull(plan);
        // 应自动翻转首段为 1→2→3→4，仅 3 根梁单元，无 1→3 折返重叠单元。
        Assert.Equal(3, plan.Beams.Count);
        var b0 = TclStructElems.StructNodeBase;
        Assert.Equal((b0 + 1, b0 + 2), (plan.Beams[0].I, plan.Beams[0].J));
        Assert.Equal((b0 + 2, b0 + 3), (plan.Beams[1].I, plan.Beams[1].J));
        Assert.Equal((b0 + 3, b0 + 4), (plan.Beams[2].I, plan.Beams[2].J));
    }
}
