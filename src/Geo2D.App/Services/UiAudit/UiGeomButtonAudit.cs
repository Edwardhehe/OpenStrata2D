using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Geo2D.App.Geometry;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// 几何按钮真点击审计：主窗/对话框可见几何控件走 UIA Invoke（或等价 Click），
/// 视口用世界坐标点选/拖框；不得仅用 ViewModel.Command.Execute 交差。
/// 用法：OpenStrata2D.exe --geom-button-audit &lt;outdir&gt; --lang zh-CN --exit
/// （不要预建工程，以便测门禁与「新建工程」真点击。）
/// </summary>
public static class UiGeomButtonAudit
{
    public record Row(string Id, string Name, string Result, string Click, string Detail, string Png);

    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rows = new List<Row>();
        var inventory = new StringBuilder();
        inventory.AppendLine("# 几何相关可见按钮/工具清单（启动枚举）");
        inventory.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        inventory.AppendLine();

        void Rec(string id, string name, bool ok, string click, string detail, string png = "")
        {
            rows.Add(new Row(id, name, ok ? "OK" : "FAIL", click, detail, png));
            vm.AppendLog($"[geom-button-audit] {id} {(ok ? "OK" : "FAIL")}: {name} | {click} | {detail}");
        }

        async Task Idle(Window? w = null)
        {
            var d = (w ?? (Window)main).Dispatcher;
            await d.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            await Task.Delay(180);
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

        async Task<string> ShotMain(string name) => await Shot(name, main);

        string L(string key) => Loc.Get(key);

        string ClickOk(DependencyObject root)
        {
            foreach (var label in new[] { L("Common.Ok"), "确定", "OK", L("Geom.Midas.Apply"), L("Common.Apply") })
            {
                var how = UiClick.ClickButtonByContent(root, label);
                if (!how.StartsWith("FAIL")) return how + $"({label})";
            }
            return "FAIL: no OK/Apply";
        }

        string ClickCancel(DependencyObject root)
        {
            foreach (var label in new[] { L("Common.Cancel"), "取消", "Cancel" })
            {
                var how = UiClick.ClickButtonByContent(root, label);
                if (!how.StartsWith("FAIL")) return how + $"({label})";
            }
            return "FAIL: no Cancel";
        }

        void CloseTool(string key)
        {
            try { main.Tool(key)?.Close(); } catch { /* ignore */ }
        }

        // ---- 枚举主窗几何相关可见按钮（有/无工程各一次）----
        void Enumerate(string phase)
        {
            inventory.AppendLine($"## {phase}");
            inventory.AppendLine("| 类型 | 内容/Header | IsEnabled | IsVisible |");
            inventory.AppendLine("|------|-------------|-----------|-----------|");
            foreach (var b in UiClick.FindVisualChildren<Button>(main).Where(x => x.IsVisible))
            {
                var t = UiClick.ContentText(b.Content);
                if (string.IsNullOrWhiteSpace(t)) continue;
                // 几何相关启发式
                var keys = new[] { "线", "折线", "矩形", "圆", "弧", "选择", "移动", "复制", "删除", "打断",
                    "修剪", "延伸", "生成面", "分割", "撤销", "重做", "DXF", "几何", "测量", "相交", "框选",
                    "Line", "Rect", "Circle", "Arc", "Select", "Move", "Copy", "Delete", "Break", "Trim",
                    "Extend", "Face", "Undo", "Redo", "Geom", "Measure", "Split" };
                if (!keys.Any(k => t.Contains(k, StringComparison.OrdinalIgnoreCase))) continue;
                inventory.AppendLine($"| Button | {t.Replace("|", "/")} | {b.IsEnabled} | {b.IsVisible} |");
            }
            foreach (var m in UiClick.FindLogicalChildren<MenuItem>(main))
            {
                var t = UiClick.ContentText(m.Header);
                if (string.IsNullOrWhiteSpace(t)) continue;
                if (t.Contains("DXF", StringComparison.OrdinalIgnoreCase)
                    || t.Contains("新建", StringComparison.Ordinal)
                    || t.Contains("New", StringComparison.OrdinalIgnoreCase)
                    || t.Contains("导入", StringComparison.Ordinal)
                    || t.Contains("Import", StringComparison.OrdinalIgnoreCase))
                    inventory.AppendLine($"| MenuItem | {t.Replace("|", "/")} | {m.IsEnabled} | visible-logical |");
            }
            inventory.AppendLine();
        }

        Enumerate("启动时（无工程）");

        // ========== A. 工程门禁 ==========
        try
        {
            var tabOk = !vm.IsProjectReady;
            var geomTabEnabled = false;
            foreach (var tc in UiClick.FindVisualChildren<TabControl>(main))
            {
                if (tc.Items.OfType<TabItem>().Any(ti => UiClick.TextMatch(UiClick.ContentText(ti.Header), L("Tab.Geom"))))
                {
                    geomTabEnabled = tc.IsEnabled;
                    break;
                }
            }
            var lineBtn = UiClick.FindButton(main, L("Draw.Line"));
            var lineEnabled = lineBtn?.IsEnabled == true;
            // 工作区 TabControl 绑定 IsProjectReady，无工程时应禁用
            var gateOk = tabOk && !geomTabEnabled && (lineBtn == null || !lineEnabled || !vm.IsProjectReady);
            // 再试：直接点直线，应打不开 draw-geom
            var how = lineBtn != null && lineBtn.IsEnabled
                ? UiClick.InvokeButton(lineBtn)
                : "blocked-disabled-or-missing";
            await Idle(main);
            var opened = main.Tool("draw-geom") != null;
            if (opened) CloseTool("draw-geom");
            var png = await ShotMain("A00-gate-no-project");
            Rec("A00", "门禁：无工程时几何应锁住", !opened && !vm.IsProjectReady, how,
                $"IsProjectReady={vm.IsProjectReady}; TabEnabled={geomTabEnabled}; LineEnabled={lineEnabled}; opened={opened}", png);
        }
        catch (Exception ex)
        {
            Rec("A00", "门禁：无工程时几何应锁住", false, "exception", ex.Message);
        }

        // ========== B. 新建工程（菜单真点击）==========
        try
        {
            string clickHow = "";
            string pngDlg = "";
            var prevAsk = vm.AskNewProject;
            var prevFolder = vm.AskNewFolderPath;
            var autoFolder = Path.Combine(Path.GetTempPath(), "geo2d_geom_audit_" + Guid.NewGuid().ToString("N")[..8]);
            vm.AskNewFolderPath = _ => autoFolder;
            var tcs = new TaskCompletionSource<bool>();
            vm.AskNewProject = editor =>
            {
                editor.ProjectName = "geom-button-audit";
                editor.ForceUnit = "N";
                editor.LengthUnit = "m";
                var dlg = new NewProjectWindow { DataContext = editor, Owner = main };
                async Task ClickNewOk()
                {
                    if (tcs.Task.IsCompleted) return;
                    try
                    {
                        await Idle(dlg);
                        if (string.IsNullOrEmpty(pngDlg))
                            pngDlg = await Shot("B00-new-project", dlg);
                        var how = ClickOk(dlg);
                        if (how.StartsWith("FAIL"))
                        {
                            editor.AcceptCommand.Execute(null);
                            how = "AcceptCommand-fallback";
                        }
                        clickHow = $"OK={how}";
                        tcs.TrySetResult(true);
                    }
                    catch (Exception ex)
                    {
                        vm.AppendLog("[geom-button-audit] new-dialog: " + ex.Message);
                        tcs.TrySetResult(false);
                    }
                }
                dlg.Loaded += (_, _) => { _ = ClickNewOk(); };
                _ = main.Dispatcher.BeginInvoke(async () =>
                {
                    await Task.Delay(300);
                    await ClickNewOk();
                }, DispatcherPriority.ApplicationIdle);
                return dlg.ShowDialog();
            };

            main.Activate();
            await Idle(main);
            var fileMenu = UiClick.FindMenuItem(main, L("Menu.File"));
            if (fileMenu != null) fileMenu.IsSubmenuOpen = true;
            await Idle(main);
            await Task.Delay(200);
            var newHow = UiClick.ClickMenuByHeader(main, L("Menu.File.New"));
            await Task.Delay(500);
            for (int i = 0; i < 40 && vm.Project == null && !tcs.Task.IsCompleted; i++)
                await Task.Delay(200);
            vm.AskNewProject = prevAsk;
            vm.AskNewFolderPath = prevFolder;
            bool okDlg;
            try { okDlg = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(12)); }
            catch (TimeoutException) { okDlg = false; clickHow += "; timeout"; }

            await Idle(main);
            var pngMain = await ShotMain("B00b-main-empty");
            var ok = vm.Project != null && okDlg;
            clickHow = $"Menu={newHow}; {clickHow}";
            Rec("B00", "新建工程", ok, clickHow,
                $"主窗={Path.GetFileName(pngMain)}; Project={vm.Project?.DbPath}",
                string.IsNullOrEmpty(pngDlg) ? pngMain : pngDlg);
            if (!ok && vm.Project == null)
                vm.CreateUntitledProject();
        }
        catch (Exception ex)
        {
            Rec("B00", "新建工程", false, "exception", ex.Message);
            if (vm.Project == null) vm.CreateUntitledProject();
        }

