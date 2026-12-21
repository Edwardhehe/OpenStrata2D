using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>实算验证支座合力、接地弹簧分量和激活后的变形。</summary>
public class TclReactionTests
{
    private sealed class RequiresOpenSeesAttribute : FactAttribute
    {
        public RequiresOpenSeesAttribute()
        {
            if (OpenSeesRunner.FindExe() == null)
                Skip = "缺少 OpenSees.exe";
        }
    }

    [RequiresOpenSees]
    public void FixedX_ParallelVerticalSprings_IncludeGroundReactionExactlyOnce()
    {
        var tcl = new StringBuilder();
        tcl.AppendLine("""
            wipe
            model BasicBuilder -ndm 2 -ndf 2
            node 1 0 0
            fix 1 1 0
            """);
        var springs = new[] { (1, 0d, 400d), (1, 0d, 600d) };
        TclConstraints.EmitGroundSprings(tcl, springs, new Dictionary<int, (double, double)> { [1] = (0, 0) });
        tcl.AppendLine("timeSeries Linear 1");
        tcl.AppendLine("pattern Plain 1 1 { load 1 10 -100 }");
        Analyze(tcl);
        TclConstraints.EmitWarnings(tcl, ["弹簧 [A] $1 \"B\""]);
        TclReactions.Emit(tcl, springs);

        var result = Run(tcl, "WARNING: 弹簧 [A] $1 \"B\"");
        Assert.Equal(-10d, result["reaction_Rx"]!.GetValue<double>(), 8);
        Assert.Equal(100d, result["reaction_Ry"]!.GetValue<double>(), 8);
        Assert.Equal(0d, result["spring_Rx"]!.GetValue<double>(), 8);
        Assert.Equal(100d, result["spring_Ry"]!.GetValue<double>(), 8);
        Assert.Equal(0.1, result["spring_max_def_m"]!.GetValue<double>(), 8);
    }

    /// <summary>先由杆承担 100 N，再由同刚度弹簧与杆各承担新增的 50 N。激活前的 0.1 m 不计入弹簧变形。</summary>
    [RequiresOpenSees]
    public void MidStageSpring_DeformationStartsAtActivation()
    {
        var tcl = new StringBuilder();
        tcl.AppendLine("""
            wipe
            model BasicBuilder -ndm 2 -ndf 2
            node 1 0 0
            node 2 1 0
            fix 1 1 1
            fix 2 0 1
            uniaxialMaterial Elastic 1 1000
            element truss 1 1 2 1 1
            timeSeries Linear 1
            pattern Plain 1 1 { load 2 100 0 }
            """);
        Analyze(tcl);
        tcl.AppendLine("wipeAnalysis");
        var springs = new[] { (2, 1000d, 0d) };
        new TclStageBoundary.Runtime().Sync(tcl, new Dictionary<int, (int, int)>(), springs,
            new Dictionary<int, (double, double)> { [2] = (1, 0) }, new HashSet<int> { 1, 2 });
        Analyze(tcl);
        TclReactions.Emit(tcl, springs);

        var result = Run(tcl);
        Assert.Equal(-200d, result["reaction_Rx"]!.GetValue<double>(), 8);
        Assert.Equal(-50d, result["spring_Rx"]!.GetValue<double>(), 8);
        Assert.Equal(0.05, result["spring_max_def_m"]!.GetValue<double>(), 8);
    }

    [RequiresOpenSees]
    public void ExcavatedSpringNodes_DoNotContribute()
    {
        var tcl = new StringBuilder();
        tcl.AppendLine("""
            wipe
            model BasicBuilder -ndm 2 -ndf 2
            node 1 0 0
            node 2 1 0
            fix 1 1 1
            fix 2 0 1
            uniaxialMaterial Elastic 1 1000
            element truss 1 1 2 1 1
            timeSeries Linear 1
            pattern Plain 1 1 { load 2 100 0 }
            """);
        Analyze(tcl);
        TclReactions.Emit(tcl, [(12, 1e6, 0.0), (2, 0.0, 100.0), (13, 0.0, 0.0)]);
        var result = Run(tcl);
        Assert.Equal(-100d, result["reaction_Rx"]!.GetValue<double>(), 8);
        Assert.Equal(0d, result["spring_Rx"]!.GetValue<double>());
        Assert.Equal(0d, result["spring_max_def_m"]!.GetValue<double>());
    }

