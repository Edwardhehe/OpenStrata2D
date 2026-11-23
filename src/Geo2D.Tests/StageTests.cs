using System.Linq;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Post;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>施工阶段：SQLite 往返、脚本参数、累计状态、后处理阶段结果解析。</summary>
public class StageTests
{
    /// <summary>两层（上层分组 exc）+ 一条嵌入竖线构件 + 荷载；三个阶段。</summary>
    internal static ProjectData Build(string dir)
    {
        var db = new ProjectDbService();
        var p = db.CreateNew(dir); var l = new LineEditService();
        l.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
        l.AddCurve(p, new Curve(new(0, -3), new(20, -3)));
        new FaceService(l).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
        p.Materials.Clear();
        p.Materials.Add(new MaterialModel { Id = 1, Name = "soil", Type = "DruckerPrager", E = 30e6, Nu = 0.3, Rho = 1800, C = 10e3, Phi = 30, Psi = 0, K0 = 0.55 });
        foreach (var r in p.Regions) r.MaterialId = 1;
        var upper = p.Regions.OrderBy(r => GeometryService.RegionArea(p, r.Id)).First(); // 上层 3 m
        upper.MeshGroup = "exc";
        StructService.EnsureTemplates(p);
        var strut = p.StructTemplates.First(t => t.Type == "strut");
        var e = l.AddCurve(p, new Curve(new(5, -1), new(15, -1)));
        p.StructMembers.Add(new StructMember { Id = 1, Name = "strut1", TemplateId = strut.Id, EdgesJson = $"[{e}]" });
        p.Cases.Add(new LoadCaseModel { Id = 1, Name = "自重", Stage = 1 });
        p.Cases.Add(new LoadCaseModel { Id = 2, Name = "超载", Stage = 2 });
        p.Loads.Add(new LoadModel { Id = 1, Name = "gravity", Type = "gravity", Gy = -9.81, CaseId = 1, Target = "*" });
        p.Loads.Add(new LoadModel { Id = 2, Name = "q", Type = "edge_pressure", CaseId = 2, Target = "E3", Q1 = 20e3, Q2 = 20e3 });
        p.Constraints.Add(new ConstraintModel { Id = 1, Name = "base", Target = "E1", Type = "fixed" });
        p.Constraints.Add(new ConstraintModel { Id = 2, Name = "temp", Target = "E2", Type = "fix_ux" });
        p.InitMethod = "gravity"; p.AnalysisMode = "staged";
        p.Stages.Add(new StageModel { Id = 10, Name = "初始", Seq = 0, WaterY = -2 });
        p.Stages.Add(new StageModel { Id = 11, Name = "超载+支撑", Seq = 1, ResetDisp = true, Steps = 5, Items =
        {
            new StageItemModel { StageId = 11, Kind = "case", TargetId = 2, TargetName = "超载", Action = "activate" },
            new StageItemModel { StageId = 11, Kind = "struct", TargetId = 1, TargetName = "strut1", Action = "activate", Value = -40e3 }
        } });
        p.Stages.Add(new StageModel { Id = 12, Name = "开挖", Seq = 2, WaterY = -6, Items =
        {
            new StageItemModel { StageId = 12, Kind = "group", TargetName = "exc", Action = "deactivate" },
            new StageItemModel { StageId = 12, Kind = "constraint", TargetId = 2, TargetName = "temp", Action = "deactivate" }
        } });
        return p;
    }

