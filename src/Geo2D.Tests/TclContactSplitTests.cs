using System.Globalization;
using System.IO;
using System.Text.Json;
using Geo2D.App.Models;
using Geo2D.App.Post;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>零厚度墙土接触：对分、号段、三态、求解器、拒绝路径、力的单位和间隙符号。</summary>
public class TclContactSplitTests
{
    private static (ProjectData Project, MeshTablesData Mesh) TwoSided(string iface = "contact", double thickness = 1)
    {
        var p = new ProjectData { AnalysisMode = "static" };
        p.Meta.Add(new MetaEntry { Key = "thickness", Value = thickness.ToString(CultureInfo.InvariantCulture) });
        p.Materials.Add(new MaterialModel { Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800 });
        p.Regions.Add(new RegionModel { Id = 1, Name = "left", MaterialId = 1 });
        p.Regions.Add(new RegionModel { Id = 2, Name = "right", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "wall", Type = "wall", E = 30e9, T = 0.6, Interface = iface,
            ContactMu = 0.4, ContactKn = 1e9, ContactKt = 1e8, ContactIgnoreFrictionInit = true,
        });
        p.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "W1", TemplateId = 1,
            ChainJson = JsonSerializer.Serialize(new[] { new[] { 1.0, 0.0 }, new[] { 1.0, 1.0 } }),
        });
        var mesh = new MeshTablesData();
        mesh.Nodes.Add(new MeshNodeRow { Id = 1, X = 0, Y = 0 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 2, X = 1, Y = 0 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 3, X = 1, Y = 1 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 4, X = 0, Y = 1 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 5, X = 2, Y = 0 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 6, X = 2, Y = 1 });
        mesh.Elements.Add(new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 });
        mesh.Elements.Add(new MeshElementRow { Id = 2, ElemType = "quad", N1 = 2, N2 = 5, N3 = 6, N4 = 3, RegionId = 2 });
        return (p, mesh);
    }

    [Fact]
    public void StaticContact_Splits_UsesUmfPack_AndLumpsKn()
    {
        var (p, mesh) = TwoSided(thickness: 2);
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Contact);
        Assert.Contains(input.Points.Keys, id => ContactIds.IsSplitNode(id));
        Assert.All(input.Contact!.Pairs, pair =>
        {
            Assert.InRange(pair.Tag, ContactIds.ContactEleBase, ContactIds.BridgeBase - 1);
            Assert.True(ContactIds.IsBridgeNode(pair.Bridge));
            Assert.True(pair.Bridge < 50_000_000);
            Assert.True(pair.KnNode > 0);
            Assert.Equal(pair.KnNode / 10, pair.KtNode, 6);
        });
        Assert.Contains(input.Contact.Pairs, pair => pair.Side > 0 && pair.SoilNode < ContactIds.SplitNodeBase);
        Assert.Contains(input.Contact.Pairs, pair => pair.Side < 0 && ContactIds.IsSplitNode(pair.SoilNode));
        var tcl = Write(path => new TclElasticStaticWriter().Write(input, path));
        Assert.Contains("element zeroLengthContact2D", tcl);
        Assert.Contains("system UmfPack", tcl);
        Assert.DoesNotContain("uniaxialMaterial", tcl);
        Assert.DoesNotContain("70000000", tcl);
        Assert.Contains(" 0 -normal", tcl);
        var sample = input.Contact.Pairs[0];
        Assert.Equal(sample.KnNode, 1e9 * 2 * sample.Trib, 3);
    }

    [Fact]
    public void SharedTip_ReversedWallKeepsBothSidesAndSeparateFriction()
    {
        var (p, mesh) = TwoSided();
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 2, Type = "wall", Name = "upper", E = 30e9, T = 0.6, Interface = "contact",
            ContactMu = 0.65, ContactKn = 1e9, ContactKt = 1e8, ContactIgnoreFrictionInit = false
        });
        p.StructMembers.Add(new StructMember { Id = 2, TemplateId = 2, Name = "W2", ChainJson = "[[1,2],[1,1]]" });
        for (int i = 0; i < 3; i++) mesh.Nodes.Add(new MeshNodeRow { Id = 7 + i, X = i, Y = 2 });
        mesh.Elements.Add(new MeshElementRow { Id = 3, ElemType = "quad", N1 = 4, N2 = 3, N3 = 8, N4 = 7, RegionId = 1 });
        mesh.Elements.Add(new MeshElementRow { Id = 4, ElemType = "quad", N1 = 3, N2 = 6, N3 = 9, N4 = 8, RegionId = 2 });
        var split = ContactMesh.PrepareStatic(p, mesh);
        var dup = ContactIds.SplitNode(3);
        Assert.Equal(3, split.Mesh.Elements.Single(e => e.Id == 3).N2);
        Assert.Equal(dup, split.Mesh.Elements.Single(e => e.Id == 4).N1);
        var joint = split.Model.Pairs.Where(x => x.OriginalSoil == 3).ToList();
        Assert.Equal(4, joint.Count);
        var life = ContactLife.Create(split.Model)!;
        var sb = new System.Text.StringBuilder();
        life.EmitStaticBirth(sb);
        foreach (var pair in joint)
        {
            Assert.Equal(pair.Nx > 0 ? dup : 3, pair.SoilNode);
            var line = sb.ToString().Split('\n').Single(s => s.Contains($"zeroLengthContact2D {pair.Tag} "));
            Assert.Contains(pair.MemberId == 1 ? " 0 -normal" : " 0.65 -normal", line);
        }
        var nodes = split.Mesh.Nodes.Select(n => n.Id).ToHashSet();
        var active = new HashSet<long> { 1, 2 };
        sb.Clear();
        life.Engage(sb, nodes, active, false, new Dictionary<int, (int, int)>());
        active.Remove(1);
        sb.Clear();
        life.Retire(sb, nodes, active, false);
        life.Engage(sb, nodes, active, false, new Dictionary<int, (int, int)>());
        Assert.DoesNotContain($"remove mp {ContactIds.TwinNode(3)}", sb.ToString());
        Assert.DoesNotContain($"equalDOF 3 {dup}", sb.ToString());
    }

    [Fact]
    public void BondedProject_StaysBandGeneral()
    {
        var (p, mesh) = TwoSided(iface: "bonded");
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        Assert.Null(input.Contact);
        Assert.DoesNotContain(input.Points.Keys, ContactIds.IsSplitNode);
        var tcl = Write(path => new TclElasticStaticWriter().Write(input, path));
        Assert.Contains("system BandGeneral", tcl);
        Assert.DoesNotContain("zeroLengthContact2D", tcl);
        Assert.DoesNotContain("system UmfPack", tcl);
    }

    [Fact]
    public void UnknownIface_IsRejected()
    {
        var (p, mesh) = TwoSided(iface: "glued");
        var ex = Assert.Throws<InvalidOperationException>(() => TclElasticStaticWriter.BuildFromProject(p, mesh));
        Assert.Contains("bonded", ex.Message);
    }

    [Fact]
    public void Eigen_Srm_AndSeepageStage_RejectContact()
    {
        var (eigen, mesh) = TwoSided();
        eigen.AnalysisMode = "eigen";
        Assert.Throws<InvalidOperationException>(() => TclEigenModalWriter.BuildFromProject(eigen, mesh));

        var (srm, mesh2) = TwoSided();
        srm.AnalysisMode = "srm";
        Assert.Throws<InvalidOperationException>(() => TclElasticStaticWriter.BuildFromProject(srm, mesh2));

        var (st, mesh3) = TwoSided();
        st.AnalysisMode = "staged";
        st.Stages.Add(new StageModel { Id = 1, Name = "渗流", Seq = 0, Seepage = true });
        Assert.Throws<InvalidOperationException>(() => TclStagedWriter.BuildFromProject(st, mesh3));

        var (srmStage, mesh4) = TwoSided();
        srmStage.AnalysisMode = "staged";
        srmStage.Stages.Add(new StageModel { Id = 1, Name = "折减", Seq = 0, Srm = true });
        Assert.Throws<InvalidOperationException>(() => TclStagedWriter.BuildFromProject(srmStage, mesh4));
    }

    [Fact]
    public void NeverActivatedWall_DoesNotCutSoil()
    {
        var (p, mesh) = TwoSided();
        p.AnalysisMode = "staged";
        p.Stages.Add(new StageModel { Id = 1, Name = "只有土", Seq = 0 });
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        Assert.Null(input.Contact);
        Assert.DoesNotContain(input.Points.Keys, ContactIds.IsSplitNode);
        var tcl = Write(path => new TclStagedWriter().Write(input, path));
        Assert.DoesNotContain("zeroLengthContact2D", tcl);
        Assert.Contains("system BandGeneral", tcl);
        Assert.DoesNotContain("system UmfPack", tcl);
    }

    [Fact]
    public void WallBornLater_TiesUntilContact_ThenUsesMu()
    {
        var (p, mesh) = TwoSided();
        p.AnalysisMode = "staged";
        p.Stages.Add(new StageModel { Id = 1, Name = "土", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 2, Name = "建墙", Seq = 1,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "activate" } },
        });
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Contact);
        Assert.True(input.Contact!.NeedsUmfPack(new List<(bool, HashSet<long>)> { (true, new HashSet<long>()), (false, new HashSet<long> { 1 }) }));
        var tcl = Write(path => new TclStagedWriter().Write(input, path));
        var stage0 = StageBody(tcl, 0);
        Assert.Contains("equalDOF", stage0);
        Assert.DoesNotContain("zeroLengthContact2D", stage0);
        var born = StageBody(tcl, 1);
        Assert.Contains("zeroLengthContact2D", born);
        Assert.Contains(" 0.4 ", born);
        Assert.DoesNotContain(" 0 -normal", born);
        Assert.Contains("algorithm Newton", born);
        Assert.DoesNotContain("KrylovNewton", born);
        Assert.DoesNotContain("uniaxialMaterial Elastic 82", born);
        Assert.DoesNotContain("1E+12", born);
        Assert.DoesNotContain("setNodeDisp 5000003", born);
        Assert.Contains("system UmfPack", tcl);
    }

    [Fact]
    public void DeactivateWall_RestoresTie()
    {
        var (p, mesh) = TwoSided();
        p.AnalysisMode = "staged";
        p.Stages.Add(new StageModel { Id = 1, Name = "土", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 2, Name = "建墙", Seq = 1,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "activate" } },
        });
        p.Stages.Add(new StageModel
        {
            Id = 3, Name = "拆墙", Seq = 2,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "deactivate" } },
        });
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        var tcl = Write(path => new TclStagedWriter().Write(input, path));
        var body = StageBody(tcl, 2);
        Assert.Contains("equalDOF", body);
        foreach (var node in new[] { 40_000_002, 40_000_003, 10_000_002, 10_000_003 })
            AssertRemovedAfterContactAndBeam(body, node);
    }

    [Fact]
    public void ReactivateWall_RealignsBridge()
    {
        var (p, mesh) = TwoSided();
        p.AnalysisMode = "staged";
        p.Stages.Add(new StageModel { Id = 1, Name = "土", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 2, Name = "建墙", Seq = 1,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "activate" } },
        });
        p.Stages.Add(new StageModel
        {
            Id = 3, Name = "拆墙", Seq = 2,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "deactivate" } },
        });
        p.Stages.Add(new StageModel
        {
            Id = 4, Name = "再建", Seq = 3,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "activate" } },
        });
        var tcl = Write(path => new TclStagedWriter().Write(TclStagedWriter.BuildFromProject(p, mesh), path));
        var body = StageBody(tcl, 3);
        Assert.Contains("setNodeDisp 40000002", body);
        Assert.Contains("setNodeDisp 40000003", body);
        Assert.Contains("zeroLengthContact2D", body);
        Assert.Contains(" 0.4 ", body);
        Assert.DoesNotContain("setNodeDisp 5000002 ", body);
        Assert.DoesNotContain("setNodeDisp 5000003 ", body);
        Assert.DoesNotContain("setNodeDisp 2 ", body);
    }

    [Fact]
    public void NoneInitial_Stage0_KeepsTie_LaterStepUsesMu()
    {
        var (p, mesh) = TwoSided();
        p.AnalysisMode = "staged";
        p.InitMethod = "none";
        p.Stages.Add(new StageModel
        {
            Id = 1, Name = "土墙", Seq = 0,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "activate" } },
        });
        p.Stages.Add(new StageModel { Id = 2, Name = "后", Seq = 1 });
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        Assert.False(input.Contact!.NeedsUmfPack(new List<(bool, HashSet<long>)>
        {
            (true, new HashSet<long> { 1 }),
        }));
        Assert.True(input.Contact.NeedsUmfPack(new List<(bool, HashSet<long>)>
        {
            (true, new HashSet<long> { 1 }),
            (false, new HashSet<long> { 1 }),
        }));
        var tcl = Write(path => new TclStagedWriter().Write(input, path));
        var stage0 = StageBody(tcl, 0);
        Assert.Contains("equalDOF", stage0);
        Assert.DoesNotContain("zeroLengthContact2D", stage0);
        Assert.DoesNotContain(" 0.4 ", stage0);
        var stage1 = StageBody(tcl, 1);
        Assert.Contains("zeroLengthContact2D", stage1);
        Assert.Contains(" 0.4 ", stage1);
        Assert.DoesNotContain(" 0 -normal", stage1);
        Assert.Contains("algorithm Newton", stage1);
        Assert.DoesNotContain("KrylovNewton", stage1);
    }

    [Fact]
    public void NoneInitial_HsStage0_KeepsTie_LaterStepUsesMu()
    {
        var (p, mesh) = TwoSidedHs();
        p.InitMethod = "none";
        p.Stages.Add(new StageModel
        {
            Id = 1, Name = "土墙", Seq = 0,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "activate" } },
        });
        p.Stages.Add(new StageModel { Id = 2, Name = "后", Seq = 1 });
        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        var tcl = Write(path => new TclHsStagedWriter().Write(input, path));
        var stage0 = HsSolveBody(tcl, 0);
        Assert.Contains("equalDOF", stage0);
        Assert.DoesNotContain("zeroLengthContact2D", stage0);
        Assert.DoesNotContain(" 0.4 ", stage0);
        var stage1 = HsSolveBody(tcl, 1);
        Assert.Contains("zeroLengthContact2D", stage1);
        Assert.Contains(" 0.4 ", stage1);
        Assert.DoesNotContain(" 0 -normal", stage1);
        Assert.Contains("algorithm Newton", stage1);
        Assert.DoesNotContain("KrylovNewton", stage1);
    }

    [Fact]
    public void HsDeactivateWall_RemovesOrphanNodesBeforeAnalyze()
    {
        var (p, mesh) = TwoSidedHs();
        p.Stages.Add(new StageModel { Id = 1, Name = "土", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 2, Name = "建墙", Seq = 1,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "activate" } },
        });
        p.Stages.Add(new StageModel
        {
            Id = 3, Name = "拆墙", Seq = 2,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "deactivate" } },
        });
        var tcl = Write(path => new TclHsStagedWriter().Write(TclHsStagedWriter.BuildFromProject(p, mesh), path));
        var body = HsSolveBody(tcl, 2);
        Assert.Contains("equalDOF", body);
        foreach (var node in new[] { 40_000_002, 40_000_003, 10_000_002, 10_000_003 })
            AssertRemovedAfterContactAndBeam(body, node, requireAnalyze: true);
    }

    [Fact]
    public void UserFrictionInInitial_WarnsOnce()
    {
        var msg = Loc.Get("Contact.Warn.FrictionInInit");
        var (p, mesh) = TwoSided();
        p.StructTemplates[0].ContactIgnoreFrictionInit = false;
        p.AnalysisMode = "staged";
        p.Stages.Add(new StageModel
        {
            Id = 1, Name = "土墙", Seq = 0,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "activate" } },
        });
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        Assert.Equal(1, input.Contact!.Warnings.Count(w => w == msg));
        var tcl = Write(path => new TclStagedWriter().Write(input, path));
        Assert.Equal(1, CountOf(tcl, "CONTACT_WARN"));
        Assert.Contains(TclResultDump.EscapeLabel(msg), tcl);

        var (stat, statMesh) = TwoSided();
        stat.StructTemplates[0].ContactIgnoreFrictionInit = false;
        var staticInput = TclElasticStaticWriter.BuildFromProject(stat, statMesh);
        Assert.Equal(1, staticInput.Contact!.Warnings.Count(w => w == msg));
        var staticTcl = Write(path => new TclElasticStaticWriter().Write(staticInput, path));
        Assert.Equal(1, CountOf(staticTcl, "CONTACT_WARN"));
        Assert.Contains(TclResultDump.EscapeLabel(msg), staticTcl);
    }

    [Fact]
    public void IgnoredFriction_OrWallAfterInitial_DoesNotWarn()
    {
        var msg = Loc.Get("Contact.Warn.FrictionInInit");
        var (kept, mesh) = TwoSided();
        kept.AnalysisMode = "staged";
        kept.Stages.Add(new StageModel
        {
            Id = 1, Name = "土墙", Seq = 0,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "activate" } },
        });
        var keptInput = TclStagedWriter.BuildFromProject(kept, mesh);
        Assert.DoesNotContain(msg, keptInput.Contact!.Warnings);

        var (later, laterMesh) = TwoSided();
        later.AnalysisMode = "staged";
        later.StructTemplates[0].ContactIgnoreFrictionInit = false;
        later.Stages.Add(new StageModel { Id = 1, Name = "土", Seq = 0 });
        later.Stages.Add(new StageModel
        {
            Id = 2, Name = "建墙", Seq = 1,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "activate" } },
        });
        var laterInput = TclStagedWriter.BuildFromProject(later, laterMesh);
        Assert.DoesNotContain(msg, laterInput.Contact!.Warnings);
    }

    [Fact]
    public void ExcavateOneSide_RemovesThatContact()
    {
        var (p, mesh) = TwoSided();
        p.AnalysisMode = "staged";
        p.Stages.Add(new StageModel { Id = 1, Name = "土", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 2, Name = "建墙", Seq = 1,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "activate" } },
        });
        p.Stages.Add(new StageModel
        {
            Id = 3, Name = "挖右", Seq = 2,
            Items = { new StageItemModel { Kind = "region", TargetId = 2, Action = "deactivate" } },
        });
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        var tcl = Write(path => new TclStagedWriter().Write(input, path));
        var stage1 = StageBody(tcl, 1);
        Assert.Contains(" 0.4 ", stage1);
        var body = tcl[tcl.IndexOf("STAGE_END=1", StringComparison.Ordinal)..];
        var gone = input.Contact!.Pairs.Where(pair => body.Contains($"remove element {pair.Tag}", StringComparison.Ordinal)).ToList();
        var kept = input.Contact.Pairs.Where(pair => !gone.Contains(pair)).ToList();
        Assert.NotEmpty(kept);
        Assert.NotEmpty(gone);
        Assert.True(kept.All(pair => pair.Side == kept[0].Side));
        Assert.True(gone.All(pair => pair.Side == gone[0].Side && pair.Side != kept[0].Side));
        foreach (var pair in kept)
        {
            Assert.DoesNotContain($"remove node {pair.Bridge}", body);
            Assert.DoesNotContain($"remove node {pair.Twin}", body);
        }
    }

    [Fact]
    public void ForcePerMetre_DividesThickness_AndOpeningIsNegativeGap()
    {
        var c = new ContactSample(1, 0, 0, 1, 0, 0, 1, 2000, 500, 0.001, 2, 0.5);
        Assert.Equal(1, ContactPost.FnPerMetre(c), 6);
        Assert.Equal(0.25, ContactPost.FtPerMetre(c), 6);
        Assert.Equal(-1, ContactPost.OpeningMm(c), 6);
        var open = new ContactSample(2, 0, 0, 1, 0, 0, 1, 0, 0, -0.002, 1, 0.5);
        Assert.Equal(2, ContactPost.OpeningMm(open), 6);
    }

    [Fact]
    public void OpenSees_ContactThenExcavate_Analyzes()
    {
        var exe = FindOpenSees();
        if (exe == null) { Console.WriteLine("[SKIP] contact OpenSees: exe missing"); return; }
        var prevExe = Environment.GetEnvironmentVariable("GEO2D_OPENSEES_EXE");
        Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", exe);
        var (p, mesh) = TwoSided();
        p.AnalysisMode = "staged";
        p.StructTemplates[0].ContactKn = 1e7;
        p.StructTemplates[0].ContactKt = 1e6;
        p.Stages.Add(new StageModel { Id = 1, Name = "土", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 2, Name = "建墙", Seq = 1,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "activate" } },
        });
        p.Stages.Add(new StageModel
        {
            Id = 3, Name = "挖右", Seq = 2,
            Items = { new StageItemModel { Kind = "region", TargetId = 2, Action = "deactivate" } },
        });
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_contact_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var tcl = Path.Combine(dir, "contact_staged.tcl");
            new TclStagedWriter().Write(input, tcl);
            var repo = FindRepoRoot();
            var extra = repo != null ? McDllLocator.MergeRuntimePaths(repo, needHs: true, needMc: false) : null;
            var result = new OpenSeesRunner().RunTcl(
                tcl, line => Console.WriteLine(line),
                requireMarkers: new[] { "STAGED_OK", "CONTACT_FILE_OK" },
                hintDir: repo ?? Path.GetDirectoryName(exe),
                extraPathDirs: extra is { Count: > 0 } ? extra : null);
            Assert.Contains("STAGED_OK", result.Output);
            Assert.Equal(3, CountOf(result.Output, "ANALYZE_RC=0"));
            Assert.DoesNotContain("ANALYZE_RC=1", result.Output);
            Assert.DoesNotContain("ANALYZE_RC=-3", result.Output);
            var contactFile = Path.Combine(dir, "contact_2.out");
            Assert.True(File.Exists(contactFile), "开挖后应仍有剩余侧接触结果");
            var lines = File.ReadAllLines(contactFile).Where(s => s.Trim().Length > 0).ToList();
            Assert.NotEmpty(lines);
            foreach (var line in lines)
            {
                var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var fx = double.Parse(parts[1], CultureInfo.InvariantCulture);
                var fy = double.Parse(parts[2], CultureInfo.InvariantCulture);
                var pressure = double.Parse(parts[4], CultureInfo.InvariantCulture);
                var gap = double.Parse(parts[3], CultureInfo.InvariantCulture);
                Assert.InRange(pressure, 0, 1e8);
                Assert.True(Math.Abs(fy) <= 0.4 * Math.Abs(fx) + 1e-3, $"切向力超库仑上限: {line}");
                Assert.InRange(gap, -0.05, 0.05);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", prevExe);
            try { Directory.Delete(dir, true); } catch { /* 临时目录 */ }
        }
    }

    [Fact]
    public void OpenSees_DeactivateWall_ThenReactivate_Analyzes()
    {
        var exe = FindOpenSees();
        if (exe == null) { Console.WriteLine("[SKIP] contact deactivate OpenSees: exe missing"); return; }
        var prevExe = Environment.GetEnvironmentVariable("GEO2D_OPENSEES_EXE");
        Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", exe);
        var (p, mesh) = TwoSided();
        p.AnalysisMode = "staged";
        p.StructTemplates[0].ContactKn = 1e7;
        p.StructTemplates[0].ContactKt = 1e6;
        p.Stages.Add(new StageModel { Id = 1, Name = "土", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 2, Name = "建墙", Seq = 1,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "activate" } },
        });
        p.Stages.Add(new StageModel
        {
            Id = 3, Name = "拆墙", Seq = 2,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "deactivate" } },
        });
        p.Stages.Add(new StageModel
        {
            Id = 4, Name = "再建", Seq = 3,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "activate" } },
        });
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_contact_off_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var tcl = Path.Combine(dir, "deactivate_wall.tcl");
            new TclStagedWriter().Write(input, tcl);
            var result = new OpenSeesRunner().RunTcl(
                tcl, line => Console.WriteLine(line),
                requireMarkers: new[] { "STAGED_OK" },
                hintDir: Path.GetDirectoryName(exe));
            Assert.Contains("STAGED_OK", result.Output);
            Assert.Equal(4, CountOf(result.Output, "ANALYZE_RC=0"));
            Assert.DoesNotContain("ANALYZE_RC=-3", result.Output);
            Assert.DoesNotContain("Umfpackgenlinsolver::solve", result.Output);
            if (result.ExitCode != 0)
                Assert.Equal(unchecked((int)0xC0000005), result.ExitCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", prevExe);
            try { Directory.Delete(dir, true); } catch { /* 临时目录 */ }
        }
    }

    [Fact]
    public void ContactWarnings_AreNotDuplicatedInBoundaryWarnings()
    {
        var (p, mesh) = TwoSided();
        // 只留一侧土、设高 μ、取消忽略摩擦，触发多条接触警告。
        mesh.Elements.RemoveAll(e => e.RegionId == 2);
        p.Regions.RemoveAll(r => r.Id == 2);
        p.StructTemplates[0].ContactMu = 2.0;
        p.StructTemplates[0].ContactIgnoreFrictionInit = false;
        var input = TclElasticStaticWriter.BuildFromProject(p, mesh);
        Assert.Empty(input.BoundaryWarnings);
        Assert.NotNull(input.Contact);
        Assert.Equal(3, input.Contact!.Warnings.Count);
        var tcl = Write(path => new TclElasticStaticWriter().Write(input, path));
        Assert.Equal(3, CountOf(tcl, "CONTACT_WARN"));
        Assert.Equal(0, CountOf(tcl, "WARNING:"));
    }

    [Fact]
    public void DeactivateWallWithPointMoment_DropsTwinFromLaterLoadPattern()
    {
        var (p, mesh) = TwoSided();
        p.AnalysisMode = "staged";
        p.Points.Add(new GeoPoint { Id = 1, X = 1, Y = 1 });
        p.Loads.Add(new LoadModel { Id = 2, Name = "M", Type = "point_moment", Target = "P1", Magnitude = 5000 });
        p.Stages.Add(new StageModel { Id = 1, Name = "土", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 2, Name = "建墙加弯矩", Seq = 1,
            Items =
            {
                new StageItemModel { Kind = "struct", TargetId = 1, Action = "activate" },
                new StageItemModel { Kind = "load", TargetId = 2, Action = "activate" },
            },
        });
        p.Stages.Add(new StageModel
        {
            Id = 3, Name = "拆墙", Seq = 2,
            Items =
            {
                new StageItemModel { Kind = "struct", TargetId = 1, Action = "deactivate" },
                new StageItemModel { Kind = "load", TargetId = 2, Action = "deactivate" },
            },
        });
        var tcl = Write(path => new TclStagedWriter().Write(TclStagedWriter.BuildFromProject(p, mesh), path));
        var stage1 = StageBody(tcl, 1);
        Assert.Contains("load 10000003 0 0 5000", stage1);
        var stage2 = StageBody(tcl, 2);
        Assert.Contains("remove node 10000003", stage2);
        Assert.DoesNotContain("load 10000003 ", stage2);
    }

    [Fact]
    public void HsDeactivateWallWithPointMoment_RemovesOldPatternBeforeDroppingTwin()
    {
        var (p, mesh) = TwoSidedHs();
        p.Points.Add(new GeoPoint { Id = 1, X = 1, Y = 1 });
        p.Loads.Add(new LoadModel { Id = 2, Name = "M", Type = "point_moment", Target = "P1", Magnitude = 5000 });
        p.Stages.Add(new StageModel { Id = 1, Name = "土", Seq = 0 });
        p.Stages.Add(new StageModel
        {
            Id = 2, Name = "建墙加弯矩", Seq = 1,
            Items =
            {
                new StageItemModel { Kind = "struct", TargetId = 1, Action = "activate" },
                new StageItemModel { Kind = "load", TargetId = 2, Action = "activate" },
            },
        });
        p.Stages.Add(new StageModel
        {
            Id = 3, Name = "拆墙", Seq = 2,
            Items =
            {
                new StageItemModel { Kind = "struct", TargetId = 1, Action = "deactivate" },
                new StageItemModel { Kind = "load", TargetId = 2, Action = "deactivate" },
            },
        });
        var tcl = Write(path => new TclHsStagedWriter().Write(TclHsStagedWriter.BuildFromProject(p, mesh), path));
        var stage1 = HsSolveBody(tcl, 1);
        Assert.Contains("load 10000003 0 0 5000", stage1);
        var stage2 = HsSolveBody(tcl, 2);
        var dropPat = stage2.IndexOf("remove loadPattern ", StringComparison.Ordinal);
        var dropTwin = stage2.IndexOf("remove node 10000003", StringComparison.Ordinal);
        Assert.True(dropPat >= 0 && dropTwin > dropPat, "须先拆旧 loadPattern 再删孪生节点");
        Assert.DoesNotContain("load 10000003 ", stage2);
    }

    [Fact]
    public void EmbeddedCantileverPile_KeepsToeContinuous_SplitsUnstructuredRightSide_AndAnalyzes()
    {
        var (p, mesh) = EmbeddedCantilever(hardeningSoil: false);
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Contact);
        var member = Assert.Single(input.Contact!.Members);
        // 埋入端头节点 5（(2,1)）被下方连续土绕过，不得切开，转由 BondedTips 承担端承。
        Assert.Contains(5, member.BondedTips);
        Assert.DoesNotContain(input.Contact.Splits, sp => sp.Original == 5);
        Assert.DoesNotContain(input.Contact.Pairs, pair => pair.OriginalSoil == 5);
        // 内部墙节点 8（(2,2)）右侧存在仅顶点相接的三角形单元 40，必须随右侧连通分量一起改接到对分节点 5000008。
        var rightCorner = input.Cells.Single(c => c.Tag == 40);
        Assert.Contains(ContactIds.SplitNode(8), rightCorner.Conn);
        Assert.DoesNotContain(8, rightCorner.Conn);

        var exe = FindOpenSees();
        if (exe == null) { Console.WriteLine("[SKIP] embedded cantilever OpenSees: exe missing"); return; }
        var prevExe = Environment.GetEnvironmentVariable("GEO2D_OPENSEES_EXE");
        Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", exe);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_contact_cant_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var tcl = Path.Combine(dir, "cantilever.tcl");
            new TclStagedWriter().Write(input, tcl);
            var text = File.ReadAllText(tcl);
            Assert.DoesNotContain("KrylovNewton", text);
            Assert.Contains(" 0.4 ", StageBody(text, 1));
            var repo = FindRepoRoot();
            var extra = repo != null ? McDllLocator.MergeRuntimePaths(repo, needHs: true, needMc: false) : null;
            var result = new OpenSeesRunner().RunTcl(
                tcl, line => Console.WriteLine(line),
                requireMarkers: new[] { "STAGED_OK", "CONTACT_FILE_OK" },
                hintDir: repo ?? Path.GetDirectoryName(exe),
                extraPathDirs: extra is { Count: > 0 } ? extra : null);
            Assert.Equal(3, CountOf(result.Output, "ANALYZE_RC=0"));
            Assert.DoesNotContain("ANALYZE_RC=-3", result.Output);
            var disp2 = File.ReadAllLines(Path.Combine(dir, TclStagedWriter.DispOutName(2)))
                .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .Where(a => a.Length >= 3)
                .ToDictionary(a => int.Parse(a[0], CultureInfo.InvariantCulture),
                    a => (Ux: double.Parse(a[1], CultureInfo.InvariantCulture), Uy: double.Parse(a[2], CultureInfo.InvariantCulture)));
            // 右侧上部开挖后，悬臂桩顶应向右（+x）变形。
            Assert.True(disp2[ContactIds.TwinNode(11)].Ux > 0, "开挖右侧后悬臂桩顶应向坑内（+x）位移");
        }
        finally
        {
            Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", prevExe);
            try { Directory.Delete(dir, true); } catch { /* 临时目录 */ }
        }
    }

    [Fact]
    public void EmbeddedCantileverPile_HardeningSoil_ActivatesAndExcavates_WithNewton()
    {
        var (p, mesh) = EmbeddedCantilever(hardeningSoil: true);
        var input = TclHsStagedWriter.BuildFromProject(p, mesh);
        Assert.NotNull(input.Contact);
        Assert.Contains(5, Assert.Single(input.Contact!.Members).BondedTips);

        var exe = FindOpenSees();
        if (exe == null) { Console.WriteLine("[SKIP] HS embedded cantilever OpenSees: exe missing"); return; }
        var prevExe = Environment.GetEnvironmentVariable("GEO2D_OPENSEES_EXE");
        Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", exe);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_contact_hscant_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var tcl = Path.Combine(dir, "hs_cantilever.tcl");
            new TclHsStagedWriter().Write(input, tcl);
            var text = File.ReadAllText(tcl);
            Assert.DoesNotContain("KrylovNewton", text);
            Assert.Contains(" 0.4 ", HsSolveBody(text, 1));
            var repo = FindRepoRoot();
            var extra = repo != null ? McDllLocator.MergeRuntimePaths(repo, needHs: true, needMc: false) : null;
            var result = new OpenSeesRunner().RunTcl(
                tcl, line => Console.WriteLine(line),
                requireMarkers: new[] { "STAGED_OK", "CONTACT_FILE_OK" },
                hintDir: repo ?? Path.GetDirectoryName(exe),
                extraPathDirs: extra is { Count: > 0 } ? extra : null);
            Assert.DoesNotContain("ANALYZE_RC=-3", result.Output);
            Assert.Contains("STAGED_OK", result.Output);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", prevExe);
            try { Directory.Delete(dir, true); } catch { /* 临时目录 */ }
        }
    }

    /// <summary>
    /// 埋入式悬臂桩网格：x∈[0,4], y∈[0,3]，桩位于 x=2, y∈[1,3]（端头节点 5 埋在连续土体中，下方有单元 1、2 包绕）。
    /// 并在内部节点 8 的右侧放一个仅顶点相接的非结构三角形单元（tag=40），覆盖 Gmsh 非结构网格对分场景。
    /// </summary>
    private static (ProjectData Project, MeshTablesData Mesh) EmbeddedCantilever(bool hardeningSoil)
    {
        var p = new ProjectData { AnalysisMode = "staged", InitMethod = "gravity" };
        p.Meta.Add(new MetaEntry { Key = "thickness", Value = "1" });
        if (hardeningSoil)
        {
            p.Materials.Add(new MaterialModel
            {
                Id = 1, Name = "hs", Type = "HardeningSoil", E = 90e6, Nu = 0.2, Rho = 1800,
                PropsJson = """{"E50":3.0e7,"Eoed":3.0e7,"Eur":9.0e7,"m":0.5,"c":20000,"phi":28,"psi":0,"nu":0.2,"pref":1.0e5}""",
            });
        }
        else
        {
            p.Materials.Add(new MaterialModel { Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800 });
        }
        p.Regions.Add(new RegionModel { Id = 1, Name = "keep", MaterialId = 1 });
        p.Regions.Add(new RegionModel { Id = 2, Name = "exc_right", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 2, Name = "left", Edge = "left", FixUx = 1, FixUy = 0 });
        p.Boundaries.Add(new BoundaryModel { Id = 3, Name = "right", Edge = "right", FixUx = 1, FixUy = 0 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
        p.StructTemplates.Add(new StructTemplate
        {
            Id = 1, Name = "pile", Type = "pile", E = 30e9, D = 0.8, Spacing = 1.2, Interface = "contact",
            ContactMu = 0.4,
            ContactKn = hardeningSoil ? 1e9 : 1e7,
            ContactKt = hardeningSoil ? 1e8 : 1e6,
            ContactIgnoreFrictionInit = true,
        });
        p.StructMembers.Add(new StructMember
        {
            Id = 1, Name = "P1", TemplateId = 1,
            ChainJson = JsonSerializer.Serialize(new[] { new[] { 2.0, 1.0 }, new[] { 2.0, 2.0 }, new[] { 2.0, 3.0 } }),
        });
        p.Stages.Add(new StageModel { Id = 1, Name = "初应力", Seq = 0, Steps = hardeningSoil ? 4 : 1 });
        p.Stages.Add(new StageModel
        {
            Id = 2, Name = "激活悬臂桩", Seq = 1, Steps = hardeningSoil ? 4 : 1,
            Items = { new StageItemModel { Kind = "struct", TargetId = 1, Action = "activate" } },
        });
        p.Stages.Add(new StageModel
        {
            Id = 3, Name = "开挖右上", Seq = 2, Steps = hardeningSoil ? 4 : 1,
            Items = { new StageItemModel { Kind = "region", TargetId = 2, Action = "deactivate" } },
        });

        var mesh = new MeshTablesData();
        mesh.Nodes.Add(new MeshNodeRow { Id = 1, X = 0, Y = 0 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 2, X = 2, Y = 0 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 3, X = 4, Y = 0 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 4, X = 0, Y = 1 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 5, X = 2, Y = 1 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 6, X = 4, Y = 1 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 7, X = 0, Y = 2 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 8, X = 2, Y = 2 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 9, X = 4, Y = 2 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 10, X = 0, Y = 3 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 11, X = 2, Y = 3 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 12, X = 4, Y = 3 });
        // 底部连续土（绕过桩端 5）
        mesh.Elements.Add(new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 5, N4 = 4, RegionId = 1 });
        mesh.Elements.Add(new MeshElementRow { Id = 2, ElemType = "quad", N1 = 2, N2 = 3, N3 = 6, N4 = 5, RegionId = 1 });
        // 左侧土（不挖）
        mesh.Elements.Add(new MeshElementRow { Id = 3, ElemType = "quad", N1 = 4, N2 = 5, N3 = 8, N4 = 7, RegionId = 1 });
        mesh.Elements.Add(new MeshElementRow { Id = 5, ElemType = "quad", N1 = 7, N2 = 8, N3 = 11, N4 = 10, RegionId = 1 });
        // 右侧中层：用两个三角形拼成 [5,6,9,8]（HS 只支持 quad，所以 HS 时仍用 quad；弹性时用两三角形测试仅顶点相接单元 40）
        if (hardeningSoil)
        {
            mesh.Elements.Add(new MeshElementRow { Id = 4, ElemType = "quad", N1 = 5, N2 = 6, N3 = 9, N4 = 8, RegionId = 1 });
        }
        else
        {
            // 三角形 4 贴着墙段 (5,8)；三角形 40 仅在顶点 8 与墙相接（不贴墙段）！
            mesh.Elements.Add(new MeshElementRow { Id = 4, ElemType = "tri", N1 = 5, N2 = 6, N3 = 8, RegionId = 1 });
            mesh.Elements.Add(new MeshElementRow { Id = 40, ElemType = "tri", N1 = 6, N2 = 9, N3 = 8, RegionId = 1 });
        }
        // 右侧上层（阶段 2 开挖）
        mesh.Elements.Add(new MeshElementRow { Id = 6, ElemType = "quad", N1 = 8, N2 = 9, N3 = 12, N4 = 11, RegionId = 2 });
        return (p, mesh);
    }

    private static (ProjectData Project, MeshTablesData Mesh) TwoSidedHs()
    {
        var (p, mesh) = TwoSided();
        p.AnalysisMode = "staged";
        var mat = p.Materials[0];
        mat.Type = "HardeningSoil";
        mat.PropsJson = """{"E50":3.0e7,"Eoed":3.0e7,"Eur":9.0e7,"m":0.5,"c":1000,"phi":30,"psi":0,"nu":0.2,"pref":1.0e5}""";
        return (p, mesh);
    }

    private static string StageBody(string tcl, int index)
    {
        var begin = tcl.IndexOf($"STAGE_BEGIN={index}", StringComparison.Ordinal);
        var end = tcl.IndexOf($"STAGE_END={index}", StringComparison.Ordinal);
        Assert.True(begin >= 0 && end > begin, $"缺少阶段 {index} 标记");
        return tcl[begin..end];
    }

    /// <summary>硬化土施工阶段的单元生死写在 <c>STAGE_SOLVE</c> 与 <c>STAGE_BEGIN</c> 之间。</summary>
    private static string HsSolveBody(string tcl, int index)
    {
        var begin = tcl.IndexOf($"STAGE_SOLVE={index}:", StringComparison.Ordinal);
        var end = tcl.IndexOf($"STAGE_BEGIN={index}:", StringComparison.Ordinal);
        Assert.True(begin >= 0 && end > begin, $"缺少 HS 阶段 {index} 标记");
        return tcl[begin..end];
    }

    /// <summary>
    /// 拆墙步里，接触和梁先拆，悬空节点随后删除。
    /// 弹性施工阶段这一步一定 analyze。硬化土在只有构件钝化、土体和荷载都没变时可能不 analyze，删除仍须落在本步求解块里；若本步有 analyze，必须在删除之后。
    /// </summary>
    private static void AssertRemovedAfterContactAndBeam(string body, int node, bool requireAnalyze = true)
    {
        var at = body.IndexOf($"remove node {node}", StringComparison.Ordinal);
        Assert.True(at > 0, $"拆墙步缺少 remove node {node}");
        var contact = body.IndexOf("remove element 30000001", StringComparison.Ordinal);
        var beam = body.IndexOf("remove element 10010001", StringComparison.Ordinal);
        Assert.True(contact >= 0 && contact < at, "接触单元应在删除悬空节点之前拆除");
        Assert.True(beam >= 0 && beam < at, "梁单元应在删除悬空节点之前拆除");
        var analyze = body.IndexOf("analyze ", StringComparison.Ordinal);
        if (requireAnalyze)
        {
            var after = body.IndexOf("analyze ", at, StringComparison.Ordinal);
            Assert.True(after > at, "悬空节点应在本步 analyze 之前删除");
        }
        else if (analyze >= 0)
            Assert.True(analyze > at, "本步若 analyze，悬空节点必须已经删除");
    }

    private static int CountOf(string text, string token)
    {
        var n = 0;
        var i = 0;
        while ((i = text.IndexOf(token, i, StringComparison.Ordinal)) >= 0)
        {
            n++;
            i += token.Length;
        }
        return n;
    }

    private static string? FindRepoRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null)
        {
            if (File.Exists(Path.Combine(d.FullName, "OpenStrata2D.sln"))) return d.FullName;
            d = d.Parent;
        }
        return null;
    }

    private static string? FindOpenSees()
    {
        var exe = OpenSeesRunner.FindExe(AppContext.BaseDirectory);
        if (exe != null) return exe;
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null)
        {
            var cand = Path.Combine(d.FullName, "artifacts", "solvers", "OpenSees.exe");
            if (File.Exists(cand)) return cand;
            d = d.Parent;
        }
        return null;
    }

    private static string Write(Action<string> write)
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_contact_tcl_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "m.tcl");
        try
        {
            write(path);
            return File.ReadAllText(path);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* 临时目录 */ } }
    }
}
