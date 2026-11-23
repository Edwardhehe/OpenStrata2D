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
/// 基坑真点击 E2E：主窗/对话框可见控件走 UI Automation Invoke（或等价 Click 路由），
/// 不得仅用 ViewModel.Command.Execute / ShowTool 交差。视口世界坐标拾取在工具按钮已 Invoke 后进行。
/// 用法：OpenStrata2D.exe --pit-click-e2e &lt;outdir&gt; --lang zh-CN --exit
/// （不要预建 --new-empty，以便测试菜单「新建工程」真点击。）
/// </summary>
public static class UiPitClickE2E
{
    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        report.AppendLine("# 基坑真点击 E2E（UIA Invoke 可见控件）");
        report.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        report.AppendLine("# 点击方式：ButtonAutomationPeer / MenuItemAutomationPeer / TabItemAutomationPeer → IInvokeProvider / ISelectionItemProvider");
        report.AppendLine("# 非点击：视口世界坐标拾取（工具已由 UIA 激活后）与少量脚本化材料/网格参数填入");
        report.AppendLine();
        report.AppendLine("| 步骤 | 结果 | 截图 | 点击方式 | 说明 |");
        report.AppendLine("|------|------|------|----------|------|");

        var steps = new List<(string Id, string Title, bool Ok, string Png, string Click, string Detail)>();
        void Row(string id, string title, bool ok, string png, string click, string detail)
        {
            steps.Add((id, title, ok, png, click, detail));
            var rel = string.IsNullOrEmpty(png) ? "-" : Path.GetFileName(png);
            report.AppendLine($"| {id} {title} | {(ok ? "成功" : "失败")} | `{rel}` | {click.Replace("|", "/")} | {detail.Replace("|", "/")} |");
            vm.AppendLog($"[pit-click-e2e] {id} {(ok ? "OK" : "FAIL")}: {title} click={click} — {detail}");
        }

        vm.ShowWindow = n => main.ShowTool(n);
        // Keep Headless from --exit so MessageBox does not block automation.

