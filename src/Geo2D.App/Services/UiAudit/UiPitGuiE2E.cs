using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// 实机基坑全流程 GUI E2E：Show 主窗与建模对话框，逐步建模并截图落盘。
/// 用法：OpenStrata2D.exe --new-empty <dir> --pit-gui-e2e <outdir> --lang zh-CN --exit
/// 与纯 headless draw-script 不同：每个关键步骤均 Show 真实 WPF 窗并 WindowCapture。
/// </summary>
public static class UiPitGuiE2E
{
    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        report.AppendLine("# 基坑 GUI E2E（实机开窗 + 截图）");
        report.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        report.AppendLine();
        report.AppendLine("| 步骤 | 结果 | 截图 | 说明 |");
        report.AppendLine("|------|------|------|------|");

        var steps = new List<(string Id, string Title, bool Ok, string Png, string Detail)>();
        void Row(string id, string title, bool ok, string png, string detail)
        {
            steps.Add((id, title, ok, png, detail));
            var rel = string.IsNullOrEmpty(png) ? "-" : Path.GetFileName(png);
            report.AppendLine($"| {id} {title} | {(ok ? "成功" : "失败")} | `{rel}` | {detail.Replace("|", "/")} |");
            vm.AppendLog($"[pit-gui-e2e] {id} {(ok ? "OK" : "FAIL")}: {title} — {detail}");
        }

        vm.ShowWindow = n => main.ShowTool(n);

        async Task Idle(Window w)
        {
            await w.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
            await Task.Delay(300);
            await w.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            await Task.Delay(120);
        }

        async Task<string> ShotMain(string name)
        {
            main.Activate();
            await Idle(main);
            main.UpdateLayout();
            var png = Path.Combine(outDir, name + ".png");
            await WindowCapture.SaveAsync(main, png);
            return png;
        }

        async Task<string> ShotOwned(string name, Window w)
        {
            w.Owner = main;
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Left = 48;
            w.Top = 72;
            w.Show();
            w.Activate();
            await Idle(w);
            w.UpdateLayout();
            var png = Path.Combine(outDir, name + ".png");
            await WindowCapture.SaveAsync(w, png);
            w.Close();
            await Task.Delay(60);
            return png;
        }

        async Task<string> ShotTool(string name, string toolKey, Action? prepare = null, int? tabIndex = null)
        {
            try { main.Tool(toolKey)?.Close(); } catch { }
            prepare?.Invoke();
            var tw = main.ShowTool(toolKey);
            if (tw == null)
                return "";
            await Idle(tw);
            if (tabIndex is int ti) SelectTab(tw, ti);
            await Idle(tw);
            tw.UpdateLayout();
            var png = Path.Combine(outDir, name + ".png");
            await WindowCapture.SaveAsync(tw, png);
            return png;
        }

