using System.IO;
using Geo2D.App.Post;
using Xunit;

namespace Geo2D.Tests;

public class PostTests
{
    /// <summary>两个四边形单元（2×1），区域 1 水位 y=0.5；积分点应力已知。</summary>
    internal static PostData Sample()
    {
        var json = """
        {"main":"case:1","nodes":{"1":[0,0],"2":[1,0],"3":[2,0],"4":[0,1],"5":[1,1],"6":[2,1]},
         "cells":[[1,[1,2,5,4],1],[2,[2,3,6,5],1]],"water":{"1":0.5},"gamma_w":10000,
         "targets":{"case:1":{"disp":{"1":[0,0],"2":[0,0],"3":[0,0],"4":[0.001,-0.002],"5":[0.002,-0.004],"6":[0.003,-0.002]},
           "gp":{"1":[[0.5,0.5,-10000,-20000,5000,null]],"2":[[1.5,0.5,-30000,-40000,0,0.0]]},
           "structs":[{"id":1,"name":"梁1","type":"beam","element":"beam","post_elements":[
             {"tag":10010001,"i":1,"j":4,"xi":0,"yi":0,"xj":0,"yj":1,"local":[5,-10,-10,-5,10,0],"basic":[],"bond":false}]}]},
          "combo:1":{"disp":{},"gp":{},"structs":[]}}}
        """;
        var f = Path.Combine(Path.GetTempPath(), "geo2d_post_" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(f, json);
        var d = PostData.Load(f);
        File.Delete(f);
        return d;
    }

    [Fact]
    public void Load_ParsesAll()
    {
        var d = Sample();
        Assert.Equal(6, d.Nodes.Count); Assert.Equal(2, d.Cells.Count); Assert.True(d.HasWater);
        Assert.Equal(2, d.Targets.Count);
        var t = d.Targets["case:1"];
        Assert.Null(t.Gauss[1][0].Yield); Assert.True(t.Gauss[2][0].Yielded);
        Assert.Single(t.Members);
    }

    [Fact]
    public void Principal_And_Pore_And_Total()
    {
        var (s1, s3) = PostService.Principal(-10000, -20000, 5000);
        Assert.Equal(-15000 + Math.Sqrt(25e6 + 25e6), s1, 6); Assert.Equal(-15000 - Math.Sqrt(5e7), s3, 6);
        var d = Sample();
        Assert.Equal(0, PostService.Pore(d, 1, 0.7), 9);
        Assert.Equal(10000 * 0.5, PostService.Pore(d, 1, 0.0), 9);
        var g = d.Targets["case:1"].Gauss[1][0];
        Assert.Equal(-20000 - 0, PostService.AtGauss(d, 1, g, PostQuantity.SyyTotal), 9);   // y=0.5 = 水位
    }

    [Fact]
    public void NodalField_AveragesAdjacentElements()
    {
        var d = Sample(); var t = d.Targets["case:1"];
        var f = PostService.NodalField(d, t, PostQuantity.Syy);
        Assert.Equal(-20000, f[1], 9); Assert.Equal(-30000, f[2], 9); Assert.Equal(-40000, f[3], 9);   // 共用节点 = 平均
        var u = PostService.NodalField(d, t, PostQuantity.UMag);
        Assert.Equal(Math.Sqrt(0.002 * 0.002 + 0.004 * 0.004), u[5], 12);
    }

    [Fact]
    public void ColorScale_LevelsAndClamp()
    {
        var c = PostService.LevelColors(5);
        Assert.Equal(5, c.Count);
        Assert.True(c[0].B > c[0].R); Assert.True(c[4].R > c[4].B);   // 蓝 → 红
        Assert.Equal(0, PostService.LevelOf(-100, 0, 10, 5)); Assert.Equal(4, PostService.LevelOf(100, 0, 10, 5));
        Assert.Equal(2, PostService.LevelOf(5, 0, 10, 5));
        Assert.Equal(0.5, PostService.ToU(5, 0, 10), 9);
    }

    [Fact]
    public void BeamEndForces_InternalSign()
    {
        var e = Sample().Targets["case:1"].Members[0].Elements[0];
        Assert.Equal(10, e.AtI.M, 9); Assert.Equal(0, e.AtJ.M, 9); Assert.Equal(-5, e.AtI.N, 9);
        Assert.Equal(1, e.Length, 12);
    }

    [Fact]
    public void Diagram_EndForces_ConventionAndMax()
    {
        var d = Sample(); var t = d.Targets["case:1"]; var m = t.Members[0];
        var me = PostDiagrams.Ends(m, DiagramKind.M);
        Assert.Equal(new[] { 10.0, 0.0 }, me.Select(p => p.V).ToArray());
        var v = PostDiagrams.Ends(m, DiagramKind.V);
        Assert.Equal(new[] { -10.0, -10.0 }, v.Select(p => p.V).ToArray());      // 剪力沿梁不变（无分布荷载）
        var n = PostDiagrams.Ends(m, DiagramKind.N);
        Assert.Equal(new[] { -5.0, -5.0 }, n.Select(p => p.V).ToArray());        // 压为负
        Assert.Equal(10.0, PostDiagrams.MaxAbs(t, DiagramKind.M));
        Assert.True(PostDiagrams.Applies(m, DiagramKind.M));
        Assert.True(PostDiagrams.AutoScale(d, t, DiagramKind.M) > 0);
        // dM/ds = −V：M 从 10 线性降到 0，L = 1
        Assert.Equal((me[1].V - me[0].V) / 1.0, -(-v[0].V) , 9);
    }

    [Fact]
    public void Section_SamplesAndInterpolates()
    {
        var d = Sample(); var t = d.Targets["case:1"];
        var line = PostSection.Parse("0,0.5; 2,0.5");
        Assert.Equal(2, line.Count);
        var pts = PostSection.Sample(d, PostService.NodalField(d, t, PostQuantity.Uy), line, 1000, 5);
        Assert.Equal(5, pts.Count);
        Assert.Equal(-2.0, pts.Single(p => Math.Abs(p.X - 1) < 1e-12).Value, 9);   // (0 + −4)/2 mm
        Assert.Equal(-1.0, pts[0].Value, 9);
        Assert.False(PostSection.Interp(d, PostService.NodalField(d, t, PostQuantity.Uy), 5, 5, out _));
        Assert.StartsWith("s_m,x_m,y_m,Uy_mm", PostSection.Csv(pts, PostSection.Column(PostQuantity.Uy)));
    }

    [Fact]
    public void Query_NodeCellAndExtremes()
    {
        var d = Sample(); var t = d.Targets["case:1"];
        Assert.Equal(4, PostQuery.NearestNode(d, 0.1, 0.9));
        Assert.Equal(1, PostQuery.FindCell(d, 0.5, 0.5)!.Value.Tag);
        Assert.Equal(2, PostQuery.FindCell(d, 1.5, 0.2)!.Value.Tag);
        Assert.Null(PostQuery.FindCell(d, 3, 3));
        var txt = PostQuery.Describe(d, t, 1.6, 0.4, PostQuantity.Syy, d.HasWater);
        Assert.Contains("单元 2", txt);
        Assert.Contains("σyy = -40", txt);                 // 原始积分点 −40000 Pa
        Assert.Contains("1/1 个积分点屈服", txt);           // f = 0 ≥ −1e−3
        var ex = PostQuery.Extremes(PostService.NodalField(d, t, PostQuantity.Uy))!.Value;
        Assert.Equal(5, ex.MinNode); Assert.Equal(-0.004, ex.Min, 12);
    }

    [Fact]
    public void Plastic_CountsYieldedDpPoints()
    {
        var d = Sample(); var t = d.Targets["case:1"];
        Assert.True(PostPlastic.HasDp(t));
        var fr = PostPlastic.Fractions(t);
        Assert.Single(fr);                                // 单元 1 为弹性（f = null）
        Assert.Equal(1.0, fr[2]);
        Assert.Equal((1, 1, 1), PostPlastic.Count(t));
        Assert.False(PostPlastic.HasDp(d.Targets["combo:1"]));
        Assert.False(new GaussPoint(0, 0, 0, 0, 0, -0.01).Yielded);
        Assert.True(new GaussPoint(0, 0, 0, 0, 0, -0.0005).Yielded);
    }

    [Fact]
    public void Export_CsvAndXlsx()
    {
        var d = Sample(); var t = d.Targets["case:1"];
        var nodes = PostExport.Nodes(d, t);
        Assert.Equal(6, nodes.Rows.Count);
        Assert.Equal(-4.0, (double)nodes.Rows[4][4], 9);                 // 节点 5 uy = −4 mm
        var el = PostExport.Elements(d, t);
        Assert.Equal(-40.0, (double)el.Rows[1][5], 9);                   // 单元 2 σyy = −40 kPa
        Assert.Equal(1.0, (double)el.Rows[1][10]);                       // 塑性比例
        var mem = PostExport.Members(t);
        Assert.Equal(2, mem.Rows.Count);
        Assert.Equal(10e-3, (double)mem.Rows[0][9], 12);                  // M_i = 10 N·m → 0.01 kN·m
        Assert.StartsWith("node,x_m,y_m,ux_mm", PostExport.Csv(nodes));
        var f = Path.Combine(Path.GetTempPath(), "geo2d_x_" + Guid.NewGuid().ToString("N") + ".xlsx");
        PostExport.WriteXlsx(f, new[] { nodes, el, mem });
        using (var z = System.IO.Compression.ZipFile.OpenRead(f))
        {
            Assert.NotNull(z.GetEntry("xl/worksheets/sheet3.xml"));
            using var r = new StreamReader(z.GetEntry("xl/worksheets/sheet1.xml")!.Open());
            Assert.Equal(7, System.Text.RegularExpressions.Regex.Matches(r.ReadToEnd(), "<row ").Count);
        }
        File.Delete(f);
    }

    [Fact]
    public void Load_Accepts_Legacy_Gp_Object_And_Array()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_post_gp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var arrPath = Path.Combine(dir, "post_arr.json");
            File.WriteAllText(arrPath, """
{"main":"all","nodes":{"1":[0,0],"2":[2,0],"3":[1,1]},"cells":[[1,[1,2,3],1]],"water":{"1":null},"gamma_w":9810,
 "targets":{"all":{"disp":{"1":[0,0],"2":[0,0],"3":[0,-0.001]},"gp":{"1":[[1.0,0.333,-1,-2,0,null]]},"structs":[]}}}
""");
            var d1 = PostData.Load(arrPath);
            Assert.Single(d1.Targets["all"].Gauss[1]);
            Assert.Equal(-1, d1.Targets["all"].Gauss[1][0].Sxx, 6);

            var objPath = Path.Combine(dir, "post_obj.json");
            File.WriteAllText(objPath, """
{"main":"all","nodes":{"1":[0,0],"2":[2,0],"3":[1,1]},"cells":[[1,[1,2,3],1]],"water":{"1":null},"gamma_w":9810,
 "targets":{"all":{"disp":{"1":[0,0]},"gp":{"1":{"sxx":-10,"syy":-20,"sxy":1.5}},"structs":[]}}}
""");
            var d2 = PostData.Load(objPath);
            Assert.Single(d2.Targets["all"].Gauss[1]);
            Assert.Equal(-10, d2.Targets["all"].Gauss[1][0].Sxx, 6);
            Assert.Equal(-20, d2.Targets["all"].Gauss[1][0].Syy, 6);
            Assert.Equal(1.5, d2.Targets["all"].Gauss[1][0].Txy, 6);
            Assert.Equal(1.0, d2.Targets["all"].Gauss[1][0].X, 6);
            Assert.Equal(1.0 / 3.0, d2.Targets["all"].Gauss[1][0].Y, 6);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

}