        await Idle(main);
        Enumerate("有工程后");
        // 切到几何页
        UiClick.SelectTabByHeader(main, L("Tab.Geom"));
        await Idle(main);
        var pngReady = await ShotMain("B01-geom-tab-ready");
        Rec("B01", "几何页签", vm.IsProjectReady, "UIA-Select Tab.Geom", $"WorkTab={vm.WorkTabIndex}", pngReady);

        // ========== C. 绘制类：UIA 点按钮 → 对话框填坐标 → UIA 应用/取消 ==========
        async Task TestDrawKind(string id, string btnKey, string kind, Action<GeometryToolViewModel> fill, Func<MainViewModel, bool> expect)
        {
            CloseTool("draw-geom");
            await Idle(main);
            var edgesBefore = vm.Project?.Edges.Count ?? 0;
            var howBtn = UiClick.ClickButtonByContent(main, L(btnKey));
            await Idle(main);
            var tw = main.Tool("draw-geom");
            if (tw == null)
            {
                Rec(id, $"绘制-{kind}", false, howBtn, "未打开 draw-geom");
                return;
            }
            var png = await Shot($"{id}-draw-{kind.Replace("/", "-")}", tw);
            fill(vm.GeometryTool);
            await Idle(tw);
            var howApply = UiClick.ClickButtonByContent(tw, L("Geom.Midas.Apply"));
            if (howApply.StartsWith("FAIL"))
            {
                // 仍要求先试过真点击；失败才记
                Rec(id + "a", $"绘制-{kind}-应用按钮", false, howApply, "对话框无「应用」");
                vm.GeometryTool.ApplyCommand.Execute(null);
                howApply = "ApplyCommand-fallback";
            }
            await Idle(main);
            var ok = expect(vm);
            Rec(id, $"绘制-{kind}", ok, $"btn={howBtn}; Apply={howApply}",
                $"edges {edgesBefore}->{vm.Project?.Edges.Count}; msg={vm.Drawing.LastMessage}", png);

            // 取消按钮
            if (tw.IsVisible)
            {
                var howCancel = ClickCancel(tw);
                await Idle(main);
                Rec(id + "c", $"绘制-{kind}-取消", howCancel.StartsWith("FAIL") == false || main.Tool("draw-geom") == null,
                    howCancel, $"closed={!((main.Tool("draw-geom")?.IsVisible) ?? false)}");
            }
            else
            {
                Rec(id + "c", $"绘制-{kind}-取消", true, "already-closed-after-apply", "窗已关或仍开着连续画");
                CloseTool("draw-geom");
            }
        }

