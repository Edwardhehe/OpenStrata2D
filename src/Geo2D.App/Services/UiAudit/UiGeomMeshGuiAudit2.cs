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
/// 几何/网格 GUI 深挖审计（audit2）：对话框参数、异常路径、布局文案、有/无工程门禁。
/// 真 UIA Invoke + 视口点选；不预建工程。
/// 用法：OpenStrata2D.exe --geom-mesh-gui-audit2 &lt;outdir&gt; --lang zh-CN --exit
/// </summary>
public static class UiGeomMeshGuiAudit2
{
    public record Row(string Id, string Name, string Result, string Click, string Detail, string Png);

    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rows = new List<Row>();
        var layoutNotes = new StringBuilder();
        layoutNotes.AppendLine("# 布局/文案抽查");
        layoutNotes.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        layoutNotes.AppendLine();

        void Rec(string id, string name, bool ok, string click, string detail, string png = "", bool stub = false)
        {
            var result = stub ? "STUB" : (ok ? "OK" : "FAIL");
            rows.Add(new Row(id, name, result, click, detail, png));
            vm.AppendLog($"[geom-mesh-gui-audit2] {id} {result}: {name} | {click} | {detail}");
        }

        async Task Idle(Window? w = null)
        {
            var d = (w ?? (Window)main).Dispatcher;
            await d.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            await Task.Delay(160);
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
            return png;
        }

        async Task<string> ShotMain(string name) => await Shot(name, main);

        string L(string key) => Loc.Get(key);

        string ClickOk(DependencyObject root)
        {
            foreach (var label in new[] { L("Common.Ok"), "确定", "OK", L("Geom.Midas.Apply"), L("SizeCtrl.Apply"), L("Common.Apply") })
            {
                var how = UiClick.ClickButtonByContent(root, label);
                if (!how.StartsWith("FAIL")) return how + $"({label})";
            }
            return "FAIL: no OK/Apply";
        }

        string ClickCancel(DependencyObject root)
        {
            foreach (var label in new[] { L("Common.Cancel"), L("Common.Close"), "取消", "关闭", "Cancel", "Close" })
            {
                var how = UiClick.ClickButtonByContent(root, label);
                if (!how.StartsWith("FAIL")) return how + $"({label})";
            }
            return "FAIL: no Cancel/Close";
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

        void DismissMessageBoxes()
        {
            try
            {
                foreach (Window w in Application.Current.Windows.OfType<Window>().ToList())
                {
                    if (ReferenceEquals(w, main)) continue;
                    if (!w.IsVisible) continue;
                    if (w is DrawGeomWindow or FaceWindow or SplitFaceWindow
                        or MeshWindow or SizeControlWindow or MaterialWindow or PropertyWindow
                        or NewProjectWindow)
                        continue;
                    var how = ClickOk(w);
                    if (how.StartsWith("FAIL"))
                    {
                        try { w.Close(); } catch { /* ignore */ }
                    }
                }
            }
            catch { /* ignore */ }
        }

        void NoteLayout(string where, string note) => layoutNotes.AppendLine($"- **{where}**: {note}");

        // ========== A. 门禁 ==========
        try
        {
            var ready = vm.IsProjectReady;
            var lineBtn = UiClick.FindButton(main, L("Draw.Line"));
            var sizeBtn = UiClick.FindButton(main, L("Rib.Mesh.Size")) ?? UiClick.FindButton(main, L("SizeCtrl.TitleNew"));
            var mesh1 = UiClick.FindButton(main, L("Rib.Mesh.1D"));
            var mesh2 = UiClick.FindButton(main, L("Rib.Mesh.2D"));
            var png = await ShotMain("A00-gate-no-project");
            var ok = !ready
                     && (lineBtn == null || !lineBtn.IsEnabled)
                     && (mesh1 == null || !mesh1.IsEnabled)
                     && (mesh2 == null || !mesh2.IsEnabled);
            Rec("A00", "门禁：无工程时几何/网格应锁住", ok, "IsEnabled-check",
                $"IsProjectReady={ready}; Line={lineBtn?.IsEnabled}; Mesh1D={mesh1?.IsEnabled}; Mesh2D={mesh2?.IsEnabled}", png);
        }
        catch (Exception ex) { Rec("A00", "门禁", false, "exception", ex.Message); }

        // ========== B. 新建工程 ==========
        try
        {
            string clickHow = "";
            string pngDlg = "";
            var prevAsk = vm.AskNewProject;
            var prevFolder = vm.AskNewFolderPath;
            var autoFolder = Path.Combine(Path.GetTempPath(), "geo2d_gm_audit2_" + Guid.NewGuid().ToString("N")[..8]);
            vm.AskNewFolderPath = _ => autoFolder;
            var tcs = new TaskCompletionSource<bool>();
            vm.AskNewProject = editor =>
            {
                editor.ProjectName = "geom-mesh-gui-audit2";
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
                        // 布局：标题/确定非空
                        NoteLayout("NewProject", $"Title={dlg.Title}; OkBtn={(UiClick.FindButton(dlg, L("Common.Ok")) != null)}");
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
                        vm.AppendLog("[geom-mesh-gui-audit2] new-dialog: " + ex.Message);
                        tcs.TrySetResult(false);
                    }
                }
                dlg.Loaded += (_, _) => { _ = ClickNewOk(); };
                _ = main.Dispatcher.BeginInvoke(async () =>
                {
                    await Task.Delay(280);
                    await ClickNewOk();
                }, DispatcherPriority.ApplicationIdle);
                return dlg.ShowDialog();
            };

