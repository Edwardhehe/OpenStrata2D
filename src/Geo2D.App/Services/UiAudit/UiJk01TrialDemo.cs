using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// JK01 试机演示：实机鼠标移动 + UIA 点击，适合 ffmpeg gdigrab 录屏。
/// 用法：OpenStrata2D.exe --open "<project-dir>" --jk01-trial &lt;outdir&gt; [--pace 900] --lang zh-CN --exit
/// 不调用 SaveProject；退出前尽量删掉本演示新加的约束/荷载/渗流项。
/// </summary>
public static class UiJk01TrialDemo
{
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out PT p);
    [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }

    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir, int pace)
    {
        Directory.CreateDirectory(outDir);
        var log = new StringBuilder();
        var live = Path.Combine(outDir, "demo.live.log");
        void L(string s)
        {
            var ln = $"{DateTime.Now:HH:mm:ss} {s}";
            log.AppendLine(ln);
            try { File.AppendAllText(live, ln + "\n", Encoding.UTF8); } catch { /* ignore */ }
            vm.AppendLog("[jk01-trial] " + s);
        }

        vm.ShowWindow = n => main.ShowTool(n);
        // 静默确认删除，避免录屏卡在 MessageBox
        var prevAsk = vm.AskConfirmDelete;
        vm.AskConfirmDelete = _ => true;

        var capText = new TextBlock
        {
            FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
            Margin = new Thickness(16, 8, 16, 8), TextWrapping = TextWrapping.Wrap, MaxWidth = 900
        };
        var cap = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent,
            Topmost = true, ShowInTaskbar = false, ShowActivated = false,
            SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, IsHitTestVisible = false,
            Content = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x10, 0x30, 0x60)),
                Child = capText
            }
        };
        void Caption(string s)
        {
            capText.Text = s;
            if (!cap.IsVisible) cap.Show();
            cap.UpdateLayout();
            var wa = SystemParameters.WorkArea;
            cap.Left = wa.Left + (wa.Width - cap.ActualWidth) / 2;
            cap.Top = wa.Bottom - cap.ActualHeight - 36;
            L("== " + s);
        }
        async Task Cap(string s, double k = 1.4)
        { Caption(s); await Pace(k); await Task.Delay(500); }

        async Task Idle(int ms = 120)
        {
            await main.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(ms);
        }
        Task Pace(double k = 1) => Task.Delay((int)(pace * k));

        async Task MoveTo(Point target, int steps = 14)
        {
            GetCursorPos(out var p0);
            for (int i = 1; i <= steps; i++)
            {
                var t = i / (double)steps; t = t * t * (3 - 2 * t);
                SetCursorPos((int)(p0.X + (target.X - p0.X) * t), (int)(p0.Y + (target.Y - p0.Y) * t));
                await Task.Delay(20);
            }
        }
        Point Center(FrameworkElement e) => e.PointToScreen(new Point(e.ActualWidth / 2, e.ActualHeight / 2));

        async Task<bool> Click(FrameworkElement? el, string what, double k = 1)
        {
            if (el == null) { L("FAIL 找不到控件: " + what); return false; }
            try { el.BringIntoView(); el.UpdateLayout(); await MoveTo(Center(el)); } catch { /* ignore */ }
            await Task.Delay(220);
            var how = "";
            _ = main.Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    how = el switch
                    {
                        MenuItem mi => UiClick.InvokeMenuItem(mi),
                        TabItem ti => UiClick.SelectTab(ti),
                        Button b => UiClick.InvokeButton(b),
                        CheckBox cb => ToggleCheck(cb),
                        ToggleButton tb => ToggleNow(tb),
                        _ => "?"
                    };
                }
                catch (Exception ex) { how = "EX " + ex.Message; }
            }, DispatcherPriority.Input);
            await Idle(); await Pace(k);
            L($"click {what}: {how}");
            return true;
        }
        static string ToggleNow(ToggleButton tb)
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement(tb);
            if (peer?.GetPattern(PatternInterface.Toggle) is IToggleProvider t) { t.Toggle(); return "UIA-Toggle"; }
            tb.IsChecked = !(tb.IsChecked == true); return "IsChecked";
        }
        static string ToggleCheck(CheckBox cb)
        {
            var peer = UIElementAutomationPeer.CreatePeerForElement(cb);
            if (peer?.GetPattern(PatternInterface.Toggle) is IToggleProvider t) { t.Toggle(); return "UIA-Toggle"; }
            cb.IsChecked = !(cb.IsChecked == true); return "IsChecked";
        }

        Task<bool> ClickBtn(DependencyObject root, string locKey, double k = 1)
            => Click(UiClick.FindButton(root, Loc.Get(locKey)), locKey, k);
        Task<bool> ClickTab(string locKey)
            => Click(UiClick.FindTabItem(main, Loc.Get(locKey)), "tab " + locKey, 0.55);

        static string? PathOf(DependencyObject o, DependencyProperty dp)
            => BindingOperations.GetBinding(o, dp)?.Path?.Path;
        ComboBox? CB(DependencyObject root, string path) =>
            UiClick.FindVisualChildren<ComboBox>(root).FirstOrDefault(c => c.IsVisible &&
                (PathOf(c, Selector.SelectedItemProperty) == path
                 || PathOf(c, Selector.SelectedValueProperty) == path
                 || PathOf(c, ComboBox.TextProperty) == path
                 || PathOf(c, Selector.SelectedValueProperty)?.Contains(path) == true));

        async Task Choose(ComboBox? cb, Func<object, bool> pred, string what)
        {
            if (cb == null) { L("FAIL 找不到下拉: " + what); return; }
            await MoveTo(Center(cb)); await Task.Delay(120);
            cb.IsDropDownOpen = true; await Idle(500);
            var item = cb.Items.Cast<object>().FirstOrDefault(pred);
            if (item != null && cb.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement fe && fe.IsVisible)
            { try { await MoveTo(Center(fe), 8); } catch { } await Task.Delay(200); }
            cb.SelectedItem = item;
            cb.IsDropDownOpen = false;
            await Pace(0.45);
            L($"choose {what} = {(item == null ? "<none>" : item.ToString())}");
        }

        async Task SelectFirstEdge(bool isLoad)
        {
            if (isLoad) vm.LoadTargetKind = "line";
            else vm.BoundTargetKind = "line";
            await Idle(80);
            vm.Drawing.SetTool("Select");
            vm.Drawing.SelectionFilter = SelectionFilterKind.Line;
            vm.Drawing.Selection.Clear();
            if (vm.Project!.Edges.Count > 0)
                vm.Drawing.Selection.Add(vm.Project.Edges[0].Id);
            typeof(DrawingController).GetMethod("Redraw",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                ?.Invoke(vm.Drawing, null);
            vm.RefreshSelectTargetLabels();
            await Idle(120);
            L($"select edge: count={vm.Drawing.Selection.Count}; label={(isLoad ? vm.LoadSelectTargetText : vm.BoundSelectTargetText)}");
        }

        async Task ApplyAndOk(Window tw, string tag)
        {
            var apply = UiClick.FindButton(tw, Loc.Get("Bound.Apply"))
                        ?? UiClick.FindButton(tw, Loc.Get("Common.Apply"))
                        ?? UiClick.FindButton(tw, "适用");
            await Click(apply, tag + "/适用", 0.9);
            await Idle(200);
            var ok = UiClick.FindButton(tw, Loc.Get("Common.Ok"))
                     ?? UiClick.FindButton(tw, Loc.Get("Common.OK"))
                     ?? UiClick.FindButton(tw, "确定");
            await Click(ok, tag + "/确定", 0.8);
            await Idle(250);
        }

        // ---- 记录基线，便于还原 ----
        var beforeC = vm.Constraints.Select(c => c.Id).ToHashSet();
        var beforeL = vm.Loads.Select(l => l.Id).ToHashSet();
        var beforeS = vm.SeepageBcs.Select(s => s.Id).ToHashSet();
        L($"baseline C={beforeC.Count} L={beforeL.Count} S={beforeS.Count}");

        try
        {
            try { main.WindowState = WindowState.Maximized; main.Activate(); } catch { }
            await Idle(300);

            await Cap("OpenStrata2D 试机 · 打开 JK01", 1.8);
            L("OpenStrata2D JK01 trial start");
            var path = vm.Project?.ProjectPath ?? "";
            L($"project={path}; edges={vm.Project?.Edges.Count}; HasValidFeMesh={vm.HasValidFeMesh}");
            if (vm.Project == null)
            {
                L("FAIL: 未打开工程，请配合 --open JK01");
                File.WriteAllText(Path.Combine(outDir, "demo.log"), log.ToString(), Encoding.UTF8);
                return;
            }
            await Pace(2.0); await Task.Delay(800);

            // 1) 模型树扫一眼：网格组勾选显隐快闪
            await Cap("模型树：网格组显隐快闪");
            await Idle(200);
            // 切到模型侧栏
            try
            {
                vm.SideTreeTabIndex = SideTreeLayers.Model;
                await Idle(200);
            }
            catch { /* ignore */ }

            var meshCb = UiClick.FindVisualChildren<CheckBox>(main)
                .FirstOrDefault(c => c.IsVisible
                    && System.Windows.Automation.AutomationProperties.GetAutomationId(c) == "TreeGroupVisible"
                    && c.DataContext is TreeNodeViewModel tn
                    && (tn.Category.Contains("mesh", StringComparison.OrdinalIgnoreCase)
                        || tn.Title.Contains("网格", StringComparison.OrdinalIgnoreCase)
                        || tn.Category == "meshgroup"));
            if (meshCb == null)
            {
                meshCb = UiClick.FindVisualChildren<CheckBox>(main)
                    .FirstOrDefault(c => c.IsVisible
                        && System.Windows.Automation.AutomationProperties.GetAutomationId(c) == "TreeGroupVisible");
            }
            if (meshCb != null)
            {
                await Click(meshCb, "网格组显隐-关", 0.55);
                await Pace(0.4);
                await Click(meshCb, "网格组显隐-开", 0.55);
            }
            else L("WARN: 未找到网格组可见性勾选，跳过快闪");
            await Pace(0.6);

            // 2) 边界页 · 约束
            await Cap("边界 → 约束：目标类型 / 选边 / 适用 / 确定", 1.6);
            await ClickTab("Tab.Boundary");
            await Pace(0.5);
            var cBefore = vm.Constraints.Count;
            await ClickBtn(main, "Rib.Bc.Constraint", 1.0);
            await Idle(350);
            var bw = main.Tool("boundary") as Window;
            if (bw != null && bw.IsVisible)
            {
                // 目标类型联动过滤器
                var kindCb = CB(bw, "BoundTargetKind")
                             ?? UiClick.FindVisualChildren<ComboBox>(bw).FirstOrDefault(c => c.IsVisible);
                if (kindCb != null)
                {
                    await Choose(kindCb, o =>
                    {
                        var s = o?.ToString() ?? "";
                        var tag = (o as FrameworkElement)?.Tag?.ToString() ?? "";
                        var val = (o as ComboBoxItem)?.Content?.ToString() ?? "";
                        return s.Contains("line", StringComparison.OrdinalIgnoreCase)
                               || tag.Contains("line", StringComparison.OrdinalIgnoreCase)
                               || val.Contains("线", StringComparison.Ordinal)
                               || val.Contains("边", StringComparison.Ordinal);
                    }, "目标类型=线/边");
                }
                else
                {
                    vm.BoundTargetKind = "line";
                    L("BoundTargetKind=line (VM fallback)");
                }
                await SelectFirstEdge(isLoad: false);
                await Pace(0.7);
                // 点一下「已选择」按钮区域让观众看见
                var selBtn = UiClick.FindButton(bw, "选择目标")
                             ?? UiClick.FindButton(bw, "已选择")
                             ?? UiClick.FindVisualChildren<Button>(bw).FirstOrDefault(b =>
                                 b.IsVisible && UiClick.ContentText(b.Content).Contains("已选择"));
                if (selBtn != null) await MoveTo(Center(selBtn));
                await Pace(0.5);
                await ApplyAndOk(bw, "约束");
                L($"约束: {cBefore} -> {vm.Constraints.Count}");
            }
            else L("FAIL: 约束窗口未打开");
            await Pace(0.6);

            // 3) 集中力
            await Cap("荷载 → 集中力：选边 / 适用 / 确定", 1.6);
            await ClickTab("Tab.Boundary");
            await Pace(0.35);
            var lBefore = vm.Loads.Count;
            await ClickBtn(main, "Rib.Ld.Force", 1.0);
            await Idle(350);
            var lw = main.Tool("load") as Window;
            if (lw != null && lw.IsVisible)
            {
                var kindCb = CB(lw, "LoadTargetKind")
                             ?? UiClick.FindVisualChildren<ComboBox>(lw).FirstOrDefault(c => c.IsVisible);
                if (kindCb != null)
                {
                    await Choose(kindCb, o =>
                    {
                        var s = o?.ToString() ?? "";
                        var tag = (o as FrameworkElement)?.Tag?.ToString() ?? "";
                        var val = (o as ComboBoxItem)?.Content?.ToString() ?? "";
                        return s.Contains("line", StringComparison.OrdinalIgnoreCase)
                               || tag.Contains("line", StringComparison.OrdinalIgnoreCase)
                               || val.Contains("线", StringComparison.Ordinal)
                               || val.Contains("边", StringComparison.Ordinal);
                    }, "荷载目标类型=线");
                }
                else { vm.LoadTargetKind = "line"; L("LoadTargetKind=line (VM)"); }
                await SelectFirstEdge(isLoad: true);
                await Pace(0.7);
                var selBtn = UiClick.FindVisualChildren<Button>(lw).FirstOrDefault(b =>
                    b.IsVisible && UiClick.ContentText(b.Content).Contains("已选择"));
                if (selBtn != null) await MoveTo(Center(selBtn));
                await Pace(0.45);
                await ApplyAndOk(lw, "集中力");
                L($"集中力: {lBefore} -> {vm.Loads.Count}");
            }
            else L("FAIL: 荷载窗口未打开");
            await Pace(0.6);

            // 4) 节点水头
            await Cap("渗流 → 节点水头：选边 / 适用 / 确定", 1.6);
            await ClickTab("Tab.Boundary");
            await Pace(0.35);
            var sBefore = vm.SeepageBcs.Count;
            await ClickBtn(main, "Rib.Bc.NodalHead", 1.0);
            await Idle(350);
            var nw = main.Tool("bound-nodal-head") as Window;
            if (nw != null && nw.IsVisible)
            {
                vm.BoundTargetKind = "line";
                await SelectFirstEdge(isLoad: false);
                await Pace(0.7);
                var selBtn = UiClick.FindVisualChildren<Button>(nw).FirstOrDefault(b =>
                    b.IsVisible && UiClick.ContentText(b.Content).Contains("已选择"));
                if (selBtn != null) await MoveTo(Center(selBtn));
                await Pace(0.45);
                await ApplyAndOk(nw, "节点水头");
                L($"节点水头: {sBefore} -> {vm.SeepageBcs.Count}");
            }
            else L("FAIL: 节点水头窗口未打开");
            await Pace(0.6);

            // 5) 分析树右键删一条（可选）
            await Cap("分析树：删除刚才新建的一项");
            try
            {
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                await Idle(250);
                await Pace(0.4);
                var added = vm.Constraints.FirstOrDefault(c => !beforeC.Contains(c.Id))
                            ?? (object?)vm.Loads.FirstOrDefault(l => !beforeL.Contains(l.Id))
                            ?? vm.SeepageBcs.FirstOrDefault(s => !beforeS.Contains(s.Id));
                TreeNodeViewModel? leaf = null;
                void Walk(IEnumerable<TreeNodeViewModel> nodes)
                {
                    foreach (var n in nodes)
                    {
                        if (leaf != null) return;
                        if (added != null && ReferenceEquals(n.Payload, added)) leaf = n;
                        else if (added is ConstraintModel cm && n.Payload is ConstraintModel c2 && c2.Id == cm.Id) leaf = n;
                        else if (added is LoadModel lm && n.Payload is LoadModel l2 && l2.Id == lm.Id) leaf = n;
                        else if (added is SeepageBcModel sm && n.Payload is SeepageBcModel s2 && s2.Id == sm.Id) leaf = n;
                        Walk(n.Children);
                    }
                }
                Walk(vm.TreeRoots);
                if (leaf != null && MainViewModel.CanDeleteFromTree(leaf))
                {
                    // 尽量把鼠标移到树区域再删，观众能看见分析树
                    var tv = UiClick.FindVisualChildren<TreeView>(main).FirstOrDefault(t => t.IsVisible);
                    if (tv != null) await MoveTo(Center(tv));
                    await Pace(0.5);
                    vm.DeleteFromTreeCommand.Execute(leaf);
                    await Idle(300);
                    L($"deleted tree node: {leaf.Title}");
                }
                else L("WARN: 未找到可删的新节点，跳过右键删除演示");
            }
            catch (Exception ex) { L("delete-step EX: " + ex.Message); }
            await Pace(0.5);

            // 6) 全图停留 2 秒
            await Cap("全图停留", 0.8);
            try { main.Activate(); } catch { }
            await Task.Delay(3500);
            L("hold 2s done");

            // 还原：删除本演示仍残留的新项（不 Save）
            await Cap("清理演示新增项（不保存工程）", 0.6);
            foreach (var c in vm.Constraints.Where(x => !beforeC.Contains(x.Id)).ToList())
                vm.Constraints.Remove(c);
            foreach (var l in vm.Loads.Where(x => !beforeL.Contains(x.Id)).ToList())
                vm.Loads.Remove(l);
            foreach (var s in vm.SeepageBcs.Where(x => !beforeS.Contains(x.Id)).ToList())
                vm.SeepageBcs.Remove(s);
            try { vm.ApplyEditsCommand.Execute(null); } catch { /* ignore */ }
            await Idle(200);
            L($"restored in-memory C={vm.Constraints.Count} L={vm.Loads.Count} S={vm.SeepageBcs.Count} (no SaveProject)");

            
            // 8) HardeningSoil 施工阶段求解（实机点「分析求解」→「求解」）
            await Cap("分析：施工阶段 HS 求解", 1.5);
            try
            {
                vm.StagedAnalysis = true;
                if (vm.Project != null) vm.Project.AnalysisMode = "staged";
                L($"StagedAnalysis={vm.StagedAnalysis}; stages={vm.Project?.Stages?.Count}");
                await ClickTab("Tab.Analysis");
                await Pace(0.5);
                await ClickBtn(main, "Rib.AnalysisWindow", 1.0);
                await Idle(400);
                Window? aw = null;
                foreach (Window w in System.Windows.Application.Current.Windows)
                {
                    if (w != null && w.IsVisible && w != main
                        && (w.Title.Contains("分析", StringComparison.Ordinal)
                            || w.GetType().Name.Contains("Analysis", StringComparison.OrdinalIgnoreCase)))
                    { aw = w; break; }
                }
                if (aw == null)
                    aw = main.Tool("analysis") as Window;
                if (aw != null && aw.IsVisible)
                {
                    L("analysis window open: " + aw.Title);
                    await Pace(0.6);
                    var solved = await ClickBtn(aw, "Rib.Solve", 0.8);
                    if (!solved)
                    {
                        L("ClickBtn Rib.Solve missed; calling SolveAsync directly");
                        await vm.SolveAsync();
                    }
                    else
                    {
                        // wait for solve to start then finish (Ribbon click is async)
                        var tStart = DateTime.UtcNow;
                        while (!vm.IsBusy && (DateTime.UtcNow - tStart).TotalSeconds < 15)
                            await Task.Delay(200);
                        var deadline = DateTime.UtcNow.AddMinutes(8);
                        while (vm.IsBusy && DateTime.UtcNow < deadline)
                            await Task.Delay(1000);
                        L($"after solve IsBusy={vm.IsBusy}; Status={vm.StatusText}");
                    }
                }
                else
                {
                    L("WARN: analysis window missing; SolveAsync fallback");
                    await vm.SolveAsync();
                }
                var projDir = Directory.Exists(path) ? path : (Path.GetDirectoryName(path) ?? path);
                var rj = Path.Combine(projDir, "results", "result.json");
                if (File.Exists(rj))
                {
                    L("result.json exists after solve");
                    try
                    {
                        var txt = File.ReadAllText(rj);
                        L("result.json bytes=" + txt.Length);
                        if (txt.Contains("hs-opensees-nd") || txt.Contains("staged"))
                            L("result solver/staged markers OK");
                    }
                    catch (Exception ex) { L("result peek EX: " + ex.Message); }
                }
                else L("WARN: result.json missing at " + rj);
                await Cap("施工阶段求解完成 · 查看结果", 1.5);
                await Task.Delay(2500);
            }
            catch (Exception ex) { L("HS-staged-solve EX: " + ex); }


await Cap("试机完成", 1.2);
            L("完成 JK01 试机演示");
            await Pace(0.8);
        }
        catch (Exception ex)
        {
            L("FATAL: " + ex);
        }
        finally
        {
            vm.AskConfirmDelete = prevAsk;
            try { cap.Close(); } catch { }
            File.WriteAllText(Path.Combine(outDir, "demo.log"), log.ToString(), Encoding.UTF8);
            L("log written");
        }
    }
}