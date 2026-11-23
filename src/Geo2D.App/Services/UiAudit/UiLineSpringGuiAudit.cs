using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// 六个边界小窗实机点击审计。不最大化、不移动系统光标，也不关掉用户已打开的程序。
/// 用法：OpenStrata2D.exe --line-spring-gui-audit &lt;outdir&gt; --lang zh-CN --exit
/// </summary>
public static class UiLineSpringGuiAudit
{
    const double KhUi = 2000;
    const double KvUi = 8000;
    const double Thickness = 2;

    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        report.AppendLine("# 六个边界小窗实机点击审计");
        report.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        report.AppendLine("# 方法：UIA Invoke / 视口世界坐标 LeftDown（不移动系统光标、不最大化、不关闭其它已打开的程序）");
        report.AppendLine();
        report.AppendLine("| 步骤 | 结果 | 截图 | 点击 | 说明 |");
        report.AppendLine("|------|------|------|------|------|");

        var logPath = Path.Combine(outDir, "audit.log");
        void L(string s)
        {
            var line = $"{DateTime.Now:HH:mm:ss} {s}";
            try { File.AppendAllText(logPath, line + "\n", Encoding.UTF8); } catch { /* 日志失败不中断点击 */ }
            try { vm.AppendLog("[line-spring-gui-audit] " + s); } catch { /* */ }
        }

        void Row(string id, string title, bool ok, string png, string click, string detail)
        {
            var rel = string.IsNullOrEmpty(png) ? "-" : Path.GetFileName(png);
            report.AppendLine($"| {id} {title} | {(ok ? "成功" : "失败")} | `{rel}` | {click.Replace("|", "/")} | {detail.Replace("|", "/").Replace("\r", " ").Replace("\n", " ")} |");
            L($"{id} {(ok ? "OK" : "FAIL")}: {title} — {detail}");
            if (!ok)
            {
                try { vm.AppendLog($"[line-spring-gui-audit][error] {id}: {detail}"); } catch { /* */ }
            }
        }

        async Task Idle(Window? w = null)
        {
            var d = (w ?? (Window)main).Dispatcher;
            await d.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            await Task.Delay(80);
            await d.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        }

        async Task<string> Shot(string name, Window w)
        {
            try { w.UpdateLayout(); } catch { /* 窗口可能正在关闭 */ }
            var png = Path.Combine(outDir, name + ".png");
            try { await WindowCapture.SaveAsync(w, png); }
            catch (Exception ex)
            {
                L("shot " + name + " " + ex.Message);
                return "";
            }
            return png;
        }

        string LocText(string key) => Loc.Get(key);
        vm.ShowWindow = n => main.ShowTool(n);

        try
        {
            var wa = SystemParameters.WorkArea;
            main.WindowState = WindowState.Normal;
            main.Width = Math.Min(1100, Math.Max(860, wa.Width * 0.58));
            main.Height = Math.Min(760, Math.Max(640, wa.Height * 0.72));
            main.Left = Math.Max(wa.Left, wa.Right - main.Width - 16);
            main.Top = wa.Top + 24;
        }
        catch (Exception ex) { L("place-window " + ex.Message); }

        var os = FindUp("artifacts", "solvers", "OpenSees.exe");
        if (os != null)
        {
            Environment.SetEnvironmentVariable("GEO2D_OPENSEES_EXE", os);
            L("OpenSees=" + os);
        }
        else L("OpenSees 未在仓库 artifacts/solvers 找到");

        var projDir = Path.Combine(outDir, "proj");
        try
        {
            if (Directory.Exists(projDir)) Directory.Delete(projDir, true);
        }
        catch (Exception ex) { L("clean proj " + ex.Message); projDir = Path.Combine(outDir, "proj_" + DateTime.Now.ToString("HHmmss", CultureInfo.InvariantCulture)); }

        long bottomId = 0, sideId = 0;
        string expectTarget = "";
        try
        {
            vm.CreateEmptyProject(projDir);
            var p = vm.Project ?? throw new InvalidOperationException("空工程未建立");
            SetMeta(p, "thickness", Thickness.ToString(CultureInfo.InvariantCulture));
            p.AnalysisMode = "static";
            var lines = new LineEditService();
            lines.AddCurves(p, Geom.Rect(new V2(0, 0), new V2(8, 4)));
            new FaceService(lines).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
            p.Materials.Add(new MaterialModel
            {
                Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800
            });
            foreach (var r in p.Regions) r.MaterialId = 1;
            p.Loads.Add(new LoadModel
            {
                Id = 1, Name = "gravity", Type = "gravity", Gx = 0, Gy = -9.81, Target = "*", CaseId = 1
            });
            if (p.MeshSettings.Count == 0) p.MeshSettings.Add(new MeshSettingsModel { Id = 1, Lc = 2, ElementType = "quad" });
            p.MeshSettings[0].Lc = 2;
            p.MeshSettings[0].ElementType = "quad";
            p.MeshSettings[0].Nx = null;
            p.MeshSettings[0].Ny = null;
            Mirror(vm.Materials, p.Materials);
            Mirror(vm.Regions, p.Regions);
            Mirror(vm.Loads, p.Loads);
            vm.ApplyEditsCommand.Execute(null);
            await Idle(main);

            bottomId = BottomOrSide(p, horizontal: true, at: 0);
            sideId = BottomOrSide(p, horizontal: false, at: 0);
            expectTarget = FormatEdges(bottomId, sideId);
            var png = await Shot("A00-model", main);
            Row("A00", "矩形土体+弹性材料+厚度", p.Regions.Count == 1 && p.Materials.Count >= 1 && bottomId > 0 && sideId > 0,
                png, "CreateEmpty+Rect+Face",
                $"edges={p.Edges.Count}; regions={p.Regions.Count}; mat={p.Materials.FirstOrDefault()?.Type}; t={TclMech.ReadThickness(p)}; bottom=E{bottomId}; side=E{sideId}");
        }
        catch (Exception ex)
        {
            Row("A00", "准备工程", false, "", "exception", ex.Message);
            Finish(outDir, report, vm);
            return;
        }

