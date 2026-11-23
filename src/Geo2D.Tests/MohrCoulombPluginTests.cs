using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>真 MohrCoulomb 插件挂载与 Tcl 写出。</summary>
public class MohrCoulombPluginTests
{
    [Fact]
    public void PreferTrueMc_Default_On_For_MohrCoulomb_Off_For_DP()
    {
        var mc = new MaterialModel { Type = "MohrCoulomb" };
        var dp = new MaterialModel { Type = "DruckerPrager" };
        Assert.True(TclDpStaticWriter.PreferTrueMcPlugin(mc));
        Assert.False(TclDpStaticWriter.PreferTrueMcPlugin(dp));
        var ex = Assert.Throws<InvalidOperationException>(() => RemovedDruckerPrager.ThrowIfPresent(new[] { dp }));
        Assert.Contains("已移除", ex.Message);
    }

    [Fact]
    public void FormatMcNdmLine_Invariant()
    {
        var line = TclDpStaticWriter.FormatMcNdmLine(3, 20e3, 25, 0, 30e6, 0.3, 18);
        Assert.Equal("nDMaterial MohrCoulomb 3 20000 25 0 30000000 0.3 18", line);
    }

    [Fact]
    public void FindDll_Resolves_From_Repo()
    {
        var repo = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var found = McDllLocator.FindDll(repo);
        Assert.NotNull(found);
        Assert.EndsWith("MohrCoulomb.dll", found, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(found));
    }
}
