using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

public class NumericTextTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(".")]
    [InlineData("-")]
    [InlineData("-.")]
    [InlineData("0.")]
    [InlineData("12.")]
    [InlineData("-3.")]
    public void Incomplete_States_Recognized(string text)
    {
        Assert.True(NumericText.IsIncomplete(text));
        Assert.False(NumericText.TryParse(text, out _));
    }

    [Theory]
    [InlineData("0.8", 0.8)]
    [InlineData("0,8", 0.8)]
    [InlineData(".5", 0.5)]
    [InlineData("-1.25", -1.25)]
    [InlineData("1", 1.0)]
    public void Complete_Parses(string text, double expected)
    {
        Assert.False(NumericText.IsIncomplete(text));
        Assert.True(NumericText.TryParse(text, out var v));
        Assert.Equal(expected, v, 12);
    }

    [Fact]
    public void Typing_Sequence_0_dot_8()
    {
        Assert.False(NumericText.IsIncomplete("0"));
        Assert.True(NumericText.TryParse("0", out var z));
        Assert.Equal(0, z);
        Assert.True(NumericText.IsIncomplete("0."));
        Assert.False(NumericText.TryParse("0.", out _));
        Assert.True(NumericText.TryParse("0.8", out var v));
        Assert.Equal(0.8, v, 12);
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("nan")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("1e999")]
    public void NonFinite_Rejected(string text)
    {
        Assert.False(NumericText.TryParse(text, out var v));
        Assert.Equal(0, v);
    }
}
