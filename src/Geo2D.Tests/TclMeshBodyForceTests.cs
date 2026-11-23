using System.Globalization;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// 单元体力（b1 b2）行格式：签名顺序必须与 OpenSees 源码一致，
/// 否则自重会被解析成 pressure/rho，或参数个数不符导致单元创建失败。
/// </summary>
public class TclMeshBodyForceTests
{
    private static readonly int[] Quad = { 1, 2, 3, 4 };
    private static readonly int[] Tri = { 1, 2, 3 };

    [Fact]
    public void Quad_WithBody_AppendsPressureRhoPlaceholders()
    {
        var line = TclMesh.SolidElementLine(
            7, Quad, 1.0, 3, TclMesh.QuadKind.Quad, CultureInfo.InvariantCulture, 0.0, -17658.0);

        Assert.StartsWith("element quad 7 1 2 3 4 1 PlaneStrain 3", line);
        // quad 签名：... matTag pressure rho b1 b2
        Assert.EndsWith(" 0.0 0.0 0 -17658", line);
    }

    [Fact]
    public void Quad_WithoutBody_KeepsLegacyShape()
    {
        var line = TclMesh.SolidElementLine(
            7, Quad, 1.0, 3, TclMesh.QuadKind.Quad, CultureInfo.InvariantCulture);

        Assert.Equal("element quad 7 1 2 3 4 1 PlaneStrain 3", line);
    }

    [Fact]
    public void SspQuad_WithBody_AppendsDirectlyAfterThickness()
    {
        var line = TclMesh.SolidElementLine(
            7, Quad, 1.0, 3, TclMesh.QuadKind.SspQuad, CultureInfo.InvariantCulture, 0.0, -17658.0);

        // SSPquad 签名：... matTag type thickness b1 b2（无 pressure/rho 占位）
        Assert.Equal("element SSPquad 7 1 2 3 4 3 PlaneStrain 1 0 -17658", line);
    }

    [Fact]
    public void Tri31_WithBody_AppendsPressureRhoPlaceholders()
    {
        var line = TclMesh.SolidElementLine(
            9, Tri, 1.0, 5, TclMesh.QuadKind.Quad, CultureInfo.InvariantCulture, 0.0, -17658.0);

        // tri31 恰好 11 个剩余参数时才读体力，故同样需要 pressure rho 占位。
        Assert.Equal("element tri31 9 1 2 3 1 PlaneStrain 5 0.0 0.0 0 -17658", line);
    }

    [Fact]
    public void EnhancedQuad_HasNoBodySlot()
    {
        var line = TclMesh.SolidElementLine(
            7, Quad, 1.0, 3, TclMesh.QuadKind.EnhancedQuad, CultureInfo.InvariantCulture, 0.0, -17658.0);

        // enhancedQuad 只接受 ... thk type matTag；传体力不会写出（由调用方保证为 0）。
        Assert.Equal("element enhancedQuad 7 1 2 3 4 1 PlaneStrain 3", line);
    }

    [Fact]
    public void Body_OnlyX_StillEmitsBothComponents()
    {
        var line = TclMesh.SolidElementLine(
            7, Quad, 1.0, 3, TclMesh.QuadKind.Quad, CultureInfo.InvariantCulture, 123.5, 0.0);

        Assert.EndsWith(" 0.0 0.0 123.5 0", line);
    }
}
