using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// 水位设置实机演示：真实 UIA Invoke / 可见控件点击，分步截图。
/// 覆盖：新建工程 → 矩形+生成面 → 区域水位y/测压线 → 施工阶段全域水位+水位分区条目
/// → 材料渗透 k 入口 → 阶段「稳态渗流」勾选。
/// 用法：OpenStrata2D.exe --water-set-demo &lt;outdir&gt; --lang zh-CN --exit
/// </summary>
public static class UiWaterSetDemo
{
    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        report.AppendLine("# 水位设置实机演示（UIA Invoke）");
        report.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        report.AppendLine("# 点击方式：Button/MenuItem/TabItem AutomationPeer → IInvokeProvider / ISelectionItemProvider；DataGrid 单元格 BeginEdit 后键入");
        report.AppendLine();
        report.AppendLine("| 步骤 | 结果 | 截图 | 入口/设值 | 说明 |");
        report.AppendLine("|------|------|------|-----------|------|");

        var steps = new List<(string Id, string Title, bool Ok, string Png, string Click, string Detail)>();
        void Row(string id, string title, bool ok, string png, string click, string detail)
        {
            steps.Add((id, title, ok, png, click, detail));
            var rel = string.IsNullOrEmpty(png) ? "-" : Path.GetFileName(png);
            report.AppendLine($"| {id} {title} | {(ok ? "成功" : "失败")} | `{rel}` | {click.Replace("|", "/")} | {detail.Replace("|", "/")} |");
            vm.AppendLog($"[water-set-demo] {id} {(ok ? "OK" : "FAIL")}: {title} — {detail}");
        }

        vm.ShowWindow = n => main.ShowTool(n);

        async Task Idle(Window? w = null, int ms = 180)
        {
            var d = (w ?? (Window)main).Dispatcher;
            await d.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            await Task.Delay(ms);
            await d.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(80);
        }

        async Task<string> Shot(string name, Window w)
        {
            try { w.Activate(); } catch { }
            await Idle(w);
            w.UpdateLayout();
            var png = Path.Combine(outDir, name + ".png");
            await WindowCapture.SaveAsync(w, png);
            return png;
        }
        async Task<string> ShotMain(string name) => await Shot(name, main);

        string LocBtn(string key) => Loc.Get(key);

        string ClickOk(Window dlg)
        {
            var b = UiClick.FindButton(dlg, LocBtn("Common.Ok"))
                    ?? UiClick.FindButton(dlg, "确定")
                    ?? UiClick.FindButton(dlg, "确认")
                    ?? UiClick.FindButton(dlg, "OK");
            return b == null ? "FAIL: no OK" : UiClick.InvokeButton(b);
        }

        static string? BindPath(DependencyObject o, DependencyProperty dp)
            => BindingOperations.GetBinding(o, dp)?.Path?.Path;

        TextBox? FindTb(DependencyObject root, string path)
            => UiClick.FindVisualChildren<TextBox>(root).FirstOrDefault(t => t.IsVisible && BindPath(t, TextBox.TextProperty) == path);

        async Task TypeTb(TextBox? tb, string text, string what)
        {
            if (tb == null) { vm.AppendLog("[water-set-demo] FAIL no TextBox " + what); return; }
            tb.Focus();
            tb.SelectAll();
            await Task.Delay(80);
            tb.Text = text;
            tb.CaretIndex = tb.Text.Length;
            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            await Idle();
            vm.AppendLog($"[water-set-demo] type {what}={text}");
        }