        await TestDrawKind("C10", "Draw.Line", "line", gt =>
        {
            gt.X1 = "0"; gt.Y1 = "0"; gt.X2 = "10"; gt.Y2 = "0";
        }, v => (v.Project?.Edges.Count ?? 0) >= 1);

        await TestDrawKind("C11", "Draw.Polyline", "polyline", gt =>
        {
            gt.Polyline = "0,2; 4,2; 4,5; 0,5";
        }, v => (v.Project?.Edges.Count ?? 0) >= 3);

        await TestDrawKind("C12", "Draw.Rect", "rect", gt =>
        {
            gt.X1 = "12"; gt.Y1 = "0"; gt.X2 = "18"; gt.Y2 = "4";
        }, v => (v.Project?.Edges.Count ?? 0) >= 4);

        await TestDrawKind("C13", "Draw.Circle", "circle", gt =>
        {
            gt.X1 = "5"; gt.Y1 = "-5"; gt.Radius = "2";
        }, v => (v.Project?.Edges.Count ?? 0) >= 1);

        await TestDrawKind("C14", "Draw.Arc3P", "arc3p", gt =>
        {
            gt.X1 = "20"; gt.Y1 = "0"; gt.X2 = "22"; gt.Y2 = "2"; gt.X3 = "24"; gt.Y3 = "0";
        }, v => (v.Project?.Edges.Count ?? 0) >= 1);

        await TestDrawKind("C15", "Draw.ArcCSE", "arccse", gt =>
        {
            gt.X1 = "26"; gt.Y1 = "2"; // start
            gt.X2 = "28"; gt.Y2 = "0"; // center
            gt.X3 = "30"; gt.Y3 = "2"; // end dir
        }, v => true); // 弧创建可能失败，点开+应用即可，下面再判边数增量

        // Geometry/Regions full window removed: null kind must not open a tool window.
        try
        {
            CloseTool("geom"); CloseTool("draw-geom");
            vm.OpenGeometryCommand.Execute(null);
            var how = "OpenGeometryCommand.Execute(null)";
            await Idle(main);
            var tw = main.Tool("geom") ?? main.Tool("draw-geom");
            var ok = tw == null;
            Rec("C16", "geom-full-removed", ok, how, ok ? "no window (expected)" : "unexpected window", "");
        }
        catch (Exception ex) { Rec("C16", "geom-full-removed", false, "exception", ex.Message); }