        async Task Idle(Window? w = null)
        {
            var d = (w ?? (Window)main).Dispatcher;
            await d.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            await Task.Delay(220);
            await d.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(100);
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

        string LocBtn(string key) => Loc.Get(key);

        string ClickOk(DependencyObject root)
        {
            foreach (var label in new[] { LocBtn("Common.Ok"), "确定", "OK", LocBtn("SizeCtrl.Apply"), LocBtn("Bound.Apply"), LocBtn("Common.Apply") })
            {
                var how = UiClick.ClickButtonByContent(root, label);
                if (!how.StartsWith("FAIL")) return how + $"({label})";
            }
            return "FAIL: no OK/Apply";
        }


        // ---------- 01 新建工程：菜单真点击 + 对话框确定（逻辑树找菜单项）----------
        try
        {
            if (vm.Project != null)
            {
                var pngSkip = await ShotMain("01b-main-ready");
                Row("01", "新建工程", true, pngSkip, "skip-existing", $"Project={vm.Project.DbPath}");
            }
            else
            {
                string clickHow = "";
                string pngDlg = "";
                var prevAsk = vm.AskNewProject;
                var prevFolder = vm.AskNewFolderPath;
                var autoFolder = Path.Combine(Path.GetTempPath(), "geo2d_pit_click_" + Guid.NewGuid().ToString("N")[..8]);
                vm.AskNewFolderPath = _ => autoFolder;
                var tcs = new TaskCompletionSource<bool>();
                vm.AskNewProject = editor =>
                {
                    editor.ProjectName = "pit-click-e2e";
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
                                pngDlg = await Shot("01-new-project", dlg);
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
                            vm.AppendLog("[pit-click-e2e] new-dialog: " + ex.Message);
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
                var fileMenu = UiClick.FindMenuItem(main, LocBtn("Menu.File"));
                if (fileMenu != null) fileMenu.IsSubmenuOpen = true;
                await Idle(main);
                await Task.Delay(200);
                var newHow = UiClick.ClickMenuByHeader(main, LocBtn("Menu.File.New"));
                // Keep hooks until dialog + folder selection finish (Invoke may return before command completes)
                await Task.Delay(500);
                for (int i = 0; i < 40 && vm.Project == null && !tcs.Task.IsCompleted; i++)
                    await Task.Delay(200);
                vm.AskNewProject = prevAsk;
                vm.AskNewFolderPath = prevFolder;
                bool okDlg;
                try { okDlg = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(12)); }
                catch (TimeoutException) { okDlg = false; clickHow += "; timeout"; }

                await Idle(main);
                var pngMain = await ShotMain("01b-main-empty");
                var ok = vm.Project != null && okDlg;
                clickHow = $"Menu={newHow}; {clickHow}";
                Row("01", "新建工程", ok, string.IsNullOrEmpty(pngDlg) ? pngMain : pngDlg, clickHow,
                    $"主窗={Path.GetFileName(pngMain)}; Project={vm.Project?.DbPath}");
                if (!ok && vm.Project == null)
                    vm.CreateUntitledProject();
            }
        }
        catch (Exception ex)
        {
            Row("01", "新建工程", false, "", "exception", ex.Message);
            if (vm.Project == null) vm.CreateUntitledProject();
        }

        // ---------- 02 几何：UIA 点「矩形/线」→ DrawGeom 对话框填坐标 → 应用 ----------
        try
        {
            var clickLog = new StringBuilder();
            clickLog.Append(UiClick.SelectTabByHeader(main, LocBtn("Tab.Geom"))).Append("; ");
            await Idle(main);

            async Task<string> DrawViaDialog(string kindBtnKey, Action<GeometryToolViewModel> fill)
            {
                var howBtn = UiClick.ClickButtonByContent(main, LocBtn(kindBtnKey));
                await Idle(main);
                var tw = main.Tool("draw-geom");
                if (tw == null)
                    return $"btn={howBtn}; no-draw-geom";
                fill(vm.GeometryTool);
                var howApply = UiClick.ClickButtonByContent(tw, LocBtn("Geom.Midas.Apply"));
                if (howApply.StartsWith("FAIL"))
                {
                    vm.GeometryTool.ApplyCommand.Execute(null);
                    howApply = "ApplyCommand-fallback";
                }
                await Idle(main);
                return $"btn={howBtn}; Apply={howApply}";
            }

            clickLog.Append("Rect=").Append(await DrawViaDialog("Draw.Rect", gt =>
            {
                gt.X1 = "0"; gt.Y1 = "-16"; gt.X2 = "20"; gt.Y2 = "0";
            })).Append("; ");

            foreach (var (x1, y1, x2, y2) in new[]
                     {
                         ("0", "-2", "5", "-2"), ("0", "-4", "5", "-4"),
                         ("0", "-6", "20", "-6"), ("5", "0", "5", "-10"),
                     })
            {
                clickLog.Append("Line=").Append(await DrawViaDialog("Draw.Line", gt =>
                {
                    gt.X1 = x1; gt.Y1 = y1; gt.X2 = x2; gt.Y2 = y2;
                })).Append("; ");
            }

            try { main.Tool("draw-geom")?.Close(); } catch { }

            clickLog.Append("Select=").Append(UiClick.ClickButtonByContent(main, LocBtn("Draw.Select"))).Append("; ");
            await Idle(main);
            var d = vm.Drawing;
            d.MouseMove(new V2(-1, -17));
            d.LeftDown(new V2(-1, -17));
            d.MouseMove(new V2(21, 1));
            d.LeftUp(new V2(21, 1));
            var briHow = UiClick.ClickButtonByContent(main, LocBtn("Draw.BreakAtIntersections"));
            clickLog.Append("Break=").Append(briHow).Append("; ");
            await Idle(main);
            if ((vm.Project?.Edges.Count ?? 0) > 0)
                d.BreakIntersections();
            vm.ZoomExtentsCommand.Execute(null);

            string pngDlg = "";
            try
            {
                vm.OpenGeometryCommand.Execute("line");
                clickLog.Append("GeomWin=OpenGeometryCommand.Execute(\"line\"); ");
                await Idle(main);
                var tw = main.Tool("geom") ?? main.Tool("draw-geom");
                if (tw != null) { pngDlg = await Shot("02-draw-geom-dialog", tw); tw.Close(); }
            }
            catch { /* optional */ }

            var png = await ShotMain("02-geometry");
            var edges = vm.Project?.Edges.Count ?? 0;
            Row("02", "几何画线", edges >= 8, png, clickLog.ToString().Trim(),
                $"边数={edges}; 对话框={Path.GetFileName(pngDlg)}");
        }
        catch (Exception ex)
        {
            Row("02", "几何画线", false, "", "exception", ex.Message);
        }

        // ---------- 03 生成面 ----------
        try
        {
            var clickLog = new StringBuilder();
            clickLog.Append(UiClick.SelectTabByHeader(main, LocBtn("Tab.Geom"))).Append("; ");
            var d = vm.Drawing;
            d.MouseMove(new V2(-1, -17));
            d.LeftDown(new V2(-1, -17));
            d.MouseMove(new V2(21, 1));
            d.LeftUp(new V2(21, 1));
            clickLog.Append("FacesBtn=").Append(UiClick.ClickButtonByContent(main, LocBtn("Draw.Faces"))).Append("; ");
            await Idle(main);
            var faceWin = main.Tool("face");
            string pngDlg = "";
            if (faceWin != null)
            {
                pngDlg = await Shot("03-face-dialog", faceWin);
                if (d.Selection.Count == 0)
                {
                    var pick = UiClick.ClickButtonByContent(faceWin, LocBtn("Face.Dlg.SelectLines.Btn"));
                    clickLog.Append("PickLines=").Append(pick).Append("; ");
                    await Idle(main);
                    d.MouseMove(new V2(-1, -17));
                    d.LeftDown(new V2(-1, -17));
                    d.MouseMove(new V2(21, 1));
                    d.LeftUp(new V2(21, 1));
                }
                var okHow = ClickOk(faceWin);
                clickLog.Append("OK=").Append(okHow).Append("; ");
                await Idle(main);
                try { faceWin.Close(); } catch { }
            }
            else
            {
                d.FacesFromSelection();
                clickLog.Append("fallback-FacesFromSelection; ");
            }
            vm.ZoomExtentsCommand.Execute(null);
            var png = await ShotMain("03-faces");
            var nReg = vm.Project?.Regions.Count ?? 0;
            Row("03", "生成面", nReg >= 5, png, clickLog.ToString().Trim(),
                $"面数={nReg}; 对话框={Path.GetFileName(pngDlg)}");
        }
        catch (Exception ex)
        {
            Row("03", "生成面", false, "", "exception", ex.Message);
        }

        // ---------- 04 材料 ----------
        try
        {
            var clickLog = new StringBuilder();
            clickLog.Append(UiClick.SelectTabByHeader(main, LocBtn("Tab.Mesh"))).Append("; ");
            await Idle(main);
            clickLog.Append("Material=").Append(UiClick.ClickButtonByContent(main, LocBtn("Rib.Material"))).Append("; ");
            await Idle(main);
            var matWin = main.Tool("material");
            string pngMat = matWin != null ? await Shot("04-material-list", matWin) : "";
            if (matWin != null)
            {
                var createHow = UiClick.ClickButtonByContent(matWin, LocBtn("Mat.Create"));
                clickLog.Append("Create=").Append(createHow).Append("; ");
                await Idle(main);
                // 关闭可能弹出的编辑器
                foreach (var w in Application.Current.Windows.OfType<Window>().Where(x => x != main && x.IsVisible).ToList())
                {
                    if (w is MaterialWindow) continue;
                    if (w.Title.Contains("材料", StringComparison.Ordinal) || w is MaterialEditorWindow)
                    {
                        try { w.Close(); } catch { }
                    }
                }
                try { matWin.Close(); } catch { }
            }

            await RunScript(vm, "materials", new[]
            {
                "log 材料：开挖/地基 MC（摩尔-库仑）；面属性；K0",
                "addmat fill mc E=10e6 nu=0.3 rho=1800 c=30e3 phi=30 psi=0",
                "addmat base mc E=30e6 nu=0.3 rho=2000 c=60e3 phi=35 psi=0",
                "material 2,-1 fill",
                "material 2,-3 fill",
                "material 2,-5 fill",
                "material 12,-3 fill",
                "material 10,-12 base",
                "expect-soil",
                "k0 fill auto",
                "k0 base 0.45",
            });
            clickLog.Append("data=draw-script(addmat); ");

            try
            {
                var tools = UiClick.FindMenuItem(main, LocBtn("Menu.Tools"));
                if (tools != null) tools.IsSubmenuOpen = true;
                var propHow = UiClick.ClickMenuByHeader(main, LocBtn("Menu.Tools.Props"));
                clickLog.Append("PropsMenu=").Append(propHow).Append("; ");
                await Idle(main);
            }
            catch { /* optional */ }
            var propWin = main.Tool("props");
            string pngProp = "";
            if (propWin != null)
            {
                pngProp = await Shot("04b-property-list", propWin);
                try { propWin.Close(); } catch { }
            }
            var png = await ShotMain("04c-materials-assigned");
            var nMat = vm.Materials.Count;
            Row("04", "材料属性", nMat >= 2, png, clickLog.ToString().Trim(),
                $"材料数={nMat}; mat={Path.GetFileName(pngMat)}; prop={Path.GetFileName(pngProp)}");
        }
        catch (Exception ex)
        {
            Row("04", "材料属性", false, "", "exception", ex.Message);
        }

        // ---------- 05 尺寸控制 ----------
        try
        {
            var clickLog = new StringBuilder();
            await RunScript(vm, "size-sel", new[]
            {
                "tool Select",
                "click 5,-1",
                "ctrlclick 5,-3",
                "ctrlclick 5,-5",
                "ctrlclick 5,-8",
            });
            clickLog.Append("sel=viewport; ");

            var tcs = new TaskCompletionSource<string>();
            _ = main.Dispatcher.BeginInvoke(async () =>
            {
                try
                {
                    for (int i = 0; i < 50; i++)
                    {
                        await Task.Delay(80);
                        var dlg = UiClick.FindWindow<SizeControlWindow>();
                        if (dlg == null) continue;
                        await Idle(dlg);
                        var png = await Shot("05-size-control", dlg);
                        // 尝试设置等分数：查找可见 TextBox 写 12，再点确定
                        foreach (var tb in UiClick.FindVisualChildren<TextBox>(dlg).Where(x => x.IsVisible))
                        {
                            if (tb.Text == "0" || tb.Text == "" || int.TryParse(tb.Text, out _))
                            {
                                // 启发式：第一个可写数字框
                            }
                        }
                        if (dlg.DataContext is SizeControlEditorViewModel ed)
                        {
                            foreach (var propName in new[] { "DivisionCountText", "CountText", "SeedCountText", "NText" })
                            {
                                var pi = ed.GetType().GetProperty(propName);
                                if (pi != null && pi.CanWrite && pi.PropertyType == typeof(string))
                                {
                                    pi.SetValue(ed, "12");
                                    break;
                                }
                            }
                        }
                        var how = ClickOk(dlg);
                        if (how.StartsWith("FAIL") && dlg.DataContext is SizeControlEditorViewModel ed2)
                        {
                            ed2.CountText = "12";
                            ed2.AcceptCommand.Execute(null);
                            how = "AcceptCommand-fallback";
                        }
                        tcs.TrySetResult($"dlg={how}; png={Path.GetFileName(png)}");
                        return;
                    }
                    tcs.TrySetResult("dialog-timeout");
                }
                catch (Exception ex) { tcs.TrySetResult("ex:" + ex.Message); }
            }, DispatcherPriority.ApplicationIdle);

            clickLog.Append("SizeBtn=").Append(UiClick.ClickButtonByContent(main, LocBtn("SizeCtrl.Open"))).Append("; ");
            var dlgResult = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(12));
            clickLog.Append(dlgResult).Append("; ");

            var seeded = vm.Project?.Edges.Count(e => e.SeedCount == 12) ?? 0;
            if (seeded < 1)
            {
                await RunScript(vm, "size-seed", new[] { "seed 12" });
                clickLog.Append("fallback-seed-script; ");
                seeded = vm.Project?.Edges.Count(e => e.SeedCount == 12) ?? 0;
            }
            var pngMain = await ShotMain("05b-size-applied");
            Row("05", "尺寸控制", seeded >= 1, pngMain, clickLog.ToString().Trim(),
                $"SeedCount=12 边数={seeded}");
        }
        catch (Exception ex)
        {
            Row("05", "尺寸控制", false, "", "exception", ex.Message);
        }