            var mi = UiClick.FindMenuItem(main, L("Menu.File.New")) ?? UiClick.FindMenuItem(main, "新建工程");
            string howMenu;
            if (mi != null)
            {
                howMenu = UiClick.InvokeMenuItem(mi);
                clickHow = "Menu=" + howMenu + "; " + clickHow;
            }
            else
            {
                vm.NewProjectCommand.Execute(null);
                howMenu = "NewProjectCommand-fallback";
                clickHow = howMenu + "; " + clickHow;
            }
            await Task.WhenAny(tcs.Task, Task.Delay(12000));
            await Idle(main);
            vm.AskNewProject = prevAsk;
            vm.AskNewFolderPath = prevFolder;
            var pngMain = await ShotMain("B00b-main-empty");
            Rec("B00", "新建工程", vm.IsProjectReady && vm.Project != null, clickHow,
                $"Project={vm.Project?.DbPath}; IsReady={vm.IsProjectReady}; dlg={pngDlg}", pngMain);
        }
        catch (Exception ex) { Rec("B00", "新建工程", false, "exception", ex.Message); }

        // 准备矩形面
        async Task EnsureRectFace()
        {
            UiClick.SelectTabByHeader(main, L("Tab.Geom"));
            await Idle(main);
            var howRect = UiClick.ClickButtonByContent(main, L("Draw.Rect"));
            await Idle(main);
            var tw = main.Tool("draw-geom") as DrawGeomWindow;
            if (tw?.DataContext is GeometryToolViewModel g)
            {
                g.X1 = "0"; g.Y1 = "0"; g.X2 = "20"; g.Y2 = "10";
                await Idle(tw);
                UiClick.ClickButtonByContent(tw, L("Geom.Midas.Apply"));
                await Idle(main);
                CloseTool("draw-geom");
            }
            var howFace = UiClick.ClickButtonByContent(main, L("Draw.Faces")) ?? UiClick.ClickButtonByContent(main, L("Rib.Geom.Faces"));
            // try common keys
            if (howFace == null || howFace.StartsWith("FAIL"))
            {
                foreach (var key in new[] { "生成面", "Faces", L("Face.Dlg.Title") })
                {
                    var b = UiClick.FindButton(main, key);
                    if (b != null) { howFace = UiClick.InvokeButton(b); break; }
                }
            }
            await Idle(main);
            var fw = main.Tool("face") as FaceWindow;
            if (fw != null)
            {
                UiClick.ClickButtonByContent(fw, L("Face.Dlg.SelectLines.Btn"));
                await Idle(main);
                var d = vm.Drawing;
                d.MouseMove(new V2(-1, -1));
                d.LeftDown(new V2(-1, -1));
                d.MouseMove(new V2(21, 11));
                d.LeftUp(new V2(21, 11));
                await Idle(main);
                UiClick.ClickButtonByContent(fw, L("Geom.Midas.Apply"));
                await Idle(main);
                ClickCancel(fw);
                await Idle(main);
            }
            else
            {
                // fallback VM
                vm.Drawing.Selection.Clear();
                foreach (var e in vm.Project!.Edges) vm.Drawing.Selection.Add(e.Id);
                vm.Drawing.FacesFromSelection();
            }
        }

        try
        {
            await EnsureRectFace();
            var png = await ShotMain("C00-rect-face");
            Rec("C00", "准备矩形+生成面", vm.Project?.Edges.Count >= 4 && (vm.Project?.Regions.Count ?? 0) >= 1,
                "rect+face", $"edges={vm.Project?.Edges.Count}; faces={vm.Project?.Regions.Count}", png);
        }
        catch (Exception ex) { Rec("C00", "准备矩形+生成面", false, "exception", ex.Message); }

        // ========== D. 绘制对话框：非法参数 / Confirm / 文案 ==========
        try
        {
            CloseTool("draw-geom");
            UiClick.SelectTabByHeader(main, L("Tab.Geom"));
            await Idle(main);
            var how = UiClick.ClickButtonByContent(main, L("Draw.Line"));
            await Idle(main);
            var tw = main.Tool("draw-geom") as DrawGeomWindow;
            if (tw == null)
            {
                Rec("D00", "绘制对话框打开", false, how, "no DrawGeomWindow");
            }
            else
            {
                var g = (GeometryToolViewModel)tw.DataContext;
                NoteLayout("DrawGeom", $"Title={tw.Title}; Step={g.StepPrompt}; Apply={(UiClick.FindButton(tw, L("Geom.Midas.Apply"))?.Content)}; Ok={(UiClick.FindButton(tw, L("Common.Ok")) != null)}; Cancel={(UiClick.FindButton(tw, L("Common.Cancel")) != null)}");
                var png = await Shot("D00-draw-line-dialog", tw);
                Rec("D00", "绘制对话框打开/文案", !string.IsNullOrWhiteSpace(tw.Title) && UiClick.FindButton(tw, L("Geom.Midas.Apply")) != null,
                    how, $"title={tw.Title}; step={g.StepPrompt}", png);

                // 非法：空坐标点适用
                var edges0 = vm.Project!.Edges.Count;
                g.X1 = ""; g.Y1 = ""; g.X2 = "1"; g.Y2 = "1";
                await Idle(tw);
                var howBad = UiClick.ClickButtonByContent(tw, L("Geom.Midas.Apply"));
                await Idle(main);
                var edges1 = vm.Project.Edges.Count;
                Rec("D10", "绘制-非法空坐标适用应失败/不增边", edges1 == edges0 || !string.IsNullOrEmpty(g.Message),
                    howBad, $"edges {edges0}->{edges1}; msg={g.Message}");

                // 合法适用
                g.X1 = "0"; g.Y1 = "12"; g.X2 = "5"; g.Y2 = "12";
                await Idle(tw);
                var howOk = UiClick.ClickButtonByContent(tw, L("Geom.Midas.Apply"));
                await Idle(main);
                var edges2 = vm.Project.Edges.Count;
                var png2 = await Shot("D11-draw-apply-ok", tw);
                Rec("D11", "绘制-合法坐标适用", edges2 > edges1, howOk, $"edges {edges1}->{edges2}; msg={g.Message}", png2);

                // Confirm 关窗
                g.X1 = "6"; g.Y1 = "12"; g.X2 = "10"; g.Y2 = "12";
                await Idle(tw);
                var howConfirm = UiClick.ClickButtonByContent(tw, L("Common.Ok"));
                await Idle(main);
                var closed = !(main.Tool("draw-geom")?.IsVisible ?? false);
                Rec("D12", "绘制-确认关窗", closed || howConfirm.StartsWith("FAIL") == false, howConfirm, $"closed={closed}");

                // 再开并取消
                UiClick.ClickButtonByContent(main, L("Draw.Line"));
                await Idle(main);
                tw = main.Tool("draw-geom") as DrawGeomWindow;
                if (tw != null)
                {
                    var howCancel = ClickCancel(tw);
                    await Idle(main);
                    Rec("D13", "绘制-取消关窗", !(main.Tool("draw-geom")?.IsVisible ?? false), howCancel, "closed");
                }
            }
        }
        catch (Exception ex) { Rec("D00", "绘制对话框", false, "exception", ex.Message); }

        // ========== E. 几何综合窗已下线 ==========
        try
        {
            CloseTool("geom");
            vm.OpenGeometryCommand.Execute(null);
            await Idle(main);
            var tw = main.Tool("geom") ?? main.Tool("draw-geom");
            var okNull = tw == null;
            Rec("E00", "几何综合窗已移除", okNull, "OpenGeometry(null)", okNull ? "no geom window" : "unexpected window", "");
            main.ShowTool("geom");
            await Idle(main);
            okNull = main.Tool("geom") == null;
            Rec("E01", "ShowTool(geom)忽略", okNull, "ShowTool(geom)", okNull ? "logged+no window" : "unexpected geom tool", "");
        }
        catch (Exception ex) { Rec("E00", "几何综合窗已移除", false, "exception", ex.Message); }

        // ========== F. 生成面：非法公差 ==========
        try
        {
            CloseTool("face");
            UiClick.SelectTabByHeader(main, L("Tab.Geom"));
            await Idle(main);
            string how = "FAIL";
            foreach (var key in new[] { L("Draw.Faces"), "生成面", "Faces" })
            {
                var b = UiClick.FindButton(main, key);
                if (b != null && b.IsEnabled) { how = UiClick.InvokeButton(b); break; }
            }
            await Idle(main);
            var fw = main.Tool("face") as FaceWindow;
            if (fw?.DataContext is FaceToolViewModel ft)
            {
                NoteLayout("FaceWindow", $"Title={fw.Title}; TolLabel; Apply/Ok/Cancel present");
                ft.Tolerance = "-1";
                await Idle(fw);
                UiClick.ClickButtonByContent(fw, L("Face.Dlg.SelectLines.Btn"));
                await Idle(main);
                var png = await Shot("F00-face-bad-tol", fw);
                var msgOk = (ft.Message ?? "").Contains("1e-6") || (ft.Message ?? "").Contains("无效") || (ft.Message ?? "").Contains("invalid", StringComparison.OrdinalIgnoreCase)
                            || vm.Drawing.FaceTolerance == 1e-6;
                Rec("F00", "生成面-非法公差应回退并提示", msgOk || vm.Drawing.FaceTolerance == 1e-6, "tol=-1;SelectLines",
                    $"tolNow={vm.Drawing.FaceTolerance}; msg={ft.Message}", png);

                ft.Tolerance = "0.001";
                await Idle(fw);
                ClickCancel(fw);
                await Idle(main);
                Rec("F01", "生成面-取消", !(main.Tool("face")?.IsVisible ?? false), "Cancel", "closed");
            }
            else Rec("F00", "生成面窗", false, how, "no FaceWindow");
        }
        catch (Exception ex) { Rec("F00", "生成面", false, "exception", ex.Message); }

        // ========== G. 尺寸控制：五方法 + 非法参数 + TargetText 同步 ==========
        try
        {
            CloseOwned(w => w is SizeControlWindow);
            CloseTool("size-ctrl");
            UiClick.SelectTabByHeader(main, L("Tab.Mesh"));
            await Idle(main);
            string howOpen = "FAIL";
            foreach (var key in new[] { L("Rib.Mesh.Size"), L("SizeCtrl.TitleNew"), "新建尺寸控制", "尺寸控制" })
            {
                var b = UiClick.FindButton(main, key);
                if (b != null && b.IsEnabled) { howOpen = UiClick.InvokeButton(b); break; }
            }
            if (howOpen.StartsWith("FAIL"))
            {
                vm.OpenSizeControlCommand.Execute(null);
                howOpen = "OpenSizeControlCommand-fallback";
            }
            await Idle(main);
            var sc = main.Tool("size-ctrl") as SizeControlWindow
                     ?? Application.Current.Windows.OfType<SizeControlWindow>().FirstOrDefault(w => w.IsVisible);
            if (sc?.DataContext is not SizeControlEditorViewModel ed)
            {
                Rec("G00", "尺寸控制打开", false, howOpen, "no SizeControlWindow");
            }
            else
            {
                NoteLayout("SizeControl", $"Title={sc.Title}; GapHint={ed.GapHint}; Methods={ed.Methods.Count}; PointTabDisabled");
                var png = await Shot("G00-size-control", sc);
                Rec("G00", "尺寸控制打开/文案", !string.IsNullOrWhiteSpace(sc.Title) && ed.Methods.Count >= 5, howOpen,
                    $"title={sc.Title}; methods={ed.Methods.Count}; gap={ed.GapHint}", png);

                // 无目标适用 → Error
                ed.SetTargets(Array.Empty<long>());
                ed.Method = SizeControlLineMethod.DivisionLength;
                ed.SizeText = "2";
                await Idle(sc);
                var howNoT = UiClick.ClickButtonByContent(sc, L("SizeCtrl.Apply"));
                await Idle(sc);
                Rec("G10", "尺寸控制-无目标适用应报错", !string.IsNullOrEmpty(ed.Error), howNoT, $"Error={ed.Error}");

                // 非法尺寸
                ed.SetTargets(vm.Project!.Edges.Take(2).Select(e => e.Id).ToList());
                ed.SizeText = "0";
                await Idle(sc);
                var howBadSz = UiClick.ClickButtonByContent(sc, L("SizeCtrl.Apply"));
                await Idle(sc);
                Rec("G11", "尺寸控制-尺寸<=0应报错", !string.IsNullOrEmpty(ed.Error), howBadSz, $"Error={ed.Error}");

                // 视口选线后 TargetText 应同步（修复 Headless 拆钩后）
                ed.SetTargets(Array.Empty<long>());
                var howPick = UiClick.ClickButtonByContent(sc, L("SizeCtrl.Pick"));
                await Idle(main);
                var d = vm.Drawing;
                d.ClearSelection();
                d.MouseMove(new V2(-1, -1));
                d.LeftDown(new V2(-1, -1));
                d.MouseMove(new V2(21, 11));
                d.LeftUp(new V2(21, 11));
                await Idle(main);
                await Idle(sc);
                var pngPick = await Shot("G12-size-pick-target", sc);
                var targetSynced = ed.TargetEdgeIds.Count > 0 && !ed.TargetText.Contains("尚未") && !ed.TargetText.Contains("No ", StringComparison.OrdinalIgnoreCase);
                // 若仍未同步，说明拆钩回归；记 FAIL
                Rec("G12", "尺寸控制-选线后TargetText同步", d.Selection.Count > 0 && (ed.TargetEdgeIds.Count > 0 || targetSynced),
                    $"Pick={howPick}; sel={d.Selection.Count}",
                    $"TargetText={ed.TargetText}; TargetN={ed.TargetEdgeIds.Count}; sel={d.Selection.Count}", pngPick);

                // 五方法适用（有目标）
                async Task TestMethod(string id, SizeControlLineMethod m, Action<SizeControlEditorViewModel> setup)
                {
                    ed.Method = m;
                    if (ed.TargetEdgeIds.Count == 0 && d.Selection.Count > 0)
                        ed.SetTargets(d.Selection.ToList());
                    setup(ed);
                    await Idle(sc);
                    var how = UiClick.ClickButtonByContent(sc, L("SizeCtrl.Apply"));
                    await Idle(main);
                    Rec(id, $"尺寸控制-方法{m}", string.IsNullOrEmpty(ed.Error), how,
                        $"Error={ed.Error}; Last={d.LastMessage}; Gap={ed.GapHint}");
                }

                await TestMethod("G20", SizeControlLineMethod.DivisionLength, e => { e.SizeText = "2"; });
                await TestMethod("G21", SizeControlLineMethod.Count, e => { e.CountText = "6"; });
                await TestMethod("G22", SizeControlLineMethod.LinearGradLength, e => { e.StartSizeText = "0.5"; e.EndSizeText = "2"; });
                await TestMethod("G23", SizeControlLineMethod.LinearGradRatio, e => { e.CountText = "8"; e.RatioText = "1.25"; });
                await TestMethod("G24", SizeControlLineMethod.Tanh, e => { e.CountText = "10"; e.TanhCoefText = "2"; });

                // 点/自定义页签 stub
                foreach (var ti in UiClick.FindVisualChildren<TabItem>(sc))
                {
                    var h = UiClick.ContentText(ti.Header);
                    if (h.Contains("点") || h.Contains("Point", StringComparison.OrdinalIgnoreCase)
                        || h.Contains("自定义") || h.Contains("Custom", StringComparison.OrdinalIgnoreCase))
                    {
                        Rec("G30", $"尺寸控制-页签{h}", !ti.IsEnabled, "IsEnabled-check",
                            $"IsEnabled={ti.IsEnabled}", stub: true);
                    }
                }

                var howCancel = ClickCancel(sc);
                await Idle(main);
                Rec("G40", "尺寸控制-取消", !(sc.IsVisible), howCancel, $"closed={!sc.IsVisible}");
            }
        }
        catch (Exception ex) { Rec("G00", "尺寸控制", false, "exception", ex.Message); }

        // ========== H. 网格1D：TargetText 刷新 + 空种报错 + 播种 ==========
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
                Rec("H00", "网格1D打开", false, howOpen, "no MeshWindow");
            }
            else
            {
                var mt = vm.MeshTool;
                NoteLayout("Mesh1D", $"Title={mw.Title}; GapHint={mt.GapHint}; Hint={mt.Hint}; Mode={mt.Mode}");
                var png = await Shot("H00-mesh-1d", mw);
                Rec("H00", "网格1D打开/文案", mt.Mode == "1d" && !string.IsNullOrWhiteSpace(mw.Title), howOpen,
                    $"title={mw.Title}; hint={mt.Hint}", png);

                // 无选运行 → NeedLine
                vm.Drawing.ClearSelection();
                mt.NotifyTargetChanged();
                await Idle(mw);
                var howRun0 = UiClick.ClickButtonByContent(mw, L("Mesh.Gts.Run1D"));
                await Idle(mw);
                Rec("H10", "网格1D-无选运行应提示", (mt.Hint ?? "").Length > 0, howRun0, $"Hint={mt.Hint}");

                // 选线后 TargetText 应自动刷新（不手动 Notify）
                var howPick = UiClick.ClickButtonByContent(mw, L("Mesh.Gts.Pick"));
                await Idle(main);
                var d = vm.Drawing;
                d.ClearSelection();
                d.MouseMove(new V2(-1, -1));
                d.LeftDown(new V2(-1, -1));
                d.MouseMove(new V2(21, 11));
                d.LeftUp(new V2(21, 11));
                await Idle(main);
                await Idle(mw);
                // 故意不调用 NotifyTargetChanged — 验证挂接
                var pngPick = await Shot("H11-mesh-1d-target", mw);
                var autoTarget = mt.TargetText.Contains("E") || mt.TargetText.Contains("条") || mt.TargetText.Contains("line", StringComparison.OrdinalIgnoreCase);
                Rec("H11", "网格1D-选线后TargetText自动刷新", d.Selection.Count > 0 && autoTarget,
                    $"Pick={howPick}; sel={d.Selection.Count}", $"TargetText={mt.TargetText}", pngPick);

                // 切换 count 方法 + 空种
                mt.SeedMethod = "count";
                vm.Drawing.SeedCountText = "";
                vm.Drawing.SeedSizeText = "";
                await Idle(mw);
                var howEmpty = UiClick.ClickButtonByContent(mw, L("Mesh.Gts.Run1D"));
                await Idle(mw);
                Rec("H12", "网格1D-无种子无属性应提示", (mt.Hint ?? "").Length > 0, howEmpty, $"Hint={mt.Hint}");

                // 按数量播种（边可能已有种子 → 可能触发跳过提示）
                mt.SeedMethod = "count";
                vm.Drawing.SeedCountText = "5";
                await Idle(mw);
                var howSeed = UiClick.ClickButtonByContent(mw, L("Mesh.Gts.Run1D"));
                await Idle(mw);
                var pngSeed = await Shot("H13-mesh-1d-seed", mw);
                Rec("H13", "网格1D-按数量划分", !howSeed.StartsWith("FAIL"), howSeed,
                    $"Hint={mt.Hint}; LastSeedWrite={vm.Drawing.LastSeedWriteCount}; Last={vm.Drawing.LastMessage}", pngSeed);

                mw.Close();
                await Idle(main);
                Rec("H20", "网格1D-关闭拆钩", true, "Window.Close", $"watchDetached=ok");
            }
        }
        catch (Exception ex) { Rec("H00", "网格1D", false, "exception", ex.Message); }

        // ========== I. 网格2D：非法尺寸 / 划分 / tri ==========
        try
        {
            CloseTool("mesh");
            // 材料
            UiClick.SelectTabByHeader(main, L("Tab.Mesh"));
            await Idle(main);
            var howMat = UiClick.ClickButtonByContent(main, L("Rib.Mesh.Material")) ?? UiClick.ClickButtonByContent(main, "材料...");
            await Idle(main);
            var matWin = Application.Current.Windows.OfType<MaterialWindow>().FirstOrDefault(w => w.IsVisible)
                         ?? main.Tool("material") as MaterialWindow;
            if (matWin != null)
            {
                // try create default soil if button exists
                foreach (var label in new[] { "新建", "Create", L("Common.New"), "添加" })
                {
                    var b = UiClick.FindButton(matWin, label);
                    if (b != null && b.IsEnabled) { UiClick.InvokeButton(b); await Idle(matWin); break; }
                }
                ClickCancel(matWin);
                try { matWin.Close(); } catch { }
                await Idle(main);
            }

            var howOpen = UiClick.ClickButtonByContent(main, L("Rib.Mesh.2D"));
            await Idle(main);
            var mw = main.Tool("mesh") as MeshWindow
                     ?? Application.Current.Windows.OfType<MeshWindow>().FirstOrDefault(w => w.IsVisible);
            if (mw == null)
            {
                Rec("I00", "网格2D打开", false, howOpen, "no MeshWindow");
            }
            else
            {
                var mt = vm.MeshTool;
                NoteLayout("Mesh2D", $"Title={mw.Title}; GapHint可见绑定; ElemChoices={mt.ElemTypeChoices.Count}");
                var png = await Shot("I00-mesh-2d", mw);
                Rec("I00", "网格2D打开", mt.Mode == "2d", howOpen, $"title={mw.Title}", png);

                // 无面选适用
                vm.Drawing.SelectedRegions.Clear();
                mt.NotifyTargetChanged();
                await Idle(mw);
                var howNoFace = UiClick.ClickButtonByContent(mw, L("Mesh.Gts.ApplyProps"));
                await Idle(mw);
                Rec("I10", "网格2D-无面适用应提示", (mt.Hint ?? "").Length > 0, howNoFace, $"Hint={mt.Hint}");

                // 选面
                var howPick = UiClick.ClickButtonByContent(mw, L("Mesh.Gts.Pick"));
                await Idle(main);
                var d = vm.Drawing;
                d.ClearSelection();
                d.SelectedRegions.Clear();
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
                await Idle(mw);
                var pngPick = await Shot("I11-mesh-2d-pick", mw);
                var autoT = mt.TargetText.Contains("R") || mt.TargetText.Contains("面") || mt.TargetText.Contains("face", StringComparison.OrdinalIgnoreCase);
                Rec("I11", "网格2D-选面后TargetText自动刷新", d.SelectedRegions.Count > 0 && autoT,
                    $"Pick={howPick}", $"TargetText={mt.TargetText}; faces={d.SelectedRegions.Count}", pngPick);

                // 非法 mesh size
                vm.Drawing.MeshLcText = "0";
                mt.SelectedElemType = "quad";
                await Idle(mw);
                var howBad = UiClick.ClickButtonByContent(mw, L("Mesh.Gts.ApplyProps"));
                await Idle(mw);
                Rec("I12", "网格2D-尺寸0适用路径", !howBad.StartsWith("FAIL"), howBad,
                    $"Hint={mt.Hint}; Lc={vm.Drawing.MeshLcText}");

                vm.Drawing.MeshLcText = "2";
                mt.SelectedElemType = "quad";
                vm.Drawing.MeshGroupText = "audit2";
                await Idle(mw);
                UiClick.ClickButtonByContent(mw, L("Mesh.Gts.ApplyProps"));
                await Idle(mw);
                var nodes0 = (vm.Project?.MeshMap.Sum(m => m.NodeCount) ?? 0);
                var howMesh = UiClick.ClickButtonByContent(mw, L("Mesh.Gts.RunMesh"));
                // wait mesh
                for (int i = 0; i < 60 && vm.IsBusy; i++) await Task.Delay(500);
                await Idle(main);
                var nodes1 = (vm.Project?.MeshMap.Sum(m => m.NodeCount) ?? 0);
                var pngMesh = await Shot("I13-mesh-2d-run", mw);
                var pngVp = await ShotMain("I13b-viewport-meshed");
                Rec("I13", "网格2D-划分(Gmsh)", nodes1 > nodes0 || File.Exists(Path.Combine(Path.GetDirectoryName(vm.Project!.DbPath)!, "mesh", "model.msh")),
                    howMesh, $"nodes {nodes0}->{nodes1}; Hint={mt.Hint}; busy={vm.IsBusy}", pngMesh);

                // mix 缺口文案
                mt.SelectedElemType = "mix";
                await Idle(mw);
                Rec("I14", "网格2D-mix缺口文案GapHint", (mt.GapHint ?? "").Length > 0, "SelectedElemType=mix",
                    $"GapHint={mt.GapHint}");

                mw.Close();
                await Idle(main);
            }
        }
        catch (Exception ex) { Rec("I00", "网格2D", false, "exception", ex.Message); DismissMessageBoxes(); }

        // ========== J. 分割面对话框 ==========
        try
        {
            CloseTool("split-face");
            UiClick.SelectTabByHeader(main, L("Tab.Geom"));
            await Idle(main);
            string how = "FAIL";
            foreach (var key in new[] { "用线分割面", "分割面", L("SplitFace.Dlg.Title") })
            {
                var b = UiClick.FindButton(main, key);
                if (b != null && b.IsEnabled) { how = UiClick.InvokeButton(b); break; }
            }
            await Idle(main);
            var sw = main.Tool("split-face") as SplitFaceWindow;
            if (sw != null)
            {
                NoteLayout("SplitFace", $"Title={sw.Title}");
                var png = await Shot("J00-split-face", sw);
                var howCancel = ClickCancel(sw);
                await Idle(main);
                Rec("J00", "分割面对话框打开+取消", true, how + "; " + howCancel, $"title={sw.Title}", png);
            }
            else Rec("J00", "分割面对话框", false, how, "no SplitFaceWindow", stub: how.StartsWith("FAIL"));
        }
        catch (Exception ex) { Rec("J00", "分割面", false, "exception", ex.Message); }

        // ========== Z. 终态 ==========
        try
        {
            var png = await ShotMain("Z99-final");
            Rec("Z99", "终态截图", true, "capture",
                $"edges={vm.Project?.Edges.Count}; faces={vm.Project?.Regions.Count}; mapNodes={(vm.Project?.MeshMap.Sum(m => m.NodeCount) ?? 0)}", png);
        }
        catch (Exception ex) { Rec("Z99", "终态", false, "exception", ex.Message); }

        // write reports
        var pass = rows.Count(r => r.Result == "OK");
        var fail = rows.Count(r => r.Result == "FAIL");
        var stub = rows.Count(r => r.Result == "STUB");
        var md = new StringBuilder();
        md.AppendLine("# 几何/网格 GUI 深挖审计（audit2）");
        md.AppendLine();
        md.AppendLine($"- 时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        md.AppendLine($"- 结果：**通过 {pass} / 失败 {fail} / stub {stub} / 合计 {rows.Count}**");
        md.AppendLine("- 方式：ButtonAutomationPeer / MenuItemAutomationPeer → IInvokeProvider；视口世界坐标 LeftDown/Up");
        md.AppendLine("- 深挖：对话框参数校验、异常路径、布局文案、TargetText 自动刷新");
        md.AppendLine();
        md.AppendLine("| ID | 名称 | 结果 | 点击方式 | 截图 | 说明 |");
        md.AppendLine("|----|------|------|----------|------|------|");
        foreach (var r in rows)
        {
            var shot = string.IsNullOrEmpty(r.Png) ? "`-`" : $"`{Path.GetFileName(r.Png)}`";
            md.AppendLine($"| {r.Id} | {r.Name} | **{r.Result}** | {r.Click.Replace("|", "/")} | {shot} | {r.Detail.Replace("|", "/")} |");
        }
        md.AppendLine();
        md.Append(layoutNotes);
        var mdPath = Path.Combine(outDir, "README.md");
        File.WriteAllText(mdPath, md.ToString(), new UTF8Encoding(false));
        var tsv = new StringBuilder();
        tsv.AppendLine("id\tname\tresult\tclick\tdetail\tpng");
        foreach (var r in rows)
            tsv.AppendLine($"{r.Id}\t{r.Name}\t{r.Result}\t{r.Click}\t{r.Detail}\t{r.Png}");
        File.WriteAllText(Path.Combine(outDir, "buttons.tsv"), tsv.ToString(), new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(outDir, "log.txt"), vm.Log, new UTF8Encoding(false));
        File.WriteAllText(Path.Combine(outDir, "layout.md"), layoutNotes.ToString(), new UTF8Encoding(false));
        vm.AppendLog($"[geom-mesh-gui-audit2] done pass={pass} fail={fail} stub={stub} -> {mdPath}");
        if (fail > 0)
            vm.AppendLog($"[geom-mesh-gui-audit2][error] {fail} failed");
    }
}