        try
        {
            var how = await ClickMenu(main, "Menu.Analysis", "Menu.Analysis.Mesh");
            await Idle(main);
            if (!how.StartsWith("FAIL", StringComparison.Ordinal))
                await WaitNotBusy(vm, 180);
            else
            {
                L("菜单剖分未点到，改走 MeshAsync");
                await vm.MeshAsync();
                how += "+MeshAsync";
            }
            if (vm.IsBusy) await WaitNotBusy(vm, 180);
            var nodes = vm.Project == null ? 0 : SafeMesh(vm.Project).Nodes.Count;
            var segs = vm.Project == null ? 0 : SafeMesh(vm.Project).EdgeSegs.Count;
            var err = vm.Log.Contains("[error]", StringComparison.Ordinal);
            var png = await Shot("A01-mesh", main);
            Row("A01", "剖分", nodes > 0 && segs > 0 && !err, png, how,
                $"nodes={nodes}; edgeSegs={segs}; HasValidFeMesh={vm.HasValidFeMesh}; busy={vm.IsBusy}");
            if (nodes == 0 || segs == 0)
            {
                Finish(outDir, report, vm);
                return;
            }
        }
        catch (Exception ex)
        {
            Row("A01", "剖分", false, "", "exception", ex.ToString());
            Finish(outDir, report, vm);
            return;
        }

        Window? page = null;
        var entries = new (string Id, string Mode, Type Win, string Title)[]
        {
            ("constraint", "constraint", typeof(BoundaryWindow), "约束"),
            ("disp", "disp", typeof(DisplacementWindow), "强制位移"),
            ("spring", "spring", typeof(NodeSpringWindow), "节点弹簧"),
            ("line_spring", "line_spring", typeof(LineSpringWindow), "线弹性边界"),
            ("nodal_head", "nodal_head", typeof(NodalHeadWindow), "节点水头"),
            ("seepage_face", "seepage_face", typeof(SeepageFaceWindow), "渗流面"),
        };
        try
        {
            var tabHow = UiClick.SelectTabByHeader(main, LocText("Tab.Boundary"));
            await Idle(main);
            var work = WorkTab(main);
            var buttons = work == null
                ? new List<Button>()
                : UiClick.FindVisualChildren<Button>(work).Where(b => b.IsVisible).ToList();
            var names = buttons.Select(b => UiClick.ContentText(b.Content)).ToList();
            var want = entries.Select(e => LocText("Rib.Bc." + RibSuffix(e.Mode))).ToList();
            var missing = want.Where(w => !names.Contains(w, StringComparer.Ordinal)).ToList();
            var merged = names.Any(n => n.Contains("边界条件", StringComparison.Ordinal));
            var png = await Shot("B00-ribbon", main);
            var ok = !tabHow.StartsWith("FAIL", StringComparison.Ordinal) && missing.Count == 0 && !merged;
            Row("B00", "功能区按类型分成六个边界按钮", ok, png, tabHow,
                $"buttons=[{string.Join(", ", names)}]; missing=[{string.Join(",", missing)}]");
        }
        catch (Exception ex)
        {
            Row("B00", "功能区入口", false, "", "exception", ex.Message);
        }

        foreach (var entry in entries)
        {
            try
            {
                var label = LocText("Rib.Bc." + RibSuffix(entry.Mode));
                var how = UiClick.ClickButtonByContent(main, label);
                page = await WaitTool(main, MainViewModel.BoundToolKey(entry.Mode));
                var pos = "";
                var placed = page != null && NearTopLeft(main, page, out pos);
                var alone = page != null && OtherBoundWindows(page).Count == 0;
                var typed = page != null && entry.Win.IsInstanceOfType(page);
                var modeOk = ModeMatches(vm, entry.Mode);
                var png = page != null ? await Shot("B-" + entry.Id, page) : await Shot("B-" + entry.Id + "-miss", main);
                Row("B-" + entry.Id, "功能区打开" + entry.Title, typed && placed && alone && modeOk && !how.StartsWith("FAIL"),
                    png, how, $"type={page?.GetType().Name}; {pos}; alone={alone}; {modeOk}");
                if (page != null)
                {
                    UiClick.ClickButtonByContent(page, LocText("Common.Cancel"));
                    await Idle(main);
                    await Task.Delay(120);
                }
            }
            catch (Exception ex)
            {
                Row("B-" + entry.Id, "功能区打开" + entry.Title, false, "", "exception", ex.Message);
            }
        }

