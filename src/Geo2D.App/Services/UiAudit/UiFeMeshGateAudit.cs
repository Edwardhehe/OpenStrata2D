using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// 无网格时边界/渗流/荷载入口 Disabled；有网格（JK01）时 Ribbon 真点击 + 选择/适用/确定。
/// 用法：OpenStrata2D.exe --open "<project-dir>" --fe-mesh-gate-audit outdir --lang zh-CN --exit
/// </summary>
public static class UiFeMeshGateAudit
{
    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        report.AppendLine("# 无网格门禁 + JK01 实机点击审计");
        report.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        report.AppendLine($"# project={vm.Project?.ProjectPath}");
        report.AppendLine($"# HasValidFeMesh={vm.HasValidFeMesh}; meshPath={vm.Project?.LoadedMeshPath}");
        report.AppendLine();
        report.AppendLine("| 步骤 | 结果 | 截图 | 点击 | 说明 |");
        report.AppendLine("|------|------|------|------|------|");

        int pass = 0, fail = 0;
        void Row(string id, string title, bool ok, string png, string click, string detail)
        {
            if (ok) pass++; else fail++;
            var rel = string.IsNullOrEmpty(png) ? "-" : Path.GetFileName(png);
            report.AppendLine($"| {id} {title} | {(ok ? "成功" : "失败")} | `{rel}` | {click.Replace("|", "/")} | {detail.Replace("|", "/")} |");
            vm.AppendLog($"[fe-mesh-gate-audit] {id} {(ok ? "OK" : "FAIL")}: {title} — {detail}");
            if (!ok) vm.AppendLog($"[fe-mesh-gate-audit][error] {id}: {detail}");
        }

