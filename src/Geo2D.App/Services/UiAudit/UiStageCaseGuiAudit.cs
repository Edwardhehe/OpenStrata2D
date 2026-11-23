using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Threading;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// 施工阶段 + 分析工况提交：真机可见窗点查（UIA Invoke），截图与问题记录。
/// 用法：OpenStrata2D.exe --stage-case-gui-audit &lt;outdir&gt; --lang zh-CN --exit
/// </summary>
public static class UiStageCaseGuiAudit
{
    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        report.AppendLine("# 施工阶段 / 分析工况 GUI 实机审计");
        report.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        report.AppendLine("# 点击：Button/MenuItem AutomationPeer → IInvokeProvider；可见主窗+真实对话框");
        report.AppendLine();
        report.AppendLine("| 步骤 | 结果 | 截图 | 入口 | 说明 |");
        report.AppendLine("|------|------|------|------|------|");

        var issues = new StringBuilder();
        void Issue(string id, string detail)
        {
            issues.AppendLine($"- [{id}] {detail}");
            vm.AppendLog($"[stage-case-gui-audit][issue] {id}: {detail}");
        }

        void Row(string id, string title, bool ok, string png, string click, string detail)
        {
            var rel = string.IsNullOrEmpty(png) ? "-" : Path.GetFileName(png);
            report.AppendLine($"| {id} {title} | {(ok ? "成功" : "失败")} | `{rel}` | {click.Replace("|", "/")} | {detail.Replace("|", "/")} |");
            vm.AppendLog($"[stage-case-gui-audit] {id} {(ok ? "OK" : "FAIL")}: {title} — {detail}");
            if (!ok) Issue(id, $"{title}: {detail}");
        }

        vm.ShowWindow = n => main.ShowTool(n);

        async Task Idle(Window? w = null, int ms = 180)
        {
            var d = (w ?? (Window)main).Dispatcher;
            await d.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            await Task.Delay(ms);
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
            var sizes = Path.Combine(outDir, "sizes.tsv");
            var line = $"{name}\t{w.GetType().Name}\t{w.ActualWidth:F0}x{w.ActualHeight:F0}\tLeft={w.Left:F0}\tTop={w.Top:F0}\tTitle={w.Title}\n";
            File.AppendAllText(sizes, line, Encoding.UTF8);
            return png;
        }
        async Task<string> ShotMain(string name) => await Shot(name, main);

        string L(string key) => Loc.Get(key);

        void SelectAnalysisTab()
        {
            try { UiClick.SelectTabByHeader(main, L("Tab.Analysis")); }
            catch { /* 无工程时 Tab 可能不可用 */ }
        }


        string ClickOk(Window dlg)
        {
            var b = UiClick.FindButton(dlg, L("Common.Ok"))
                    ?? UiClick.FindButton(dlg, "确定")
                    ?? UiClick.FindButton(dlg, "确认")
                    ?? UiClick.FindButton(dlg, "OK");
            return b == null ? "FAIL: no OK" : UiClick.InvokeButton(b);
        }

        static string? BindPath(DependencyObject o, DependencyProperty dp)
            => BindingOperations.GetBinding(o, dp)?.Path?.Path;