        foreach (var entry in entries)
        {
            try
            {
                var how = await ClickMenu(main, "Menu.Analysis", "Rib.Bc." + RibSuffix(entry.Mode));
                page = await WaitTool(main, MainViewModel.BoundToolKey(entry.Mode));
                var pos = "";
                var placed = page != null && NearTopLeft(main, page, out pos);
                var typed = page != null && entry.Win.IsInstanceOfType(page);
                var png = page != null ? await Shot("M-" + entry.Id, page) : await Shot("M-" + entry.Id + "-miss", main);
                Row("M-" + entry.Id, "菜单打开" + entry.Title, typed && placed && !how.StartsWith("FAIL"),
                    png, how, $"type={page?.GetType().Name}; title={page?.Title}; {pos}");
                if (page != null)
                {
                    UiClick.ClickButtonByContent(page, LocText("Common.Cancel"));
                    await Idle(main);
                    await Task.Delay(120);
                }
            }
            catch (Exception ex)
            {
                Row("M-" + entry.Id, "菜单打开" + entry.Title, false, "", "exception", ex.Message);
            }
        }

        try
        {
            var how = UiClick.ClickButtonByContent(main, LocText("Rib.Bc.LineSpring"));
            page = await WaitTool(main, MainViewModel.BoundToolKey("line_spring"));
            if (page == null || !page.IsVisible)
            {
                Row("C00", "线弹性窗口", false, "", how, "没有打开");
                Finish(outDir, report, vm);
                return;
            }
            await Idle(page);
            var kinds = vm.PageTargetKindChoices.Select(c => c.Id).ToList();
            var units = UiClick.FindVisualChildren<TextBlock>(page).Count(t => t.IsVisible && (t.Text ?? "").Contains("kN/m", StringComparison.Ordinal));
            var picker = vm.ShowConstraintTypePicker;
            var note = vm.ShowLineSpringNote;
            var typeCombo = UiClick.FindVisualChildren<ComboBox>(page).Any(c =>
                c.IsVisible && BindingPath(c, ComboBox.SelectedValueProperty).EndsWith("BoundConstraintType", StringComparison.Ordinal));
            var png = await Shot("C00-line-window", page);
            var leak = ShowsViewModelTypeName(page);
            var shown = ShownTargetKind(page);
            var nameOk = vm.SelectedConstraint?.Name == Loc.Get("Bound.LineSpring.DefaultName", vm.Constraints.Count + 1);
            var ok = page is LineSpringWindow
                     && kinds.Count == 1 && kinds[0] == "line"
                     && !picker && !typeCombo && note && units >= 2 && !leak
                     && shown == LocText("Bound.TargetKind.Line")
                     && nameOk
                     && string.Equals(vm.SelectedConstraint?.Type, "line_spring", StringComparison.Ordinal);
            Row("C00", "线弹性窗口、名称和目标类型「线」", ok, png, how,
                $"type={vm.SelectedConstraint?.Type}; name={vm.SelectedConstraint?.Name}; kinds=[{string.Join(",", kinds)}]; units={units}; picker={picker}; note={note}; shown={shown}; typeNameLeak={leak}");
        }
        catch (Exception ex)
        {
            Row("C00", "线弹性窗口", false, "", "exception", ex.Message);
            Finish(outDir, report, vm);
            return;
        }

        try
        {
            var khBox = FindBox(page!, "BoundLineKh");
            var kvBox = FindBox(page!, "BoundLineKv");
            var nameBox = FindBox(page!, "Name");
            if (khBox != null)
            {
                khBox.Focus();
                khBox.Text = KhUi.ToString(CultureInfo.InvariantCulture);
            }
            if (kvBox != null) kvBox.Focus();
            await Idle(page);
            if (kvBox != null) kvBox.Text = KvUi.ToString(CultureInfo.InvariantCulture);
            if (nameBox != null) nameBox.Focus();
            else if (khBox != null) khBox.Focus();
            else page!.Focus();
            await Idle(page);
            // 失焦绑定要等键盘焦点真正离开输入框。
            Keyboard.ClearFocus();
            await Idle(page);
            var khOk = vm.BoundLineKh == KhUi.ToString(CultureInfo.InvariantCulture) && vm.SelectedConstraint?.Kx == KhUi * 1000;
            var kvOk = vm.BoundLineKv == KvUi.ToString(CultureInfo.InvariantCulture) && vm.SelectedConstraint?.Ky == KvUi * 1000;
            var png = await Shot("C01-values", page!);
            Row("C01", "输入 kh/kv 并失焦写回", khOk && kvOk && khBox != null && kvBox != null, png,
                "TextBox.Focus+Text+LostFocus",
                $"khBox={khBox != null}; kvBox={kvBox != null}; ui={vm.BoundLineKh}/{vm.BoundLineKv}; si={vm.SelectedConstraint?.Kx}/{vm.SelectedConstraint?.Ky}");
        }
        catch (Exception ex)
        {
            Row("C01", "输入基床系数", false, "", "exception", ex.Message);
        }