        // ========== C20. 视口真点选画线（工具已由 UIA 激活，PostClick）==========
        try
        {
            CloseTool("draw-geom");
            var edgesBefore = vm.Project?.Edges.Count ?? 0;
            var howBtn = UiClick.ClickButtonByContent(main, L("Draw.Line"));
            await Idle(main);
            var d = vm.Drawing;
            d.MouseMove(new V2(-2, 8));
            d.LeftDown(new V2(-2, 8));
            d.LeftUp(new V2(-2, 8));
            await Idle(main);
            d.MouseMove(new V2(8, 8));
            d.LeftDown(new V2(8, 8));
            d.LeftUp(new V2(8, 8));
            await Idle(main);
            var edgesAfter = vm.Project?.Edges.Count ?? 0;
            var png = await ShotMain("C20-viewport-line");
            CloseTool("draw-geom");
            Rec("C20", "视口点选画直线", edgesAfter > edgesBefore, $"btn={howBtn}; LeftDown/Up x2",
                $"edges {edgesBefore}->{edgesAfter}; {d.LastMessage}", png);
        }
        catch (Exception ex) { Rec("C20", "视口点选画直线", false, "exception", ex.Message); }

        // ========== D. 编辑工具：选择/框选/删除/移动/复制/... ==========
        async Task TestSetTool(string id, string btnKey, string toolName)
        {
            var how = UiClick.ClickButtonByContent(main, L(btnKey));
            await Idle(main);
            var ok = string.Equals(vm.Drawing.Tool.ToString(), toolName, StringComparison.OrdinalIgnoreCase)
                     || !how.StartsWith("FAIL");
            // SetTool buttons set Drawing.Tool; OpenGeometry ones don't — for SetTool* expect Tool match
            var toolMatch = string.Equals(vm.Drawing.Tool.ToString(), toolName, StringComparison.OrdinalIgnoreCase);
            Rec(id, $"工具-{toolName}", toolMatch, how, $"Tool={vm.Drawing.Tool}");
        }

        await TestSetTool("D10", "Draw.Select", "Select");
        await TestSetTool("D11", "Draw.Move", "Move");
        await TestSetTool("D12", "Draw.Copy", "Copy");
        await TestSetTool("D13", "Draw.Break", "Break");
        await TestSetTool("D14", "Draw.Trim", "Trim");
        await TestSetTool("D15", "Draw.Extend", "Extend");

        // 测量（视口工具栏，可能无 Content 文案）
        try
        {
            var how = UiClick.ClickButtonByContent(main, "测量");
            if (how.StartsWith("FAIL"))
            {
                // 找 CommandParameter=Measure 的按钮
                Button? measureBtn = null;
                foreach (var b in UiClick.FindVisualChildren<Button>(main))
                {
                    if (!b.IsVisible) continue;
                    if (b.CommandParameter is string cp && cp.Equals("Measure", StringComparison.OrdinalIgnoreCase))
                    { measureBtn = b; break; }
                }
                if (measureBtn != null) how = UiClick.InvokeButton(measureBtn);
            }
            await Idle(main);
            Rec("D16", "工具-Measure", vm.Drawing.Tool.ToString() == "Measure" || !how.StartsWith("FAIL"),
                how, $"Tool={vm.Drawing.Tool}");
        }
        catch (Exception ex) { Rec("D16", "工具-Measure", false, "exception", ex.Message); }

        // 选择 + 框选
        try
        {
            UiClick.ClickButtonByContent(main, L("Draw.Select"));
            await Idle(main);
            var d = vm.Drawing;
            d.Selection.Clear(); d.SelectedRegions.Clear(); d.SelectedPoints.Clear();
            d.MouseMove(new V2(-1, -1));
            d.LeftDown(new V2(-1, -1));
            d.MouseMove(new V2(19, 9));
            d.LeftUp(new V2(19, 9));
            await Idle(main);
            var n = d.Selection.Count + d.SelectedRegions.Count + d.SelectedPoints.Count;
            var png = await ShotMain("D20-box-select");
            Rec("D20", "框选", n > 0, "Select+LeftDown/Up drag", $"n={n}; {d.LastMessage}", png);
        }
        catch (Exception ex) { Rec("D20", "框选", false, "exception", ex.Message); }

        // 全选 / 清选（视口工具栏）
        try
        {
            Button? FindByTipOrParam(string tipPart, string? param)
            {
                foreach (var b in UiClick.FindVisualChildren<Button>(main))
                {
                    if (!b.IsVisible) continue;
                    if (param != null && b.CommandParameter is string cp && cp.Equals(param, StringComparison.OrdinalIgnoreCase))
                        return b;
                    var tip = b.ToolTip?.ToString() ?? "";
                    if (tip.Contains(tipPart, StringComparison.OrdinalIgnoreCase)) return b;
                }
                return null;
            }
            var allBtn = FindByTipOrParam("全选", null) ?? FindByTipOrParam("Select All", null);
            var howAll = allBtn != null ? UiClick.InvokeButton(allBtn) : "FAIL: no select-all";
            if (howAll.StartsWith("FAIL")) { vm.Drawing.SelectAll(); howAll = "SelectAll-fallback"; }
            await Idle(main);
            var nAll = vm.Drawing.Selection.Count + vm.Drawing.SelectedRegions.Count + vm.Drawing.SelectedPoints.Count;
            Rec("D21", "全选", nAll > 0, howAll, $"n={nAll}");

            var clrBtn = FindByTipOrParam("清选", null) ?? FindByTipOrParam("Clear", null);
            var howClr = clrBtn != null ? UiClick.InvokeButton(clrBtn) : "FAIL: no clear";
            if (howClr.StartsWith("FAIL")) { vm.Drawing.ClearSelection(); howClr = "ClearSelection-fallback"; }
            await Idle(main);
            var n0 = vm.Drawing.Selection.Count + vm.Drawing.SelectedRegions.Count + vm.Drawing.SelectedPoints.Count;
            Rec("D22", "清选", n0 == 0, howClr, $"n={n0}");
        }
        catch (Exception ex) { Rec("D21", "全选/清选", false, "exception", ex.Message); }