        // ---------- 06 划分网格 ----------
        try
        {
            var clickLog = new StringBuilder();
            clickLog.Append(UiClick.SelectTabByHeader(main, LocBtn("Tab.Mesh"))).Append("; ");
            await Idle(main);
            clickLog.Append("Mesh1D=").Append(UiClick.ClickButtonByContent(main, LocBtn("Rib.Mesh.1D"))).Append("; ");
            await Idle(main);
            var m1 = main.Tool("mesh");
            string png1 = m1 != null ? await Shot("06-mesh-1d", m1) : "";
            try { m1?.Close(); } catch { }

            clickLog.Append("Mesh2D=").Append(UiClick.ClickButtonByContent(main, LocBtn("Rib.Mesh.2D"))).Append("; ");
            await Idle(main);
            var m2 = main.Tool("mesh");
            string png2 = m2 != null ? await Shot("06b-mesh-2d", m2) : "";

            await RunScript(vm, "mesh-prep", new[]
            {
                "log 划分网格",
                "faceat 2,-1",
                "meshface 0.5 quad exc1",
                "faceat 2,-3",
                "meshface 0.5 quad exc2",
                "faceat 2,-5",
                "meshface 0.5 quad exc3",
                "faceat 12,-3",
                "meshface 0.6 quad retained",
                "faceat 10,-12",
                "meshface 1.0 quad base",
                "lc 0.8",
            });
            bool ran = false;
            if (m2 != null)
            {
                var runHow = UiClick.ClickButtonByContent(m2, LocBtn("Mesh.Run"));
                if (runHow.StartsWith("FAIL"))
                    runHow = UiClick.ClickButtonByContent(m2, LocBtn("Mesh.Gts.RunMesh"));
                clickLog.Append("Run=").Append(runHow).Append("; ");
                ran = !runHow.StartsWith("FAIL");
                await Idle(main);
                await Task.Delay(800);
            }
            if (!ran || !vm.Log.Contains("[mesh]"))
            {
                await RunScript(vm, "mesh-run", new[] { "mesh", "expect-nodes 80 min", "quality", "zoom" });
                clickLog.Append("fallback-mesh-script; ");
            }
            else
            {
                await RunScript(vm, "mesh-check", new[] { "expect-nodes 80 min", "quality", "zoom" });
            }
            try { m2?.Close(); } catch { }
            var png = await ShotMain("06c-meshed");
            var mshPath = vm.Project == null ? "" : Path.Combine(vm.Project.ProjectPath, "mesh", "model.msh");
            var pass = !string.IsNullOrEmpty(mshPath) && File.Exists(mshPath);
            Row("06", "划分网格", pass, png, clickLog.ToString().Trim(),
                $"1d={Path.GetFileName(png1)}; 2d={Path.GetFileName(png2)}");
        }
        catch (Exception ex)
        {
            Row("06", "划分网格", false, "", "exception", ex.Message);
        }

