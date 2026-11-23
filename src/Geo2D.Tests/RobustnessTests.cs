using System.IO;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>全面测试中发现缺陷的回归测试。</summary>
public class RobustnessTests
{
    /// <summary>缺陷 1：--draw-script 指向不存在的文件时进程因未处理的 FileNotFoundException 崩溃。</summary>
    [Fact]
    public async Task DrawScript_MissingFile_LogsErrorInsteadOfThrowing()
    {
        Exception? err = null; string log = "";
        var th = new Thread(() =>
        {
            try
            {
                var vm = new MainViewModel { Headless = true };
                vm.RunDrawScript(Path.Combine(Path.GetTempPath(), "geo2d_no_such_" + Guid.NewGuid().ToString("N") + ".txt")).GetAwaiter().GetResult();
                log = vm.Log;
            }
            catch (Exception ex) { err = ex; }
        });
        th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
        await Task.CompletedTask;
        Assert.Null(err);
        Assert.Contains("脚本文件不存在", log);
    }

    /// <summary>DP 静力只写一次 Newton，不换算法、不放宽容差。</summary>
    [Fact]
    public void Csharp_DpStatic_IsSingleNewton()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Tcl", "TclDpStaticWriter.cs"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var t = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "Services", "Tcl", "TclDpStaticWriter.cs"));
        Assert.DoesNotContain("geo2dAdaptiveAnalyze", t);
        Assert.DoesNotContain("KrylovNewton", t);
        Assert.DoesNotContain("ModifiedNewton", t);
        Assert.Contains("algorithm Newton", t);
        Assert.DoesNotContain("openseespy", t);
    }

    /// <summary>Drucker-Prager 已从产品移除：禁止再把 c、φ 静默换算成 σY、ρ 后求解。</summary>
    [Fact]
    public void Csharp_RemovedDruckerPrager_DoesNotMapMcToDp()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Solve", "RemovedDruckerPrager.cs"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var removed = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "Services", "Solve", "RemovedDruckerPrager.cs"));
        Assert.Contains("ThrowIfPresent", removed);
        Assert.Contains("已移除", removed);
        var writer = File.ReadAllText(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Tcl", "TclDpStaticWriter.cs"));
        Assert.DoesNotContain("Math.Sqrt(2.0) * Math.Sin(phi) / 3.0", writer);
        Assert.DoesNotContain("Math.Sqrt(3.0) * c * Math.Cos(phi)", writer);
        var dp = new Geo2D.App.Models.MaterialModel { Type = "DruckerPrager" };
        var ex = Assert.Throws<InvalidOperationException>(() => Geo2D.App.Services.RemovedDruckerPrager.ThrowIfPresent(new[] { dp }));
        Assert.Contains("已移除", ex.Message);
    }

    /// <summary>桁架端点并入剖分；仅受压支撑 truss_c。</summary>
    [Fact]
    public void Mesh_TrussEndpoints_And_CompressionOnlyStrut()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Scripts", "mesh_only_template.py"))) dir = dir.Parent;
        var t = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "Scripts", "mesh_only_template.py"));
        Assert.Contains("occ.fragment([(2, s) for s, _ in inputs], emb + extra_pts)", t);
        Assert.Contains("gmsh.model.mesh.embed(dim, [t], 2, host[0])", t);
        var structs = File.ReadAllText(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Tcl", "TclStructElems.cs"));
        Assert.Contains("truss_c", structs);
        var tpl = new Geo2D.App.Models.StructTemplate { Name = "c", Type = "strut", E = 206e9, A = 0.03, Spacing = 6, Prestress = 300e3, Element = "truss_c" };
        var q = Geo2D.App.Services.StructService.Equivalent(tpl);
        Assert.Equal("truss_c", q.Element);
        Assert.Equal(-50e3, q.Prestress, 6);
        tpl.Element = "truss";
        Assert.Equal("truss", Geo2D.App.Services.StructService.Equivalent(tpl).Element);
    }

    /// <summary>缺陷 4：--contour 指定当前结果没有的量（如 PorePressure）时 First() 抛异常；应降级为警告。</summary>
    [Fact]
    public void ContourArg_UnavailableQuantity_DoesNotThrow()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.Post.cs"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var t = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "ViewModels", "MainViewModel.Post.cs"));
        Assert.DoesNotContain("Post.Quantities.First(x => x.Q == pq)", t);
        Assert.Contains("Post.Quantities.FirstOrDefault(x => x.Q == pq)", t);
    }
}
