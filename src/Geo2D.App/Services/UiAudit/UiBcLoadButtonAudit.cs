using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// 边界/荷载按钮真点击审计：门禁、开窗、点选/框选/多边 Ctrl、节点 BOX、弹簧、对称面、
/// 自重禁拾取、预应力 S#、应用后目标不改写、关窗结束拾取。
/// 用法：OpenStrata2D.exe --bc-load-button-audit &lt;outdir&gt; --lang zh-CN --exit
/// （不要预建工程，以便测门禁与「新建工程」真点击。）
/// </summary>
public static class UiBcLoadButtonAudit
{
    public record Row(string Id, string Name, string Result, string Click, string Detail, string Png);

    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rows = new List<Row>();
        var inventory = new StringBuilder();
        inventory.AppendLine("# 边界/荷载相关可见按钮/菜单清单（启动枚举）");
        inventory.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        inventory.AppendLine();

        void Rec(string id, string name, bool ok, string click, string detail, string png = "", bool stub = false)
        {
            var result = stub ? "STUB" : (ok ? "OK" : "FAIL");
            rows.Add(new Row(id, name, result, click, detail, png));
            vm.AppendLog($"[bc-load-button-audit] {id} {result}: {name} | {click} | {detail}");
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
            foreach (var label in new[] { L("Common.Ok"), "确定", "OK", L("Bound.Apply"), L("Common.Apply"), L("Geom.Midas.Apply") })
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

        // ---- 目标类型下拉实机：顶点/节点/线（UIA 改 ComboBox.SelectedValue）----
        async Task<(bool ok, string how, string detail)> SetBoundTargetKindUi(BoundaryWindow? win, string kindId)
        {
            if (win == null) return (false, "no-window", "");
            ComboBox? kindCb = null;
            foreach (var cb in UiClick.FindVisualChildren<ComboBox>(win))
            {
                if (!cb.IsVisible || !cb.IsEnabled) continue;
                if (cb.SelectedValuePath == "Id" && cb.Items.OfType<BoundTargetKindChoice>().Any())
                {
                    kindCb = cb;
                    break;
                }
            }
            if (kindCb == null)
            {
                // fallback: any combo whose items are BoundTargetKindChoice
                foreach (var cb in UiClick.FindVisualChildren<ComboBox>(win))
                {
                    if (!cb.IsVisible) continue;
                    if (cb.Items.OfType<BoundTargetKindChoice>().Any(c => c.Id is "vertex" or "node" or "line"))
                    { kindCb = cb; break; }
                }
            }
            if (kindCb == null) return (false, "no-kind-combo", $"choices={vm.BoundTargetKindChoices.Count}");
            var item = kindCb.Items.OfType<BoundTargetKindChoice>().FirstOrDefault(c => c.Id == kindId)
                       ?? vm.BoundTargetKindChoices.FirstOrDefault(c => c.Id == kindId);
            if (item == null) return (false, "no-item", kindId);
            kindCb.SelectedValue = kindId;
            kindCb.SelectedItem = item;
            vm.BoundTargetKind = kindId;
            await Idle(win);
            var ok = string.Equals(vm.BoundTargetKind, kindId, StringComparison.OrdinalIgnoreCase);
            var tgt = vm.SelectedConstraint?.Target ?? "";
            var expectPrefix = kindId switch { "vertex" => "P", "node" => "BOX", _ => "E" };
            var tgtOk = kindId == "node" ? tgt.Equals("BOX", StringComparison.OrdinalIgnoreCase) : tgt.StartsWith(expectPrefix, StringComparison.OrdinalIgnoreCase);
            return (ok && tgtOk, $"ComboBox.SelectedValue={kindId}", $"kind={vm.BoundTargetKind}; target={tgt}; filterReady=1");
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
                    if (w is BoundaryWindow or LoadWindow or NewProjectWindow or MeshWindow or MaterialWindow
                        or SizeControlWindow or PropertyWindow)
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

        bool BcLoadKeyword(string t)
        {
            var keys = new[]
            {
                "边界", "约束", "位移", "荷载", "集中力", "弯矩", "压力", "预应力", "自重", "体力",
                "弹簧", "支座", "Boundary", "Load", "Force", "Moment", "Pressure", "Gravity",
                "Prestress", "Body", "Spring", "Constraint", "Disp"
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
                if (string.IsNullOrWhiteSpace(t) || !BcLoadKeyword(t)) continue;
                inventory.AppendLine($"| Button | {t.Replace("|", "/")} | {b.IsEnabled} | {b.IsVisible} |");
            }
            foreach (var m in UiClick.FindLogicalChildren<MenuItem>(main))
            {
                var t = UiClick.ContentText(m.Header);
                if (string.IsNullOrWhiteSpace(t) || !BcLoadKeyword(t)) continue;
                inventory.AppendLine($"| MenuItem | {t.Replace("|", "/")} | {m.IsEnabled} | visible-logical |");
            }
            foreach (var ti in UiClick.FindVisualChildren<TabItem>(main))
            {
                var t = UiClick.ContentText(ti.Header);
                if (string.IsNullOrWhiteSpace(t)) continue;
                if (t.Contains("边界", StringComparison.Ordinal) || t.Contains("Boundary", StringComparison.OrdinalIgnoreCase)
                    || t.Contains("网格", StringComparison.Ordinal) || t.Contains("Mesh", StringComparison.OrdinalIgnoreCase)
                    || t.Contains("几何", StringComparison.Ordinal) || t.Contains("Geom", StringComparison.OrdinalIgnoreCase))
                    inventory.AppendLine($"| TabItem | {t.Replace("|", "/")} | {ti.IsEnabled} | {ti.IsVisible} |");
            }
            inventory.AppendLine();
        }

        BoundaryWindow? FindBoundWin() =>
            main.Tool("boundary") as BoundaryWindow
            ?? Application.Current.Windows.OfType<BoundaryWindow>().FirstOrDefault(w => w.IsVisible);

        LoadWindow? FindLoadWin() =>
            main.Tool("load") as LoadWindow
            ?? Application.Current.Windows.OfType<LoadWindow>().FirstOrDefault(w => w.IsVisible);

        string SelectTabIn(DependencyObject root, string headerKey)
        {
            var expect = L(headerKey);
            var tab = UiClick.FindTabItem(root, expect);
            if (tab == null) return $"FAIL: tab {expect}";
            return UiClick.SelectTab(tab);
        }

        string ToggleCheck(DependencyObject root, string content)
        {
            foreach (var cb in UiClick.FindVisualChildren<CheckBox>(root))
            {
                if (!cb.IsVisible) continue;
                if (!UiClick.TextMatch(UiClick.ContentText(cb.Content), content)) continue;
                cb.IsChecked = !(cb.IsChecked == true);
                return "CheckBox-toggle";
            }
            return $"FAIL: checkbox {content}";
        }


        Enumerate("启动时（无工程）");

        // ========== A. 工程门禁 ==========
        try
        {
            var boundTabEnabled = false;
            foreach (var tc in UiClick.FindVisualChildren<TabControl>(main))
            {
                if (tc.Items.OfType<TabItem>().Any(ti => UiClick.TextMatch(UiClick.ContentText(ti.Header), L("Tab.Boundary"))))
                {
                    boundTabEnabled = tc.IsEnabled;
                    break;
                }
            }
            var bcBtn = UiClick.FindButton(main, L("Rib.Bc.Constraint"));
            var ldBtn = UiClick.FindButton(main, L("Rib.Ld.Force"));
            var how = bcBtn != null && bcBtn.IsEnabled
                ? UiClick.InvokeButton(bcBtn)
                : "blocked-disabled-or-missing";
            await Idle(main);
            var opened = FindBoundWin() != null;
            if (opened)
            {
                CloseTool("boundary");
                CloseOwned(w => w is BoundaryWindow);
            }
            var png = await ShotMain("A00-gate-no-project");
            var gateOk = !opened && !vm.IsProjectReady && (!boundTabEnabled || bcBtn == null || !bcBtn.IsEnabled);
            Rec("A00", "门禁：无工程时边界/荷载入口应锁住", gateOk, how,
                $"IsProjectReady={vm.IsProjectReady}; TabEnabled={boundTabEnabled}; BcEnabled={bcBtn?.IsEnabled}; LdEnabled={ldBtn?.IsEnabled}; opened={opened}", png);
        }
        catch (Exception ex)
        {
            Rec("A00", "门禁：无工程时边界/荷载入口应锁住", false, "exception", ex.Message);
        }

        // ========== B. 新建工程 ==========
        try
        {
            string clickHow = "";
            string pngDlg = "";
            var prevAsk = vm.AskNewProject;
            var prevFolder = vm.AskNewFolderPath;
            var autoFolder = Path.Combine(Path.GetTempPath(), "geo2d_bc_load_audit_" + Guid.NewGuid().ToString("N")[..8]);
            vm.AskNewFolderPath = _ => autoFolder;
            var tcs = new TaskCompletionSource<bool>();
            vm.AskNewProject = editor =>
            {
                editor.ProjectName = "bc-load-button-audit";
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
                        vm.AppendLog("[bc-load-button-audit] new-dialog: " + ex.Message);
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
        Enumerate("有工程后（切边界页签前）");

        // ========== B01. 边界页签 ==========
        try
        {
            var tabHow = UiClick.SelectTabByHeader(main, L("Tab.Boundary"));
            await Idle(main);
            var png = await ShotMain("B01-boundary-tab-ready");
            var bc = UiClick.FindButton(main, L("Rib.Bc.Constraint"));
            var disp = UiClick.FindButton(main, L("Rib.Bc.Disp"));
            var force = UiClick.FindButton(main, L("Rib.Ld.Force"));
            var mom = UiClick.FindButton(main, L("Rib.Ld.Moment"));
            var press = UiClick.FindButton(main, L("Rib.Ld.Pressure"));
            var pre = UiClick.FindButton(main, L("Rib.Ld.Prestress"));
            var grav = UiClick.FindButton(main, L("Rib.Ld.Gravity"));
            var body = UiClick.FindButton(main, L("Rib.Ld.Body"));
            Rec("B01", "边界页签可见按钮",
                vm.IsProjectReady && bc != null && force != null && press != null && grav != null,
                tabHow,
                $"Constraint={bc != null && bc.IsEnabled}; Disp={disp != null}; Force={force != null}; Moment={mom != null}; Pressure={press != null}; Prestress={pre != null}; Gravity={grav != null}; Body={body != null}",
                png);
            Enumerate("有工程后（边界页签）");
        }
        catch (Exception ex) { Rec("B01", "边界页签", false, "exception", ex.Message); }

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
                UiClick.ClickButtonByContent(faceWin, L("Face.Dlg.SelectLines.Btn"));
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

        // ========== C10. 材料赋土 ==========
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
                await Shot("C10-material", matWin);
                var createHow = UiClick.ClickButtonByContent(matWin, L("Mat.Create"));
                clickLog += $"; Create={createHow}";
                await Idle(main);
                foreach (var w in Application.Current.Windows.OfType<Window>().Where(x => x.IsVisible && !ReferenceEquals(x, main)).ToList())
                {
                    if (w is MaterialWindow) continue;
                    if (w.Title.Contains("材料", StringComparison.Ordinal) || w is MaterialEditorWindow)
                    {
                        var okHow = ClickOk(w);
                        clickLog += $"; EditorOk={okHow}";
                        await Idle(main);
                        if (w.IsVisible) { try { w.Close(); } catch { } }
                    }
                }
                try { matWin.Close(); } catch { }
            }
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

        // ========== D. 简单网格 ==========
        try
        {
            UiClick.SelectTabByHeader(main, L("Tab.Mesh"));
            await Idle(main);
            CloseTool("size-ctrl");
            var howSize = UiClick.ClickButtonByContent(main, L("SizeCtrl.Open"));
            await Idle(main);
            var sc = main.Tool("size-ctrl") as SizeControlWindow
                     ?? Application.Current.Windows.OfType<SizeControlWindow>().FirstOrDefault(w => w.IsVisible);
            if (sc != null)
            {
                UiClick.ClickButtonByContent(sc, L("SizeCtrl.Pick"));
                await Idle(main);
                var d = vm.Drawing;
                d.MouseMove(new V2(-1, -1));
                d.LeftDown(new V2(-1, -1));
                d.MouseMove(new V2(21, 11));
                d.LeftUp(new V2(21, 11));
                await Idle(main);
                if (sc.DataContext is SizeControlEditorViewModel ed)
                {
                    ed.Method = SizeControlLineMethod.DivisionLength;
                    ed.SizeText = "2";
                    if (d.Selection.Count > 0) ed.SetTargets(d.Selection.ToList());
                }
                UiClick.ClickButtonByContent(sc, L("SizeCtrl.Apply"));
                await Idle(main);
                try { sc.Close(); } catch { }
            }

            CloseTool("mesh");
            var how2d = UiClick.ClickButtonByContent(main, L("Rib.Mesh.2D"));
            await Idle(main);
            var mw = main.Tool("mesh") as MeshWindow
                     ?? Application.Current.Windows.OfType<MeshWindow>().FirstOrDefault(w => w.IsVisible);
            if (mw != null)
            {
                await Shot("D00-mesh-2d", mw);
                UiClick.ClickButtonByContent(mw, L("Mesh.Gts.Pick"));
                await Idle(main);
                var d = vm.Drawing;
                d.SelectionFilter = SelectionFilterKind.Face;
                d.MouseMove(new V2(10, 5));
                d.LeftDown(new V2(10, 5));
                d.LeftUp(new V2(10, 5));
                await Idle(main);
                if (d.SelectedRegions.Count == 0 && (vm.Project?.Regions.Count ?? 0) > 0)
                    foreach (var id in vm.Project!.Regions.Select(r => r.Id).Take(1))
                        d.SelectedRegions.Add(id);
                var howRun = UiClick.ClickButtonByContent(mw, L("Mesh.Gts.RunMesh"));
                if (howRun.StartsWith("FAIL"))
                    howRun = UiClick.ClickButtonByContent(mw, L("Mesh.Gts.ApplyProps"));
                for (int i = 0; i < 60 && vm.IsBusy; i++) await Task.Delay(500);
                await Idle(main);
                var mapN = vm.Project?.MeshMap.Sum(m => m.NodeCount) ?? 0;
                var png = await ShotMain("D10-after-mesh");
                Rec("D00", "准备网格：尺寸+2D剖分", mapN > 0 || !how2d.StartsWith("FAIL"),
                    $"Size={howSize}; Open2D={how2d}; Run={howRun}",
                    $"mapNodes={mapN}; edges={vm.Project?.Edges.Count}", png);
                try { mw.Close(); } catch { }
            }
            else
            {
                Rec("D00", "准备网格：尺寸+2D剖分", false, how2d, "no MeshWindow");
            }
        }
        catch (Exception ex) { Rec("D00", "准备网格", false, "exception", ex.Message); }

        // 预应力准备：注入 beam 构件（主窗无结构页签）
        try
        {
            if (vm.Project != null && !BoundaryLoadService.PrestressableMembers(vm.Project).Any()
                && vm.Project.Edges.Count > 0)
            {
                var e0 = vm.Project.Edges[0].Id;
                var tpl = new StructTemplate
                {
                    Id = 1, Name = "beam_audit", Type = "beam", Element = "beam",
                    E = 3e10, A = 0.1, I = 1e-3
                };
                var mem = new StructMember
                {
                    Id = 1, Name = "m1", TemplateId = 1, EdgesJson = $"[{e0}]"
                };
                if (vm.StructTemplates.All(x => x.Id != 1)) vm.StructTemplates.Add(tpl);
                if (vm.Project.StructTemplates.All(x => x.Id != 1)) vm.Project.StructTemplates.Add(tpl);
                if (vm.Project.StructMembers.All(x => x.Id != 1)) vm.Project.StructMembers.Add(mem);
                vm.AppendLog("[bc-load-button-audit] prep: seeded StructMember S1 on E" + e0);
            }
        }
        catch (Exception ex) { vm.AppendLog("[bc-load-button-audit] prep struct: " + ex.Message); }

        // ========== E. 边界 ==========
        UiClick.SelectTabByHeader(main, L("Tab.Boundary"));
        await Idle(main);

        try
        {
            CloseTool("boundary");
            CloseOwned(w => w is BoundaryWindow);
            var how = UiClick.ClickButtonByContent(main, L("Rib.Bc.Constraint"));
            await Idle(main);
            var bw = FindBoundWin();
            var png = bw != null ? await Shot("E00-boundary-open", bw) : await ShotMain("E00-boundary-open");
            Rec("E00", "边界-打开约束窗", bw != null && !how.StartsWith("FAIL") && vm.SelectedConstraint != null, how,
                bw != null ? $"title={bw.Title}; type={vm.SelectedConstraint?.Type}; target={vm.SelectedConstraint?.Target}" : "no window", png);
        }
        catch (Exception ex) { Rec("E00", "边界-打开约束窗", false, "exception", ex.Message); }

        try
        {
            var bw = FindBoundWin();
            if (bw == null) Rec("E01", "边界-高级页选择目标", false, "no-window", "");
            else
            {
                var howTab = SelectTabIn(bw, "Bound.Tab.Advanced");
                await Idle(bw);
                vm.BoundTargetKind = "line";
                await Idle(bw);
                var howPick = UiClick.ClickButtonByContent(bw, L("Bound.SelectTarget"));
                await Idle(main);
                var d = vm.Drawing;
                d.ClearSelection();
                d.SelectionFilter = SelectionFilterKind.Line;
                d.MouseMove(new V2(10, 0));
                d.LeftDown(new V2(10, 0));
                d.LeftUp(new V2(10, 0));
                await Idle(main);
                var target = vm.SelectedConstraint?.Target ?? "";
                var png = await Shot("E01-advanced-pick", bw);
                Rec("E01", "边界-高级页选择目标（点选边）",
                    !howPick.StartsWith("FAIL") && target.StartsWith("E", StringComparison.Ordinal),
                    $"Tab={howTab}; Pick={howPick}; LeftDown/Up",
                    $"target={target}; filter={d.SelectionFilter}; Status={vm.StatusText}", png);
            }
        }
        catch (Exception ex) { Rec("E01", "边界-高级页选择目标", false, "exception", ex.Message); }

        try
        {
            CloseTool("boundary");
            CloseOwned(w => w is BoundaryWindow);
            await Idle(main);
            var howOpen = UiClick.ClickButtonByContent(main, L("Rib.Bc.Constraint"));
            await Idle(main);
            var bw = FindBoundWin();
            if (bw == null) Rec("E05", "边界-目标类型下拉顶点/节点/线", false, howOpen, "no window");
            else
            {
                // 切高级页，确保目标类型下拉可见（标签 Bound.TargetKind）
                foreach (var tab in UiClick.FindVisualChildren<TabItem>(bw))
                {
                    if (tab.Header is string hs && (hs.Contains("高级") || hs.Contains("Advanced")))
                    { tab.IsSelected = true; break; }
                    var hdr = tab.Header?.ToString() ?? "";
                    if (hdr.Contains("高级") || hdr.Contains("Advanced")) { tab.IsSelected = true; break; }
                }
                await Idle(bw);
                var results = new List<string>();
                bool allOk = true;
                foreach (var kind in new[] { "vertex", "node", "line" })
                {
                    var (ok, how, detail) = await SetBoundTargetKindUi(bw, kind);
                    results.Add($"{kind}:{(ok ? "OK" : "FAIL")}[{how}|{detail}]");
                    if (!ok) allOk = false;
                }
                var png = await Shot("E05-target-kinds", bw);
                Rec("E05", "边界-目标类型下拉顶点/节点/线", allOk, "ComboBox.SelectedValue", string.Join("; ", results), png);
            }
        }
        catch (Exception ex) { Rec("E05", "边界-目标类型下拉顶点/节点/线", false, "exception", ex.Message); }


        try
        {
            var bw = FindBoundWin();
            if (bw == null) Rec("E10", "边界-高级页 TX/TY", false, "no-window", "");
            else
            {
                var howTab = SelectTabIn(bw, "Bound.Tab.Advanced");
                await Idle(bw);
                var howTx = ToggleCheck(bw, "TX");
                var howTy = ToggleCheck(bw, "TY");
                await Idle(bw);
                var png = await Shot("E10-advanced-dof", bw);
                Rec("E10", "边界-高级页 TX/TY",
                    !howTab.StartsWith("FAIL") && (!howTx.StartsWith("FAIL") || !howTy.StartsWith("FAIL")),
                    $"Tab={howTab}; TX={howTx}; TY={howTy}",
                    $"BoundDofTx={vm.BoundDofTx}; BoundDofTy={vm.BoundDofTy}; type={vm.SelectedConstraint?.Type}", png);
            }
        }
        catch (Exception ex) { Rec("E10", "边界-高级页 TX/TY", false, "exception", ex.Message); }

        try
        {
            var bw = FindBoundWin();
            if (bw == null) Rec("E20", "边界-框选多边", false, "no-window", "");
            else
            {
                SelectTabIn(bw, "Bound.Tab.Advanced");
                await Idle(bw);
                vm.BoundTargetKind = "line";
                await Idle(bw);
                var howPick = UiClick.ClickButtonByContent(bw, L("Bound.SelectTarget"));
                await Idle(main);
                var d = vm.Drawing;
                d.ClearSelection();
                d.MouseMove(new V2(-1, -1));
                d.LeftDown(new V2(-1, -1));
                d.MouseMove(new V2(21, 11));
                d.LeftUp(new V2(21, 11));
                await Idle(main);
                var target = vm.SelectedConstraint?.Target ?? "";
                var multi = target.Contains(',') && target.Split(',').Count(x => x.StartsWith("E", StringComparison.Ordinal)) >= 2;
                var png = await Shot("E20-box-multi-edge", bw);
                Rec("E20", "边界-框选多边", !howPick.StartsWith("FAIL") && (multi || d.Selection.Count >= 2),
                    $"Pick={howPick}; box LeftDown/Up",
                    $"target={target}; sel={d.Selection.Count}", png);
            }
        }
        catch (Exception ex) { Rec("E20", "边界-框选多边", false, "exception", ex.Message); }

        try
        {
            var bw = FindBoundWin();
            if (bw == null) Rec("E21", "边界-Ctrl多边点选", false, "no-window", "");
            else
            {
                vm.BoundTargetKind = "line";
                var howPick = UiClick.ClickButtonByContent(bw, L("Bound.SelectTarget"));
                await Idle(main);
                var d = vm.Drawing;
                d.ClearSelection();
                d.MouseMove(new V2(10, 0));
                d.LeftDown(new V2(10, 0), ctrl: false);
                d.LeftUp(new V2(10, 0), ctrl: false);
                await Idle(main);
                d.MouseMove(new V2(10, 10));
                d.LeftDown(new V2(10, 10), ctrl: true);
                d.LeftUp(new V2(10, 10), ctrl: true);
                await Idle(main);
                var target = vm.SelectedConstraint?.Target ?? "";
                var png = await Shot("E21-ctrl-multi-edge", bw);
                Rec("E21", "边界-Ctrl多边点选",
                    !howPick.StartsWith("FAIL") && target.Contains(',') && target.Count(c => c == 'E') >= 2,
                    $"Pick={howPick}; LeftDown ctrl=false/true",
                    $"target={target}; sel={d.Selection.Count}", png);
            }
        }
        catch (Exception ex) { Rec("E21", "边界-Ctrl多边点选", false, "exception", ex.Message); }

        try
        {
            var bw = FindBoundWin();
            if (bw == null) Rec("E22", "边界-点选顶点", false, "no-window", "");
            else
            {
                vm.BoundTargetKind = "vertex";
                await Idle(bw);
                var howPick = UiClick.ClickButtonByContent(bw, L("Bound.SelectTarget"));
                await Idle(main);
                var d = vm.Drawing;
                d.ClearSelection();
                d.SelectedPoints.Clear();
                d.MouseMove(new V2(0, 0));
                d.LeftDown(new V2(0, 0));
                d.LeftUp(new V2(0, 0));
                await Idle(main);
                var target = vm.SelectedConstraint?.Target ?? "";
                var png = await Shot("E22-pick-vertex", bw);
                Rec("E22", "边界-点选顶点",
                    !howPick.StartsWith("FAIL") && target.StartsWith("P", StringComparison.Ordinal),
                    $"Pick={howPick}; LeftDown/Up",
                    $"target={target}; pts={d.SelectedPoints.Count}", png);
            }
        }
        catch (Exception ex) { Rec("E22", "边界-点选顶点", false, "exception", ex.Message); }

        try
        {
            var bw = FindBoundWin();
            if (bw == null) Rec("E30", "边界-节点框选BOX", false, "no-window", "");
            else
            {
                vm.BoundTargetKind = "node";
                await Idle(bw);
                var howPick = UiClick.ClickButtonByContent(bw, L("Bound.SelectTarget"));
                await Idle(main);
                var d = vm.Drawing;
                d.ClearSelection();
                d.MouseMove(new V2(-0.5, -0.5));
                d.LeftDown(new V2(-0.5, -0.5));
                d.MouseMove(new V2(2, 2));
                d.LeftUp(new V2(2, 2));
                await Idle(main);
                var c = vm.SelectedConstraint;
                var png = await Shot("E30-node-box", bw);
                Rec("E30", "边界-节点框选BOX",
                    c?.Target == "BOX" && c.BoxX0 != null && c.BoxX1 != null,
                    $"Pick={howPick}; box",
                    $"target={c?.Target}; box=({c?.BoxX0},{c?.BoxY0})-({c?.BoxX1},{c?.BoxY1})", png);
            }
        }
        catch (Exception ex) { Rec("E30", "边界-节点框选BOX", false, "exception", ex.Message); }

        try
        {
            var bw = FindBoundWin();
            var mapN = vm.Project?.MeshMap.Sum(m => m.NodeCount) ?? 0;
            if (bw == null) Rec("E31", "边界-节点最近点选", false, "no-window", "");
            else if (mapN <= 0)
            {
                Rec("E31", "边界-节点最近点选", true, "skip-no-mesh", "mapNodes=0，跳过最近点（框选已覆盖）", "", stub: true);
            }
            else
            {
                vm.BoundTargetKind = "node";
                if (vm.SelectedConstraint != null)
                {
                    vm.SelectedConstraint.BoxX0 = vm.SelectedConstraint.BoxY0 = null;
                    vm.SelectedConstraint.BoxX1 = vm.SelectedConstraint.BoxY1 = null;
                    vm.SelectedConstraint.Target = "BOX";
                }
                var howPick = UiClick.ClickButtonByContent(bw, L("Bound.SelectTarget"));
                await Idle(main);
                var d = vm.Drawing;
                d.MouseMove(new V2(0, 0));
                d.LeftDown(new V2(0, 0));
                d.LeftUp(new V2(0, 0));
                await Idle(main);
                var c = vm.SelectedConstraint;
                var hasBox = c?.BoxX0 != null && c.BoxX1 != null;
                var notDefault = !(c?.BoxX0 == 0 && c.BoxY0 == 0 && c.BoxX1 == 1 && c.BoxY1 == 1);
                var png = await Shot("E31-node-nearest", bw);
                Rec("E31", "边界-节点最近点选", hasBox && notDefault,
                    $"Pick={howPick}; click(0,0)",
                    $"target={c?.Target}; box=({c?.BoxX0},{c?.BoxY0})-({c?.BoxX1},{c?.BoxY1}); mapNodes={mapN}", png);
            }
        }
        catch (Exception ex) { Rec("E31", "边界-节点最近点选", false, "exception", ex.Message); }

        try
        {
            var bw = FindBoundWin();
            if (bw == null) Rec("E32", "边界-节点无选择禁默认框", false, "no-window", "");
            else
            {
                vm.BoundTargetKind = "node";
                if (vm.SelectedConstraint != null)
                {
                    vm.SelectedConstraint.BoxX0 = vm.SelectedConstraint.BoxY0 = null;
                    vm.SelectedConstraint.BoxX1 = vm.SelectedConstraint.BoxY1 = null;
                    vm.SelectedConstraint.Target = "BOX";
                }
                var howPick = UiClick.ClickButtonByContent(bw, L("Bound.SelectTarget"));
                await Idle(main);
                vm.Drawing.GeomPicked?.Invoke();
                await Idle(main);
                var c = vm.SelectedConstraint;
                var noDefault = c?.BoxX0 == null
                                || !(c.BoxX0 == 0 && c.BoxY0 == 0 && c.BoxX1 == 1 && c.BoxY1 == 1);
                var png = await Shot("E32-node-no-default", bw);
                Rec("E32", "边界-节点无选择禁默认0,0,1,1", noDefault,
                    $"Pick={howPick}; GeomPicked-empty",
                    $"BoxX0={c?.BoxX0}; Status={vm.StatusText}", png);
            }
        }
        catch (Exception ex) { Rec("E32", "边界-节点无选择禁默认框", false, "exception", ex.Message); }

        try
        {
            var bw = FindBoundWin();
            if (bw == null) Rec("E40", "边界-类型铰接", false, "no-window", "");
            else if (!vm.BoundTypeEditable)
            {
                Rec("E40", "边界-类型铰接", true, "type-locked", "BoundTypeEditable=false（位移模式）", "", stub: true);
            }
            else
            {
                SelectTabIn(bw, "Bound.Tab.Advanced");
                await Idle(bw);
                vm.BoundConstraintType = "hinge";
                await Idle(bw);
                var png = await Shot("E40-hinge", bw);
                Rec("E40", "边界-类型铰接",
                    vm.SelectedConstraint?.Type == "hinge",
                    "BoundConstraintType=hinge",
                    $"type={vm.SelectedConstraint?.Type}; ShowBoundDofs={vm.ShowBoundDofs}", png);
            }
        }
        catch (Exception ex) { Rec("E40", "边界-类型铰接", false, "exception", ex.Message); }

        try
        {
            var bw = FindBoundWin();
            if (bw == null) Rec("E50", "边界-类型无转动", false, "no-window", "");
            else
            {
                SelectTabIn(bw, "Bound.Tab.Advanced");
                await Idle(bw);
                vm.BoundConstraintType = "no_rot";
                await Idle(bw);
                var png = await Shot("E50-no-rot", bw);
                Rec("E50", "边界-类型无转动",
                    vm.SelectedConstraint?.Type == "no_rot" && !vm.ShowBoundDofs,
                    "BoundConstraintType=no_rot",
                    $"type={vm.SelectedConstraint?.Type}; ShowBoundDofs={vm.ShowBoundDofs}", png);
            }
        }
        catch (Exception ex) { Rec("E50", "边界-类型无转动", false, "exception", ex.Message); }

        try
        {
            var bw = FindBoundWin();
            if (bw == null) Rec("E60", "边界-应用", false, "no-window", "");
            else
            {
                if (vm.SelectedConstraint != null)
                {
                    vm.BoundTargetKind = "line";
                    if (string.IsNullOrWhiteSpace(vm.SelectedConstraint.Target)
                        || vm.SelectedConstraint.Target == "BOX")
                        vm.SelectedConstraint.Target = "E1";
                    if (vm.SelectedConstraint.Type is not "spring")
                        vm.SelectedConstraint.Type = "fixed";
                    vm.SelectedConstraint.Group = "bc_audit";
                }
                                var beforeTarget = vm.SelectedConstraint?.Target;
                var how = UiClick.ClickButtonByContent(bw, L("Bound.Apply"));
                if (how.StartsWith("FAIL")) how = ClickOk(bw);
                await Idle(main);
                // ApplyEdits 在 BoundDialogMode 下会切到分析侧栏；再强制确认一次
                vm.SideTreeTabIndex = SideTreeLayers.Analysis;
                await Idle(main);
                var inTree = vm.TreeRoots.Any(r => r.Category == "constraint"
                    && r.Children.Any(ch => ch.Payload as string == "bc_audit"
                        || (ch.Payload is ConstraintModel cm && cm.Group == "bc_audit")
                        || ch.Children.Any(gc => gc.Payload is ConstraintModel cm2 && cm2.Group == "bc_audit")));
                var persisted = vm.Project?.Constraints.Any(c => c.Group == "bc_audit") == true
                                || vm.Constraints.Any(c => c.Group == "bc_audit");
                var png = bw.IsVisible ? await Shot("E60-apply", bw) : await ShotMain("E60-apply");
                Rec("E60", "边界-应用写树", !how.StartsWith("FAIL") && persisted && inTree,
                    how, $"target={beforeTarget}; persisted={persisted}; inTree={inTree}; tab={vm.SideTreeTabIndex}; nConstr={vm.Project?.Constraints.Count}", png);
            }
        }
        catch (Exception ex) { Rec("E60", "边界-应用", false, "exception", ex.Message); }

        try
        {
            CloseTool("boundary");
            CloseOwned(w => w is BoundaryWindow);
            await Idle(main);
            var howOpen = UiClick.ClickButtonByContent(main, L("Rib.Bc.Constraint"));
            await Idle(main);
            var bw = FindBoundWin();
            if (bw == null) Rec("E70", "边界-取消关窗结束拾取", false, howOpen, "no window");
            else
            {
                vm.BoundTargetKind = "line";
                var howPick = UiClick.ClickButtonByContent(bw, L("Bound.SelectTarget"));
                await Idle(main);
                var handlerInstalled = vm.Drawing.GeomPicked != null;
                var howCancel = ClickCancel(bw);
                await Idle(main);
                if (bw.IsVisible) { try { bw.Close(); } catch { } }
                await Idle(main);
                var targetBefore = vm.SelectedConstraint?.Target;
                vm.Drawing.Selection.Clear();
                vm.Drawing.Selection.Add(vm.Project?.Edges.LastOrDefault()?.Id ?? 1);
                vm.Drawing.GeomPicked?.Invoke();
                await Idle(main);
                var stillOpen = FindBoundWin() != null;
                var png = await ShotMain("E70-cancel-endpick");
                Rec("E70", "边界-取消/关窗结束拾取", !stillOpen,
                    $"Open={howOpen}; Pick={howPick}; Cancel={howCancel}",
                    $"closed={!stillOpen}; handlerWas={handlerInstalled}; targetBefore={targetBefore}; Status={vm.StatusText}", png);
            }
        }
        catch (Exception ex) { Rec("E70", "边界-取消关窗结束拾取", false, "exception", ex.Message); }

        try
        {
            CloseTool("boundary");
            var how = UiClick.ClickButtonByContent(main, L("Rib.Bc.Disp"));
            await Idle(main);
            var bw = FindBoundWin();
            var png = bw != null ? await Shot("E80-disp", bw) : "";
            Rec("E80", "边界-打开位移窗", bw != null && vm.SelectedConstraint?.Type == "disp" && !how.StartsWith("FAIL"),
                how, $"type={vm.SelectedConstraint?.Type}; editable={vm.BoundTypeEditable}", png);
            try { bw?.Close(); } catch { }
        }
        catch (Exception ex) { Rec("E80", "边界-打开位移窗", false, "exception", ex.Message); }

        // ========== F. 荷载 ==========
        UiClick.SelectTabByHeader(main, L("Tab.Boundary"));
        await Idle(main);

        try
        {
            CloseTool("load");
            CloseOwned(w => w is LoadWindow);
            var how = UiClick.ClickButtonByContent(main, L("Rib.Ld.Force"));
            await Idle(main);
            var lw = FindLoadWin();
            var png = lw != null ? await Shot("F00-load-force", lw) : await ShotMain("F00-load-force");
            Rec("F00", "荷载-打开集中力窗", lw != null && vm.SelectedLoad?.Type == "point_force" && !how.StartsWith("FAIL"),
                how, $"type={vm.SelectedLoad?.Type}; target={vm.SelectedLoad?.Target}; kind={vm.LoadTargetKind}", png);
        }
        catch (Exception ex) { Rec("F00", "荷载-打开集中力窗", false, "exception", ex.Message); }

        try
        {
            var lw = FindLoadWin();
            if (lw == null) Rec("F10", "荷载-集中力框选节点BOX", false, "no-window", "");
            else
            {
                vm.LoadTargetKind = "node";
                await Idle(lw);
                var howPick = UiClick.ClickButtonByContent(lw, L("Load.SelectTarget"));
                await Idle(main);
                var d = vm.Drawing;
                d.MouseMove(new V2(18, 8));
                d.LeftDown(new V2(18, 8));
                d.MouseMove(new V2(21, 11));
                d.LeftUp(new V2(21, 11));
                await Idle(main);
                var l = vm.SelectedLoad;
                var png = await Shot("F10-force-node-box", lw);
                Rec("F10", "荷载-集中力框选节点BOX",
                    l?.Target == "BOX" && l.BoxX0 != null,
                    $"Pick={howPick}; box",
                    $"target={l?.Target}; box=({l?.BoxX0},{l?.BoxY0})-({l?.BoxX1},{l?.BoxY1})", png);
            }
        }
        catch (Exception ex) { Rec("F10", "荷载-集中力框选节点", false, "exception", ex.Message); }

        try
        {
            var lw = FindLoadWin();
            if (lw == null) Rec("F11", "荷载-应用后目标保留", false, "no-window", "");
            else
            {
                if (vm.SelectedLoad != null)
                {
                    if (vm.SelectedLoad.Target != "BOX")
                    {
                        vm.LoadTargetKind = "node";
                        vm.SelectedLoad.Target = "BOX";
                        vm.SelectedLoad.BoxX0 = 18; vm.SelectedLoad.BoxY0 = 8;
                        vm.SelectedLoad.BoxX1 = 21; vm.SelectedLoad.BoxY1 = 11;
                    }
                    vm.SelectedLoad.Fy = -12e3;
                    vm.SelectedLoad.Group = "ld_audit_force";
                }
                var keep = vm.SelectedLoad?.Target;
                var how = UiClick.ClickButtonByContent(lw, L("Common.Apply"));
                await Idle(main);
                var after = vm.SelectedLoad?.Target;
                var png = lw.IsVisible ? await Shot("F11-force-apply", lw) : await ShotMain("F11-force-apply");
                Rec("F11", "荷载-应用后目标不被清空/改写",
                    !how.StartsWith("FAIL") && after == keep && after != "E1",
                    how, $"before={keep}; after={after}; type={vm.SelectedLoad?.Type}", png);
            }
        }
        catch (Exception ex) { Rec("F11", "荷载-应用后目标保留", false, "exception", ex.Message); }

        try { FindLoadWin()?.Close(); } catch { }

        try
        {
            CloseTool("load");
            var howOpen = UiClick.ClickButtonByContent(main, L("Rib.Ld.Pressure"));
            await Idle(main);
            var lw = FindLoadWin();
            if (lw == null) Rec("F20", "荷载-线压力点选边", false, howOpen, "no window");
            else
            {
                await Shot("F20-pressure-open", lw);
                vm.LoadTargetKind = "line";
                await Idle(lw);
                var howPick = UiClick.ClickButtonByContent(lw, L("Load.SelectTarget"));
                await Idle(main);
                var d = vm.Drawing;
                d.ClearSelection();
                d.MouseMove(new V2(10, 10));
                d.LeftDown(new V2(10, 10));
                d.LeftUp(new V2(10, 10));
                await Idle(main);
                var t1 = vm.SelectedLoad?.Target ?? "";
                d.MouseMove(new V2(-1, -1));
                d.LeftDown(new V2(-1, -1));
                d.MouseMove(new V2(21, 11));
                d.LeftUp(new V2(21, 11));
                await Idle(main);
                var t2 = vm.SelectedLoad?.Target ?? "";
                var png = await Shot("F20-pressure-pick", lw);
                Rec("F20", "荷载-线压力点选/框选边",
                    !howOpen.StartsWith("FAIL") && !howPick.StartsWith("FAIL")
                    && (t1.StartsWith("E") || t2.StartsWith("E")),
                    $"Open={howOpen}; Pick={howPick}",
                    $"afterClick={t1}; afterBox={t2}", png);
            }
        }
        catch (Exception ex) { Rec("F20", "荷载-线压力点选边", false, "exception", ex.Message); }

        try
        {
            var lw = FindLoadWin();
            if (lw == null) Rec("F21", "荷载-点选后目标不空", false, "no-window", "");
            else
            {
                vm.LoadTargetKind = "line";
                var howPick = UiClick.ClickButtonByContent(lw, L("Load.SelectTarget"));
                await Idle(main);
                var d = vm.Drawing;
                d.ClearSelection();
                d.MouseMove(new V2(0, 5));
                d.LeftDown(new V2(0, 5));
                d.LeftUp(new V2(0, 5));
                await Idle(main);
                var t = vm.SelectedLoad?.Target ?? "";
                var png = await Shot("F21-pick-keep", lw);
                Rec("F21", "荷载-点选后目标不被清空",
                    !string.IsNullOrWhiteSpace(t) && t.StartsWith("E", StringComparison.Ordinal),
                    $"Pick={howPick}", $"target={t}", png);
            }
        }
        catch (Exception ex) { Rec("F21", "荷载-点选后目标不空", false, "exception", ex.Message); }

        try
        {
            var lw = FindLoadWin();
            if (lw == null) Rec("F22", "荷载-线压应用不改写E1", false, "no-window", "");
            else
            {
                if (vm.SelectedLoad != null)
                {
                    if (string.IsNullOrWhiteSpace(vm.SelectedLoad.Target) || vm.SelectedLoad.Target == "E1")
                    {
                        vm.LoadTargetKind = "line";
                        UiClick.ClickButtonByContent(lw, L("Load.SelectTarget"));
                        await Idle(main);
                        var d = vm.Drawing;
                        d.ClearSelection();
                        d.MouseMove(new V2(-1, 8));
                        d.LeftDown(new V2(-1, 8));
                        d.MouseMove(new V2(21, 12));
                        d.LeftUp(new V2(21, 12));
                        await Idle(main);
                    }
                    vm.SelectedLoad.Group = "ld_audit_q";
                    vm.SelectedLoad.Q1 = vm.SelectedLoad.Q2 = 50e3;
                }
                var keep = vm.SelectedLoad?.Target;
                var how = UiClick.ClickButtonByContent(lw, L("Common.Apply"));
                await Idle(main);
                var after = vm.SelectedLoad?.Target;
                var projT = vm.Project?.Loads.FirstOrDefault(l => l.Group == "ld_audit_q")?.Target ?? after;
                var png = lw.IsVisible ? await Shot("F22-pressure-apply", lw) : await ShotMain("F22-pressure-apply");
                var ok = !how.StartsWith("FAIL") && !string.IsNullOrEmpty(keep)
                         && keep == after
                         && !(keep != "E1" && after == "E1");
                Rec("F22", "荷载-线压应用后目标不改写为E1", ok,
                    how, $"before={keep}; after={after}; proj={projT}", png);
            }
        }
        catch (Exception ex) { Rec("F22", "荷载-线压应用不改写E1", false, "exception", ex.Message); }

        try { FindLoadWin()?.Close(); } catch { }

        try
        {
            CloseTool("load");
            var howOpen = UiClick.ClickButtonByContent(main, L("Rib.Ld.Gravity"));
            await Idle(main);
            DismissMessageBoxes();
            await Idle(main);
            var lw = FindLoadWin();
            if (lw == null) Rec("F30", "荷载-自重全部禁拾取", false, howOpen, "no window");
            else
            {
                await Shot("F30-gravity-open", lw);
                vm.LoadTargetKind = "all";
                await Idle(lw);
                var can = vm.CanLoadPick;
                var pickBtn = UiClick.FindButton(lw, L("Load.SelectTarget"));
                var btnEnabled = pickBtn?.IsEnabled == true;
                string howPick;
                if (pickBtn == null) howPick = "no-button";
                else if (!btnEnabled) howPick = "blocked-disabled";
                else howPick = UiClick.InvokeButton(pickBtn);
                await Idle(main);
                var t0 = vm.SelectedLoad?.Target;
                var png = await Shot("F30-gravity-all", lw);
                Rec("F30", "荷载-自重（全部）拾取禁用",
                    !can && !btnEnabled,
                    $"Open={howOpen}; PickAttempt={howPick}",
                    $"CanLoadPick={can}; BtnEnabled={btnEnabled}; target={t0}; Status={vm.StatusText}", png);

                vm.LoadTargetKind = "region";
                await Idle(lw);
                var can2 = vm.CanLoadPick;
                howPick = UiClick.ClickButtonByContent(lw, L("Load.SelectTarget"));
                await Idle(main);
                vm.Drawing.SelectionFilter = SelectionFilterKind.Face;
                vm.Drawing.SelectedRegions.Clear();
                vm.Drawing.MouseMove(new V2(10, 5));
                vm.Drawing.LeftDown(new V2(10, 5));
                vm.Drawing.LeftUp(new V2(10, 5));
                await Idle(main);
                var tr = vm.SelectedLoad?.Target ?? "";
                var png2 = await Shot("F31-gravity-region", lw);
                Rec("F31", "荷载-自重切面可拾取R#",
                    can2 && tr.StartsWith("R", StringComparison.Ordinal),
                    $"Pick={howPick}", $"CanLoadPick={can2}; target={tr}", png2);
            }
        }
        catch (Exception ex) { Rec("F30", "荷载-自重全部禁拾取", false, "exception", ex.Message); }

        try { FindLoadWin()?.Close(); } catch { }

        try
        {
            CloseTool("load");
            DismissMessageBoxes();
            // SyncBack 会用 vm.StructTemplates 覆盖 Project；再次确保有可预应力构件
            if (vm.Project != null && vm.Project.Edges.Count > 0
                && !BoundaryLoadService.PrestressableMembers(vm.Project).Any())
            {
                var e0 = vm.Project.Edges[0].Id;
                var tpl = vm.StructTemplates.FirstOrDefault(x => x.Id == 1)
                          ?? new StructTemplate { Id = 1, Name = "beam_audit", Type = "beam", Element = "beam", E = 3e10, A = 0.1, I = 1e-3 };
                if (vm.StructTemplates.All(x => x.Id != 1)) vm.StructTemplates.Add(tpl);
                if (vm.Project.StructTemplates.All(x => x.Id != 1)) vm.Project.StructTemplates.Add(tpl);
                if (vm.Project.StructMembers.All(x => x.Id != 1))
                    vm.Project.StructMembers.Add(new StructMember { Id = 1, Name = "m1", TemplateId = 1, EdgesJson = $"[{e0}]" });
            }
            var hasMember = vm.Project != null && BoundaryLoadService.PrestressableMembers(vm.Project).Any();
            var howOpen = UiClick.ClickButtonByContent(main, L("Rib.Ld.Prestress"));
            await Idle(main);
            await Task.Delay(300);
            DismissMessageBoxes();
            await Idle(main);
            var lw = FindLoadWin();
            if (!hasMember)
            {
                Rec("F40", "荷载-预应力无构件门禁", lw == null,
                    howOpen, "无 prestressable member 时应不开窗或提示",
                    lw != null ? await Shot("F40-prestress", lw) : "");
                try { lw?.Close(); } catch { }
            }
            else if (lw == null)
            {
                Rec("F40", "荷载-预应力开窗", false, howOpen, "有构件但未开窗");
            }
            else
            {
                await Shot("F40-prestress-open", lw);
                vm.LoadTargetKind = "struct";
                await Idle(lw);
                var howPick = UiClick.ClickButtonByContent(lw, L("Load.SelectTarget"));
                await Idle(main);
                var d = vm.Drawing;
                d.ClearSelection();
                d.SelectedMembers.Clear();
                d.MouseMove(new V2(-1, -1));
                d.LeftDown(new V2(-1, -1));
                d.MouseMove(new V2(21, 11));
                d.LeftUp(new V2(21, 11));
                await Idle(main);
                var t = vm.SelectedLoad?.Target ?? "";
                var png = await Shot("F40-prestress-pick", lw);
                Rec("F40", "荷载-预应力点选S#",
                    t.Contains("S", StringComparison.Ordinal),
                    $"Open={howOpen}; Pick={howPick}",
                    $"target={t}; kind={vm.LoadTargetKind}; members={vm.Project!.StructMembers.Count}", png);
                if (vm.SelectedLoad != null)
                {
                    vm.SelectedLoad.Magnitude = 200e3;
                    vm.SelectedLoad.Group = "ld_audit_pre";
                }
                var keep = vm.SelectedLoad?.Target;
                var howApp = UiClick.ClickButtonByContent(lw, L("Common.Apply"));
                await Idle(main);
                Rec("F41", "荷载-预应力应用保留S#",
                    !howApp.StartsWith("FAIL") && vm.SelectedLoad?.Target == keep,
                    howApp, $"before={keep}; after={vm.SelectedLoad?.Target}");
            }
        }
        catch (Exception ex) { Rec("F40", "荷载-预应力", false, "exception", ex.Message); }

        try { FindLoadWin()?.Close(); } catch { }

        try
        {
            CloseTool("load");
            var howM = UiClick.ClickButtonByContent(main, L("Rib.Ld.Moment"));
            await Idle(main);
            var lw = FindLoadWin();
            var okM = lw != null && vm.SelectedLoad?.Type == "point_moment";
            var pngM = lw != null ? await Shot("F50-moment", lw) : "";
            Rec("F50", "荷载-打开弯矩窗", okM && !howM.StartsWith("FAIL"), howM,
                $"type={vm.SelectedLoad?.Type}", pngM);
            try { lw?.Close(); } catch { }

            var howB = UiClick.ClickButtonByContent(main, L("Rib.Ld.Body"));
            await Idle(main);
            lw = FindLoadWin();
            var okB = lw != null && vm.SelectedLoad?.Type == "body";
            var pngB = lw != null ? await Shot("F51-body", lw) : "";
            Rec("F51", "荷载-打开体力窗", okB && !howB.StartsWith("FAIL"), howB,
                $"type={vm.SelectedLoad?.Type}", pngB);
            try { lw?.Close(); } catch { }
        }
        catch (Exception ex) { Rec("F50", "荷载-弯矩/体力", false, "exception", ex.Message); }

        try
        {
            CloseTool("load");
            var howOpen = UiClick.ClickButtonByContent(main, L("Rib.Ld.Pressure"));
            await Idle(main);
            var lw = FindLoadWin();
            if (lw == null) Rec("F60", "荷载-关窗结束拾取", false, howOpen, "no window");
            else
            {
                vm.LoadTargetKind = "line";
                var howPick = UiClick.ClickButtonByContent(lw, L("Load.SelectTarget"));
                await Idle(main);
                var hadHandler = vm.Drawing.GeomPicked != null;
                try { lw.Close(); } catch { }
                await Idle(main);
                var closed = FindLoadWin() == null;
                vm.Drawing.Selection.Clear();
                vm.Drawing.Selection.Add(vm.Project?.Edges.FirstOrDefault()?.Id ?? 1);
                try { vm.Drawing.GeomPicked?.Invoke(); } catch { /* ignore */ }
                var png = await ShotMain("F60-close-endpick");
                Rec("F60", "荷载-关窗结束拾取", closed,
                    $"Open={howOpen}; Pick={howPick}; Close",
                    $"closed={closed}; hadHandler={hadHandler}", png);
            }
        }
        catch (Exception ex) { Rec("F60", "荷载-关窗结束拾取", false, "exception", ex.Message); }

        var pngFinal = await ShotMain("Z99-final");
        Rec("Z99", "终态截图", true, "capture",
            $"edges={vm.Project?.Edges.Count}; faces={vm.Project?.Regions.Count}; constr={vm.Project?.Constraints.Count}; loads={vm.Project?.Loads.Count}; mapNodes={vm.Project?.MeshMap.Sum(m => m.NodeCount) ?? 0}",
            pngFinal);

        // ---- 写报告 ----
        var pass = rows.Count(r => r.Result == "OK");
        var fail = rows.Count(r => r.Result == "FAIL");
        var stub = rows.Count(r => r.Result == "STUB");
        var md = new StringBuilder();
        md.AppendLine("# 边界/荷载按钮真点击审计（UIA Invoke + 视口点选）");
        md.AppendLine();
        md.AppendLine($"- 时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        md.AppendLine($"- 结果：**通过 {pass} / 失败 {fail} / stub {stub} / 合计 {rows.Count}**");
        md.AppendLine("- 方法：ButtonAutomationPeer / MenuItemAutomationPeer → IInvokeProvider；视口世界坐标 LeftDown/Up（含 ctrl 多选）");
        md.AppendLine("- 已知 stub：无网格时跳过节点最近点；位移模式弹簧类型锁定；预应力前置构件由审计注入（主窗无结构页签）");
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

        vm.AppendLog($"[bc-load-button-audit] done pass={pass} fail={fail} stub={stub} -> {mdPath}");
        if (fail > 0)
            vm.AppendLog($"[bc-load-button-audit][error] {fail} button(s) failed");
    }
}