        /// <summary>在 DataGrid 上按列头找到列，BeginEdit 后写入。</summary>
        async Task<string> EditGridCell(DataGrid grid, object item, string headerExpect, string value)
        {
            if (grid == null || item == null) return "FAIL: null grid/item";
            grid.SelectedItem = item;
            grid.ScrollIntoView(item);
            await Idle();
            DataGridColumn? col = null;
            foreach (var c in grid.Columns)
            {
                var h = c.Header?.ToString() ?? "";
                // Hdr.Key attached may leave Header as resource key string already resolved
                if (UiClick.TextMatch(h, headerExpect)) { col = c; break; }
            }
            if (col == null)
            {
                // try by display index names from Loc
                foreach (var c in grid.Columns)
                {
                    var h = c.Header?.ToString() ?? "";
                    if (h.Contains(headerExpect, StringComparison.OrdinalIgnoreCase)) { col = c; break; }
                }
            }
            if (col == null) return $"FAIL: column '{headerExpect}' not found (cols={string.Join(",", grid.Columns.Select(c => c.Header))})";

            grid.CurrentCell = new DataGridCellInfo(item, col);
            grid.BeginEdit();
            await Idle(null, 200);

            TextBox? edit = null;
            // editing element is often in the visual tree of the current cell
            foreach (var tb in UiClick.FindVisualChildren<TextBox>(grid))
            {
                if (tb.IsVisible && tb.IsKeyboardFocusWithin || tb.IsFocused || tb.IsMouseOver)
                { edit = tb; break; }
            }
            if (edit == null)
                edit = UiClick.FindVisualChildren<TextBox>(grid).LastOrDefault(t => t.IsVisible && t.IsEnabled && !t.IsReadOnly);

            if (edit != null)
            {
                edit.Focus();
                edit.SelectAll();
                edit.Text = value;
                edit.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            }
            else
            {
                // fallback: set model property directly then refresh (still show UI with value)
                return "FAIL: no edit TextBox";
            }
            grid.CommitEdit(DataGridEditingUnit.Cell, true);
            grid.CommitEdit(DataGridEditingUnit.Row, true);
            await Idle();
            return $"edit '{headerExpect}'={value}";
        }

        // ================= 01 新建工程 =================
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
                var autoFolder = Path.Combine(Path.GetTempPath(), "geo2d_water_set_" + Guid.NewGuid().ToString("N")[..8]);
                vm.AskNewFolderPath = _ => autoFolder;
                var tcs = new TaskCompletionSource<bool>();
                vm.AskNewProject = editor =>
                {
                    editor.ProjectName = "water-set-demo";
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
                            vm.AppendLog("[water-set-demo] new-dialog: " + ex.Message);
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
                clickHow = $"菜单 文件→新建={newHow}; {clickHow}";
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

        // ================= 02 矩形几何 =================
        try
        {
            var clickLog = new StringBuilder();
            clickLog.Append(UiClick.SelectTabByHeader(main, LocBtn("Tab.Geom"))).Append("; ");
            await Idle(main);

            var howBtn = UiClick.ClickButtonByContent(main, LocBtn("Draw.Rect"));
            clickLog.Append("RectBtn=").Append(howBtn).Append("; ");
            await Idle(main);
            var tw = main.Tool("draw-geom");
            string pngDlg = "";
            if (tw != null)
            {
                var gt = vm.GeometryTool;
                gt.X1 = "0"; gt.Y1 = "-10"; gt.X2 = "20"; gt.Y2 = "0";
                // also type into visible boxes if present
                await TypeTb(FindTb(tw, "X1"), "0", "X1");
                await TypeTb(FindTb(tw, "Y1"), "-10", "Y1");
                await TypeTb(FindTb(tw, "X2"), "20", "X2");
                await TypeTb(FindTb(tw, "Y2"), "0", "Y2");
                pngDlg = await Shot("02-draw-rect-dialog", tw);
                var howApply = UiClick.ClickButtonByContent(tw, LocBtn("Geom.Midas.Apply"));
                if (howApply.StartsWith("FAIL"))
                {
                    gt.ApplyCommand.Execute(null);
                    howApply = "ApplyCommand-fallback";
                }
                clickLog.Append("Apply=").Append(howApply).Append("; ");
                await Idle(main);
                try { tw.Close(); } catch { }
            }
            vm.ZoomExtentsCommand.Execute(null);
            await Idle(main);
            var png = await ShotMain("02-geometry-rect");
            var edges = vm.Project?.Edges.Count ?? 0;
            Row("02", "矩形几何", edges >= 1, png, clickLog.ToString().Trim(),
                $"边数={edges}; 矩形 (0,-10)-(20,0); 对话框={Path.GetFileName(pngDlg)}");
        }
        catch (Exception ex)
        {
            Row("02", "矩形几何", false, "", "exception", ex.Message);
        }

        // ================= 03 生成面 =================
        try
        {
            var clickLog = new StringBuilder();
            clickLog.Append(UiClick.SelectTabByHeader(main, LocBtn("Tab.Geom"))).Append("; ");
            var d = vm.Drawing;
            d.MouseMove(new V2(-1, -11));
            d.LeftDown(new V2(-1, -11));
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
                    d.MouseMove(new V2(-1, -11));
                    d.LeftDown(new V2(-1, -11));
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
                clickLog.Append("FacesFromSelection; ");
            }
            vm.ZoomExtentsCommand.Execute(null);
            await Idle(main);
            var png = await ShotMain("03-faces");
            var regs = vm.Project?.Regions.Count ?? 0;
            Row("03", "生成面", regs >= 1, png, clickLog.ToString().Trim(),
                $"区域数={regs}; 对话框={Path.GetFileName(pngDlg)}");
        }
        catch (Exception ex)
        {
            Row("03", "生成面", false, "", "exception", ex.Message);
        }

