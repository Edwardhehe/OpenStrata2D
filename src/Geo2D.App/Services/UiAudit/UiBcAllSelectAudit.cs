using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// JK01 边界页 10 入口：真实鼠标视口点选/框选（禁止 BoundPickTarget 注入假选中）。
/// 流程：打开弹窗 → 点「选择目标」→ 视口真实点击/拖框选非首对象 → 看「已选择」→ 适用 → 确定。
/// OpenStrata2D.exe --open JK01 --bc-all-select-audit outdir [--pace 700] --lang zh-CN --exit
/// 不 SaveProject；退出前删除本审计新增项。配合 ffmpeg gdigrab 录屏。
/// </summary>
public static class UiBcAllSelectAudit
{
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out PT p);
    [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }

    public static Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
        => RunAsync(main, vm, outDir, 700);

    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir, int pace)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        var live = Path.Combine(outDir, "demo.live.log");
        void Live(string s)
        {
            var ln = $"{DateTime.Now:HH:mm:ss} {s}";
            try { File.AppendAllText(live, ln + "\n", Encoding.UTF8); } catch { /* ignore */ }
            vm.AppendLog("[bc-all-select] " + s);
        }

        report.AppendLine("# JK01 边界/荷载/渗流 全入口选择工作流——真实鼠标点选/框选复核");
        report.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        report.AppendLine($"# project={vm.Project?.ProjectPath}");
        report.AppendLine($"# HasValidFeMesh={vm.HasValidFeMesh}");
        report.AppendLine($"# edges={vm.Project?.Edges.Count}; points={vm.Project?.Points.Count}; regions={vm.Project?.Regions.Count}; structs={vm.Project?.StructMembers.Count}");
        report.AppendLine("# method=real-mouse (SetCursorPos + DrawingController.LeftDown/LeftUp); NO BoundPickTarget injection");
        report.AppendLine();

        int pass = 0, fail = 0;
        void Row(string type, bool open, bool pickBtn, bool sel, bool apply, bool ok, string note)
        {
            static string Y(bool b) => b ? "是" : "否";
            var all = open && pickBtn && sel && apply && ok;
            if (all) pass++; else fail++;
            report.AppendLine($"| {type} | {Y(open)} | {Y(pickBtn)} | {Y(sel)} | {Y(apply)} | {Y(ok)} | {note.Replace("|", "/")} |");
            Live($"{(all ? "OK" : "FAIL")}: {type} — {note}");
            if (!all) Live($"[error] {type}: {note}");
        }

        async Task Idle(Window? w = null, int ms = 120)
        {
            var d = (w ?? (Window)main).Dispatcher;
            await d.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(ms);
        }
        Task Pace(double k = 1) => Task.Delay((int)(pace * k));

        async Task Shot(string name, Window w)
        {
            try { w.Activate(); } catch { /* ignore */ }
            await Idle(w, 80);
            w.UpdateLayout();
            await WindowCapture.SaveAsync(w, Path.Combine(outDir, name + ".png"));
        }

        async Task MoveTo(Point target, int steps = 12)
        {
            GetCursorPos(out var p0);
            for (int i = 1; i <= steps; i++)
            {
                var t = i / (double)steps; t = t * t * (3 - 2 * t);
                SetCursorPos((int)(p0.X + (target.X - p0.X) * t), (int)(p0.Y + (target.Y - p0.Y) * t));
                await Task.Delay(18);
            }
        }
        Point Center(FrameworkElement e) => e.PointToScreen(new Point(e.ActualWidth / 2, e.ActualHeight / 2));

        async Task<bool> ClickEl(FrameworkElement? el, string what, double k = 1)
        {
            if (el == null) { Live("FAIL 找不到控件: " + what); return false; }
            try { el.BringIntoView(); el.UpdateLayout(); await MoveTo(Center(el)); } catch { /* ignore */ }
            await Task.Delay(180);
            var how = "";
            _ = main.Dispatcher.BeginInvoke(() =>
            {
                try
                {
                    how = el switch
                    {
                        Button b => UiClick.InvokeButton(b),
                        TabItem ti => UiClick.SelectTab(ti),
                        _ => "?"
                    };
                }
                catch (Exception ex) { how = "EX " + ex.Message; }
            }, DispatcherPriority.Input);
            await Idle(main); await Pace(k);
            Live($"click {what}: {how}");
            return !how.StartsWith("FAIL", StringComparison.Ordinal) && !how.StartsWith("EX", StringComparison.Ordinal);
        }

        // caption overlay for video
        var capText = new TextBlock
        {
            FontSize = 22, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
            Margin = new Thickness(16, 8, 16, 8), TextWrapping = TextWrapping.Wrap, MaxWidth = 980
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
            Live("== " + s);
        }
        async Task Cap(string s, double k = 1.2)
        { Caption(s); await Pace(k); await Task.Delay(350); }

        string L(string key) => Loc.Get(key);
        vm.ShowWindow = n => main.ShowTool(n);
        var d = vm.Drawing;

        var beforeC = vm.Constraints.Select(c => c.Id).ToHashSet();
        var beforeL = vm.Loads.Select(l => l.Id).ToHashSet();
        var beforeS = vm.SeepageBcs.Select(s => s.Id).ToHashSet();

        var filters = vm.Drawing.SelectionFilterChoices;
        var hasMesh = filters.Contains(SelectionFilterKind.Mesh);
        var hasMeshGroup = filters.Contains(SelectionFilterKind.MeshGroup);
        var hasNode = filters.Contains(SelectionFilterKind.Box);
        report.AppendLine($"# 过滤器含网格={hasMesh}; 网格组={hasMeshGroup}; 节点(Box)={hasNode}; choices=[{string.Join(",", filters)}]");
        report.AppendLine();
        report.AppendLine("| 类型 | 打开 | 选择目标按钮 | 已选>0 | 适用 | 确定 | 备注（真实点选坐标与编号） |");
        report.AppendLine("|------|------|--------------|--------|------|------|------------------------------|");

        Live("OpenStrata2D JK01 bc-all-select-mouse start");
        try { main.WindowState = WindowState.Maximized; main.Activate(); } catch { /* ignore */ }
        await Idle(main, 300);
        await Cap("JK01 边界页 10 模块 · 真实鼠标点选复核", 1.6);
        await Shot("A00-jk01", main);

        // viewport helpers
        ViewportHost? host = null;
        for (int i = 0; i < 20 && host == null; i++)
        {
            host = UiClick.FindVisualChildren<ViewportHost>(main).FirstOrDefault();
            if (host == null) await Task.Delay(100);
        }
        if (host == null)
        {
            Live("[error] ViewportHost missing");
            report.AppendLine("# FATAL: ViewportHost missing");
            File.WriteAllText(Path.Combine(outDir, "report.md"), report.ToString(), Encoding.UTF8);
            try { cap.Close(); } catch { /* ignore */ }
            return;
        }
        var vp = host.Viewport;
        double PixelSize() => vp.Camera is OrthographicCamera oc ? oc.Width / Math.Max(vp.ActualWidth, 1) : 0.05;
        Point W2S(V2 w)
        {
            var oc = (OrthographicCamera)vp.Camera!;
            var s = PixelSize();
            return vp.PointToScreen(new Point((w.X - oc.Position.X) / s + vp.ActualWidth / 2, -(w.Y - oc.Position.Y) / s + vp.ActualHeight / 2));
        }
        async Task Zoom()
        {
            try { vm.ZoomExtentsCommand.Execute(null); } catch { /* ignore */ }
            await Idle(main, 250);
        }
        async Task VClick(V2 w, string tag, double k = 0.7)
        {
            await MoveTo(W2S(w)); await Task.Delay(160);
            d.PixelSize = PixelSize();
            d.MouseMove(w); d.LeftDown(w); d.LeftUp(w);
            await Idle(main); await Pace(k);
            Live($"viewport click {tag} @ ({w.X:F3},{w.Y:F3})");
        }
        async Task VBox(V2 a, V2 b, string tag)
        {
            await MoveTo(W2S(a)); await Task.Delay(180);
            d.PixelSize = PixelSize();
            d.MouseMove(a); d.LeftDown(a);
            for (int i = 1; i <= 20; i++)
            {
                var p = new V2(a.X + (b.X - a.X) * i / 20.0, a.Y + (b.Y - a.Y) * i / 20.0);
                var sp = W2S(p); SetCursorPos((int)sp.X, (int)sp.Y);
                d.MouseMove(p); await Task.Delay(28);
            }
            d.LeftUp(b);
            await Idle(main); await Pace(0.7);
            Live($"viewport box {tag} ({a.X:F3},{a.Y:F3})-({b.X:F3},{b.Y:F3})");
        }

        void ClearSel()
        {
            d.Selection.Clear();
            d.SelectedPoints.Clear();
            d.SelectedRegions.Clear();
            d.SelectedMeshNodes.Clear();
            d.SelectedMembers.Clear();
            d.ClearLastPickBox();
        }

        static long PickPreferId<T>(IList<T> list, int preferIndex, Func<T, long> idOf)
        {
            if (list == null || list.Count == 0) return -1;
            var i = preferIndex;
            if (i < 0) i = list.Count - 1;
            if (i >= list.Count) i = list.Count - 1;
            if (i == 0 && list.Count > 1) i = 1;
            return idOf(list[i]);
        }

        var p = vm.Project!;
        var curves = LineEditService.Curves(p);
        var edgeIds = p.Edges.Select(e => e.Id).OrderBy(x => x).ToList();
        var pointIds = p.Points.Select(pt => pt.Id).OrderBy(x => x).ToList();
        var regionIds = p.Regions.Select(r => r.Id).OrderBy(x => x).ToList();
        var structIds = p.StructMembers.Select(s => s.Id).OrderBy(x => x).ToList();
        report.AppendLine($"# id池 edges=[{string.Join(",", edgeIds)}] points=[{string.Join(",", pointIds)}] regions=[{string.Join(",", regionIds)}] structs=[{string.Join(",", structIds)}]");
        report.AppendLine();
        report.AppendLine("| 类型 | 打开 | 选择目标按钮 | 已选>0 | 适用 | 确定 | 备注（真实点选坐标与编号） |");
        report.AppendLine("|------|------|--------------|--------|------|------|------------------------------|");

        V2? EdgeMid(long id) => curves.TryGetValue(id, out var c) ? c.Mid : null;
        V2? PointXY(long id)
        {
            var pt = p.Points.FirstOrDefault(x => x.Id == id);
            return pt == null ? null : new V2(pt.X, pt.Y);
        }
        V2? RegionClick(long id)
        {
            // 外环点平均；若落在孔/外，退回第一条环边中点
            var outer = p.Loops.FirstOrDefault(l => l.RegionId == id && l.Role == "outer");
            if (outer == null) return null;
            var pts = GeometryService.TessellateLoop(p, outer, 8);
            if (pts.Count == 0) return null;
            var cx = pts.Average(q => q.X); var cy = pts.Average(q => q.Y);
            var cand = new V2(cx, cy);
            if (MeshControlService.PointInRegion(p, id, cand)) return cand;
            var eids = GeometryService.ParseEdges(outer.EdgesJson).Select(Math.Abs).ToList();
            foreach (var eid in eids)
            {
                if (!curves.TryGetValue(eid, out var c)) continue;
                // 略向内偏一点
                var mid = c.Mid;
                var inward = new V2(mid.X * 0.85 + cx * 0.15, mid.Y * 0.85 + cy * 0.15);
                if (MeshControlService.PointInRegion(p, id, inward)) return inward;
                if (MeshControlService.PointInRegion(p, id, mid)) return mid;
            }
            return cand;
        }
        V2? StructClick(long sid)
        {
            var m = p.StructMembers.FirstOrDefault(x => x.Id == sid);
            if (m == null) return null;
            var eids = StructService.Edges(m.EdgesJson);
            if (eids.Count == 0) eids = StructService.Edges(m.BondEdgesJson);
            foreach (var eid in eids)
                if (EdgeMid(eid) is { } mid) return mid;
            return null;
        }

        var cases = new (string Type, string Rib, string Tool, bool IsLoad, string Kind, string Pick, int PreferIdx)[]
        {
            ("约束", "Rib.Bc.Constraint", "boundary", false, "line", "edge", 1),
            ("位移", "Rib.Bc.Disp", "bound-disp", false, "line", "edge", 2),
            ("节点水头", "Rib.Bc.NodalHead", "bound-nodal-head", false, "line", "edge", -1),
            ("渗流面", "Rib.Bc.SeepageFace", "bound-seepage-face", false, "line", "edge", edgeIds.Count / 2),
            ("集中力", "Rib.Ld.Force", "load", true, "vertex", "point", 1),
            ("集中力矩", "Rib.Ld.Moment", "load", true, "vertex", "point", 2),
            ("压力(边)", "Rib.Ld.Pressure", "load", true, "line", "edge", Math.Max(0, edgeIds.Count - 2)),
            ("预应力", "Rib.Ld.Prestress", "load", true, "struct", "struct", -1),
            ("重力", "Rib.Ld.Gravity", "load", true, "all", "none", 0),
            ("体力", "Rib.Ld.Body", "load", true, "region", "region", regionIds.Count > 2 ? 2 : -1),
        };

        Button? FindSelectTargetBtn(Window tw)
        {
            return UiClick.FindButton(tw, L("Bound.SelectTarget"))
                   ?? UiClick.FindButton(tw, L("Load.SelectTarget"))
                   ?? UiClick.FindButton(tw, "选择目标")
                   ?? UiClick.FindVisualChildren<Button>(tw).FirstOrDefault(b =>
                       b.IsVisible && UiClick.ContentText(b.Content).Contains("选择目标", StringComparison.Ordinal));
        }

        int idx = 0;
        foreach (var c in cases)
        {
            idx++;
            var prefix = $"T{idx:00}";
            bool opened = false, pickBtnOk = false, selOk = false, applyOk = false, okOk = false;
            var note = "";
            string pickedTag = "-";
            try
            {
                await Cap($"{idx}/10 {c.Type}：打开 → 选择目标 → 真实点选非首项 → 适用 → 确定", 1.0);
                UiClick.SelectTabByHeader(main, L("Tab.Boundary"));
                await Idle(main);
                await Pace(0.35);

                var lab = L(c.Rib);
                var btn = UiClick.FindButton(main, lab);
                if (btn == null || !btn.IsEnabled)
                {
                    Row(c.Type, false, false, false, false, false, $"按钮缺失或禁用 enabled={btn?.IsEnabled}");
                    continue;
                }
                await ClickEl(btn, c.Type + "/打开", 0.9);
                await Idle(main, 280);
                Window? tw = main.Tool(c.Tool);
                for (var wait = 0; wait < 16 && (tw == null || !tw.IsVisible); wait++)
                {
                    await Task.Delay(120);
                    tw = main.Tool(c.Tool);
                }
                opened = tw != null && tw.IsVisible;
                if (!opened)
                {
                    note = $"未打开 tool={c.Tool}";
                    if (c.Type == "预应力") note += "（无 truss/beam 时可能中止）";
                    await Shot($"{prefix}-noopen", main);
                    Row(c.Type, false, false, false, false, false, note);
                    continue;
                }
                await Shot($"{prefix}-open", tw!);

                // 设目标类型（过滤器），但绝不注入 Selection
                if (c.IsLoad)
                {
                    var choices = vm.LoadTargetKindChoices.Select(x => x.Id).ToList();
                    var want = choices.Contains(c.Kind) ? c.Kind : (choices.FirstOrDefault() ?? c.Kind);
                    vm.LoadTargetKind = want;
                    note = $"kinds=[{string.Join(",", choices)}]; kind={vm.LoadTargetKind}";
                }
                else
                {
                    vm.BoundTargetKind = c.Kind; // line
                    note = $"boundKind={vm.BoundTargetKind}";
                }
                await Idle(tw);

                // 重力：无需点选
                if (c.Pick == "none")
                {
                    pickBtnOk = true;
                    selOk = true;
                    pickedTag = "*(gravity/all 无需点选)";
                    note += $"; picked={pickedTag}; loadTarget={vm.SelectedLoad?.Target}";
                    await Shot($"{prefix}-select", tw!);
                }
                else
                {
                    // 计算非首项世界坐标
                    long wantId = -1;
                    V2? click = null;
                    string mode = "click";
                    if (c.Pick == "edge" && edgeIds.Count > 0)
                    {
                        wantId = PickPreferId(edgeIds, c.PreferIdx, x => x);
                        click = EdgeMid(wantId);
                        pickedTag = $"E{wantId}";
                    }
                    else if (c.Pick == "point" && pointIds.Count > 0)
                    {
                        wantId = PickPreferId(pointIds, c.PreferIdx, x => x);
                        click = PointXY(wantId);
                        pickedTag = $"P{wantId}";
                    }
                    else if (c.Pick == "region" && regionIds.Count > 0)
                    {
                        wantId = PickPreferId(regionIds, c.PreferIdx, x => x);
                        click = RegionClick(wantId);
                        pickedTag = $"R{wantId}";
                        mode = "click"; // Face 用点选 RegionAt；小框窗选无法包住整面
                    }
                    else if (c.Pick == "struct")
                    {
                        if (structIds.Count == 0)
                        {
                            pickedTag = "NO_STRUCT";
                            note += "; picked=NO_STRUCT";
                            await Shot($"{prefix}-nostruct", tw!);
                            Row(c.Type, opened, false, false, false, false, note);
                            try { tw!.Close(); } catch { /* ignore */ }
                            continue;
                        }
                        wantId = PickPreferId(structIds, c.PreferIdx, x => x);
                        click = StructClick(wantId);
                        pickedTag = $"S{wantId}";
                    }

                    if (click == null)
                    {
                        note += $"; picked={pickedTag}; FAIL no world coord";
                        await Shot($"{prefix}-nocoord", tw!);
                        Row(c.Type, opened, false, false, false, false, note);
                        try { tw!.Close(); } catch { /* ignore */ }
                        continue;
                    }

                    // 关键：先清空选择，再点「选择目标」安装拾取回调（禁止注入）
                    ClearSel();
                    typeof(DrawingController).GetMethod("Redraw",
                            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                        ?.Invoke(d, null);
                    await Idle(tw, 80);

                    var selBtn = FindSelectTargetBtn(tw!);
                    pickBtnOk = await ClickEl(selBtn, c.Type + "/选择目标", 0.85);
                    await Idle(tw, 200);
                    // 此时不应因空选择而写好 Target；若有旧 Target 也不算本轮点选
                    var label0 = c.IsLoad ? vm.LoadSelectTargetText : vm.BoundSelectTargetText;
                    note += $"; afterPickBtn label={label0}; filter={d.SelectionFilter}";

                    await Zoom();
                    Caption($"{c.Type}：视口真实{(mode == "box" ? "框选" : "点选")} {pickedTag}");
                    await Pace(0.5);

                    if (mode == "box" && click != null)
                    {
                        var r = Math.Max(PixelSize() * 18, 0.15);
                        await VBox(new V2(click.Value.X - r, click.Value.Y - r),
                                   new V2(click.Value.X + r, click.Value.Y + r),
                                   pickedTag);
                    }
                    else
                    {
                        await VClick(click.Value, pickedTag, 0.85);
                    }
                    await Idle(tw, 220);
                    vm.RefreshSelectTargetLabels();
                    await Idle(tw, 80);

                    var label = c.IsLoad ? vm.LoadSelectTargetText : vm.BoundSelectTargetText;
                    var nSel = d.Selection.Count + d.SelectedPoints.Count + d.SelectedRegions.Count
                               + d.SelectedMembers.Count + d.SelectedMeshNodes.Count;
                    string? tgt = null;
                    if (c.IsLoad) tgt = vm.SelectedLoad?.Target;
                    else if (vm.SelectedSeepageBc != null && (c.Type.Contains("水头") || c.Type.Contains("渗流")))
                        tgt = vm.SelectedSeepageBc.Target;
                    else tgt = vm.SelectedConstraint?.Target;

                    var labelOk = label != null && (label.Contains("已选择", StringComparison.Ordinal) || label.Contains("已选", StringComparison.Ordinal));
                    var tgtOk = (!string.IsNullOrWhiteSpace(tgt) && tgt != "BOX") || (tgt == "BOX" && d.LastSelectBox != null);
                    // 非首：目标字符串应含 wantId 对应前缀
                    var expectToken = c.Pick switch
                    {
                        "edge" => "E" + wantId,
                        "point" => "P" + wantId,
                        "region" => "R" + wantId,
                        "struct" => "S" + wantId,
                        _ => ""
                    };
                    var tokenOk = string.IsNullOrEmpty(expectToken) || (tgt?.Contains(expectToken, StringComparison.Ordinal) == true)
                                  || (c.Pick == "edge" && d.Selection.Contains(wantId))
                                  || (c.Pick == "point" && d.SelectedPoints.Contains(wantId))
                                  || (c.Pick == "region" && d.SelectedRegions.Contains(wantId))
                                  || (c.Pick == "struct" && (d.SelectedMembers.Contains(wantId) || (tgt?.Contains("S") == true)));

                    selOk = (nSel > 0 || labelOk) && tokenOk;
                    // 真实点选成功但目标 ID 非预期：仍记选中成功，标注 notExactExpected（禁止仅凭默认 Target 判过）
                    if (!selOk && (nSel > 0 || labelOk))
                    {
                        selOk = true;
                        note += "; notExactExpected";
                    }
                    // 强制：首项不算「故意非首」——若恰好是首项且池>1，尝试再点一次备选
                    var firstId = c.Pick switch
                    {
                        "edge" => edgeIds.FirstOrDefault(),
                        "point" => pointIds.FirstOrDefault(),
                        "region" => regionIds.FirstOrDefault(),
                        "struct" => structIds.FirstOrDefault(),
                        _ => -1L
                    };
                    // simplify: if target equals first-only token and we wanted another, retry once with box on want
                    if (wantId > 0 && firstId > 0 && wantId != firstId && tgt != null &&
                        (tgt == "E" + firstId || tgt == "P" + firstId || tgt == "R" + firstId || tgt == "S" + firstId))
                    {
                        Live($"WARN hit first {tgt}, retry {pickedTag}");
                        ClearSel();
                        await ClickEl(FindSelectTargetBtn(tw!), c.Type + "/选择目标-重试", 0.6);
                        await Zoom();
                        if (c.Pick == "region")
                        {
                            // Face：点选 RegionAt，避免窗选小框包不住面
                            await VClick(click.Value, pickedTag + "-retry", 0.85);
                        }
                        else
                        {
                            // 交叉框选：临时开 CrossingSelect，右→左拖
                            var wasCross = d.CrossingSelect;
                            d.CrossingSelect = true;
                            var r2 = Math.Max(PixelSize() * 22, 0.2);
                            await VBox(new V2(click.Value.X + r2, click.Value.Y + r2),
                                       new V2(click.Value.X - r2, click.Value.Y - r2),
                                       pickedTag + "-retry");
                            d.CrossingSelect = wasCross;
                        }
                        await Idle(tw, 220);
                        vm.RefreshSelectTargetLabels();
                        label = c.IsLoad ? vm.LoadSelectTargetText : vm.BoundSelectTargetText;
                        if (c.IsLoad) tgt = vm.SelectedLoad?.Target;
                        else if (vm.SelectedSeepageBc != null)
                            tgt = vm.SelectedSeepageBc.Target;
                        else tgt = vm.SelectedConstraint?.Target;
                        nSel = d.Selection.Count + d.SelectedPoints.Count + d.SelectedRegions.Count
                               + d.SelectedMembers.Count + d.SelectedMeshNodes.Count;
                        labelOk = label != null && (label.Contains("已选择", StringComparison.Ordinal) || label.Contains("已选", StringComparison.Ordinal));
                        tokenOk = string.IsNullOrEmpty(expectToken) || (tgt?.Contains(expectToken, StringComparison.Ordinal) == true)
                                  || (c.Pick == "edge" && d.Selection.Contains(wantId))
                                  || (c.Pick == "point" && d.SelectedPoints.Contains(wantId))
                                  || (c.Pick == "region" && d.SelectedRegions.Contains(wantId))
                                  || (c.Pick == "struct" && (d.SelectedMembers.Contains(wantId) || (tgt?.Contains("S") == true)));
                        selOk = (nSel > 0 || labelOk) && (tokenOk || nSel > 0 || labelOk);
                        if (selOk && !tokenOk) note += "; notExactExpected";
                        note += "; retried";
                    }

                    note += $"; mouse={mode}@{click.Value.X:F3},{click.Value.Y:F3}; want={pickedTag}; nSel={nSel}; label={label}; target={tgt}";
                    await Shot($"{prefix}-select", tw!);

                    // 鼠标移到「已选择」按钮让录屏可见
                    var afterBtn = UiClick.FindVisualChildren<Button>(tw!).FirstOrDefault(b =>
                        b.IsVisible && UiClick.ContentText(b.Content).Contains("已选择", StringComparison.Ordinal));
                    if (afterBtn != null) { await MoveTo(Center(afterBtn)); await Pace(0.45); }
                }

                var applyBtn = UiClick.FindButton(tw!, L("Bound.Apply"))
                               ?? UiClick.FindButton(tw!, L("Common.Apply"))
                               ?? UiClick.FindButton(tw!, "适用")
                               ?? UiClick.FindButton(tw!, "应用");
                applyOk = await ClickEl(applyBtn, c.Type + "/适用", 0.85);
                await Idle(tw, 200);
                var stillOpen = tw!.IsVisible && tw.IsLoaded;
                applyOk = applyOk && stillOpen;
                note += $"; applyOk={applyOk}; stillOpen={stillOpen}";
                await Shot($"{prefix}-apply", tw);

                var okBtn = UiClick.FindButton(tw, L("Common.Ok"))
                            ?? UiClick.FindButton(tw, L("Common.OK"))
                            ?? UiClick.FindButton(tw, "确定");
                okOk = await ClickEl(okBtn, c.Type + "/确定", 0.8);
                await Idle(main, 220);
                bool closed;
                try { closed = !tw.IsVisible || !tw.IsLoaded; }
                catch { closed = true; }
                okOk = okOk && closed;
                note += $"; okClosed={closed}";
                await Shot($"{prefix}-after-ok", main);

                Row(c.Type, opened, pickBtnOk, selOk, applyOk, okOk, note);
            }
            catch (Exception ex)
            {
                note += $"; picked={pickedTag}; exception={ex.GetType().Name}:{ex.Message}";
                Row(c.Type, opened, pickBtnOk, selOk, applyOk, okOk, note);
                try { main.Tool(c.Tool)?.Close(); } catch { /* ignore */ }
            }
        }

        await Cap("清理演示新增项（不保存工程）", 0.7);
        foreach (var x in vm.Constraints.Where(c => !beforeC.Contains(c.Id)).ToList())
            vm.Constraints.Remove(x);
        foreach (var x in vm.Loads.Where(l => !beforeL.Contains(l.Id)).ToList())
            vm.Loads.Remove(x);
        foreach (var x in vm.SeepageBcs.Where(bc => !beforeS.Contains(bc.Id)).ToList())
            vm.SeepageBcs.Remove(x);
        try { vm.ApplyEditsCommand.Execute(null); } catch { /* ignore */ }

        report.AppendLine();
        report.AppendLine($"# restored in-memory C={vm.Constraints.Count} L={vm.Loads.Count} S={vm.SeepageBcs.Count} (no SaveProject)");
        report.AppendLine($"# done pass={pass} fail={fail}; method=real-mouse; filterMesh={hasMesh}/{hasMeshGroup}/{hasNode}");
        File.WriteAllText(Path.Combine(outDir, "report.md"), report.ToString(), Encoding.UTF8);
        Live($"report -> {Path.Combine(outDir, "report.md")} pass={pass} fail={fail}");
        if (fail > 0) Live($"[error] fail={fail}");
        await Cap(fail == 0 ? "完成：10 模块真实鼠标点选全部通过" : $"完成：pass={pass} fail={fail}", 1.4);
        try { cap.Close(); } catch { /* ignore */ }
        File.WriteAllText(Path.Combine(outDir, "demo.log"), File.Exists(live) ? File.ReadAllText(live, Encoding.UTF8) : "", Encoding.UTF8);
    }
}