    [Fact]
    public void Stages_Db_RoundTrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_stage_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = Build(dir);
            db.Save(p);
            var q = db.Load(p.DbPath);
            Assert.Equal("gravity", q.InitMethod); Assert.Equal("staged", q.AnalysisMode);
            Assert.Equal(0.55, q.Materials.Single(m => m.Name == "soil").K0);
            Assert.Equal(new[] { "初始", "超载+支撑", "开挖" }, q.Stages.Select(s => s.Name));
            Assert.Equal(-2, q.Stages[0].WaterY); Assert.True(q.Stages[1].ResetDisp); Assert.Equal(5, q.Stages[1].Steps); Assert.Null(q.Stages[2].Steps);
            var it = q.Stages[1].Items;
            Assert.Equal(2, it.Count);
            Assert.Equal(("struct", 1L, "activate", -40e3), (it[1].Kind, it[1].TargetId!.Value, it[1].Action, it[1].Value!.Value));
            Assert.Equal(("group", "exc", "deactivate"), (q.Stages[2].Items[0].Kind, q.Stages[2].Items[0].TargetName!, q.Stages[2].Items[0].Action));
            // 再存一次（删除重插）不重复
            db.Save(q);
            var r = db.Load(p.DbPath);
            Assert.Equal(3, r.Stages.Count); Assert.Equal(4, r.Stages.Sum(s => s.Items.Count));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Script_Params_Staged()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_stage_" + Guid.NewGuid().ToString("N"));
        try
        {
            var p = Build(dir);
            var par = JsonNode.Parse(new ScriptGenerator().ParamsJson(p))!;
            Assert.Equal("staged", (string)par["analysis"]!);
            Assert.Equal("gravity", (string)par["stages"]!["init"]!["method"]!);
            var lst = par["stages"]!["list"]!.AsArray();
            Assert.Equal(3, lst.Count);
            Assert.Equal(-40e3, (double)lst[1]!["items"]![1]!["value"]!);
            Assert.Equal("exc", (string)lst[2]!["items"]![0]!["target_name"]!);
            Assert.Equal(0.55, (double)par["materials"]![0]!["k0"]!);
            p.AnalysisMode = "static";
            var s2 = new ScriptGenerator().ParamsJson(p);
            Assert.Contains("\"analysis\": \"static\"", s2);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    internal static int EndOfJson(string s)
    {
        int depth = 0; bool str = false;
        for (int i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (str) { if (c == '\\') i++; else if (c == '"') str = false; continue; }
            if (c == '"') str = true;
            else if (c == '{') depth++;
            else if (c == '}' && --depth == 0) return i;
        }
        return s.Length - 1;
    }

    [Fact]
    public void States_Cumulative_Group_Case_Preload()
    {
        var p = Build(Path.Combine(Path.GetTempPath(), "geo2d_stage_" + Guid.NewGuid().ToString("N")));
        var st = StageService.States(p, p.Stages);
        Assert.Equal(2, st[0].Regions.Count); Assert.Empty(st[0].Structs); Assert.Empty(st[0].Loads); Assert.Equal(2, st[0].Constraints.Count);
        Assert.Equal(-2, st[0].Water);
        Assert.Contains(1L, st[1].Structs); Assert.Equal(-40e3, st[1].Preload[1]); Assert.Equal(new[] { 2L }, st[1].Loads);
        Assert.Equal(-2, st[1].Water);                           // 继承
        Assert.Single(st[2].Regions); Assert.Contains(1L, st[2].Structs); Assert.Empty(st[2].Preload); // 预加力只在激活阶段
        Assert.Equal(new[] { 1L }, st[2].Constraints); Assert.Equal(-6, st[2].Water);
        Assert.Empty(StageService.Validate(p, p.Stages));
        p.Stages[2].Items.Add(new StageItemModel { Kind = "struct", TargetId = 99, Action = "activate" });
        Assert.Single(StageService.Validate(p, p.Stages));
        Assert.Equal("exc", StageService.Resolve(p, "group", "exc").Name);
        Assert.Equal(1, StageService.Resolve(p, "struct", "S1").Id);
        Assert.Equal(2, StageService.Resolve(p, "constraint", "temp").Id);
    }

    internal static PostData StagedSample()
    {
        var json = """
        {"main":"stage:2","nodes":{"1":[0,0],"2":[1,0],"3":[2,0],"4":[0,1],"5":[1,1],"6":[2,1],"7":[1,2],"8":[2,2]},
         "cells":[[1,[1,2,5,4],1],[2,[2,3,6,5],1],[3,[5,6,8,7],2]],"water":{"1":null,"2":null},"gamma_w":9810,
         "targets":{
          "stage:0":{"disp":{"1":[0,0],"2":[0,0],"3":[0,0],"4":[0,0],"5":[0,0],"6":[0,0],"7":[0,0],"8":[0,0]},"gp":{"1":[[0.5,0.5,-1,-2,0,null]],"2":[[1.5,0.5,-1,-2,0,null]],"3":[[1.5,1.5,-1,-2,0,null]]},"structs":[],"inactive":[]},
          "stage:1":{"disp":{"1":[0,0],"2":[0,0],"3":[0,0],"4":[0,0],"5":[0.001,0.002],"6":[0,0.003],"7":[0,0.05],"8":[0,0.06]},"gp":{"1":[[0.5,0.5,-1,-2,0,null]],"2":[[1.5,0.5,-1,-2,0,null]]},"structs":[],"inactive":[3]},
          "stage:2":{"disp":{"1":[0,0],"2":[0,0],"3":[0,0],"4":[0,0],"5":[0.002,0.003],"6":[0,0.004],"7":[0,0.05],"8":[0,0.06]},"gp":{"1":[[0.5,0.5,-1,-2,0,null]],"2":[[1.5,0.5,-1,-2,0,null]]},"structs":[],"inactive":[3]}},
         "stages":[{"index":0,"seq":0,"id":10,"name":"初始","target":"stage:0"},{"index":1,"seq":1,"id":11,"name":"开挖","target":"stage:1"},{"index":2,"seq":2,"id":12,"name":"支撑","target":"stage:2"}],
         "history":[
          {"index":0,"seq":0,"name":"初始","points":{"1":[0,0]},"members":{},"max_disp":0,"n_active":3},
          {"index":1,"seq":1,"name":"开挖","points":{"1":[0,0.001]},"members":{"5":{"name":"wall","type":"wall","N_min":-1000,"N_max":0,"M_absmax":2000,"head_ux":0.001,"head_uy":0,"max_ux":-0.002}},"max_disp":0.0022,"n_active":2},
          {"index":2,"seq":2,"name":"支撑","points":{"1":[0,0.002]},"members":{"5":{"name":"wall","type":"wall","N_min":-1000,"N_max":0,"M_absmax":3000,"head_ux":0.001,"head_uy":0,"max_ux":-0.003}},"max_disp":0.0036,"n_active":2}],
         "init_method":"k0"}
        """;
        var f = Path.Combine(Path.GetTempPath(), "geo2d_post_" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(f, json);
        var d = PostData.Load(f);
        File.Delete(f);
        return d;
    }

    [Fact]
    public void Post_Staged_Targets_Inactive_History()
    {
        var d = StagedSample();
        Assert.True(d.IsStaged); Assert.Equal("k0", d.InitMethod);
        Assert.Equal(3, d.Stages.Count); Assert.Equal("开挖", d.StageOf("stage:1")!.Name);
        Assert.Equal(3, d.Cells.Count);
        d.SetTarget("stage:1");
        Assert.Equal(new long[] { 1, 2 }, d.Cells.Select(c => c.Tag));
        // 已开挖单元的独有节点 7、8 不参与位移云图
        var f = PostService.NodalField(d, d.Targets["stage:1"], PostQuantity.Uy);
        Assert.False(f.ContainsKey(7)); Assert.Equal(0.003, f[6]);
        d.SetTarget("stage:0");
        Assert.Equal(3, d.Cells.Count);
        var ser = PostHistory.Series(d);
        var mx = ser.Single(s => s.Key == "m5.max_ux");
        Assert.Equal(new double?[] { null, -2.0, -3.0 }, d.History.Select(h => mx.Value(h) is double v ? Math.Round(v, 9) : (double?)null));
        Assert.Equal(3.0, ser.Single(s => s.Key == "m5.M").Value(d.History[2])!.Value, 9);
        Assert.Equal(2.0, ser.Single(s => s.Key == "P1.uy").Value(d.History[2])!.Value, 9);
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_hist_" + Guid.NewGuid().ToString("N"));
        try
        {
            var csv = File.ReadAllLines(PostHistory.WriteCsv(dir, d));
            Assert.Equal(4, csv.Length); Assert.StartsWith("index,seq,stage,n_active", csv[0].TrimStart('\uFEFF'));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Post_Static_Unchanged()
    {
        var d = PostTests.Sample();
        Assert.False(d.IsStaged);
        d.SetTarget("case:1");
        Assert.Equal(2, d.Cells.Count);
        Assert.Same(d.AllCells, d.Cells);
    }

    [Fact]
    public void Stages_Srm_RoundTrip()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_stage_srm_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = Build(dir);
            p.Stages[2].Srm = true;
            db.Save(p);
            var q = db.Load(p.DbPath);
            Assert.True(q.Stages[2].Srm);
            Assert.False(q.Stages[0].Srm);
            var script = new ScriptGenerator().ParamsJson(q);
            Assert.Contains("\"srm\": true", script);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>换材料与阶段末强度折减在 C# 求解器里。</summary>
    [Fact]
    public void Csharp_Has_ChangeProperty_And_CoupledSrm()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Solve", "StagedSrmCoupling.cs")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var srm = File.ReadAllText(Path.Combine(dir!.FullName, "src", "Geo2D.App", "Services", "Solve", "StagedSrmCoupling.cs"));
        var stage = File.ReadAllText(Path.Combine(dir.FullName, "src", "Geo2D.App", "Services", "Modeling", "StageService.cs"));
        Assert.Contains("Change Property", stage);
        Assert.Contains("srm_coupled_search", srm);
        Assert.Contains("ReduceStrength", srm);
        Assert.DoesNotContain("openseespy", srm);
    }
}
