using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Post;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

public class SolverIntegrityTests
{
    [Fact]
    public void Srm_OnlyPhysicalTrialFailuresMayBoundSearch()
    {
        static OpenSeesRunner.RunResult Run(string text, int rc = 0) => new() { Output = text, ExitCode = rc };
        const string ok = "ANALYZE_RC=0\r\nDISP_FILE_OK\r\nSTRESS_FILE_OK\r\n";
        Assert.True(SrmCsharpSolve.TrialConverged(Run(ok)));
        Assert.False(SrmCsharpSolve.TrialConverged(Run("CTestNormDispIncr failed to converge\nANALYZE_RC=-3\n", -3)));
        Assert.False(SrmCsharpSolve.TrialConverged(Run("WARNING NewtonRaphson::solveCurrentStep() -the LinearSysOfEqn failed in solve()\nANALYZE_RC=-3\n", -3)));
        Assert.Throws<InvalidOperationException>(() => SrmCsharpSolve.TrialConverged(
            Run("CTestNormDispIncr failed to converge\nANALYZE_RC=-3\n", unchecked((int)0xc0000005))));
        Assert.Throws<InvalidOperationException>(() => SrmCsharpSolve.TrialConverged(Run("ANALYZE_RC=-3", -3)));
        Assert.Throws<InvalidOperationException>(() => SrmCsharpSolve.TrialConverged(Run("ANALYZE_RC=0\nDISP_FILE_OK")));
        Assert.Throws<InvalidOperationException>(() => SrmCsharpSolve.TrialConverged(Run(ok, -1)));
        Assert.False(Run("STAGE_BEGIN=2:STAGED_OK").HasMarker("STAGED_OK"));
        Assert.False(Run("ANALYZE_RC=01").Ok);
    }

    [Fact]
    public void Srm_UsesThicknessAndOnlyActiveAdditionalBodyLoad()
    {
        var p = new ProjectData();
        p.Meta.Add(new MetaEntry { Key = "thickness", Value = "2.5" });
        p.Loads.Add(new LoadModel { Id = 1, Type = "gravity" });
        p.Loads.Add(new LoadModel { Id = 2, Type = "body", Kh = 0.2 });
        var inactive = StagedSrmCoupling.CloneForTrial(p, 1, new(), new HashSet<long>());
        Assert.Equal(2.5, TclMech.ReadThickness(inactive));
        Assert.Equal(1, Assert.Single(inactive.Loads).Id);
        Assert.Equal(2, StagedSrmCoupling.CloneForTrial(p, 1, new(), new HashSet<long> { 2 }).Loads.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("1 0 0\n2 0")]
    [InlineData("1 NaN 1")]
    [InlineData("1 0 1e500")]
    [InlineData("1 1 1\n1 0 0")]
    public void InvalidResults_CannotBecomeZeroDisplacement(string text)
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, text);
            Assert.Throws<InvalidDataException>(() => ElasticStaticCsharpSolve.ParseDisp(file));
            File.WriteAllText(file, "1 0 0 NaN");
            Assert.Throws<InvalidDataException>(() => ElasticStaticCsharpSolve.ParseStress(file));
            File.WriteAllText(file, "1 0");
            Assert.Throws<InvalidDataException>(() => SeepageCsharpSolve.ParseHead(file, [1, 2]));
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Hs_NoSummaryForPartialStages()
    {
        var d = Directory.CreateTempSubdirectory("os2d-partial-");
        try
        {
            var input = new TclHsStagedWriter.Input();
            input.Points[1] = (0, 0);
            input.Stages.Add(new());
            input.Stages.Add(new());
            File.WriteAllText(Path.Combine(d.FullName, HsStagedCsharpSolve.DispOutName(0)), "1 0 0");
            Assert.Throws<FileNotFoundException>(() =>
                HsStagedCsharpSolve.WriteResultFiles(new(), new(), input, d.FullName));
            Assert.False(File.Exists(Path.Combine(d.FullName, "post.json")));
            Assert.False(File.Exists(Path.Combine(d.FullName, "result.json")));
        }
        finally { d.Delete(true); }
    }

    [Fact]
    public void Query_SkipsExcavatedAndMissingNodes()
    {
        var d = new PostData();
        d.Nodes[1] = (0, 0);
        d.Nodes[2] = (1, 0);
        d.Nodes[3] = (2, 0);
        d.Nodes[4] = (1, 1);
        d.AllCells.Add((1, [1, 2, 4], 1));
        d.AllCells.Add((2, [2, 3, 4], 1));
        var t = new PostTarget();
        d.Targets["now"] = t;
        t.Inactive.Add(1);
        d.SetTarget("now");
        t.Disp[1] = (0, 0);
        Assert.Null(PostQuery.NearestResultNode(d, t, 0, 0));
        t.Disp[3] = (0, 0.01);
        Assert.Equal(3L, PostQuery.NearestResultNode(d, t, 0, 0));
        t.Head[4] = 10;
        Assert.Equal(4L, PostQuery.NearestResultNode(d, t, 0, 0));
    }

    [Fact]
    public void StageLabel_CannotSubstituteTclOrAddMarkers()
    {
        Assert.Equal("A\\[1] \\$x \\\"test\\\"  STAGED_OK", TclResultDump.EscapeLabel("A[1] $x \"test\"\r\nSTAGED_OK"));
    }

}