        var picked = "";
        try
        {
            var how = UiClick.ClickButtonByContent(page!, LocText("Bound.SelectTarget"));
            await Idle(page);
            var filter = vm.Drawing.SelectionFilter;
            var p = vm.Project!;
            var curves = LineEditService.Curves(p);
            if (!curves.TryGetValue(bottomId, out var bottom) || !curves.TryGetValue(sideId, out var side))
                throw new InvalidOperationException("找不到底边或侧边中点");
            vm.Drawing.PixelSize = 0.02;
            WorldClick(vm, bottom.Mid, ctrl: false);
            await Idle(main);
            WorldClick(vm, side.Mid, ctrl: true);
            await Idle(page);
            vm.RefreshSelectTargetLabels();
            picked = vm.SelectedConstraint?.Target ?? "";
            var label = vm.BoundSelectTargetText;
            var ids = EdgeIds(picked);
            var png = await Shot("C02-picked", main);
            var ok = filter == SelectionFilterKind.Line
                     && ids.SetEquals(new[] { bottomId, sideId })
                     && (label.Contains("已选择", StringComparison.Ordinal) || label.Contains('2'));
            Row("C02", "选择目标后点底边再加选侧边", ok, png, how + "+LeftDown",
                $"filter={filter}; label={label}; target={picked}; expect={expectTarget}; msg={vm.Drawing.LastMessage}");
            await Shot("C02b-page", page!);
        }
        catch (Exception ex)
        {
            Row("C02", "点选底边和侧边", false, "", "exception", ex.Message);
        }

        var savedOk = false;
        try
        {
            var how = UiClick.ClickButtonByContent(page!, LocText("Bound.Apply"));
            await Idle(page);
            var still = page!.IsVisible;
            var row = vm.Project?.Constraints.LastOrDefault(c => c.Type == "line_spring" || (c.Target ?? "").Contains('E'));
            var ids = EdgeIds(row?.Target);
            savedOk = still && row != null
                      && string.Equals(row.Type, "line_spring", StringComparison.Ordinal)
                      && row.Kx == KhUi * 1000 && row.Ky == KvUi * 1000
                      && ids.SetEquals(new[] { bottomId, sideId });
            var png = await Shot("C04-apply", page);
            Row("C04", "适用写入且不关窗", savedOk, png, how,
                $"still={still}; type={row?.Type}; target={row?.Target}; kx={row?.Kx}; ky={row?.Ky}");
        }
        catch (Exception ex)
        {
            Row("C04", "适用", false, "", "exception", ex.Message);
        }

        try
        {
            var how = UiClick.ClickButtonByContent(page!, LocText("Common.Ok"));
            await Idle(main);
            await Task.Delay(200);
            var closed = page == null || !page.IsLoaded || !page.IsVisible;
            var png = await Shot("C05-ok", main);
            Row("C05", "确定关闭线弹性窗口", closed && !how.StartsWith("FAIL", StringComparison.Ordinal), png, how, $"closed={closed}");
        }
        catch (Exception ex)
        {
            Row("C05", "确定", false, "", "exception", ex.Message);
        }

        try
        {
            var how = UiClick.ClickButtonByContent(main, LocText("Rib.Bc.Spring"));
            var springWin = await WaitTool(main, MainViewModel.BoundToolKey("spring"));
            var row = vm.Project?.Constraints.LastOrDefault(c => c.Type == "line_spring");
            var ids = EdgeIds(row?.Target);
            var kept = row != null
                       && row.Kx == KhUi * 1000 && row.Ky == KvUi * 1000
                       && ids.SetEquals(new[] { bottomId, sideId });
            var draftOk = string.Equals(vm.SelectedConstraint?.Type, "spring", StringComparison.Ordinal)
                          && !string.Equals(vm.SelectedConstraint?.Type, "hinge", StringComparison.Ordinal);
            var pos = "";
            var placed = springWin != null && NearTopLeft(main, springWin, out pos);
            var png = springWin != null ? await Shot("C03-spring", springWin) : "";
            Row("C03", "另开节点弹簧不改已写入的线弹性", kept && draftOk && springWin is NodeSpringWindow && placed,
                png, how, $"draft={vm.SelectedConstraint?.Type}; name={vm.SelectedConstraint?.Name}; kept={kept}; target={row?.Target}; {pos}");
            if (springWin != null)
            {
                UiClick.ClickButtonByContent(springWin, LocText("Common.Cancel"));
                await Idle(main);
                await Task.Delay(120);
            }
        }
        catch (Exception ex)
        {
            Row("C03", "另开节点弹簧", false, "", "exception", ex.Message);
        }

