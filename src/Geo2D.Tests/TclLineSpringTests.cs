using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 线弹性边界：全球 kh/kv 集总、旧边弹簧不乘厚度、中途出生零力、各力学写出与边界页。
/// </summary>
public class TclLineSpringTests
{
    static (ProjectData Project, MeshTablesData Mesh, Dictionary<int, (double X, double Y)> Points) MiniRect()
    {
        var p = new ProjectData { AnalysisMode = "static" };
        p.Points.Add(new GeoPoint { Id = 1, X = 0, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 2, X = 2, Y = 0 });
        p.Points.Add(new GeoPoint { Id = 3, X = 2, Y = 1 });
        p.Points.Add(new GeoPoint { Id = 4, X = 0, Y = 1 });
        p.Edges.Add(new GeoEdge { Id = 10, StartId = 1, EndId = 2 });
        p.Edges.Add(new GeoEdge { Id = 12, StartId = 4, EndId = 1 });
        p.Materials.Add(new MaterialModel { Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 1e7, Nu = 0.3, Rho = 2000 });
        p.Regions.Add(new RegionModel { Id = 1, Name = "R1", MaterialId = 1 });
        var mesh = new MeshTablesData();
        mesh.Nodes.Add(new MeshNodeRow { Id = 1, X = 0, Y = 0 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 2, X = 2, Y = 0 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 3, X = 2, Y = 1 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 4, X = 0, Y = 1 });
        mesh.Elements.Add(new MeshElementRow { Id = 1, N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 });
        mesh.EdgeSegs.Add(new MeshEdgeSegRow { Id = 1, N1 = 1, N2 = 2, GeoEdgeId = 10, Seq = 0 });
        mesh.EdgeSegs.Add(new MeshEdgeSegRow { Id = 2, N1 = 4, N2 = 1, GeoEdgeId = 12, Seq = 0 });
        var points = mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y));
        return (p, mesh, points);
    }

    static void Apply(
        ProjectData p, MeshTablesData mesh, Dictionary<int, (double X, double Y)> points,
        out List<(int Node, double Kx, double Ky)> springs, out List<string> warnings)
    {
        var fix = new Dictionary<int, (int, int)>();
        springs = new List<(int Node, double Kx, double Ky)>();
        var disps = new Dictionary<(int, int), double>();
        warnings = new List<string>();
        TclConstraints.Apply(fix, springs, disps, p, mesh, points, TclMech.ReadThickness(p), warnings: warnings);
    }

    [Fact]
    public void ReadThickness_CaseInsensitive_InvalidFallsBackToOne()
    {
        var p = new ProjectData();
        Assert.Equal(1.0, TclMech.ReadThickness(p));
        p.Meta.Add(new MetaEntry { Key = "Thickness", Value = "2.5" });
        Assert.Equal(2.5, TclMech.ReadThickness(p));
        p.Meta[0].Value = "0";
        Assert.Equal(1.0, TclMech.ReadThickness(p));
        p.Meta[0].Value = "abc";
        Assert.Equal(1.0, TclMech.ReadThickness(p));
    }

    [Fact]
    public void LineSpring_TotalStiffness_MeshInsensitive()
    {
        const double kh = 1000, kv = 2000, t = 2;
        var (p, mesh, points) = MiniRect();
        p.Meta.Add(new MetaEntry { Key = "thickness", Value = t.ToString(CultureInfo.InvariantCulture) });
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "w", Target = "E10", Type = "line_spring", Kx = kh, Ky = kv });
        Apply(p, mesh, points, out var coarse, out _);
        // 底边长 2。总刚度 = k·t·L，与分段无关。
        Assert.Equal(kh * t * 2, coarse.Sum(s => s.Kx), 6);
        Assert.Equal(kv * t * 2, coarse.Sum(s => s.Ky), 6);

        mesh.Nodes.Add(new MeshNodeRow { Id = 5, X = 1, Y = 0 });
        mesh.EdgeSegs.Clear();
        mesh.EdgeSegs.Add(new MeshEdgeSegRow { Id = 1, N1 = 1, N2 = 5, GeoEdgeId = 10, Seq = 0 });
        mesh.EdgeSegs.Add(new MeshEdgeSegRow { Id = 2, N1 = 5, N2 = 2, GeoEdgeId = 10, Seq = 1 });
        points[5] = (1, 0);
        Apply(p, mesh, points, out var fine, out _);
        Assert.Equal(coarse.Sum(s => s.Kx), fine.Sum(s => s.Kx), 6);
        Assert.Equal(coarse.Sum(s => s.Ky), fine.Sum(s => s.Ky), 6);
        var mid = fine.Single(s => s.Node == 5);
        Assert.Equal(kh * t * 1.0, mid.Kx, 6);
        Assert.Equal(kv * t * 1.0, mid.Ky, 6);
    }

    [Fact]
    public void LineSpring_SlantedEdge_GlobalAxes_NoOrient()
    {
        var (p, mesh, points) = MiniRect();
        p.Meta.Add(new MetaEntry { Key = "thickness", Value = "2" });
        mesh.Nodes[1].X = 3;
        mesh.Nodes[1].Y = 4;
        points[2] = (3, 4);
        mesh.EdgeSegs.RemoveAll(s => s.GeoEdgeId == 12);
        const double kh = 400, kv = 800;
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "sl", Target = "E10", Type = "line_spring", Kx = kh, Ky = kv });
        Apply(p, mesh, points, out var springs, out _);
        var len = 5.0;
        foreach (var s in springs)
        {
            Assert.Equal(kh * 2 * (len / 2), s.Kx, 6);
            Assert.Equal(kv * 2 * (len / 2), s.Ky, 6);
            Assert.Equal(kh / kv, s.Kx / s.Ky, 8);
        }
        var sb = new StringBuilder();
        TclConstraints.EmitGroundSprings(sb, springs, points);
        var tcl = sb.ToString();
        Assert.DoesNotContain("-orient", tcl);
        Assert.DoesNotContain("setNodeDisp", tcl);
        Assert.Contains("-dir 1 2", tcl);
        Assert.Contains("node 60000001", tcl);
        Assert.Contains("fix 60000001 1 1", tcl);
    }

    [Fact]
    public void LineSpring_Corner_KxKy_AccumulateSeparately()
    {
        var (p, mesh, points) = MiniRect();
        p.Meta.Add(new MetaEntry { Key = "thickness", Value = "2" });
        p.Constraints.Add(new ConstraintModel
        {
            Id = 1, Name = "corner", Target = "E10 E12", Type = "line_spring", Kx = 1000, Ky = 2000
        });
        Apply(p, mesh, points, out var springs, out _);
        // E10 长 2，E12 长 1。角点 1 的影响长度 1.5。
        var n1 = springs.Single(s => s.Node == 1);
        Assert.Equal(1000 * 2 * 1.5, n1.Kx, 6);
        Assert.Equal(2000 * 2 * 1.5, n1.Ky, 6);
        var n2 = springs.Single(s => s.Node == 2);
        Assert.Equal(1000 * 2 * 1.0, n2.Kx, 6);
        Assert.Equal(2000 * 2 * 1.0, n2.Ky, 6);
        var n4 = springs.Single(s => s.Node == 4);
        Assert.Equal(1000 * 2 * 0.5, n4.Kx, 6);
        Assert.Equal(2000 * 2 * 0.5, n4.Ky, 6);
    }

    [Fact]
    public void LineSpring_SameDirectionFix_SkippedWithWarning()
    {
        var (p, mesh, points) = MiniRect();
        p.Constraints.Add(new ConstraintModel { Id = 2, Name = "pin", Target = "P1", Type = "fixed" });
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "w", Target = "E10", Type = "line_spring", Kx = 1000, Ky = 2000 });
        var fix = new Dictionary<int, (int, int)>();
        var springs = new List<(int Node, double Kx, double Ky)>();
        var warnings = new List<string>();
        TclConstraints.Apply(fix, springs, new Dictionary<(int, int), double>(), p, mesh, points, 1.0, warnings: warnings);
        Assert.DoesNotContain(springs, s => s.Node == 1);
        Assert.Contains(springs, s => s.Node == 2 && s.Kx == 1000 && s.Ky == 2000);
        Assert.Contains(warnings, w => w.Contains("节点 1", StringComparison.Ordinal) && w.Contains("UX", StringComparison.Ordinal));
        Assert.Contains(warnings, w => w.Contains("节点 1", StringComparison.Ordinal) && w.Contains("UY", StringComparison.Ordinal));
        var sb = new StringBuilder();
        TclConstraints.EmitWarnings(sb, warnings);
        Assert.Contains("puts \"WARNING:", sb.ToString());
    }

    [Fact]
    public void LineSpring_MissingEdgeSegs_Throws_NoMeshMapFallback()
    {
        var (p, mesh, points) = MiniRect();
        p.MeshMap.Add(new GeoMeshMap { Dim = 1, GeoId = 10, NodeCount = 2, NodeIdsJson = "[1,2]" });
        mesh.EdgeSegs.Clear();
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "w", Target = "E10", Type = "line_spring", Kx = 1, Ky = 1 });
        var ex = Assert.Throws<InvalidOperationException>(() =>
            Apply(p, mesh, points, out _, out _));
        Assert.Contains("mesh_edge_segs", ex.Message);
    }

    [Fact]
    public void LineSpring_NonEdgeTarget_Throws()
    {
        var (p, mesh, points) = MiniRect();
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "w", Target = "P1", Type = "line_spring", Kx = 1, Ky = 1 });
        var ex = Assert.Throws<InvalidOperationException>(() => Apply(p, mesh, points, out _, out _));
        Assert.Contains("E*", ex.Message);
    }

    [Fact]
    public void MatTag_NearLimit_Throws()
    {
        TclConstraints.RequireMatTag(TclConstraints.MatTagLimit - 9);
        Assert.Throws<InvalidOperationException>(() => TclConstraints.RequireMatTag(TclConstraints.MatTagLimit - 8));
    }

    [Fact]
    public void Runtime_StageOff_And_StiffnessChange_RebuildsWithoutSetNodeDisp()
    {
        var points = new Dictionary<int, (double X, double Y)> { [2] = (1.5, 0.25) };
        var live = new HashSet<int> { 2 };
        var rt = new TclStageBoundary.Runtime();
        var on = new StringBuilder();
        rt.Sync(on, new Dictionary<int, (int, int)>(), new[] { (2, 100.0, 40.0) }, points, live);
        var born = on.ToString();
        Assert.Contains("node 60000002 1.5 0.25", born);
        Assert.Contains("fix 60000002 1 1", born);
        Assert.Contains("element zeroLength 50000000", born);
        Assert.DoesNotContain("setNodeDisp", born);
        Assert.DoesNotContain("-orient", born);
        Assert.DoesNotContain("InitStressMaterial", born);

        var changed = new StringBuilder();
        rt.Sync(changed, new Dictionary<int, (int, int)>(), new[] { (2, 250.0, 40.0) }, points, live);
        var rebuild = changed.ToString();
        Assert.Contains("remove element 50000000", rebuild);
        Assert.Contains("remove node 60000002", rebuild);
        Assert.Contains("element zeroLength 50000001", rebuild);
        Assert.Contains("node 60000002 1.5 0.25", rebuild);
        Assert.DoesNotContain("setNodeDisp", rebuild);

        var off = new StringBuilder();
        rt.Sync(off, new Dictionary<int, (int, int)>(), Array.Empty<(int, double, double)>(), points, live);
        var gone = off.ToString();
        Assert.Contains("remove element 50000001", gone);
        Assert.Contains("remove node 60000002", gone);
        Assert.DoesNotContain("setNodeDisp", gone);
        Assert.DoesNotContain("element zeroLength", gone);
    }

    [Fact]
    public void OpenSees_MidActivation_NewSpringForceIsZero()
    {
        var exe = FindOpenSees();
        if (exe == null)
        {
            Console.WriteLine("[SKIP] OpenSees_MidActivation: OpenSees.exe not found");
            return;
        }
        var points = new Dictionary<int, (double X, double Y)> { [2] = (1, 0) };
        var live = new HashSet<int> { 1, 2 };
        var rt = new TclStageBoundary.Runtime();
        var birth = new StringBuilder();
        rt.Sync(birth, new Dictionary<int, (int, int)>(), new[] { (2, 100.0, 0.0) }, points, live);
        var rebuild = new StringBuilder();
        rt.Sync(rebuild, new Dictionary<int, (int, int)>(), new[] { (2, 250.0, 0.0) }, points, live);
        var script = birth.ToString() + rebuild.ToString();
        Assert.DoesNotContain("setNodeDisp", script);
        Assert.DoesNotContain("-orient", script);

        var tcl = new StringBuilder();
        tcl.AppendLine("wipe");
        tcl.AppendLine("model BasicBuilder -ndm 2 -ndf 2");
        tcl.AppendLine("node 1 0.0 0.0");
        tcl.AppendLine("node 2 1.0 0.0");
        tcl.AppendLine("fix 1 1 1");
        tcl.AppendLine("fix 2 0 1");
        tcl.AppendLine("uniaxialMaterial Elastic 1 1000.0");
        tcl.AppendLine("element truss 1 1 2 1.0 1");
        tcl.AppendLine("timeSeries Linear 1");
        tcl.AppendLine("pattern Plain 1 1 {");
        tcl.AppendLine("  load 2 100.0 0.0");
        tcl.AppendLine("}");
        tcl.AppendLine("constraints Transformation");
        tcl.AppendLine("numberer RCM");
        tcl.AppendLine("system BandGeneral");
        tcl.AppendLine("test NormDispIncr 1.0e-8 20");
        tcl.AppendLine("algorithm Newton");
        tcl.AppendLine("integrator LoadControl 1.0");
        tcl.AppendLine("analysis Static");
        tcl.AppendLine("set ok [analyze 1]");
        tcl.AppendLine("puts \"ANALYZE_RC=$ok\"");
        tcl.AppendLine("if {$ok != 0} { exit $ok }");
        tcl.AppendLine("puts \"UX0=[nodeDisp 2 1]\"");
        tcl.Append(birth);
        tcl.AppendLine("set f0 [eleForce 50000000]");
        tcl.AppendLine("puts \"ELE_FORCE0=$f0\"");
        tcl.AppendLine("wipeAnalysis");
        tcl.AppendLine("constraints Transformation");
        tcl.AppendLine("numberer RCM");
        tcl.AppendLine("system BandGeneral");
        tcl.AppendLine("test NormDispIncr 1.0e-8 20");
        tcl.AppendLine("algorithm Newton");
        tcl.AppendLine("integrator LoadControl 0.0");
        tcl.AppendLine("analysis Static");
        tcl.AppendLine("set okB [analyze 1]");
        tcl.AppendLine("puts \"ANALYZE_BIRTH=$okB\"");
        tcl.AppendLine("puts \"ELE_FORCE1=[eleForce 50000000]\"");
        tcl.AppendLine("puts \"UX1=[nodeDisp 2 1]\"");
        tcl.Append(rebuild);
        tcl.AppendLine("puts \"ELE_FORCE2=[eleForce 50000001]\"");
        tcl.AppendLine("wipeAnalysis");
        tcl.AppendLine("constraints Transformation");
        tcl.AppendLine("numberer RCM");
        tcl.AppendLine("system BandGeneral");
        tcl.AppendLine("test NormDispIncr 1.0e-8 20");
        tcl.AppendLine("algorithm Newton");
        tcl.AppendLine("integrator LoadControl 0.0");
        tcl.AppendLine("analysis Static");
        tcl.AppendLine("set okR [analyze 1]");
        tcl.AppendLine("puts \"ANALYZE_REBORN=$okR\"");
        tcl.AppendLine("puts \"ELE_FORCE3=[eleForce 50000001]\"");
        tcl.AppendLine("puts \"UX2=[nodeDisp 2 1]\"");
        tcl.AppendLine("exit");

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_lspring_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "birth.tcl");
        try
        {
            File.WriteAllText(path, tcl.ToString(), new UTF8Encoding(false));
            var run = new OpenSeesRunner().RunTcl(path, line => Console.WriteLine(line),
                requireMarkers: new[] { "ELE_FORCE1=", "ELE_FORCE3=" },
                hintDir: Path.GetDirectoryName(exe));
            Assert.Equal(0, run.ExitCode);
            Assert.Contains("ANALYZE_BIRTH=0", run.Output);
            Assert.Contains("ANALYZE_REBORN=0", run.Output);
            AssertNear(run.Output, "UX0=", 0.1);
            AssertNear(run.Output, "UX1=", 0.1);
            AssertNear(run.Output, "UX2=", 0.1);
            AssertForceNearZero(run.Output, "ELE_FORCE0=");
            AssertForceNearZero(run.Output, "ELE_FORCE1=");
            AssertForceNearZero(run.Output, "ELE_FORCE2=");
            AssertForceNearZero(run.Output, "ELE_FORCE3=");
            Assert.DoesNotContain("setNodeDisp", tcl.ToString());
        }
        finally { try { Directory.Delete(dir, true); } catch { /* 临时目录 */ } }
    }

    [Fact]
    public void Writers_LineSpring_UsesRealThickness_OldSpringDoesNot()
    {
        var (p, mesh, _) = MiniRect();
        p.Meta.Add(new MetaEntry { Key = "Thickness", Value = "2.5" });
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "old", Target = "E10", Type = "spring", Kx = 1000, Ky = 0 });
        var elastic = TclElasticStaticWriter.BuildFromProject(p, mesh);
        Assert.Equal(2.5, elastic.Thickness);
        Assert.All(elastic.Springs, s => Assert.Equal(1000, s.Kx, 6));
        var oldTcl = WriteElastic(elastic);
        Assert.Contains("PlaneStrain 2.5", oldTcl);
        Assert.Contains("uniaxialMaterial Elastic 900000 1000", oldTcl);
        Assert.DoesNotContain("1500", oldTcl);

        p.Constraints.Clear();
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "w", Target = "E10", Type = "line_spring", Kx = 1000, Ky = 0 });
        elastic = TclElasticStaticWriter.BuildFromProject(p, mesh);
        // 底边长 2，两端各 1：K = 1000*2.5*1 = 2500。总刚度 5000。
        Assert.Equal(5000, elastic.Springs.Sum(s => s.Kx), 6);
        var lineTcl = WriteElastic(elastic);
        Assert.Contains("constraints Transformation", lineTcl);
        Assert.Contains("uniaxialMaterial Elastic 900000 2500", lineTcl);
        Assert.DoesNotContain("-orient", lineTcl);
        Assert.DoesNotContain("setNodeDisp", lineTcl);
        Assert.DoesNotContain("WARNING:", lineTcl);
    }

    [Fact]
    public void Writers_ElasticMcHsMixedEigen_AcceptLineSpring()
    {
        var (p, mesh, _) = MiniRect();
        p.Meta.Add(new MetaEntry { Key = "thickness", Value = "2" });
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "w", Target = "E10", Type = "line_spring", Kx = 1000, Ky = 500 });
        Assert.True(ElasticStaticCsharpSolve.ShouldUse(p));
        var el = TclElasticStaticWriter.BuildFromProject(p, mesh);
        Assert.Equal(4000, el.Springs.Sum(s => s.Kx), 4);
        AssertScript(WriteElastic(el));

        var mc = CloneMini(p);
        mc.Materials[0].Type = "MohrCoulomb";
        mc.Materials[0].C = 10e3;
        mc.Materials[0].Phi = 30;
        mc.Materials[0].Psi = 0;
        Assert.True(DpStaticCsharpSolve.ShouldUse(mc));
        var dp = TclDpStaticWriter.BuildFromProject(mc, mesh);
        Assert.Equal(4000, dp.Springs.Sum(s => s.Kx), 4);
        AssertScript(WriteToTemp(path => new TclDpStaticWriter().Write(dp, path)));

        var hs = CloneMini(p);
        var hm = hs.Materials[0];
        hm.Type = "HardeningSoil";
        hm.E = 9e7; hm.Nu = 0.2; hm.Rho = 1800; hm.C = 1e4; hm.Phi = 30; hm.Psi = 0;
        HardeningSoilProps.ApplyToMaterial(hm, HardeningSoilProps.Parse(hm));
        Assert.True(HsOpenseesCsharpSolve.ShouldUse(hs));
        var hsIn = TclHsStaticWriter.BuildFromProject(hs, mesh);
        Assert.Equal(4000, hsIn.Springs.Sum(s => s.Kx), 4);
        AssertScript(WriteToTemp(path => new TclHsStaticWriter().Write(hsIn, path)));

        var mixed = CloneMini(p);
        mixed.Materials.Add(new MaterialModel { Id = 2, Name = "fill", Type = "ElasticIsotropic", E = 20e6, Nu = 0.3, Rho = 1600 });
        var hsMat = mixed.Materials[0];
        hsMat.Type = "HardeningSoil";
        hsMat.E = 9e7; hsMat.Nu = 0.2; hsMat.Rho = 1800; hsMat.C = 1e4; hsMat.Phi = 30; hsMat.Psi = 0;
        HardeningSoilProps.ApplyToMaterial(hsMat, HardeningSoilProps.Parse(hsMat));
        mixed.Regions.Add(new RegionModel { Id = 2, Name = "fill", MaterialId = 2 });
        var mixedMesh = new MeshTablesData();
        foreach (var n in mesh.Nodes) mixedMesh.Nodes.Add(n);
        foreach (var e in mesh.Elements) mixedMesh.Elements.Add(e);
        foreach (var s in mesh.EdgeSegs) mixedMesh.EdgeSegs.Add(s);
        mixedMesh.Elements.Add(new MeshElementRow { Id = 2, N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 2 });
        Assert.True(MixedStaticCsharpSolve.ShouldUse(mixed));
        var mx = TclMixedStaticWriter.BuildFromProject(mixed, mixedMesh);
        Assert.True(mx.Springs.Sum(s => s.Kx) > 0);
        AssertScript(WriteToTemp(path => new TclMixedStaticWriter().Write(mx, path)));

        var eigen = CloneMini(p);
        eigen.AnalysisMode = "eigen";
        eigen.EigenNumModes = 1;
        Assert.True(EigenCsharpSolve.ShouldUse(eigen));
        var eig = TclEigenModalWriter.BuildFromProject(eigen, mesh);
        Assert.Equal(2.0, eig.Thickness);
        Assert.Equal(4000, eig.Springs.Sum(s => s.Kx), 4);
        AssertScript(WriteToTemp(path => new TclEigenModalWriter().Write(eig, path)));
    }

    [Fact]
    public void StagedWriter_MidActivation_NoSetNodeDisp()
    {
        var p = new ProjectData { AnalysisMode = "staged" };
        p.Meta.Add(new MetaEntry { Key = "thickness", Value = "2" });
        p.Materials.Add(new MaterialModel { Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800 });
        p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
        p.Boundaries.Add(new BoundaryModel { Id = 1, Name = "base", Edge = "bottom", FixUx = 1, FixUy = 1 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "g", Type = "gravity", Gy = -9.81, Target = "*" });
        p.Constraints.Add(new ConstraintModel { Id = 7, Name = "w", Target = "E11", Type = "line_spring", Kx = 1000, Ky = 500 });
        p.Stages.Add(new StageModel
        {
            Id = 10, Name = "初始", Seq = 0,
            Items = { new StageItemModel { Kind = "constraint", TargetId = 7, Action = "deactivate" } }
        });
        p.Stages.Add(new StageModel
        {
            Id = 11, Name = "加上", Seq = 1,
            Items = { new StageItemModel { Kind = "constraint", TargetId = 7, Action = "activate" } }
        });
        var mesh = new MeshTablesData();
        mesh.Nodes.Add(new MeshNodeRow { Id = 1, X = 0, Y = 0 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 2, X = 1, Y = 0 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 3, X = 1, Y = 1 });
        mesh.Nodes.Add(new MeshNodeRow { Id = 4, X = 0, Y = 1 });
        mesh.Elements.Add(new MeshElementRow { Id = 1, N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 });
        mesh.EdgeSegs.Add(new MeshEdgeSegRow { Id = 1, N1 = 4, N2 = 3, GeoEdgeId = 11, Seq = 0 });
        Assert.True(StagedCsharpSolve.ShouldUse(p));
        var input = TclStagedWriter.BuildFromProject(p, mesh);
        Assert.Equal(2, input.Thickness);
        var tcl = WriteToTemp(path => new TclStagedWriter().Write(input, path));
        var i1 = tcl.IndexOf("STAGE_BEGIN=1", StringComparison.Ordinal);
        Assert.True(i1 > 0, tcl);
        Assert.DoesNotContain("zeroLength", tcl[..i1]);
        Assert.Contains("zeroLength", tcl[i1..]);
        Assert.Contains("constraints Transformation", tcl);
        Assert.DoesNotContain("setNodeDisp", tcl);
        Assert.DoesNotContain("-orient", tcl);
        Assert.DoesNotContain("InitStressMaterial", tcl);
    }

    [Fact]
    public void Db_SpringFrame_RoundTrip_And_MissingColumn()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_lsframe_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            p.Constraints.Add(new ConstraintModel
            {
                Id = 1, Name = "w", Target = "E1", Type = "line_spring", Kx = 1500, Ky = 2500, SpringFrame = "global"
            });
            db.Save(p);
            var loaded = db.Load(p.DbPath!);
            Assert.Equal("line_spring", loaded.Constraints[0].Type);
            Assert.Equal(1500, loaded.Constraints[0].Kx);
            Assert.Equal("global", loaded.Constraints[0].SpringFrame);
            var json = new ScriptGenerator().ParamsJson(loaded);
            Assert.Contains("\"spring_frame\": \"global\"", json);

            using (var conn = new SqliteConnection($"Data Source={p.DbPath}"))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "ALTER TABLE constraints DROP COLUMN spring_frame";
                cmd.ExecuteNonQuery();
            }
            var old = db.Load(p.DbPath!);
            Assert.Equal("line_spring", old.Constraints[0].Type);
            Assert.Equal("global", old.Constraints[0].SpringFrame);
            Assert.Equal(1500, old.Constraints[0].Kx);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* 临时目录 */ } }
    }

    [Fact]
    public void SeparateWindows_DoubleClick_KeepsSpringType_And_AddbcRejectsUnknown()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_lspage_" + Guid.NewGuid().ToString("N"));
        try
        {
            var vm = new MainViewModel { Headless = true };
            string? shown = null;
            vm.ShowWindow = n => shown = n;
            vm.CreateRectGravityProject(dir);
            var spring = new ConstraintModel { Id = 90, Name = "old", Type = "spring", Target = "E1", Kx = 10, Ky = 20 };
            vm.Constraints.Add(spring);
            vm.Project!.Constraints.Add(spring);
            vm.EditNodeCommand.Execute(new TreeNodeViewModel("s", "constraint", spring));
            Assert.Equal("bound-spring", shown);
            Assert.Equal("spring", vm.BoundDialogMode);
            Assert.Equal("spring", vm.BoundConstraintType);
            Assert.Equal("spring", vm.SelectedConstraint!.Type);
            vm.BoundConstraintType = "hinge";
            Assert.Equal("spring", vm.SelectedConstraint.Type);

            var line = new ConstraintModel { Id = 91, Name = "line", Type = "line_spring", Target = "E1", Kx = 3000, Ky = 4000, SpringFrame = "global" };
            vm.Constraints.Add(line);
            vm.Project.Constraints.Add(line);
            shown = null;
            vm.EditNodeCommand.Execute(new TreeNodeViewModel("l", "constraint", line));
            Assert.Equal("bound-line-spring", shown);
            Assert.Equal("line_spring", vm.BoundDialogMode);
            Assert.Equal("line_spring", vm.BoundConstraintType);
            Assert.Equal("line_spring", vm.SelectedConstraint!.Type);
            Assert.Equal("3", vm.BoundLineKh);
            Assert.Equal("4", vm.BoundLineKv);
            vm.BoundLineKh = "1.5";
            vm.BoundLineKv = "2.5";
            Assert.Equal(1500, vm.SelectedConstraint.Kx);
            Assert.Equal(2500, vm.SelectedConstraint.Ky);
            vm.BoundConstraintType = "hinge";
            Assert.Equal("line_spring", vm.SelectedConstraint.Type);
            Assert.True(vm.ShowLineSpringNote);
            Assert.False(vm.ShowConstraintTypePicker);
            Assert.Equal(Loc.Get("Bound.TargetKind.Line"), vm.PageTargetKindChoices.Single(c => c.Id == "line").Label);

            vm.ConfirmBoundaryCommand.Execute(null);
            Assert.Contains(vm.Project.Constraints, c => c.Id == 91 && c.Type == "line_spring" && c.Kx == 1500 && c.Ky == 2500);

            vm.BeginBoundDialogSession("disp");
            Assert.Equal("disp", vm.SelectedConstraint!.Type);
            Assert.Equal(Loc.Get("Bound.Disp.DefaultName", vm.Constraints.Count + 1), vm.SelectedConstraint.Name);
            vm.SelectedConstraint.Ux = 0.002;
            vm.SelectedConstraint.Uy = -0.001;
            vm.ConfirmBoundaryCommand.Execute(null);
            Assert.Contains(vm.Project.Constraints, c => c.Type == "disp" && c.Ux == 0.002 && c.Uy == -0.001);
            vm.BeginBoundDialogSession("nodal_head");
            Assert.Equal("nodal_head", vm.BoundDialogMode);
            Assert.NotNull(vm.SelectedSeepageBc);
            Assert.Null(vm.SelectedConstraint);
            vm.SelectedSeepageBc!.Name = "水头甲";
            vm.SelectedSeepageBc.Value = 3.5;
            vm.ConfirmBoundaryCommand.Execute(null);
            Assert.Contains(vm.Project.SeepageBcs, s => s.Kind == "nodal_head" && s.Name == "水头甲" && s.Value == 3.5);
            Assert.Contains(vm.Project.Constraints, c => c.Id == 91 && c.Type == "line_spring" && c.Kx == 1500);

            var before = vm.Constraints.Count;
            var mi = typeof(MainViewModel).GetMethod("RunScriptExtAsync",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(mi);
            var bad = (Task<bool>)mi!.Invoke(vm, new object[] { "addbc", "roller target=E1" })!;
            Assert.Throws<FormatException>(() => bad.GetAwaiter().GetResult());
            Assert.Equal(before, vm.Constraints.Count);
            var ok = (Task<bool>)mi.Invoke(vm, new object[] { "addbc", "line_spring target=E1 kx=1000 ky=2000" })!;
            Assert.True(ok.GetAwaiter().GetResult());
            Assert.Equal("line_spring", vm.Constraints[^1].Type);
            Assert.Equal(1000, vm.Constraints[^1].Kx);
            Assert.Equal("global", vm.Constraints[^1].SpringFrame);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* 临时目录 */ } }
    }

    [Fact]
    public void SeparateWindows_LineSpring_KeepsEdgesWhenAnotherWindowOpens()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_lsswitch_" + Guid.NewGuid().ToString("N"));
        try
        {
            var vm = new MainViewModel { Headless = true };
            string? shown = null;
            vm.ShowWindow = n => shown = n;
            vm.CreateRectGravityProject(dir);
            var ids = vm.Project!.Edges.Select(e => e.Id).OrderBy(id => id).Take(2).ToList();
            Assert.Equal(2, ids.Count);
            var target = "E" + ids[0].ToString(CultureInfo.InvariantCulture)
                         + ",E" + ids[1].ToString(CultureInfo.InvariantCulture);
            vm.BeginBoundDialogSession("line_spring");
            Assert.Equal("bound-line-spring", MainViewModel.BoundToolKey(vm.BoundDialogMode));
            Assert.Equal("line_spring", vm.SelectedConstraint!.Type);
            Assert.Equal(Loc.Get("Bound.LineSpring.DefaultName", vm.Constraints.Count + 1), vm.SelectedConstraint.Name);
            vm.SelectedConstraint.Target = target;
            vm.BoundLineKh = "2000";
            vm.BoundLineKv = "8000";
            Assert.Equal(2_000_000, vm.SelectedConstraint.Kx);
            Assert.Equal(8_000_000, vm.SelectedConstraint.Ky);
            Assert.Equal(new[] { "line" }, vm.PageTargetKindChoices.Select(c => c.Id).ToArray());
            Assert.Equal(Loc.Get("Bound.TargetKind.Line"), vm.PageTargetKindChoices[0].Label);
            vm.ApplyEditsCommand.Execute(null);
            var saved = vm.Constraints.Single(c => c.Type == "line_spring");

            vm.BeginBoundDialogSession("spring");
            Assert.Equal("spring", vm.SelectedConstraint!.Type);
            Assert.NotEqual("hinge", vm.SelectedConstraint.Type);
            Assert.Equal(Loc.Get("Bound.NodeSpring.DefaultName", vm.Constraints.Count + 1), vm.SelectedConstraint.Name);
            Assert.Equal(target, saved.Target);
            Assert.Equal(2_000_000, saved.Kx);
            Assert.Equal(8_000_000, saved.Ky);

            vm.BeginBoundDialogSession("constraint");
            Assert.Equal("hinge", vm.SelectedConstraint!.Type);
            vm.BeginBoundDialogSession("disp");
            Assert.Equal("disp", vm.SelectedConstraint!.Type);
            vm.BeginBoundDialogSession("nodal_head");
            Assert.Null(vm.SelectedConstraint);
            Assert.Equal("nodal_head", vm.SelectedSeepageBc!.Kind);
            vm.BeginBoundDialogSession("seepage_face");
            Assert.Equal("seepage_face", vm.SelectedSeepageBc!.Kind);
            Assert.Equal(target, saved.Target);
            Assert.Equal("line_spring", saved.Type);

            shown = null;
            vm.EditNodeCommand.Execute(new TreeNodeViewModel("l", "constraint", saved));
            Assert.Equal("bound-line-spring", shown);
            Assert.Equal("line_spring", vm.SelectedConstraint!.Type);
            Assert.Equal(target, vm.SelectedConstraint.Target);
            Assert.Equal(2_000_000, vm.SelectedConstraint.Kx);
            Assert.Equal(8_000_000, vm.SelectedConstraint.Ky);
            Assert.Equal("line", vm.BoundTargetKind);
            Assert.Equal(new[] { "line" }, vm.PageTargetKindChoices.Select(c => c.Id).ToArray());
            Assert.False(vm.ShowConstraintTypePicker);
            vm.BoundConstraintType = "hinge";
            Assert.Equal("line_spring", vm.SelectedConstraint.Type);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* 临时目录 */ } }
    }

    [Fact]
    public void SeparateWindows_Xaml_TypePickerOnlyOnConstraintWindow()
    {
        var root = FindRepoRoot();
        var constraint = File.ReadAllText(Path.Combine(root, "src", "Geo2D.App", "Views", "BoundaryWindow.xaml"));
        var line = File.ReadAllText(Path.Combine(root, "src", "Geo2D.App", "Views", "LineSpringWindow.xaml"));
        var spring = File.ReadAllText(Path.Combine(root, "src", "Geo2D.App", "Views", "NodeSpringWindow.xaml"));
        Assert.Contains("BoundConstraintType", constraint);
        Assert.DoesNotContain("BoundConstraintType", line);
        Assert.DoesNotContain("BoundConstraintType", spring);
        Assert.DoesNotContain("Content=\"{Binding}\"", line);
        Assert.DoesNotContain("Content=\"{Binding}\"", spring);
        Assert.Contains("PageTargetKindChoices", line);
        Assert.Contains("DisplayMemberPath=\"Label\"", line);
        Assert.Contains("BoundLineKh", line);
        Assert.Contains("BoundNodeKx", spring);
        Assert.Contains("WindowStartupLocation=\"Manual\"", line);
        Assert.Contains("WindowStartupLocation=\"Manual\"", spring);
        Assert.DoesNotContain("CenterOwner", line);
        var page = File.ReadAllText(Path.Combine(root, "src", "Geo2D.App", "ViewModels", "MainViewModel.BoundaryPage.cs"));
        Assert.DoesNotContain("BeginBoundDialogSession(", page);
        var mw = File.ReadAllText(Path.Combine(root, "src", "Geo2D.App", "Views", "MainWindow.xaml.cs"));
        var iBound = mw.IndexOf("IsBoundToolKey(name)", StringComparison.Ordinal);
        var iRecent = mw.IndexOf("TryWindow", StringComparison.Ordinal);
        Assert.True(iBound >= 0 && iRecent > iBound);
        Assert.Contains("PlaceGeomLeft", mw);
    }

    static void AssertScript(string tcl)
    {
        Assert.Contains("constraints Transformation", tcl);
        Assert.Contains("zeroLength", tcl);
        Assert.DoesNotContain("-orient", tcl);
        Assert.DoesNotContain("setNodeDisp", tcl);
        Assert.DoesNotContain("InitStressMaterial", tcl);
    }

    static string WriteElastic(TclElasticStaticWriter.Input input) =>
        WriteToTemp(path => new TclElasticStaticWriter().Write(input, path));

    static string WriteToTemp(Action<string> write)
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_lstcl_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "m.tcl");
        try
        {
            write(path);
            return File.ReadAllText(path);
        }
        finally { try { Directory.Delete(dir, true); } catch { /* 临时目录 */ } }
    }

    static ProjectData CloneMini(ProjectData src)
    {
        var p = new ProjectData { AnalysisMode = src.AnalysisMode };
        foreach (var m in src.Meta) p.Meta.Add(new MetaEntry { Key = m.Key, Value = m.Value });
        foreach (var m in src.Materials)
            p.Materials.Add(new MaterialModel { Id = m.Id, Name = m.Name, Type = m.Type, E = m.E, Nu = m.Nu, Rho = m.Rho });
        foreach (var r in src.Regions)
            p.Regions.Add(new RegionModel { Id = r.Id, Name = r.Name, MaterialId = r.MaterialId });
        foreach (var c in src.Constraints)
            p.Constraints.Add(new ConstraintModel
            {
                Id = c.Id, Name = c.Name, Target = c.Target, Type = c.Type, Kx = c.Kx, Ky = c.Ky
            });
        return p;
    }

    static void AssertNear(string output, string key, double expect)
    {
        var line = output.Split('\n').Select(s => s.Trim()).Last(s => s.StartsWith(key, StringComparison.Ordinal));
        var rhs = line[(line.IndexOf('=') + 1)..].Trim();
        var value = double.Parse(rhs, CultureInfo.InvariantCulture);
        Assert.True(Math.Abs(value - expect) < 1e-6, line);
    }

    static void AssertForceNearZero(string output, string key)
    {
        var line = output.Split('\n').Select(s => s.Trim()).Last(s => s.StartsWith(key, StringComparison.Ordinal));
        var rhs = line[(line.IndexOf('=') + 1)..];
        var nums = Regex.Matches(rhs, @"[-+]?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?");
        Assert.True(nums.Count > 0, line);
        foreach (Match m in nums)
        {
            var v = double.Parse(m.Value, CultureInfo.InvariantCulture);
            Assert.True(Math.Abs(v) < 1e-5, line);
        }
    }

    static string? FindOpenSees()
    {
        var env = Environment.GetEnvironmentVariable("GEO2D_OPENSEES_EXE");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var cand = Path.Combine(dir.FullName, "artifacts", "solvers", "OpenSees.exe");
            if (File.Exists(cand)) return cand;
            dir = dir.Parent;
        }
        return null;
    }

    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Views", "MainWindow.xaml")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Geo2D repo root not found from " + AppContext.BaseDirectory);
    }
}