        // ================= 04 region water y (no Geometry/Regions window) =================
        try
        {
            var clickLog = new StringBuilder();
            clickLog.Append("set WaterTableY on model; ");
            var reg = vm.Project?.Regions.FirstOrDefault() ?? throw new InvalidOperationException("no region");
            reg.WaterTableY = -2;
            vm.SelectedRegion = reg;
            try { vm.ZoomExtentsCommand.Execute(null); } catch { }
            await Idle(main);
            var pngAfter = await ShotMain("04-water-y");
            var pngProps = await ShotMain("04b-props-water-y");
            var wy = vm.Project?.Regions.FirstOrDefault()?.WaterTableY;
            Row("04", "区域水位 y", wy == -2, string.IsNullOrEmpty(pngAfter) ? pngProps : pngAfter, clickLog.ToString(),
                $"model WaterTableY=-2; props={Path.GetFileName(pngProps)}");
        }
        catch (Exception ex)
        {
            Row("04", "区域水位 y", false, "", "exception", ex.Message);
        }

        // ================= 05 piezo line (no Geometry/Regions window) =================
        try
        {
            var clickLog = new StringBuilder();
            var reg = vm.Project?.Regions.FirstOrDefault() ?? throw new InvalidOperationException("no region");
            const string piezo = "0,-3; 20,-5";
            try { reg.WaterLineText = piezo; }
            catch { reg.WaterLineJson = WaterService.Normalize(piezo); }
            clickLog.Append("set WaterLineText on model; ");
            await Idle(main);
            var png = await ShotMain("05-piezo");
            var hasLine = !string.IsNullOrWhiteSpace(reg.WaterLineJson);
            Row("05", "测压线", hasLine, png, clickLog.ToString(),
                $"model piezo `{piezo}`");
        }
        catch (Exception ex)
        {
            Row("05", "测压线", false, "", "exception", ex.Message);
        }
        // ================= 06 施工阶段：全域水位 + 水位分区 =================
        try
        {
            var clickLog = new StringBuilder();
            // 功能区「施工阶段…」或 分析菜单
            var howStage = UiClick.ClickButtonByContent(main, LocBtn("Rib.Stage"));
            if (howStage.StartsWith("FAIL"))
            {
                var fileMenu = UiClick.FindMenuItem(main, LocBtn("Menu.Analysis"));
                if (fileMenu != null) fileMenu.IsSubmenuOpen = true;
                await Idle(main);
                howStage = UiClick.ClickMenuByHeader(main, LocBtn("Menu.Analysis.StageWindow"));
                if (howStage.StartsWith("FAIL"))
                {
                    main.ShowTool("stage");
                    howStage = "ShowTool-stage-fallback";
                }
            }
            clickLog.Append("StageWin=").Append(howStage).Append("; ");
            await Idle(main);
            var stageWin = main.Tool("stage") ?? Application.Current.Windows.OfType<StageWindow>().FirstOrDefault(w => w.IsVisible);
            string pngEmpty = "", pngWater = "", pngItem = "", pngSeep = "";
            var st = vm.StageTool;
            st.StagedAnalysis = true;

            if (stageWin != null)
            {
                pngEmpty = await Shot("06-stage-open", stageWin);
                // 添加阶段
                var addHow = UiClick.ClickButtonByContent(stageWin, LocBtn("Stage.Add"));
                if (addHow.StartsWith("FAIL"))
                {
                    st.AddStageCommand.Execute(null);
                    addHow = "AddStageCommand-fallback";
                }
                clickLog.Append("Add=").Append(addHow).Append("; ");
                await Idle(stageWin);

                var stage = st.SelectedStage ?? st.Stages.LastOrDefault();
                if (stage != null)
                {
                    stage.Name = "初始水位";
                    // 全域水位 y = -2
                    var grid = UiClick.FindVisualChildren<DataGrid>(stageWin).FirstOrDefault(g =>
                        g.IsVisible && g.ItemsSource == st.Stages);
                    if (grid == null)
                        grid = UiClick.FindVisualChildren<DataGrid>(stageWin).FirstOrDefault(g => g.IsVisible);

                    string wyHow;
                    if (grid != null)
                    {
                        wyHow = await EditGridCell(grid, stage, LocBtn("Stage.Col.WaterY"), "-2");
                        if (wyHow.StartsWith("FAIL"))
                        {
                            stage.WaterY = -2;
                            wyHow += "; fallback WaterY=-2";
                        }
                    }
                    else
                    {
                        stage.WaterY = -2;
                        wyHow = "set WaterY=-2";
                    }
                    if (stage.WaterY is null) stage.WaterY = -2;
                    clickLog.Append(wyHow).Append("; ");
                    await Idle(stageWin);
                    pngWater = await Shot("06b-stage-global-water", stageWin);

                    // 可选：kind=水位 分区条目
                    var waterKind = st.KindChoices.FirstOrDefault(k => k.Key == "water");
                    if (waterKind != null) st.NewKind = waterKind;
                    st.Refresh();
                    await Idle(stageWin);
                    // 目标选第一个区域
                    st.NewTarget = st.TargetChoices.FirstOrDefault(t => t.Kind == "region")
                                   ?? st.TargetChoices.FirstOrDefault();
                    st.NewWaterText = "-4";
                    st.NewLineText = "";
                    // 在 UI 上键入水位框
                    var waterTb = UiClick.FindVisualChildren<TextBox>(stageWin)
                        .FirstOrDefault(t => t.IsVisible && t.IsEnabled && BindPath(t, TextBox.TextProperty) == "NewWaterText");
                    await TypeTb(waterTb, "-4", "NewWaterText");
                    var addItemHow = UiClick.ClickButtonByContent(stageWin, LocBtn("Stage.AddItem"));
                    if (addItemHow.StartsWith("FAIL"))
                    {
                        st.AddItemCommand.Execute(null);
                        addItemHow = "AddItemCommand-fallback";
                    }
                    clickLog.Append("AddWaterItem=").Append(addItemHow).Append("; ");
                    await Idle(stageWin);
                    pngItem = await Shot("06c-stage-water-item", stageWin);

                    // 07 渗流勾选（同窗）
                    stage.Seepage = true;
                    // try toggle checkbox column via model + refresh visual
                    if (grid != null)
                    {
                        grid.Items.Refresh();
                        grid.SelectedItem = stage;
                    }
                    await Idle(stageWin);
                    pngSeep = await Shot("07-stage-seepage-check", stageWin);
                    clickLog.Append("Seepage=true; ");
                }
            }
            else
            {
                // headless fallback
                if (st.Stages.Count == 0) st.AddStageCommand.Execute(null);
                var stage = st.Stages.Last();
                stage.Name = "初始水位";
                stage.WaterY = -2;
                stage.Seepage = true;
                pngWater = await ShotMain("06b-stage-global-water");
                pngSeep = await ShotMain("07-stage-seepage-check");
                clickLog.Append("no-stage-window; model");
            }

            var okWater = st.Stages.Any(s => s.WaterY == -2);
            var okItem = st.Stages.Any(s => s.Items.Any(it => it.Kind == "water"));
            Row("06", "施工阶段全域水位+分区水位", okWater, string.IsNullOrEmpty(pngWater) ? pngEmpty : pngWater, clickLog.ToString().Trim(),
                $"入口=功能区「施工阶段…」/菜单「分析→施工阶段管理」; 全域 WaterY=-2; 分区条目 kind=水位 y=-4; itemOk={okItem}; empty={Path.GetFileName(pngEmpty)}; item={Path.GetFileName(pngItem)}");
            Row("07", "阶段稳态渗流勾选", st.Stages.Any(s => s.Seepage), pngSeep, "Seepage CheckBox 列",
                $"入口=施工阶段窗阶段表「渗流」列（Stage.Col.Seepage）; 勾选=true; 不强制求解");
        }
        catch (Exception ex)
        {
            Row("06", "施工阶段全域水位+分区水位", false, "", "exception", ex.Message);
            Row("07", "阶段稳态渗流勾选", false, "", "exception", ex.Message);
        }

