using System.IO;
using System.Windows;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App;

/// <summary>
/// 启动参数（自动化验收用，走与菜单相同的 ViewModel 命令）：
///   --new-empty &lt;dir&gt;  新建空工程（画线验收）
///   --new-rect &lt;dir&gt;   新建矩形自重工程
///   --open &lt;dir|db&gt;     打开工程
///   --dxf &lt;file&gt;       导入 DXF 并按默认用途应用（--dxf-sample 先生成示例 DXF）
///   --new-case &lt;name&gt; &lt;dir&gt;  新建验收算例 layered_slope | layered_flat_same | layered_flat_diff | hole
///   --new-case2 &lt;name&gt; &lt;dir&gt; 第 2 步算例 strip | hydro | spring | disp | combo
///   --params &lt;json&gt; &lt;dir&gt;  按算例参数 JSON 建工程（与界面同一剖分 / C# Tcl 求解）
///   --lc &lt;v&gt;          覆盖全局网格尺寸（重剖校核）
///   --target &lt;t&gt;      求解目标 all | case:N | combo:N
///   --all               另外逐工况/逐组合求解（results/cases.json）
///   --unstructured      算例强制非结构网格（不设 nx/ny）
///   --element-type quad|tri  覆盖网格单元类型
///   --mesh / --solve    剖分 / 求解
///   --dxf-lines &lt;file&gt; 导入 DXF，全部图层作为可编辑线（--dxf-line-sample 先生成示例）
///   --draw-script &lt;txt&gt; 执行画线/编辑脚本（见 MainViewModel.RunDrawScript）
///   --shot &lt;png&gt;       完成后把主窗口截图保存为 PNG
///   --exit              完成后退出（退出码 0=成功）
///   --lang zh-CN|en-US  覆盖界面语言（亦写入偏好）
///   --about-shot <dir>  Show About dialog, save PNG (zh/en) under dir, then continue
///   --ui-audit <dir>  实机逐窗 Show 并截图到目录（sizes.tsv + png）
///   --button-audit <dir>  live Invoke each ribbon/menu/dialog button; screenshots under dir
///   --worktab-height-audit <dir>  切换 WorkTab 测量顶部工具区高度是否恒定
///   --pit-gui-e2e <dir>  实机基坑全流程：建模命令 + Show 主窗/对话框截图。
///   --water-set-demo <dir>  水位设置实机演示：区域水位/测压线/阶段水位/渗流/材料k
///   --pile-pit-demo <dir> [--pace ms] [--soil mc|hs]  悬臂桩基坑实机演示（可见 GUI 逐步操作）
///   --pile-pit-hs-demo <dir> [--pace ms]  同上，土体本构为硬化土（与 --pile-pit-demo --soil hs 等价）
///   --pile-anchor-demo <dir> [--pace ms] [--soil mc|hs]  桩锚支护基坑（两道预应力锚杆）实机演示
///   --pile-anchor-hs-demo <dir> [--pace ms]  同上，土体本构为硬化土（与 --pile-anchor-demo --soil hs 等价）
///   --foundation-beam-demo <dir> [--pace ms]  地基梁算例实机演示（载参→剖分/求解/后处理，录屏用）
///   --tut-double-row <dir> [--pace ms] [--tut-script path]  教程：双排桩施工阶段
///   --tut-seepage <dir> [--pace ms] [--tut-script path]  教程：基坑稳态渗流
///   --tut-cantilever-seepage <dir> [--pace ms] [--tut-script path]  教程：悬臂桩多层土稳态渗流
///   --tut-static <dir> [--pace ms] [--tut-script path]  教程：静力分析
///   --tut-mmc-backfill|--tut-mmc-cantilever|--tut-mmc-pile-strut <dir>  MMC 三算例实机教程
///   --pit-click-e2e <dir>  基坑真点击 E2E：UIA Invoke 可见按钮/菜单/对话框（非仅 Execute）
///   --geom-button-audit <dir>  几何按钮真点击审计（UIA Invoke + 视口点选/拖框，截图）
///   --mesh-button-audit <dir>  网格按钮真点击审计（UIA Invoke + 视口点选/框选，截图）
///   --bc-load-button-audit <dir>  边界/荷载按钮真点击审计（UIA Invoke + 视口点选/框选，截图）
///   --stage-case-gui-audit <dir>  施工阶段/分析工况 GUI 实机点查（UIA + 截图）
///   --geom-mesh-gui-audit2 <dir>  几何/网格 GUI 深挖（对话框参数/异常路径/布局文案）
///   --bound-fe-align-audit <dir>  bound pick vertex/node/line FE glyph align (screenshots)
///   --disp-glyph-audit <dir>  JK01 displacement/BC/load/head glyph scale screenshots
///   --fe-mesh-gate-audit <dir>  无网格门禁+JK01边界入口实机点击（需 --open JK01）
///   --pick-unify-audit <dir>  拾取语义统一（顶点/节点/线，几何/网格/属性/结构/阶段）
///   --bc-select-audit <dir>  边界/荷载目标选择工作流实机点选（过滤器联动/已选择/适用/确定）
///   --line-spring-gui-audit <dir>  六个边界小窗实机点击（左上角、线弹性 kh/kv、视口点选、Tcl）
///   --batch-mesh-gui-audit <dir>  GTS分批剖分点选（两面相邻、共享边共节点）
/// </summary>
public partial class App : Application
{
    private async void Application_Startup(object sender, StartupEventArgs e)
    {
        MainViewModel? vm = null;
        try
        {
        RuntimeBootstrap.Apply();
        Loc.Initialize();
        ProjectSaveHotkey.Register();
        BindingCommit.Register();

        // 任何未处理异常：写日志 + 提示，致命系统异常不吞掉（自动化模式下照常写 --log 并以 1 退出）
        DispatcherUnhandledException += (_, ex) =>
        {
            var isFatal = ex.Exception is OutOfMemoryException or StackOverflowException or AccessViolationException;
            try
            {
                vm?.AppendLog(Loc.Get("Err.Unhandled", ex.Exception.GetType().Name, ex.Exception.Message));
                if (!isFatal && vm is not { Headless: true })
                    MessageBox.Show(ex.Exception.Message, Loc.Get("Err.App"), MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch { /* 异常处理器自身不能再抛 */ }
            if (!isFatal)
                ex.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            try
            {
                var err = ex.ExceptionObject as Exception;
                vm?.AppendLog(Loc.Get("Err.Unhandled", err?.GetType().Name ?? "Unhandled", err?.Message ?? ex.ExceptionObject?.ToString() ?? ""));
            }
            catch { }
        };
        TaskScheduler.UnobservedTaskException += (_, ex) =>
        {
            try
            {
                vm?.AppendLog(Loc.Get("Err.Unhandled", ex.Exception.GetType().Name, ex.Exception.GetBaseException().Message));
                ex.SetObserved();
            }
            catch { }
        };

        vm = new MainViewModel();
        var args = e.Args.ToList();
        string? Arg(string k) { var i = args.IndexOf(k); return i >= 0 && i + 1 < args.Count ? args[i + 1] : null; }
        bool automate = args.Count > 0;
        vm.Headless = args.Contains("--exit");
        if (Arg("--lang") is string lang) Loc.SetCulture(lang, persist: false);

        var window = new MainWindow(vm);
        window.Show();

                if (!automate)
        {
            // 启动保持「未就绪」：不自动建未命名空工程；须新建（或打开）成功后才解锁建模。
            vm.StatusText = Loc.Get("Status.NeedProject");
            vm.AppendLog("[ready] " + Loc.Get("Status.NeedProject"));
            return;
        }

        try
        {
            if (Arg("--new-empty") is string ne) vm.CreateEmptyProject(Path.GetFullPath(ne));
            if (Arg("--new-rect") is string nr) vm.CreateRectGravityProject(Path.GetFullPath(nr));
            var ci = args.IndexOf("--new-case");
            if (ci >= 0 && ci + 2 < args.Count) vm.CreateCaseProject(args[ci + 1], Path.GetFullPath(args[ci + 2]), args.Contains("--unstructured"));
            var c2 = args.IndexOf("--new-case2");
            if (c2 >= 0 && c2 + 2 < args.Count) vm.CreateStep2Case(args[c2 + 1], Path.GetFullPath(args[c2 + 2]));
            var prm = args.IndexOf("--params");
            if (prm >= 0 && prm + 2 < args.Count)
                vm.LoadExampleParams(Path.GetFullPath(args[prm + 1]), Path.GetFullPath(args[prm + 2]));
            if (Arg("--open") is string op) vm.LoadFromPath(Path.GetFullPath(op));
            if (Arg("--dxf-sample") is string ds) DxfImportService.WriteSample(ds);
            if (Arg("--dxf") is string dx)
            {
                if (args.Contains("--dxf-replace")) vm.Regions.Clear();
                vm.ImportDxfAuto(Path.GetFullPath(dx));
            }
            if (Arg("--dxf-line-sample") is string dls) DxfImportService.WriteLineSample(dls);
            if (Arg("--dxf-lines") is string dl) vm.ImportDxfAsLines(Path.GetFullPath(dl));
            if (Arg("--draw-script") is string dsc)
            {
                await window.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                await vm.RunDrawScript(Path.GetFullPath(dsc));
            }
            if (Arg("--element-type") is string et) vm.SetElementType(et);
            if (Arg("--lc") is string lcs)
            {
                if (double.TryParse(lcs, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var lc) && double.IsFinite(lc))
                    vm.SetMeshSize(lc);
                else vm.AppendLog(Loc.Get("Err.NotNum", "--lc", lcs));
            }
            if (Arg("--target") is string tg) vm.SolveTarget = tg;
            if (args.Contains("--all")) vm.SolveAllCases = true;
            await vm.RunRequestedAnalysisAsync(args.Contains("--mesh"), args.Contains("--solve"));
            if (args.Contains("--post"))
            {
                vm.ApplyPostArgs(Arg, args.Contains);
                if (args.Contains("--post-window")) window.ShowTool("post");
            }
            if (Arg("--about-shot") is string aboutShotDir)
            {
                var dir = Path.GetFullPath(aboutShotDir);
                Directory.CreateDirectory(dir);
                async Task ShotAbout(string culture, string fileName)
                {
                    Loc.SetCulture(culture, persist: false);
                    var about = new AboutWindow(MainViewModel.AppVersion, "about-shot")
                    {
                        Owner = window,
                        WindowStartupLocation = WindowStartupLocation.CenterOwner
                    };
                    about.Show();
                    about.Activate();
                    for (var i = 0; i < 8; i++)
                    {
                        await Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
                        await Task.Delay(40);
                    }
                    about.UpdateLayout();
                    await WindowCapture.SaveAsync(about, Path.Combine(dir, fileName));
                    about.Close();
                    await Task.Delay(80);
                }
                await ShotAbout("zh-CN", "19-about-zh.png");
                await ShotAbout("en-US", "19-about-en.png");
                vm.AppendLog($"[about-shot] done -> {dir}");
            }
#if DEBUG
            if (Arg("--ui-audit") is string auditDir)
            {
                if (vm.Project == null) vm.CreateUntitledProject();
                await UiWindowAudit.RunAsync(window, vm, Path.GetFullPath(auditDir));
            }
            if (Arg("--button-audit") is string btnAuditDir)
            {
                // Do NOT pre-create project: gate phase requires Project==null.
                await UiButtonAudit.RunAsync(window, vm, Path.GetFullPath(btnAuditDir));
            }
            if (Arg("--worktab-height-audit") is string wtHDir)
            {
                if (vm.Project == null) vm.CreateUntitledProject();
                await UiWorkTabHeightAudit.RunAsync(window, vm, Path.GetFullPath(wtHDir));
            }
            if (Arg("--pit-gui-e2e") is string pitGuiDir)
            {
                if (vm.Project == null) vm.CreateUntitledProject();
                await UiPitGuiE2E.RunAsync(window, vm, Path.GetFullPath(pitGuiDir));
            }
            if (Arg("--pit-click-e2e") is string pitClickDir)
            {
                // Do NOT pre-create project: step 01 clicks File > New.
                await UiPitClickE2E.RunAsync(window, vm, Path.GetFullPath(pitClickDir));
            }
                        if (Arg("--geom-button-audit") is string geomAuditDir)
            {
                // Do NOT pre-create project: gate + File>New real click.
                await UiGeomButtonAudit.RunAsync(window, vm, Path.GetFullPath(geomAuditDir));
            }
            if (Arg("--mesh-button-audit") is string meshAuditDir)
            {
                // Do NOT pre-create project: gate + File>New real click.
                await UiMeshButtonAudit.RunAsync(window, vm, Path.GetFullPath(meshAuditDir));
            }
            if (Arg("--bc-load-button-audit") is string bcLoadAuditDir)
            {
                // Do NOT pre-create project: gate + File>New real click.
                await UiBcLoadButtonAudit.RunAsync(window, vm, Path.GetFullPath(bcLoadAuditDir));
            }
                        if (Arg("--stage-case-gui-audit") is string stageCaseDir)
            {
                // 不预建工程：A00 测 RequireProject 早退；随后真点新建
                await UiStageCaseGuiAudit.RunAsync(window, vm, Path.GetFullPath(stageCaseDir));
            }
            if (Arg("--stage-set-gui-audit") is string stageSetDir)
            {
                await UiStageSetGuiAudit.RunAsync(window, vm, Path.GetFullPath(stageSetDir));
            }
            if (Arg("--analysis-types-smoke") is string anTypesDir)
            {
                await UiAnalysisTypesSmoke.RunAsync(window, vm, Path.GetFullPath(anTypesDir));
            }
            if (Arg("--today-gui-verify") is string todayVerifyDir)
            {
                await UiTodayGuiVerify.RunAsync(window, vm, Path.GetFullPath(todayVerifyDir));
            }
            if (Arg("--tree-color-rename-verify") is string treeColorDir)
            {
                await UiTreeColorRenameVerify.RunAsync(window, vm, Path.GetFullPath(treeColorDir));
            }
            if (Arg("--geom-mesh-gui-audit2") is string gmAudit2Dir)
            {
                // Do NOT pre-create project: gate + File>New real click.
                await UiGeomMeshGuiAudit2.RunAsync(window, vm, Path.GetFullPath(gmAudit2Dir));
            }
            if (Arg("--batch-mesh-gui-audit") is string batchMeshDir)
            {
                await UiBatchMeshGuiAudit.RunAsync(window, vm, Path.GetFullPath(batchMeshDir));
            }
            if (Arg("--pick-unify-audit") is string pickUnifyDir)
            {
                await UiPickUnifyAudit.RunAsync(window, vm, Path.GetFullPath(pickUnifyDir));
            }
            if (Arg("--bc-select-audit") is string bcSelectDir)
            {
                await UiBcSelectWorkflowAudit.RunAsync(window, vm, Path.GetFullPath(bcSelectDir));
            }
            if (Arg("--today-acceptance") is string todayAccDir)
            {
                await UiTodayAcceptanceAudit.RunAsync(window, vm, Path.GetFullPath(todayAccDir));
            }
            if (Arg("--bound-full") is string boundFullDir)
            {
                await UiBoundFullAudit.RunAsync(window, vm, Path.GetFullPath(boundFullDir));
            }
            if (Arg("--mesh-full") is string meshFullDir)
            {
                await UiMeshFullAudit.RunAsync(window, vm, Path.GetFullPath(meshFullDir));
            }
            if (Arg("--bc-all-select-audit") is string bcAllSelectDir)
            {
                var paceBcAll = int.TryParse(Arg("--pace"), out var pvBcAll) ? pvBcAll : 700;
                await UiBcAllSelectAudit.RunAsync(window, vm, Path.GetFullPath(bcAllSelectDir), paceBcAll);
            }
            if (Arg("--jk01-trial") is string jk01TrialDir)
            {
                var paceJk = int.TryParse(Arg("--pace"), out var pvJk) ? pvJk : 900;
                await UiJk01TrialDemo.RunAsync(window, vm, Path.GetFullPath(jk01TrialDir), paceJk);
            }
            if (Arg("--fe-mesh-gate-audit") is string feMeshGateDir)
            {
                await UiFeMeshGateAudit.RunAsync(window, vm, Path.GetFullPath(feMeshGateDir));
            }
            if (Arg("--bound-fe-align-audit") is string boundFeAlignDir)
            {
                await UiBoundFeAlignAudit.RunAsync(window, vm, Path.GetFullPath(boundFeAlignDir));
            }
            if (Arg("--disp-glyph-audit") is string dispGlyphDir)
            {
                await UiDispGlyphAudit.RunAsync(window, vm, Path.GetFullPath(dispGlyphDir));
            }
            if (Arg("--line-spring-gui-audit") is string lineSpringDir)
            {
                await UiLineSpringGuiAudit.RunAsync(window, vm, Path.GetFullPath(lineSpringDir));
            }

            if (Arg("--water-set-demo") is string waterSetDir)
            {
                // 水位设置：勿预建工程，步骤 01 点菜单新建
                await UiWaterSetDemo.RunAsync(window, vm, Path.GetFullPath(waterSetDir));
            }
                        if (Arg("--pile-pit-demo") is string demoDir)
            {
                // 悬臂桩基坑实机演示：不预建工程，步骤 01 菜单新建；--soil hs 则四层土用硬化土
                var pace = int.TryParse(Arg("--pace"), out var pv) ? pv : 1300;
                var soil = Arg("--soil") ?? "mc";
                await UiPilePitDemo.RunAsync(window, vm, Path.GetFullPath(demoDir), pace, soil);
            }
            if (Arg("--pile-pit-hs-demo") is string hsDemoDir)
            {
                var paceHs = int.TryParse(Arg("--pace"), out var pvh) ? pvh : 1300;
                await UiPilePitDemo.RunAsync(window, vm, Path.GetFullPath(hsDemoDir), paceHs, "hs");
            }
            if (Arg("--pile-anchor-demo") is string anchorDir)
            {
                // 桩锚支护基坑实机演示：不预建工程，步骤 01 菜单新建；--soil hs 则四层土用硬化土
                var paceA = int.TryParse(Arg("--pace"), out var pva) ? pva : 1300;
                var soilA = Arg("--soil") ?? "mc";
                await UiPileAnchorDemo.RunAsync(window, vm, Path.GetFullPath(anchorDir), paceA, soilA);
            }
            if (Arg("--pile-anchor-hs-demo") is string anchorHsDir)
            {
                var paceAh = int.TryParse(Arg("--pace"), out var pvah) ? pvah : 1300;
                await UiPileAnchorDemo.RunAsync(window, vm, Path.GetFullPath(anchorHsDir), paceAh, "hs");
            }
            if (Arg("--foundation-beam-demo") is string fbDemoDir)
            {
                var paceFb = int.TryParse(Arg("--pace"), out var pfb) ? pfb : 1000;
                await UiFoundationBeamPsDemo.RunAsync(window, vm, Path.GetFullPath(fbDemoDir), paceFb);
            }
            if (Arg("--tut-double-row") is string tutDr)
            {
                var pace = int.TryParse(Arg("--pace"), out var pv2) ? pv2 : 1100;
                await UiTutorialVideos.RunDoubleRowAsync(window, vm, Path.GetFullPath(tutDr), pace, Arg("--tut-script"));
            }
            if (Arg("--tut-seepage") is string tutSp)
            {
                var pace = int.TryParse(Arg("--pace"), out var pv3) ? pv3 : 1100;
                await UiTutorialVideos.RunSeepageAsync(window, vm, Path.GetFullPath(tutSp), pace, Arg("--tut-script"));
            }
                                    if (Arg("--tut-cantilever-seepage") is string tutCs)
            {
                var paceCs = int.TryParse(Arg("--pace"), out var pcs) ? pcs : 900;
                await UiTutorialVideos.RunCantileverSeepageAsync(window, vm, Path.GetFullPath(tutCs), paceCs, Arg("--tut-script"));
            }
if (Arg("--tut-static") is string tutSt)
            {
                var pace = int.TryParse(Arg("--pace"), out var pv4) ? pv4 : 1100;
                await UiTutorialVideos.RunStaticAsync(window, vm, Path.GetFullPath(tutSt), pace, Arg("--tut-script"));
            }
            if (Arg("--tut-mmc-backfill") is string tutMb)
            {
                var paceMb = int.TryParse(Arg("--pace"), out var pb) ? pb : 1100;
                await UiTutorialVideos.RunMmcBackfillAsync(window, vm, Path.GetFullPath(tutMb), paceMb, Arg("--tut-script"));
            }
            if (Arg("--tut-mmc-cantilever") is string tutMc)
            {
                var paceMc = int.TryParse(Arg("--pace"), out var pc) ? pc : 1100;
                await UiTutorialVideos.RunMmcCantileverAsync(window, vm, Path.GetFullPath(tutMc), paceMc, Arg("--tut-script"));
            }
            if (Arg("--tut-mmc-pile-strut") is string tutMp)
            {
                var paceMp = int.TryParse(Arg("--pace"), out var pp) ? pp : 1100;
                await UiTutorialVideos.RunMmcPileStrutAsync(window, vm, Path.GetFullPath(tutMp), paceMp, Arg("--tut-script"));
            }
            if (Arg("--tut-dam-seepage") is string tutDam)
            {
                var paceDam = int.TryParse(Arg("--pace"), out var pd) ? pd : 900;
                await UiTutorialVideos.RunDamSeepageAsync(window, vm, Path.GetFullPath(tutDam), paceDam, Arg("--tut-script"));
            }
            if (Arg("--tut-slope-srm") is string tutSrm)
            {
                var paceSrm = int.TryParse(Arg("--pace"), out var ps) ? ps : 900;
                await UiTutorialVideos.RunSlopeSrmAsync(window, vm, Path.GetFullPath(tutSrm), paceSrm, Arg("--tut-script"));
            }
            if (Arg("--tut-slope-cut-seepage") is string tutScs)
            {
                var paceScs = int.TryParse(Arg("--pace"), out var pscs) ? pscs : 900;
                await UiTutorialVideos.RunSlopeCutSeepageAsync(window, vm, Path.GetFullPath(tutScs), paceScs, Arg("--tut-script"));
            }
            if (Arg("--tut-rect-gravity") is string tutRg)
            {
                var paceRg = int.TryParse(Arg("--pace"), out var pr) ? pr : 900;
                await UiTutorialVideos.RunRectGravityAsync(window, vm, Path.GetFullPath(tutRg), paceRg, Arg("--tut-script"));
            }
            if (Arg("--tut-boussinesq") is string tutBq)
            {
                var paceBq = int.TryParse(Arg("--pace"), out var pbq) ? pbq : 900;
                await UiTutorialVideos.RunBoussinesqAsync(window, vm, Path.GetFullPath(tutBq), paceBq, Arg("--tut-script"));
            }
            if (Arg("--tut-eigen") is string tutEg)
            {
                var paceEg = int.TryParse(Arg("--pace"), out var peg) ? peg : 900;
                await UiTutorialVideos.RunEigenAsync(window, vm, Path.GetFullPath(tutEg), paceEg, Arg("--tut-script"));
            }
#endif
if (Arg("--open-windows") is string ow) foreach (var n in ow.Split(',', StringSplitOptions.RemoveEmptyEntries)) window.ShowTool(n);
            if (args.Contains("--export-png")) { await WindowCapture.SaveAsync(window, Path.Combine(Path.GetTempPath(), "geo2d_warm.png")); vm.Post.ExportViewport(); }
            if (Arg("--shot") is string shot) await WindowCapture.SaveAsync(window, Path.GetFullPath(shot));
            if (Arg("--shot-window") is string sw)
            {   // --shot-window <post|mesh|struct> <png>
                var i = args.IndexOf("--shot-window");
                if (i < 0 || i + 2 >= args.Count)
                    vm.AppendLog(Loc.Get("Err.NotNum", "--shot-window", sw));
                else
                {
                    var tw = window.ShowTool(sw);
                    if (tw == null)
                        vm.AppendLog($"[shot-window] skipped removed tool: {sw}");
                    else
                        await WindowCapture.SaveAsync(tw, Path.GetFullPath(args[i + 2]));
                }
            }
        }
        catch (Exception ex)
        {
            vm.AppendLog(Loc.Get("Err.Auto", ex.GetType().Name, ex.Message));
        }
        if (Arg("--log") is string lg) File.WriteAllText(lg, vm.Log + "\n" + vm.ResultText);
        if (args.Contains("--exit"))
        {
            bool auditMode = Arg("--mesh-button-audit") != null || Arg("--geom-button-audit") != null || Arg("--button-audit") != null || Arg("--worktab-height-audit") != null || Arg("--bc-load-button-audit") != null || Arg("--stage-case-gui-audit") != null || Arg("--stage-set-gui-audit") != null || Arg("--today-gui-verify") != null || Arg("--geom-mesh-gui-audit2") != null || Arg("--pick-unify-audit") != null || Arg("--bc-select-audit") != null || Arg("--today-acceptance") != null || Arg("--bound-full") != null || Arg("--mesh-full") != null || Arg("--bc-all-select-audit") != null || Arg("--batch-mesh-gui-audit") != null || Arg("--bound-fe-align-audit") != null || Arg("--disp-glyph-audit") != null || Arg("--fe-mesh-gate-audit") != null || Arg("--line-spring-gui-audit") != null;
            bool fail = auditMode
                ? (vm.Log.Contains("[mesh-button-audit][error]") || vm.Log.Contains("[geom-button-audit][error]") || vm.Log.Contains("[button-audit][error]") || vm.Log.Contains("[worktab-height-audit][error]") || vm.Log.Contains("[bc-load-button-audit][error]") || vm.Log.Contains("[stage-case-gui-audit][issue]") || vm.Log.Contains("[stage-set-gui-audit][issue]") || vm.Log.Contains("[today-gui-verify][issue]") || vm.Log.Contains("[geom-mesh-gui-audit2][error]") || vm.Log.Contains("[pick-unify-audit][error]") || vm.Log.Contains("[bc-select-audit][error]") || vm.Log.Contains("[today-acceptance][issue]") || vm.Log.Contains("[bound-full][issue]") || vm.Log.Contains("[mesh-full][issue]") || vm.Log.Contains("[bc-all-select][error]") || vm.Log.Contains("[batch-mesh-gui-audit][error]") || vm.Log.Contains("[bound-fe-align-audit][error]") || vm.Log.Contains("[disp-glyph-audit][error]") || vm.Log.Contains("[fe-mesh-gate-audit][error]") || vm.Log.Contains("[line-spring-gui-audit][error]"))
                : vm.Log.Contains("[error]");
            Shutdown(fail ? 1 : 0);
        }
        }
        catch (Exception ex)
        {
            try { MessageBox.Show(ex.Message, "OpenStrata2D", MessageBoxButton.OK, MessageBoxImage.Error); }
            catch { /* 启动失败时界面可能尚未就绪 */ }
            Shutdown(1);
        }
    }
}