    /// <summary>梁端与土节点绑定位移时，梁端剪力是支反力的一部分。</summary>
    [RequiresOpenSees]
    public void FixedSoilNode_IncludesBeamTwinShear()
    {
        var tcl = new StringBuilder();
        tcl.AppendLine("""
            wipe
            model basic -ndm 2 -ndf 2
            node 1 0 0
            fix 1 1 1
            model basic -ndm 2 -ndf 3
            node 2 0 0
            node 3 0 1
            fix 2 0 0 1
            equalDOF 1 2 1 2
            geomTransf Linear 1
            element elasticBeamColumn 1 2 3 1 3e7 0.1 1
            timeSeries Linear 1
            pattern Plain 1 1 { load 3 10000 -100 0 }
            constraints Penalty 1e12 1e12
            numberer RCM
            system BandGeneral
            test NormDispIncr 1e-8 20
            algorithm Newton
            integrator LoadControl 1.0
            analysis Static
            set ok [analyze 1]
            """);
        TclConvergence.EmitStopUnlessConverged(tcl);
        TclReactions.Emit(tcl, []);
        var result = Run(tcl);
        Assert.Equal(-10000d, result["reaction_Rx"]!.GetValue<double>(), 5);
        Assert.Equal(100d, result["reaction_Ry"]!.GetValue<double>(), 5);
    }

    [Theory]
    [InlineData("")]
    [InlineData("WARNING: SUPPORT_REACTIONS 1 2 0 0 0")]
    [InlineData("SUPPORT_REACTIONS 1 2 0 0")]
    [InlineData("SUPPORT_REACTIONS 1 2 0 0 0 6")]
    [InlineData("SUPPORT_REACTIONS 1 NaN 0 0 0")]
    [InlineData("SUPPORT_REACTIONS 1 2 0 0 1e999")]
    [InlineData("SUPPORT_REACTIONS 1 2 0 -- 0")]
    public void MissingOrCorruptReactionLine_CannotPublishPartialValues(string output)
    {
        var result = new JsonObject();
        Assert.Throws<InvalidDataException>(() => TclReactions.AddTo(result, output, true));
        Assert.Empty(result);
    }

    [Fact]
    public void NoSprings_OmitsSpringFields_OfflineReadOmitsUnknownReactions()
    {
        var result = new JsonObject();
        TclReactions.AddTo(result, null, false);
        Assert.Empty(result);
        TclReactions.AddTo(result, "ANALYZE_RC=0\r\nSUPPORT_REACTIONS -1.25e2 2.5 0 0 0\r\n", false);
        Assert.Equal(2, result.Count);
        Assert.Equal(-125d, result["reaction_Rx"]!.GetValue<double>());
        Assert.Equal(2.5, result["reaction_Ry"]!.GetValue<double>());
    }

    private static void Analyze(StringBuilder tcl)
    {
        tcl.AppendLine("""
            constraints Transformation
            numberer RCM
            system BandGeneral
            test NormDispIncr 1e-8 20
            algorithm Newton
            integrator LoadControl 1.0
            analysis Static
            set ok [analyze 1]
            """);
        TclConvergence.EmitStopUnlessConverged(tcl);
    }

    private static JsonObject Run(StringBuilder tcl, string? expectedWarning = null)
    {
        var dir = Directory.CreateTempSubdirectory("geo2d_reactions_");
        try
        {
            var path = Path.Combine(dir.FullName, "reactions.tcl");
            File.WriteAllText(path, tcl.AppendLine("exit").ToString(), new UTF8Encoding(false));
            var run = new OpenSeesRunner().RunTcl(path, requireMarkers: new[] { "ANALYZE_RC=0" });
            Assert.True(run.Ok, run.Output);
            if (expectedWarning != null) Assert.True(run.HasMarker(expectedWarning), run.Output);
            var result = new JsonObject();
            TclReactions.AddTo(result, run.Output, true);
            return result;
        }
        finally
        {
            dir.Delete(true);
        }
    }
}