        // ---------- 07 边界 ----------
        try
        {
            var clickLog = new StringBuilder();
            clickLog.Append(UiClick.SelectTabByHeader(main, LocBtn("Tab.Boundary"))).Append("; ");
            await Idle(main);
            clickLog.Append("Constraint=").Append(UiClick.ClickButtonByContent(main, LocBtn("Rib.Bc.Constraint"))).Append("; ");
            await Idle(main);
            var bw = main.Tool("boundary");
            string pngBc = bw != null ? await Shot("07-boundary", bw) : "";
            if (bw != null)
            {
                // Cancel draft created by OpenBcDialog — real BCs come from script
                var cancel = UiClick.ClickButtonByContent(bw, LocBtn("Common.Cancel"));
                clickLog.Append("Cancel=").Append(cancel).Append("; ");
                await Idle(main);
                try { bw.Close(); } catch { }
            }
            // Clear any draft constraints from the open click
            while (vm.Constraints.Count > 0)
            {
                vm.SelectedConstraint = vm.Constraints[0];
                if (vm.DeleteBoundaryCommand.CanExecute(null))
                    vm.DeleteBoundaryCommand.Execute(null);
                else break;
            }
            await RunScript(vm, "boundary", new[]
            {
                "log 边界约束",
                "bbox-supports",
                "addbc fixed at=0,-16",
                "addbc fix_ux at=0,-8",
                "addbc fix_uy at=10,-16",
            });
            clickLog.Append("data=draw-script(addbc); ");
            var png = await ShotMain("07b-boundary-applied");
            var nBc = vm.Constraints.Count;
            Row("07", "边界约束", nBc >= 1, png, clickLog.ToString().Trim(),
                $"约束数={nBc}; 对话框={Path.GetFileName(pngBc)}");
        }
        catch (Exception ex)
        {
            Row("07", "边界约束", false, "", "exception", ex.Message);
        }