        // ---------- A00 无工程 RequireProject ----------
        try
        {
            if (vm.Project != null)
                Issue("A00", "启动时已有工程，门禁测试可能不准");

            bool openedByCmdS = false, openedByCmdA = false;
            try
            {
                vm.OpenStageWindowCommand.Execute(null);
                await Idle(main, 150);
                openedByCmdS = main.Tool("stage") != null;
                if (openedByCmdS) { try { main.Tool("stage")?.Close(); } catch { /* */ } }
            }
            catch (Exception ex) { Issue("A00", "OpenStageWindowCommand: " + ex.Message); }

            string howS;
            try
            {
                SelectAnalysisTab();
                await Idle(main);
                howS = "cmd+" + UiClick.ClickButtonByContent(main, L("Rib.Stage"));
            }
            catch (Exception ex) { howS = "cmd+ribbon-ex:" + ex.GetType().Name; }

            await Idle(main, 200);
            await DismissNativeDialog();
            await Idle(main, 150);
            var openedS = main.Tool("stage") != null || Application.Current.Windows.OfType<StageWindow>().Any(w => w.IsVisible);
            if (openedS)
            {
                try { main.Tool("stage")?.Close(); } catch { /* */ }
                foreach (var w in Application.Current.Windows.OfType<StageWindow>().ToList())
                    try { w.Close(); } catch { /* */ }
            }

            try
            {
                vm.OpenAnalysisWindowCommand.Execute(null);
                await Idle(main, 150);
                openedByCmdA = main.Tool("analysis") != null;
                if (openedByCmdA) { try { main.Tool("analysis")?.Close(); } catch { /* */ } }
            }
            catch (Exception ex) { Issue("A00", "OpenAnalysisWindowCommand: " + ex.Message); }

            string howA;
            try { howA = "cmd+" + UiClick.ClickButtonByContent(main, L("Rib.AnalysisWindow")); }
            catch (Exception ex) { howA = "cmd+ribbon-ex:" + ex.GetType().Name; }

            await Idle(main, 200);
            await DismissNativeDialog();
            await Idle(main, 150);
            var openedA = main.Tool("analysis") != null || Application.Current.Windows.OfType<AnalysisWindow>().Any(w => w.IsVisible);
            if (openedA)
            {
                try { main.Tool("analysis")?.Close(); } catch { /* */ }
                foreach (var w in Application.Current.Windows.OfType<AnalysisWindow>().ToList())
                    try { w.Close(); } catch { /* */ }
            }

            var png = await ShotMain("A00-gate-no-project");
            var ok = !openedS && !openedA && !openedByCmdS && !openedByCmdA && vm.Project == null;
            Row("A00", "无工程门禁（阶段/分析）", ok, png, $"Stage={howS}; Analysis={howA}",
                $"openedStage={openedS}; openedAnalysis={openedA}; cmdS={openedByCmdS}; cmdA={openedByCmdA}; ProjectNull={vm.Project == null}");
            if (openedS || openedA) Issue("A00", "无工程时仍打开了阶段或分析窗，RequireProject 失效");
        }
        catch (Exception ex)
        {
            Row("A00", "无工程门禁（阶段/分析）", false, "", "exception", ex.Message);
        }

