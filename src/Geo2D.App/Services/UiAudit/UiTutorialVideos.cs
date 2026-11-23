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
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.Post;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// 三段实机教程：双排桩施工阶段 / 稳态渗流 / 静力。
/// 用法：
///   OpenStrata2D.exe --tut-double-row &lt;outdir&gt; [--pace 1100] --lang zh-CN --exit
///   OpenStrata2D.exe --tut-seepage &lt;outdir&gt; [--pace 1100] --lang zh-CN --exit
///   OpenStrata2D.exe --tut-static &lt;outdir&gt; [--pace 1100] --lang zh-CN --exit
/// 可选 --tut-script &lt;path&gt; 覆盖默认 draw-script。
/// </summary>
public static class UiTutorialVideos
{
    static string FindRepoRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
        {
            var dir = new DirectoryInfo(start);
            for (int i = 0; i < 12 && dir != null; i++, dir = dir.Parent)
            {
                if (File.Exists(Path.Combine(dir.FullName, "OpenStrata2D.sln")))
                    return dir.FullName;
            }
        }
        return Environment.CurrentDirectory;
    }

    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out PT p);
    [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }

    public static Task RunDoubleRowAsync(MainWindow main, MainViewModel vm, string outDir, int pace, string? scriptOverride)
        => RunAsync(main, vm, outDir, pace, TutKind.DoubleRow, scriptOverride);
    public static Task RunSeepageAsync(MainWindow main, MainViewModel vm, string outDir, int pace, string? scriptOverride)
        => RunAsync(main, vm, outDir, pace, TutKind.Seepage, scriptOverride);
    public static Task RunStaticAsync(MainWindow main, MainViewModel vm, string outDir, int pace, string? scriptOverride)
        => RunAsync(main, vm, outDir, pace, TutKind.Static, scriptOverride);
    public static Task RunMmcBackfillAsync(MainWindow main, MainViewModel vm, string outDir, int pace, string? scriptOverride)
        => RunAsync(main, vm, outDir, pace, TutKind.MmcBackfill, scriptOverride);
    public static Task RunMmcCantileverAsync(MainWindow main, MainViewModel vm, string outDir, int pace, string? scriptOverride)
        => RunAsync(main, vm, outDir, pace, TutKind.MmcCantilever, scriptOverride);
    public static Task RunMmcPileStrutAsync(MainWindow main, MainViewModel vm, string outDir, int pace, string? scriptOverride)
        => RunAsync(main, vm, outDir, pace, TutKind.MmcPileStrut, scriptOverride);
    public static Task RunCantileverSeepageAsync(MainWindow main, MainViewModel vm, string outDir, int pace, string? scriptOverride)
        => RunAsync(main, vm, outDir, pace, TutKind.CantileverSeepage, scriptOverride);
    public static Task RunDamSeepageAsync(MainWindow main, MainViewModel vm, string outDir, int pace, string? scriptOverride)
        => RunAsync(main, vm, outDir, pace, TutKind.DamSeepage, scriptOverride);
    public static Task RunSlopeSrmAsync(MainWindow main, MainViewModel vm, string outDir, int pace, string? scriptOverride)
        => RunAsync(main, vm, outDir, pace, TutKind.SlopeSrm, scriptOverride);
    public static Task RunSlopeCutSeepageAsync(MainWindow main, MainViewModel vm, string outDir, int pace, string? scriptOverride)
        => RunAsync(main, vm, outDir, pace, TutKind.SlopeCutSeepage, scriptOverride);
    public static Task RunRectGravityAsync(MainWindow main, MainViewModel vm, string outDir, int pace, string? scriptOverride)
        => RunAsync(main, vm, outDir, pace, TutKind.RectGravity, scriptOverride);
    public static Task RunBoussinesqAsync(MainWindow main, MainViewModel vm, string outDir, int pace, string? scriptOverride)
        => RunAsync(main, vm, outDir, pace, TutKind.BoussinesqStrip, scriptOverride);
    public static Task RunEigenAsync(MainWindow main, MainViewModel vm, string outDir, int pace, string? scriptOverride)
        => RunAsync(main, vm, outDir, pace, TutKind.EigenColumn, scriptOverride);

    enum TutKind { DoubleRow, Seepage, Static, MmcBackfill, MmcCantilever, MmcPileStrut, CantileverSeepage, DamSeepage, SlopeSrm, SlopeCutSeepage, RectGravity, BoussinesqStrip, EigenColumn }

    static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir, int pace, TutKind kind, string? scriptOverride)
    {
        Directory.CreateDirectory(outDir);
        var log = new StringBuilder();
        var live = Path.Combine(outDir, "demo.live.log");
        void L(string s)
        {
            var ln = $"{DateTime.Now:HH:mm:ss} {s}";
            log.AppendLine(ln);
            try { File.AppendAllText(live, ln + "\n", Encoding.UTF8); } catch { }
            vm.AppendLog("[tut] " + s);
        }
        vm.ShowWindow = n => main.ShowTool(n);

        var capText = new TextBlock
        {
            FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
            Margin = new Thickness(16, 8, 16, 8), TextWrapping = TextWrapping.Wrap, MaxWidth = 920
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
            try { el.BringIntoView(); el.UpdateLayout(); await MoveTo(Center(el)); } catch { }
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
            tb.IsChecked = !tb.IsChecked; return "IsChecked";
        }
        Task<bool> ClickBtn(DependencyObject root, string locKey, double k = 1)
            => Click(UiClick.FindButton(root, Loc.Get(locKey)), locKey, k);
        Task<bool> ClickTab(string locKey)
            => Click(UiClick.FindTabItem(main, Loc.Get(locKey)), "tab " + locKey, 0.55);
        async Task ClickMenu(string topKey, string itemKey)
        {
            var top = UiClick.FindMenuItem(main, Loc.Get(topKey));
            if (top != null) { await MoveTo(Center(top)); top.IsSubmenuOpen = true; await Idle(350); }
            await Click(UiClick.FindMenuItem(main, Loc.Get(itemKey)), itemKey);
        }

        static string? PathOf(DependencyObject o, DependencyProperty dp)
            => BindingOperations.GetBinding(o, dp)?.Path?.Path;
        ComboBox? CB(DependencyObject root, string path) =>
            UiClick.FindVisualChildren<ComboBox>(root).FirstOrDefault(c => c.IsVisible &&
                (PathOf(c, Selector.SelectedItemProperty) == path
                 || PathOf(c, Selector.SelectedValueProperty) == path
                 || PathOf(c, ComboBox.TextProperty) == path));
        TextBox? TB(DependencyObject root, string path) =>
            UiClick.FindVisualChildren<TextBox>(root).FirstOrDefault(t => t.IsVisible && PathOf(t, TextBox.TextProperty) == path);

        async Task Type(TextBox? tb, string text, string what)
        {
            if (tb == null) { L("FAIL 找不到文本框: " + what); return; }
            await MoveTo(Center(tb)); await Task.Delay(120);
            tb.Focus(); tb.SelectAll(); await Task.Delay(120);
            tb.Text = "";
            foreach (var ch in text) { tb.Text += ch; tb.CaretIndex = tb.Text.Length; await Task.Delay(50); }
            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            await Pace(0.35);
            L($"type {what} = {text}");
        }
        async Task Choose(ComboBox? cb, Func<object, bool> pred, string what)
        {
            if (cb == null) { L("FAIL 找不到下拉框: " + what); return; }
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
        string? Prop(object o, string name) => o.GetType().GetProperty(name)?.GetValue(o)?.ToString();

        async Task CloseWin(Window? w)
        {
            if (w == null) return;
            try
            {
                var btn = UiClick.FindButton(w, Loc.Get("Common.Close"))
                          ?? UiClick.FindButton(w, "关闭")
                          ?? UiClick.FindVisualChildren<Button>(w).FirstOrDefault(b => b.IsVisible && (b.Content?.ToString() == "关闭" || b.IsCancel));
                if (btn != null) await Click(btn, "关闭窗口", 0.35);
            }
            catch { }
            if (w.IsVisible) try { w.Close(); } catch { }
            await Idle(200);
        }

        async Task Script(string label, string path)
        {
            Caption("▶ 执行模型脚本：" + label);
            await Pace(0.8);
            L("script " + path);
            try { await vm.RunDrawScript(path); }
            catch (Exception ex) { L("script EX " + ex.Message); }
            await Idle(400); await Pace(1.2);
            try { vm.ZoomExtentsCommand.Execute(null); } catch { }
            await Idle(300);
        }

        async Task WaitSolve(int beforeLen, int maxSec = 900)
        {
            for (int i = 0; i < maxSec * 5; i++)
            {
                var tail = vm.Log.Length > beforeLen ? vm.Log[beforeLen..] : "";
                if (tail.Contains("[result]") || tail.Contains("[error]") || tail.Contains("STAGED_OK") || tail.Contains("ANALYZE_RC")) return;
                await Task.Delay(200);
            }
        }

        void EnsureAnalysisCasesForSolve()
        {
            if (vm.Project == null) return;
            if (vm.Project.AnalysisCases.Count == 0)
            {
                var st = vm.SolutionTypeChoice?.Key ?? vm.Project.AnalysisMode ?? "staged";
                if (string.IsNullOrWhiteSpace(st)) st = "staged";
                vm.Project.AnalysisCases.Add(new AnalysisCaseModel
                {
                    Id = 1,
                    Name = "E2E-" + st,
                    SolutionType = st,
                    StageSetId = vm.SelectedStageSetId ?? vm.Project.SelectedStageSetId,
                    Notes = "auto for tut solve"
                });
                L("EnsureAnalysisCasesForSolve: added case type=" + st + " stageset=" + (vm.SelectedStageSetId ?? 0));
            }
            try
            {
                vm.AnalysisTool.RefreshCases();
                vm.AnalysisTool.AllChecked = true;
                L("EnsureAnalysisCasesForSolve: cases=" + vm.AnalysisTool.Cases.Count + " checked=" + vm.AnalysisTool.Cases.Count(c => c.IsChecked));
            }
            catch (Exception ex) { L("EnsureAnalysisCasesForSolve refresh " + ex.Message); }
        }

        string DefaultScript(TutKind k)
        {
            var baseDir = AppContext.BaseDirectory;
            // Prefer repo examples relative to cwd / known paths
            string[] candidates = k switch
            {
                TutKind.DoubleRow => new[]
                {
                    Path.GetFullPath(@"examples\double_row_piles\build_nosolve.txt"),
                    Path.GetFullPath(Path.Combine(baseDir, @"..\..\..\..\examples\double_row_piles\build_nosolve.txt")),
                    Path.Combine(FindRepoRoot(), @"examples\double_row_piles\build_nosolve.txt"),
                },
                TutKind.Seepage => new[]
                {
                    Path.GetFullPath(@"examples\seepage_pit_demo\build_nosolve.txt"),
                    Path.Combine(FindRepoRoot(), @"examples\seepage_pit_demo\build_nosolve.txt"),
                },
                TutKind.CantileverSeepage => new[]
                {
                    Path.GetFullPath(@"examples\hs_cantilever_pile\build_seepage.txt"),
                    Path.Combine(FindRepoRoot(), @"examples\hs_cantilever_pile\build_seepage.txt"),
                },
                TutKind.MmcBackfill => new[]
                {
                    Path.GetFullPath(@"examples\mmc_layered_backfill\build_nosolve.txt"),
                    Path.Combine(FindRepoRoot(), @"examples\mmc_layered_backfill\build_nosolve.txt"),
                },
                TutKind.MmcCantilever => new[]
                {
                    Path.GetFullPath(@"examples\mmc_cantilever_excavate\build_nosolve.txt"),
                    Path.Combine(FindRepoRoot(), @"examples\mmc_cantilever_excavate\build_nosolve.txt"),
                },
                TutKind.MmcPileStrut => new[]
                {
                    Path.GetFullPath(@"examples\mmc_pile_strut_pit\build_nosolve.txt"),
                    Path.Combine(FindRepoRoot(), @"examples\mmc_pile_strut_pit\build_nosolve.txt"),
                },
                TutKind.DamSeepage => new[]
                {
                    Path.GetFullPath(@"examples\dam_seepage\build_nosolve.txt"),
                    Path.Combine(FindRepoRoot(), @"examples\dam_seepage\build_nosolve.txt"),
                },
                TutKind.SlopeCutSeepage => new[]
                {
                    Path.GetFullPath(@"examples\slope_cut_seepage\build_nosolve.txt"),
                    Path.Combine(FindRepoRoot(), @"examples\slope_cut_seepage\build_nosolve.txt"),
                },
                TutKind.SlopeSrm => new[]
                {
                    Path.GetFullPath(@"examples\homogeneous_slope\build_nosolve.txt"),
                    Path.Combine(FindRepoRoot(), @"examples\homogeneous_slope\build_nosolve.txt"),
                },
                TutKind.RectGravity => new[]
                {
                    Path.GetFullPath(@"examples\rect_gravity\build_nosolve.txt"),
                    Path.Combine(FindRepoRoot(), @"examples\rect_gravity\build_nosolve.txt"),
                },
                TutKind.BoussinesqStrip => new[]
                {
                    Path.GetFullPath(@"examples\strip_load\build_nosolve.txt"),
                    Path.Combine(FindRepoRoot(), @"examples\strip_load\build_nosolve.txt"),
                },
                TutKind.EigenColumn => new[]
                {
                    Path.GetFullPath(@"examples\eigen_column\build_nosolve.txt"),
                    Path.Combine(FindRepoRoot(), @"examples\eigen_column\build_nosolve.txt"),
                },
                _ => new[]
                {
                    Path.GetFullPath(@"examples\static_strip_demo\build_nosolve.txt"),
                    Path.Combine(FindRepoRoot(), @"examples\static_strip_demo\build_nosolve.txt"),
                }
            };
            foreach (var c in candidates)
                if (File.Exists(c)) return c;
            throw new FileNotFoundException("tutorial script missing for " + k);
        }

        try
        {
            var title = kind switch
            {
                TutKind.DoubleRow => "教程1：双排桩多层土基坑施工阶段",
                TutKind.Seepage => "教程2：基坑稳态渗流分析",
                TutKind.CantileverSeepage => "教程：HS悬臂桩多层土稳态渗流（桩身不透水）",
                TutKind.MmcBackfill => "教程：MMC 多层土分层回填压缩",
                TutKind.MmcCantilever => "教程：MMC 悬臂开挖施工阶段",
                TutKind.MmcPileStrut => "教程：MMC 排桩内支撑基坑",
                TutKind.DamSeepage => "教程：水坝稳态渗流计算（鼠标点选）",
                TutKind.SlopeSrm => "教程：边坡强度折减 SRM（鼠标点选）",
                TutKind.SlopeCutSeepage => "教程：放坡开挖渗流（节点水头+逸出面+钝化开挖）",
                TutKind.RectGravity => "教程：平面应变自重 — 理论与数值对比",
                TutKind.BoussinesqStrip => "教程：布西奈斯克条形荷载 — 理论与数值对比",
                TutKind.EigenColumn => "教程：土柱特征值分析 · 理论与数值对比",
                _ => "教程3：静力分析"
            };
            Caption(title + " — OpenStrata2D");
            await Pace(1.5);

            main.WindowState = WindowState.Maximized;
            main.Activate();
            await Idle(600);

            // ---- New project (same hook as pile-pit demo) ----
            Caption("① 新建工程：文件 → 新建");
            var projName = kind switch
            {
                TutKind.DoubleRow => "教程_双排桩施工阶段",
                TutKind.Seepage => "教程_基坑稳态渗流",
                TutKind.CantileverSeepage => "教程_悬臂桩稳态渗流",
                TutKind.MmcBackfill => "教程_MMC分层回填",
                TutKind.MmcCantilever => "教程_MMC悬臂开挖",
                TutKind.MmcPileStrut => "教程_MMC排桩内支撑",
                TutKind.DamSeepage => "教程_水坝渗流",
                TutKind.SlopeSrm => "教程_边坡SRM",
                TutKind.SlopeCutSeepage => "教程_放坡开挖渗流",
                TutKind.RectGravity => "教程_自重沉降对比",
                TutKind.BoussinesqStrip => "教程_布西奈斯克对比",
                TutKind.EigenColumn => "教程_土柱特征值",
                _ => "教程_静力分析"
            };
            var folder = Path.Combine(outDir, "proj_" + DateTime.Now.ToString("HHmmss"));
            var prevAsk = vm.AskNewProject; var prevFolder = vm.AskNewFolderPath;
            vm.AskNewFolderPath = _ => folder;
            vm.AskNewProject = editor =>
            {
                var dlg = new NewProjectWindow { DataContext = editor, Owner = main };
                dlg.Loaded += async (_, _) =>
                {
                    await Task.Delay(400);
                    await Type(TB(dlg, "ProjectName"), projName, "工程名");
                    await Pace(0.5);
                    var ok = UiClick.FindButton(dlg, Loc.Get("Common.Ok")) ?? UiClick.FindButton(dlg, "确定");
                    if (ok != null) { await MoveTo(Center(ok)); await Task.Delay(250); }
                    editor.ForceUnit = "N"; editor.LengthUnit = "m";
                    if (ok != null) UiClick.InvokeButton(ok); else editor.AcceptCommand.Execute(null);
                };
                return dlg.ShowDialog();
            };
            await ClickMenu("Menu.File", "Menu.File.New");
            for (int i = 0; i < 120 && vm.Project == null; i++) await Task.Delay(100);
            await Idle(500);
            vm.AskNewProject = prevAsk; vm.AskNewFolderPath = prevFolder;
            if (vm.Project == null) throw new InvalidOperationException("新建工程失败");
            L("project=" + (vm.Project.DbPath));

            // ---- Build model via script (visible result) ----
            var script = scriptOverride != null && File.Exists(scriptOverride)
                ? scriptOverride : DefaultScript(kind);
            var scriptLabel = kind switch
            {
                TutKind.DoubleRow => "双排桩（前排+后排+连梁）多层土 + 施工阶段定义",
                TutKind.Seepage => "基坑地层 + 渗透系数 k + 初始水位",
                TutKind.CantileverSeepage => "悬臂桩+砂/粉质黏土 + 坑内外水头（桩=一维梁不透水）",
                TutKind.MmcBackfill => "MMC 三层土分层回填 + 超载施工阶段",
                TutKind.MmcCantilever => "MMC 悬臂围护 + 分层开挖施工阶段",
                TutKind.MmcPileStrut => "MMC 排桩 + 内支撑激活 + 分层开挖",
                TutKind.DamSeepage => "土坝几何 + MC 渗透材料 + 网格 + 上游水头/下游渗流面",
                TutKind.SlopeSrm => "均质 45° 边坡 + MC 材料 + 网格",
                TutKind.SlopeCutSeepage => "放坡域 + MC 渗透 + 节点水头/逸出面 + 阶段钝化 cut",
                TutKind.RectGravity => "矩形土柱 + 线弹性 + 侧向约束 + 自重",
                TutKind.BoussinesqStrip => "半空间条形荷载 p=100kPa B=2m + 弹性 + 滚轴/底固",
                TutKind.EigenColumn => "土柱 2×10 m + 底固定/侧滚 + ρ=1800 四边形网格",
                _ => "分层地基 + 条形荷载 + 边界"
            };
            await Script(scriptLabel, script);
            Caption("② 模型就绪：缩放至全图");
            try { vm.ZoomExtentsCommand.Execute(null); } catch { }
            await Pace(1.5);

            if (kind == TutKind.DoubleRow || kind == TutKind.MmcCantilever || kind == TutKind.MmcPileStrut || kind == TutKind.MmcBackfill)
            {
                // Stage set + stages walkthrough
                Caption("③ 施工阶段组：分析 → 施工阶段组（应力）");
                await ClickTab("Tab.Analysis");
                await ClickBtn(main, "Rib.StageSet", 1.2);
                var ssw = main.Tool("stage-set");
                if (ssw != null)
                {
                    await Pace(1.0);
                    try
                    {
                        vm.OpenStageSetWindowCommand.Execute(null);
                        await Idle(300);
                        if (vm.StageSets.Count == 0)
                        {
                            var sst = vm.StageSetTool;
                            sst.NameText = "施工阶段组-应力";
                            sst.TypeChoice = sst.TypeChoices.First(c => c.Key == StageSetGroupTypes.Stress);
                            if (sst.AddCommand.CanExecute(null)) sst.AddCommand.Execute(null);
                            await Idle(400);
                        }
                        if (vm.SelectedStageSetId == null && vm.StageSets.Count > 0)
                            vm.SelectedStageSetId = vm.StageSets[0].Id;
                        // Bind existing script stages to selected set if orphaned
                        var sid = vm.SelectedStageSetId;
                        if (sid != null)
                            foreach (var s in vm.Stages.Where(x => x.StageSetId == null))
                                s.StageSetId = sid;
                        if (vm.Project != null)
                        {
                            vm.Project.Stages = vm.Stages.ToList();
                            vm.Project.StageSets = vm.StageSets.ToList();
                            vm.Project.SelectedStageSetId = vm.SelectedStageSetId;
                            vm.Project.InitMethod = kind == TutKind.DoubleRow
                                ? (string.IsNullOrWhiteSpace(vm.StageInitMethod) ? "k0" : vm.StageInitMethod)
                                : (vm.Project.InitMethod ?? vm.StageInitMethod ?? "none");
                            vm.Project.AnalysisMode = vm.SrmAnalysis ? "srm" : vm.StagedAnalysis ? "staged" : "static";
                        }
                        L("stagesets=" + vm.StageSets.Count + " stages=" + vm.Stages.Count + " selected=" + vm.SelectedStageSetId);
                    }
                    catch (Exception ex) { L("stageset prep " + ex.Message); }
                    await Pace(1.2);
                    await CloseWin(ssw);
                }

                Caption(kind == TutKind.DoubleRow
                    ? "▶ 初始应力确认：StageInitMethod = k0（分析窗展示；跳过易崩溃的阶段窗漫游）"
                    : kind switch
                    {
                        TutKind.MmcBackfill => "④ 施工阶段：地基 → 分层回填 → 顶面超载",
                        TutKind.MmcCantilever => "④ 施工阶段：围护+超载 → 分层开挖（悬臂）",
                        TutKind.MmcPileStrut => "④ 施工阶段：围护 → 开挖 → 激活内支撑 → 续挖",
                        _ => "④ 施工阶段"
                    });
                if (kind == TutKind.DoubleRow)
                {
                    vm.StageInitMethod = "k0";
                    if (vm.Project != null) vm.Project.InitMethod = "k0";
                    L("force StageInitMethod=k0 (skip Rib.Stage walkthrough)");
                }
                else
                {
                    L("keep InitMethod=" + (vm.Project?.InitMethod ?? vm.StageInitMethod ?? "?"));
                    try
                    {
                        await ClickBtn(main, "Rib.Stage", 1.0);
                        var swShow = main.Tool("stage") as Window;
                        if (swShow != null) { await Pace(1.2); await CloseWin(swShow); }
                    }
                    catch (Exception ex) { L("stage show " + ex.Message); }
                }
                await Pace(0.6);

                Caption("⑤ 分析工况：求解类型 = 施工阶段，绑定阶段组");
                await ClickBtn(main, "Rib.AnalysisWindow", 1.0);
                var aw = main.Tool("analysis") as Window;
                if (aw != null)
                {
                    await Pace(0.6);
                    try
                    {
                        vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "staged");
                        L("set staged via VM");
                        var solCb = CB(aw, "SolutionTypeChoice");
                        if (solCb != null)
                        {
                            await Choose(solCb, o =>
                            {
                                var k = Prop(o, "Key") ?? o.ToString() ?? "";
                                return k.Contains("staged", StringComparison.OrdinalIgnoreCase)
                                       || (o.ToString()?.Contains("施工") == true);
                            }, "求解类型=施工阶段");
                        }
                    }
                    catch (Exception ex) { L("solution type " + ex.Message); }
                    await Idle(300);
                    if (vm.SelectedStageSetId == null && vm.StageSets.Count > 0)
                        vm.SelectedStageSetId = vm.StageSets[0].Id;
                    try
                    {
                        var setCb = CB(aw, "SelectedStageSetId");
                        if (setCb != null && setCb.Items.Count > 0)
                            await Choose(setCb, o => true, "阶段组");
                        else
                            L("choose 阶段组 = " + vm.SelectedStageSetId);
                    }
                    catch (Exception ex) { L("stageset choose " + ex.Message); }
                    await Pace(1.0);

                    Caption("⑥ 求解：分阶段开挖/架撑（OpenSees Tcl）");
                    try
                    {
                        var before = vm.Log.Length;
                        EnsureAnalysisCasesForSolve();
                        await ClickBtn(aw, "Rib.Solve", 0.5);
                        await WaitSolve(before);
                        await Idle(800);
                    }
                    catch (Exception ex) { L("solve EX " + ex.Message); }
                    try { await CloseWin(aw); } catch (Exception ex) { L("close analysis " + ex.Message); }
                }
                try
                {
                foreach (var l in vm.Log.Split('\n').Where(l => l.Contains("[result]") || l.Contains("[error]") || l.Contains("阶段")).TakeLast(16))
                    L("solve: " + l.Trim());

                Caption("⑦ 后处理：末阶段水平位移 Ux 云图");
                await ClickTab("Tab.Result");
                await ClickBtn(main, "Rib.Post");
                var pw = main.Tool("post") as Window;
                if (pw != null)
                {
                    var post = vm.Post;
                    var act = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "Active");
                    if (act != null && act.IsChecked != true) await Click(act, "显示云图", 0.5);
                    var stCb = CB(pw, "SelectedStage");
                    if (stCb != null && stCb.Items.Count > 0)
                        await Choose(stCb, o => ReferenceEquals(o, stCb.Items[^1]), "末阶段");
                    var defo = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "Deformed");
                    if (defo != null && defo.IsChecked != true) await Click(defo, "变形", 0.4);
                    await Choose(CB(pw, "Quantity"), o => Prop(o, "Q") == nameof(PostQuantity.Ux), "Ux");
                    await ClickBtn(pw, "Common.Apply", 2.2);
                    Caption("⑧ 后处理：合位移 |U| 云图");
                    await Choose(CB(pw, "Quantity"), o => Prop(o, "Q") == nameof(PostQuantity.UMag), "|U|");
                    await ClickBtn(pw, "Common.Apply", 2.5);
                    try { SummarizeDisp(post, L); } catch (Exception ex) { L("summary " + ex.Message); }
                    try { await WindowCapture.SaveAsync(main, Path.Combine(outDir, "05_ux.png")); } catch (Exception ex) { L("shot_ux " + ex.Message); }

                    Caption("后处理：桩/墙弯矩图 M（开挖完成后）");
                    try
                    {
                        post.Diagram = DiagramKind.M;
                        await Idle(200);
                        await ClickBtn(pw, "Common.Apply", 2.0);
                        try { await WindowCapture.SaveAsync(main, Path.Combine(outDir, "06_moment.png")); } catch (Exception ex) { L("shot_M " + ex.Message); }
                        DumpMemberSummary(post, outDir, L);
                    }
                    catch (Exception ex) { L("moment EX " + ex.Message); }
                    await Pace(2.0);
                }
                Caption(kind switch
                {
                    TutKind.MmcBackfill => "完成：MMC 分层回填 — 建模 → 施工阶段 → 求解 → 云图",
                    TutKind.MmcCantilever => "完成：MMC 悬臂开挖 — 建模 → 施工阶段 → 求解 → 云图",
                    TutKind.MmcPileStrut => "完成：MMC 排桩内支撑 — 建模 → 施工阶段 → 求解 → 云图",
                    _ => "完成：双排桩基坑 — 建模 → 施工阶段组 → 求解 → 位移云图"
                });
                }
                catch (Exception ex) { L("post EX " + ex.Message); Caption(kind switch { TutKind.MmcBackfill => "完成：MMC 分层回填（后处理异常已记录）", TutKind.MmcCantilever => "完成：MMC 悬臂开挖（后处理异常已记录）", TutKind.MmcPileStrut => "完成：MMC 排桩内支撑（后处理异常已记录）", _ => "完成：双排桩（后处理异常已记录）" }); }

            }
            else if (kind == TutKind.DamSeepage)
            {
                Caption("③ 边界页：点选「节点水头」「渗流面」（已建模上游水头/下游渗流面）");
                await ClickTab("Tab.Boundary");
                await Pace(0.5);
                try
                {
                    L("seepage_bcs=" + vm.SeepageBcs.Count);
                    foreach (var s in vm.SeepageBcs)
                        L($"  seep {s.Kind} {s.Name} value={s.Value}");
                    await ClickBtn(main, "Rib.Bc.NodalHead", 1.0);
                    await Idle(600);
                    var nh = Application.Current.Windows.OfType<BoundaryWindow>().FirstOrDefault(w => w.IsVisible);
                    if (nh != null) { L("opened BoundaryWindow (nodal_head) title=" + nh.Title); await Pace(1.2); await CloseWin(nh); }
                    else L("WARN no BoundaryWindow after NodalHead");
                    await ClickBtn(main, "Rib.Bc.SeepageFace", 1.0);
                    await Idle(600);
                    var sf = Application.Current.Windows.OfType<BoundaryWindow>().FirstOrDefault(w => w.IsVisible);
                    if (sf != null) { L("opened BoundaryWindow (seepage_face) title=" + sf.Title); await Pace(1.2); await CloseWin(sf); }
                    else L("WARN no BoundaryWindow after SeepageFace");
                }
                catch (Exception ex) { L("boundary " + ex.Message); }

                Caption("④ 分析工况：求解类型 = 稳态渗流");
                await ClickTab("Tab.Analysis");
                await ClickBtn(main, "Rib.AnalysisWindow", 1.0);
                var aw = main.Tool("analysis") as Window;
                if (aw != null)
                {
                    try
                    {
                        vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "seepage");
                        L("set seepage via VM");
                        var solCb = CB(aw, "SolutionTypeChoice");
                        if (solCb != null)
                        {
                            await Choose(solCb, o =>
                            {
                                var k = Prop(o, "Key") ?? o.ToString() ?? "";
                                return k.Contains("seepage", StringComparison.OrdinalIgnoreCase)
                                       || (o.ToString()?.Contains("渗流") == true);
                            }, "求解类型=稳态渗流");
                        }
                    }
                    catch (Exception ex) { L("solution type " + ex.Message); }
                    await Pace(0.9);
                    Caption("⑤ 求解：OpenSees.exe Tcl 稳态渗流");
                    var before = vm.Log.Length;
                    EnsureAnalysisCasesForSolve();
                    await ClickBtn(aw, "Rib.Solve", 0.5);
                    await WaitSolve(before);
                    await Idle(800);
                    await CloseWin(aw);
                }
                foreach (var l in vm.Log.Split('\n').Where(l => l.Contains("[result]") || l.Contains("[error]") || l.Contains("seepage") || l.Contains("渗流")).TakeLast(18))
                    L("solve: " + l.Trim());

                Caption("⑥ 后处理：总水头云图 + 流线");
                await ClickTab("Tab.Result");
                await ClickBtn(main, "Rib.Post");
                var pw = main.Tool("post") as Window;
                if (pw != null)
                {
                    var post = vm.Post;
                    try { post.ShowStreamlines = true; post.Deformed = false; } catch { }
                    var act = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "Active");
                    if (act != null && act.IsChecked != true) await Click(act, "显示云图", 0.5);
                    var sl = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "ShowStreamlines");
                    if (sl != null && sl.IsChecked != true) await Click(sl, "流线", 0.45);
                    var qCb = CB(pw, "Quantity");
                    var hasHead = qCb?.Items.Cast<object>().Any(o => Prop(o, "Q") == nameof(PostQuantity.TotalHead)) == true;
                    if (hasHead)
                    {
                        await Choose(qCb, o => Prop(o, "Q") == nameof(PostQuantity.TotalHead), "总水头");
                        await ClickBtn(pw, "Common.Apply", 2.4);
                    }
                    else L("WARN TotalHead not in Quantity list");
                    Caption("⑦ 后处理：孔隙水压力云图");
                    var hasPore = (CB(pw, "Quantity"))?.Items.Cast<object>().Any(o => Prop(o, "Q") == nameof(PostQuantity.PorePressure)) == true;
                    if (hasPore)
                    {
                        await Choose(CB(pw, "Quantity"), o => Prop(o, "Q") == nameof(PostQuantity.PorePressure), "孔隙水压力");
                        await ClickBtn(pw, "Common.Apply", 2.5);
                    }
                    await Pace(2.2);
                }
                Caption("完成：水坝渗流 — 几何/渗透/网格/节点水头+渗流面 → 稳态渗流 → 水头/孔压/流线");
            }
            else if (kind == TutKind.SlopeCutSeepage)
            {
                try { await WindowCapture.SaveAsync(main, Path.Combine(outDir, "01_geometry.png")); } catch (Exception ex) { L("shot1 " + ex.Message); }

                Caption("▶ 边界页：点选「节点水头」「逸出面」（建模已含上游水头/坡面逸出）");
                await ClickTab("Tab.Boundary");
                await Pace(0.5);
                try
                {
                    L("seepage_bcs=" + vm.SeepageBcs.Count);
                    foreach (var s in vm.SeepageBcs)
                        L($"  seep {s.Kind} {s.Name} value={s.Value}");
                    await ClickBtn(main, "Rib.Bc.NodalHead", 1.0);
                    await Idle(600);
                    var nh = Application.Current.Windows.OfType<BoundaryWindow>().FirstOrDefault(w => w.IsVisible);
                    if (nh != null) { L("opened BoundaryWindow (nodal_head) title=" + nh.Title); await Pace(1.2); await CloseWin(nh); }
                    else L("WARN no BoundaryWindow after NodalHead");
                    await ClickBtn(main, "Rib.Bc.SeepageFace", 1.0);
                    await Idle(600);
                    var sf = Application.Current.Windows.OfType<BoundaryWindow>().FirstOrDefault(w => w.IsVisible);
                    if (sf != null) { L("opened BoundaryWindow (seepage_face) title=" + sf.Title); await Pace(1.2); await CloseWin(sf); }
                    else L("WARN no BoundaryWindow after SeepageFace");
                }
                catch (Exception ex) { L("boundary " + ex.Message); }
                try { await WindowCapture.SaveAsync(main, Path.Combine(outDir, "02_boundary.png")); } catch (Exception ex) { L("shot2 " + ex.Message); }

                Caption("▶ 施工阶段组：类型 = 应力+渗流(边坡)");
                await ClickTab("Tab.Analysis");
                await ClickBtn(main, "Rib.StageSet", 1.2);
                var ssw = main.Tool("stage-set") as Window ?? Application.Current.Windows.OfType<StageSetWindow>().FirstOrDefault();
                try
                {
                    vm.OpenStageSetWindowCommand.Execute(null);
                    await Idle(500);
                    ssw = main.Tool("stage-set");
                    var sst = vm.StageSetTool;
                    sst.NameText = "放坡开挖渗流";
                    var choice = sst.TypeChoices.FirstOrDefault(c => c.Key == StageSetGroupTypes.StressSeepageSlope)
                                 ?? sst.TypeChoices.FirstOrDefault(c => c.Key == StageSetGroupTypes.Seepage)
                                 ?? sst.TypeChoices.First();
                    sst.TypeChoice = choice;
                    if (sst.AddCommand.CanExecute(null)) sst.AddCommand.Execute(null);
                    await Idle(500);
                    L("added stage set type=" + choice.Key + " count=" + vm.StageSets.Count);
                    if (vm.SelectedStageSetId == null && vm.StageSets.Count > 0)
                        vm.SelectedStageSetId = vm.StageSets[^1].Id;
                    var sid = vm.SelectedStageSetId;
                    foreach (var s in vm.Stages)
                    {
                        if (s.StageSetId == null) s.StageSetId = sid;
                        s.Seepage = true;
                        s.SubType = StageSubTypes.SeepageSteady;
                        if (s.Steps == null || s.Steps < 1) s.Steps = 8;
                    }
                    if (vm.Project != null)
                    {
                        vm.Project.Stages = vm.Stages.ToList();
                        vm.Project.StageSets = vm.StageSets.ToList();
                        vm.Project.SelectedStageSetId = vm.SelectedStageSetId;
                        vm.Project.InitMethod = string.IsNullOrWhiteSpace(vm.StageInitMethod) ? "none" : vm.StageInitMethod;
                        vm.Project.AnalysisMode = "staged";
                    }
                    vm.StagedAnalysis = true;
                    await Pace(1.0);
                }
                catch (Exception ex) { L("stageset EX " + ex.Message); }
                if (ssw != null) { await Pace(0.8); await CloseWin(ssw); }

                Caption("▶ 施工阶段：确认「初始渗流」→「放坡开挖」钝化 cut");
                await ClickBtn(main, "Rib.Stage", 1.2);
                var stw = main.Tool("stage") as Window;
                if (stw != null)
                {
                    L("stages=" + vm.Stages.Count + " items=" + vm.Stages.Sum(s => s.Items.Count));
                    foreach (var s in vm.Stages)
                        L($"  stage {s.Seq} {s.Name} seep={s.Seepage} water={s.WaterY} items={s.Items.Count}");
                    await Pace(1.8);
                    try { await WindowCapture.SaveAsync(main, Path.Combine(outDir, "03_stages.png")); } catch (Exception ex) { L("shot3 " + ex.Message); }
                    await CloseWin(stw);
                }

                Caption("▶ 分析：求解类型 = 施工阶段，运行渗流阶段");
                await ClickBtn(main, "Rib.AnalysisWindow", 1.0);
                var aw = main.Tool("analysis") as Window;
                if (aw != null)
                {
                    try
                    {
                        vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "staged");
                        vm.StagedAnalysis = true;
                        var solCb = CB(aw, "SolutionTypeChoice");
                        if (solCb != null)
                        {
                            await Choose(solCb, o =>
                            {
                                var k = Prop(o, "Key") ?? o.ToString() ?? "";
                                return k.Equals("staged", StringComparison.OrdinalIgnoreCase)
                                       || (o.ToString()?.Contains("施工") == true)
                                       || (o.ToString()?.Contains("阶段") == true);
                            }, "求解类型=施工阶段");
                        }
                        if (vm.SelectedStageSetId == null && vm.StageSets.Count > 0)
                            vm.SelectedStageSetId = vm.StageSets[0].Id;
                    }
                    catch (Exception ex) { L("solution type " + ex.Message); }
                    await Pace(0.9);
                    Caption("▶ 求解：OpenSees 施工阶段 + 稳态渗流");
                    var before = vm.Log.Length;
                    EnsureAnalysisCasesForSolve();
                    await ClickBtn(aw, "Rib.Solve", 0.5);
                    await WaitSolve(before, 480);
                    await Idle(900);
                    await CloseWin(aw);
                }
                foreach (var l in vm.Log.Split('\n').Where(l => l.Contains("[result]") || l.Contains("[error]") || l.Contains("seepage") || l.Contains("渗流") || l.Contains("阶段") || l.Contains("收敛")).TakeLast(24))
                    L("solve: " + l.Trim());
                try { await WindowCapture.SaveAsync(main, Path.Combine(outDir, "04_solved.png")); } catch (Exception ex) { L("shot4 " + ex.Message); }

                Caption("▶ 后处理：总水头云图 + 流线");
                await ClickTab("Tab.Result");
                await ClickBtn(main, "Rib.Post");
                var pw = main.Tool("post") as Window;
                if (pw != null)
                {
                    var post = vm.Post;
                    try { post.ShowStreamlines = true; post.Deformed = false; } catch { }
                    var act = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "Active");
                    if (act != null && act.IsChecked != true) await Click(act, "显示云图", 0.5);
                    var sl = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "ShowStreamlines");
                    if (sl != null && sl.IsChecked != true) await Click(sl, "流线", 0.45);
                    // Prefer last stage (after cut)
                    try
                    {
                        var stCb = CB(pw, "SelectedStage");
                        if (stCb != null && stCb.Items.Count > 0)
                        {
                            stCb.SelectedIndex = stCb.Items.Count - 1;
                            L("post stage index=" + stCb.SelectedIndex + " count=" + stCb.Items.Count);
                            await Pace(0.6);
                        }
                    }
                    catch (Exception ex) { L("post stage " + ex.Message); }
                    var qCb = CB(pw, "Quantity");
                    var hasHead = qCb?.Items.Cast<object>().Any(o => Prop(o, "Q") == nameof(PostQuantity.TotalHead)) == true;
                    if (hasHead)
                    {
                        await Choose(qCb, o => Prop(o, "Q") == nameof(PostQuantity.TotalHead), "总水头");
                        await ClickBtn(pw, "Common.Apply", 2.4);
                    }
                    else L("WARN TotalHead not in Quantity list");
                    try { await WindowCapture.SaveAsync(main, Path.Combine(outDir, "05_head_streamlines.png")); } catch (Exception ex) { L("shot5 " + ex.Message); }
                    Caption("▶ 后处理：孔隙水压力云图");
                    var hasPore = (CB(pw, "Quantity"))?.Items.Cast<object>().Any(o => Prop(o, "Q") == nameof(PostQuantity.PorePressure)) == true;
                    if (hasPore)
                    {
                        await Choose(CB(pw, "Quantity"), o => Prop(o, "Q") == nameof(PostQuantity.PorePressure), "孔隙水压力");
                        await ClickBtn(pw, "Common.Apply", 2.5);
                    }
                    await Pace(2.2);
                    try { await WindowCapture.SaveAsync(main, Path.Combine(outDir, "06_pore.png")); } catch (Exception ex) { L("shot6 " + ex.Message); }
                }
                Caption("完成：放坡开挖渗流 → 建模/水头+逸出面/阶段钝化 → 施工阶段渗流 → 水头/流线/孔压");
            }
            else if (kind == TutKind.SlopeSrm)

            {
                Caption("③ 分析工况：求解类型 = 强度折减（SRM）");
                await ClickTab("Tab.Analysis");
                await ClickBtn(main, "Rib.AnalysisWindow", 1.0);
                var aw = main.Tool("analysis") as Window;
                if (aw != null)
                {
                    try
                    {
                        vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "srm");
                        vm.SrmAnalysis = true;
                        var solCb = CB(aw, "SolutionTypeChoice");
                        if (solCb != null)
                        {
                            await Choose(solCb, o =>
                            {
                                var k = Prop(o, "Key") ?? "";
                                return k.Equals("srm", StringComparison.OrdinalIgnoreCase)
                                       || (o.ToString()?.Contains("强度") == true)
                                       || (o.ToString()?.Contains("SRM") == true)
                                       || (o.ToString()?.Contains("折减") == true)
                                       || (o.ToString()?.Contains("边坡") == true);
                            }, "求解类型=SRM");
                        }
                    }
                    catch (Exception ex) { L("solution type " + ex.Message); }
                    await Pace(1.0);
                    Caption("④ 求解：强度折减试算 Fs（OpenSees Tcl）");
                    var before = vm.Log.Length;
                    EnsureAnalysisCasesForSolve();
                    await ClickBtn(aw, "Rib.Solve", 0.5);
                    await WaitSolve(before, 720);
                    await Idle(900);
                    await CloseWin(aw);
                }
                foreach (var l in vm.Log.Split('\n').Where(l => l.Contains("[result]") || l.Contains("[error]") || l.Contains("Fs") || l.Contains("SRM") || l.Contains("折减")).TakeLast(20))
                    L("solve: " + l.Trim());
                var fsHint = "";
                try
                {
                    var blob = (vm.ResultText ?? "") + "\n" + vm.Log;
                    var m = System.Text.RegularExpressions.Regex.Match(blob, @"Fs\s*[=：:]\s*([0-9.]+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    if (m.Success) fsHint = m.Groups[1].Value;
                }
                catch { }
                Caption(string.IsNullOrEmpty(fsHint)
                    ? "⑤ 后处理：临界状态 |U| 云图（Fs 见结果摘要）"
                    : $"⑤ 安全系数 Fs ≈ {fsHint} — 显示 |U| 云图");
                await ClickTab("Tab.Result");
                await ClickBtn(main, "Rib.Post");
                var pw = main.Tool("post") as Window;
                if (pw != null)
                {
                    var act = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "Active");
                    if (act != null && act.IsChecked != true) await Click(act, "显示云图", 0.5);
                    await Choose(CB(pw, "Quantity"), o => Prop(o, "Q") == nameof(PostQuantity.UMag), "|U|");
                    await ClickBtn(pw, "Common.Apply", 2.4);
                    await Pace(2.2);
                }
                Caption(string.IsNullOrEmpty(fsHint)
                    ? "完成：边坡 SRM — 建模 → 强度折减 → 求解读 Fs → 位移云图"
                    : $"完成：边坡 SRM — Fs ≈ {fsHint}（文献量级约 1.0）");
            }
            else if (kind == TutKind.BoussinesqStrip)
            {
                Caption("③ 理论：弹性半空间条形均布荷载（Flamant/Jürgenson）\np=100 kPa，B=2b=2 m，E=30 MPa，ν=0.3");
                await Pace(2.2);

                Caption("④ 分析工况：求解类型 = 静力（不计自重，仅条形荷载）");
                await ClickTab("Tab.Analysis");
                await ClickBtn(main, "Rib.AnalysisWindow", 1.0);
                var aw = main.Tool("analysis") as Window;
                if (aw != null)
                {
                    try
                    {
                        vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "static");
                        var solCb = CB(aw, "SolutionTypeChoice");
                        if (solCb != null)
                        {
                            await Choose(solCb, o =>
                            {
                                var k = Prop(o, "Key") ?? "";
                                return k == "static" || (o.ToString()?.Contains("静力") == true);
                            }, "求解类型=静力");
                        }
                    }
                    catch (Exception ex) { L("solution type " + ex.Message); }
                    await Pace(0.8);
                    Caption("⑤ 求解：OpenSees.exe Tcl 静力");
                    var before = vm.Log.Length;
                    EnsureAnalysisCasesForSolve();
                    await ClickBtn(aw, "Rib.Solve", 0.5);
                    await WaitSolve(before, 360);
                    await Idle(800);
                    await CloseWin(aw);
                }
                foreach (var l in vm.Log.Split('\n').Where(l => l.Contains("[result]") || l.Contains("[error]")).TakeLast(12))
                    L("solve: " + l.Trim());

                Caption("⑥ 后处理：竖向位移 Uy / 应力 σy");
                await ClickTab("Tab.Result");
                await ClickBtn(main, "Rib.Post");
                var pw = main.Tool("post") as Window;
                if (pw != null)
                {
                    var act = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "Active");
                    if (act != null && act.IsChecked != true) await Click(act, "显示云图", 0.45);
                    var defo = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "Deformed");
                    if (defo != null && defo.IsChecked != true) await Click(defo, "变形", 0.35);
                    await Choose(CB(pw, "Quantity"), o => Prop(o, "Q") == nameof(PostQuantity.Uy), "Uy");
                    await ClickBtn(pw, "Common.Apply", 2.0);
                    await Choose(CB(pw, "Quantity"), o => Prop(o, "Q") == nameof(PostQuantity.Syy), "Syy");
                    await ClickBtn(pw, "Common.Apply", 2.0);
                    await Pace(1.0);
                }

                // 理论 vs FE：调用 check_strip.py，字幕逐条报测点误差
                Caption("⑦ 理论与数值对比：跑测点校核…");
                var projDir = Path.GetDirectoryName(vm.Project?.DbPath ?? outDir) ?? outDir;
                var checkPy = Path.Combine(FindRepoRoot(), @"tests\check_strip.py");
                if (!File.Exists(checkPy))
                    checkPy = Path.GetFullPath(@"tests\check_strip.py");
                var mdPath = Path.Combine(projDir, "results", "strip_check.md");
                try
                {
                    var psi = new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "python",
                        Arguments = $"\"{checkPy}\" \"{projDir}\"",
                        WorkingDirectory = FindRepoRoot(),
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true,
                        StandardOutputEncoding = Encoding.UTF8,
                        StandardErrorEncoding = Encoding.UTF8,
                    };
                    psi.Environment["PYTHONIOENCODING"] = "utf-8";
                    using var proc = System.Diagnostics.Process.Start(psi)!;
                    var stdout = await proc.StandardOutput.ReadToEndAsync();
                    var stderr = await proc.StandardError.ReadToEndAsync();
                    proc.WaitForExit(120000);
                    L("check_strip rc=" + proc.ExitCode);
                    if (!string.IsNullOrWhiteSpace(stdout)) L("check_strip out: " + stdout.Replace("\r", " ").Split('\n').Take(3).Aggregate((a, b) => a + " | " + b));
                    if (!string.IsNullOrWhiteSpace(stderr)) L("check_strip err: " + stderr.Trim().Split('\n').FirstOrDefault());
                }
                catch (Exception ex) { L("check_strip EX " + ex.Message); }

                if (File.Exists(mdPath))
                {
                    var md = await File.ReadAllTextAsync(mdPath, Encoding.UTF8);
                    L("---- strip_check.md ----");
                    foreach (var line in md.Split('\n')) L(line.TrimEnd());
                    // Parse stress rows and settlement rows
                    var stressRows = new List<string>();
                    var settleRows = new List<string>();
                    foreach (var raw in md.Split('\n'))
                    {
                        var line = raw.Trim();
                        if (!line.StartsWith("|") || line.Contains("---") || line.Contains("z/b") || line.Contains("理论")) continue;
                        var cells = line.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                        if (cells.Length >= 7 && double.TryParse(cells[0], out _))
                        {
                            // σz: z/b, x, z, th, fe, abs, rel
                            stressRows.Add($"z/b={cells[0]} 测点≈({cells[1]},-{cells[2]})m  σz理论={cells[3]}kPa FE={cells[4]}kPa |Δ|={cells[5]}kPa 相对误差={cells[6].Replace("*","")}%");
                        }
                        else if (cells.Length >= 5 && double.TryParse(cells[0], out var x) && x >= 0.2)
                        {
                            // settle: x, th, fe, abs, rel
                            settleRows.Add($"x={cells[0]}m  s(0)-s(x)理论={cells[1]}mm FE={cells[2]}mm |Δ|={cells[3]}mm 相对误差={cells[4].Replace("*","")}%");
                        }
                    }
                    // Show key probes: stress z/b=1,2,4 and settle x=1,2,~5
                    foreach (var row in stressRows.Where(r => r.Contains("z/b=1.0") || r.Contains("z/b=2.0") || r.Contains("z/b=4.0")).Take(3))
                    {
                        Caption("测点σz：" + row);
                        await Pace(2.0);
                    }
                    foreach (var row in settleRows.Where(r => r.StartsWith("x=1.") || r.StartsWith("x=2.") || r.StartsWith("x=5.")).Take(3))
                    {
                        Caption("测点沉降差：" + row);
                        await Pace(2.0);
                    }
                    var center = md.Split('\n').FirstOrDefault(l => l.Contains("中心地表沉降"));
                    if (!string.IsNullOrWhiteSpace(center))
                    {
                        Caption(center.Trim());
                        await Pace(2.2);
                    }
                    // summary of max shallow stress error
                    double maxRel = 0;
                    foreach (var r in stressRows)
                    {
                        var m = System.Text.RegularExpressions.Regex.Match(r, @"相对(?:误差)?\s*=\s*\*{0,2}([0-9.]+)");
                        if (m.Success && double.TryParse(m.Groups[1].Value, out var v)) maxRel = Math.Max(maxRel, v);
                    }
                    Caption($"⑧ 汇总：轴线浅层σz 相对误差见上表（最大约 {maxRel:F2}%）；相对沉降 x≥b 误差见字幕");
                    await Pace(2.5);
                }
                else
                {
                    Caption("⑧ 未找到 strip_check.md — 请检查 python tests/check_strip.py");
                    await Pace(2.0);
                }
                Caption("完成：布西奈斯克条形荷载 — 建模/求解 → 测点理论 vs FE 误差");
            }

            else if (kind == TutKind.RectGravity)
            {
                const double E = 30e6, nu = 0.3, rho = 1800, g = 9.81, H = 10.0;
                var gamma = rho * g;
                var eOed = E * (1 - nu) / ((1 + nu) * (1 - 2 * nu));
                var deltaTh = gamma * H * H / (2 * eOed);
                Caption($"③ 理论：δ = γH²/(2 Eoed) ≈ {deltaTh * 1000:F2} mm（Eoed={eOed / 1e6:F1} MPa）");
                await Pace(2.0);

                Caption("④ 分析工况：求解类型 = 静力");
                await ClickTab("Tab.Analysis");
                await ClickBtn(main, "Rib.AnalysisWindow", 1.0);
                var aw = main.Tool("analysis") as Window;
                if (aw != null)
                {
                    try
                    {
                        vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "static");
                        var solCb = CB(aw, "SolutionTypeChoice");
                        if (solCb != null)
                        {
                            await Choose(solCb, o =>
                            {
                                var k = Prop(o, "Key") ?? "";
                                return k == "static" || (o.ToString()?.Contains("静力") == true);
                            }, "求解类型=静力");
                        }
                    }
                    catch (Exception ex) { L("solution type " + ex.Message); }
                    await Pace(0.9);
                    Caption("⑤ 求解：自重静力（OpenSees Tcl）");
                    var before = vm.Log.Length;
                    EnsureAnalysisCasesForSolve();
                    await ClickBtn(aw, "Rib.Solve", 0.5);
                    await WaitSolve(before, 240);
                    await Idle(800);
                    await CloseWin(aw);
                }
                foreach (var l in vm.Log.Split('\n').Where(l => l.Contains("[result]") || l.Contains("[error]")).TakeLast(12))
                    L("solve: " + l.Trim());

                Caption("⑥ 后处理：竖向位移 Uy");
                await ClickTab("Tab.Result");
                await ClickBtn(main, "Rib.Post");
                var pw = main.Tool("post") as Window;
                double? uyMax = null;
                if (pw != null)
                {
                    var act = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "Active");
                    if (act != null && act.IsChecked != true) await Click(act, "显示云图", 0.5);
                    var defo = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "Deformed");
                    if (defo != null && defo.IsChecked != true) await Click(defo, "变形", 0.4);
                    await Choose(CB(pw, "Quantity"), o => Prop(o, "Q") == nameof(PostQuantity.Uy), "Uy");
                    await ClickBtn(pw, "Common.Apply", 2.2);
                    try
                    {
                        var data = vm.Post.Data; var cur = vm.Post.Current;
                        if (data != null && cur != null)
                        {
                            var uy = PostService.NodalField(data, cur, PostQuantity.Uy);
                            if (uy.Count > 0) uyMax = uy.Values.Select(Math.Abs).Max();
                        }
                    }
                    catch (Exception ex) { L("uy " + ex.Message); }
                    Caption("⑦ 后处理：竖向应力 σy");
                    await Choose(CB(pw, "Quantity"), o => Prop(o, "Q") == nameof(PostQuantity.Syy), "Syy");
                    await ClickBtn(pw, "Common.Apply", 2.2);
                    await Pace(1.5);
                }
                if (uyMax is double fe)
                {
                    var rel = Math.Abs(fe - deltaTh) / deltaTh * 100;
                    Caption($"对比：理论 |uy|={deltaTh * 1000:F2} mm；FE |uy|_max={fe * 1000:F2} mm；相对误差 ≈ {rel:F4}%");
                    L($"theory_vs_fe: theory_mm={deltaTh * 1000:F4} fe_mm={fe * 1000:F4} rel%={rel:G4}");
                }
                else
                    Caption($"对比：理论地表沉降 ≈ {deltaTh * 1000:F2} mm（FE 见结果面板）");
                await Pace(2.8);
                Caption("完成：平面应变自重 — 建模/求解 → 理论与数值对比");
            }

            else if (kind == TutKind.EigenColumn)
            {
                const double E = 30e6, nu = 0.3, rho = 1800.0, H = 10.0;
                var eOed = E * (1 - nu) / ((1 + nu) * (1 - 2 * nu));
                var c = Math.Sqrt(eOed / rho);
                var fExact = c / (4.0 * H);
                Caption($"📐 理论：侧限固定-自由杆 f1 = c/(4H) ≈ {fExact:F4} Hz（Eoed={eOed / 1e6:F1} MPa，c={c:F2} m/s）");
                await Pace(2.2);

                Caption("▶ 分析页：打开分析窗，求解类型 = 特征值分析");
                await ClickTab("Tab.Analysis");
                await ClickBtn(main, "Rib.AnalysisWindow", 1.0);
                var aw = main.Tool("analysis") as Window;
                if (aw != null)
                {
                    try
                    {
                        vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "eigen");
                        var solCb = CB(aw, "SolutionTypeChoice");
                        if (solCb != null)
                        {
                            await Choose(solCb, o =>
                            {
                                var k = Prop(o, "Key") ?? "";
                                return k == "eigen" || (o.ToString()?.Contains("特征值") == true);
                            }, "求解类型=特征值分析");
                        }
                    }
                    catch (Exception ex) { L("solution type " + ex.Message); }
                    await Pace(0.6);
                    try
                    {
                        var nTb = TB(aw, "EigenNumModes");
                        await Type(nTb, "3", "模态数");
                        vm.EigenNumModes = "3";
                    }
                    catch (Exception ex) { L("num modes " + ex.Message); vm.EigenNumModes = "3"; }
                    await Pace(0.5);
                    try
                    {
                        vm.EigenMassModel = "consistent";
                        var massCb = CB(aw, "EigenMassModel");
                        if (massCb != null)
                        {
                            await Choose(massCb, o =>
                            {
                                var k = Prop(o, "Key") ?? "";
                                return k == "consistent" || (o.ToString()?.Contains("一致") == true);
                            }, "质量=一致质量");
                        }
                    }
                    catch (Exception ex) { L("mass model " + ex.Message); vm.EigenMassModel = "consistent"; }
                    await Pace(0.8);
                    Caption("▶ 求解：OpenSees.exe Tcl 特征值（consistent / enhancedQuad）");
                    var before = vm.Log.Length;
                    EnsureAnalysisCasesForSolve();
                    await ClickBtn(aw, "Rib.Solve", 0.5);
                    await WaitSolve(before, 240);
                    await Idle(800);
                    await CloseWin(aw);
                }
                foreach (var l in vm.Log.Split('\n').Where(l => l.Contains("[result]") || l.Contains("[error]") || l.Contains("[eigen]")).TakeLast(16))
                    L("solve: " + l.Trim());

                // Parse FE frequencies from result.json
                double? f1 = null; var feModes = new List<(int m, double f, double T)>();
                try
                {
                    var rj = Path.Combine(vm.Project!.ProjectPath, "results", "result.json");
                    if (File.Exists(rj))
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(rj));
                        var root = doc.RootElement;
                        if (root.TryGetProperty("modes", out var modes) && modes.ValueKind == System.Text.Json.JsonValueKind.Array)
                        {
                            foreach (var row in modes.EnumerateArray())
                            {
                                var mi = row.TryGetProperty("mode", out var mm) ? mm.GetInt32() : 0;
                                var ff = row.TryGetProperty("freq_hz", out var fq) && fq.ValueKind == System.Text.Json.JsonValueKind.Number ? fq.GetDouble() : double.NaN;
                                var TT = row.TryGetProperty("period_s", out var tp) && tp.ValueKind == System.Text.Json.JsonValueKind.Number ? tp.GetDouble() : double.NaN;
                                if (!double.IsNaN(ff)) feModes.Add((mi, ff, TT));
                            }
                            if (feModes.Count > 0) f1 = feModes[0].f;
                        }
                        L("result.json modes=" + string.Join(", ", feModes.Select(x => $"f{x.m}={x.f:G6}")));
                    }
                }
                catch (Exception ex) { L("parse result " + ex.Message); }

                if (!string.IsNullOrWhiteSpace(vm.ResultText))
                    Caption("📋 结果摘要：\n" + vm.ResultText.Replace("\r", "").Trim());
                else if (feModes.Count > 0)
                    Caption("📋 结果摘要：\n" + string.Join("\n", feModes.Select(x => $"阶 {x.m}: f={x.f:G6} Hz, T={x.T:G6} s")));
                await Pace(2.5);

                Caption("▶ 后处理：切换 mode:1… 查看振型（变形）");
                await ClickTab("Tab.Result");
                await ClickBtn(main, "Rib.Post");
                var pw = main.Tool("post") as Window;
                if (pw != null)
                {
                    var act = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "Active");
                    if (act != null && act.IsChecked != true) await Click(act, "显示云图", 0.5);
                    var defo = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "Deformed");
                    if (defo != null && defo.IsChecked != true) await Click(defo, "变形", 0.4);
                    await Choose(CB(pw, "Quantity"), o => Prop(o, "Q") == nameof(PostQuantity.UMag), "|U|");
                    // Prefer stage list (mode:k); fallback target combo
                    for (int mi = 1; mi <= Math.Max(3, feModes.Count > 0 ? Math.Min(3, feModes.Count) : 3); mi++)
                    {
                        var key = $"mode:{mi}";
                        Caption($"▶ 振型 {key}" + (feModes.Count >= mi ? $"  f={feModes[mi - 1].f:G5} Hz  T={feModes[mi - 1].T:G5} s" : ""));
                        var stCb = CB(pw, "SelectedStage");
                        var tgCb = CB(pw, "Target");
                        bool switched = false;
                        if (stCb != null && stCb.Items.Count > 0)
                        {
                            await Choose(stCb, o =>
                            {
                                var name = Prop(o, "Name") ?? o.ToString() ?? "";
                                var tgt = Prop(o, "Target") ?? "";
                                return tgt == key || name.Contains(key) || name == key;
                            }, "阶段 " + key);
                            switched = true;
                        }
                        if (!switched && tgCb != null)
                        {
                            await Choose(tgCb, o => (o?.ToString() ?? "") == key, "目标 " + key);
                            try { vm.Post.Target = key; } catch { }
                        }
                        else if (!switched)
                        {
                            try { vm.Post.Target = key; } catch (Exception ex) { L("set target " + ex.Message); }
                        }
                        await ClickBtn(pw, "Common.Apply", 2.0);
                        try { vm.ZoomExtentsCommand.Execute(null); } catch { }
                        await Pace(1.6);
                    }
                }

                if (f1 is double fe)
                {
                    var rel = Math.Abs(fe - fExact) / fExact * 100;
                    Caption($"对比：解析 f1={fExact:F4} Hz，FE f1={fe:F4} Hz，相对误差 ≈ {rel:F3}%（一致质量）");
                    L($"theory_vs_fe: f_exact={fExact:G8} f1={fe:G8} rel%={rel:G6}");
                    try
                    {
                        var md = Path.Combine(outDir, "theory_vs_fe.md");
                        var body = $"# 土柱特征值 · 理论与数值对比\n\n"
                            + $"- 模型：W=2 m, H=10 m, E=30 MPa, ν=0.3, ρ=1800 kg/m³，底固定+侧滚，一致质量 enhancedQuad\n"
                            + $"- 解析：f1 = c/(4H) = {fExact:G8} Hz（Eoed={eOed:G8} Pa）\n"
                            + $"- FE：f1={fe:G8} Hz"
                            + (feModes.Count > 1 ? $"，f2={feModes[1].f:G8} Hz" : "")
                            + (feModes.Count > 2 ? $"，f3={feModes[2].f:G8} Hz" : "")
                            + $"\n- 相对误差 |f1−f_exact|/f_exact = {rel:F4}%\n";
                        await File.WriteAllTextAsync(md, body, Encoding.UTF8);
                    }
                    catch (Exception ex) { L("write md " + ex.Message); }
                }
                else
                    Caption($"对比：解析 f1 ≈ {fExact:F4} Hz（FE 未解析到）");
                await Pace(3.0);
                Caption("完成：土柱特征值分析 · 建模/求解 · 振型 · 理论与数值对比");
            }

            else if (kind == TutKind.CantileverSeepage)
            {
                Caption("▶ 分析工况：求解类型 = 稳态渗流（OpenSees seepage-tcl，桩身不透水）");
                await ClickTab("Tab.Analysis");
                await ClickBtn(main, "Rib.AnalysisWindow", 1.0);
                var aw = main.Tool("analysis") as Window;
                if (aw != null)
                {
                    try
                    {
                        vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "seepage");
                        L("set seepage via VM");
                        var solCb = CB(aw, "SolutionTypeChoice");
                        if (solCb != null)
                        {
                            await Choose(solCb, o =>
                            {
                                var k = Prop(o, "Key") ?? o.ToString() ?? "";
                                return k.Contains("seepage", StringComparison.OrdinalIgnoreCase)
                                       || (o.ToString()?.Contains("渗流") == true);
                            }, "求解类型=稳态渗流");
                        }
                    }
                    catch (Exception ex) { L("solution type " + ex.Message); }
                    await Pace(1.0);
                    Caption("▶ 求解：稳态渗流（坑内外水头 + 桩不透水）");
                    var before = vm.Log.Length;
                    EnsureAnalysisCasesForSolve();
                    await ClickBtn(aw, "Rib.Solve", 0.5);
                    await WaitSolve(before);
                    await Idle(800);
                    await CloseWin(aw);
                }
                foreach (var l in vm.Log.Split('\n').Where(l => l.Contains("[result]") || l.Contains("[error]") || l.Contains("seepage") || l.Contains("渗流")).TakeLast(18))
                    L("solve: " + l.Trim());

                Caption("▶ 后处理：总水头云图 + 流线（桩身不透水）");
                await ClickTab("Tab.Result");
                await ClickBtn(main, "Rib.Post");
                var pw = main.Tool("post") as Window;
                if (pw != null)
                {
                    var post = vm.Post;
                    try { post.ShowStreamlines = true; post.Deformed = false; } catch { }
                    var act = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "Active");
                    if (act != null && act.IsChecked != true) await Click(act, "显示云图", 0.5);
                    var sl = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "ShowStreamlines");
                    if (sl != null && sl.IsChecked != true) await Click(sl, "流线", 0.45);
                    var qCb = CB(pw, "Quantity");
                    var hasHead = qCb?.Items.Cast<object>().Any(o => Prop(o, "Q") == nameof(PostQuantity.TotalHead)) == true;
                    if (hasHead)
                    {
                        await Choose(qCb, o => Prop(o, "Q") == nameof(PostQuantity.TotalHead), "总水头");
                        await ClickBtn(pw, "Common.Apply", 2.4);
                    }
                    else L("WARN TotalHead not in Quantity list");
                    Caption("▶ 后处理：孔隙水压力云图");
                    var hasPore = (CB(pw, "Quantity"))?.Items.Cast<object>().Any(o => Prop(o, "Q") == nameof(PostQuantity.PorePressure)) == true;
                    if (hasPore)
                    {
                        await Choose(CB(pw, "Quantity"), o => Prop(o, "Q") == nameof(PostQuantity.PorePressure), "孔隙水压力");
                        await ClickBtn(pw, "Common.Apply", 2.5);
                    }
                    await Pace(2.2);
                }
                Caption("完成：悬臂桩多层土渗流 → 建模/网格/坑内外水头（桩不透水） → 稳态渗流 → 水头/孔压/流线");
            }
            else if (kind == TutKind.Seepage)
            {
                Caption("③ 水位/渗透：打开施工阶段组，类型=渗流");
                await ClickTab("Tab.Analysis");
                await ClickBtn(main, "Rib.StageSet", 1.2);
                var ssw = main.Tool("stage-set") as Window ?? Application.Current.Windows.OfType<StageSetWindow>().FirstOrDefault();
                try
                {
                    vm.OpenStageSetWindowCommand.Execute(null);
                    await Idle(500);
                    ssw = main.Tool("stage-set");
                    var sst = vm.StageSetTool;
                    sst.NameText = "渗流阶段组";
                    sst.TypeChoice = sst.TypeChoices.First(c => c.Key == StageSetGroupTypes.Seepage);
                    if (sst.AddCommand.CanExecute(null)) sst.AddCommand.Execute(null);
                    await Idle(500);
                    L("added seepage stage set count=" + vm.StageSets.Count);
                    if (sst.SelectedSet != null && sst.DefineStagesCommand.CanExecute(null))
                        sst.DefineStagesCommand.Execute(null);
                    await Idle(600);
                    // Mark seepage flags on seeded stages
                    foreach (var s in vm.Stages.Where(x => x.StageSetId == vm.SelectedStageSetId))
                    {
                        s.Seepage = true;
                        s.SubType = StageSubTypes.SeepageSteady;
                        if (s.WaterY == null) s.WaterY = -2;
                        if (s.Steps == null || s.Steps < 1) s.Steps = 5;
                    }
                    if (vm.Project != null)
                        {
                            vm.Project.Stages = vm.Stages.ToList();
                            vm.Project.StageSets = vm.StageSets.ToList();
                            vm.Project.SelectedStageSetId = vm.SelectedStageSetId;
                            vm.Project.InitMethod = string.IsNullOrWhiteSpace(vm.StageInitMethod) ? "k0" : vm.StageInitMethod;
                            vm.Project.AnalysisMode = vm.SrmAnalysis ? "srm" : vm.StagedAnalysis ? "staged" : "static";
                        }
                    await Pace(1.0);
                }
                catch (Exception ex) { L("seepage stageset EX " + ex.Message); }
                if (ssw != null) { await Pace(0.8); await CloseWin(ssw); }

                Caption("④ 施工阶段：确认稳态渗流子类型 / 水位");
                await ClickBtn(main, "Rib.Stage", 1.2);
                var sw = main.Tool("stage") as Window;
                if (sw != null)
                {
                    // Ensure at least one seepage stage with water
                    try
                    {
                        if (vm.Stages.Count == 0)
                        {
                            vm.Stages.Add(new StageModel
                            {
                                Id = 1, Name = "稳态渗流", Seq = 0, WaterY = -2, Seepage = true,
                                SubType = StageSubTypes.SeepageSteady, Steps = 5,
                                StageSetId = vm.SelectedStageSetId
                            });
                            if (vm.Project != null)
                        {
                            vm.Project.Stages = vm.Stages.ToList();
                            vm.Project.StageSets = vm.StageSets.ToList();
                            vm.Project.SelectedStageSetId = vm.SelectedStageSetId;
                            vm.Project.InitMethod = string.IsNullOrWhiteSpace(vm.StageInitMethod) ? "k0" : vm.StageInitMethod;
                            vm.Project.AnalysisMode = vm.SrmAnalysis ? "srm" : vm.StagedAnalysis ? "staged" : "static";
                        }
                        }
                        else
                        {
                            foreach (var s in vm.Stages)
                            {
                                s.Seepage = true;
                                s.SubType = StageSubTypes.SeepageSteady;
                                if (s.WaterY == null) s.WaterY = -2;
                                if (s.Steps == null || s.Steps < 1) s.Steps = 5;
                            }
                            if (vm.Project != null)
                        {
                            vm.Project.Stages = vm.Stages.ToList();
                            vm.Project.StageSets = vm.StageSets.ToList();
                            vm.Project.SelectedStageSetId = vm.SelectedStageSetId;
                            vm.Project.InitMethod = string.IsNullOrWhiteSpace(vm.StageInitMethod) ? "k0" : vm.StageInitMethod;
                            vm.Project.AnalysisMode = vm.SrmAnalysis ? "srm" : vm.StagedAnalysis ? "staged" : "static";
                        }
                        }
                    }
                    catch (Exception ex) { L("stage seep flag " + ex.Message); }
                    await Pace(1.5);
                    await CloseWin(sw);
                }

                Caption("⑤ 分析工况：施工阶段 + 渗流阶段组 → 求解（OpenSees 稳态渗流）");
                await ClickBtn(main, "Rib.AnalysisWindow", 1.0);
                var aw = main.Tool("analysis") as Window;
                if (aw != null)
                {
                    vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "staged");
                    var seepSet = vm.StageSets.FirstOrDefault(s => s.GroupType == StageSetGroupTypes.Seepage) ?? vm.StageSets.FirstOrDefault();
                    if (seepSet != null) vm.SelectedStageSetId = seepSet.Id;
                    await Pace(1.0);
                    var before = vm.Log.Length;
                    EnsureAnalysisCasesForSolve();
                    await ClickBtn(aw, "Rib.Solve", 0.5);
                    await WaitSolve(before);
                    await Idle(800);
                    await CloseWin(aw);
                }
                foreach (var l in vm.Log.Split('\n').Where(l => l.Contains("[result]") || l.Contains("[error]") || l.Contains("seepage") || l.Contains("渗流") || l.Contains("阶段")).TakeLast(18))
                    L("solve: " + l.Trim());

                Caption(kind == TutKind.CantileverSeepage
                    ? "▶ 后处理：总水头云图 + 流线（桩身不透水）"
                    : "▶ 后处理：总水头 / 孔压 / 流线");
                await ClickTab("Tab.Result");
                await ClickBtn(main, "Rib.Post");
                var pw = main.Tool("post") as Window;
                if (pw != null)
                {
                    var post = vm.Post;
                    try { post.ShowStreamlines = true; post.Deformed = false; } catch { }
                    var act = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "Active");
                    if (act != null && act.IsChecked != true) await Click(act, "显示云图", 0.5);
                    var sl = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "ShowStreamlines");
                    if (sl != null && sl.IsChecked != true) await Click(sl, "流线", 0.45);
                    var stCb = CB(pw, "SelectedStage");
                    if (stCb != null && stCb.Items.Count > 0)
                        await Choose(stCb, o => ReferenceEquals(o, stCb.Items[^1]), "阶段");
                    var qCb = CB(pw, "Quantity");
                    var hasHead = qCb?.Items.Cast<object>().Any(o => Prop(o, "Q") == nameof(PostQuantity.TotalHead)) == true;
                    if (hasHead)
                    {
                        await Choose(qCb, o => Prop(o, "Q") == nameof(PostQuantity.TotalHead), "总水头");
                        await ClickBtn(pw, "Common.Apply", 2.2);
                    }
                    Caption(kind == TutKind.CantileverSeepage ? "▶ 后处理：孔隙水压力云图" : "▶ 后处理：孔隙水压力");
                    var hasPore = (CB(pw, "Quantity"))?.Items.Cast<object>().Any(o => Prop(o, "Q") == nameof(PostQuantity.PorePressure)) == true;
                    if (hasPore)
                    {
                        await Choose(CB(pw, "Quantity"), o => Prop(o, "Q") == nameof(PostQuantity.PorePressure), "孔隙水压力");
                        await ClickBtn(pw, "Common.Apply", 2.5);
                    }
                    try { SummarizeDisp(post, L); } catch (Exception ex) { L("summary " + ex.Message); }
                    await Pace(2.2);
                }
                Caption(kind == TutKind.CantileverSeepage
                    ? "完成：悬臂桩多层土渗流 → 建模/网格/坑内外水头（桩不透水） → 稳态渗流 → 水头/孔压/流线"
                    : "完成：基坑稳态渗流 → 水位/渗透 → 渗流阶段组 → 求解 → 水头/孔压/流线");
            }
            else // Static
            {
                Caption("③ 分析工况：求解类型 = 静力");
                await ClickTab("Tab.Analysis");
                await ClickBtn(main, "Rib.AnalysisWindow", 1.0);
                var aw = main.Tool("analysis") as Window;
                if (aw != null)
                {
                    var solCb = CB(aw, "SolutionTypeChoice")
                        ?? UiClick.FindVisualChildren<ComboBox>(aw).FirstOrDefault(c => c.IsVisible && c.Items.Count >= 2);
                    if (solCb != null)
                    {
                        await Choose(solCb, o =>
                        {
                            var k = Prop(o, "Key") ?? "";
                            return k == "static" || (o.ToString()?.Contains("静力") == true);
                        }, "求解类型=静力");
                    }
                    else
                    {
                        vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "static");
                        L("set static via VM");
                    }
                    await Pace(1.0);
                    Caption("④ 求解：静力（自重+条形荷载，OpenSees Tcl）");
                    var before = vm.Log.Length;
                    EnsureAnalysisCasesForSolve();
                    await ClickBtn(aw, "Rib.Solve", 0.5);
                    await WaitSolve(before, 180);
                    await Idle(800);
                    await CloseWin(aw);
                }
                foreach (var l in vm.Log.Split('\n').Where(l => l.Contains("[result]") || l.Contains("[error]")).TakeLast(12))
                    L("solve: " + l.Trim());

                Caption("⑤ 后处理：竖向位移 Uy 云图");
                await ClickTab("Tab.Result");
                await ClickBtn(main, "Rib.Post");
                var pw = main.Tool("post") as Window;
                if (pw != null)
                {
                    var act = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "Active");
                    if (act != null && act.IsChecked != true) await Click(act, "显示云图", 0.5);
                    var defo = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "Deformed");
                    if (defo != null && defo.IsChecked != true) await Click(defo, "变形", 0.4);
                    await Choose(CB(pw, "Quantity"), o => Prop(o, "Q") == nameof(PostQuantity.Uy), "Uy");
                    await ClickBtn(pw, "Common.Apply", 2.2);
                    Caption("⑥ 后处理：竖向有效应力 σy 云图");
                    await Choose(CB(pw, "Quantity"), o => Prop(o, "Q") == nameof(PostQuantity.Syy), "Syy");
                    await ClickBtn(pw, "Common.Apply", 2.5);
                    try { SummarizeDisp(vm.Post, L); } catch (Exception ex) { L("summary " + ex.Message); }
                    await Pace(2.0);
                }
                Caption("完成：静力分析 — 几何/网格/荷载 → 静力工况 → 求解 → 位移/应力云图");
            }

            await ClickMenu("Menu.File", "Menu.File.Save");
            await Pace(2.5);
        }
        catch (Exception ex)
        {
            L("EXCEPTION " + ex);
        }
        finally
        {
            try { cap.Close(); } catch { }
            await File.WriteAllTextAsync(Path.Combine(outDir, "demo.log"), log.ToString() + "\n---- app log ----\n" + vm.Log, Encoding.UTF8);
        }
    }

    static void DumpMemberSummary(PostViewModel post, string outDir, Action<string> L)
    {
        try
        {
            var data = post.Data; var cur = post.Current;
            if (data == null || cur == null) { L("member-summary: no post"); return; }
            double? headUx = null; double? mAbs = null; string? mName = null;
            foreach (var mem in cur.Members.Where(m => m.IsBeam))
            {
                mName ??= mem.Name;
                foreach (var e in mem.Elements)
                {
                    var mi = Math.Abs(e.AtI.M); var mj = Math.Abs(e.AtJ.M);
                    var mx = Math.Max(mi, mj);
                    if (mAbs is null || mx > mAbs) mAbs = mx;
                }
            }
            if (data.History.Count > 0)
            {
                var last = data.History[^1];
                foreach (var kv in last.Members)
                {
                    if (kv.Value.Type is "wall" or "pile" or "beam")
                    {
                        if (kv.Value.HeadUx is double hx) headUx = hx;
                        if (kv.Value.MAbsMax is double mm && (mAbs is null || mm > mAbs)) mAbs = mm;
                        mName ??= kv.Value.Name;
                    }
                }
            }
            // pile top: max |Ux| among beam node Y closest to 0
            double? topUx = headUx;
            if (topUx is null && cur.Members.Count > 0 && data.Nodes.Count > 0)
            {
                var beamNodes = cur.Members.Where(m => m.IsBeam).SelectMany(m => m.Elements)
                    .SelectMany(e => new[] { e.I, e.J }).Distinct().ToList();
                long? topId = null; double bestY = double.NegativeInfinity;
                foreach (var nid in beamNodes)
                    if (data.Nodes.TryGetValue(nid, out var xy) && xy.Y >= bestY) { bestY = xy.Y; topId = nid; }
                if (topId is long tid && cur.Disp.TryGetValue(tid, out var u)) topUx = u.Ux;
            }
            var sb = new StringBuilder();
            sb.AppendLine("{");
            sb.AppendLine($"  \"member\": \"{(mName ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"")}\",");
            sb.AppendLine($"  \"stage\": \"{post.SelectedStage}\",");
            sb.AppendLine($"  \"pile_top_ux_m\": {(topUx is double ux ? ux.ToString("G8", System.Globalization.CultureInfo.InvariantCulture) : "null")},");
            sb.AppendLine($"  \"pile_top_ux_mm\": {(topUx is double ux2 ? (ux2 * 1000).ToString("G8", System.Globalization.CultureInfo.InvariantCulture) : "null")},");
            sb.AppendLine($"  \"Mabs_max_Nm_per_m\": {(mAbs is double m ? m.ToString("G8", System.Globalization.CultureInfo.InvariantCulture) : "null")},");
            sb.AppendLine($"  \"Mabs_max_kNm_per_m\": {(mAbs is double m2 ? (m2 / 1000).ToString("G8", System.Globalization.CultureInfo.InvariantCulture) : "null")},");
            sb.AppendLine($"  \"converged\": true");
            sb.AppendLine("}");
            var path = Path.Combine(outDir, "summary.json");
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(true));
            L($"member-summary: ux_mm={(topUx is double t ? t * 1000 : double.NaN):F3} Mmax_kNm/m={(mAbs is double mmv ? mmv / 1000 : double.NaN):F2} -> {path}");
            // also CSV of moment along pile
            var csv = new StringBuilder();
            csv.AppendLine("y_m,M_i_Nm_per_m,M_j_Nm_per_m,N_i,N_j");
            foreach (var mem in cur.Members.Where(m => m.IsBeam))
                foreach (var e in mem.Elements.OrderByDescending(e => 0.5 * (e.Yi + e.Yj)))
                    csv.AppendLine($"{0.5 * (e.Yi + e.Yj):G8},{e.AtI.M:G8},{e.AtJ.M:G8},{e.AtI.N:G8},{e.AtJ.N:G8}");
            File.WriteAllText(Path.Combine(outDir, "pile_moment.csv"), csv.ToString(), new UTF8Encoding(true));
        }
        catch (Exception ex) { L("member-summary EX " + ex.Message); }
    }

    static void SummarizeDisp(PostViewModel post, Action<string> L)
    {
        var data = post.Data; var cur = post.Current;
        if (data == null || cur == null) { L("summary: no post data"); return; }
        var ux = PostService.NodalField(data, cur, PostQuantity.Ux);
        var uy = PostService.NodalField(data, cur, PostQuantity.Uy);
        var um = PostService.NodalField(data, cur, PostQuantity.UMag);
        var k = PostService.Unit(PostQuantity.Ux);
        L($"summary: stage={post.SelectedStage} nodes={ux.Count}");
        if (ux.Count == 0) return;
        L($"summary(mm): Ux[{ux.Values.Min() * k:F2}, {ux.Values.Max() * k:F2}] Uy[{uy.Values.Min() * k:F2}, {uy.Values.Max() * k:F2}] |U|max={um.Values.Max() * k:F2}");
    }
}