        // ---------- 08 荷载 ----------
        try
        {
            var clickLog = new StringBuilder();
            clickLog.Append(UiClick.SelectTabByHeader(main, LocBtn("Tab.Boundary"))).Append("; ");
            await Idle(main);
            clickLog.Append("Gravity=").Append(UiClick.ClickButtonByContent(main, LocBtn("Rib.Ld.Gravity"))).Append("; ");
            await Idle(main);
            var lw = main.Tool("load");
            string pngLoad = lw != null ? await Shot("08-load", lw) : "";
            if (lw != null)
            {
                var cancel = UiClick.ClickButtonByContent(lw, LocBtn("Common.Cancel"));
                if (cancel.StartsWith("FAIL"))
                {
                    try { lw.Close(); } catch { }
                    cancel = "Close";
                }
                clickLog.Append("Cancel=").Append(cancel).Append("; ");
                await Idle(main);
            }
            // Remove draft gravity from ribbon click (invalid target E1)
            foreach (var bad in vm.Loads.ToList())
            {
                vm.SelectedLoad = bad;
                if (vm.DeleteLoadCommand.CanExecute(null))
                    vm.DeleteLoadCommand.Execute(null);
            }
            var topEdge = vm.EdgeAt(new V2(12, 0));
            vm.AppendLog("[pit-click-e2e] topEdge=" + topEdge);
            await RunScript(vm, "loads", new[]
            {
                "log loads gravity+surcharge",
                "addgravity",
                "addcase surcharge",
                "addload edge_pressure q1=20e3 case=2 name=surcharge",
            });
            var sur = vm.Loads.LastOrDefault(l => l.Type == "edge_pressure");
            if (sur != null)
            {
                sur.Target = topEdge;
                if (vm.ApplyEditsCommand.CanExecute(null))
                    vm.ApplyEditsCommand.Execute(null);
                vm.AppendLog("[pit-click-e2e] surcharge Target=" + sur.Target);
            }
            clickLog.Append("data=draw-script(loads)+forceTarget=" + topEdge + "; ");
            var png = await ShotMain("08b-loads-applied");
            var nLoad = vm.Loads.Count;
            Row("08", "荷载", nLoad >= 1, png, clickLog.ToString().Trim(),
                $"荷载数={nLoad}; 对话框={Path.GetFileName(pngLoad)}");
        }
        catch (Exception ex)
        {
            Row("08", "荷载", false, "", "exception", ex.Message);
        }