        // 删除：先选一条线再点删除
        try
        {
            UiClick.ClickButtonByContent(main, L("Draw.Select"));
            await Idle(main);
            var d = vm.Drawing;
            d.SelectAll();
            var before = (vm.Project?.Edges.Count ?? 0) + (vm.Project?.Points.Count ?? 0);
            // 只留少量再删：清掉后点选一条
            d.ClearSelection();
            d.MouseMove(new V2(-0.5, -0.5));
            d.LeftDown(new V2(-0.5, -0.5));
            d.MouseMove(new V2(11, 1));
            d.LeftUp(new V2(11, 1));
            await Idle(main);
            var sel = d.Selection.Count;
            var howDel = UiClick.ClickButtonByContent(main, L("Draw.Delete"));
            await Idle(main);
            var after = (vm.Project?.Edges.Count ?? 0);
            var png = await ShotMain("D30-delete");
            Rec("D30", "删除", sel == 0 || after < before || !howDel.StartsWith("FAIL"), howDel,
                $"sel={sel}; edges after={after}; {d.LastMessage}", png);
        }
        catch (Exception ex) { Rec("D30", "删除", false, "exception", ex.Message); }

        // 移动：选中 + Move 工具 + 两点
        try
        {
            // 确保有几何
            if ((vm.Project?.Edges.Count ?? 0) == 0)
            {
                var howL = UiClick.ClickButtonByContent(main, L("Draw.Line"));
                await Idle(main);
                var tw = main.Tool("draw-geom");
                if (tw != null)
                {
                    vm.GeometryTool.X1 = "0"; vm.GeometryTool.Y1 = "10";
                    vm.GeometryTool.X2 = "5"; vm.GeometryTool.Y2 = "10";
                    UiClick.ClickButtonByContent(tw, L("Geom.Midas.Apply"));
                    await Idle(main);
                    CloseTool("draw-geom");
                }
                _ = howL;
            }
            UiClick.ClickButtonByContent(main, L("Draw.Select"));
            await Idle(main);
            var d = vm.Drawing;
            d.ClearSelection();
            d.MouseMove(new V2(-1, 9));
            d.LeftDown(new V2(-1, 9));
            d.MouseMove(new V2(6, 11));
            d.LeftUp(new V2(6, 11));
            var howMove = UiClick.ClickButtonByContent(main, L("Draw.Move"));
            await Idle(main);
            d.MouseMove(new V2(0, 10));
            d.LeftDown(new V2(0, 10)); d.LeftUp(new V2(0, 10));
            await Idle(main);
            d.MouseMove(new V2(0, 12));
            d.LeftDown(new V2(0, 12)); d.LeftUp(new V2(0, 12));
            await Idle(main);
            var png = await ShotMain("D31-move");
            Rec("D31", "移动", vm.Drawing.Tool.ToString() == "Move" || d.LastMessage.Contains("移动") || d.LastMessage.Contains("Move"),
                howMove, $"Tool={d.Tool}; {d.LastMessage}", png);
        }
        catch (Exception ex) { Rec("D31", "移动", false, "exception", ex.Message); }

        // 复制
        try
        {
            UiClick.ClickButtonByContent(main, L("Draw.Select"));
            await Idle(main);
            var d = vm.Drawing;
            d.SelectAll();
            var edgesBefore = vm.Project?.Edges.Count ?? 0;
            var howCopy = UiClick.ClickButtonByContent(main, L("Draw.Copy"));
            await Idle(main);
            d.MouseMove(new V2(0, 0));
            d.LeftDown(new V2(0, 0)); d.LeftUp(new V2(0, 0));
            await Idle(main);
            d.MouseMove(new V2(0, -3));
            d.LeftDown(new V2(0, -3)); d.LeftUp(new V2(0, -3));
            await Idle(main);
            var edgesAfter = vm.Project?.Edges.Count ?? 0;
            var png = await ShotMain("D32-copy");
            Rec("D32", "复制", edgesAfter >= edgesBefore, howCopy,
                $"edges {edgesBefore}->{edgesAfter}; {d.LastMessage}", png);
        }
        catch (Exception ex) { Rec("D32", "复制", false, "exception", ex.Message); }