        // ---------- B00 新建工程 ----------
        try
        {
            string clickHow = "";
            string pngDlg = "";
            var prevAsk = vm.AskNewProject;
            var prevFolder = vm.AskNewFolderPath;
            var autoFolder = Path.Combine(Path.GetTempPath(), "geo2d_stage_case_" + Guid.NewGuid().ToString("N")[..8]);
            vm.AskNewFolderPath = _ => autoFolder;
            var tcs = new TaskCompletionSource<bool>();
            vm.AskNewProject = editor =>
            {
                editor.ProjectName = "stage-case-gui-audit";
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
                        vm.AppendLog("[stage-case-gui-audit] new-dialog: " + ex.Message);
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
            await Task.Delay(150);
            var newHow = UiClick.ClickMenuByHeader(main, L("Menu.File.New"));
            await Task.Delay(400);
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
            Row("B00", "新建工程", ok, string.IsNullOrEmpty(pngDlg) ? pngMain : pngDlg, $"Menu={newHow}; {clickHow}",
                $"Project={(vm.Project != null)}; folder={autoFolder}; main={Path.GetFileName(pngMain)}");
        }
        catch (Exception ex)
        {
            Row("B00", "新建工程", false, "", "exception", ex.Message);
        }

        if (vm.Project == null)
        {
            vm.CreateUntitledProject();
            await Idle(main);
            Row("B00f", "新建工程回退 CreateUntitled", vm.Project != null, await ShotMain("B00f-untitled"), "CreateUntitledProject", "菜单新建失败时的回退");
        }

        // ---------- C 施工阶段 ----------
        StageWindow? stageWin = null;
        try
        {
            SelectAnalysisTab();
            await Idle(main);
            var how = UiClick.ClickButtonByContent(main, L("Rib.Stage"));
            if (how.StartsWith("FAIL"))
            {
                var m = UiClick.FindMenuItem(main, L("Menu.Analysis"));
                if (m != null) m.IsSubmenuOpen = true;
                await Idle(main);
                how = UiClick.ClickMenuByHeader(main, L("Menu.Analysis.StageWindow"));
                if (how.StartsWith("FAIL"))
                {
                    main.ShowTool("stage");
                    how = "ShowTool-stage-fallback";
                }
            }
            await Idle(main, 250);
            stageWin = main.Tool("stage") as StageWindow
                       ?? Application.Current.Windows.OfType<StageWindow>().FirstOrDefault(w => w.IsVisible);
            var png = stageWin != null ? await Shot("C00-stage-open", stageWin) : await ShotMain("C00-stage-open");
            var ok = stageWin != null && stageWin.IsVisible;
            Row("C00", "打开施工阶段窗", ok, png, how,
                stageWin == null ? "未出现 StageWindow" : $"W={stageWin.ActualWidth:F0} H={stageWin.ActualHeight:F0} Title={stageWin.Title}");
            if (stageWin != null)
            {
                if (stageWin.ActualWidth < 700) Issue("C00", $"阶段窗偏窄 ActualWidth={stageWin.ActualWidth:F0}");
                if (string.IsNullOrWhiteSpace(stageWin.Title)) Issue("C00", "阶段窗 Title 为空");
            }
        }
        catch (Exception ex)
        {
            Row("C00", "打开施工阶段窗", false, "", "exception", ex.Message);
        }

        var st = vm.StageTool;

        try
        {
            if (stageWin == null)
            {
                Row("C10", "新建阶段", false, "", "no-window", "无 StageWindow");
            }
            else
            {
                var n0 = st.Stages.Count;
                var how = UiClick.ClickButtonByContent(stageWin, L("Stage.Add"));
                if (how.StartsWith("FAIL"))
                {
                    st.AddStageCommand.Execute(null);
                    how = "AddStageCommand-fallback";
                }
                await Idle(stageWin);
                var png = await Shot("C10-stage-add", stageWin);
                var ok = st.Stages.Count == n0 + 1 && st.StagedAnalysis;
                Row("C10", "新建阶段并自动勾选施工阶段", ok, png, how,
                    $"stages {n0}->{st.Stages.Count}; StagedAnalysis={st.StagedAnalysis}; msg={st.Message}");
                if (!st.StagedAnalysis) Issue("C10", "新建阶段后 StagedAnalysis 仍为 false");
            }
        }
        catch (Exception ex)
        {
            Row("C10", "新建阶段", false, "", "exception", ex.Message);
        }

        try
        {
            if (stageWin == null)
            {
                Row("C20", "阶段上移下移", false, "", "no-window", "");
            }
            else
            {
                var howAdd = UiClick.ClickButtonByContent(stageWin, L("Stage.Add"));
                if (howAdd.StartsWith("FAIL")) { st.AddStageCommand.Execute(null); howAdd = "fallback"; }
                await Idle(stageWin);
                var howDown = UiClick.ClickButtonByContent(stageWin, L("Stage.Down"));
                if (howDown.StartsWith("FAIL")) { st.MoveDownCommand.Execute(null); howDown = "fallback"; }
                await Idle(stageWin);
                var howUp = UiClick.ClickButtonByContent(stageWin, L("Stage.Up"));
                if (howUp.StartsWith("FAIL")) { st.MoveUpCommand.Execute(null); howUp = "fallback"; }
                await Idle(stageWin);
                var png = await Shot("C20-stage-move", stageWin);
                Row("C20", "阶段上移下移", st.Stages.Count >= 2, png, $"Add={howAdd}; Down={howDown}; Up={howUp}",
                    $"selected={st.SelectedStage?.Name}; seq=[{string.Join(",", st.Stages.Select(s => s.Seq))}]");
            }
        }
        catch (Exception ex)
        {
            Row("C20", "阶段上移下移", false, "", "exception", ex.Message);
        }

        try
        {
            if (stageWin == null)
            {
                Row("C30", "校验/保存按钮", false, "", "no-window", "");
            }
            else
            {
                var howV = UiClick.ClickButtonByContent(stageWin, L("Stage.Validate"));
                if (howV.StartsWith("FAIL")) { st.ValidateCommand.Execute(null); howV = "fallback"; }
                await Idle(stageWin);
                var howSave = UiClick.ClickButtonByContent(stageWin, L("Common.Save"));
                await Idle(stageWin);
                var png = await Shot("C30-stage-validate-save", stageWin);
                var msgOk = !string.IsNullOrWhiteSpace(st.Message);
                Row("C30", "校验与保存", !howV.StartsWith("FAIL") && msgOk, png, $"Validate={howV}; Save={howSave}",
                    $"Message={st.Message}; SummaryLen={st.Summary?.Length}");
            }
        }
        catch (Exception ex)
        {
            Row("C30", "校验与保存", false, "", "exception", ex.Message);
        }

        try
        {
            if (stageWin == null)
            {
                Row("C40", "激活/钝化单选", false, "", "no-window", "");
            }
            else
            {
                st.NewActivate = true;
                await Idle(stageWin);
                var radios = UiClick.FindVisualChildren<RadioButton>(stageWin).Where(r => r.IsVisible).ToList();
                var deact = radios.FirstOrDefault(r => UiClick.TextMatch(UiClick.ContentText(r.Content), L("Stage.Deactivate")));
                var act = radios.FirstOrDefault(r => UiClick.TextMatch(UiClick.ContentText(r.Content), L("Stage.Activate")));
                string how = "missing";
                if (deact != null)
                {
                    deact.IsChecked = true;
                    deact.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    how = "set-IsChecked+Click";
                }
                await Idle(stageWin);
                st.NewActivate = false;
                await Idle(stageWin);
                var deactChecked = deact?.IsChecked == true;
                var actChecked = act?.IsChecked == true;
                var png = await Shot("C40-stage-deactivate-radio", stageWin);
                var ok = st.NewActivate == false;
                if (!deactChecked && !actChecked)
                    Issue("C40", "NewActivate=false 时激活/钝化单选均为未勾选（钝化 RadioButton 缺 IsChecked 绑定）");
                Row("C40", "激活/钝化单选同步", ok && deactChecked, png, how,
                    $"NewActivate={st.NewActivate}; ActChecked={actChecked}; DeactChecked={deactChecked}; radios={radios.Count}");
            }
        }
        catch (Exception ex)
        {
            Row("C40", "激活/钝化单选", false, "", "exception", ex.Message);
        }

        try
        {
            st.UpdateSummary();
            await Idle(stageWin);
            var png = stageWin != null ? await Shot("C50-stage-summary", stageWin) : "";
            var ok = !string.IsNullOrWhiteSpace(st.Summary) && st.Stages.Count > 0;
            Row("C50", "累计状态预览", ok, png, "UpdateSummary", $"len={st.Summary?.Length}; stages={st.Stages.Count}");
        }
        catch (Exception ex)
        {
            Row("C50", "累计状态预览", false, "", "exception", ex.Message);
        }

        // ---------- D 分析工况 ----------
        AnalysisWindow? anWin = null;
        try
        {
            SelectAnalysisTab();
            await Idle(main);
            var how = UiClick.ClickButtonByContent(main, L("Rib.AnalysisWindow"));
            if (how.StartsWith("FAIL"))
            {
                var m = UiClick.FindMenuItem(main, L("Menu.Analysis"));
                if (m != null) m.IsSubmenuOpen = true;
                await Idle(main);
                how = UiClick.ClickMenuByHeader(main, L("Menu.Analysis.AnalysisWindow"));
                if (how.StartsWith("FAIL"))
                {
                    main.ShowTool("analysis");
                    how = "ShowTool-analysis-fallback";
                }
            }
            await Idle(main, 250);
            anWin = main.Tool("analysis") as AnalysisWindow
                    ?? Application.Current.Windows.OfType<AnalysisWindow>().FirstOrDefault(w => w.IsVisible);
            var png = anWin != null ? await Shot("D00-analysis-open", anWin) : await ShotMain("D00-analysis-open");
            var ok = anWin != null && anWin.IsVisible;
            Row("D00", "打开分析工况窗", ok, png, how,
                anWin == null ? "未出现 AnalysisWindow" : $"W={anWin.ActualWidth:F0} H={anWin.ActualHeight:F0} Title={anWin.Title} MinW={anWin.MinWidth} MaxW={anWin.MaxWidth}");
            if (anWin != null && anWin.ActualHeight < 300)
                Issue("D00", $"分析窗过矮 ActualHeight={anWin.ActualHeight:F0}");
        }
        catch (Exception ex)
        {
            Row("D00", "打开分析工况窗", false, "", "exception", ex.Message);
        }

        try
        {
            if (vm.Project == null)
            {
                Row("D10", "工况分析控制填参", false, "", "no-project", "");
            }
            else
            {
                var prevAsk = vm.AskAnalysisCase;
                string ctrlHow = "";
                string caseHow = "";
                string pngCtrl = "";
                try
                {
                    vm.AskAnalysisCase = editor =>
                    {
                        editor.TitleText = "审计工况";
                        editor.SolutionKey = "static";
                        var dlg = new AnalysisCaseWindow { DataContext = editor, Owner = main };
                        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(40) };
                        var ticks = 0;
                        var filled = false;
                        timer.Tick += async (_, _) =>
                        {
                            if (filled) return;
                            var cw = Application.Current.Windows.OfType<AnalysisControlWindow>().FirstOrDefault(w => w.IsVisible);
                            if (cw == null)
                            {
                                if (++ticks > 80)
                                {
                                    timer.Stop();
                                    Issue("D10", "分析控制窗未出现");
                                    try { dlg.Close(); } catch { /* */ }
                                }
                                return;
                            }
                            filled = true;
                            timer.Stop();
                            try
                            {
                                cw.UpdateLayout();
                                var init = UiClick.FindVisualChildren<ComboBox>(cw)
                                    .FirstOrDefault(c => BindPath(c, Selector.SelectedValueProperty) == "InitMethod");
                                if (init == null) Issue("D10", "分析控制找不到 InitMethod");
                                else init.SelectedValue = "gravity";
                                editor.SolutionKey = "srm";
                                await Idle(cw);
                                cw.UpdateLayout();
                                void TypeBind(string path, string val)
                                {
                                    var tb = UiClick.FindVisualChildren<TextBox>(cw)
                                        .FirstOrDefault(t => BindPath(t, TextBox.TextProperty) == path);
                                    if (tb == null) { Issue("D10", "分析控制找不到 " + path); return; }
                                    tb.Text = val;
                                    tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                                }
                                TypeBind("SrmInitialText", "0.5");
                                TypeBind("SrmIncrementText", "0.1");
                                TypeBind("SrmResolutionText", "0.01");
                                TypeBind("SrmMaxText", "2");
                                pngCtrl = await Shot("D10-analysis-control", cw);
                                ctrlHow = ClickOk(cw);
                                if (cw.IsVisible) try { cw.Close(); } catch { /* */ }
                            }
                            catch (Exception ex)
                            {
                                Issue("D10", "分析控制填参: " + ex.Message);
                                try { cw.Close(); } catch { /* */ }
                            }
                        };
                        dlg.Loaded += (_, _) =>
                        {
                            dlg.UpdateLayout();
                            timer.Start();
                            var btn = UiClick.FindVisualChildren<Button>(dlg)
                                .FirstOrDefault(b => AutomationProperties.GetAutomationId(b) == "AnalysisCaseControl");
                            if (btn == null)
                            {
                                Issue("D10", "工况窗找不到分析控制");
                                timer.Stop();
                                dlg.Close();
                                return;
                            }
                            UiClick.InvokeButton(btn);
                            caseHow = ClickOk(dlg);
                            if (dlg.IsVisible) try { dlg.Close(); } catch { /* */ }
                        };
                        return dlg.ShowDialog();
                    };
                    vm.NewAnalysisCaseCommand.Execute(null);
                }
                finally
                {
                    vm.AskAnalysisCase = prevAsk;
                }

                var ac = vm.Project.AnalysisCases.LastOrDefault();
                var inv = CultureInfo.InvariantCulture;
                bool Near(string text, double expect) =>
                    double.TryParse(text, NumberStyles.Float, inv, out var v) && Math.Abs(v - expect) < 1e-9;
                var ok = ac != null
                         && ac.SolutionType == "srm"
                         && ac.InitMethod == "gravity"
                         && ac.SrmInitialFactor is double f0 && Math.Abs(f0 - 0.5) < 1e-9
                         && vm.SrmAnalysis
                         && vm.StageInitMethod == "gravity"
                         && Near(vm.SrmInitialFactor, 0.5)
                         && Near(vm.SrmMaxFactor, 2);
                var png = string.IsNullOrEmpty(pngCtrl) ? await ShotMain("D10-analysis-control") : pngCtrl;
                Row("D10", "工况分析控制填写初始应力与 SRM", ok, png,
                    $"ctrl={ctrlHow}; case={caseHow}",
                    $"caseInit={ac?.InitMethod}; caseSrm={ac?.SrmInitialFactor}; stageInit={vm.StageInitMethod}; srm={vm.SrmAnalysis}; init={vm.SrmInitialFactor}; max={vm.SrmMaxFactor}");
            }
        }
        catch (Exception ex)
        {
            Row("D10", "工况分析控制填参", false, "", "exception", ex.Message);
        }