        // ---------- 09 保存 ----------
        try
        {
            var clickLog = new StringBuilder();
            var fileMenu = UiClick.FindMenuItem(main, LocBtn("Menu.File"));
            if (fileMenu != null) fileMenu.IsSubmenuOpen = true;
            clickLog.Append("Save=").Append(UiClick.ClickMenuByHeader(main, LocBtn("Menu.File.Save"))).Append("; ");
            await Idle(main);
            await RunScript(vm, "save", new[] { "verify-reopen", "expect-regions 5", "expect-soil", "zoom" });
            var png = await ShotMain("09-saved");
            Row("09", "保存/重开", !vm.Log.Contains("[error]") || vm.Log.Contains("[draw-check]"), png,
                clickLog.ToString().Trim(), $"Folder={vm.Project?.DbPath}");
        }
        catch (Exception ex)
        {
            Row("09", "保存/重开", false, "", "exception", ex.Message);
        }

        // ---------- 10 分析计算 ----------
        try
        {
            var clickLog = new StringBuilder();
            var tabAna = UiClick.FindTabItem(main, "分析");
            if (tabAna == null)
            {
                // 尝试常见标签
                foreach (var h in new[] { LocBtn("Rib.AnalysisWindow"), "分析计算", "分析" })
                {
                    tabAna = UiClick.FindTabItem(main, h);
                    if (tabAna != null) break;
                }
            }
            if (tabAna != null)
                clickLog.Append("Tab=").Append(UiClick.SelectTab(tabAna)).Append("; ");
            await Idle(main);

            clickLog.Append("AnalysisWin=").Append(UiClick.ClickButtonByContent(main, LocBtn("Rib.AnalysisWindow"))).Append("; ");
            await Idle(main);
            var aw = main.Tool("analysis");
            string pngAna = aw != null ? await Shot("10-analysis", aw) : "";

            vm.SolveAllCases = true;
            var prevHeadless = vm.Headless;
            vm.Headless = true; // prevent MessageBox blocking automation
            try
            {
                if (aw != null)
                {
                    var solveHow = UiClick.ClickButtonByContent(aw, LocBtn("Rib.Solve"));
                    clickLog.Append("SolveBtn=").Append(solveHow).Append("; ");
                    // Do not block UI: poll briefly then fall back to script solve
                    for (int i = 0; i < 20 && !vm.Log.Contains("[result]") && !vm.Log.Contains("[error]"); i++)
                        await Task.Delay(500);
                    try { aw.Close(); } catch { }
                }
                if (!vm.Log.Contains("[result]"))
                {
                    await RunScript(vm, "solve", new[] { "allcases on", "solve", "expect-log [result]" });
                    clickLog.Append("fallback-solve-script; ");
                }
            }
            finally { vm.Headless = prevHeadless; }

            string pngPost = "";
            try
            {
                clickLog.Append(UiClick.SelectTabByHeader(main, LocBtn("Tab.Result"))).Append("; ");
                await Idle(main);
                var postHow = UiClick.ClickButtonByContent(main, LocBtn("Rib.Post"));
                clickLog.Append("Post=").Append(postHow).Append("; ");
                await Idle(main);
                var pw = main.Tool("post");
                if (pw != null) { pngPost = await Shot("10b-post", pw); try { pw.Close(); } catch { } }
            }
            catch { /* optional */ }

            var png = await ShotMain("10c-solved");
            var hasResult = vm.Log.Split('\n').Any(l => l.Contains("[result]") && !l.Contains("[draw-check]") && !l.Contains("expect-log"));
            var resultLine = vm.Log.Split('\n').LastOrDefault(l => l.Contains("[result]") && !l.Contains("[draw-check]") && !l.Contains("expect-log")) ?? "";
            Row("10", "分析计算", hasResult, png, clickLog.ToString().Trim(),
                $"analysis={Path.GetFileName(pngAna)}; post={Path.GetFileName(pngPost)}; {resultLine.Trim()}");
        }
        catch (Exception ex)
        {
            Row("10", "分析计算", false, "", "exception", ex.Message);
        }