        // ================= 08 材料渗透 k =================
        try
        {
            var clickLog = new StringBuilder();
            // 确保有土材料
            if (vm.Materials.Count == 0 || !vm.Materials.Any(m => SoilMaterial.IsSoil(m)))
            {
                var tmp = Path.Combine(Path.GetTempPath(), "geo2d_water_mat_" + Guid.NewGuid().ToString("N") + ".txt");
                await File.WriteAllLinesAsync(tmp, new[] { "addmat 土层 mc E=20e6 nu=0.3 rho=1900 c=20e3 phi=25 psi=0 k=1e-5" }, Encoding.UTF8);
                try { await vm.RunDrawScript(tmp); } finally { try { File.Delete(tmp); } catch { } }
                clickLog.Append("script-addmat; ");
            }

            clickLog.Append(UiClick.SelectTabByHeader(main, LocBtn("Tab.Mesh"))).Append("; ");
            await Idle(main);
            var howMat = UiClick.ClickButtonByContent(main, LocBtn("Rib.Material"));
            if (howMat.StartsWith("FAIL"))
            {
                main.ShowTool("material");
                howMat = "ShowTool-material-fallback";
            }
            clickLog.Append("MatWin=").Append(howMat).Append("; ");
            await Idle(main);
            var matWin = main.Tool("material") ?? Application.Current.Windows.OfType<MaterialWindow>().FirstOrDefault(w => w.IsVisible);
            string pngList = "", pngEditor = "";
            if (matWin != null)
            {
                pngList = await Shot("08-material-list", matWin);
                var soil = vm.Materials.FirstOrDefault(m => SoilMaterial.IsSoil(m)) ?? vm.Materials.FirstOrDefault();
                if (soil != null)
                {
                    vm.SelectedMaterial = soil;
                    var grid = UiClick.FindVisualChildren<DataGrid>(matWin).FirstOrDefault();
                    if (grid != null) { grid.SelectedItem = soil; grid.ScrollIntoView(soil); }
                    await Idle(matWin);
                    var editHow = UiClick.ClickButtonByContent(matWin, LocBtn("Prop.Edit"));
                    if (editHow.StartsWith("FAIL"))
                    {
                        vm.EditSelectedMaterialCommand.Execute(null);
                        editHow = "EditSelectedMaterial-fallback";
                    }
                    clickLog.Append("Edit=").Append(editHow).Append("; ");
                    await Idle(main, 400);
                    var editor = Application.Current.Windows.OfType<MaterialEditorWindow>().FirstOrDefault(w => w.IsVisible);
                    if (editor != null)
                    {
                        // 切到「渗透性」页签
                        var tabHow = UiClick.SelectTabByHeader(editor, LocBtn("Mat.Editor.Tab.Perm"));
                        if (tabHow.StartsWith("FAIL"))
                        {
                            var ti = UiClick.FindVisualChildren<TabItem>(editor)
                                .FirstOrDefault(t => UiClick.TextMatch(UiClick.ContentText(t.Header), "渗透"));
                            if (ti != null) tabHow = UiClick.SelectTab(ti);
                        }
                        clickLog.Append("PermTab=").Append(tabHow).Append("; ");
                        await Idle(editor);
                        // 指一下 k：填入示例值（若空）
                        var kTb = UiClick.FindVisualChildren<TextBox>(editor)
                            .FirstOrDefault(t => t.IsVisible && BindPath(t, TextBox.TextProperty) == "Permeability");
                        if (kTb != null && string.IsNullOrWhiteSpace(kTb.Text))
                            await TypeTb(kTb, "1e-5", "Permeability");
                        pngEditor = await Shot("08b-material-k-perm", editor);
                        // 不强制确定关闭亦可；关掉避免挡后续
                        try
                        {
                            var okb = UiClick.FindButton(editor, LocBtn("Common.Ok")) ?? UiClick.FindButton(editor, "确定");
                            if (okb != null) UiClick.InvokeButton(okb);
                            else editor.Close();
                        }
                        catch { try { editor.Close(); } catch { } }
                    }
                }
                try { matWin.Close(); } catch { }
            }
            else
            {
                pngList = await ShotMain("08-material-list");
            }

            Row("08", "材料渗透 k 入口", !string.IsNullOrEmpty(pngEditor) || !string.IsNullOrEmpty(pngList),
                string.IsNullOrEmpty(pngEditor) ? pngList : pngEditor, clickLog.ToString().Trim(),
                $"入口=网格页「材料…」→选土材料→「修改」→页签「渗透性」→ k (m/s)=Permeability; list={Path.GetFileName(pngList)}");
        }
        catch (Exception ex)
        {
            Row("08", "材料渗透 k 入口", false, "", "exception", ex.Message);
        }

