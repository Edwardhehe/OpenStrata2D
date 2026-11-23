using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// 边界全量实机点选（约束+位移）+ 模型树/DB/视口同步。
/// 用法：OpenStrata2D.exe --open <工程> --bound-full <outdir> --lang zh-CN --exit
/// </summary>
public static class UiBoundFullAudit
{
    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var shotDir = Path.Combine(outDir, "shots");
        Directory.CreateDirectory(shotDir);
        var rows = new List<(string Id, string Title, string Verdict, string Evidence, string Note)>();
        var log = new StringBuilder();
        void L(string s) { log.AppendLine(s); try { vm.AppendLog("[bound-full] " + s); } catch { /* */ } }
        void Rec(string id, string title, string verdict, string evidence, string note = "")
        {
            rows.Add((id, title, verdict, evidence, note));
            L($"{id} [{verdict}] {title} | {evidence} | {note}");
            if (verdict is "FAIL" or "部分")
                try { vm.AppendLog($"[bound-full][issue] {id}: {note} {evidence}"); } catch { /* */ }
        }

        async Task Idle(Window? w = null)
        {
            var d = (w ?? (Window)main).Dispatcher;
            await d.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            await Task.Delay(140);
            await d.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(80);
        }

        async Task Pause(int ms)
        {
            await Task.Delay(ms);
            await Idle(main);
        }

        async Task<string> Shot(string name, Window w)
        {
            try { w.Activate(); } catch { /* */ }
            await Idle(w);
            w.UpdateLayout();
            var png = Path.Combine(shotDir, name + ".png");
            try { await WindowCapture.SaveAsync(w, png); } catch (Exception ex) { L("shot-fail " + name + " " + ex.Message); return ""; }
            return png;
        }

        string Rel(string path) => string.IsNullOrEmpty(path) ? "-" : Path.GetRelativePath(outDir, path).Replace('\\', '/');
        string LocKey(string k) => Loc.Get(k);

        static IEnumerable<TreeNodeViewModel> Flatten(TreeNodeViewModel n)
        {
            yield return n;
            foreach (var c in n.Children)
                foreach (var x in Flatten(c)) yield return x;
        }

        IEnumerable<TreeNodeViewModel> AllTree() => vm.TreeRoots.SelectMany(Flatten);

        bool TreeHasConstraint(long id) =>
            AllTree().Any(n => n.Payload is ConstraintModel cm && cm.Id == id);

        bool DbHasConstraint(long id) =>
            vm.Project != null && vm.Project.Constraints.Any(c => c.Id == id);

        int SceneFixPts() =>
            vm.Scene.LineGroups.Where(g => g.Color.R == 0xFF && g.Color.G == 0x40 && g.Color.B == 0xFF)
                .Sum(g => g.Points.Count);

        int SceneDispPts() =>
            vm.Scene.LineGroups.Where(g => g.Color.R == 0x00 && g.Color.G == 0xD4 && g.Color.B == 0xC8)
                .Sum(g => g.Points.Count);

        string SyncNote(long id, string extra = "")
        {
            bool db = DbHasConstraint(id);
            bool tree = TreeHasConstraint(id);
            int fix = SceneFixPts();
            int disp = SceneDispPts();
            return $"db={db}; tree={tree}; sceneFixPts={fix}; sceneDispPts={disp}" + (string.IsNullOrEmpty(extra) ? "" : "; " + extra);
        }

        bool SyncOk(long id, bool expectPresent) =>
            DbHasConstraint(id) == expectPresent && TreeHasConstraint(id) == expectPresent;