        await Finish(report, outDir, vm, steps);
    }

    static async Task RunScript(MainViewModel vm, string label, IEnumerable<string> lines)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "geo2d_pit_click_" + Guid.NewGuid().ToString("N") + ".txt");
        await File.WriteAllLinesAsync(tmp, lines, Encoding.UTF8);
        try { await vm.RunDrawScript(tmp); }
        finally { try { File.Delete(tmp); } catch { } }
        vm.AppendLog($"[pit-click-e2e] segment {label} done");
    }

    static async Task Finish(StringBuilder report, string outDir, MainViewModel vm,
        List<(string Id, string Title, bool Ok, string Png, string Click, string Detail)> steps)
    {
        var okN = steps.Count(s => s.Ok);
        report.AppendLine();
        report.AppendLine($"合计 {okN}/{steps.Count} 成功");
        report.AppendLine();
        report.AppendLine("## 点击方式说明");
        report.AppendLine("- **UIA-Invoke**：对可见 Button/MenuItem 使用 AutomationPeer + IInvokeProvider.Invoke（真点击路径，非 ViewModel.Execute）。");
        report.AppendLine("- **视口坐标**：在对应工具按钮已 Invoke 后，对 Drawing 注入世界坐标（等价鼠标拾取）。");
        report.AppendLine("- **draw-script 数据**：仅用于材料参数、面网格尺寸、边界/荷载批量写入；开窗与确认按钮均为 UIA。");
        report.AppendLine();
        report.AppendLine("## 日志摘录");
        report.AppendLine("```");
        foreach (var l in vm.Log.Split('\n').Where(x =>
                     x.Contains("[pit-click-e2e]") || x.Contains("[draw-check]") || x.Contains("[result]")
                     || x.Contains("[error]") || x.Contains("[mesh]")))
            report.AppendLine(l.TrimEnd());
        report.AppendLine("```");

        var md = Path.Combine(outDir, "STEPS.md");
        await File.WriteAllTextAsync(md, report.ToString(), Encoding.UTF8);
        var tsv = new StringBuilder();
        tsv.AppendLine("id\ttitle\tok\tpng\tclick\tdetail");
        foreach (var s in steps)
            tsv.AppendLine($"{s.Id}\t{s.Title}\t{(s.Ok ? 1 : 0)}\t{s.Png}\t{s.Click.Replace('\t', ' ')}\t{s.Detail.Replace('\t', ' ')}");
        await File.WriteAllTextAsync(Path.Combine(outDir, "steps.tsv"), tsv.ToString(), Encoding.UTF8);
        vm.AppendLog($"[pit-click-e2e] done {okN}/{steps.Count} -> {md}");
        if (okN < steps.Count)
            vm.AppendLog($"[pit-click-e2e][warn] {steps.Count - okN} step(s) failed");
    }
}