        try
        {
            UiClick.SelectTabByHeader(main, LocText("SideTree.Analysis"));
            await Idle(main);
            var tree = UiClick.FindVisualChildren<TreeView>(main).FirstOrDefault(t => t.IsVisible);
            var item = tree == null ? null : FindTreeItem(tree, n => n.Payload is ConstraintModel c && c.Type == "line_spring");
            var title = item?.DataContext is TreeNodeViewModel node ? node.Title : "";
            var labelOk = title.Contains("线弹性", StringComparison.Ordinal)
                          && title.Contains(KhUi.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                          && title.Contains(KvUi.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                          && !title.Contains("铰接", StringComparison.Ordinal);
            if (item != null) item.IsSelected = true;
            await Idle(main);
            var props = string.Join("; ", vm.Properties.Select(x => x.Name + "=" + x.Value));
            var propOk = vm.Properties.Any(x => x.Name == "类型" || x.Name.Contains("Type", StringComparison.OrdinalIgnoreCase)
                                                ? (x.Value ?? "") == "line_spring" : false)
                         || vm.Properties.Any(x => (x.Value ?? "") == "line_spring");
            var khProp = vm.Properties.FirstOrDefault(x => (x.Name ?? "").Contains("kh", StringComparison.OrdinalIgnoreCase));
            var kvProp = vm.Properties.FirstOrDefault(x => (x.Name ?? "").Contains("kv", StringComparison.OrdinalIgnoreCase));
            propOk = propOk && khProp?.Value == KhUi.ToString(CultureInfo.InvariantCulture)
                            && kvProp?.Value == KvUi.ToString(CultureInfo.InvariantCulture);
            var labels = vm.Scene.Labels.Select(x => x.Text).Where(t => t.Contains("kh=", StringComparison.Ordinal)).ToList();
            var glyphOk = labels.Any(t => t.Contains("kh=" + KhUi.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                                       && t.Contains("kv=" + KvUi.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));
            var png = await Shot("D00-tree-props", main);
            Row("D00", "树、属性和视口标注", labelOk && propOk && glyphOk, png,
                item == null ? "FAIL: no tree item" : "TreeViewItem.IsSelected",
                $"title={title}; props={props}; labels=[{string.Join(" | ", labels)}]");

            if (item != null)
            {
                item.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
                {
                    RoutedEvent = Control.MouseDoubleClickEvent,
                    Source = item
                });
                await Idle(main);
                await Task.Delay(200);
                var again = await WaitTool(main, MainViewModel.BoundToolKey("line_spring"));
                var shownKind = again == null ? "" : ShownTargetKind(again);
                var leak = again != null && ShowsViewModelTypeName(again);
                var editOk = again is LineSpringWindow && again.IsVisible
                             && string.Equals(vm.BoundDialogMode, "line_spring", StringComparison.Ordinal)
                             && string.Equals(vm.SelectedConstraint?.Type, "line_spring", StringComparison.Ordinal)
                             && vm.BoundLineKh == KhUi.ToString(CultureInfo.InvariantCulture)
                             && vm.BoundLineKv == KvUi.ToString(CultureInfo.InvariantCulture)
                             && !vm.ShowConstraintTypePicker
                             && !leak
                             && shownKind == LocText("Bound.TargetKind.Line");
                var png2 = again != null ? await Shot("D01-edit", again) : "";
                Row("D01", "双击回到线弹性窗口", editOk, png2, "MouseDoubleClick",
                    $"mode={vm.BoundDialogMode}; type={vm.SelectedConstraint?.Type}; kh={vm.BoundLineKh}; kv={vm.BoundLineKv}; shown={shownKind}; leak={leak}; picker={vm.ShowConstraintTypePicker}");
                if (again != null)
                {
                    UiClick.ClickButtonByContent(again, LocText("Common.Cancel"));
                    await Idle(main);
                }
            }
            else Row("D01", "双击回到线弹性窗口", false, "", "no-item", "树上没有 line_spring");
        }
        catch (Exception ex)
        {
            Row("D00", "树和属性", false, "", "exception", ex.ToString());
        }

        if (!savedOk)
        {
            Row("E00", "求解核对", false, "", "skipped", "适用未写成预期的 line_spring，不再拿错误模型去对刚度");
            Finish(outDir, report, vm);
            return;
        }

        try
        {
            var how = await ClickMenu(main, "Menu.Analysis", "Menu.Analysis.Solve");
            await Idle(main);
            if (how.StartsWith("FAIL", StringComparison.Ordinal) || !vm.IsBusy)
            {
                L("菜单求解未启动，改走 SolveAsync");
                await vm.SolveAsync();
                how += "+SolveAsync";
            }
            else await WaitNotBusy(vm, 180);
            if (vm.IsBusy) await WaitNotBusy(vm, 180);

            var tclPath = Path.Combine(projDir, "results", "elastic_static.tcl");
            if (File.Exists(tclPath))
                File.Copy(tclPath, Path.Combine(outDir, "elastic_static.tcl"), true);
            var tcl = File.Exists(tclPath) ? File.ReadAllText(tclPath) : "";
            var detail = CheckTcl(vm.Project!, tcl, bottomId, sideId);
            var solved = vm.Log.Contains("exit=0", StringComparison.Ordinal) && !vm.Log.Contains("[error]", StringComparison.Ordinal);
            var png = await Shot("E00-solved", main);
            Row("E00", "OpenSees 自重与刚度", detail.Ok && solved && File.Exists(tclPath), png, how, detail.Text + $"; solvedLog={solved}");
        }
        catch (Exception ex)
        {
            Row("E00", "求解", false, "", "exception", ex.ToString());
        }

        Finish(outDir, report, vm);
    }

    /// <summary>把审计表和界面日志写到输出目录。</summary>
    static void Finish(string outDir, StringBuilder report, MainViewModel vm)
    {
        var path = Path.Combine(outDir, "report.md");
        File.WriteAllText(path, report.ToString(), Encoding.UTF8);
        try { File.WriteAllText(Path.Combine(outDir, "vm.log"), vm.Log ?? "", Encoding.UTF8); } catch { /* */ }
        try { vm.AppendLog("[line-spring-gui-audit] report → " + path); } catch { /* */ }
    }

    static async Task WaitNotBusy(MainViewModel vm, int seconds)
    {
        for (var i = 0; i < 30 && !vm.IsBusy; i++) await Task.Delay(100);
        for (var i = 0; i < seconds * 2 && vm.IsBusy; i++) await Task.Delay(500);
    }

    static async Task<string> ClickMenu(MainWindow main, string topKey, string itemKey)
    {
        var top = UiClick.FindMenuItem(main, Loc.Get(topKey));
        if (top == null) return "FAIL: menu " + topKey;
        top.IsSubmenuOpen = true;
        await main.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        await Task.Delay(120);
        var how = UiClick.ClickMenuByHeader(main, Loc.Get(itemKey));
        top.IsSubmenuOpen = false;
        return how;
    }

    /// <summary>功能区资源键后缀。</summary>
    static string RibSuffix(string mode) => mode switch
    {
        "constraint" => "Constraint",
        "disp" => "Disp",
        "spring" => "Spring",
        "line_spring" => "LineSpring",
        "nodal_head" => "NodalHead",
        "seepage_face" => "SeepageFace",
        _ => mode,
    };

    /// <summary>等到工具窗可见。</summary>
    static async Task<Window?> WaitTool(MainWindow main, string key)
    {
        Window? w = null;
        for (var i = 0; i < 25; i++)
        {
            w = main.Tool(key);
            if (w is { IsVisible: true }) return w;
            await Task.Delay(80);
        }
        return w;
    }

    /// <summary>是否落在主窗左上角的同一套偏移上。</summary>
    static bool NearTopLeft(Window main, Window w, out string detail)
    {
        var exL = main.Left + MainWindow.SideToolMargin;
        var exT = main.Top + MainWindow.SideToolTop;
        var dL = Math.Abs(w.Left - exL);
        var dT = Math.Abs(w.Top - exT);
        detail = $"L={w.Left:0.#} T={w.Top:0.#} expect={exL:0.#},{exT:0.#} startup={w.WindowStartupLocation}";
        return dL <= 4 && dT <= 4 && w.WindowStartupLocation == WindowStartupLocation.Manual;
    }

    /// <summary>除当前窗外，还有没有别的边界小窗开着。</summary>
    static List<string> OtherBoundWindows(Window current) =>
        Application.Current?.Windows.OfType<Window>()
            .Where(w => w.IsVisible && !ReferenceEquals(w, current)
                && w is BoundaryWindow or DisplacementWindow or NodeSpringWindow or LineSpringWindow or NodalHeadWindow or SeepageFaceWindow)
            .Select(w => w.GetType().Name)
            .ToList() ?? new();

    /// <summary>打开的草稿是不是这个入口自己的类型。</summary>
    static bool ModeMatches(MainViewModel vm, string mode) => mode switch
    {
        "constraint" => vm.SelectedConstraint?.Type is "hinge" or "fixed" or "no_rot",
        "disp" => vm.SelectedConstraint?.Type == "disp",
        "spring" => vm.SelectedConstraint?.Type == "spring",
        "line_spring" => vm.SelectedConstraint?.Type == "line_spring",
        "nodal_head" => vm.SelectedSeepageBc?.Kind == "nodal_head",
        "seepage_face" => vm.SelectedSeepageBc?.Kind == "seepage_face",
        _ => false,
    };

    static void WorldClick(MainViewModel vm, V2 w, bool ctrl)
    {
        vm.Drawing.MouseMove(w);
        vm.Drawing.LeftDown(w, ctrl);
        vm.Drawing.LeftUp(w, ctrl);
    }

    static TextBox? FindBox(DependencyObject root, string path) =>
        UiClick.FindVisualChildren<TextBox>(root).FirstOrDefault(t => t.IsVisible && BindingPath(t, TextBox.TextProperty) == path);

    static string BindingPath(DependencyObject el, DependencyProperty prop) =>
        BindingOperations.GetBinding(el, prop)?.Path?.Path ?? "";

    static TabControl? WorkTab(MainWindow main) =>
        UiClick.FindVisualChildren<TabControl>(main).FirstOrDefault(t =>
            UiClick.FindVisualChildren<TabItem>(t).Any(ti => UiClick.TextMatch(UiClick.ContentText(ti.Header), Loc.Get("Tab.Boundary"))));

    /// <summary>目标类型组合框当前画出来的文字。</summary>
    static string ShownTargetKind(DependencyObject root)
    {
        var box = UiClick.FindVisualChildren<ComboBox>(root).FirstOrDefault(c =>
            c.IsVisible && BindingPath(c, ComboBox.SelectedValueProperty).EndsWith("BoundTargetKind", StringComparison.Ordinal));
        if (box == null) return "";
        var text = UiClick.FindVisualChildren<TextBlock>(box)
            .Select(t => t.Text)
            .FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
        return text ?? "";
    }

    /// <summary>未套模板的 ContentControl 会把视图模型类型名画出来。</summary>
    static bool ShowsViewModelTypeName(DependencyObject root) =>
        UiClick.FindVisualChildren<TextBlock>(root).Any(t =>
            t.IsVisible && (t.Text ?? "").Contains("Geo2D.App.ViewModels", StringComparison.Ordinal));

    static HashSet<long> EdgeIds(string? target)
    {
        var set = new HashSet<long>();
        if (string.IsNullOrWhiteSpace(target)) return set;
        foreach (var part in target.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var s = part.Trim();
            if (s.Length > 1 && (s[0] == 'E' || s[0] == 'e') && long.TryParse(s.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
                set.Add(id);
        }
        return set;
    }

    static string FormatEdges(params long[] ids) =>
        string.Join(",", ids.Where(id => id > 0).OrderBy(id => id).Select(id => "E" + id.ToString(CultureInfo.InvariantCulture)));

    static long BottomOrSide(ProjectData p, bool horizontal, double at)
    {
        foreach (var e in p.Edges)
        {
            var a = p.Points.First(q => q.Id == e.StartId);
            var b = p.Points.First(q => q.Id == e.EndId);
            if (horizontal && Math.Abs(a.Y - at) < 1e-8 && Math.Abs(b.Y - at) < 1e-8) return e.Id;
            if (!horizontal && Math.Abs(a.X - at) < 1e-8 && Math.Abs(b.X - at) < 1e-8) return e.Id;
        }
        return 0;
    }

    static void SetMeta(ProjectData p, string key, string value)
    {
        var e = p.Meta.FirstOrDefault(m => string.Equals(m.Key, key, StringComparison.OrdinalIgnoreCase));
        if (e == null) p.Meta.Add(new MetaEntry { Key = key, Value = value });
        else e.Value = value;
    }

    static void Mirror<T>(System.Collections.ObjectModel.ObservableCollection<T> dst, IEnumerable<T> src)
    {
        dst.Clear();
        foreach (var x in src) dst.Add(x);
    }

    static MeshTablesData SafeMesh(ProjectData p)
    {
        try { return new ProjectDbService().LoadMeshTables(string.IsNullOrWhiteSpace(p.DbPath) ? p.ProjectPath : p.DbPath); }
        catch { return new MeshTablesData(); }
    }

    static TreeViewItem? FindTreeItem(TreeView tree, Func<TreeNodeViewModel, bool> pred)
    {
        TreeViewItem? Walk(ItemsControl parent)
        {
            parent.UpdateLayout();
            for (var i = 0; i < parent.Items.Count; i++)
            {
                var c = parent.ItemContainerGenerator.ContainerFromIndex(i) as TreeViewItem;
                if (c == null && parent is TreeViewItem folder)
                {
                    folder.IsExpanded = true;
                    folder.UpdateLayout();
                    c = parent.ItemContainerGenerator.ContainerFromIndex(i) as TreeViewItem;
                }
                if (c == null) continue;
                c.IsExpanded = true;
                c.UpdateLayout();
                if (c.DataContext is TreeNodeViewModel n && pred(n)) return c;
                var hit = Walk(c);
                if (hit != null) return hit;
            }
            return null;
        }
        return Walk(tree);
    }

    /// <summary>对照 K=k·t·L、角点累加，并拒绝 -orient / setNodeDisp。</summary>
    static (bool Ok, string Text) CheckTcl(ProjectData project, string tcl, long bottomId, long sideId)
    {
        if (string.IsNullOrWhiteSpace(tcl)) return (false, "没有 elastic_static.tcl");
        var bad = new List<string>();
        if (tcl.Contains("-orient", StringComparison.Ordinal)) bad.Add("含 -orient");
        if (tcl.Contains("setNodeDisp", StringComparison.Ordinal)) bad.Add("含 setNodeDisp");
        if (!tcl.Contains("-dir 1 2", StringComparison.Ordinal)) bad.Add("没有 -dir 1 2");
        if (tcl.Contains("InitStressMaterial", StringComparison.Ordinal)) bad.Add("含 InitStressMaterial");

        var mesh = SafeMesh(project);
        var pts = mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y));
        var edges = new HashSet<long> { bottomId, sideId };
        var trib = new Dictionary<int, double>();
        foreach (var seg in mesh.EdgeSegs.Where(s => s.GeoEdgeId is long gid && edges.Contains(gid)))
        {
            if (!pts.TryGetValue(seg.N1, out var a) || !pts.TryGetValue(seg.N2, out var b)) continue;
            var len = Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
            trib[seg.N1] = trib.GetValueOrDefault(seg.N1) + len * 0.5;
            trib[seg.N2] = trib.GetValueOrDefault(seg.N2) + len * 0.5;
        }
        var kh = KhUi * 1000;
        var kv = KvUi * 1000;
        var t = TclMech.ReadThickness(project);
        if (Math.Abs(t - Thickness) > 1e-9) bad.Add($"厚度={t}，期望 {Thickness}");

        var mats = new Dictionary<int, double>();
        foreach (Match m in Regex.Matches(tcl, @"uniaxialMaterial Elastic (\d+) ([+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?)"))
            mats[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)] = double.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);