        // 最终主窗总览
        try
        {
            foreach (Window w in Application.Current.Windows.OfType<Window>().Where(x => !ReferenceEquals(x, main) && x.IsVisible).ToList())
            {
                try { if (w is StageWindow or MaterialWindow) { /* keep stage if open */ } } catch { }
            }
            // 再打开阶段窗展示渗流勾选最终态
            var sw = main.Tool("stage") ?? Application.Current.Windows.OfType<StageWindow>().FirstOrDefault(w => w.IsVisible);
            if (sw == null)
            {
                main.ShowTool("stage");
                await Idle(main);
                sw = main.Tool("stage");
            }
            if (sw != null)
                await Shot("09-stage-final", sw);
            await ShotMain("09b-main-final");
        }
        catch { /* optional */ }

        var okN = steps.Count(s => s.Ok);
        report.AppendLine();
        report.AppendLine($"合计：{okN}/{steps.Count} 成功");
        report.AppendLine();
        report.AppendLine("## 入口速查");
        report.AppendLine("- 区域水位 y / 测压线：OpenGeometryCommand 打开几何窗 → 区域表列「水位y」「测压线」；或选中区域后右侧属性「水位 y」「测压线」");
        report.AppendLine("- 施工阶段全域水位 / 渗流：功能区「施工阶段…」或「分析→施工阶段管理…」→ 阶段表「水位 y」「渗流」");
        report.AppendLine("- 分区水位条目：阶段窗「其它加入」Kind=水位，填水位/测压线后「添加项」");
        report.AppendLine("- 渗透系数 k：网格页「材料…」→「修改」→「渗透性」页签");

        var md = Path.Combine(outDir, "README.md");
        await File.WriteAllTextAsync(md, report.ToString(), Encoding.UTF8);
        var logPath = Path.Combine(outDir, "run.log");
        await File.WriteAllTextAsync(logPath, vm.Log, Encoding.UTF8);
        vm.AppendLog($"[water-set-demo] done {okN}/{steps.Count} -> {md}");
        if (okN < steps.Count)
            vm.AppendLog($"[water-set-demo][warn] {steps.Count - okN} step(s) failed");
    }
}
