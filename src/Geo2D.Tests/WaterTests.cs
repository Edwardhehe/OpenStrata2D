using System.IO;
using System.Text.Json.Nodes;
using Geo2D.App.Models;
using Geo2D.App.Post;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>分区 / 分阶段水位与测压线（存档 10.7）：解析、累计状态、SQLite 往返、脚本参数、后处理孔压。</summary>
public class WaterTests
{
    [Fact]
    public void Line_Parse_Format_Interpolate()
    {
        var a = WaterService.ParseLine("20,-6; 0,-2");
        Assert.Equal(new[] { (0.0, -2.0), (20.0, -6.0) }, a);                      // 按 x 升序
        Assert.Equal(a, WaterService.ParseLine("[[0,-2],[20,-6]]"));
        Assert.Null(WaterService.ParseLine("1,2"));                                   // 少于 2 点
        Assert.Null(WaterService.ParseLine("a,b; 1,2"));
        Assert.Equal(-4.0, WaterService.LineAt(a!, 10), 12);
        Assert.Equal(-2.0, WaterService.LineAt(a!, -5), 12);                          // 两端外水平延伸
        Assert.Equal(-6.0, WaterService.LineAt(a!, 30), 12);
        Assert.Equal("[[0,-2],[20,-6]]", WaterService.Normalize("0,-2;20,-6"));
        Assert.Throws<FormatException>(() => WaterService.Normalize("0,-2"));
        Assert.Equal((-8.0, (string?)null, (string?)null), StageToolViewModel.ParseWater("-8", ""));
        Assert.Equal(((double?)null, "[[0,-2],[20,-6]]", (string?)null), StageToolViewModel.ParseWater("none", "0,-2;20,-6"));
        Assert.NotNull(StageToolViewModel.ParseWater("x", "").Error);
    }

    private static ProjectData WithWater(string dir)
    {
        var p = StageTests.Build(dir);
        var lower = p.Regions.First(r => r.MeshGroup != "exc");
        var upper = p.Regions.First(r => r.MeshGroup == "exc");
        lower.WaterLineJson = "[[0,-3],[20,-5]]";
        // 阶段 0：全域 −2（清除测压线）；阶段 1：exc 组降至 −4；阶段 2：全域 −6 后下层（区域条目）改为测压线
        p.Stages[1].Items.Add(new StageItemModel { StageId = 11, Kind = "water", TargetName = "exc", Action = "set", Value = -4 });
        p.Stages[2].Items.Add(new StageItemModel { StageId = 12, Kind = "water", TargetId = lower.Id, TargetName = lower.Name, Action = "set", Data = "[[0,-7],[20,-9]]" });
        _ = upper;
        return p;
    }

    [Fact]
    public void States_PerRegion_Group_Line_And_Global()
    {
        var p = WithWater(Path.Combine(Path.GetTempPath(), "geo2d_w_" + Guid.NewGuid().ToString("N")));
        var lower = p.Regions.First(r => r.MeshGroup != "exc"); var upper = p.Regions.First(r => r.MeshGroup == "exc");
        var st = StageService.States(p, p.Stages);
        Assert.Equal(-2.0, st[0].WaterReg[lower.Id].HeadAt(5)); Assert.Equal(-2.0, st[0].WaterReg[upper.Id].HeadAt(5)); // 全域水位覆盖测压线
        Assert.Equal(-4.0, st[1].WaterReg[upper.Id].HeadAt(5)); Assert.Equal(-2.0, st[1].WaterReg[lower.Id].HeadAt(5));   // 只降 exc 组
        Assert.Equal(-6.0, st[2].WaterReg[upper.Id].HeadAt(5));                                                            // 全域 −6
        Assert.Equal(-8.0, st[2].WaterReg[lower.Id].HeadAt(10)!.Value, 12);                                                // 区域测压线覆盖全域
        Assert.Contains("测压线", StageService.Describe(p, st[2]));
        Assert.Empty(StageService.Validate(p, p.Stages));
        p.Stages[2].Items.Add(new StageItemModel { Kind = "water", TargetName = "无此组", Action = "set", Value = 0 });
        Assert.Single(StageService.Validate(p, p.Stages));
        Assert.Equal(lower.Id, StageService.Resolve(p, "water", $"R{lower.Id}").Id);
        Assert.Null(StageService.Resolve(p, "water", "exc").Id);
        // 无阶段水位时取区域属性（测压线优先）
        var p2 = StageTests.Build(Path.Combine(Path.GetTempPath(), "geo2d_w_" + Guid.NewGuid().ToString("N")));
        foreach (var s in p2.Stages) s.WaterY = null;
        p2.Regions[0].WaterLineJson = "[[0,-3],[20,-5]]"; p2.Regions[0].WaterTableY = -1;
        Assert.Equal(-4.0, StageService.States(p2, p2.Stages)[0].WaterReg[p2.Regions[0].Id].HeadAt(10)!.Value, 12);
    }