        var got = new Dictionary<int, (double Kx, double Ky)>();
        foreach (Match m in Regex.Matches(tcl, @"element zeroLength (\d+) (\d+) (\d+) -mat ([0-9 ]+) -dir ([0-9 ]+)"))
        {
            var soil = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            var matIds = m.Groups[4].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
            var dirs = m.Groups[5].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
            double kx = 0, ky = 0;
            for (var i = 0; i < matIds.Length && i < dirs.Length; i++)
            {
                if (!mats.TryGetValue(matIds[i], out var k)) continue;
                if (dirs[i] == 1) kx += k;
                else if (dirs[i] == 2) ky += k;
            }
            got[soil] = (kx, ky);
            var gnode = m.Groups[2].Value;
            if (gnode != (TclConstraints.GroundNodeBase + soil).ToString(CultureInfo.InvariantCulture))
                bad.Add($"地节点 {gnode} 不是 {TclConstraints.GroundNodeBase}+{soil}");
            if (!Regex.IsMatch(tcl, $@"fix {gnode} 1 1"))
                bad.Add($"地节点 {gnode} 未 fix 1 1");
            if (pts.TryGetValue(soil, out var xy))
            {
                var nodeLine = Regex.Match(tcl, $@"node {gnode} ([+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?) ([+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?)");
                if (!nodeLine.Success) bad.Add("缺少地节点坐标 " + gnode);
                else
                {
                    var x = double.Parse(nodeLine.Groups[1].Value, CultureInfo.InvariantCulture);
                    var y = double.Parse(nodeLine.Groups[2].Value, CultureInfo.InvariantCulture);
                    if (Math.Abs(x - xy.X) > 1e-5 || Math.Abs(y - xy.Y) > 1e-5)
                        bad.Add($"地节点 {gnode} 坐标 {x},{y} 不是参考坐标 {xy.X},{xy.Y}");
                }
            }
        }