        try
        {
            if (anWin == null || !anWin.IsVisible)
            {
                main.ShowTool("analysis");
                await Idle(main);
                anWin = main.Tool("analysis") as AnalysisWindow
                        ?? Application.Current.Windows.OfType<AnalysisWindow>().FirstOrDefault(w => w.IsVisible);
            }
            if (anWin == null)
            {
                Row("D20", "分析窗为工况列表", false, "", "no-window", "");
            }
            else
            {
                try { stageWin?.Close(); } catch { /* */ }
                await Idle(main, 200);
                var how = UiClick.ClickButtonByContent(main, L("Rib.Stage"));
                if (how.StartsWith("FAIL"))
                {
                    vm.OpenStageWindowCommand.Execute(null);
                    how = "OpenStageWindowCommand-main";
                }
                await Idle(main, 300);
                stageWin = main.Tool("stage") as StageWindow
                           ?? Application.Current.Windows.OfType<StageWindow>().FirstOrDefault(w => w.IsVisible);
                var pngA = anWin.IsVisible ? await Shot("D20-analysis-still", anWin) : "";
                var pngS = stageWin != null ? await Shot("D20-stage-from-main", stageWin) : await ShotMain("D20-stage-from-main");
                var listed = anWin.DataContext is AnalysisToolViewModel;
                var ok = stageWin != null && stageWin.IsVisible && anWin.IsVisible && listed;
                Row("D20", "分析窗保持工况列表，阶段从主界面打开", ok, pngS, how,
                    $"stageOpen={stageWin?.IsVisible}; analysisStillVisible={anWin.IsVisible}; listed={listed}; anShot={Path.GetFileName(pngA)}");
                if (!ok) Issue("D20", "主界面未打开阶段窗，或分析窗已不是工况列表");
            }
        }
        catch (Exception ex)
        {
            Row("D20", "分析窗保持工况列表", false, "", "exception", ex.Message);
        }