        async Task Idle(Window? w = null)
        {
            var d = (w ?? (Window)main).Dispatcher;
            await d.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            await Task.Delay(160);
            await d.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(80);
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

        string[] BoundLabels() => new[]
        {
            L("Rib.Bc.Constraint"), L("Rib.Bc.Disp"),
            L("Rib.Bc.NodalHead"), L("Rib.Bc.SeepageFace"),
            L("Rib.Ld.Force"), L("Rib.Ld.Moment"),
            L("Rib.Ld.Pressure"), L("Rib.Ld.Prestress"),
            L("Rib.Ld.Gravity"), L("Rib.Ld.Body"),
        };

        async Task SwitchBoundTab()
        {
            var how = UiClick.SelectTabByHeader(main, L("Tab.Boundary"));
            if (how.StartsWith("FAIL", StringComparison.Ordinal))
                vm.WorkTabIndex = WorkTabLayers.Bound;
            await Idle(main);
            main.UpdateLayout();
        }

        (int enabled, int total, string detail) CountEnabled()
        {
            var labels = BoundLabels();
            int en = 0;
            var parts = new List<string>();
            foreach (var lab in labels)
            {
                var b = UiClick.FindButton(main, lab);
                var on = b != null && b.IsEnabled;
                if (on) en++;
                parts.Add($"{lab}={(b == null ? "missing" : (on ? "ON" : "OFF"))}");
            }
            return (en, labels.Length, string.Join("; ", parts));
        }

        void Finish()
        {
            report.AppendLine();
            report.AppendLine($"# done pass={pass} fail={fail}");
            var md = Path.Combine(outDir, "report.md");
            File.WriteAllText(md, report.ToString(), Encoding.UTF8);
            vm.AppendLog($"[fe-mesh-gate-audit] done pass={pass} fail={fail} -> {md}");
            if (fail > 0) vm.AppendLog($"[fe-mesh-gate-audit][error] {fail} step(s) failed");
        }

        vm.ShowWindow = n => main.ShowTool(n);

        // A. 前置：必须 --open JK01
        try
        {
            var path = vm.Project?.ProjectPath ?? "";
            var norm = path.Replace('/', '\\');
            var isJk = norm.Contains(@"Desktop\JK01", StringComparison.OrdinalIgnoreCase)
                       || norm.TrimEnd('\\').EndsWith("JK01", StringComparison.OrdinalIgnoreCase);
            var png = await Shot("A00-jk01-open", main);
            Row("A00", "已打开 JK01 工程", vm.Project != null && isJk, png, "--open JK01",
                $"path={path}; edges={vm.Project?.Edges.Count}; HasValidFeMesh={vm.HasValidFeMesh}; mesh={vm.Project?.LoadedMeshPath}");
            if (vm.Project == null || !isJk)
            {
                Finish();
                return;
            }
        }
        catch (Exception ex)
        {
            Row("A00", "打开 JK01", false, "", "exception", ex.Message);
            Finish();
            return;
        }

        // B. 有网格：10 入口 Enabled
        try
        {
            await SwitchBoundTab();
            var (en, total, detail) = CountEnabled();
            var png = await Shot("B00-with-mesh-buttons", main);
            Row("B00", "有网格时边界页签10入口Enabled", vm.HasValidFeMesh && en == total, png,
                "SelectTab Boundary + IsEnabled",
                $"HasValidFeMesh={vm.HasValidFeMesh}; enabled={en}/{total}; {detail}");
        }
        catch (Exception ex)
        {
            Row("B00", "有网格按钮", false, "", "exception", ex.Message);
        }

        // C. JK01 Ribbon 真点击：约束 / 集中力 / 节点水头
        async Task RunOne(string id, string ribKey, string toolKey, bool isLoad)
        {
            try
            {
                await SwitchBoundTab();
                var lab = L(ribKey);
                var btn = UiClick.FindButton(main, lab);
                if (btn == null || !btn.IsEnabled)
                {
                    Row($"{id}a", $"Ribbon点{lab}", false, await Shot($"{id}a-missing", main), "FindButton",
                        $"btn={(btn == null ? "null" : $"enabled={btn.IsEnabled}")}");
                    return;
                }

                var beforeC = vm.Constraints.Count;
                var beforeL = vm.Loads.Count;
                var beforeS = vm.SeepageBcs.Count;

                var howClick = UiClick.ClickButtonByContent(main, lab);
                await Idle(main);
                await Task.Delay(280);
                var tw = main.Tool(toolKey);
                var opened = tw != null && tw.IsVisible;
                var pngOpen = tw != null ? await Shot($"{id}b-open", tw) : await Shot($"{id}b-open-main", main);
                Row($"{id}b", $"Ribbon真点击打开{lab}", opened && !howClick.StartsWith("FAIL", StringComparison.Ordinal),
                    pngOpen, howClick, $"tool={toolKey}; win={tw?.GetType().Name}");

                if (tw == null || !opened) return;

                if (isLoad) vm.LoadTargetKind = "line";
                else vm.BoundTargetKind = "line";
                await Idle(tw);

                vm.Drawing.SetTool("Select");
                vm.Drawing.SelectionFilter = SelectionFilterKind.Line;
                vm.Drawing.Selection.Clear();
                if (vm.Project!.Edges.Count > 0)
                    vm.Drawing.Selection.Add(vm.Project.Edges[0].Id);
                typeof(DrawingController).GetMethod("Redraw",
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    ?.Invoke(vm.Drawing, null);
                vm.RefreshSelectTargetLabels();
                await Idle(tw);
                var pngSel = await Shot($"{id}c-select", tw);
                Row($"{id}c", "选择目标(边)", vm.Drawing.Selection.Count >= 1, pngSel,
                    "Selection.Add Edge[0]", $"sel={vm.Drawing.Selection.Count}");

                var applyClick = UiClick.ClickButtonByContent(tw, Loc.Get("Bound.Apply"));
                if (applyClick.StartsWith("FAIL", StringComparison.Ordinal))
                    applyClick = UiClick.ClickButtonByContent(tw, Loc.Get("Common.Apply"));
                if (applyClick.StartsWith("FAIL", StringComparison.Ordinal))
                    applyClick = UiClick.ClickButtonByContent(tw, "适用");
                await Idle(tw);
                var stillOpen = tw.IsVisible && tw.IsLoaded;
                var pngApply = await Shot($"{id}d-apply", tw);
                Row($"{id}d", "适用", stillOpen && !applyClick.StartsWith("FAIL", StringComparison.Ordinal),
                    pngApply, applyClick,
                    $"stillOpen={stillOpen}; C={beforeC}->{vm.Constraints.Count}; L={beforeL}->{vm.Loads.Count}; S={beforeS}->{vm.SeepageBcs.Count}");

                var okClick = UiClick.ClickButtonByContent(tw, Loc.Get("Common.Ok"));
                if (okClick.StartsWith("FAIL", StringComparison.Ordinal))
                    okClick = UiClick.ClickButtonByContent(tw, "确定");
                await Idle(main);
                await Task.Delay(200);
                var closed = !tw.IsVisible || !tw.IsLoaded || main.Tool(toolKey) == null;
                try { closed = closed || !tw.IsLoaded; } catch { closed = true; }
                var pngOk = await Shot($"{id}e-after-ok", main);
                Row($"{id}e", "确定关闭", !okClick.StartsWith("FAIL", StringComparison.Ordinal),
                    pngOk, okClick, $"closed={closed}");
            }
            catch (Exception ex)
            {
                Row(id, "用例异常", false, "", "exception", ex.ToString());
            }
        }

        await RunOne("C1", "Rib.Bc.Constraint", "boundary", isLoad: false);
        await RunOne("C2", "Rib.Ld.Force", "load", isLoad: true);
        await RunOne("C3", "Rib.Bc.NodalHead", "bound-nodal-head", isLoad: false);

        // D. 无网格副本
        string? jkPath = vm.Project?.ProjectPath;
        try
        {
            if (string.IsNullOrWhiteSpace(jkPath) || !Directory.Exists(jkPath))
            {
                Row("D00", "准备无网格副本", false, "", "path", $"missing {jkPath}");
            }
            else
            {
                var nomeshDir = Path.Combine(outDir, "JK01_nomesh");
                if (Directory.Exists(nomeshDir)) Directory.Delete(nomeshDir, true);
                CopyDir(jkPath, nomeshDir);
                var meshDir = Path.Combine(nomeshDir, "mesh");
                if (Directory.Exists(meshDir)) Directory.Delete(meshDir, true);
                ClearGeoMeshMap(Path.Combine(nomeshDir, "project.db"));

                vm.TryAutoOpenDefaultProject(nomeshDir);
                await Idle(main);
                await SwitchBoundTab();
                var (en, total, detail) = CountEnabled();
                var png = await Shot("D00-nomesh-buttons", main);
                Row("D00", "无网格副本10入口Disabled", !vm.HasValidFeMesh && en == 0, png,
                    "open JK01_nomesh + IsEnabled",
                    $"HasValidFeMesh={vm.HasValidFeMesh}; enabled={en}/{total}; {detail}");

                var lab = L("Rib.Bc.Constraint");
                var btn = UiClick.FindButton(main, lab);
                var disabled = btn != null && !btn.IsEnabled;
                string clickTry = "skip-disabled";
                if (btn != null && btn.IsEnabled)
                    clickTry = UiClick.ClickButtonByContent(main, lab);
                await Idle(main);
                var tw = main.Tool("boundary");
                var openedBad = tw != null && tw.IsVisible;
                var pngTry = await Shot("D01-click-blocked", main);
                Row("D01", "无网格时点约束被拦", disabled && !openedBad, pngTry, clickTry,
                    $"btnEnabled={btn?.IsEnabled}; opened={openedBad}");

                var menuOk = !vm.OpenBoundaryWindowCommand.CanExecute(null)
                             && !vm.OpenLoadWindowCommand.CanExecute(null);
                Row("D02", "菜单OpenBoundary/LoadWindow CanExecute=false", menuOk, "",
                    "CanExecute", $"OpenBoundary={vm.OpenBoundaryWindowCommand.CanExecute(null)}; OpenLoad={vm.OpenLoadWindowCommand.CanExecute(null)}");
            }
        }
        catch (Exception ex)
        {
            Row("D00", "无网格副本", false, "", "exception", ex.ToString());
        }

        // E. 回到 JK01
        try
        {
            if (!string.IsNullOrWhiteSpace(jkPath) && Directory.Exists(jkPath)
                && jkPath.Replace('/', '\\').Contains(@"Desktop\JK01", StringComparison.OrdinalIgnoreCase))
            {
                vm.TryAutoOpenDefaultProject(jkPath);
                await Idle(main);
                await SwitchBoundTab();
                var (en, total, _) = CountEnabled();
                var png = await Shot("E00-reload-jk01", main);
                Row("E00", "重开JK01后入口再次Enabled", vm.HasValidFeMesh && en == total, png,
                    "reopen JK01", $"HasValidFeMesh={vm.HasValidFeMesh}; enabled={en}/{total}");
            }
        }
        catch (Exception ex)
        {
            Row("E00", "重开JK01", false, "", "exception", ex.Message);
        }

        Finish();
    }

    static void CopyDir(string src, string dst)
    {
        Directory.CreateDirectory(dst);
        foreach (var file in Directory.GetFiles(src))
            File.Copy(file, Path.Combine(dst, Path.GetFileName(file)), true);
        foreach (var dir in Directory.GetDirectories(src))
            CopyDir(dir, Path.Combine(dst, Path.GetFileName(dir)));
    }

    static void ClearGeoMeshMap(string dbPath)
    {
        if (!File.Exists(dbPath)) return;
        using var conn = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={dbPath}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM geo_mesh_map";
        try { cmd.ExecuteNonQuery(); } catch { /* table may miss */ }
    }
}
