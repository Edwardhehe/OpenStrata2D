using System.IO;
using System.Linq;
using Geo2D.App.Post;
using Xunit;

namespace Geo2D.Tests;

/// <summary>单独稳态渗流后处理：物理量分离、云图场、Darcy 流线。</summary>
public class PostSeepageTests
{
    /// <summary>1×1 正方形、左右定水头，解析 i=1、v=k·i。</summary>
    internal static PostData SampleSeepage(double k = 1e-5)
    {
        var vx = k.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        var json =
            "{\"main\":\"seepage\"," +
            "\"nodes\":{\"1\":[0,0],\"2\":[1,0],\"3\":[1,1],\"4\":[0,1]}," +
            "\"cells\":[[1,[1,2,3,4],1]]," +
            "\"water\":{\"1\":10},\"gamma_w\":9810," +
            "\"targets\":{\"seepage\":{" +
            "\"disp\":{\"1\":[0,0],\"2\":[0,0],\"3\":[0,0],\"4\":[0,0]}," +
            "\"gp\":{},\"structs\":[]," +
            "\"head\":{\"1\":10,\"2\":9,\"3\":9,\"4\":10}," +
            "\"pore\":{\"1\":98100,\"2\":88290,\"3\":0,\"4\":0}," +
            "\"pressure_head\":{\"1\":10,\"2\":9,\"3\":0,\"4\":0}," +
            "\"grad\":{\"1\":[-1,0]}," +
            "\"velocity\":{\"1\":[" + vx + ",0]}" +
            "}}," +
            "\"seepage\":{\"head\":{\"1\":10,\"2\":9,\"3\":9,\"4\":10}}}";
        var f = Path.Combine(Path.GetTempPath(), "geo2d_seep_post_" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(f, json);
        var d = PostData.Load(f);
        File.Delete(f);
        return d;
    }

    [Fact]
    public void Load_SeepageFields_And_IsSeepage()
    {
        var d = SampleSeepage();
        Assert.True(d.IsSeepage);
        var t = d.Targets["seepage"];
        Assert.True(t.IsSeepage);
        Assert.Equal(10.0, t.Head[1], 9);
        Assert.Equal(9.0, t.Head[2], 9);
        Assert.Equal(98100, t.PoreSeep[1], 6);
        Assert.Equal(10.0, t.PressureHead[1], 9);
        Assert.Equal(0.0, t.PressureHead[3], 9);
        Assert.Equal(-1.0, t.Grad[1].Ix, 9);
        Assert.Equal(1e-5, t.Velocity[1].Vx, 12);
    }

    [Fact]
    public void Available_Seepage_Excludes_Displacement_Stress()
    {
        var d = SampleSeepage();
        var qs = PostService.Available(d).ToList();
        Assert.Contains(PostQuantity.TotalHead, qs);
        Assert.Contains(PostQuantity.PressureHead, qs);
        Assert.Contains(PostQuantity.PorePressure, qs);
        Assert.Contains(PostQuantity.HydraulicGradient, qs);
        Assert.Contains(PostQuantity.DarcyVelocity, qs);
        Assert.DoesNotContain(PostQuantity.Ux, qs);
        Assert.DoesNotContain(PostQuantity.Uy, qs);
        Assert.DoesNotContain(PostQuantity.Sxx, qs);
        Assert.DoesNotContain(PostQuantity.S1, qs);
        Assert.Equal(5, qs.Count);
    }

    [Fact]
    public void Available_Mechanical_Excludes_SeepageQuantities()
    {
        var d = PostTests.Sample();
        var qs = PostService.Available(d).ToList();
        Assert.Contains(PostQuantity.Uy, qs);
        Assert.Contains(PostQuantity.PorePressure, qs);
        Assert.DoesNotContain(PostQuantity.TotalHead, qs);
        Assert.DoesNotContain(PostQuantity.DarcyVelocity, qs);
        Assert.DoesNotContain(PostQuantity.HydraulicGradient, qs);
    }

    [Fact]
    public void NodalField_Head_Pore_Grad_Velocity()
    {
        var d = SampleSeepage(); var t = d.Targets["seepage"];
        var h = PostService.NodalField(d, t, PostQuantity.TotalHead);
        Assert.Equal(10.0, h[1], 9); Assert.Equal(9.0, h[2], 9);
        var u = PostService.NodalField(d, t, PostQuantity.PorePressure);
        Assert.Equal(98100, u[1], 6);
        var g = PostService.NodalField(d, t, PostQuantity.HydraulicGradient);
        Assert.Equal(1.0, g[1], 9);
        var v = PostService.NodalField(d, t, PostQuantity.DarcyVelocity);
        Assert.Equal(1e-5, v[1], 12);
        Assert.Equal(1.0, PostService.Unit(PostQuantity.TotalHead));
        Assert.Equal(1e-3, PostService.Unit(PostQuantity.PorePressure));
    }

    [Fact]
    public void Streamlines_Trace_Along_Darcy()
    {
        var d = SampleSeepage(); var t = d.Targets["seepage"];
        var lines = PostStreamlines.Trace(d, t, seedN: 4, maxSteps: 50);
        Assert.NotEmpty(lines);
        Assert.Contains(lines, l => l.Count >= 2);
        var longLine = lines.OrderByDescending(l => l.Count).First();
        Assert.True(longLine.Max(p => p.X) >= longLine.Min(p => p.X) - 1e-9);
        var at = PostStreamlines.VelocityAt(d, t, 0.5, 0.5);
        Assert.NotNull(at);
        Assert.Equal(1e-5, at!.Value.Vx, 12);
    }

    [Fact]
    public void Query_Seepage_Describe_Has_Head_And_Velocity()
    {
        var d = SampleSeepage(); var t = d.Targets["seepage"];
        var txt = PostQuery.Describe(d, t, 0.5, 0.5, PostQuantity.TotalHead, false);
        Assert.True(txt.Contains("h =") || txt.Contains("10"), txt);
        Assert.DoesNotContain("ux =", txt);
    }

    [Fact]
    public void Load_RealSeepagePostJson_HasGradVelocity_And_Streamlines()
    {
        var candidates = new[]
        {
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "tests", "_gui_srm_struct", "proj_D-seepage", "results", "post.json")),
            Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "tests", "_gui_srm_struct", "proj_D-seepage", "results", "post.json")),
            Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "tests", "_gui_srm_struct", "proj_D-seepage", "results", "post.json")),
        };
        var f = candidates.FirstOrDefault(File.Exists);
        Assert.True(f != null, "missing real seepage post.json");
        var d = PostData.Load(f!);
        Assert.True(d.IsSeepage);
        var tg = d.Targets["seepage"];
        Assert.True(tg.Head.Count > 100);
        Assert.True(tg.Grad.Count > 50);
        Assert.True(tg.Velocity.Count > 50);
        var qs = PostService.Available(d);
        Assert.DoesNotContain(PostQuantity.Ux, qs);
        Assert.Contains(PostQuantity.TotalHead, qs);
        var field = PostService.NodalField(d, tg, PostQuantity.TotalHead);
        Assert.True(field.Values.Max() > field.Values.Min());
        var lines = PostStreamlines.Trace(d, tg, seedN: 6, maxSteps: 80);
        Assert.True(lines.Count >= 5);
        Assert.Contains(lines, l => l.Count >= 5);
    }
}
