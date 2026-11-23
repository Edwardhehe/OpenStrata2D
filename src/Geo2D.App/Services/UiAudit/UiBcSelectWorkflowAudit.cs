using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Geo2D.App.Geometry;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// 边界/荷载/渗流「目标选择」统一工作流实机点选审计。
/// 用法：OpenStrata2D.exe --bc-select-audit &lt;outdir&gt; --lang zh-CN --exit
/// </summary>
public static class UiBcSelectWorkflowAudit
{
    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        report.AppendLine("# 边界/荷载选择工作流实机点选审计");
        report.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        report.AppendLine();
        report.AppendLine("| 步骤 | 结果 | 截图 | 点击 | 说明 |");
        report.AppendLine("|------|------|------|------|------|");

        void Row(string id, string title, bool ok, string png, string click, string detail)
        {
            var rel = string.IsNullOrEmpty(png) ? "-" : Path.GetFileName(png);
            report.AppendLine($"| {id} {title} | {(ok ? "成功" : "失败")} | `{rel}` | {click.Replace("|", "/")} | {detail.Replace("|", "/")} |");
            vm.AppendLog($"[bc-select-audit] {id} {(ok ? "OK" : "FAIL")}: {title} — {detail}");
            if (!ok) vm.AppendLog($"[bc-select-audit][error] {id}: {detail}");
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

        vm.ShowWindow = n => main.ShowTool(n);

        // 准备工程
        try
        {
            if (vm.Project == null) vm.CreateUntitledProject();
            await Idle(main);
            if (vm.Project!.Edges.Count == 0)
                new LineEditService().AddCurves(vm.Project, Geom.Rect(new(0, 0), new(20, 10)));
            if (vm.Project.Regions.Count == 0)
                new FaceService(new LineEditService()).FacesFromLines(vm.Project, vm.Project.Edges.Select(e => e.Id).ToList());
            if (vm.Project.Cases.Count == 0)
                vm.Project.Cases.Add(new Models.LoadCaseModel { Id = 1, Name = "C1", Stage = 1 });
            vm.ApplyEditsCommand.Execute(null);
            await Idle(main);
            var png = await Shot("A00-ready", main);
            Row("A00", "准备工程+矩形面", vm.Project.Edges.Count >= 4, png, "CreateUntitled+Rect",
                $"edges={vm.Project.Edges.Count}; loadsGroups={LoadGroups.Names(vm.Project).Count}");
        }
        catch (Exception ex)
        {
            Row("A00", "准备工程", false, "", "exception", ex.Message);
            File.WriteAllText(Path.Combine(outDir, "report.md"), report.ToString(), Encoding.UTF8);
            return;
        }

        // 四个边界入口 + 荷载入口
        var cases = new (string Mode, string ToolKey, string TitleKey, Type WinType, bool IsLoad)[]
        {
            ("constraint", "boundary", "Win.Boundary", typeof(BoundaryWindow), false),
            ("disp", "bound-disp", "Win.Displacement", typeof(DisplacementWindow), false),
            ("nodal_head", "bound-nodal-head", "Win.NodalHead", typeof(NodalHeadWindow), false),
            ("seepage_face", "bound-seepage-face", "Win.SeepageFace", typeof(SeepageFaceWindow), false),
            ("point_force", "load", "Win.Load", typeof(LoadWindow), true),
        };

        int ci = 0;
        foreach (var c in cases)
        {
            ci++;
            var prefix = $"B{ci:00}";
            try
            {
                main.Tool(c.ToolKey)?.Close();
                await Idle(main);

                if (c.IsLoad)
                    vm.OpenLoadDialogCommand.Execute(c.Mode);
                else
                    vm.OpenBcDialogCommand.Execute(c.Mode);
                await Idle(main);

                var tw = main.Tool(c.ToolKey);
                var opened = tw != null && tw.IsVisible && c.WinType.IsInstanceOfType(tw);
                var pngOpen = tw != null ? await Shot($"{prefix}-open", tw) : "";
                Row($"{prefix}a", $"打开独立窗 {c.Mode}", opened, pngOpen, "OpenBc/OpenLoad+ShowTool",
                    $"tool={c.ToolKey}; type={tw?.GetType().Name}; title={tw?.Title}");

                if (tw == null || !opened)
                    continue;

                // 1) 目标类型 ↔ 选择过滤器联动（点选 Combo 或改 VM）
                if (c.IsLoad)
                {
                    // 线
                    vm.LoadTargetKind = "line";
                    await Idle(tw);
                    var okLine = vm.Drawing.SelectionFilter == SelectionFilterKind.Line;
                    // 顶点
                    vm.LoadTargetKind = "vertex";
                    await Idle(tw);
                    var okVert = vm.Drawing.SelectionFilter == SelectionFilterKind.Point;
                    var pngF = await Shot($"{prefix}-filter", main);
                    Row($"{prefix}b", "目标类型→过滤器联动(荷载)", okLine && okVert, pngF, "改LoadTargetKind",
                        $"line→{okLine}; vertex→Filter={vm.Drawing.SelectionFilter}");
                    vm.LoadTargetKind = "line";
                }
                else if (c.Mode is "nodal_head" or "seepage_face")
                {
                    // 渗流目标多为线/节点
                    vm.BoundTargetKind = "line";
                    await Idle(tw);
                    var okLine = vm.Drawing.SelectionFilter == SelectionFilterKind.Line;
                    vm.BoundTargetKind = "node";
                    await Idle(tw);
                    var okNode = vm.Drawing.SelectionFilter == SelectionFilterKind.Box;
                    var pngF = await Shot($"{prefix}-filter", main);
                    Row($"{prefix}b", "目标类型→过滤器联动(渗流)", okLine && okNode, pngF, "改BoundTargetKind",
                        $"line→{okLine}; node→Filter={vm.Drawing.SelectionFilter}");
                    vm.BoundTargetKind = "line";
                }
                else
                {
                    vm.BoundTargetKind = "line";
                    await Idle(tw);
                    var okLine = vm.Drawing.SelectionFilter == SelectionFilterKind.Line;
                    vm.BoundTargetKind = "vertex";
                    await Idle(tw);
                    var okVert = vm.Drawing.SelectionFilter == SelectionFilterKind.Point;
                    var pngF = await Shot($"{prefix}-filter", main);
                    Row($"{prefix}b", "目标类型→过滤器联动", okLine && okVert, pngF, "改BoundTargetKind",
                        $"line→{okLine}; vertex→Filter={vm.Drawing.SelectionFilter}");
                    vm.BoundTargetKind = "line";
                }

                // 2) 框选/点选后按钮文案 → 已选择 x 个目标
                vm.Drawing.SetTool("Select");
                vm.Drawing.SelectionFilter = SelectionFilterKind.Line;
                vm.Drawing.Selection.Clear();
                if (vm.Project!.Edges.Count > 0)
                    vm.Drawing.Selection.Add(vm.Project.Edges[0].Id);
                // 触发 SelectionSummary 通知
                typeof(DrawingController).GetMethod("Redraw", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    ?.Invoke(vm.Drawing, null);
                vm.RefreshSelectTargetLabels();
                await Idle(tw);
                var label = c.IsLoad ? vm.LoadSelectTargetText : vm.BoundSelectTargetText;
                var expectSel = Loc.Get(c.IsLoad ? "Load.SelectTarget.Selected" : "Bound.SelectTarget.Selected", 1);
                var labelOk = label.Contains("已选择") || label == expectSel || label.Contains("1");
                // 真点按钮文案
                var selBtn = UiClick.FindButton(tw, "选择目标") ?? UiClick.FindButton(tw, "已选择");
                var btnText = selBtn != null ? UiClick.ContentText(selBtn.Content) : "(no-btn)";
                var pngLab = await Shot($"{prefix}-label", tw);
                Row($"{prefix}c", "选择后按钮文案", labelOk || btnText.Contains("已选择") || btnText.Contains("1"),
                    pngLab, "Selection.Add+Refresh", $"VM={label}; btn={btnText}");

                // 3) 点「适用」→ 应用且窗口不关
                var applyClick = UiClick.ClickButtonByContent(tw, Loc.Get("Bound.Apply"));
                if (applyClick.StartsWith("FAIL", StringComparison.Ordinal))
                    applyClick = UiClick.ClickButtonByContent(tw, Loc.Get("Common.Apply"));
                if (applyClick.StartsWith("FAIL", StringComparison.Ordinal))
                    applyClick = UiClick.ClickButtonByContent(tw, "适用");
                await Idle(tw);
                var stillOpen = tw.IsVisible && tw.IsLoaded;
                var pngApply = await Shot($"{prefix}-apply", tw);
                Row($"{prefix}d", "适用=应用不关窗", stillOpen && !applyClick.StartsWith("FAIL", StringComparison.Ordinal),
                    pngApply, applyClick, $"stillOpen={stillOpen}");

                // 4) 点「确定」→ 应用并关闭
                var okClick = UiClick.ClickButtonByContent(tw, Loc.Get("Common.Ok"));
                if (okClick.StartsWith("FAIL", StringComparison.Ordinal))
                    okClick = UiClick.ClickButtonByContent(tw, "确定");
                await Idle(main);
                await Task.Delay(200);
                var closed = tw == null || !tw.IsVisible || !tw.IsLoaded || main.Tool(c.ToolKey) == null;
                // 若仍开着，ShowTool 缓存可能还在但已 Close
                try { closed = closed || !tw!.IsLoaded; } catch { closed = true; }
                var pngOk = await Shot($"{prefix}-after-ok", main);
                Row($"{prefix}e", "确定=应用并关窗", closed && !okClick.StartsWith("FAIL", StringComparison.Ordinal),
                    pngOk, okClick, $"closed={closed}");
            }
            catch (Exception ex)
            {
                Row($"{prefix}", $"用例 {c.Mode}", false, "", "exception", ex.ToString());
            }
        }

        // 荷载组默认
        try
        {
            var names = LoadGroups.Names(vm.Project!);
            var ok = names.Contains(LoadGroups.Default);
            var png = await Shot("C00-load-groups", main);
            Row("C00", "荷载组含默认荷载组-1", ok, png, "LoadGroups.Names",
                $"names=[{string.Join(",", names)}]; loads={vm.Project.Loads.Count}");
        }
        catch (Exception ex)
        {
            Row("C00", "荷载组", false, "", "exception", ex.Message);
        }

        File.WriteAllText(Path.Combine(outDir, "report.md"), report.ToString(), Encoding.UTF8);
        vm.AppendLog($"[bc-select-audit] report → {Path.Combine(outDir, "report.md")}");
    }
}