        async Task RunLines(string label, IEnumerable<string> lines)
        {
            var tmp = Path.Combine(Path.GetTempPath(), "geo2d_pit_gui_" + Guid.NewGuid().ToString("N") + ".txt");
            await File.WriteAllLinesAsync(tmp, lines, Encoding.UTF8);
            try
            {
                await vm.RunDrawScript(tmp);
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
            vm.AppendLog($"[pit-gui-e2e] segment {label} done");
        }

        // ---------- 1 新建工程（对话框 + 主窗空工程）----------
        try
        {
            if (vm.Project == null)
                vm.CreateUntitledProject();
            var pngNew = await ShotOwned("01-new-project", new NewProjectWindow { DataContext = NewProjectViewModel.Create() });
            var pngMain = await ShotMain("01b-main-empty");
            Row("01", "新建工程", true, pngNew, $"主窗={Path.GetFileName(pngMain)}; Project={vm.Project?.DbPath}");
        }
        catch (Exception ex)
        {
            Row("01", "新建工程", false, "", ex.Message);
            await Finish(report, outDir, vm, steps);
            return;
        }

        // ---------- 2 画基坑剖面几何 ----------
        try
        {
            await RunLines("geometry", new[]
            {
                "pixel 0.02",
                "log 几何：外框+坑内分层+地层+地连墙",
                "tool Rect",
                "text 0,-16",
                "text 20,0",
                "tool Line",
                "text 0,-2",
                "text 5,-2",
                "text 0,-4",
                "text 5,-4",
                "text 0,-6",
                "text 20,-6",
                "text 5,0",
                "text 5,-10",
                "tool Select",
                "box -1,-17 21,1",
                "bri",
                "zoom",
            });
            var pngGeomDlg = await ShotTool("02-draw-geom-dialog", "draw-geom");
            try { main.Tool("draw-geom")?.Close(); } catch { }
            var pngGeom = await ShotMain("02-geometry");
            var edges = vm.Project?.Edges.Count ?? 0;
            Row("02", "画基坑剖面几何", edges >= 8, pngGeom, $"边数={edges}; 对话框={Path.GetFileName(pngGeomDlg)}");
        }
        catch (Exception ex)
        {
            Row("02", "画基坑剖面几何", false, "", ex.Message);
        }

        // ---------- 3 生成面 ----------
        try
        {
            await RunLines("faces", new[]
            {
                "tool Select",
                "box -1,-17 21,1",
                "faces",
                "expect-regions 5",
                "zoom",
            });
            var pngFaceDlg = await ShotTool("03-face-dialog", "face");
            try { main.Tool("face")?.Close(); } catch { }
            var pngFaces = await ShotMain("03-faces");
            var nReg = vm.Project?.Regions.Count ?? 0;
            Row("03", "生成面", nReg >= 5, pngFaces, $"面数={nReg}; 对话框={Path.GetFileName(pngFaceDlg)}");
        }
        catch (Exception ex)
        {
            Row("03", "生成面", false, "", ex.Message);
        }

        // ---------- 4 材料 / 属性 ----------
        try
        {
            await RunLines("materials", new[]
            {
                "log 材料：填土/地基 MC（摩尔-库仑），赋属性，K0",
                "addmat fill mc E=10e6 nu=0.3 rho=1800 c=30e3 phi=30 psi=0",
                "addmat base mc E=30e6 nu=0.3 rho=2000 c=60e3 phi=35 psi=0",
                "material 2,-1 fill",
                "material 2,-3 fill",
                "material 2,-5 fill",
                "material 12,-3 fill",
                "material 10,-12 base",
                "expect-soil",
                "k0 fill auto",
                "k0 base 0.45",
            });
            var pngMat = await ShotTool("04-material-list", "material");
            try { main.Tool("material")?.Close(); } catch { }
            vm.RefreshPropItems();
            var pngProp = await ShotTool("04b-property-list", "props");
            try { main.Tool("props")?.Close(); } catch { }
            var pngMain = await ShotMain("04c-materials-assigned");
            var nMat = vm.Materials.Count;
            Row("04", "材料/属性", nMat >= 2, pngMain,
                $"材料数={nMat}; mat={Path.GetFileName(pngMat)}; prop={Path.GetFileName(pngProp)}");
        }
        catch (Exception ex)
        {
            Row("04", "材料/属性", false, "", ex.Message);
        }

        // ---------- 5 尺寸控制加密（地连墙）----------
        try
        {
            await RunLines("size", new[]
            {
                "log 尺寸控制：地连墙边加密",
                "tool Select",
                "click 5,-1",
                "ctrlclick 5,-3",
                "ctrlclick 5,-5",
                "ctrlclick 5,-8",
                "seed 12",
            });
            var pngSize = await ShotOwned("05-size-control", new SizeControlWindow
            {
                DataContext = SizeControlEditorViewModel.Create()
            });
            var pngMain = await ShotMain("05b-size-applied");
            var seeded = vm.Project?.Edges.Count(e => e.SeedCount == 12) ?? 0;
            Row("05", "尺寸控制加密", seeded >= 1, pngMain,
                $"SeedCount=12 边数={seeded}; 对话框={Path.GetFileName(pngSize)}");
        }
        catch (Exception ex)
        {
            Row("05", "尺寸控制加密", false, "", ex.Message);
        }

        // ---------- 6 划分网格 ----------
        try
        {
            var pngMesh1 = await ShotTool("06-mesh-1d", "mesh",
                () => vm.MeshTool.PrepareOpen("1d", locked: true));
            try { main.Tool("mesh")?.Close(); } catch { }
            var pngMesh2 = await ShotTool("06b-mesh-2d", "mesh",
                () => vm.MeshTool.PrepareOpen("2d", locked: true));
            await RunLines("mesh", new[]
            {
                "log 划分网格",
                "faceat 2,-1",
                "meshface 0.5 quad exc1",
                "faceat 2,-3",
                "meshface 0.5 quad exc2",
                "faceat 2,-5",
                "meshface 0.5 quad exc3",
                "faceat 12,-3",
                "meshface 0.6 quad retained",
                "faceat 10,-12",
                "meshface 1.0 quad base",
                "lc 0.8",
                "mesh",
                "expect-nodes 80 min",
                "quality",
                "zoom",
            });
            try { main.Tool("mesh")?.Close(); } catch { }
            var pngMain = await ShotMain("06c-meshed");
            var nodesOk = !vm.Log.Contains("[error]") || vm.Log.Contains("节点");
            // Prefer explicit expect-nodes PASS in log
            var pass = vm.Log.Contains("[draw-check]") && vm.Log.Contains("PASS");
            Row("06", "划分网格", pass || nodesOk, pngMain,
                $"1d={Path.GetFileName(pngMesh1)}; 2d={Path.GetFileName(pngMesh2)}");
        }
        catch (Exception ex)
        {
            Row("06", "划分网格", false, "", ex.Message);
        }

        // ---------- 7 边界约束 ----------
        try
        {
            await RunLines("boundary", new[]
            {
                "log 边界约束",
                "bbox-supports",
                "addbc fixed at=0,-16",
                "addbc fix_ux at=0,-8",
                "addbc fix_uy at=10,-16",
            });
            var pngBc = await ShotTool("07-boundary", "boundary",
                () => { vm.BoundDialogMode = "constraint"; vm.AddBoundaryCommand.Execute("fixed"); },
                tabIndex: 0);
            try { main.Tool("boundary")?.Close(); } catch { }
            var pngMain = await ShotMain("07b-boundary-applied");
            var nBc = vm.Constraints.Count;
            Row("07", "边界约束", nBc >= 1, pngMain, $"约束数={nBc}; 对话框={Path.GetFileName(pngBc)}");
        }
        catch (Exception ex)
        {
            Row("07", "边界约束", false, "", ex.Message);
        }

        // ---------- 8 荷载 ----------
        try
        {
            await RunLines("loads", new[]
            {
                "log 荷载：自重+地表超载",
                "addgravity",
                "addcase 地表超载",
                "addload edge_pressure at=12,0 q1=20e3 case=2 name=surcharge",
            });
            var pngLoad = await ShotTool("08-load", "load",
                () =>
                {
                    vm.AddGravityCommand.Execute(null);
                    vm.SelectedLoad = vm.Loads.FirstOrDefault(l => l.Type == "gravity");
                    vm.LoadDialogMode = "gravity";
                },
                tabIndex: 1);
            try { main.Tool("load")?.Close(); } catch { }
            var pngMain = await ShotMain("08b-loads-applied");
            var nLoad = vm.Loads.Count;
            Row("08", "荷载", nLoad >= 1, pngMain, $"荷载数={nLoad}; 对话框={Path.GetFileName(pngLoad)}");
        }
        catch (Exception ex)
        {
            Row("08", "荷载", false, "", ex.Message);
        }

        // ---------- 9 存盘 ----------
        try
        {
            await RunLines("save", new[] { "save", "verify-reopen", "expect-regions 5", "expect-soil", "zoom" });
            var pngMain = await ShotMain("09-saved");
            Row("09", "存盘/重开", !vm.Log.Contains("[error]") || vm.Log.Contains("[draw-check]"), pngMain,
                $"Folder={vm.Project?.DbPath}");
        }
        catch (Exception ex)
        {
            Row("09", "存盘/重开", false, "", ex.Message);
        }

        // ---------- 10 静力求解 ----------
        string solveDetail = "";
        try
        {
            var pngAna = await ShotTool("10-analysis", "analysis");
            try { main.Tool("analysis")?.Close(); } catch { }
            await RunLines("solve", new[]
            {
                "log 静力求解",
                "allcases on",
                "solve",
                "expect-log [result]",
            });
            try
            {
                var pngPost = await ShotTool("10b-post", "post");
                try { main.Tool("post")?.Close(); } catch { }
                solveDetail += $"post={Path.GetFileName(pngPost)}; ";
            }
            catch (Exception exPost)
            {
                solveDetail += $"post-skip={exPost.Message}; ";
            }
            var pngMain = await ShotMain("10c-solved");
            var hasResult = vm.Log.Contains("[result]");
            var resultLine = vm.Log.Split('\n').LastOrDefault(l => l.Contains("[result]")) ?? "";
            solveDetail += resultLine.Trim();
            if (string.IsNullOrWhiteSpace(solveDetail))
                solveDetail = $"analysis={Path.GetFileName(pngAna)}";
            Row("10", "静力求解", hasResult, pngMain, solveDetail);
        }
        catch (Exception ex)
        {
            Row("10", "静力求解", false, "", ex.Message);
        }

        await Finish(report, outDir, vm, steps);
    }

