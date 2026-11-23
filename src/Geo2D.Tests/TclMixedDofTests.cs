using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>土 ndf=2 / 梁 ndf=3 混用时的约束处理器选择。</summary>
public class TclMixedDofTests
{
    [Fact]
    public void ConstraintsLine_NullPlan_Plain()
    {
        Assert.Equal(TclMixedDof.PlainLine, TclMixedDof.ConstraintsLine(null));
        Assert.False(TclMixedDof.HasMixedNdf(null));
        Assert.False(TclMixedDof.NeedsMpHandler(null));
    }

    [Fact]
    public void ConstraintsLine_SpringsOnly_Transformation()
    {
        Assert.Equal(
            TclMixedDof.TransformationLine,
            TclMixedDof.ConstraintsLine(null, springsOrDisps: true));
        Assert.True(TclMixedDof.NeedsMpHandler(null, springsOrDisps: true));
    }

    [Fact]
    public void ConstraintsLine_Twins_Penalty_EvenWithSprings()
    {
        var plan = new TclStructElems.Plan();
        plan.Twins[1] = TclStructElems.StructNodeBase + 1;
        Assert.True(TclMixedDof.HasMixedNdf(plan));
        Assert.Equal(TclMixedDof.PenaltyLine, TclMixedDof.ConstraintsLine(plan));
        Assert.Equal(
            TclMixedDof.PenaltyLine,
            TclMixedDof.ConstraintsLine(plan, springsOrDisps: true));
    }

    [Fact]
    public void MixedTest_UsesNormUnbalance_NotDispIncr()
    {
        Assert.Contains("NormUnbalance", TclMixedDof.MixedTestLine);
        Assert.DoesNotContain("NormDispIncr", TclMixedDof.MixedTestLine);
        Assert.DoesNotContain("1.0e8", TclMixedDof.MixedTestLine);
    }

    [Fact]
    public void TestLine_Twins_NormUnbalance_Else_DispIncr()
    {
        var plan = new TclStructElems.Plan();
        plan.Twins[1] = TclStructElems.StructNodeBase + 1;
        Assert.Equal(TclMixedDof.MixedTestLine, TclMixedDof.TestLine(plan));
        Assert.Equal(TclMixedDof.DispIncrTestLine, TclMixedDof.TestLine(null));
    }
}
