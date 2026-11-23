using System.IO;
using System.Text.Json.Nodes;
using Geo2D.App.Models;
using Geo2D.App.Post;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>后处理屈服函数与构件历史拼装。</summary>
public class PostResultFillTests
{
    [Fact]
    public void McYield_UniaxialCompression_AtFailure_NearZero()
    {
        const double c = 10e3;
        const double phi = 30;
        var rad = phi * Math.PI / 180.0;
        var q = 2.0 * c * Math.Cos(rad) / (1.0 - Math.Sin(rad));
        var f = PostResultFill.McYield(0, -q, 0, c, phi);
        Assert.True(Math.Abs(f) < 1e-6, $"f={f}");
        Assert.True(new GaussPoint(0, 0, 0, -q, 0, f).Yielded);
    }

    [Fact]
    public void McYield_IsotropicCompression_Elastic()
    {
        var f = PostResultFill.McYield(-1e5, -1e5, 0, 10e3, 30);
        Assert.True(f < -0.5, $"f={f}");
        Assert.False(new GaussPoint(0, 0, -1e5, -1e5, 0, f).Yielded);
    }

    [Fact]
    public void ParsePlastic_AveragesGaussPoints()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_pl_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var f = Path.Combine(dir, "p.out");
            File.WriteAllText(f, "1 1 -10 -20 0 100 4\n1 2 -12 -22 1 200 6\n");
            var d = PostResultFill.ParsePlastic(f);
            Assert.Equal(150, d[1].I1, 6);
            Assert.Equal(5, d[1].Ns, 6);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void HistoryMembers_FromPostElements_HeadAndM()
    {
        var structs = new JsonArray
        {
            new JsonObject
            {
                ["id"] = 7,
                ["name"] = "桩",
                ["type"] = "pile",
                ["post_elements"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["tag"] = 10000001,
                        ["i"] = 1,
                        ["j"] = 4,
                        ["xi"] = 0.0,
                        ["yi"] = 0.0,
                        ["xj"] = 0.0,
                        ["yj"] = 1.0,
                        ["local"] = PostJsonHelpers.Doubles(new[] { 10.0, -20.0, 30.0, -10.0, 20.0, -30.0 }),
                    }
                }
            }
        };
        var disp = new Dictionary<int, (double Ux, double Uy)>
        {
            [1] = (0.001, 0),
            [4] = (0.004, -0.002),
        };
        var mem = PostResultFill.HistoryMembers(structs, disp);
        var m = mem["7"]!.AsObject();
        Assert.Equal("桩", m["name"]!.GetValue<string>());
        Assert.Equal(30.0, m["M_absmax"]!.GetValue<double>(), 6);
        Assert.Equal(-10.0, m["N_min"]!.GetValue<double>(), 6);
        Assert.Equal(-10.0, m["N_max"]!.GetValue<double>(), 6);
        Assert.Equal(0.004, m["head_ux"]!.GetValue<double>(), 9);
        Assert.Equal(-0.002, m["head_uy"]!.GetValue<double>(), 9);
        Assert.Equal(0.004, m["max_ux"]!.GetValue<double>(), 9);
    }

    [Fact]
    public void TryDisp_ZeroTwin_FallsBackToSoil()
    {
        var disp = new Dictionary<int, (double Ux, double Uy)>
        {
            [2] = (0.012, -0.001),
            [10_000_002] = (0, 0),
        };
        Assert.True(PostResultFill.TryDisp(disp, 10_000_002, out var u));
        Assert.Equal(0.012, u.Ux, 9);
        Assert.Equal(-0.001, u.Uy, 9);
    }

    [Fact]
    public void YieldMap_McFromStress_ElasticSkipped()
    {
        var p = new ProjectData();
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "mc", Type = "MohrCoulomb", E = 30e6, Nu = 0.3, C = 1e4, Phi = 30
        });
        p.Materials.Add(new MaterialModel
        {
            Id = 2, Name = "el", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3
        });
        p.Regions.Add(new RegionModel { Id = 1, MaterialId = 1 });
        p.Regions.Add(new RegionModel { Id = 2, MaterialId = 2 });
        var stress = new Dictionary<int, (double Sxx, double Syy, double Sxy)>
        {
            [1] = (-1e4, -2e4, 0),
            [2] = (-1e4, -2e4, 0),
        };
        var map = PostResultFill.YieldMap(p, new[] { (1, 1L), (2, 2L) }, stress);
        Assert.True(map.ContainsKey(1));
        Assert.NotNull(map[1]);
        Assert.False(map.ContainsKey(2));
    }

    [Fact]
    public void QuadGaussLocations_UnitSquare_InsideElement()
    {
        var pts = new Dictionary<int, (double X, double Y)>
        {
            [1] = (0, 0), [2] = (1, 0), [3] = (1, 1), [4] = (0, 1),
        };
        var loc = PostResultFill.QuadGaussLocations(new[] { 1, 2, 3, 4 }, pts);
        var a = 1.0 / Math.Sqrt(3.0);
        var lo = (1 - a) / 2;
        var hi = (1 + a) / 2;
        Assert.Equal(lo, loc[0].X, 9);
        Assert.Equal(lo, loc[0].Y, 9);
        Assert.Equal(hi, loc[1].X, 9);
        Assert.Equal(lo, loc[1].Y, 9);
        Assert.Equal(hi, loc[2].X, 9);
        Assert.Equal(hi, loc[2].Y, 9);
        Assert.Equal(lo, loc[3].X, 9);
        Assert.Equal(hi, loc[3].Y, 9);
    }

    /// <summary>摩尔-库仑塑性文件按积分点写屈服：破坏点计入塑性区，静水点不计入。</summary>
    [Fact]
    public void BuildSoilGp_MohrCoulomb_MarksYieldedGaussPoints()
    {
        const double c = 10e3;
        const double phi = 30.0;
        var rad = phi * Math.PI / 180.0;
        var qFail = 2.0 * c * Math.Cos(rad) / (1.0 - Math.Sin(rad));
        var p = new ProjectData();
        p.Materials.Add(new MaterialModel
        {
            Id = 1, Name = "填土", Type = "MohrCoulomb", E = 30e6, Nu = 0.3, Rho = 1800, C = c, Phi = phi
        });
        p.Regions.Add(new RegionModel { Id = 1, MaterialId = 1 });
        var points = new Dictionary<int, (double X, double Y)>
        {
            [1] = (0, 0), [2] = (2, 0), [3] = (2, 1), [4] = (0, 1),
        };
        var cells = new[] { (Tag: 7, Conn: (IReadOnlyList<int>)new[] { 1, 2, 3, 4 }, RegionId: 1L) };
        var plastic = new List<PostResultFill.PlasticGp>
        {
            new(7, 1, 0, -qFail, 0, 0, 0),
            new(7, 2, -1e5, -1e5, 0, 0, 0),
        };
        var gp = PostResultFill.BuildSoilGp(
            p, points, cells,
            new Dictionary<int, (double Sxx, double Syy, double Sxy)>(),
            plastic);

        var dir = Path.Combine(Path.GetTempPath(), "geo2d_mc_gp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "post.json");
            var post = new JsonObject
            {
                ["main"] = "all",
                ["nodes"] = new JsonObject
                {
                    ["1"] = new JsonArray(0, 0),
                    ["2"] = new JsonArray(2, 0),
                    ["3"] = new JsonArray(2, 1),
                    ["4"] = new JsonArray(0, 1),
                },
                ["cells"] = new JsonArray(new JsonArray(7, new JsonArray(1, 2, 3, 4), 1)),
                ["water"] = new JsonObject { ["1"] = null },
                ["gamma_w"] = 9810.0,
                ["targets"] = new JsonObject
                {
                    ["all"] = new JsonObject
                    {
                        ["disp"] = new JsonObject(),
                        ["gp"] = gp,
                        ["structs"] = new JsonArray(),
                    }
                },
            };
            File.WriteAllText(path, PostJsonHelpers.ToText(post, indented: false));
            var data = PostData.Load(path);
            var t = data.Targets["all"];
            Assert.Equal(2, t.Gauss[7].Count);
            Assert.True(t.Gauss[7][0].Yielded);
            Assert.False(t.Gauss[7][1].Yielded);
            Assert.True(t.Gauss[7][0].X > 0 && t.Gauss[7][0].X < 2);
            Assert.True(t.Gauss[7][0].Y > 0 && t.Gauss[7][0].Y < 1);
            Assert.NotEqual(t.Gauss[7][0].X, t.Gauss[7][1].X, 6);
            var (elements, yielded, judged) = PostPlastic.Count(t);
            Assert.Equal((1, 1, 2), (elements, yielded, judged));
            Assert.Equal(0.5, PostPlastic.Fractions(t)[7], 9);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ParsePlasticPoints_KeepsEachGaussStress()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_plpts_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var f = Path.Combine(dir, "p.out");
            File.WriteAllText(f, "3 1 -1 -2 0.5 0 0\n3 2 -8 -9 0 10 2\n");
            var pts = PostResultFill.ParsePlasticPoints(f);
            Assert.Equal(2, pts.Count);
            Assert.Equal(-2, pts[0].Syy, 6);
            Assert.Equal(10, pts[1].I1, 6);
            Assert.Equal(2, pts[1].G);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
