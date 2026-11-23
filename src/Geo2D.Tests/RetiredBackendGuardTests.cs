using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>GEO2D_MECH_BACKEND=openseespy 与 GEO2D_SEEPAGE_BACKEND=python 必须报错，其余值保持静默。</summary>
public class RetiredBackendGuardTests
{
    private const string MechVar = "GEO2D_MECH_BACKEND";
    private const string SeepageVar = "GEO2D_SEEPAGE_BACKEND";

    /// <summary>在隔离的环境变量下执行断言，并在 finally 中恢复进程原值。</summary>
    private static void RunIsolated(string? mech, string? seepage, Action assert)
    {
        var prevMech = Environment.GetEnvironmentVariable(MechVar);
        var prevSeepage = Environment.GetEnvironmentVariable(SeepageVar);
        try
        {
            Environment.SetEnvironmentVariable(MechVar, mech);
            Environment.SetEnvironmentVariable(SeepageVar, seepage);
            assert();
        }
        finally
        {
            Environment.SetEnvironmentVariable(MechVar, prevMech);
            Environment.SetEnvironmentVariable(SeepageVar, prevSeepage);
        }
    }

    [Theory]
    [InlineData("openseespy")]
    [InlineData("OpenSeesPy")]
    [InlineData(" OPENSEESPY ")]
    public void Mech_Openseespy_Throws(string mech)
    {
        RunIsolated(mech, "opensees", () =>
        {
            var ex = Assert.Throws<InvalidOperationException>(() => RetiredBackendGuard.ThrowIfRetired());
            Assert.Contains("openseespy", ex.Message);
            Assert.Contains("已移除", ex.Message);
            Assert.Contains("OpenSees.exe", ex.Message);
        });
    }

    [Theory]
    [InlineData("python")]
    [InlineData("Python")]
    [InlineData(" PYTHON ")]
    public void Seepage_Python_Throws(string seepage)
    {
        RunIsolated("tcl", seepage, () =>
        {
            var ex = Assert.Throws<InvalidOperationException>(() => RetiredBackendGuard.ThrowIfRetired());
            Assert.Contains("python", ex.Message);
            Assert.Contains("已移除", ex.Message);
            Assert.Contains("OpenSees.exe", ex.Message);
        });
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("   ", "\t")]
    [InlineData("tcl", "opensees")]
    [InlineData("TCL", "OpenSees")]
    [InlineData("Tcl", "OPENSEES")]
    [InlineData(null, "opensees")]
    [InlineData("tcl", null)]
    [InlineData("opensees", "tcl")]
    [InlineData("other", "numpy")]
    [InlineData("openseespy2", "python3")]
    public void Empty_Tcl_Opensees_And_Other_Values_Do_Not_Throw(string? mech, string? seepage)
    {
        RunIsolated(mech, seepage, () => RetiredBackendGuard.ThrowIfRetired());
    }
}
