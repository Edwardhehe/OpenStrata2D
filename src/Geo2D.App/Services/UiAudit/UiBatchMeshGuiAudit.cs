using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// GTS 分批剖分实机点选：两相邻面，面1 sizeA 先剖 → 面2 sizeB 再剖，检查共享边节点一致、无双节点缝。
/// 用法：OpenStrata2D.exe --batch-mesh-gui-audit &lt;outdir&gt; --lang zh-CN --exit
/// </summary>
public static class UiBatchMeshGuiAudit
{
    public record Row(string Id, string Name, string Result, string Click, string Detail, string Png);

    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rows = new List<Row>();
        var log = new StringBuilder();
        log.AppendLine("# GTS 分批剖分点选审计");
        log.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        log.AppendLine();

        void Rec(string id, string name, bool ok, string click, string detail, string png = "")
        {
            rows.Add(new Row(id, name, ok ? "OK" : "FAIL", click, detail, png));
            vm.AppendLog($"[batch-mesh-gui-audit] {id} {(ok ? "OK" : "FAIL")}: {name} | {click} | {detail}");
            if (!ok) vm.AppendLog("[batch-mesh-gui-audit][error] " + id + " " + name);
            log.AppendLine($"- **{id}** {name}: {(ok ? "OK" : "FAIL")} | {click} | {detail}");
        }

        async Task Idle(Window? w = null)
        {
            var d = (w ?? (Window)main).Dispatcher;
            await d.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            await Task.Delay(160);
            await d.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(60);
        }

        async Task<string> Shot(string name, Window w)
        {
            try { w.Activate(); } catch { /* ignore */ }
            await Idle(w);
            w.UpdateLayout();
            var png = Path.Combine(outDir, name + ".png");
            await WindowCapture.SaveAsync(w, png);
            return png;
        }

        async Task<string> ShotMain(string name) => await Shot(name, main);

        string L(string key) => Loc.Get(key);

        async Task WaitMesh()
        {
            for (int i = 0; i < 120 && vm.IsBusy; i++)
                await Task.Delay(500);
            await Idle(main);
        }