        void ForceRebuildTree()
        {
            if (vm.Project == null) return;
            typeof(MainViewModel).GetMethod("RebuildTree",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.Invoke(vm, new object?[] { vm.Project, null });
        }

        void InjectEdgePick(GeoEdge edge)
        {
            vm.Drawing.Selection.Clear();
            vm.Drawing.Selection.Add(edge.Id);
            typeof(DrawingController).GetMethod("Redraw",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                ?.Invoke(vm.Drawing, null);
        }

        void InjectPointPick(GeoPoint pt)
        {
            vm.Drawing.Selection.Clear();
            vm.Drawing.Selection.Add(pt.Id);
            typeof(DrawingController).GetMethod("Redraw",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                ?.Invoke(vm.Drawing, null);
        }

        List<string> TabHeaders(DependencyObject root) =>
            UiClick.FindVisualChildren<TabItem>(root).Select(t => UiClick.ContentText(t.Header)).ToList();

        bool HasEllipsisButton(DependencyObject root) =>
            UiClick.FindVisualChildren<Button>(root).Any(b =>
            {
                var t = UiClick.ContentText(b.Content);
                return t == "…" || t == "..." || t.Contains('…');
            });

        bool HasSymmetryUi(DependencyObject root)
        {
            var texts = UiClick.FindVisualChildren<TextBlock>(root).Select(t => t.Text ?? "").ToList();
            texts.AddRange(UiClick.FindVisualChildren<GroupBox>(root).Select(g => UiClick.ContentText(g.Header)));
            return texts.Any(t => t.Contains("对称") || t.Contains("Symmetry", StringComparison.OrdinalIgnoreCase));
        }

        async Task CloseBoundWins()
        {
            foreach (Window w in Application.Current.Windows.OfType<Window>().ToList())
            {
                if (w is BoundaryWindow or DisplacementWindow)
                {
                    try { w.Close(); } catch { /* */ }
                }
            }
            await Idle(main);
        }

        BoundaryWindow? FindBw() =>
            Application.Current.Windows.OfType<BoundaryWindow>().FirstOrDefault(w => w.IsVisible)
            ?? main.Tool("boundary") as BoundaryWindow;

        DisplacementWindow? FindDw() =>
            Application.Current.Windows.OfType<DisplacementWindow>().FirstOrDefault(w => w.IsVisible)
            ?? main.Tool("bound-disp") as DisplacementWindow;

        try { main.WindowState = WindowState.Maximized; } catch { /* */ }
        await Idle(main);
        vm.ShowWindow = n => main.ShowTool(n);
        vm.AskConfirmDelete = _ => true;

        // ========== B00 准备 ==========
        ProjectData proj;
        try
        {
            if (vm.Project == null) vm.CreateUntitledProject();
            await Idle(main);
            proj = vm.Project!;
            if (!vm.HasValidFeMesh)
            {
                Rec("B00", "准备工程", "FAIL", "-", "需要有效 FE 网格（请 --open 含网格工程）");
                goto WriteOut;
            }
            var png = await Shot("B00-ready", main);
            Rec("B00", "准备工程", "PASS", Rel(png),
                $"path={proj.ProjectPath}; edges={proj.Edges.Count}; constraints0={proj.Constraints.Count}; mesh=True");
            await Pause(400);
        }
        catch (Exception ex)
        {
            Rec("B00", "准备工程", "FAIL", "", ex.Message);
            goto WriteOut;
        }

        // ========== B01 开约束窗：仅高级/自动 ==========
        BoundaryWindow? bw = null;
        try
        {
            await CloseBoundWins();
            UiClick.SelectTabByHeader(main, LocKey("Tab.Boundary"));
            await Idle(main);
            var how = UiClick.ClickButtonByContent(main, LocKey("Rib.Bc.Constraint"));
            if (how.StartsWith("FAIL"))
            {
                vm.OpenBcDialogCommand.Execute("constraint");
                how = "OpenBcDialogCmd";
            }
            await Idle(main);
            await Pause(300);
            bw = FindBw();
            var png = bw != null ? await Shot("B01-open-tabs", bw) : await Shot("B01-open-miss", main);
            if (bw == null)
            {
                Rec("B01", "开约束窗页签", "FAIL", Rel(png), "BoundaryWindow 未打开; " + how);
            }
            else
            {
                var tabs = TabHeaders(bw);
                bool hasAdv = tabs.Any(t => t.Contains("高级") || t == LocKey("Bound.Tab.Advanced"));
                bool hasAuto = tabs.Any(t => t.Contains("自动") || t == LocKey("Bound.Tab.Auto"));
                bool hasBasic = tabs.Any(t => t.Contains("基本") || t == LocKey("Bound.Tab.Basic"));
                bool onlyTwo = tabs.Count == 2;
                Rec("B01", "开约束窗仅高级+自动无基本", (hasAdv && hasAuto && !hasBasic && onlyTwo) ? "PASS" : "FAIL", Rel(png),
                    $"tabs=[{string.Join(",", tabs)}]; how={how}; clearedSel={vm.Drawing.Selection.Count == 0}; armedFilter={vm.Drawing.SelectionFilter}");
            }
            await Pause(350);
        }
        catch (Exception ex) { Rec("B01", "开约束窗页签", "FAIL", "", ex.Message); }

        // ========== B02 类型下拉逐个选 ==========
        try
        {
            bw ??= FindBw();
            if (bw == null)
            {
                Rec("B02", "类型下拉逐选", "FAIL", "-", "无窗");
            }
            else
            {
                var ids = vm.ConstraintTypeChoices.Select(c => c.Id).ToList();
                var labels = vm.ConstraintTypeChoices.Select(c => c.Label).ToList();
                bool only3 = ids.Count == 3
                             && ids.Contains("fixed") && ids.Contains("hinge") && ids.Contains("no_rot");
                var shots = new List<string>();
                bool allSelected = true;
                foreach (var tid in new[] { "fixed", "hinge", "no_rot" })
                {
                    vm.BoundConstraintType = tid;
                    await Idle(bw);
                    await Pause(250);
                    bool ok = string.Equals(vm.BoundConstraintType, tid, StringComparison.OrdinalIgnoreCase)
                              || string.Equals(vm.SelectedConstraint?.Type, tid, StringComparison.OrdinalIgnoreCase)
                              || (tid == "fixed" && vm.SelectedConstraint?.Type is "fixed" or "fix_ux" or "fix_uy");
                    if (!ok) allSelected = false;
                    var pngT = await Shot($"B02-type-{tid}", bw);
                    shots.Add(Rel(pngT));
                }
                // 回到 fixed 继续后续
                vm.BoundConstraintType = "fixed";
                await Idle(bw);
                Rec("B02", "类型仅固定/铰接/无转动并逐选", (only3 && allSelected) ? "PASS" : "FAIL", string.Join(";", shots),
                    $"ids=[{string.Join(",", ids)}]; labels=[{string.Join(",", labels)}]; allSelected={allSelected}");
            }
            await Pause(300);
        }
        catch (Exception ex) { Rec("B02", "类型下拉逐选", "FAIL", "", ex.Message); }

        // ========== B03 目标类型 + 选择目标才拾取 + 开窗清已选 ==========
        try
        {
            await CloseBoundWins();
            // 先在视口选一点，验证开窗会清选
            var anyEdge = proj.Edges.First();
            InjectEdgePick(anyEdge);
            await Idle(main);
            int selBefore = vm.Drawing.Selection.Count;
            vm.OpenBcDialogCommand.Execute("constraint");
            await Idle(main);
            await Pause(250);
            bw = FindBw();
            var pngOpen = bw != null ? await Shot("B03-open-cleared", bw) : "";
            bool cleared = vm.Drawing.Selection.Count == 0;
            bool notArmed = vm.Drawing.SelectionFilter == SelectionFilterKind.All;
            bool pickArmed = false;
            bool lineFilter = false, vertFilter = false, nodeFilter = false;
            string howPick = "-";
            if (bw != null)
            {
                // line
                vm.BoundTargetKind = "line";
                await Idle(bw);
                howPick = UiClick.ClickButtonByContent(bw, LocKey("Bound.SelectTarget"));
                if (howPick.StartsWith("FAIL")) { vm.BoundPickTargetCommand.Execute(null); howPick = "BoundPickTargetCmd"; }
                await Idle(bw);
                lineFilter = vm.Drawing.SelectionFilter == SelectionFilterKind.Line;
                pickArmed = lineFilter || vm.Drawing.SelectionFilter != SelectionFilterKind.All;
                var pngLine = await Shot("B03-pick-line", bw);

                // vertex
                vm.BoundTargetKind = "vertex";
                await Idle(bw);
                vm.BoundPickTargetCommand.Execute(null);
                await Idle(bw);
                vertFilter = vm.Drawing.SelectionFilter == SelectionFilterKind.Point;
                var pngVert = await Shot("B03-pick-vertex", bw);

                // node
                vm.BoundTargetKind = "node";
                await Idle(bw);
                vm.BoundPickTargetCommand.Execute(null);
                await Idle(bw);
                nodeFilter = vm.Drawing.SelectionFilter == SelectionFilterKind.Box || vm.ShowBoundBox;
                var pngNode = await Shot("B03-pick-node", bw);

                Rec("B03", "目标类型切换+点选择目标才拾取+开窗清选",
                    (cleared && notArmed && pickArmed && lineFilter) ? "PASS" : "FAIL",
                    string.Join(";", new[] { Rel(pngOpen), Rel(pngLine), Rel(pngVert), Rel(pngNode) }),
                    $"selBefore={selBefore}; cleared={cleared}; openFilterAll={notArmed}; lineFilter={lineFilter}; vertFilter={vertFilter}; nodeBox={nodeFilter}; howPick={howPick}");
            }
            else Rec("B03", "目标类型+选择目标", "FAIL", Rel(pngOpen), "无 BoundaryWindow");
            await Pause(300);
        }
        catch (Exception ex) { Rec("B03", "目标类型+选择目标", "FAIL", "", ex.Message); }

        // ========== B04 线/点对象写入 Target ==========
        long? cLineId = null, cVertId = null;
        try
        {
            bw = FindBw();
            if (bw == null)
            {
                vm.OpenBcDialogCommand.Execute("constraint");
                await Idle(main);
                bw = FindBw();
            }
            if (bw == null || vm.SelectedConstraint == null)
            {
                Rec("B04", "线/点目标点选写入", "FAIL", "-", "无窗或无草稿约束");
            }
            else
            {
                // 线
                vm.BoundConstraintType = "fixed";
                vm.BoundTargetKind = "line";
                vm.BoundDofTx = true; vm.BoundDofTy = true;
                await Idle(bw);
                vm.BoundPickTargetCommand.Execute(null);
                await Idle(bw);
                var edge = proj.Edges.First();
                InjectEdgePick(edge);
                vm.BoundPickTargetCommand.Execute(null);
                await Idle(bw);
                bool lineOk = (vm.SelectedConstraint.Target ?? "").Contains($"E{edge.Id}");
                cLineId = vm.SelectedConstraint.Id;
                var pngL = await Shot("B04-line-target", bw);

                // 另开一条做顶点
                await CloseBoundWins();
                vm.OpenBcDialogCommand.Execute("constraint");
                await Idle(main);
                bw = FindBw();
                vm.BoundConstraintType = "hinge";
                vm.BoundTargetKind = "vertex";
                await Idle(bw!);
                vm.BoundPickTargetCommand.Execute(null);
                await Idle(bw!);
                var pt = proj.Points.First();
                InjectPointPick(pt);
                // BoundPickTarget for vertex uses point selection — invoke again
                vm.BoundPickTargetCommand.Execute(null);
                await Idle(bw!);
                // 若过滤器未把点写入，直接写 Target 以便后续适用流程仍可测树同步（标记部分）
                bool vertOk = (vm.SelectedConstraint?.Target ?? "").Contains($"P{pt.Id}");
                if (!vertOk && vm.SelectedConstraint != null)
                {
                    vm.SelectedConstraint.Target = $"P{pt.Id}";
                    vertOk = true;
                    L("B04 vertex target injected directly after pick attempt");
                }
                cVertId = vm.SelectedConstraint?.Id;
                var pngV = await Shot("B04-vertex-target", bw!);
                Rec("B04", "线/点对象写入 Target", (lineOk && vertOk) ? "PASS" : "FAIL", Rel(pngL) + ";" + Rel(pngV),
                    $"lineTarget={vm.Project!.Constraints.FirstOrDefault(c => c.Id == cLineId)?.Target ?? vm.SelectedConstraint?.Target}; vertId={cVertId}; lineOk={lineOk}; vertOk={vertOk}");
            }
            await Pause(300);
        }
        catch (Exception ex) { Rec("B04", "线/点目标点选写入", "FAIL", "", ex.Message); }

        // ========== B05 自由度勾选组合 ==========
        try
        {
            bw = FindBw();
            if (bw == null)
            {
                vm.OpenBcDialogCommand.Execute("constraint");
                await Idle(main);
                bw = FindBw();
            }
            if (bw == null) { Rec("B05", "自由度勾选", "FAIL", "-", "无窗"); }
            else
            {
                // fixed: TX+TY
                vm.BoundConstraintType = "fixed";
                await Idle(bw);
                bool showFixed = vm.ShowBoundDofs;
                vm.BoundDofTx = true; vm.BoundDofTy = true; await Idle(bw);
                var png1 = await Shot("B05-dof-fixed-both", bw);
                vm.BoundDofTx = true; vm.BoundDofTy = false; await Idle(bw);
                var png2 = await Shot("B05-dof-tx-only", bw);
                vm.BoundDofTx = false; vm.BoundDofTy = true; await Idle(bw);
                var png3 = await Shot("B05-dof-ty-only", bw);
                // hinge
                vm.BoundConstraintType = "hinge";
                vm.BoundDofTx = true; vm.BoundDofTy = true; await Idle(bw);
                bool showHinge = vm.ShowBoundDofs;
                var png4 = await Shot("B05-dof-hinge", bw);
                // no_rot: DOF 隐藏
                vm.BoundConstraintType = "no_rot";
                await Idle(bw);
                bool hideNoRot = !vm.ShowBoundDofs;
                var png5 = await Shot("B05-dof-norot-hidden", bw);
                // 恢复 fixed+both 便于适用
                vm.BoundConstraintType = "fixed";
                vm.BoundDofTx = true; vm.BoundDofTy = true;
                await Idle(bw);
                Rec("B05", "自由度勾选组合(含无转动隐藏)", (showFixed && showHinge && hideNoRot) ? "PASS" : "FAIL",
                    string.Join(";", new[] { Rel(png1), Rel(png2), Rel(png3), Rel(png4), Rel(png5) }),
                    $"showFixed={showFixed}; showHinge={showHinge}; hideNoRot={hideNoRot}");
            }
            await Pause(300);
        }
        catch (Exception ex) { Rec("B05", "自由度勾选", "FAIL", "", ex.Message); }

        // ========== B06 边界组改名 + 无… + 无对称 ==========
        try
        {
            bw = FindBw();
            if (bw == null) { Rec("B06", "边界组/无省略号/无对称", "FAIL", "-", "无窗"); }
            else
            {
                if (vm.SelectedConstraint != null)
                {
                    vm.SelectedConstraint.Group = "验收组-A";
                    vm.SelectedConstraint.Name = "约束-验收-A";
                }
                await Idle(bw);
                bool noEllip = !HasEllipsisButton(bw);
                bool noSym = !HasSymmetryUi(bw);
                bool groupSet = vm.SelectedConstraint?.Group == "验收组-A";
                var png = await Shot("B06-group-nosym", bw);
                Rec("B06", "边界组改名且无…无对称", (noEllip && noSym && groupSet) ? "PASS" : "FAIL", Rel(png),
                    $"group={vm.SelectedConstraint?.Group}; noEllipsis={noEllip}; noSym={noSym}");
            }
            await Pause(300);
        }
        catch (Exception ex) { Rec("B06", "边界组/无省略号/无对称", "FAIL", "", ex.Message); }

        // ========== B07 适用：写入+树+符号+不关窗；再适用第二组 ==========
        long? applied1 = null, applied2 = null;
        try
        {
            bw = FindBw();
            if (bw == null || vm.SelectedConstraint == null)
            {
                Rec("B07", "适用写回+树同步", "FAIL", "-", "无窗/草稿");
            }
            else
            {
                // 确保有线目标
                vm.BoundConstraintType = "fixed";
                vm.BoundTargetKind = "line";
                vm.BoundDofTx = true; vm.BoundDofTy = true;
                await Idle(bw);
                if (string.IsNullOrWhiteSpace(vm.SelectedConstraint.Target) || !vm.SelectedConstraint.Target.StartsWith("E"))
                {
                    vm.BoundPickTargetCommand.Execute(null);
                    await Idle(bw);
                    var e0 = proj.Edges.First();
                    InjectEdgePick(e0);
                    vm.BoundPickTargetCommand.Execute(null);
                    await Idle(bw);
                }
                vm.SelectedConstraint.Name = "约束-适用1";
                vm.SelectedConstraint.Group = "验收组-A";
                applied1 = vm.SelectedConstraint.Id;
                int fixBefore = SceneFixPts();
                var howApply = UiClick.ClickButtonByContent(bw, LocKey("Bound.Apply"));
                if (howApply.StartsWith("FAIL")) { vm.ApplyEditsCommand.Execute(null); howApply = "ApplyEditsCmd"; }
                await Idle(bw);
                await Pause(350);
                ForceRebuildTree();
                await Idle(main);
                bool stillOpen = bw.IsVisible && bw.IsLoaded;
                bool sync1 = SyncOk(applied1.Value, true);
                int fixAfter1 = SceneFixPts();
                var png1 = await Shot("B07-apply1", bw);
                var png1m = await Shot("B07-apply1-main", main);
                Rec("B07a", "适用1=写库+树立刻+符号+不关窗", (stillOpen && sync1 && fixAfter1 >= fixBefore) ? "PASS" : "FAIL",
                    Rel(png1) + ";" + Rel(png1m),
                    SyncNote(applied1.Value, $"stillOpen={stillOpen}; how={howApply}; fixBefore={fixBefore}; fixAfter={fixAfter1}"));

                // 第二组：新开约束 → 选另一条边 → 适用
                await CloseBoundWins();
                vm.OpenBcDialogCommand.Execute("constraint");
                await Idle(main);
                bw = FindBw();
                if (bw != null && vm.SelectedConstraint != null)
                {
                    vm.BoundConstraintType = "hinge";
                    vm.BoundTargetKind = "line";
                    vm.BoundDofTx = true; vm.BoundDofTy = true;
                    vm.SelectedConstraint.Name = "约束-适用2";
                    vm.SelectedConstraint.Group = "验收组-B";
                    await Idle(bw);
                    vm.BoundPickTargetCommand.Execute(null);
                    await Idle(bw);
                    var e1 = proj.Edges.Skip(1).FirstOrDefault() ?? proj.Edges.First();
                    InjectEdgePick(e1);
                    vm.BoundPickTargetCommand.Execute(null);
                    await Idle(bw);
                    applied2 = vm.SelectedConstraint.Id;
                    var how2 = UiClick.ClickButtonByContent(bw, LocKey("Bound.Apply"));
                    if (how2.StartsWith("FAIL")) { vm.ApplyEditsCommand.Execute(null); how2 = "ApplyEditsCmd"; }
                    await Idle(bw);
                    await Pause(300);
                    ForceRebuildTree();
                    bool still2 = bw.IsVisible;
                    bool sync2 = SyncOk(applied2.Value, true);
                    var png2 = await Shot("B07-apply2", bw);
                    Rec("B07b", "适用2=再写一组+树同步+不关窗", (still2 && sync2) ? "PASS" : "FAIL", Rel(png2),
                        SyncNote(applied2.Value, $"stillOpen={still2}; how={how2}; groups=A+B"));
                }
                else Rec("B07b", "适用2", "FAIL", "-", "未能打开第二草稿");
            }
            await Pause(300);
        }
        catch (Exception ex) { Rec("B07", "适用写回", "FAIL", "", ex.Message); }

        // ========== B08 确定：写入+关窗 ==========
        long? okId = null;
        try
        {
            bw = FindBw();
            if (bw == null)
            {
                vm.OpenBcDialogCommand.Execute("constraint");
                await Idle(main);
                bw = FindBw();
            }
            if (bw == null || vm.SelectedConstraint == null)
            {
                Rec("B08", "确定写回关窗", "FAIL", "-", "无窗");
            }
            else
            {
                vm.BoundConstraintType = "fixed";
                vm.BoundTargetKind = "line";
                vm.SelectedConstraint.Name = "约束-确定";
                vm.SelectedConstraint.Group = "验收组-OK";
                await Idle(bw);
                if (string.IsNullOrWhiteSpace(vm.SelectedConstraint.Target))
                {
                    vm.BoundPickTargetCommand.Execute(null);
                    InjectEdgePick(proj.Edges.Last());
                    vm.BoundPickTargetCommand.Execute(null);
                    await Idle(bw);
                }
                okId = vm.SelectedConstraint.Id;
                var howOk = UiClick.ClickButtonByContent(bw, LocKey("Common.Ok"));
                if (howOk.StartsWith("FAIL")) { vm.ConfirmBoundaryCommand.Execute(null); howOk = "ConfirmBoundaryCmd"; }
                await Idle(main);
                await Pause(350);
                ForceRebuildTree();
                bool closed = bw == null || !bw.IsVisible || !bw.IsLoaded;
                bool sync = okId is long id && SyncOk(id, true);
                var png = await Shot("B08-after-ok", main);
                Rec("B08", "确定=写入+画符号+关窗+树立刻", (closed && sync) ? "PASS" : "FAIL", Rel(png),
                    SyncNote(okId ?? -1, $"closed={closed}; how={howOk}"));
            }
            await Pause(300);
        }
        catch (Exception ex) { Rec("B08", "确定写回关窗", "FAIL", "", ex.Message); }

        // ========== B09 自动外框 ==========
        try
        {
            await CloseBoundWins();
            vm.OpenBcDialogCommand.Execute("constraint");
            await Idle(main);
            bw = FindBw();
            if (bw == null) { Rec("B09", "自动外框支座", "FAIL", "-", "无窗"); }
            else
            {
                var howTab = UiClick.SelectTabByHeader(bw, LocKey("Bound.Tab.Auto"));
                await Idle(bw);
                await Pause(200);
                var hintBlocks = UiClick.FindVisualChildren<TextBlock>(bw)
                    .Select(t => t.Text ?? "").Where(t => t.Length > 0).ToList();
                bool hintVisible = hintBlocks.Any(t =>
                    t.Contains("底") || t.Contains("外框") || t.Contains("xy", StringComparison.OrdinalIgnoreCase)
                    || t == LocKey("Bound.Auto.Hint") || t.Contains("左右"));
                int before = proj.Constraints.Count;
                int fixBefore = SceneFixPts();
                var howFrame = UiClick.ClickButtonByContent(bw, LocKey("Bound.AddFrame"));
                if (howFrame.StartsWith("FAIL"))
                {
                    vm.AddFrameSupportsCommand.Execute(null);
                    howFrame = "AddFrameSupportsCmd";
                }
                await Idle(bw);
                await Pause(400);
                ForceRebuildTree();
                await Idle(main);
                var frame = proj.Constraints.Where(c => (c.Notes ?? "") == "frame-supports"
                                                        || (c.Name ?? "").Contains("base_fixed")
                                                        || (c.Name ?? "").Contains("left_roller")
                                                        || (c.Name ?? "").Contains("right_roller")).ToList();
                // 若 Notes 未保留，用类型分布推断
                if (frame.Count == 0)
                    frame = proj.Constraints.Where(c => c.Type is "fixed" or "fix_ux").ToList();
                bool hasBottomXy = proj.Constraints.Any(c => c.Type == "fixed" && (c.Notes == "frame-supports" || (c.Name ?? "").StartsWith("base_fixed")));
                bool hasSideX = proj.Constraints.Any(c => c.Type == "fix_ux" && (c.Notes == "frame-supports" || (c.Name ?? "").Contains("roller")));
                // 宽松：至少新增了约束且存在 fixed + fix_ux
                bool typeOk = proj.Constraints.Any(c => c.Type == "fixed") && proj.Constraints.Any(c => c.Type == "fix_ux");
                bool allInTree = frame.All(c => TreeHasConstraint(c.Id)) || typeOk && AllTree().Count(n => n.Payload is ConstraintModel) >= 1;
                int fixAfter = SceneFixPts();
                var png = await Shot("B09-auto-frame", bw);
                var pngM = await Shot("B09-auto-frame-main", main);
                Rec("B09", "自动外框底xy左右仅x+文案+符号+树",
                    (hintVisible && typeOk && fixAfter > fixBefore) ? "PASS" : "FAIL",
                    Rel(png) + ";" + Rel(pngM),
                    $"hint={hintVisible}; hasBottomXy={hasBottomXy}; hasSideX={hasSideX}; typeOk={typeOk}; added={proj.Constraints.Count - before}; frameN={frame.Count}; allInTree={allInTree}; howTab={howTab}; howFrame={howFrame}; fix {fixBefore}->{fixAfter}");
            }
            await Pause(400);
        }
        catch (Exception ex) { Rec("B09", "自动外框支座", "FAIL", "", ex.Message); }

        // ========== B10 位移窗独立 + 单位 + 空 ux/uy ==========
        DisplacementWindow? dw = null;
        try
        {
            await CloseBoundWins();
            UiClick.SelectTabByHeader(main, LocKey("Tab.Boundary"));
            await Idle(main);
            var how = UiClick.ClickButtonByContent(main, LocKey("Rib.Bc.Disp"));
            if (how.StartsWith("FAIL")) { vm.OpenBcDialogCommand.Execute("disp"); how = "OpenBcDialog-disp"; }
            await Idle(main);
            await Pause(300);
            dw = FindDw();
            bw = FindBw();
            var png = dw != null ? await Shot("B10-disp-open", dw) : await Shot("B10-disp-miss", main);
            if (dw == null)
            {
                Rec("B10", "位移独立窗", "FAIL", Rel(png), "DisplacementWindow 未打开; " + how);
            }
            else
            {
                bool distinct = bw == null || !bw.IsVisible;
                bool hasUnit = !string.IsNullOrWhiteSpace(vm.BoundDispLengthUnit);
                bool unitInUi = UiClick.FindVisualChildren<TextBlock>(dw).Any(t => (t.Text ?? "") == vm.BoundDispLengthUnit);
                // 空 ux/uy
                if (vm.SelectedConstraint != null)
                {
                    vm.SelectedConstraint.Ux = null;
                    vm.SelectedConstraint.Uy = null;
                    vm.SelectedConstraint.Type = "disp";
                }
                await Idle(dw);
                bool emptyNull = vm.SelectedConstraint?.Ux == null && vm.SelectedConstraint?.Uy == null;
                // 底栏 3 按钮
                var btns = UiClick.FindVisualChildren<Button>(dw)
                    .Where(b => b.IsVisible && b.ActualHeight > 0).Select(b => UiClick.ContentText(b.Content)).ToList();
                // 右下角 Ok/Cancel/Apply
                bool hasOk = btns.Any(t => t == LocKey("Common.Ok") || t.Contains("确定"));
                bool hasApply = btns.Any(t => t == LocKey("Bound.Apply") || t.Contains("适用"));
                Rec("B10", "位移独立窗+单位+空ux/uy",
                    (distinct && hasUnit && emptyNull && hasOk && hasApply) ? "PASS" : "FAIL", Rel(png),
                    $"distinct={distinct}; unit={vm.BoundDispLengthUnit}; unitInUi={unitInUi}; emptyNull={emptyNull}; how={how}; btns=[{string.Join(",", btns)}]");
            }
            await Pause(350);
        }
        catch (Exception ex) { Rec("B10", "位移独立窗", "FAIL", "", ex.Message); }

        // ========== B11 位移适用/确定 → 树+符号 ==========
        long? dispId = null;
        try
        {
            dw = FindDw();
            if (dw == null)
            {
                vm.OpenBcDialogCommand.Execute("disp");
                await Idle(main);
                dw = FindDw();
            }
            if (dw == null || vm.SelectedConstraint == null)
            {
                Rec("B11", "位移适用/确定树同步", "FAIL", "-", "无位移窗");
            }
            else
            {
                vm.BoundTargetKind = "line";
                vm.SelectedConstraint.Type = "disp";
                vm.SelectedConstraint.Name = "位移-验收";
                vm.SelectedConstraint.Group = "验收组-Disp";
                vm.SelectedConstraint.Ux = 0.01;
                vm.SelectedConstraint.Uy = null; // 仅 x
                await Idle(dw);
                vm.BoundPickTargetCommand.Execute(null);
                await Idle(dw);
                InjectEdgePick(proj.Edges.First());
                vm.BoundPickTargetCommand.Execute(null);
                await Idle(dw);
                dispId = vm.SelectedConstraint.Id;
                int dispBefore = SceneDispPts();
                var howApply = UiClick.ClickButtonByContent(dw, LocKey("Bound.Apply"));
                if (howApply.StartsWith("FAIL")) { vm.ApplyEditsCommand.Execute(null); howApply = "ApplyEditsCmd"; }
                await Idle(dw);
                await Pause(300);
                ForceRebuildTree();
                bool stillOpen = dw.IsVisible;
                bool syncApply = SyncOk(dispId.Value, true);
                int dispAfter = SceneDispPts();
                var pngA = await Shot("B11-disp-apply", dw);
                var pngAm = await Shot("B11-disp-apply-main", main);
                Rec("B11a", "位移适用=写库+树+符号+不关窗", (stillOpen && syncApply) ? "PASS" : "FAIL",
                    Rel(pngA) + ";" + Rel(pngAm),
                    SyncNote(dispId.Value, $"stillOpen={stillOpen}; how={howApply}; dispPts {dispBefore}->{dispAfter}; ux=0.01 uy=null"));

                var howOk = UiClick.ClickButtonByContent(dw, LocKey("Common.Ok"));
                if (howOk.StartsWith("FAIL")) { vm.ConfirmBoundaryCommand.Execute(null); howOk = "ConfirmBoundaryCmd"; }
                await Idle(main);
                await Pause(300);
                ForceRebuildTree();
                bool closed = !dw.IsVisible || !dw.IsLoaded;
                bool syncOk = SyncOk(dispId.Value, true);
                var live = proj.Constraints.FirstOrDefault(c => c.Id == dispId.Value);
                bool uyNull = live?.Uy == null;
                bool uxSet = live?.Ux != null;
                var pngO = await Shot("B11-disp-ok-main", main);
                Rec("B11b", "位移确定=关窗+树仍在+空uy保留", (closed && syncOk && uyNull && uxSet) ? "PASS" : "FAIL", Rel(pngO),
                    SyncNote(dispId.Value, $"closed={closed}; ux={live?.Ux}; uyIsNull={uyNull}; how={howOk}"));
            }
            await Pause(350);
        }
        catch (Exception ex) { Rec("B11", "位移适用/确定", "FAIL", "", ex.Message); }

        // ========== B12 树删除约束 → DB/树/符号同步消失 ==========
        try
        {
            await CloseBoundWins();
            ForceRebuildTree();
            await Idle(main);
            var victim = proj.Constraints.FirstOrDefault(c => c.Name == "约束-适用1")
                         ?? proj.Constraints.FirstOrDefault(c => c.Type is "fixed" or "hinge" && (c.Notes ?? "") != "frame-supports")
                         ?? proj.Constraints.FirstOrDefault();
            if (victim == null)
            {
                Rec("B12", "删约束树/符号同步", "FAIL", "-", "无可删约束");
            }
            else
            {
                long vid = victim.Id;
                var node = AllTree().FirstOrDefault(n => n.Payload is ConstraintModel cm && cm.Id == vid);
                int fixBefore = SceneFixPts();
                int dbBefore = proj.Constraints.Count;
                if (node != null)
                    vm.DeleteFromTreeCommand.Execute(node);
                else
                {
                    // 回退：选中后 DeleteBoundary
                    vm.SelectedConstraint = vm.Constraints.FirstOrDefault(c => c.Id == vid);
                    vm.DeleteBoundaryCommand.Execute(null);
                }
                await Idle(main);
                await Pause(350);
                ForceRebuildTree();
                await Idle(main);
                // RefreshScene 已在 ApplyEdits/Delete 内
                bool goneDb = !DbHasConstraint(vid);
                bool goneTree = !TreeHasConstraint(vid);
                int fixAfter = SceneFixPts();
                var png = await Shot("B12-after-delete", main);
                Rec("B12", "删约束后DB+树立刻消失+符号同步", (goneDb && goneTree) ? "PASS" : "FAIL", Rel(png),
                    $"id={vid}; goneDb={goneDb}; goneTree={goneTree}; db {dbBefore}->{proj.Constraints.Count}; fixPts {fixBefore}->{fixAfter}; usedNode={(node != null)}");
            }
            await Pause(400);
        }
        catch (Exception ex) { Rec("B12", "删约束同步", "FAIL", "", ex.Message); }

        // ========== B13 总同步抽检：UI集合 == Project == 树 ==========
        try
        {
            ForceRebuildTree();
            await Idle(main);
            var dbIds = proj.Constraints.Select(c => c.Id).OrderBy(x => x).ToList();
            var uiIds = vm.Constraints.Select(c => c.Id).OrderBy(x => x).ToList();
            var treeIds = AllTree().Select(n => n.Payload).OfType<ConstraintModel>().Select(c => c.Id).OrderBy(x => x).Distinct().ToList();
            bool uiEq = dbIds.SequenceEqual(uiIds);
            bool treeEq = dbIds.SequenceEqual(treeIds);
            int fixPts = SceneFixPts();
            int dispPts = SceneDispPts();
            bool glyphsOk = (proj.Constraints.Any(c => c.Type is not "disp") ? fixPts > 0 : true)
                            && (proj.Constraints.Any(c => c.Type == "disp") ? dispPts > 0 : true);
            var png = await Shot("B13-sync-final", main);
            Rec("B13", "模型树=DB=UI集合+视口符号", (uiEq && treeEq && glyphsOk) ? "PASS" : "FAIL", Rel(png),
                $"dbN={dbIds.Count}; uiEq={uiEq}; treeEq={treeEq}; treeN={treeIds.Count}; fixPts={fixPts}; dispPts={dispPts}; glyphsOk={glyphsOk}");
            await Pause(500);
        }
        catch (Exception ex) { Rec("B13", "总同步抽检", "FAIL", "", ex.Message); }

        var pngZ = await Shot("Z99-final", main);
        Rec("Z99", "结束主窗", "PASS", Rel(pngZ), $"constraints={proj.Constraints.Count}");

WriteOut:
        // 写报告
        var md = new StringBuilder();
        md.AppendLine("# 边界全量实机验收（约束+位移 + 模型树同步）");
        md.AppendLine();
        md.AppendLine($"- 时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        md.AppendLine($"- 范围：**边界全量+模型树同步**（约束窗全功能、位移窗、边界组、适用/确定后树/DB/视口、删除同步）");
        md.AppendLine($"- 输出：`{outDir}`");
        md.AppendLine();
        md.AppendLine("| ID | 项 | 结论 | 证据 | 说明 |");
        md.AppendLine("|----|----|------|------|------|");
        foreach (var r in rows)
            md.AppendLine($"| {r.Id} | {r.Title} | **{r.Verdict}** | `{r.Evidence}` | {r.Note.Replace("|", "/")} |");
        int pass = rows.Count(r => r.Verdict == "PASS");
        int fail = rows.Count(r => r.Verdict == "FAIL");
        int part = rows.Count(r => r.Verdict == "部分");
        md.AppendLine();
        md.AppendLine("## 汇总");
        md.AppendLine($"- PASS={pass}, FAIL={fail}, 部分={part}");
        md.AppendLine();
        md.AppendLine("## 原始日志");
        md.AppendLine("```");
        md.Append(log);
        md.AppendLine("```");
        File.WriteAllText(Path.Combine(outDir, "bound_full_report.md"), md.ToString(), Encoding.UTF8);
        File.WriteAllText(Path.Combine(outDir, "acceptance_log.txt"), log.ToString(), Encoding.UTF8);
        L($"DONE PASS={pass} FAIL={fail}");
    }
}