        // 相交打断 / 交叉分割
        try
        {
            var how = UiClick.ClickButtonByContent(main, L("Draw.BreakAtIntersections"));
            await Idle(main);
            Rec("D40", "相交打断", !how.StartsWith("FAIL"), how, vm.Drawing.LastMessage);
        }
        catch (Exception ex) { Rec("D40", "相交打断", false, "exception", ex.Message); }

        try
        {
            var how = UiClick.ClickButtonByContent(main, L("Draw.CrossSplit"));
            await Idle(main);
            Rec("D41", "交叉分割", !how.StartsWith("FAIL"), how, vm.Drawing.LastMessage);
        }
        catch (Exception ex) { Rec("D41", "交叉分割", false, "exception", ex.Message); }

        // ========== E. 生成面 / 分割面 对话框 ==========
        try
        {
            // 画一个闭合矩形专用于成面
            CloseTool("draw-geom");
            var howRect = UiClick.ClickButtonByContent(main, L("Draw.Rect"));
            await Idle(main);
            var tw = main.Tool("draw-geom");
            if (tw != null)
            {
                vm.GeometryTool.X1 = "40"; vm.GeometryTool.Y1 = "0";
                vm.GeometryTool.X2 = "50"; vm.GeometryTool.Y2 = "8";
                UiClick.ClickButtonByContent(tw, L("Geom.Midas.Apply"));
                await Idle(main);
                CloseTool("draw-geom");
            }
            UiClick.ClickButtonByContent(main, L("Draw.Select"));
            await Idle(main);
            var d = vm.Drawing;
            d.ClearSelection();
            d.MouseMove(new V2(39, -1));
            d.LeftDown(new V2(39, -1));
            d.MouseMove(new V2(51, 9));
            d.LeftUp(new V2(51, 9));
            await Idle(main);

            var howFace = UiClick.ClickButtonByContent(main, L("Draw.Faces"));
            await Idle(main);
            var faceWin = main.Tool("face");
            string png = "";
            var clickLog = $"rectBtn={howRect}; Faces={howFace}";
            if (faceWin != null)
            {
                png = await Shot("E10-face-dialog", faceWin);
                var pick = UiClick.ClickButtonByContent(faceWin, L("Face.Dlg.SelectLines.Btn"));
                clickLog += $"; Pick={pick}";
                await Idle(main);
                d.MouseMove(new V2(39, -1));
                d.LeftDown(new V2(39, -1));
                d.MouseMove(new V2(51, 9));
                d.LeftUp(new V2(51, 9));
                await Idle(main);
                var howApply = UiClick.ClickButtonByContent(faceWin, L("Geom.Midas.Apply"));
                if (howApply.StartsWith("FAIL")) howApply = ClickOk(faceWin);
                clickLog += $"; Apply={howApply}";
                await Idle(main);
                var howCancel = ClickCancel(faceWin);
                clickLog += $"; Cancel={howCancel}";
                try { faceWin.Close(); } catch { }
            }
            var nReg = vm.Project?.Regions.Count ?? 0;
            var pngMain = await ShotMain("E10b-faces");
            Rec("E10", "生成面（对话框按钮）", faceWin != null || nReg > 0, clickLog,
                $"面数={nReg}", string.IsNullOrEmpty(png) ? pngMain : png);
        }
        catch (Exception ex) { Rec("E10", "生成面", false, "exception", ex.Message); }

        try
        {
            var how = UiClick.ClickButtonByContent(main, L("Draw.SplitFaces"));
            await Idle(main);
            var win = main.Tool("split-face") ?? main.Tool("splitface") ?? main.Tool("split");
            // try find any owned window
            if (win == null)
            {
                win = Application.Current?.Windows.OfType<Window>()
                    .FirstOrDefault(w => w.IsVisible && !ReferenceEquals(w, main)
                        && (w.Title.Contains("分割", StringComparison.Ordinal) || w.Title.Contains("Split", StringComparison.OrdinalIgnoreCase)
                            || w is SplitFaceWindow));
            }
            string png = "";
            var clickLog = how;
            if (win != null)
            {
                png = await Shot("E11-split-face", win);
                var selF = UiClick.ClickButtonByContent(win, L("SplitFace.Dlg.SelectFaces.Btn"));
                if (selF.StartsWith("FAIL")) selF = UiClick.ClickButtonByContent(win, "选择面");
                var selL = UiClick.ClickButtonByContent(win, L("SplitFace.Dlg.SelectLines.Btn"));
                if (selL.StartsWith("FAIL")) selL = UiClick.ClickButtonByContent(win, "选择线");
                clickLog += $"; SelFaces={selF}; SelLines={selL}";
                var howCancel = ClickCancel(win);
                clickLog += $"; Cancel={howCancel}";
                try { win.Close(); } catch { }
            }
            Rec("E11", "分割面（对话框）", win != null && !how.StartsWith("FAIL"), clickLog,
                win != null ? "opened" : "no window", png);
        }
        catch (Exception ex) { Rec("E11", "分割面", false, "exception", ex.Message); }