        try
        {
            if (anWin == null || !anWin.IsVisible)
            {
                main.ShowTool("analysis");
                await Idle(main);
                anWin = main.Tool("analysis") as AnalysisWindow;
            }
            if (anWin == null)
            {
                Row("D30", "勾选工况与 SolveChecked", false, "", "no-window", "");
            }
            else
            {
                var solveAllBefore = vm.SolveAllCases;
                var tool = anWin.DataContext as AnalysisToolViewModel;
                tool?.RefreshCases();
                await Idle(anWin);
                anWin.UpdateLayout();
                var allCb = UiClick.FindVisualChildren<CheckBox>(anWin)
                    .FirstOrDefault(c => c.IsVisible && UiClick.TextMatch(UiClick.ContentText(c.Content), L("Solve.SelectAll")));
                if (allCb != null)
                {
                    allCb.IsChecked = false;
                    await Idle(anWin);
                    allCb.IsChecked = true;
                    await Idle(anWin);
                }
                var solveBtn = UiClick.FindButton(anWin, L("Rib.Solve"));
                var bound = tool != null && solveBtn?.Command == tool.SolveCheckedCommand;
                var casesN = tool?.Cases.Count ?? -1;
                var checkedN = tool?.Cases.Count(c => c.IsChecked) ?? -1;
                var untouched = vm.SolveAllCases == solveAllBefore;
                if (!untouched) Issue("D30", "勾选工况时改写了 SolveAllCases");
                var png = await Shot("D30-analysis-case-checks", anWin);
                var ok = bound && casesN > 0 && checkedN == casesN && untouched;
                Row("D30", "勾选工况与 SolveChecked", ok, png,
                    $"selectAll={(allCb != null)}; solveCmd={bound}",
                    $"cases={casesN}; checked={checkedN}; SolveAll={vm.SolveAllCases}; untouched={untouched}");
            }
        }
        catch (Exception ex)
        {
            Row("D30", "勾选工况与 SolveChecked", false, "", "exception", ex.Message);
        }

