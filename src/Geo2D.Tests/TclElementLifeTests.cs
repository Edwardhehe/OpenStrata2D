using System.Text;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>单元生死：相邻阶段差集决定是否写出应变清零过程。</summary>
public class TclElementLifeTests
{
    /// <summary>纯开挖：后续阶段是前一阶段的子集，不写 geo2d_born_match。</summary>
    [Fact]
    public void LaterStageActivates_PureExcavation_IsFalse()
    {
        Assert.False(TclElementLife.LaterStageActivates(new int[][]
        {
            new[] { 1, 2 },
            new[] { 1 },
        }));
    }

    /// <summary>先挖后填：单元曾在更早阶段出现，相对紧邻上一阶段仍是新激活。</summary>
    [Fact]
    public void LaterStageActivates_ExcavateThenBackfill_IsTrue()
    {
        Assert.True(TclElementLife.LaterStageActivates(new int[][]
        {
            new[] { 1, 2 },
            new[] { 1 },
            new[] { 1, 2 },
        }));
    }

    /// <summary>重力基线两个分量都存在才抄；新节点仍用已有节点位移平均值并 setNodeDisp -commit。</summary>
    [Fact]
    public void AppendStrainFreeProc_CopiesGravityBaseline_OnlyWhenBothComponentsExist()
    {
        var sb = new StringBuilder();
        TclElementLife.AppendStrainFreeProc(sb);
        var tcl = sb.ToString();
        Assert.Contains("if {[info exists _geoUx($n)] && [info exists _geoUy($n)]}", tcl);
        Assert.Contains("set ux [expr {$ux + [nodeDisp $n 1]}]", tcl);
        Assert.Contains("set uy [expr {$uy + [nodeDisp $n 2]}]", tcl);
        Assert.Contains("setNodeDisp $n 1 $ux -commit", tcl);
        Assert.Contains("setNodeDisp $n 2 $uy -commit", tcl);
        Assert.DoesNotContain("if {[info exists _geoUy($n)]} {", tcl);
    }
}