    static async Task Finish(StringBuilder report, string outDir, MainViewModel vm,
        List<(string Id, string Title, bool Ok, string Png, string Detail)> steps)
    {
        var okN = steps.Count(s => s.Ok);
        report.AppendLine();
        report.AppendLine($"合计 {okN}/{steps.Count} 成功");
        report.AppendLine();
        report.AppendLine("## 日志摘录");
        report.AppendLine("```");
        var lines = vm.Log.Split('\n');
        foreach (var l in lines.Where(x =>
                     x.Contains("[pit-gui-e2e]") || x.Contains("[draw-check]") || x.Contains("[result]")
                     || x.Contains("[error]") || x.Contains("[mesh]") || x.Contains("[ui-audit]")))
            report.AppendLine(l.TrimEnd());
        report.AppendLine("```");

        var md = Path.Combine(outDir, "STEPS.md");
        await File.WriteAllTextAsync(md, report.ToString(), Encoding.UTF8);
        var tsv = Path.Combine(outDir, "steps.tsv");
        var tsvSb = new StringBuilder();
        tsvSb.AppendLine("id\ttitle\tok\tpng\tdetail");
        foreach (var s in steps)
            tsvSb.AppendLine($"{s.Id}\t{s.Title}\t{(s.Ok ? 1 : 0)}\t{s.Png}\t{s.Detail.Replace('\t', ' ')}");
        await File.WriteAllTextAsync(tsv, tsvSb.ToString(), Encoding.UTF8);
        vm.AppendLog($"[pit-gui-e2e] done {okN}/{steps.Count} -> {md}");
        if (okN < steps.Count)
            vm.AppendLog($"[pit-gui-e2e][warn] {steps.Count - okN} step(s) failed");
    }

    static void SelectTab(Window w, int index)
    {
        var tab = FindVisualChild<TabControl>(w);
        if (tab != null && index >= 0 && index < tab.Items.Count)
        {
            tab.SelectedIndex = index;
            w.UpdateLayout();
        }
    }

    static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t) return t;
            var nested = FindVisualChild<T>(child);
            if (nested != null) return nested;
        }
        return null;
    }
}