        try
        {
            if (anWin == null)
            {
                Row("D40", "分析窗求解按钮", false, "", "no-window", "");
            }
            else
            {
                var btn = UiClick.FindButton(anWin, L("Rib.Solve"));
                string how;
                bool enabled;
                if (btn == null)
                {
                    how = "FAIL: no Solve button";
                    enabled = false;
                }
                else
                {
                    enabled = btn.IsEnabled;
                    var cmd = btn.Command;
                    how = cmd == null ? "FAIL: Command=null (绑定名可能错误)" : $"Command={cmd.GetType().Name}; CanExecute={cmd.CanExecute(btn.CommandParameter)}";
                    if (cmd == null)
                        Issue("D40", "分析窗求解按钮 Command 为 null");
                }
                var png = await Shot("D40-analysis-solve-btn", anWin);
                Row("D40", "分析窗求解按钮绑定", btn != null && btn.Command != null, png, how,
                    $"Enabled={enabled}; Content={UiClick.ContentText(btn?.Content)}");
            }
        }
        catch (Exception ex)
        {
            Row("D40", "分析窗求解按钮", false, "", "exception", ex.Message);
        }

        try
        {
            var stagedText = L("Stage.Staged");
            var mentionsOnlyPy = stagedText.Contains("OpenSeesPy", StringComparison.OrdinalIgnoreCase)
                                 && !stagedText.Contains("Tcl", StringComparison.OrdinalIgnoreCase)
                                 && !stagedText.Contains("后端", StringComparison.OrdinalIgnoreCase);
            if (mentionsOnlyPy)
                Issue("E00", $"Stage.Staged 文案仍写死 OpenSeesPy：{stagedText}");
            var png = stageWin != null && stageWin.IsVisible
                ? await Shot("E00-stage-copy", stageWin)
                : (anWin != null && anWin.IsVisible ? await Shot("E00-analysis-copy", anWin) : await ShotMain("E00-copy"));
            Row("E00", "施工阶段文案（后端中立）", !mentionsOnlyPy, png, "Loc Stage.Staged", stagedText);
        }
        catch (Exception ex)
        {
            Row("E00", "施工阶段文案", false, "", "exception", ex.Message);
        }