        if (got.Count != trib.Count) bad.Add($"弹簧节点 {got.Count} 与影响长度节点 {trib.Count} 不一致");
        foreach (var (n, len) in trib)
        {
            var ex = kh * t * len;
            var ey = kv * t * len;
            if (!got.TryGetValue(n, out var g))
            {
                bad.Add($"节点 {n} 没有弹簧");
                continue;
            }
            if (Math.Abs(g.Kx - ex) > 1e-2 || Math.Abs(g.Ky - ey) > 1e-2)
                bad.Add($"节点 {n} K=({g.Kx:G6},{g.Ky:G6}) 期望 ({ex:G6},{ey:G6}) L={len:G6}");
        }
        var sumL = trib.Values.Sum();
        var edgeLen = EdgeLength(project, bottomId) + EdgeLength(project, sideId);
        if (Math.Abs(sumL - edgeLen) > 1e-4) bad.Add($"影响长度和 {sumL:G6} ≠ 几何边长 {edgeLen:G6}");

        var corner = CornerNode(mesh, bottomId, sideId);
        if (corner is int cn && trib.TryGetValue(cn, out var cLen))
        {
            var onlyBottom = HalfTouch(mesh, bottomId, cn);
            var onlySide = HalfTouch(mesh, sideId, cn);
            if (Math.Abs(cLen - (onlyBottom + onlySide)) > 1e-4)
                bad.Add($"角点 {cn} 影响长度 {cLen:G6} 不是底 {onlyBottom:G6}+侧 {onlySide:G6}");
        }
        else bad.Add("没有同时落在底边和侧边的角点");