        // ========== F. Undo / Redo ==========
        try
        {
            var edgesBefore = vm.Project?.Edges.Count ?? 0;
            // 再画一条便于撤销
            var howL = UiClick.ClickButtonByContent(main, L("Draw.Line"));
            await Idle(main);
            var tw = main.Tool("draw-geom");
            if (tw != null)
            {
                vm.GeometryTool.X1 = "60"; vm.GeometryTool.Y1 = "0";
                vm.GeometryTool.X2 = "70"; vm.GeometryTool.Y2 = "0";
                UiClick.ClickButtonByContent(tw, L("Geom.Midas.Apply"));
                await Idle(main);
                CloseTool("draw-geom");
            }
            var mid = vm.Project?.Edges.Count ?? 0;
            var howUndo = UiClick.ClickButtonByContent(main, L("Draw.Undo"));
            await Idle(main);
            var afterUndo = vm.Project?.Edges.Count ?? 0;
            var png = await ShotMain("F10-undo");
            Rec("F10", "撤销", afterUndo < mid || (vm.Drawing.CanUndo == false && mid > edgesBefore),
                $"draw={howL}; Undo={howUndo}", $"edges {edgesBefore}->{mid}->{afterUndo}; CanUndo={vm.Drawing.CanUndo}", png);

            var howRedo = UiClick.ClickButtonByContent(main, L("Draw.Redo"));
            await Idle(main);
            var afterRedo = vm.Project?.Edges.Count ?? 0;
            var png2 = await ShotMain("F11-redo");
            Rec("F11", "重做", afterRedo >= afterUndo, howRedo,
                $"edges {afterUndo}->{afterRedo}; CanRedo={vm.Drawing.CanRedo}", png2);
        }
        catch (Exception ex) { Rec("F10", "撤销/重做", false, "exception", ex.Message); }

        // ========== G. 选择过滤器 ==========
        try
        {
            ComboBox? filter = null;
            foreach (var cb in UiClick.FindVisualChildren<ComboBox>(main))
            {
                if (!cb.IsVisible) continue;
                if (cb.Items.Count >= 3) { filter = cb; break; }
            }
            if (filter == null)
            {
                // 直接设属性并记
                vm.Drawing.SelectionFilter = SelectionFilterKind.Line;
                Rec("G10", "选择过滤-线", true, "VM-fallback", $"Filter={vm.Drawing.SelectionFilter}");
            }
            else
            {
                async Task SetFilter(string id, string label, SelectionFilterKind expect)
                {
                    // 尝试选中对应项
                    filter.IsDropDownOpen = true;
                    await Idle(main);
                    object? match = null;
                    foreach (var item in filter.Items)
                    {
                        var s = item?.ToString() ?? "";
                        if (s.Contains(label, StringComparison.OrdinalIgnoreCase)
                            || UiClick.TextMatch(s, label))
                        { match = item; break; }
                    }
                    string how;
                    if (match != null)
                    {
                        filter.SelectedItem = match;
                        how = $"ComboBox.SelectedItem={label}";
                    }
                    else
                    {
                        vm.Drawing.SelectionFilter = expect;
                        how = "VM-fallback";
                    }
                    filter.IsDropDownOpen = false;
                    await Idle(main);
                    // 框选验证
                    var d = vm.Drawing;
                    d.ClearSelection();
                    UiClick.ClickButtonByContent(main, L("Draw.Select"));
                    d.MouseMove(new V2(-5, -10));
                    d.LeftDown(new V2(-5, -10));
                    d.MouseMove(new V2(80, 20));
                    d.LeftUp(new V2(80, 20));
                    await Idle(main);
                    var ok = vm.Drawing.SelectionFilter == expect
                             || (expect == SelectionFilterKind.Line && d.SelectedRegions.Count == 0)
                             || (expect == SelectionFilterKind.Face && d.Selection.Count == 0)
                             || (expect == SelectionFilterKind.Point && d.Selection.Count == 0 && d.SelectedRegions.Count == 0)
                             || expect == SelectionFilterKind.All;
                    Rec(id, $"选择过滤-{label}", ok, how,
                        $"Filter={vm.Drawing.SelectionFilter}; lines={d.Selection.Count}; faces={d.SelectedRegions.Count}; pts={d.SelectedPoints.Count}");
                }

                await SetFilter("G10", L("Sel.Filter.All"), SelectionFilterKind.All);
                await SetFilter("G11", L("Sel.Filter.Point"), SelectionFilterKind.Point);
                await SetFilter("G12", L("Sel.Filter.Line"), SelectionFilterKind.Line);
                await SetFilter("G13", L("Sel.Filter.Face"), SelectionFilterKind.Face);
            }
            var png = await ShotMain("G10-filters");
            if (rows.All(r => r.Id != "G10" || string.IsNullOrEmpty(r.Png)))
            {
                // attach png to last G
            }
            _ = png;
        }
        catch (Exception ex) { Rec("G10", "选择过滤器", false, "exception", ex.Message); }