    [Fact]
    public void Db_RoundTrip_And_Script_Params()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_w_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = WithWater(dir);
            db.Save(p);
            var q = db.Load(p.DbPath);
            var lower = q.Regions.First(r => r.MeshGroup != "exc");
            Assert.Equal("[[0,-3],[20,-5]]", lower.WaterLineJson);
            Assert.Equal("0,-3; 20,-5", lower.WaterLineText);
            var w1 = q.Stages[1].Items.Single(i => i.Kind == "water");
            Assert.Equal(("exc", -4.0, "set"), (w1.TargetName!, w1.Value!.Value, w1.Action));
            Assert.Equal("[[0,-7],[20,-9]]", q.Stages[2].Items.Single(i => i.Kind == "water").Data);
            var par = JsonNode.Parse(new ScriptGenerator().ParamsJson(q))!;
            var reg = par["regions"]!.AsArray().First(r => (long)r!["id"]! == lower.Id)!;
            Assert.Equal(-5.0, (double)reg["water_line"]![1]![1]!);
            var it = par["stages"]!["list"]![2]!["items"]!.AsArray().First(i => (string)i!["kind"]! == "water")!;
            Assert.Equal(-9.0, (double)it["line"]![1]![1]!);
            Assert.Null(par["stages"]!["list"]![1]!["items"]!.AsArray().First(i => (string)i!["kind"]! == "water")!["line"]);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Post_StagePore_FromTargetWater()
    {
        var json = """
        {"main":"stage:1","nodes":{"1":[0,-4],"2":[4,-4],"3":[4,0],"4":[0,0]},"cells":[[1,[1,2,3,4],1]],"water":{"1":null},"gamma_w":10000,
         "targets":{
          "stage:0":{"disp":{"1":[0,0],"2":[0,0],"3":[0,0],"4":[0,0]},"gp":{"1":[[1,-3,-50,-60,0,null]]},"structs":[],"inactive":[],"water":{"1":{"level":-1,"line":null}}},
          "stage:1":{"disp":{"1":[0,0],"2":[0,0],"3":[0,0],"4":[0,0]},"gp":{"1":[[1,-3,-50,-60,0,null]]},"structs":[],"inactive":[],"water":{"1":{"level":null,"line":[[0,-2],[4,-4]]}}},
          "stage:2":{"disp":{"1":[0,0],"2":[0,0],"3":[0,0],"4":[0,0]},"gp":{"1":[[1,-3,-50,-60,0,null]]},"structs":[],"inactive":[],"water":{"1":{"level":null,"line":null}}}},
         "stages":[{"index":0,"seq":0,"id":1,"name":"a","target":"stage:0"},{"index":1,"seq":1,"id":2,"name":"b","target":"stage:1"},{"index":2,"seq":2,"id":3,"name":"c","target":"stage:2"}],
         "history":[],"init_method":"k0"}
        """;
        var f = Path.Combine(Path.GetTempPath(), "geo2d_wp_" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(f, json);
        var d = PostData.Load(f); File.Delete(f);
        Assert.True(d.HasWater);                                                         // 静态水位全空，阶段有水
        var g = d.Targets["stage:0"].Gauss[1][0];
        d.SetTarget("stage:0");
        Assert.Equal(10000 * 2.0, PostService.AtGauss(d, 1, g, PostQuantity.PorePressure), 9);    // h = −1，z = −3
        Assert.Equal(-60 - 20000, PostService.AtGauss(d, 1, g, PostQuantity.SyyTotal), 9);
        d.SetTarget("stage:1");
        Assert.Equal(10000 * 0.5, PostService.AtGauss(d, 1, g, PostQuantity.PorePressure), 9);    // 测压线 h(1) = −2.5
        d.SetTarget("stage:2");
        Assert.Equal(0.0, PostService.AtGauss(d, 1, g, PostQuantity.PorePressure), 9);             // 无水
    }

    /// <summary>水位差与 K0 在 C# 施工阶段写出器里。</summary>
    [Fact]
    public void Csharp_Water_And_K0_Present()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Tcl", "TclStagedWriter.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var staged = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "Services", "Tcl", "TclStagedWriter.cs"));
        var hs = File.ReadAllText(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Tcl", "TclHsStagedWriter.cs"));
        var mesh = File.ReadAllText(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Tcl", "TclMesh.cs"));
        Assert.Contains("SSPquad", staged + hs + mesh);
        Assert.Contains("K0", hs);
        Assert.DoesNotContain("openseespy", staged);
    }
}
