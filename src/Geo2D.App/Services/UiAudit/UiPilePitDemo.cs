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
/// 悬臂桩基坑（多层土）实机演示：可见 GUI 上逐步操作，节奏放慢供录屏。
/// 按钮/菜单/页签：系统光标移到控件中心后 UIA Invoke；文本框：逐字输入；
/// 视口：光标移到世界坐标对应屏幕点后按真实鼠标同一路径（DrawingController.LeftDown/LeftUp）拾取/框选。
/// 仅材料参数（addmat）、新增工况名与施工阶段条目用 draw-script 录入（界面窗体随后打开展示）。
/// 用法：OpenStrata2D.exe --pile-pit-demo &lt;outdir&gt; [--pace 1300] [--soil mc|hs] --lang zh-CN --exit
/// 或：OpenStrata2D.exe --pile-pit-hs-demo &lt;outdir&gt; [--pace 1300] --lang zh-CN --exit
/// </summary>
public static class UiPilePitDemo
{
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out PT p);
    [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }

    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir, int pace, string soilKind = "mc")
    {
        Directory.CreateDirectory(outDir);
        var log = new StringBuilder();
        var live = Path.Combine(outDir, "demo.live.log");
        void L(string s) { var ln = $"{DateTime.Now:HH:mm:ss} {s}"; log.AppendLine(ln); try { File.AppendAllText(live, ln + "\n", Encoding.UTF8); } catch { } vm.AppendLog("[demo] " + s); }
        vm.ShowWindow = n => main.ShowTool(n);
        var d = vm.Drawing;
        var useHs = string.Equals(soilKind, "hs", StringComparison.OrdinalIgnoreCase)
            || string.Equals(soilKind, "hardeningsoil", StringComparison.OrdinalIgnoreCase)
            || string.Equals(soilKind, "hardening", StringComparison.OrdinalIgnoreCase);
        var soilLabel = useHs ? "HS" : "MC";
        var soilCaption = useHs ? "HS 硬化土" : "MC 摩尔-库仑";
        L($"soilKind={soilLabel} (arg={soilKind}) pace={pace}");

        // ---------- caption overlay ----------
        var capText = new TextBlock { FontSize = 26, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(18, 8, 18, 8), TextWrapping = TextWrapping.Wrap };
        var cap = new Window
        {
            WindowStyle = WindowStyle.None, AllowsTransparency = true, Background = Brushes.Transparent, Topmost = true, ShowInTaskbar = false,
            ShowActivated = false, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, IsHitTestVisible = false,
            Content = new Border { CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x10, 0x30, 0x60)), Child = capText }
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
                await Task.Delay(22);
            }
        }
        Point Center(FrameworkElement e) => e.PointToScreen(new Point(e.ActualWidth / 2, e.ActualHeight / 2));

        async Task<bool> Click(FrameworkElement? el, string what, double k = 1)
        {
            if (el == null) { L("FAIL 找不到控件: " + what); return false; }
            try { el.BringIntoView(); el.UpdateLayout(); await MoveTo(Center(el)); } catch { /* not on screen */ }
            await Task.Delay(260);
            if (el is Button or ToggleButton)
            {
                for (int w = 0; w < 40 && !el.IsEnabled; w++) await Task.Delay(150);
                if (!el.IsEnabled) L("WARN 控件仍未启用: " + what);
            }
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
        Task<bool> ClickBtn(DependencyObject root, string locKey, double k = 1) => Click(UiClick.FindButton(root, Loc.Get(locKey)), locKey, k);
        Task<bool> ClickTab(string locKey) => Click(UiClick.FindTabItem(main, Loc.Get(locKey)), "tab " + locKey, 0.6);
        async Task ClickMenu(string topKey, string itemKey)
        {
            var top = UiClick.FindMenuItem(main, Loc.Get(topKey));
            if (top != null) { await MoveTo(Center(top)); top.IsSubmenuOpen = true; await Idle(400); }
            await Click(UiClick.FindMenuItem(main, Loc.Get(itemKey)), itemKey);
        }

        static string? PathOf(DependencyObject o, DependencyProperty dp) => BindingOperations.GetBinding(o, dp)?.Path?.Path;
        TextBox? TB(DependencyObject root, string path) =>
            UiClick.FindVisualChildren<TextBox>(root).FirstOrDefault(t => t.IsVisible && PathOf(t, TextBox.TextProperty) == path);
        ComboBox? CB(DependencyObject root, string path) =>
            UiClick.FindVisualChildren<ComboBox>(root).FirstOrDefault(c => c.IsVisible &&
                (PathOf(c, Selector.SelectedItemProperty) == path || PathOf(c, Selector.SelectedValueProperty) == path || PathOf(c, ComboBox.TextProperty) == path));

        async Task Type(TextBox? tb, string text, string what)
        {
            if (tb == null) { L("FAIL 找不到文本框: " + what); return; }
            await MoveTo(Center(tb)); await Task.Delay(150);
            tb.Focus(); tb.SelectAll(); await Task.Delay(180);
            tb.Text = "";
            foreach (var ch in text) { tb.Text += ch; tb.CaretIndex = tb.Text.Length; await Task.Delay(65); }
            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
            await Pace(0.4);
            L($"type {what} = {text}");
        }
        async Task TypeCombo(ComboBox? cb, string text, string what)
        {
            if (cb == null) { L("FAIL 找不到组合框: " + what); return; }
            await MoveTo(Center(cb)); await Task.Delay(150);
            cb.Focus(); cb.Text = "";
            foreach (var ch in text) { cb.Text += ch; await Task.Delay(65); }
            cb.GetBindingExpression(ComboBox.TextProperty)?.UpdateSource();
            await Pace(0.4);
            L($"type {what} = {text}");
        }
        async Task Choose(ComboBox? cb, Func<object, bool> pred, string what)
        {
            if (cb == null) { L("FAIL 找不到组合框: " + what); return; }
            await MoveTo(Center(cb)); await Task.Delay(150);
            cb.IsDropDownOpen = true; await Idle(650);
            var item = cb.Items.Cast<object>().FirstOrDefault(pred);
            if (item != null && cb.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement fe && fe.IsVisible)
            { try { await MoveTo(Center(fe), 8); } catch { } await Task.Delay(250); }
            cb.SelectedItem = item;
            cb.IsDropDownOpen = false;
            await Pace(0.5);
            L($"choose {what} = {(item == null ? "<none>" : item.ToString())}");
        }
        string? Prop(object o, string name) => o.GetType().GetProperty(name)?.GetValue(o)?.ToString();

        // ---------- viewport ----------
        var host = UiClick.FindVisualChildren<ViewportHost>(main).First();
        var vp = host.Viewport;
        double PixelSize() => vp.Camera is OrthographicCamera oc ? oc.Width / Math.Max(vp.ActualWidth, 1) : 0.05;
        Point W2S(V2 w)
        {
            var oc = (OrthographicCamera)vp.Camera!;
            var s = PixelSize();
            return vp.PointToScreen(new Point((w.X - oc.Position.X) / s + vp.ActualWidth / 2, -(w.Y - oc.Position.Y) / s + vp.ActualHeight / 2));
        }
        async Task VClick(double x, double y, bool ctrl = false, double k = 0.5)
        {
            var w = new V2(x, y);
            await MoveTo(W2S(w)); await Task.Delay(180);
            d.PixelSize = PixelSize();
            d.MouseMove(w); d.LeftDown(w, ctrl); d.LeftUp(w, ctrl);
            await Idle(); await Pace(k);
            L($"viewport {(ctrl ? "ctrl+" : "")}click ({x},{y})");
        }
        async Task VBox(double x0, double y0, double x1, double y1)
        {
            var a = new V2(x0, y0); var b = new V2(x1, y1);
            await MoveTo(W2S(a)); await Task.Delay(200);
            d.PixelSize = PixelSize();
            d.MouseMove(a); d.LeftDown(a);
            for (int i = 1; i <= 24; i++)
            {
                var p = new V2(x0 + (x1 - x0) * i / 24.0, y0 + (y1 - y0) * i / 24.0);
                var sp = W2S(p); SetCursorPos((int)sp.X, (int)sp.Y);
                d.MouseMove(p); await Task.Delay(30);
            }
            d.LeftUp(b);
            await Idle(); await Pace(0.6);
            L($"viewport box ({x0},{y0})-({x1},{y1})");
        }
        async Task Zoom() { vm.ZoomExtentsCommand.Execute(null); await Idle(300); }
        async Task CloseWin(Window? w)
        {
            if (w == null) return;
            try
            {
                var p = w.PointToScreen(new Point(w.ActualWidth - 18, -14));
                await MoveTo(p); await Task.Delay(250);
                w.Close();
            }
            catch { try { w.Close(); } catch { } }
            await Idle(); await Pace(0.4);
        }
        async Task<T?> WaitWin<T>(int ms = 6000) where T : Window
        {
            for (int i = 0; i < ms / 100; i++)
            {
                var w = Application.Current.Windows.OfType<T>().FirstOrDefault(x => x.IsVisible);
                if (w != null) { await Idle(200); return w; }
                await Task.Delay(100);
            }
            L("FAIL 等待窗口超时 " + typeof(T).Name);
            return null;
        }
        void G(string at) => L($"DIAG gravity@{at} = {string.Join(";", vm.Loads.Where(l => l.Type == "gravity").Select(l => l.Target))} sel={vm.SelectedLoad?.Type}:{vm.SelectedLoad?.Target} kind={vm.LoadTargetKind}");
        async Task Script(string label, params string[] lines)
        {
            var tmp = Path.Combine(Path.GetTempPath(), "geo2d_demo_" + Guid.NewGuid().ToString("N") + ".txt");
            await File.WriteAllLinesAsync(tmp, lines, Encoding.UTF8);
            try { await vm.RunDrawScript(tmp); } finally { try { File.Delete(tmp); } catch { } }
            L("script " + label);
        }
        async Task Shot(string name)
        {
            try
            {
                var path = Path.Combine(outDir, "shots", name + ".png");
                await WindowCapture.SaveAsync(main, path);
                L("shot " + name);
            }
            catch (Exception ex) { L("shot fail " + name + " " + ex.Message); }
        }

        try
        {
            main.WindowState = WindowState.Maximized;
            main.Activate();
            await Idle(800);

            // ================= 01 新建工程 =================
            Caption("① 新建工程（文件 → 新建）");
            var folder = Path.Combine(outDir, "工程_悬臂桩基坑_" + soilLabel + "_" + DateTime.Now.ToString("HHmmss"));
            var prevAsk = vm.AskNewProject; var prevFolder = vm.AskNewFolderPath;
            vm.AskNewFolderPath = _ => folder;
            vm.AskNewProject = editor =>
            {
                var dlg = new NewProjectWindow { DataContext = editor, Owner = main };
                dlg.Loaded += async (_, _) =>
                {
                    await Task.Delay(500);
                    await Type(TB(dlg, "ProjectName"), "悬臂桩基坑" + soilLabel + "对照", "工程名");
                    await Pace(0.6);
                    var ok = UiClick.FindButton(dlg, Loc.Get("Common.Ok")) ?? UiClick.FindButton(dlg, "确定");
                    if (ok != null) { await MoveTo(Center(ok)); await Task.Delay(300); }
                    editor.ForceUnit = "N"; editor.LengthUnit = "m";
                    if (ok != null) UiClick.InvokeButton(ok); else editor.AcceptCommand.Execute(null);
                };
                return dlg.ShowDialog();
            };
            await ClickMenu("Menu.File", "Menu.File.New");
            for (int i = 0; i < 100 && vm.Project == null; i++) await Task.Delay(100);
            await Idle(600);
            vm.AskNewProject = prevAsk; vm.AskNewFolderPath = prevFolder;
            if (vm.Project == null) throw new InvalidOperationException("新建工程失败");
            L("project " + vm.Project.DbPath);

            // ================= 02 几何 =================
            Caption("② 几何：外框 30×20 m、土层分界线 −3/−8/−14 m、坑底线 −6 m、桩线 x=8 m");
            await ClickTab("Tab.Geom");
            async Task DrawGeom(string btnKey, string x1, string y1, string x2, string y2, string what)
            {
                await ClickBtn(main, btnKey, 0.6);
                var tw = main.Tool("draw-geom");
                if (tw == null) { L("FAIL no draw-geom"); return; }
                await Type(TB(tw, "X1"), x1, what + " X1"); await Type(TB(tw, "Y1"), y1, "Y1");
                await Type(TB(tw, "X2"), x2, "X2"); await Type(TB(tw, "Y2"), y2, "Y2");
                await ClickBtn(tw, "Geom.Midas.Apply", 0.8);
                if (vm.Project!.Edges.Count == 0) await Zoom();
            }
            await DrawGeom("Draw.Rect", "0", "-20", "30", "0", "外框");
            await Zoom();
            await DrawGeom("Draw.Line", "0", "-3", "30", "-3", "杂填土底");
            await DrawGeom("Draw.Line", "0", "-8", "30", "-8", "粉质黏土底");
            await DrawGeom("Draw.Line", "0", "-14", "30", "-14", "中砂底");
            await DrawGeom("Draw.Line", "0", "-6", "8", "-6", "坑底");
            await DrawGeom("Draw.Line", "8", "0", "8", "-14", "桩");
            await CloseWin(main.Tool("draw-geom"));
            await Zoom();

            Caption("② 框选全部线 → 交点打断");
            await Click(UiClick.FindButton(main, Loc.Get("Draw.Select")), "Draw.Select", 0.4);
            await VBox(-1, -21, 31, 1);
            await ClickBtn(main, "Draw.BreakAtIntersections");
            L($"edges={vm.Project!.Edges.Count}");

            // ================= 03 生成面 =================
            Caption("③ 生成面：框选线 → 确定");
            await ClickBtn(main, "Draw.Faces");
            var faceWin = main.Tool("face");
            if (faceWin != null)
            {
                await ClickBtn(faceWin, "Face.Dlg.SelectLines.Btn", 0.5);
                await VBox(-1, -21, 31, 1);
                var okb = UiClick.FindButton(faceWin, Loc.Get("Common.Ok")) ?? UiClick.FindButton(faceWin, "确认") ?? UiClick.FindButton(faceWin, "确定");
                await Click(okb, "face OK");
                await CloseWin(main.Tool("face"));
            }
            await Zoom();
            L($"regions={vm.Project!.Regions.Count}");

            // ================= 04 材料 =================
            Caption("④ 材料：四层土（" + soilCaption + "）");
            await ClickTab("Tab.Mesh");
            await ClickBtn(main, "Rib.Material");
            var matWin = main.Tool("material");
            var matLines = useHs
                ? new[]
                {
                    "addmat 杂填土 hs E50=8e6 Eoed=8e6 Eur=24e6 nu=0.32 rho=1800 c=10e3 phi=15 psi=0",
                    "addmat 粉质黏土 hs E50=20e6 Eoed=20e6 Eur=60e6 nu=0.33 rho=1900 c=25e3 phi=20 psi=0",
                    "addmat 中砂 hs E50=40e6 Eoed=40e6 Eur=120e6 nu=0.30 rho=2000 c=2e3 phi=32 psi=0",
                    "addmat 强风化岩 hs E50=120e6 Eoed=120e6 Eur=360e6 nu=0.26 rho=2200 c=80e3 phi=35 psi=0",
                    "addmat C30 elastic E=30e9 nu=0.2 rho=2500",
                    "k0 杂填土 auto", "k0 粉质黏土 auto", "k0 中砂 auto", "k0 强风化岩 0.45"
                }
                : new[]
                {
                    "addmat 杂填土 mc E=8e6 nu=0.32 rho=1800 c=10e3 phi=15 psi=0",
                    "addmat 粉质黏土 mc E=20e6 nu=0.33 rho=1900 c=25e3 phi=20 psi=0",
                    "addmat 中砂 mc E=40e6 nu=0.30 rho=2000 c=2e3 phi=32 psi=0",
                    "addmat 强风化岩 mc E=120e6 nu=0.26 rho=2200 c=80e3 phi=35 psi=0",
                    "addmat C30 elastic E=30e9 nu=0.2 rho=2500",
                    "k0 杂填土 auto", "k0 粉质黏土 auto", "k0 中砂 auto", "k0 强风化岩 0.45"
                };
            await Script("materials", matLines);
            L("materials " + soilLabel + ": " + string.Join(" | ", matLines.Take(5)));
            if (matWin != null)
            {
                var grid = UiClick.FindVisualChildren<DataGrid>(matWin).FirstOrDefault();
                if (grid != null)
                    foreach (var name in new[] { "杂填土", "粉质黏土", "中砂", "强风化岩" })
                    {
                        var m = vm.Materials.FirstOrDefault(x => x.Name == name);
                        if (m == null) continue;
                        grid.SelectedItem = m; grid.ScrollIntoView(m); await Idle();
                        if (grid.ItemContainerGenerator.ContainerFromItem(m) is FrameworkElement row) await MoveTo(Center(row));
                        await Pace(0.5);
                    }
                await Pace(0.5);
                await CloseWin(matWin);
            }

            // ================= 05 属性 =================
            Caption("⑤ 属性：每层一个平面应变属性（建立 → 建立2D）");
            await ClickBtn(main, "Prop.Open");
            var propWin = main.Tool("props");
            foreach (var (pname, mname) in new[] { ("P-杂填土", "杂填土"), ("P-粉质黏土", "粉质黏土"), ("P-中砂", "中砂"), ("P-强风化岩", "强风化岩") })
            {
                if (propWin == null) break;
                var arrow = propWin.FindName("CreateBtn") as Button;
                await Click(arrow, "建立", 0.5);
                var cm = (propWin.FindName("CreateMenu") as ContextMenu);
                await Idle(300);
                var mi2 = cm?.Items.OfType<MenuItem>().FirstOrDefault(m => UiClick.TextMatch(UiClick.ContentText(m.Header), Loc.Get("Prop.Create2D")));
                await Click(mi2, "建立2D", 0.3);
                if (cm != null) cm.IsOpen = false;
                var fw = await WaitWin<FacePropWindow>();
                if (fw == null) continue;
                await Type(TB(fw, "Name"), pname, "属性名");
                await Choose(CB(fw, "Material"), o => Prop(o, "Name") == mname, "材料");
                await ClickBtn(fw, "Common.Ok", 0.6);
            }
            if (propWin != null)
            {
                await Click(propWin.FindName("CreateBtn") as Button, "建立", 0.5);
                var cm1 = propWin.FindName("CreateMenu") as ContextMenu;
                await Idle(300);
                await Click(cm1?.Items.OfType<MenuItem>().FirstOrDefault(m => UiClick.TextMatch(UiClick.ContentText(m.Header), Loc.Get("Prop.Create1D"))), "建立1D", 0.3);
                if (cm1 != null) cm1.IsOpen = false;
                var lw1 = await WaitWin<LinePropWindow>();
                if (lw1 != null)
                {
                    await Type(TB(lw1, "Name"), "桩 C30 D0.8@1.2", "一维属性名");
                    await Click(UiClick.FindTabItem(lw1, Loc.Get("LineProp.Beam")), "梁页签", 0.5);
                    await Choose(CB(lw1, "BeamMaterial"), o => Prop(o, "Name") == "C30", "梁材料");
                    await Choose(CB(lw1, "BeamShape"), o => Prop(o, "Id") == "circle", "截面形状");
                    await Type(TB(lw1, "BeamD"), "0.8", "桩径 D");
                    await Type(TB(lw1, "BeamSpacing"), "1.2", "桩间距");
                    await ClickBtn(lw1, "Common.Ok", 0.8);
                }
            }
            await Pace(0.8);
            await CloseWin(propWin);

            // ================= 06 桩：一维网格（析取为梁单元）=================
            Caption("⑥ 桩：网格 → 1D，点选桩线，一维属性=桩 C30 D0.8@1.2（梁单元）");
            await ClickBtn(main, "Rib.Mesh.1D");
            var m1 = main.Tool("mesh");
            if (m1 != null)
            {
                await ClickBtn(m1, "Mesh.Gts.Pick", 0.4);
                await VClick(8, -1.5); await VClick(8, -4.5, true); await VClick(8, -7, true); await VClick(8, -11, true);
                vm.MeshTool.NotifyTargetChanged();
                await Type(TB(m1, "Drawing.SeedSizeText"), "0.5", "播种尺寸");
                await Choose(CB(m1, "SelectedLineProp"), o => (Prop(o, "Label") ?? "").Contains("桩"), "一维属性");
                await TypeCombo(CB(m1, "MeshGroup1DText"), "悬臂桩", "网格组");
                await ClickBtn(m1, "Mesh.Gts.Run1D", 1.2);
                await CloseWin(m1);
            }
            L($"structs={vm.Project!.StructMembers.Count}");

            // ================= 07 尺寸控制 =================
            Caption("⑦ 尺寸控制：坑内地表/坑底/分层线按 0.5 m 划分");
            await ClickTab("Tab.Geom");
            await Click(UiClick.FindButton(main, Loc.Get("Draw.Select")), "Draw.Select", 0.3);
            await ClickTab("Tab.Mesh");
            d.SelectionFilter = SelectionFilterKind.Line;
            await VClick(4, 0); await VClick(4, -3, true); await VClick(4, -6, true);
            await ClickBtn(main, "SizeCtrl.Open");
            var sc = await WaitWin<SizeControlWindow>();
            if (sc != null)
            {
                await Type(TB(sc, "SizeText"), "0.5", "单元长度");
                var okb = UiClick.FindButton(sc, Loc.Get("Common.Ok")) ?? UiClick.FindButton(sc, Loc.Get("SizeCtrl.Apply"));
                await Click(okb, "size OK");
                if (sc.IsVisible) await CloseWin(sc);
            }
            d.SelectionFilter = SelectionFilterKind.All;

            // ================= 08 2D 网格 =================
            Caption("⑧ 网格 → 2D：逐层选面赋属性、设网格组，生成网格");
            await ClickBtn(main, "Rib.Mesh.2D");
            var m2 = main.Tool("mesh");
            if (m2 != null)
            {
                async Task Apply2D((double X, double Y)[] faces, string prop, string size, string group)
                {
                    await ClickBtn(m2, "Mesh.Gts.Pick", 0.3);
                    bool first = true;
                    foreach (var (x, y) in faces) { await VClick(x, y, !first, 0.3); first = false; }
                    vm.MeshTool.NotifyTargetChanged();
                    await Choose(CB(m2, "SelectedFaceProp"), o => Prop(o, "Label") == prop, "二维属性");
                    await Type(TB(m2, "Drawing.MeshLcText"), size, "网格尺寸");
                    await TypeCombo(CB(m2, "Drawing.MeshGroupText"), group, "网格组");
                    await ClickBtn(m2, "Mesh.Gts.ApplyProps", 0.6);
                }
                await Apply2D(new[] { (4.0, -1.5) }, "P-杂填土", "0.5", "开挖1");
                await Apply2D(new[] { (4.0, -4.5) }, "P-粉质黏土", "0.5", "开挖2");
                await Apply2D(new[] { (19.0, -1.5) }, "P-杂填土", "1", "坑外");
                await Apply2D(new[] { (4.0, -7.0), (19.0, -5.5) }, "P-粉质黏土", "0.8", "土体");
                await Apply2D(new[] { (4.0, -11.0), (19.0, -11.0) }, "P-中砂", "1", "土体");
                await Apply2D(new[] { (15.0, -17.0) }, "P-强风化岩", "1.5", "土体");
                Caption("⑧ 清空选择后生成全部面网格");
                await Click(UiClick.FindButton(main, Loc.Get("Draw.Select")), "Draw.Select", 0.3);
                await VClick(15, 2, false, 0.3);
                d.ClearSelection();
                vm.MeshTool.NotifyTargetChanged();
                L("selection before RunMesh=" + d.Selection.Count + " regions=" + d.SelectedRegions.Count);
                await ClickBtn(m2, "Mesh.Gts.RunMesh", 1.0);
                var mshPath = Path.Combine(Path.GetDirectoryName(vm.Project!.DbPath) ?? "", "mesh", "model.msh");
                for (int i = 0; i < 900; i++)
                {
                    if (File.Exists(mshPath) && (vm.Log.Contains("[run] exit=") || vm.Log.Contains("[error]"))) break;
                    if (vm.Log.Contains("[error]") && !File.Exists(mshPath)) break;
                    if (i > 0 && i % 150 == 0) L($"mesh waiting {i * 0.2:F0}s exists={File.Exists(mshPath)}");
                    await Task.Delay(200);
                }
                await Idle(800);
                await CloseWin(m2);
            }
            await Zoom(); await Pace();
            L("mesh msh=" + File.Exists(Path.Combine(Path.GetDirectoryName(vm.Project!.DbPath) ?? "", "mesh", "model.msh"))
                + " log: " + (vm.Log.Split('\n').LastOrDefault(l => l.Contains("[run]") || l.Contains("[mesh]") || l.Contains("[error]") || l.Contains("[gen]")) ?? "?"));
            if (!File.Exists(Path.Combine(Path.GetDirectoryName(vm.Project!.DbPath) ?? "", "mesh", "model.msh")))
                L("FAIL 网格未写出 model.msh");
            await Shot("08_mesh_" + soilLabel);

            // ================= 09 边界 =================
            async Task Boundary(bool tx, bool ty, (double X, double Y)[] edges, string caption)
            {
                Caption(caption);
                await ClickTab("Tab.Boundary");
                await ClickBtn(main, "Rib.Bc.Constraint");
                var bw = main.Tool("boundary");
                if (bw == null) { L("FAIL no boundary"); return; }
                await Click(UiClick.FindTabItem(bw, Loc.Get("Bound.Tab.Advanced")), "高级页签", 0.5);
                // 类型下拉只剩铰接/无转动；只约束水平须在铰接下取消 TY，写入类型才是 fix_ux。
                var pickBtn = UiClick.FindVisualChildren<Button>(bw)
                    .FirstOrDefault(b => b.IsVisible && b.Command == vm.BoundPickTargetCommand);
                if (pickBtn == null)
                    pickBtn = UiClick.FindVisualChildren<Button>(bw)
                        .FirstOrDefault(b => b.IsVisible && (b.Content?.ToString() ?? "").Length > 0
                            && (b.Command?.ToString() ?? "").Contains("BoundPick", StringComparison.OrdinalIgnoreCase));
                await Click(pickBtn, "选择目标(高级页)", 0.5);
                bool first = true;
                foreach (var (x, y) in edges) { await VClick(x, y, !first, 0.35); first = false; }
                async Task SetDof(string name, bool on)
                {
                    var cb = UiClick.FindVisualChildren<CheckBox>(bw)
                        .FirstOrDefault(c => c.IsVisible && (c.Content?.ToString() ?? "") == name);
                    if (cb == null) { L("FAIL 找不到自由度勾选 " + name); return; }
                    if (cb.IsChecked != on)
                        await Click(cb, (on ? "勾选 " : "取消 ") + name, 0.25);
                    L($"dof {name} = {cb.IsChecked}");
                }
                await SetDof("TX", tx);
                await SetDof("TY", ty);
                L($"constraint type={vm.SelectedConstraint?.Type} target={vm.SelectedConstraint?.Target} TX={vm.BoundDofTx} TY={vm.BoundDofTy}");
                await Pace(0.6);
                await ClickBtn(bw, "Common.Ok", 0.8);
            }
            await Boundary(true, false, new[] { (0.0, -1.5), (0.0, -4.5), (0.0, -7.0), (0.0, -11.0), (0.0, -17.0) }, "⑨ 边界：左侧对称轴 x=0 — 点选多条边（Ctrl）→ 只约束 TX");
            await Boundary(true, false, new[] { (30.0, -1.5), (30.0, -5.5), (30.0, -11.0), (30.0, -17.0) }, "⑨ 边界：右侧 x=30 — 点选多条边 → 只约束 TX");
            await Boundary(true, true, new[] { (15.0, -20.0) }, "⑨ 边界：底边 y=−20 — 铰接 TX+TY");
            L("constraints: " + string.Join("; ", (vm.Project?.Constraints ?? []).Select(c => $"{c.Name}:{c.Type}:{c.Target}")));

            // ================= 10 荷载 =================
            Caption("⑩ 荷载：自重（目标=全部，无需拾取）");
            await ClickBtn(main, "Rib.Ld.Gravity");
            var lw = main.Tool("load");
            G("open");
            if (lw != null) { await Pace(0.8); await ClickBtn(lw, "Bound.Apply", 0.6); G("apply"); await CloseWin(lw); G("close"); }
            await Script("case", "addcase 坑外超载"); G("addcase");
            Caption("⑩ 荷载：坑外地表超载 20 kPa — 选择目标后点选地表边");
            await ClickBtn(main, "Rib.Ld.Pressure");
            lw = main.Tool("load");
            if (lw != null)
            {
                G("pressure-open");
                await Choose(CB(lw, "CaseId"), o => o.ToString() == vm.Cases[^1].Id.ToString(), "工况");
                G("case-chosen");
                await ClickBtn(lw, "Load.SelectTarget", 0.4);
                await VClick(19, 0);
                L($"surcharge target = {vm.SelectedLoad?.Target} (sel={d.Selection.Count} filter={d.SelectionFilter} tool={d.Tool})");
                await Click(UiClick.FindTabItem(lw, Loc.Get("Load.Tab.Values")), "荷载值页", 0.5);
                await Type(TB(lw, "Q1"), "20", "q1 kPa");
                await Type(TB(lw, "Q2"), "20", "q2 kPa");
                await ClickBtn(lw, "Bound.Apply", 0.8); G("p-apply");
                await CloseWin(lw); G("p-close");
            }

            // ================= 11 施工步 =================
            Caption("⑪ 施工步：初始地应力 → 激活悬臂桩 → 坑外超载 → 开挖 −3 m → 开挖 −6 m");
            var pileIds = vm.Project!.StructMembers.Select(m => m.Id).ToList();
            var st = new List<string> { "initstress k0", "analysis staged", "addstage 初始地应力", "addstage 激活悬臂桩" };
            st.AddRange(pileIds.Select(id => $"stageitem act struct {id}"));
            st.AddRange(new[] { "addstage 坑外超载", $"stageitem act case {vm.Cases[^1].Id}",
                "addstage 第一层开挖至-3m", "stageitem deact group 开挖1",
                "addstage 第二层开挖至-6m", "stageitem deact group 开挖2" });
            await Script("stages", st.ToArray());
            await ClickTab("Tab.Analysis");
            await ClickBtn(main, "Rib.Stage", 1.6);
            var sw = main.Tool("stage");
            if (sw != null)
            {
                var stl = UiClick.FindVisualChildren<DataGrid>(sw).FirstOrDefault(x => x.IsVisible && x.Items.Count >= 5)
                              ?? UiClick.FindVisualChildren<Selector>(sw).FirstOrDefault(x => x.IsVisible && x.Items.Count >= 5 && x is not ComboBox);
                if (stl != null)
                    for (int i = 0; i < stl.Items.Count; i++)
                    {
                        stl.SelectedIndex = i; await Idle();
                        if (stl.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement fe) await MoveTo(Center(fe), 8);
                        await Pace(0.7);
                    }
                await CloseWin(sw);
            }

            Caption("⑪ 新建分析工况：施工阶段 + 默认阶段组，初始地应力 K0");
            await ClickTab("Tab.Analysis");
            await ClickBtn(main, "Rib.AnalysisCase", 1.0);
            var acw = await WaitWin<AnalysisCaseWindow>();
            if (acw != null)
            {
                await Type(TB(acw, "TitleText"), "悬臂桩开挖对照", "工况标题");
                await Choose(CB(acw, "SolutionKey"), o => Prop(o, "Key") == "staged", "求解类型 施工阶段");
                var setCb = CB(acw, "StageSetId");
                if (setCb != null && setCb.SelectedItem == null && setCb.Items.Count > 0)
                    await Choose(setCb, _ => true, "阶段组");
                await ClickBtn(acw, "AnalysisCase.Confirm", 0.8);
                if (acw.IsVisible) await CloseWin(acw);
            }
            var acLast = vm.Project?.AnalysisCases.LastOrDefault();
            L("analysisCases=" + (vm.Project?.AnalysisCases.Count ?? 0)
                + " active=" + vm.Project?.ActiveAnalysisCaseId
                + " type=" + acLast?.SolutionType
                + " set=" + acLast?.StageSetId
                + " init=" + acLast?.InitMethod);
            if ((vm.Project?.AnalysisCases.Count ?? 0) == 0)
                L("FAIL 未创建分析工况，求解会被拒绝");

            Caption("⑫ 保存工程");
            await ClickMenu("Menu.File", "Menu.File.Save");

            // ================= 13 求解 =================
            Caption("⑬ 分析计算：分阶段求解（OpenSees）");
            await ClickTab("Tab.Analysis");
            await ClickBtn(main, "Rib.AnalysisWindow");
            var aw = main.Tool("analysis");
            if (aw != null)
            {
                await Pace(0.8);
                var before = vm.Log.Length;
                await ClickBtn(aw, "Rib.Solve", 0.5);
                for (int i = 0; i < 12000; i++)
                {
                    var tail = vm.Log.Length > before ? vm.Log[before..] : "";
                    if (tail.Contains("[result]") || tail.Contains("[error]")) break;
                    if (i > 0 && i % 150 == 0) L($"solve waiting {i * 0.2:F0}s ...");
                    await Task.Delay(200);
                }
                await Idle(1000);
                await CloseWin(aw);
            }
            foreach (var l in vm.Log.Split('\n').Where(l => l.Contains("[result]") || l.Contains("[error]") || l.Contains("阶段") || l.Contains("TOPO_RESIDUAL_RAMP") || l.Contains("ANALYZE_SUBDIVIDE_CUT")).TakeLast(24)) L("solve: " + l.Trim());
            await Shot("13_solve_" + soilLabel);

            // ================= 14 后处理 =================
            Caption("⑭ 后处理：末阶段水平位移 Ux 云图（变形放大）");
            await ClickTab("Tab.Result");
            await ClickBtn(main, "Rib.Post");
            var pw = main.Tool("post");
            if (pw != null)
            {
                var post = vm.Post;
                var act = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "Active");
                if (act != null && act.IsChecked != true) await Click(act, "显示云图", 0.5);
                var stCb = CB(pw, "SelectedStage");
                if (stCb != null && stCb.Items.Count > 0) await Choose(stCb, o => ReferenceEquals(o, stCb.Items[^1]), "阶段");
                var defo = UiClick.FindVisualChildren<CheckBox>(pw).FirstOrDefault(c => PathOf(c, ToggleButton.IsCheckedProperty) == "Deformed");
                if (defo != null && defo.IsChecked != true) await Click(defo, "变形", 0.4);
                await Choose(CB(pw, "Quantity"), o => Prop(o, "Q") == nameof(PostQuantity.Ux), "物理量 Ux");
                await ClickBtn(pw, "Common.Apply", 2.5);
                await Shot("14_post_ux_" + soilLabel);
                Caption("⑭ 后处理：总位移 |U| 云图");
                await Choose(CB(pw, "Quantity"), o => Prop(o, "Q") == nameof(PostQuantity.UMag), "物理量 |U|");
                await ClickBtn(pw, "Common.Apply", 3.0);
                await Shot("14_post_umag_" + soilLabel);
                // 结果摘要：各阶段桩顶/坑底/桩底侧移、坑外沉降、坑底隆起
                try { Summarize(post, vm, L); } catch (Exception ex) { L("summary ex " + ex.Message); }
                await Pace(2);
            }
            Caption("完成：悬臂桩基坑 建模 → 网格 → 边界/荷载 → 施工步 → 求解 → 位移云图");
            await Pace(3);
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

    static long NearestNode(PostData data, HashSet<long> have, double x, double y) =>
        data.Nodes.Where(kv => have.Contains(kv.Key))
            .OrderBy(kv => Math.Pow(kv.Value.X - x, 2) + Math.Pow(kv.Value.Y - y, 2))
            .First().Key;

    static void Summarize(PostViewModel post, MainViewModel vm, Action<string> L)
    {
        var data = post.Data;
        if (data == null || post.StageList.Count == 0) { L("summary: no post data"); return; }
        var k = PostService.Unit(PostQuantity.Ux); // m -> mm
        var orig = post.Target;
        L($"summary: stages={data.Stages.Count} nodes={data.Nodes.Count}");
        try
        {
            foreach (var st in post.StageList.ToList())
            {
                post.SelectedStage = st;
                var cur = post.Current;
                if (cur == null) { L($"summary: stage {st} no current"); continue; }
                var ux = PostService.NodalField(data, cur, PostQuantity.Ux);
                var uy = PostService.NodalField(data, cur, PostQuantity.Uy);
                var um = PostService.NodalField(data, cur, PostQuantity.UMag);
                if (ux.Count == 0) { L($"summary: stage {st.Index} {st.Name} empty field"); continue; }
                var have = ux.Keys.ToHashSet();
                long At(double x, double y) => NearestNode(data, have, x, y);
                var top = At(8, 0);
                var mid = At(8, -6);
                var tip = At(8, -14);
                L($"summary: stage {st.Index} {st.Name} nodes={ux.Count} Ux[{ux.Values.Min() * k:F2}, {ux.Values.Max() * k:F2}] Uy[{uy.Values.Min() * k:F2}, {uy.Values.Max() * k:F2}] |U|max={um.Values.Max() * k:F2} mm");
                L($"summary(mm): 桩 顶/坑底/底 节点 {top}/{mid}/{tip} "
                    + $"Ux={ux[top] * k:F2}/{ux[mid] * k:F2}/{ux[tip] * k:F2} "
                    + $"Uy={uy.GetValueOrDefault(top) * k:F2}/{uy.GetValueOrDefault(mid) * k:F2}/{uy.GetValueOrDefault(tip) * k:F2}");
                var settleXs = new[] { 8.5, 10.0, 12.0, 15.0, 20.0, 25.0 };
                var settle = settleXs.Select(x =>
                {
                    var id = At(x, 0);
                    var p = data.Nodes[id];
                    return $"{p.X:G3}:{uy.GetValueOrDefault(id) * k:F2}";
                });
                L("summary(mm): 坑外地表沉降 x:Uy " + string.Join(" ", settle));
                var heaveXs = new[] { 0.5, 2.0, 4.0, 6.0, 7.5 };
                var heave = heaveXs.Select(x =>
                {
                    var id = At(x, -6);
                    var p = data.Nodes[id];
                    return $"{p.X:G3}:{uy.GetValueOrDefault(id) * k:F2}";
                });
                L("summary(mm): 坑底隆起 x:Uy " + string.Join(" ", heave));
                var pile = data.Nodes.Where(kv => have.Contains(kv.Key) && Math.Abs(kv.Value.X - 8) < 0.05 && kv.Value.Y <= 0.05 && kv.Value.Y >= -14.05)
                    .OrderByDescending(kv => kv.Value.Y)
                    .Select(kv => $"{kv.Value.Y:G3}:{ux[kv.Key] * k:F1}");
                L("summary(mm): 桩身 Ux 沿深度 " + string.Join(" ", pile));
                if (data.History.FirstOrDefault(h => h.Seq == st.Seq || h.Index == st.Index) is { } hist
                    && hist.Members.Count > 0)
                {
                    foreach (var (id, mh) in hist.Members)
                        L($"summary: 构件 {id} {mh.Name} {mh.Type} N[{mh.NMin:F1}, {mh.NMax:F1}] N  |M|max={mh.MAbsMax:F1} N·m  HeadUx={(mh.HeadUx is double hx ? hx * k : double.NaN):F2} mm");
                }
            }
        }
        finally
        {
            if (!string.IsNullOrEmpty(orig)) post.Target = orig;
        }
    }
}