        // ---------- A. 工程 + 两层相邻面（程序建几何，后续划分用真点击） ----------
        try
        {
            if (vm.Project == null) vm.CreateUntitledProject();
            var projDir = Path.Combine(outDir, "batch-mesh-proj");
            Directory.CreateDirectory(projDir);
            vm.Project!.ProjectPath = projDir;

            var p = vm.Project;
            p.Points.Clear(); p.Edges.Clear(); p.Loops.Clear(); p.Regions.Clear();
            p.MeshMap.Clear(); p.EmbeddedLines.Clear();
            var lines = new LineEditService();
            lines.AddCurves(p, Geom.Rect(new(0, -10), new(20, 0)));
            lines.AddCurve(p, new Curve(new(0, -4), new(20, -4)));
            var fr = new FaceService(lines).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
            // 默认土材料
            if (!p.Materials.Any(SoilMaterial.IsSoil))
            {
                var mid = p.Materials.DefaultIfEmpty().Max(m => m?.Id ?? 0) + 1;
                p.Materials.Add(new MaterialModel
                {
                    Id = mid, Name = "soil-batch", E = 30e6, Nu = 0.3, Rho = 2000,
                    Notes = ""
                });
            }
            var soil = SoilMaterial.First(p.Materials)!;
            foreach (var r in p.Regions) r.MaterialId = soil.Id;

            // 必须走 OnLinesChanged → SyncUiFromProject，把 Project.Regions 同步进 VM.Regions；
            // 否则 MeshAsync 里 SyncBack 会用空的 ObservableCollection 覆盖掉刚建的面。
            typeof(MainViewModel).GetMethod("OnLinesChanged",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.Invoke(vm, new object?[] { "batch-mesh-audit" });
            await Idle(main);
            var png = await ShotMain("A00-two-layers");
            var shared = SharedEdgeIds(p);
            Rec("A00", "准备两相邻面+赋土", fr.Created == 2 && shared.Count == 1 && SoilMaterial.FacesMissingSoil(p).Count == 0,
                "LineEdit+FaceService+soil",
                $"faces={p.Regions.Count}; sharedEdges={shared.Count}; created={fr.Created}", png);
        }
        catch (Exception ex)
        {
            Rec("A00", "准备两相邻面", false, "exception", ex.Message);
            WriteReport(outDir, rows, log, false);
            return;
        }

        var regions = vm.Project!.Regions.OrderBy(r => GeometryService.RegionArea(vm.Project, r.Id)).ToList();
        // 下层面积 80 (y -10..-4)，上层 120 (y -4..0)
        var faceSmall = regions[0]; // size A 先剖
        var faceLarge = regions[1]; // size B 后剖
        const double sizeA = 2.0;
        const double sizeB = 0.8;

        // ---------- B. 打开划分2D 弹窗（真点击） ----------
        MeshWindow? mw = null;
        try
        {
            UiClick.SelectTabByHeader(main, L("Tab.Mesh"));
            await Idle(main);
            // 关掉已有
            foreach (Window w in Application.Current.Windows)
                if (w is MeshWindow existing) { try { existing.Close(); } catch { /* */ } }
            await Idle(main);
            var how = UiClick.ClickButtonByContent(main, L("Rib.Mesh.2D"));
            await Idle(main);
            await Task.Delay(250);
            mw = Application.Current.Windows.OfType<MeshWindow>().FirstOrDefault()
                 ?? main.Tool("mesh") as MeshWindow;
            var png = mw != null ? await Shot("B00-mesh-window", mw) : await ShotMain("B00-mesh-window-missing");
            Rec("B00", "真点击打开划分2D弹窗", mw != null && !how.StartsWith("FAIL"), how,
                mw != null ? $"title={mw.Title}" : "no MeshWindow", png);
            if (mw == null)
            {
                WriteReport(outDir, rows, log, false);
                return;
            }
            if (mw.DataContext is MeshToolViewModel mt0)
            {
                mt0.SelectedElemType = "quad";
            }
        }
        catch (Exception ex)
        {
            Rec("B00", "打开划分2D", false, "exception", ex.Message);
            WriteReport(outDir, rows, log, false);
            return;
        }

        // ---------- C. 面1 sizeA 先剖 ----------
        try
        {
            var d = vm.Drawing;
            d.ClearSelection();
            d.SelectedRegions.Clear();
            d.SelectedRegions.Add(faceSmall.Id);
            d.SetTool("Select");
            d.SelectionFilter = SelectionFilterKind.Face;
            d.MeshLcText = sizeA.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            d.MeshGroupText = "batch-A";
            if (mw!.DataContext is MeshToolViewModel mt)
            {
                mt.SelectedElemType = "quad";
                mt.NotifyTargetChanged();
            }
            await Idle(mw);
            var pngSel = await Shot("C00-face1-selected", mw);
            Rec("C00", $"选中面1(id={faceSmall.Id}) size={sizeA}", d.SelectedRegions.Count == 1,
                "SelectedRegions.Add", $"lc={d.MeshLcText}", pngSel);

            var howMesh = UiClick.ClickButtonByContent(mw, L("Mesh.Gts.RunMesh"));
            await WaitMesh();
            var png = await Shot("C01-after-face1-mesh", mw);
            var pngVp = await ShotMain("C01b-viewport-face1");
            var mapped = vm.Project.MeshMap.Where(m => m.Dim == 2).Select(m => m.GeoId).OrderBy(x => x).ToList();
            var ok = mapped.Contains(faceSmall.Id) && !vm.Log.Contains("[error]", StringComparison.OrdinalIgnoreCase);
            Rec("C01", "真点击划分-仅面1", ok && !howMesh.StartsWith("FAIL"), howMesh,
                $"meshMap2d=[{string.Join(",", mapped)}]; busy={vm.IsBusy}", png);
            _ = pngVp;
        }
        catch (Exception ex)
        {
            Rec("C01", "面1剖分", false, "exception", ex.Message);
        }

        // ---------- D. 面2 sizeB 再剖（应重剖 面1∪面2，共享边共节点） ----------
        long sharedEdgeId = SharedEdgeIds(vm.Project!).FirstOrDefault();
        HashSet<int>? nodesAfter1 = null;
        try
        {
            nodesAfter1 = NodesOnEdge(vm.Project!, sharedEdgeId);
        }
        catch { /* */ }

        try
        {
            var d = vm.Drawing;
            d.ClearSelection();
            d.SelectedRegions.Clear();
            d.SelectedRegions.Add(faceLarge.Id);
            d.MeshLcText = sizeB.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            d.MeshGroupText = "batch-B";
            if (mw!.DataContext is MeshToolViewModel mt)
            {
                mt.SelectedElemType = "quad";
                mt.NotifyTargetChanged();
            }
            await Idle(mw);
            var pngSel = await Shot("D00-face2-selected", mw);
            Rec("D00", $"选中面2(id={faceLarge.Id}) size={sizeB}", d.SelectedRegions.Contains(faceLarge.Id),
                "SelectedRegions.Add", $"lc={d.MeshLcText}; priorMap2d={vm.Project.MeshMap.Count(m => m.Dim == 2)}", pngSel);

            var howMesh = UiClick.ClickButtonByContent(mw, L("Mesh.Gts.RunMesh"));
            await WaitMesh();
            var png = await Shot("D01-after-face2-mesh", mw);
            var pngVp = await ShotMain("D01b-viewport-both");
            var mapped = vm.Project.MeshMap.Where(m => m.Dim == 2).Select(m => m.GeoId).OrderBy(x => x).ToList();
            var both = mapped.Contains(faceSmall.Id) && mapped.Contains(faceLarge.Id);
            var noErr = !vm.Log.Contains("[error]", StringComparison.OrdinalIgnoreCase);
            Rec("D01", "真点击划分-面2(∪已剖分)", both && noErr && !howMesh.StartsWith("FAIL"), howMesh,
                $"meshMap2d=[{string.Join(",", mapped)}]", png);
            _ = pngVp;
        }
        catch (Exception ex)
        {
            Rec("D01", "面2剖分", false, "exception", ex.Message);
        }

        // ---------- E. 共享边节点连续性 ----------
        try
        {
            var p = vm.Project!;
            var edgeNodes = NodesOnEdge(p, sharedEdgeId);
            // 两面区域节点
            var n1 = NodesOnRegion(p, faceSmall.Id);
            var n2 = NodesOnRegion(p, faceLarge.Id);
            var sharedInBoth = edgeNodes.Count(n => n1.Contains(n) && n2.Contains(n));
            // 几何边上不应出现「只属于一面」的重复坐标缝：用 msh 坐标查双节点
            var (dupSeam, detail) = CheckNoDoubleNodeSeam(p, sharedEdgeId);
            var ok = edgeNodes.Count >= 2 && sharedInBoth == edgeNodes.Count && !dupSeam;
            var png = await ShotMain("E00-shared-edge-check");
            Rec("E00", "共享边节点连续且无双节点缝", ok,
                $"sharedEdge={sharedEdgeId}",
                $"edgeNodes={edgeNodes.Count}; inBoth={sharedInBoth}; dupSeam={dupSeam}; {detail}; after1={(nodesAfter1?.Count.ToString() ?? "?")}",
                png);
            File.WriteAllText(Path.Combine(outDir, "shared_edge_nodes.json"),
                JsonSerializer.Serialize(new
                {
                    sharedEdgeId,
                    edgeNodes = edgeNodes.OrderBy(x => x).ToList(),
                    face1 = faceSmall.Id,
                    face2 = faceLarge.Id,
                    sizeA,
                    sizeB,
                    region1Nodes = n1.Count,
                    region2Nodes = n2.Count,
                    dupSeam,
                    detail
                }, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
        }
        catch (Exception ex)
        {
            Rec("E00", "共享边检查", false, "exception", ex.Message);
        }

        // ---------- F. 面局部尺寸是否写入 ----------
        try
        {
            var a = vm.Project!.Regions.First(r => r.Id == faceSmall.Id).MeshLc;
            var b = vm.Project.Regions.First(r => r.Id == faceLarge.Id).MeshLc;
            Rec("F00", "局部 MeshLc 已写在面上", a == sizeA && b == sizeB,
                "Region.MeshLc", $"face1.lc={a}; face2.lc={b}");
        }
        catch (Exception ex)
        {
            Rec("F00", "局部尺寸", false, "exception", ex.Message);
        }

        var allOk = rows.All(r => r.Result == "OK");
        WriteReport(outDir, rows, log, allOk);
        vm.AppendLog($"[batch-mesh-gui-audit] done -> {outDir}; allOk={allOk}");
    }

    static List<long> SharedEdgeIds(ProjectData p)
    {
        if (p.Regions.Count < 2) return new();
        var a = OuterAbs(p, p.Regions[0].Id);
        var b = OuterAbs(p, p.Regions[1].Id);
        return a.Intersect(b).ToList();
    }

    static HashSet<long> OuterAbs(ProjectData p, long rid)
    {
        var loop = p.Loops.FirstOrDefault(l => l.RegionId == rid && l.Role == "outer");
        if (loop == null) return new();
        return GeometryService.ParseEdges(loop.EdgesJson).Select(Math.Abs).ToHashSet();
    }

    static HashSet<int> NodesOnEdge(ProjectData p, long edgeId)
    {
        var m = p.MeshMap.FirstOrDefault(x => x.Dim == 1 && x.GeoId == edgeId);
        if (m == null) return new();
        return (JsonSerializer.Deserialize<List<int>>(m.NodeIdsJson) ?? new()).ToHashSet();
    }

    static HashSet<int> NodesOnRegion(ProjectData p, long rid)
    {
        var m = p.MeshMap.FirstOrDefault(x => x.Dim == 2 && x.GeoId == rid);
        if (m == null) return new();
        return (JsonSerializer.Deserialize<List<int>>(m.NodeIdsJson) ?? new()).ToHashSet();
    }

    /// <summary>若共享边在 msh 中出现坐标重合但 id 不同的节点对，则判为双节点缝。</summary>
    static (bool dupSeam, string detail) CheckNoDoubleNodeSeam(ProjectData p, long edgeId)
    {
        var msh = p.LoadedMeshPath;
        if (string.IsNullOrEmpty(msh) || !File.Exists(msh))
            return (true, "no msh");
        try
        {
            var mesh = new GmshMeshReader().Read(msh);
            var edgeNodeIds = NodesOnEdge(p, edgeId);
            if (edgeNodeIds.Count == 0) return (true, "no edge map");
            var pts = new List<(int id, double x, double y)>();
            foreach (var id in edgeNodeIds)
            {
                if (!mesh.Nodes.TryGetValue(id, out var n)) continue;
                pts.Add((id, n.X, n.Y));
            }
            if (pts.Count < 2 && mesh.Nodes.Count > 0)
            {
                pts.Clear();
                var e = p.Edges.First(x => x.Id == edgeId);
                var a = p.Points.First(q => q.Id == e.StartId);
                var b = p.Points.First(q => q.Id == e.EndId);
                foreach (var (id, n) in mesh.Nodes)
                {
                    var dist = SegDist(n.X, n.Y, a.X, a.Y, b.X, b.Y);
                    if (dist < 1e-4) pts.Add((id, n.X, n.Y));
                }
            }
            // 坐标桶：同坐标多 id → 双节点
            var buckets = pts.GroupBy(q => (Math.Round(q.x, 6), Math.Round(q.y, 6))).ToList();
            var dups = buckets.Where(g => g.Select(x => x.id).Distinct().Count() > 1).ToList();
            if (dups.Count > 0)
                return (true, $"dupBuckets={dups.Count}; first=({dups[0].Key}); ids=[{string.Join(",", dups[0].Select(x => x.id))}]");
            return (false, $"uniquePts={pts.Count}; buckets={buckets.Count}");
        }
        catch (Exception ex)
        {
            return (true, "ex:" + ex.Message);
        }
    }

    static double Hyp(double a, double b) => Math.Sqrt(a * a + b * b);

    static double SegDist(double x, double y, double x0, double y0, double x1, double y1)
    {
        var dx = x1 - x0; var dy = y1 - y0;
        var L2 = dx * dx + dy * dy;
        if (L2 < 1e-30) return Hyp(x - x0, y - y0);
        var t = Math.Clamp(((x - x0) * dx + (y - y0) * dy) / L2, 0, 1);
        return Hyp(x - (x0 + t * dx), y - (y0 + t * dy));
    }

    static void WriteReport(string outDir, List<Row> rows, StringBuilder log, bool allOk)
    {
        var md = Path.Combine(outDir, "REPORT.md");
        var sb = new StringBuilder();
        sb.AppendLine(log.ToString());
        sb.AppendLine();
        sb.AppendLine("| Id | Name | Result | Click | Detail | Png |");
        sb.AppendLine("|----|------|--------|-------|--------|-----|");
        foreach (var r in rows)
            sb.AppendLine($"| {r.Id} | {r.Name} | {r.Result} | {r.Click.Replace("|", "/")} | {r.Detail.Replace("|", "/")} | {Path.GetFileName(r.Png)} |");
        sb.AppendLine();
        sb.AppendLine(allOk ? "**结论：PASS** — GTS 分批剖分 + 共享边共节点" : "**结论：FAIL** — 见上表");
        File.WriteAllText(md, sb.ToString(), Encoding.UTF8);
        File.WriteAllText(Path.Combine(outDir, "summary.txt"), allOk ? "PASS" : "FAIL", Encoding.UTF8);
    }
}