        try
        {
            if (stageWin == null || !stageWin.IsVisible)
            {
                main.ShowTool("stage");
                await Idle(main);
                stageWin = main.Tool("stage") as StageWindow;
            }
            if (anWin == null || !anWin.IsVisible)
            {
                main.ShowTool("analysis");
                await Idle(main);
                anWin = main.Tool("analysis") as AnalysisWindow;
            }
            if (stageWin != null) await Shot("Z90-stage-final", stageWin);
            if (anWin != null) await Shot("Z91-analysis-final", anWin);
            await ShotMain("Z99-main-final");
        }
        catch { /* ignore */ }

        report.AppendLine();
        report.AppendLine("## 问题清单");
        if (issues.Length == 0) report.AppendLine("- （审计未自动检出问题；请对照截图人工复核布局/灰态）");
        else report.Append(issues.ToString());
        report.AppendLine();
        report.AppendLine("## 入口说明");
        report.AppendLine("- 施工阶段：功能区「施工阶段…」或 菜单 分析→施工阶段管理");
        report.AppendLine("- 分析工况：功能区「分析工况…」");
        report.AppendLine("- 本审计不改动 tcl_mech / 渗流求解路径");

        File.WriteAllText(Path.Combine(outDir, "README.md"), report.ToString(), Encoding.UTF8);
        File.WriteAllText(Path.Combine(outDir, "issues.txt"), issues.Length == 0 ? "(none)\n" : issues.ToString(), Encoding.UTF8);
        vm.AppendLog($"[stage-case-gui-audit] done → {outDir}");
    }

    /// <summary>--exit 时 Headless=true，RequireProject 不弹 MessageBox，仅早退。</summary>
    static async Task DismissNativeDialog() => await Task.Delay(120);
}