        foreach (Match m in Regex.Matches(tcl, @"PlaneStrain\s+([+-]?(?:\d+\.?\d*|\.\d+)(?:[eE][+-]?\d+)?)"))
        {
            var thick = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            if (Math.Abs(thick - Thickness) > 1e-6)
            {
                bad.Add("固体单元厚度 " + m.Value);
                break;
            }
        }

        var head = $"nodes={got.Count}; sumL={sumL:G6}; t={t}; bad={bad.Count}";
        if (bad.Count == 0) return (true, head);
        return (false, head + " " + string.Join("; ", bad.Take(8)));
    }

    static double EdgeLength(ProjectData p, long id)
    {
        var e = p.Edges.FirstOrDefault(x => x.Id == id);
        if (e == null) return 0;
        var a = p.Points.First(q => q.Id == e.StartId);
        var b = p.Points.First(q => q.Id == e.EndId);
        return Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    }

    static int? CornerNode(MeshTablesData mesh, long bottom, long side)
    {
        var b = new HashSet<int>();
        var s = new HashSet<int>();
        foreach (var seg in mesh.EdgeSegs)
        {
            if (seg.GeoEdgeId == bottom) { b.Add(seg.N1); b.Add(seg.N2); }
            if (seg.GeoEdgeId == side) { s.Add(seg.N1); s.Add(seg.N2); }
        }
        b.IntersectWith(s);
        return b.Count == 0 ? null : b.Min();
    }

    static double HalfTouch(MeshTablesData mesh, long edge, int node)
    {
        double len = 0;
        var pts = mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y));
        foreach (var seg in mesh.EdgeSegs.Where(x => x.GeoEdgeId == edge && (x.N1 == node || x.N2 == node)))
        {
            if (!pts.TryGetValue(seg.N1, out var a) || !pts.TryGetValue(seg.N2, out var b)) continue;
            len += 0.5 * Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
        }
        return len;
    }

    static string? FindUp(params string[] parts)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var cand = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (File.Exists(cand)) return cand;
            dir = dir.Parent;
        }
        return null;
    }
}
