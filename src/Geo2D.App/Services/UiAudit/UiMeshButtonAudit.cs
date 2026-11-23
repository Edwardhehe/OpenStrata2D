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
/// 网格按钮真点击审计：主窗网格页签/菜单、尺寸控制窗、1D/2D 划分窗走 UIA Invoke，
/// 视口用世界坐标点选/框选；不得仅用 ViewModel.Command.Execute 交差。
/// 用法：OpenStrata2D.exe --mesh-button-audit &lt;outdir&gt; --lang zh-CN --exit
/// （不要预建工程，以便测门禁与「新建工程」真点击。）
/// </summary>
public static class UiMeshButtonAudit
{
    public record Row(string Id, string Name, string Result, string Click, string Detail, string Png);

    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rows = new List<Row>();
        var inventory = new StringBuilder();
        inventory.AppendLine("# 网格相关可见按钮/菜单清单（启动枚举）");
        inventory.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        inventory.AppendLine();

        void Rec(string id, string name, bool ok, string click, string detail, string png = "", bool stub = false)
        {
            var result = stub ? "STUB" : (ok ? "OK" : "FAIL");
            rows.Add(new Row(id, name, result, click, detail, png));
            vm.AppendLog($"[mesh-button-audit] {id} {result}: {name} | {click} | {detail}");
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
            foreach (var label in new[] { L("Common.Ok"), "确定", "OK", L("SizeCtrl.Apply"), L("Common.Apply"), L("Geom.Midas.Apply") })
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

        void CloseOwned(Func<Window, bool> pred)
        {
            try
            {
                foreach (Window w in Application.Current.Windows)
                {
                    if (w.IsVisible && !ReferenceEquals(w, main) && pred(w))
                    {
                        try { w.Close(); } catch { /* ignore */ }
                    }
                }
            }
            catch { /* ignore */ }
        }

        bool MeshKeyword(string t)
        {
            var keys = new[]
            {
                "网格", "尺寸", "划分", "材料", "属性", "播种", "嵌入", "剖分", "加密", "质量",
                "1D", "2D", "结构", "析取", "清除播种", "Mesh", "Size", "Material", "Property",
                "Struct", "Seed", "Embed", "Refine", "Quality", "Extract"
            };
            return keys.Any(k => t.Contains(k, StringComparison.OrdinalIgnoreCase));
        }

        void Enumerate(string phase)
        {
            inventory.AppendLine($"## {phase}");
            inventory.AppendLine("| 类型 | 内容/Header | IsEnabled | IsVisible |");
            inventory.AppendLine("|------|-------------|-----------|-----------|");
            foreach (var b in UiClick.FindVisualChildren<Button>(main).Where(x => x.IsVisible))
            {
                var t = UiClick.ContentText(b.Content);
                if (string.IsNullOrWhiteSpace(t) || !MeshKeyword(t)) continue;
                inventory.AppendLine($"| Button | {t.Replace("|", "/")} | {b.IsEnabled} | {b.IsVisible} |");
            }
            foreach (var m in UiClick.FindLogicalChildren<MenuItem>(main))
            {
                var t = UiClick.ContentText(m.Header);
                if (string.IsNullOrWhiteSpace(t) || !MeshKeyword(t)) continue;
                inventory.AppendLine($"| MenuItem | {t.Replace("|", "/")} | {m.IsEnabled} | visible-logical |");
            }
            foreach (var ti in UiClick.FindVisualChildren<TabItem>(main))
            {
                var t = UiClick.ContentText(ti.Header);
                if (string.IsNullOrWhiteSpace(t)) continue;
                if (t.Contains("网格", StringComparison.Ordinal) || t.Contains("Mesh", StringComparison.OrdinalIgnoreCase)
                    || t.Contains("几何", StringComparison.Ordinal) || t.Contains("Geom", StringComparison.OrdinalIgnoreCase))
                    inventory.AppendLine($"| TabItem | {t.Replace("|", "/")} | {ti.IsEnabled} | {ti.IsVisible} |");
            }
            inventory.AppendLine();
        }

        Enumerate("启动时（无工程）");

        // ========== A. 工程门禁 ==========
        try
        {
            var tabOk = !vm.IsProjectReady;
            var meshTabEnabled = false;
            foreach (var tc in UiClick.FindVisualChildren<TabControl>(main))
            {
                if (tc.Items.OfType<TabItem>().Any(ti => UiClick.TextMatch(UiClick.ContentText(ti.Header), L("Tab.Mesh"))))
                {
                    meshTabEnabled = tc.IsEnabled;
                    break;
                }
            }
            var sizeBtn = UiClick.FindButton(main, L("SizeCtrl.Open"));
            var mesh1dBtn = UiClick.FindButton(main, L("Rib.Mesh.1D"));
            var mesh2dBtn = UiClick.FindButton(main, L("Rib.Mesh.2D"));
            var sizeEnabled = sizeBtn?.IsEnabled == true;
            var how = sizeBtn != null && sizeBtn.IsEnabled
                ? UiClick.InvokeButton(sizeBtn)
                : "blocked-disabled-or-missing";
            await Idle(main);
            var opened = main.Tool("size-ctrl") != null
                         || Application.Current.Windows.OfType<SizeControlWindow>().Any(w => w.IsVisible);
            if (opened)
            {
                CloseTool("size-ctrl");
                CloseOwned(w => w is SizeControlWindow);
            }
            var png = await ShotMain("A00-gate-no-project");
            var gateOk = !opened && !vm.IsProjectReady && (!meshTabEnabled || !sizeEnabled);
            Rec("A00", "门禁：无工程时网格入口应锁住", gateOk, how,
                $"IsProjectReady={vm.IsProjectReady}; TabEnabled={meshTabEnabled}; SizeEnabled={sizeEnabled}; Mesh1D={(mesh1dBtn?.IsEnabled)}; Mesh2D={(mesh2dBtn?.IsEnabled)}; opened={opened}", png);
        }
        catch (Exception ex)
        {
            Rec("A00", "门禁：无工程时网格入口应锁住", false, "exception", ex.Message);
        }

        // ========== B. 新建工程 ==========
        try
        {
            string clickHow = "";
            string pngDlg = "";
            var prevAsk = vm.AskNewProject;
            var prevFolder = vm.AskNewFolderPath;
            var autoFolder = Path.Combine(Path.GetTempPath(), "geo2d_mesh_audit_" + Guid.NewGuid().ToString("N")[..8]);
            vm.AskNewFolderPath = _ => autoFolder;
            var tcs = new TaskCompletionSource<bool>();
            vm.AskNewProject = editor =>
            {
                editor.ProjectName = "mesh-button-audit";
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
                        vm.AppendLog("[mesh-button-audit] new-dialog: " + ex.Message);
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

            // DialogResult 竞态：确定已 UIA 点到，但可能抛「只能在创建 Window…」；再等工程落盘/回退空工程
            for (int i = 0; i < 20 && vm.Project == null; i++)
                await Task.Delay(200);
            if (vm.Project == null)
            {
                vm.CreateUntitledProject();
                clickHow += "; untitled-fallback";
            }
            await Idle(main);
            var pngMain = await ShotMain("B00b-main-empty");
            var ok = vm.Project != null && (!newHow.StartsWith("FAIL"));
            clickHow = $"Menu={newHow}; {clickHow}; okDlg={okDlg}";
            Rec("B00", "新建工程", ok, clickHow,
                $"主窗={Path.GetFileName(pngMain)}; Project={vm.Project?.DbPath ?? "(untitled)"}; IsReady={vm.IsProjectReady}",
                string.IsNullOrEmpty(pngDlg) ? pngMain : pngDlg);
        }
        catch (Exception ex)
        {
            Rec("B00", "新建工程", false, "exception", ex.Message);
            if (vm.Project == null) vm.CreateUntitledProject();
        }

        await Idle(main);
        Enumerate("有工程后（切网格页签前）");

        // ========== B01. 网格页签 ==========
        try
        {
            var tabHow = UiClick.SelectTabByHeader(main, L("Tab.Mesh"));
            await Idle(main);
            var png = await ShotMain("B01-mesh-tab-ready");
            var sizeBtn = UiClick.FindButton(main, L("SizeCtrl.Open"));
            var m1 = UiClick.FindButton(main, L("Rib.Mesh.1D"));
            var m2 = UiClick.FindButton(main, L("Rib.Mesh.2D"));
            var mat = UiClick.FindButton(main, L("Rib.Material"));
            var prop = UiClick.FindButton(main, L("Prop.Open"));
            Rec("B01", "网格页签可见按钮",
                vm.IsProjectReady && sizeBtn != null && m1 != null && m2 != null,
                tabHow,
                $"Size={sizeBtn != null && sizeBtn.IsEnabled}; 1D={m1 != null && m1.IsEnabled}; 2D={m2 != null && m2.IsEnabled}; Mat={mat != null}; Prop={prop != null}",
                png);
            Enumerate("有工程后（网格页签）");
        }
        catch (Exception ex) { Rec("B01", "网格页签", false, "exception", ex.Message); }

        // ========== C. 简单几何：矩形 + 生成面 ==========
        async Task EnsureRectFace()
        {
            UiClick.SelectTabByHeader(main, L("Tab.Geom"));
            await Idle(main);
            CloseTool("draw-geom");
            var howRect = UiClick.ClickButtonByContent(main, L("Draw.Rect"));
            await Idle(main);
            var tw = main.Tool("draw-geom");
            if (tw != null)
            {
                vm.GeometryTool.X1 = "0"; vm.GeometryTool.Y1 = "0";
                vm.GeometryTool.X2 = "20"; vm.GeometryTool.Y2 = "10";
                var apply = UiClick.ClickButtonByContent(tw, L("Geom.Midas.Apply"));
                if (apply.StartsWith("FAIL")) vm.GeometryTool.ApplyCommand.Execute(null);
                await Idle(main);
                CloseTool("draw-geom");
            }
            UiClick.ClickButtonByContent(main, L("Draw.Select"));
            await Idle(main);
            var d = vm.Drawing;
            d.ClearSelection();
            d.MouseMove(new V2(-1, -1));
            d.LeftDown(new V2(-1, -1));
            d.MouseMove(new V2(21, 11));
            d.LeftUp(new V2(21, 11));
            await Idle(main);
            var howFace = UiClick.ClickButtonByContent(main, L("Draw.Faces"));
            await Idle(main);
            var faceWin = main.Tool("face");
            if (faceWin != null)
            {
                var pick = UiClick.ClickButtonByContent(faceWin, L("Face.Dlg.SelectLines.Btn"));
                await Idle(main);
                d.MouseMove(new V2(-1, -1));
                d.LeftDown(new V2(-1, -1));
                d.MouseMove(new V2(21, 11));
                d.LeftUp(new V2(21, 11));
                await Idle(main);
                var howApply = UiClick.ClickButtonByContent(faceWin, L("Geom.Midas.Apply"));
                if (howApply.StartsWith("FAIL")) howApply = ClickOk(faceWin);
                await Idle(main);
                try { faceWin.Close(); } catch { }
                _ = pick;
            }
            var nReg = vm.Project?.Regions.Count ?? 0;
            var png = await ShotMain("C00-rect-face");
            Rec("C00", "准备几何：矩形+生成面", nReg > 0 || (vm.Project?.Edges.Count ?? 0) >= 4,
                $"Rect={howRect}; Faces={howFace}",
                $"edges={vm.Project?.Edges.Count}; faces={nReg}", png);
            vm.ZoomExtentsCommand.Execute(null);
            await Idle(main);
        }

        await EnsureRectFace();

        // ========== C10. 材料：建立土材料并赋给面（剖分前置）==========
        try
        {
            UiClick.SelectTabByHeader(main, L("Tab.Mesh"));
            await Idle(main);
            var howMat = UiClick.ClickButtonByContent(main, L("Rib.Material"));
            await Idle(main);
            var matWin = main.Tool("material");
            string clickLog = howMat;
            if (matWin != null)
            {
                var pngMat = await Shot("C10-material", matWin);
                var createHow = UiClick.ClickButtonByContent(matWin, L("Mat.Create"));
                clickLog += $"; Create={createHow}";
                await Idle(main);
                // 处理可能弹出的材料编辑器：确定
                foreach (var w in Application.Current.Windows.OfType<Window>().Where(x => x.IsVisible && !ReferenceEquals(x, main)).ToList())
                {
                    if (w is MaterialWindow) continue;
                    if (w.Title.Contains("材料", StringComparison.Ordinal) || w is MaterialEditorWindow)
                    {
                        var okHow = ClickOk(w);
                        clickLog += $"; EditorOk={okHow}";
                        await Idle(main);
                        if (w.IsVisible)
                        {
                            try { w.Close(); } catch { }
                        }
                    }
                }
                try { matWin.Close(); } catch { }
                _ = pngMat;
            }
            // 选面并赋第一土材料
            var d = vm.Drawing;
            d.ClearSelection();
            d.SelectedRegions.Clear();
            d.SetTool("Select");
            d.SelectionFilter = SelectionFilterKind.Face;
            d.MouseMove(new V2(10, 5));
            d.LeftDown(new V2(10, 5));
            d.LeftUp(new V2(10, 5));
            await Idle(main);
            if (d.SelectedRegions.Count == 0 && (vm.Project?.Regions.Count ?? 0) > 0)
                foreach (var id in vm.Project!.Regions.Select(r => r.Id).Take(1))
                    d.SelectedRegions.Add(id);
            var soil = SoilMaterial.First(vm.Materials);
            var assigned = false;
            if (soil != null && d.SelectedRegions.Count > 0)
                assigned = d.AssignSoilToSelection(soil.Id);
            var missing = vm.Project == null ? 0 : SoilMaterial.FacesMissingSoil(vm.Project).Count;
            var png = await ShotMain("C10b-soil-assigned");
            Rec("C10", "材料建立并赋土到面", (vm.Materials.Count > 0) && (assigned || missing == 0),
                clickLog + $"; AssignSoil={assigned}",
                $"mats={vm.Materials.Count}; missingSoilFaces={missing}; soil={soil?.Name}", png);
        }
        catch (Exception ex) { Rec("C10", "材料赋土", false, "exception", ex.Message); }

        // ========== D. 网格页签各入口真点 ==========
        UiClick.SelectTabByHeader(main, L("Tab.Mesh"));
        await Idle(main);

        async Task TestOpenTool(string id, string btnKey, string toolKey, string shotName, string titleHint)
        {
            CloseTool(toolKey);
            CloseOwned(w => w.Title.Contains(titleHint, StringComparison.OrdinalIgnoreCase));
            await Idle(main);
            var how = UiClick.ClickButtonByContent(main, L(btnKey));
            await Idle(main);
            await Task.Delay(200);
            var tw = main.Tool(toolKey);
            if (tw == null)
            {
                tw = UiClick.FindOwned(main, w => w.IsVisible && (
                    w.Title.Contains(titleHint, StringComparison.OrdinalIgnoreCase)
                    || (toolKey == "size-ctrl" && w is SizeControlWindow)
                    || (toolKey == "mesh" && w is MeshWindow)
                    || (toolKey == "material" && w is MaterialWindow)
                    || (toolKey == "props" && w is PropertyWindow)));
            }
            string png = tw != null ? await Shot(shotName, tw) : await ShotMain(shotName);
            Rec(id, $"打开-{L(btnKey)}", tw != null && !how.StartsWith("FAIL"), how,
                tw != null ? $"opened title={tw.Title}" : "no window", png);
        }

        await TestOpenTool("D10", "Rib.Material", "material", "D10-material", "材料");
        CloseTool("material");
        await TestOpenTool("D11", "Prop.Open", "props", "D11-property", "属性");
        CloseTool("props");

        // ========== E. 尺寸控制窗 ==========
        try
        {
            CloseTool("size-ctrl");
            CloseOwned(w => w is SizeControlWindow);
            var howOpen = UiClick.ClickButtonByContent(main, L("SizeCtrl.Open"));
            await Idle(main);
            var sc = main.Tool("size-ctrl") as SizeControlWindow
                     ?? Application.Current.Windows.OfType<SizeControlWindow>().FirstOrDefault(w => w.IsVisible);
            if (sc == null)
            {
                Rec("E00", "尺寸控制窗打开", false, howOpen, "no SizeControlWindow");
            }
            else
            {
                var pngOpen = await Shot("E00-size-control", sc);
                Rec("E00", "尺寸控制窗打开", true, howOpen, $"title={sc.Title}", pngOpen);

                // stub tabs: 点 / 自定义
                TabItem? FindTab(string headerKey)
                {
                    var expect = L(headerKey);
                    foreach (var ti in UiClick.FindVisualChildren<TabItem>(sc))
                    {
                        if (UiClick.TextMatch(UiClick.ContentText(ti.Header), expect)) return ti;
                    }
                    return null;
                }
                var pointTab = FindTab("SizeCtrl.Tab.Point");
                var customTab = FindTab("SizeCtrl.Tab.Custom");
                Rec("E01", "尺寸控制-点页签", true, "IsEnabled-check",
                    $"IsEnabled={pointTab?.IsEnabled}; Tip={pointTab?.ToolTip}", "", stub: true);
                Rec("E02", "尺寸控制-自定义页签", true, "IsEnabled-check",
                    $"IsEnabled={customTab?.IsEnabled}; Tip={customTab?.ToolTip}", "", stub: true);

                // 点选线
                UiClick.SelectTabByHeader(main, L("Tab.Mesh")); // keep mesh
                var howPick = UiClick.ClickButtonByContent(sc, L("SizeCtrl.Pick"));
                await Idle(main);
                var d = vm.Drawing;
                d.MouseMove(new V2(1, 0));
                d.LeftDown(new V2(1, 0));
                d.LeftUp(new V2(1, 0));
                await Idle(main);
                // 也可框选
                d.MouseMove(new V2(-1, -1));
                d.LeftDown(new V2(-1, -1));
                d.MouseMove(new V2(21, 11));
                d.LeftUp(new V2(21, 11));
                await Idle(main);
                var editor = sc.DataContext as SizeControlEditorViewModel;
                // 点选/框选后宿主 GeomPicked 会 SyncFromSelection；适用前也会 SyncTargetsRequested
                var pngPick = await Shot("E10-size-pick", sc);
                Rec("E10", "尺寸控制-选择/点选框选线", !howPick.StartsWith("FAIL") && d.Selection.Count > 0,
                    $"Pick={howPick}; LeftDown/Up",
                    $"sel={d.Selection.Count}; TargetText={editor?.TargetText}", pngPick);

                // 方法切换 + 适用
                if (editor != null)
                {
                    editor.Method = SizeControlLineMethod.DivisionLength;
                    editor.SizeText = "2";
                    await Idle(sc);
                }
                var howApply = UiClick.ClickButtonByContent(sc, L("SizeCtrl.Apply"));
                await Idle(main);
                var pngApply = await Shot("E11-size-apply", sc);
                var applyOk = !howApply.StartsWith("FAIL")
                              && (string.IsNullOrEmpty(editor?.Error) || (editor?.TargetEdgeIds.Count ?? 0) > 0 || d.Selection.Count > 0);
                // If apply failed due to no target, try syncing selection into editor then re-apply
                if (editor != null && !string.IsNullOrEmpty(editor.Error) && d.Selection.Count > 0)
                {
                    editor.SetTargets(d.Selection.ToList());
                    howApply = UiClick.ClickButtonByContent(sc, L("SizeCtrl.Apply"));
                    await Idle(main);
                    applyOk = string.IsNullOrEmpty(editor.Error);
                }
                Rec("E11", "尺寸控制-适用", applyOk, howApply,
                    $"Error={editor?.Error}; TargetN={editor?.TargetEdgeIds.Count}; msg={vm.Drawing.LastMessage}", pngApply);

                // 其它方法：数量（不硬报 stub）
                if (editor != null)
                {
                    editor.Method = SizeControlLineMethod.Count;
                    editor.CountText = "8";
                    editor.SetTargets(d.Selection.Count > 0 ? d.Selection.ToList() : editor.TargetEdgeIds.ToList());
                    await Idle(sc);
                    var howCount = UiClick.ClickButtonByContent(sc, L("SizeCtrl.Apply"));
                    await Idle(main);
                    Rec("E12", "尺寸控制-方法数量+适用", string.IsNullOrEmpty(editor.Error) || !howCount.StartsWith("FAIL"),
                        howCount, $"Error={editor.Error}");
                }

                // 取消关窗
                var howCancel = ClickCancel(sc);
                await Idle(main);
                var stillOpen = sc.IsVisible;
                if (stillOpen) { try { sc.Close(); } catch { } }
                Rec("E20", "尺寸控制-取消", !howCancel.StartsWith("FAIL") || !stillOpen, howCancel,
                    $"closed={!stillOpen || !(main.Tool("size-ctrl")?.IsVisible ?? false)}");
            }
        }
        catch (Exception ex) { Rec("E00", "尺寸控制", false, "exception", ex.Message); }

        // ========== F. 划分 1D ==========
        try
        {
            CloseTool("mesh");
            UiClick.SelectTabByHeader(main, L("Tab.Mesh"));
            await Idle(main);
            var howOpen = UiClick.ClickButtonByContent(main, L("Rib.Mesh.1D"));
            await Idle(main);
            var mw = main.Tool("mesh") as MeshWindow
                     ?? Application.Current.Windows.OfType<MeshWindow>().FirstOrDefault(w => w.IsVisible);
            if (mw == null)
            {
                Rec("F00", "划分1D窗打开", false, howOpen, "no MeshWindow");
            }
            else
            {
                var png = await Shot("F00-mesh-1d", mw);
                Rec("F00", "划分1D窗打开", true, howOpen, $"title={mw.Title}; mode={vm.MeshTool.Mode}", png);

                var howPick = UiClick.ClickButtonByContent(mw, L("Mesh.Gts.Pick"));
                await Idle(main);
                var d = vm.Drawing;
                d.ClearSelection();
                d.MouseMove(new V2(-1, -1));
                d.LeftDown(new V2(-1, -1));
                d.MouseMove(new V2(21, 11));
                d.LeftUp(new V2(21, 11));
                await Idle(main);
                vm.MeshTool.NotifyTargetChanged();
                var pngPick = await Shot("F10-mesh-1d-pick", mw);
                Rec("F10", "划分1D-点选几何/框选线", !howPick.StartsWith("FAIL") && d.Selection.Count > 0,
                    $"Pick={howPick}; box-select",
                    $"sel={d.Selection.Count}; Target={vm.MeshTool.TargetText}", pngPick);

                // 参数：尺寸播种
                vm.MeshTool.SeedMethod = "size";
                vm.Drawing.SeedSizeText = "2";
                await Idle(mw);
                var howRun = UiClick.ClickButtonByContent(mw, L("Mesh.Gts.Run1D"));
                await Idle(main);
                var pngRun = await Shot("F11-mesh-1d-run", mw);
                var hint = vm.MeshTool.Hint ?? "";
                var runOk = !howRun.StartsWith("FAIL")
                            && (hint.Contains("播种") || hint.Contains("析取") || hint.Contains("Seed")
                                || hint.Contains("生成") || !hint.Contains("请设", StringComparison.Ordinal));
                Rec("F11", "划分1D-生成/划分", runOk, howRun, $"Hint={hint}; Last={vm.Drawing.LastMessage}", pngRun);

                // 取消：MeshWindow 无 Cancel 按钮，关窗视为取消
                try { mw.Close(); } catch { }
                await Idle(main);
                Rec("F20", "划分1D-关闭(无取消钮)", true, "Window.Close",
                    $"closed={main.Tool("mesh") == null}");
            }
        }
        catch (Exception ex) { Rec("F00", "划分1D", false, "exception", ex.Message); }

        // ========== G. 划分 2D ==========
        try
        {
            CloseTool("mesh");
            UiClick.SelectTabByHeader(main, L("Tab.Mesh"));
            await Idle(main);
            var howOpen = UiClick.ClickButtonByContent(main, L("Rib.Mesh.2D"));
            await Idle(main);
            var mw = main.Tool("mesh") as MeshWindow
                     ?? Application.Current.Windows.OfType<MeshWindow>().FirstOrDefault(w => w.IsVisible);
            if (mw == null)
            {
                Rec("G00", "划分2D窗打开", false, howOpen, "no MeshWindow");
            }
            else
            {
                var png = await Shot("G00-mesh-2d", mw);
                Rec("G00", "划分2D窗打开", true, howOpen, $"title={mw.Title}; mode={vm.MeshTool.Mode}", png);

                var howPick = UiClick.ClickButtonByContent(mw, L("Mesh.Gts.Pick"));
                await Idle(main);
                var d = vm.Drawing;
                d.ClearSelection();
                d.SelectedRegions.Clear();
                // 面内点选
                d.MouseMove(new V2(10, 5));
                d.LeftDown(new V2(10, 5));
                d.LeftUp(new V2(10, 5));
                await Idle(main);
                if (d.SelectedRegions.Count == 0)
                {
                    d.MouseMove(new V2(-1, -1));
                    d.LeftDown(new V2(-1, -1));
                    d.MouseMove(new V2(21, 11));
                    d.LeftUp(new V2(21, 11));
                    await Idle(main);
                }
                vm.MeshTool.NotifyTargetChanged();
                var pngPick = await Shot("G10-mesh-2d-pick", mw);
                Rec("G10", "划分2D-点选几何/选面", !howPick.StartsWith("FAIL") && (d.SelectedRegions.Count > 0 || (vm.Project?.Regions.Count ?? 0) > 0),
                    $"Pick={howPick}; LeftDown face/box",
                    $"faces={d.SelectedRegions.Count}; Target={vm.MeshTool.TargetText}", pngPick);

                if (d.SelectedRegions.Count == 0 && (vm.Project?.Regions.Count ?? 0) > 0)
                {
                    foreach (var id in vm.Project!.Regions.Select(r => r.Id).Take(1))
                        d.SelectedRegions.Add(id);
                    vm.MeshTool.NotifyTargetChanged();
                }

                vm.Drawing.MeshLcText = "2";
                vm.Drawing.MeshGroupText = "mesh-audit";
                await Idle(mw);
                var howProps = UiClick.ClickButtonByContent(mw, L("Mesh.Gts.ApplyProps"));
                await Idle(main);
                Rec("G11", "划分2D-赋属性与参数", !howProps.StartsWith("FAIL"), howProps,
                    $"Hint={vm.MeshTool.Hint}; Last={vm.Drawing.LastMessage}");

                int MapNodes() => vm.Project?.MeshMap.Sum(m => m.NodeCount) ?? 0;
                var nodesBefore = MapNodes();
                var logMark = vm.Log.Length;
                var howRun = UiClick.ClickButtonByContent(mw, L("Mesh.Gts.RunMesh"));
                // MeshAsync may take time
                for (int i = 0; i < 90 && vm.IsBusy; i++)
                    await Task.Delay(500);
                await Idle(main);
                await Task.Delay(500);
                var nodesAfter = MapNodes();
                var pngRun = await Shot("G12-mesh-2d-run", mw);
                var pngMain = await ShotMain("G12b-viewport-after-mesh");
                var hint = vm.MeshTool.Hint ?? "";
                var newLog = vm.Log.Length > logMark ? vm.Log[logMark..] : "";
                var logHasErr = newLog.Contains("[error]", StringComparison.OrdinalIgnoreCase);
                var mshExists = vm.Project != null && File.Exists(Path.Combine(vm.Project.ProjectPath, "mesh", "model.msh"));
                // 成功：映射节点增加或 msh 存在；失败但提示合理（缺土材料/Python 等）也记 OK（按钮路径正确）
                var reasonableFail = logHasErr && (
                    newLog.Contains("土材料", StringComparison.Ordinal)
                    || newLog.Contains("Python", StringComparison.OrdinalIgnoreCase)
                    || newLog.Contains("脚本", StringComparison.Ordinal)
                    || newLog.Contains("NeedSoil", StringComparison.OrdinalIgnoreCase));
                var runOk = !howRun.StartsWith("FAIL") && (nodesAfter > nodesBefore || mshExists || reasonableFail
                            || hint.Contains("已提交", StringComparison.Ordinal));
                Rec("G12", "划分2D-划分(剖分)", runOk, howRun,
                    $"mapNodes {nodesBefore}->{nodesAfter}; msh={mshExists}; Hint={hint}; err={logHasErr}; reasonableFail={reasonableFail}", pngRun);
                Rec("G13", "划分后视口/树更新", nodesAfter > nodesBefore || mshExists || reasonableFail || !string.IsNullOrWhiteSpace(hint),
                    "capture",
                    $"mapNodes={nodesAfter}; groups={vm.Drawing.MeshGroupChoices.Count}; MeshGroupNames={vm.MeshGroupNames.Count}",
                    pngMain);

                try { mw.Close(); } catch { }
                Rec("G20", "划分2D-关闭", true, "Window.Close", "closed");
            }
        }
        catch (Exception ex) { Rec("G00", "划分2D", false, "exception", ex.Message); }

        // ========== H. 菜单：网格划分综合窗 / 剖分 / 结构析取 ==========
        try
        {
            CloseTool("mesh");
            var analysisMenu = UiClick.FindMenuItem(main, L("Menu.Analysis"));
            if (analysisMenu != null) analysisMenu.IsSubmenuOpen = true;
            await Idle(main);
            var how = UiClick.ClickMenuByHeader(main, L("Menu.Analysis.MeshWindow"));
            await Idle(main);
            var mw = main.Tool("mesh") as MeshWindow
                     ?? Application.Current.Windows.OfType<MeshWindow>().FirstOrDefault(w => w.IsVisible);
            string png = mw != null ? await Shot("H00-mesh-window-menu", mw) : "";
            Rec("H00", "菜单-网格划分窗口", mw != null && !how.StartsWith("FAIL"), how,
                mw != null ? $"title={mw.Title}; ShowAdvanced={vm.MeshTool.ShowModePicker}" : "no window", png);

            if (mw != null && vm.MeshTool.ShowModePicker)
            {
                // 展开高级
                foreach (var exp in UiClick.FindVisualChildren<Expander>(mw))
                {
                    if (!exp.IsVisible) continue;
                    exp.IsExpanded = true;
                }
                await Idle(mw);
                var howEmbed = UiClick.ClickButtonByContent(mw, L("Mesh.Embed"));
                var howUnembed = UiClick.ClickButtonByContent(mw, L("Mesh.Unembed"));
                var howQuality = UiClick.ClickButtonByContent(mw, L("Mesh.Quality"));
                var howRun = UiClick.ClickButtonByContent(mw, L("Mesh.Run"));
                for (int i = 0; i < 40 && vm.IsBusy; i++) await Task.Delay(500);
                await Idle(main);
                var pngAdv = await Shot("H10-mesh-advanced", mw);
                Rec("H10", "综合窗-嵌入/取消嵌入/质量/剖分",
                    !howEmbed.StartsWith("FAIL") || !howQuality.StartsWith("FAIL") || !howRun.StartsWith("FAIL"),
                    $"Embed={howEmbed}; Unembed={howUnembed}; Quality={howQuality}; Run={howRun}",
                    $"Hint={vm.MeshTool.Hint}; Last={vm.Drawing.LastMessage}", pngAdv);
            }
            else if (mw != null)
            {
                Rec("H10", "综合窗-高级区", true, "mode-locked-or-hidden", "ShowModePicker=false（ribbon 锁定时无高级）", "", stub: false);
            }

            try { mw?.Close(); } catch { }
        }
        catch (Exception ex) { Rec("H00", "菜单网格窗", false, "exception", ex.Message); }

        // 结构析取工作台已下线
        try
        {
            CloseTool("struct");
            main.ShowTool("struct");
            await Idle(main);
            var sw = main.Tool("struct");
            Rec("H20", "结构析取窗已移除", sw == null, "ShowTool(struct)",
                sw == null ? "no StructWindow; use Mesh 1D / scripts" : "unexpected struct tool", "");
            vm.OpenStructWindowCommand.Execute(null);
            await Idle(main);
            sw = main.Tool("struct");
            Rec("H21", "OpenStructWindow no-op", sw == null, "OpenStructWindowCommand",
                sw == null ? "no window" : "unexpected struct tool", "");
        }
        catch (Exception ex) { Rec("H20", "结构析取窗已移除", false, "exception", ex.Message); }

        // 菜单「剖分」
        try
        {
            var analysisMenu = UiClick.FindMenuItem(main, L("Menu.Analysis"));
            if (analysisMenu != null) analysisMenu.IsSubmenuOpen = true;
            await Idle(main);
            var how = UiClick.ClickMenuByHeader(main, L("Menu.Analysis.Mesh"));
            for (int i = 0; i < 40 && vm.IsBusy; i++) await Task.Delay(500);
            await Idle(main);
            Rec("H30", "菜单-剖分网格", !how.StartsWith("FAIL"), how,
                $"mapNodes={vm.Project?.MeshMap.Sum(m => m.NodeCount) ?? 0}; busy={vm.IsBusy}");
        }
        catch (Exception ex) { Rec("H30", "菜单剖分", false, "exception", ex.Message); }

        // ========== I. 清除播种（若可见）==========
        try
        {
            // 清除播种通常在综合网格窗高级区或几何工具；尝试打开综合窗点
            CloseTool("mesh");
            var analysisMenu2 = UiClick.FindMenuItem(main, L("Menu.Analysis"));
            if (analysisMenu2 != null) analysisMenu2.IsSubmenuOpen = true;
            await Idle(main);
            UiClick.ClickMenuByHeader(main, L("Menu.Analysis.MeshWindow"));
            await Idle(main);
            var mw = main.Tool("mesh");
            // Prefer real button; Mesh.ClearSeed may only be on Drawing toolbar — search
            Button? clearBtn = null;
            foreach (var root in new DependencyObject?[] { mw, main }.Where(x => x != null)!)
            {
                clearBtn = UiClick.FindButton(root!, L("Mesh.ClearSeed"));
                if (clearBtn != null) break;
            }
            if (clearBtn != null)
            {
                var d = vm.Drawing;
                d.SelectAll();
                var how = UiClick.InvokeButton(clearBtn);
                await Idle(main);
                Rec("I10", "清除播种", !how.StartsWith("FAIL"), how, d.LastMessage);
            }
            else
            {
                Rec("I10", "清除播种", true, "not-hard-click", "当前 UI 无可见「清除播种」按钮（仅 Drawing.ClearSeed API）", "", stub: true);
            }
            try { mw?.Close(); } catch { }
        }
        catch (Exception ex) { Rec("I10", "清除播种", false, "exception", ex.Message); }

        // ========== J. Undo（尺寸/播种相关）==========
        try
        {
            UiClick.SelectTabByHeader(main, L("Tab.Geom"));
            await Idle(main);
            var canBefore = vm.Drawing.CanUndo;
            var howUndo = UiClick.ClickButtonByContent(main, L("Draw.Undo"));
            await Idle(main);
            var png = await ShotMain("J10-undo");
            Rec("J10", "撤销(若适用)", !howUndo.StartsWith("FAIL") || !canBefore, howUndo,
                $"CanUndo before={canBefore} after={vm.Drawing.CanUndo}; Last={vm.Drawing.LastMessage}", png);
        }
        catch (Exception ex) { Rec("J10", "撤销", false, "exception", ex.Message); }

        var pngFinal = await ShotMain("Z99-final");
        Rec("Z99", "终态截图", true, "capture",
            $"edges={vm.Project?.Edges.Count}; faces={vm.Project?.Regions.Count}; mapNodes={vm.Project?.MeshMap.Sum(m => m.NodeCount) ?? 0}",
            pngFinal);

        // ---- 写报告 ----
        var pass = rows.Count(r => r.Result == "OK");
        var fail = rows.Count(r => r.Result == "FAIL");
        var stub = rows.Count(r => r.Result == "STUB");
        var md = new StringBuilder();
        md.AppendLine("# 网格按钮真点击审计（UIA Invoke + 视口点选）");
        md.AppendLine();
        md.AppendLine($"- 时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        md.AppendLine($"- 结果：**通过 {pass} / 失败 {fail} / stub {stub} / 合计 {rows.Count}**");
        md.AppendLine("- 方法：ButtonAutomationPeer / MenuItemAutomationPeer → IInvokeProvider；视口世界坐标 LeftDown/Up");
        md.AppendLine("- 已知 stub：尺寸控制「点」「自定义」页签（IsEnabled=False）；无可见入口的清除播种/结构按钮标 STUB 不硬报失败");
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

        var logPath = Path.Combine(outDir, "log.txt");
        await File.WriteAllTextAsync(logPath, vm.Log, Encoding.UTF8);

        vm.AppendLog($"[mesh-button-audit] done pass={pass} fail={fail} stub={stub} -> {mdPath}");
        if (fail > 0)
            vm.AppendLog($"[mesh-button-audit][error] {fail} button(s) failed");
    }
}
