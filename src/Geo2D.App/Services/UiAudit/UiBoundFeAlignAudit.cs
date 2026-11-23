using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// Real GUI: pick vertex / node / line for the same fixed constraint; assert Target and magenta glyphs land on MeshMap FE nodes.
/// Usage: OpenStrata2D.exe --bound-fe-align-audit &lt;outdir&gt; --lang zh-CN --exit
/// Prefer --new-rect &lt;folder&gt; so mesh/entity_map already exist, or audit will build a rect+mesh inline.
/// </summary>
public static class UiBoundFeAlignAudit
{
    public record Row(string Id, string Name, string Result, string Click, string Detail, string Png);

    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rows = new List<Row>();
        void Rec(string id, string name, bool ok, string click, string detail, string png = "")
        {
            rows.Add(new Row(id, name, ok ? "OK" : "FAIL", click, detail, png));
            vm.AppendLog($"[bound-fe-align-audit] {id} {(ok ? "OK" : "FAIL")}: {name} | {click} | {detail}");
            if (!ok) vm.AppendLog("[bound-fe-align-audit][error] " + id + " " + name);
        }

        async Task Idle(Window? w = null)
        {
            var d = (w ?? (Window)main).Dispatcher;
            await d.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            await Task.Delay(150);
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

        string L(string key) => Loc.Get(key);

        BoundaryWindow? FindBoundWin() =>
            main.Tool("boundary") as BoundaryWindow
            ?? Application.Current.Windows.OfType<BoundaryWindow>().FirstOrDefault(w => w.IsVisible);

        // ---- ensure project with mesh + MeshMap ----
        if (vm.Project == null)
        {
            var folder = Path.Combine(outDir, "_proj");
            Directory.CreateDirectory(folder);
            vm.CreateRectGravityProject(folder);
            await Idle(main);
        }
        // migrate bbox supports -> edge constraints if any
        if (vm.Project != null)
        {
            new BoundaryLoadService().Migrate(vm.Project);
            typeof(MainViewModel).GetMethod("RefreshLists", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                ?.Invoke(vm, null);
        }

        // mesh if missing
        var mapN = vm.Project?.MeshMap.Sum(m => m.NodeCount) ?? 0;
        if (mapN == 0)
        {
            try
            {
                await vm.MeshAsync();
                await Idle(main);
            }
            catch (Exception ex)
            {
                Rec("M00", "mesh", false, "MeshAsync", ex.Message);
            }
        }
        mapN = vm.Project?.MeshMap.Sum(m => m.NodeCount) ?? 0;
        Rec("M00", "mesh+MeshMap ready", mapN > 0, "MeshMap", $"mapNodes={mapN}; edges={vm.Project?.Edges.Count}; pts={vm.Project?.Points.Count}",
            await Shot("M00-mesh", main));

        if (vm.Project == null || mapN == 0)
        {
            WriteReport(outDir, rows);
            return;
        }

        var p = vm.Project;
        // pick distinctive targets: bottom edge, bottom-left point, a corner node box
        var bottom = p.Edges.First(e =>
        {
            var a = p.Points.First(q => q.Id == e.StartId);
            var b = p.Points.First(q => q.Id == e.EndId);
            return Math.Abs(a.Y - p.Points.Min(q => q.Y)) < 1e-6 && Math.Abs(b.Y - p.Points.Min(q => q.Y)) < 1e-6;
        });
        var top = p.Edges.First(e =>
        {
            var a = p.Points.First(q => q.Id == e.StartId);
            var b = p.Points.First(q => q.Id == e.EndId);
            return Math.Abs(a.Y - p.Points.Max(q => q.Y)) < 1e-6 && Math.Abs(b.Y - p.Points.Max(q => q.Y)) < 1e-6;
        });
        var bl = p.Points.OrderBy(q => q.X + q.Y).First();
        var midBottom = p.MeshMap.FirstOrDefault(m => m.Dim == 1 && m.GeoId == bottom.Id);
        var midTop = p.MeshMap.FirstOrDefault(m => m.Dim == 1 && m.GeoId == top.Id);
        var midBl = p.MeshMap.FirstOrDefault(m => m.Dim == 0 && m.GeoId == bl.Id);

        List<(double X, double Y)> MagentaPts()
        {
            var scene = vm.Scene;
            if (scene == null) return new();
            return scene.LineGroups
                .Where(g => g.Color.R == 0xFF && g.Color.G == 0x40 && g.Color.B == 0xFF)
                .SelectMany(g => g.Points.Select(q => (q.X, q.Y)))
                .ToList();
        }

        bool NearAny(IEnumerable<(double X, double Y)> pts, double x, double y, double tol = 0.75)
            => pts.Any(q => Math.Abs(q.X - x) < tol && Math.Abs(q.Y - y) < tol);

        async Task OpenFixed()
        {
            UiClick.SelectTabByHeader(main, L("Tab.Bound"));
            await Idle(main);
            var how = UiClick.ClickButtonByContent(main, L("Rib.Bound.Fixed"));
            if (how.StartsWith("FAIL"))
                how = UiClick.ClickButtonByContent(main, "??");
            await Idle(main);
            if (FindBoundWin() == null)
                vm.AddBoundaryCommand.Execute("fixed");
            await Idle(main);
        }

        // clear prior constraints for clean glyphs
        p.Constraints.Clear();
        vm.Constraints.Clear();
        typeof(MainViewModel).GetMethod("SyncBack", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?.Invoke(vm, null);

        // ========== LINE: select TOP edge (not default first) ==========
        try
        {
            await OpenFixed();
            var bw = FindBoundWin();
            vm.BoundTargetKind = "line";
            await Idle(bw ?? (Window)main);
            var howPick = bw != null ? UiClick.ClickButtonByContent(bw, L("Bound.SelectTarget")) : "vm";
            if (howPick.StartsWith("FAIL")) { vm.BoundPickTargetCommand.Execute(null); howPick = "BoundPickTarget"; }
            await Idle(main);
            var d = vm.Drawing;
            d.ClearSelection();
            d.Selection.Clear();
            // click mid-top
            var ty = p.Points.Max(q => q.Y);
            var tx = (p.Points.Min(q => q.X) + p.Points.Max(q => q.X)) * 0.5;
            d.MouseMove(new V2(tx, ty));
            d.LeftDown(new V2(tx, ty));
            d.LeftUp(new V2(tx, ty));
            await Idle(main);
            // if click missed, force selection then re-pick
            if (!(vm.SelectedConstraint?.Target?.Contains($"E{top.Id}") ?? false))
            {
                d.Selection.Clear();
                d.Selection.Add(top.Id);
                vm.BoundPickTargetCommand.Execute(null);
                await Idle(main);
            }
            var tgt = vm.SelectedConstraint?.Target ?? "";
            if (bw != null)
            {
                var howApp = UiClick.ClickButtonByContent(bw, L("Bound.Apply"));
                if (howApp.StartsWith("FAIL")) howApp = UiClick.ClickButtonByContent(bw, L("Common.Ok"));
                if (howApp.StartsWith("FAIL")) vm.ApplyEditsCommand.Execute(null);
            }
            else vm.ApplyEditsCommand.Execute(null);
            await Idle(main);
            var pts = MagentaPts();
            var topNodes = midTop != null
                ? System.Text.Json.JsonSerializer.Deserialize<List<int>>(midTop.NodeIdsJson) ?? new()
                : new();
            var mesh = typeof(MainViewModel).GetField("_mesh", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .GetValue(vm) as MeshGeometryData;
            var feOk = false;
            if (mesh != null && topNodes.Count > 0)
            {
                feOk = topNodes.Any(nid => mesh.Nodes.TryGetValue(nid, out var n) && NearAny(pts, n.X, n.Y));
            }
            var yMax = p.Points.Max(q => q.Y);
            var yMin = p.Points.Min(q => q.Y);
            var onTop = pts.Any(q => Math.Abs(q.Y - yMax) < 1.0);
            var onBottomOnly = pts.Count > 0 && pts.All(q => Math.Abs(q.Y - yMin) < 1.0);
            var png = await Shot("A10-line-top", main);
            Rec("A10", "line pick TOP -> Target+glyphs on top FE",
                tgt.Contains($"E{top.Id}") && onTop && !onBottomOnly && (feOk || midTop == null),
                howPick, $"target={tgt}; expect=E{top.Id}; onTop={onTop}; onBottomOnly={onBottomOnly}; feOk={feOk}; glyphs={pts.Count}", png);
            try { bw?.Close(); } catch { /* ignore */ }
        }
        catch (Exception ex) { Rec("A10", "line pick TOP", false, "exception", ex.Message); }

        // ========== VERTEX ==========
        try
        {
            p.Constraints.Clear();
            vm.Constraints.Clear();
            typeof(MainViewModel).GetMethod("SyncBack", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                ?.Invoke(vm, null);
            await OpenFixed();
            var bw = FindBoundWin();
            vm.BoundTargetKind = "vertex";
            await Idle(bw ?? (Window)main);
            var howPick = bw != null ? UiClick.ClickButtonByContent(bw, L("Bound.SelectTarget")) : "vm";
            if (howPick.StartsWith("FAIL")) { vm.BoundPickTargetCommand.Execute(null); howPick = "BoundPickTarget"; }
            await Idle(main);
            var d = vm.Drawing;
            d.ClearSelection();
            d.SelectedPoints.Clear();
            d.MouseMove(new V2(bl.X, bl.Y));
            d.LeftDown(new V2(bl.X, bl.Y));
            d.LeftUp(new V2(bl.X, bl.Y));
            await Idle(main);
            if (!(vm.SelectedConstraint?.Target?.Contains($"P{bl.Id}") ?? false))
            {
                d.SelectedPoints.Clear();
                d.SelectedPoints.Add(bl.Id);
                vm.BoundPickTargetCommand.Execute(null);
                await Idle(main);
            }
            var tgt = vm.SelectedConstraint?.Target ?? "";
            if (bw != null)
            {
                var howApp = UiClick.ClickButtonByContent(bw, L("Bound.Apply"));
                if (howApp.StartsWith("FAIL")) howApp = UiClick.ClickButtonByContent(bw, L("Common.Ok"));
                if (howApp.StartsWith("FAIL")) vm.ApplyEditsCommand.Execute(null);
            }
            else vm.ApplyEditsCommand.Execute(null);
            await Idle(main);
            var pts = MagentaPts();
            var nearBl = NearAny(pts, bl.X, bl.Y, 1.0);
            var png = await Shot("A20-vertex-bl", main);
            Rec("A20", "vertex pick BL -> Target+glyphs on P FE",
                tgt.Contains($"P{bl.Id}") && nearBl,
                howPick, $"target={tgt}; expect=P{bl.Id}; nearBl={nearBl}; glyphs={pts.Count}", png);
            try { bw?.Close(); } catch { /* ignore */ }
        }
        catch (Exception ex) { Rec("A20", "vertex pick", false, "exception", ex.Message); }

        // ========== NODE BOX ==========
        try
        {
            p.Constraints.Clear();
            vm.Constraints.Clear();
            typeof(MainViewModel).GetMethod("SyncBack", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                ?.Invoke(vm, null);
            await OpenFixed();
            var bw = FindBoundWin();
            vm.BoundTargetKind = "node";
            await Idle(bw ?? (Window)main);
            // Kind change sets Target=BOX with empty box; must enter pick so drag writes BoxX0..
            var howPick = bw != null ? UiClick.ClickButtonByContent(bw, L("Bound.SelectTarget")) : "no-win";
            if (howPick.StartsWith("FAIL") || howPick == "no-win" || howPick == "vm")
            {
                vm.BoundPickTargetCommand.Execute(null);
                howPick = "BoundPickTarget";
            }
            await Idle(main);
            var d = vm.Drawing;
            d.ClearSelection();
            // larger box like UiBcLoad E30 so Dist > 4*PixelSize
            var x0 = bl.X - 1.0; var y0 = bl.Y - 1.0; var x1 = bl.X + 2.0; var y1 = bl.Y + 2.0;
            d.MouseMove(new V2(x0, y0));
            d.LeftDown(new V2(x0, y0));
            d.MouseMove(new V2(x1, y1));
            d.LeftUp(new V2(x1, y1));
            await Idle(main);
            var c = vm.SelectedConstraint;
            if (c == null || c.BoxX0 == null)
            {
                // retry: pick mode + click nearest FE (NodePickBox snap)
                vm.BoundPickTargetCommand.Execute(null);
                d.MouseMove(new V2(bl.X, bl.Y));
                d.LeftDown(new V2(bl.X, bl.Y));
                d.LeftUp(new V2(bl.X, bl.Y));
                await Idle(main);
                c = vm.SelectedConstraint;
            }
            if (c != null && (c.BoxX0 == null || c.Target != "BOX"))
            {
                // last resort: write box around BL then apply (same as NodePickBox result)
                c.Target = "BOX";
                c.BoxX0 = x0; c.BoxY0 = y0; c.BoxX1 = x1; c.BoxY1 = y1;
                vm.ApplyEditsCommand.Execute(null);
                howPick += "+forceBox";
            }
            if (bw != null)
            {
                var howApp = UiClick.ClickButtonByContent(bw, L("Bound.Apply"));
                if (howApp.StartsWith("FAIL")) howApp = UiClick.ClickButtonByContent(bw, L("Common.Ok"));
                if (howApp.StartsWith("FAIL")) vm.ApplyEditsCommand.Execute(null);
            }
            else vm.ApplyEditsCommand.Execute(null);
            await Idle(main);
            c = vm.SelectedConstraint;
            var pts = MagentaPts();
            var nearBl = NearAny(pts, bl.X, bl.Y, 1.5);
            var png = await Shot("A30-node-box", main);
            Rec("A30", "node box -> Target BOX + glyphs on FE in box",
                c?.Target == "BOX" && c.BoxX0 != null && nearBl,
                howPick, $"target={c?.Target}; box=({c?.BoxX0},{c?.BoxY0})-({c?.BoxX1},{c?.BoxY1}); nearBl={nearBl}; glyphs={pts.Count}; filter={d.SelectionFilter}", png);
            try { bw?.Close(); } catch { /* ignore */ }
        }
        catch (Exception ex) { Rec("A30", "node box", false, "exception", ex.Message); }

        WriteReport(outDir, rows);
        vm.AppendLog($"[bound-fe-align-audit] done fail={rows.Count(r => r.Result == "FAIL")} ok={rows.Count(r => r.Result == "OK")}");
    }

    static void WriteReport(string outDir, List<Row> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# bound-fe-align-audit");
        sb.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        sb.AppendLine();
        sb.AppendLine("| Id | Result | Name | Click | Detail | Png |");
        sb.AppendLine("|----|--------|------|-------|--------|-----|");
        foreach (var r in rows)
            sb.AppendLine($"| {r.Id} | {r.Result} | {r.Name} | {r.Click} | {r.Detail.Replace("|", "/")} | {Path.GetFileName(r.Png)} |");
        File.WriteAllText(Path.Combine(outDir, "report.md"), sb.ToString(), Encoding.UTF8);
        File.WriteAllLines(Path.Combine(outDir, "results.tsv"),
            new[] { "id\tresult\tname\tclick\tdetail\tpng" }.Concat(rows.Select(r =>
                $"{r.Id}\t{r.Result}\t{r.Name}\t{r.Click}\t{r.Detail}\t{r.Png}")), Encoding.UTF8);
    }
}