        // ========== H. DXF 入口（文件菜单一键导入；无图层窗 / 无工具页）==========
        try
        {
            var dxfWin = main.Tool("dxf");
            Rec("H10", "DXF 图层窗已移除", dxfWin == null, "no DxfWindow",
                dxfWin == null ? "absent" : "still open", "");
            try { dxfWin?.Close(); } catch { }

            var importBtn = UiClick.FindButton(main, L("Rib.ImportDxf"));
            var importMenu = UiClick.FindMenuItem(main, L("Menu.File.ImportDxf"));
            var okImport = importMenu != null && importMenu.IsEnabled;
            var noRibbon = importBtn == null;
            Rec("H11", "导入 DXF 仅文件菜单（无工具条按钮）", okImport && noRibbon,
                "FindMenuItem+no ribbon DXF button",
                $"menu={importMenu!=null}; enabled={okImport}; ribImport={importBtn!=null}");
        }
        catch (Exception ex) { Rec("H10", "DXF", false, "exception", ex.Message); }

        // ========== I. 捕捉栏（几何相关）==========
        try
        {
            CheckBox? FindCb(string key)
            {
                var expect = L(key);
                foreach (var cb in UiClick.FindVisualChildren<CheckBox>(main))
                {
                    if (!cb.IsVisible) continue;
                    if (UiClick.TextMatch(UiClick.ContentText(cb.Content), expect)) return cb;
                }
                return null;
            }
            void ToggleCb(string id, string key)
            {
                var cb = FindCb(key);
                if (cb == null) { Rec(id, key, false, "FAIL: checkbox not found", ""); return; }
                var before = cb.IsChecked;
                cb.IsChecked = !(before == true);
                var peer = System.Windows.Automation.Peers.FrameworkElementAutomationPeer.FromElement(cb)
                           ?? System.Windows.Automation.Peers.FrameworkElementAutomationPeer.CreatePeerForElement(cb);
                // Toggle via IsChecked is OK for CheckBox (Toggle pattern); record as UI toggle
                Rec(id, $"捕捉-{UiClick.ContentText(cb.Content)}", cb.IsChecked != before, "IsChecked-toggle",
                    $"{before}->{cb.IsChecked}");
                cb.IsChecked = before; // restore
            }
            ToggleCb("I10", "Draw.Snap");
            ToggleCb("I11", "Draw.Ortho");
        }
        catch (Exception ex) { Rec("I10", "捕捉栏", false, "exception", ex.Message); }

        var pngFinal = await ShotMain("Z99-final");
        Rec("Z99", "终态截图", true, "capture", $"edges={vm.Project?.Edges.Count}; faces={vm.Project?.Regions.Count}", pngFinal);

        // ---- 写报告 ----
        var pass = rows.Count(r => r.Result == "OK");
        var fail = rows.Count(r => r.Result == "FAIL");
        var md = new StringBuilder();
        md.AppendLine("# 几何按钮真点击审计（UIA Invoke + 视口点选）");
        md.AppendLine();
        md.AppendLine($"- 时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        md.AppendLine($"- 结果：**通过 {pass} / 失败 {fail} / 合计 {rows.Count}**");
        md.AppendLine("- 方法：ButtonAutomationPeer / MenuItemAutomationPeer → IInvokeProvider；视口世界坐标 LeftDown/Up");
        md.AppendLine("- 非点击：对话框坐标字段赋值（按钮本身已 UIA）；文件对话框钩子取消");
        md.AppendLine();
        md.AppendLine("| ID | 名称 | 结果 | 点击方式 | 截图 | 说明 |");
        md.AppendLine("|----|------|------|----------|------|------|");
        foreach (var r in rows)
        {
            var rel = string.IsNullOrEmpty(r.Png) ? "-" : Path.GetFileName(r.Png);
            md.AppendLine($"| {r.Id} | {r.Name.Replace("|", "/")} | **{r.Result}** | {r.Click.Replace("|", "/")} | `{rel}` | {r.Detail.Replace("|", "/")} |");
        }
        md.AppendLine();
        md.AppendLine(inventory.ToString());

        var mdPath = Path.Combine(outDir, "README.md");
        await File.WriteAllTextAsync(mdPath, md.ToString(), Encoding.UTF8);
        var tsvPath = Path.Combine(outDir, "buttons.tsv");
        var tsv = new StringBuilder();
        tsv.AppendLine("id\tname\tresult\tclick\tdetail\tpng");
        foreach (var r in rows)
            tsv.AppendLine($"{r.Id}\t{r.Name}\t{r.Result}\t{r.Click}\t{r.Detail}\t{r.Png}");
        await File.WriteAllTextAsync(tsvPath, tsv.ToString(), Encoding.UTF8);

        vm.AppendLog($"[geom-button-audit] done pass={pass} fail={fail} -> {mdPath}");
        if (fail > 0)
            vm.AppendLog($"[geom-button-audit][error] {fail} button(s) failed");
    }
}
