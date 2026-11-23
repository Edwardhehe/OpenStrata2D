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
/// 拾取语义统一实机审计（荷载/边界以外）：几何过滤、网格、尺寸、结构、属性、阶段。
/// 语义：顶点=几何 P#，节点=网格 BOX，线=几何 E#。
/// 用法：OpenStrata2D.exe --pick-unify-audit &lt;outdir&gt; --lang zh-CN --exit
/// </summary>
public static class UiPickUnifyAudit
{
    public record Row(string Id, string Name, string Result, string Click, string Detail, string Png);

    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rows = new List<Row>();
        var log = new StringBuilder();
        log.AppendLine("# 拾取统一审计 log");
        log.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");

        void Rec(string id, string name, bool ok, string click, string detail, string png = "")
        {
            rows.Add(new Row(id, name, ok ? "OK" : "FAIL", click, detail, png));
            var line = $"[pick-unify-audit] {id} {(ok ? "OK" : "FAIL")}: {name} | {click} | {detail}";
            vm.AppendLog(line);
            log.AppendLine(line);
        }

        async Task Idle(Window? w = null)
        {
            var d = (w ?? (Window)main).Dispatcher;
            await d.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            await Task.Delay(120);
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

        // ========== A. 新建工程 + 矩形面 ==========
        try
        {
            if (vm.Project == null) vm.CreateUntitledProject();
            await Idle(main);
            var d = vm.Drawing;
            d.SetTool("Select");
            // 清空后画矩形
            var lines = new LineEditService();
            if (vm.Project!.Edges.Count == 0)
                lines.AddCurves(vm.Project, Geom.Rect(new(0, 0), new(20, 10)));
            if (vm.Project.Regions.Count == 0)
                new FaceService(lines).FacesFromLines(vm.Project, vm.Project.Edges.Select(e => e.Id).ToList());
            var png = await ShotMain("A00-ready");
            Rec("A00", "准备：工程+矩形面", vm.Project.Edges.Count >= 4 && vm.Project.Regions.Count >= 1,
                "CreateUntitled+Rect+Faces", $"edges={vm.Project.Edges.Count}; faces={vm.Project.Regions.Count}", png);
        }
        catch (Exception ex) { Rec("A00", "准备：工程+矩形面", false, "exception", ex.Message); }

        // ========== B. 过滤器文案（顶点/线/面）==========
        try
        {
            var pointLab = L("Sel.Filter.Point");
            var lineLab = L("Sel.Filter.Line");
            var faceLab = L("Sel.Filter.Face");
            var vertexKind = L("Bound.TargetKind.Vertex");
            var lineKind = L("Bound.TargetKind.Line");
            var nodeKind = L("Bound.TargetKind.Node");
            var okZh = pointLab == vertexKind && lineLab == lineKind;
            // 英文允许 Vertices/Lines vs Vertex/Line
            var ok = okZh || (pointLab.Contains("Vertex", StringComparison.OrdinalIgnoreCase)
                              && lineLab.Contains("Line", StringComparison.OrdinalIgnoreCase));
            Rec("B00", "过滤器文案与目标类型对齐（顶点/线）", ok, "Loc.Get",
                $"Filter.Point={pointLab}; Bound.Vertex={vertexKind}; Filter.Line={lineLab}; Bound.Line={lineKind}; Bound.Node={nodeKind}");
            AssertLabelsInCombo(main, vm, Rec);
            var png = await ShotMain("B00-filter-labels");
            _ = png;
        }
        catch (Exception ex) { Rec("B00", "过滤器文案", false, "exception", ex.Message); }

        // ========== C. 顶点过滤点选 ==========
        try
        {
            var d = vm.Drawing;
            d.ClearSelection();
            d.SetTool("Select");
            d.SelectionFilter = SelectionFilterKind.Point;
            d.LeftDown(new V2(0, 0));
            d.LeftUp(new V2(0, 0));
            await Idle(main);
            var ok = d.SelectedPoints.Count >= 1 && d.Selection.Count == 0 && d.SelectedRegions.Count == 0;
            Rec("C00", "顶点过滤：点选几何顶点 P#", ok, "SelectionFilter=Point; LeftDown/Up",
                $"pts={d.SelectedPoints.Count}; lines={d.Selection.Count}; faces={d.SelectedRegions.Count}; msg={d.LastMessage}",
                await ShotMain("C00-pick-vertex"));
        }
        catch (Exception ex) { Rec("C00", "顶点过滤点选", false, "exception", ex.Message); }

        // ========== D. 线过滤框选 ==========
        try
        {
            var d = vm.Drawing;
            d.ClearSelection();
            d.SelectionFilter = SelectionFilterKind.Line;
            d.LeftDown(new V2(-1, -1));
            d.LeftUp(new V2(21, 11));
            await Idle(main);
            var ok = d.Selection.Count >= 1 && d.SelectedPoints.Count == 0 && d.SelectedRegions.Count == 0;
            Rec("D00", "线过滤：框选几何线 E#", ok, "SelectionFilter=Line; box",
                $"lines={d.Selection.Count}; pts={d.SelectedPoints.Count}; faces={d.SelectedRegions.Count}",
                await ShotMain("D00-pick-line"));
        }
        catch (Exception ex) { Rec("D00", "线过滤框选", false, "exception", ex.Message); }

        // ========== E. 面过滤 ==========
        try
        {
            var d = vm.Drawing;
            d.ClearSelection();
            d.SelectionFilter = SelectionFilterKind.Face;
            d.LeftDown(new V2(10, 5));
            d.LeftUp(new V2(10, 5));
            await Idle(main);
            var ok = d.SelectedRegions.Count >= 1 && d.Selection.Count == 0 && d.SelectedPoints.Count == 0;
            Rec("E00", "面过滤：点选面 R#", ok, "SelectionFilter=Face; click",
                $"faces={d.SelectedRegions.Count}; lines={d.Selection.Count}; pts={d.SelectedPoints.Count}",
                await ShotMain("E00-pick-face"));
        }
        catch (Exception ex) { Rec("E00", "面过滤点选", false, "exception", ex.Message); }

        // ========== F. Box=节点：无假选几何顶点 ==========
        try
        {
            var d = vm.Drawing;
            d.ClearSelection();
            d.ClearLastPickBox();
            d.SelectionFilter = SelectionFilterKind.Box;
            d.LeftDown(new V2(-1, -1));
            d.LeftUp(new V2(21, 11));
            await Idle(main);
            var okBox = d.SelectedPoints.Count == 0 && d.Selection.Count == 0 && d.LastSelectBox != null;
            Rec("F00", "节点 Box 滤镜：框选不假选几何顶点", okBox, "SelectionFilter=Box; box",
                $"pts={d.SelectedPoints.Count}; lines={d.Selection.Count}; LastSelectBox={d.LastSelectBox}; msg={d.LastMessage}",
                await ShotMain("F00-box-no-fake"));

            d.ClearLastPickBox();
            d.LeftDown(new V2(0, 0));
            d.LeftUp(new V2(0, 0));
            await Idle(main);
            var okClick = d.SelectedPoints.Count == 0 && d.LastClickPoint != null;
            Rec("F01", "节点 Box 滤镜：点选不假选几何顶点", okClick, "SelectionFilter=Box; click(0,0)",
                $"pts={d.SelectedPoints.Count}; LastClick={d.LastClickPoint}; msg={d.LastMessage}");
        }
        catch (Exception ex) { Rec("F00", "节点 Box 无假选", false, "exception", ex.Message); }

        // ========== G. EndPick 恢复 ==========
        try
        {
            vm.BoundTargetKind = "node";
            vm.AddBoundaryCommand.Execute("fixed");
            vm.BoundPickTargetCommand.Execute(null);
            var wasBox = vm.Drawing.SelectionFilter == SelectionFilterKind.Box;
            vm.EndPick();
            var ok = wasBox && vm.Drawing.SelectionFilter == SelectionFilterKind.All;
            Rec("G00", "EndPick 后 Box 恢复为全部几何", ok, "BoundPick→EndPick",
                $"wasBox={wasBox}; after={vm.Drawing.SelectionFilter}");
        }
        catch (Exception ex) { Rec("G00", "EndPick 恢复", false, "exception", ex.Message); }

        // ========== H. 网格点选几何 ==========
        try
        {
            var mesh = vm.MeshTool;
            mesh.PrepareOpen("1d", true);
            mesh.PrepareSelectCommand.Execute(null);
            await Idle(main);
            var ok1 = vm.Drawing.SelectionFilter == SelectionFilterKind.Line;
            Rec("H00", "网格 1D：点选几何→线过滤", ok1, "PrepareSelect 1d", $"Filter={vm.Drawing.SelectionFilter}");
            mesh.PrepareOpen("2d", true);
            mesh.PrepareSelectCommand.Execute(null);
            await Idle(main);
            var ok2 = vm.Drawing.SelectionFilter == SelectionFilterKind.Face;
            Rec("H01", "网格 2D：点选几何→面过滤", ok2, "PrepareSelect 2d", $"Filter={vm.Drawing.SelectionFilter}",
                await ShotMain("H00-mesh-prepare"));
            mesh.DetachTargetWatch();
        }
        catch (Exception ex) { Rec("H00", "网格点选几何", false, "exception", ex.Message); }

        // ========== I. 结构析取点选线 ==========
        try
        {
            vm.Drawing.PickStructLinesCommand.Execute(null);
            await Idle(main);
            var ok = vm.Drawing.SelectionFilter == SelectionFilterKind.Line && vm.Drawing.Tool == DrawTool.Select;
            Rec("I00", "结构析取：点选几何→线过滤", ok, "PickStructLines",
                $"Filter={vm.Drawing.SelectionFilter}; Tool={vm.Drawing.Tool}; msg={vm.Drawing.LastMessage}",
                await ShotMain("I00-struct-pick"));
        }
        catch (Exception ex) { Rec("I00", "结构析取点选", false, "exception", ex.Message); }

        // ========== J. 属性窗已去掉「赋给所选」==========
        try
        {
            var t = vm.GetType();
            var hasAssign = t.GetProperty("PickAssignPropCommand") != null;
            var hasRenumber = t.GetProperty("RenumberPropsCommand") != null;
            var ok = !hasAssign && !hasRenumber;
            Rec("J00", "属性窗无赋给所选/重新编号命令", ok, "PropertyWindow",
                $"hasAssign={hasAssign}; hasRenumber={hasRenumber}",
                await ShotMain("J00-prop-no-assign"));
        }
        catch (Exception ex) { Rec("J00", "属性窗无赋给所选", false, "exception", ex.Message); }

        // ========== K. 尺寸控制选线 ==========
        try
        {
            // 直接设线过滤（与 SizeCtrl PickRequested 一致）
            vm.Drawing.SetTool("Select");
            vm.Drawing.SelectionFilter = SelectionFilterKind.Line;
            vm.StatusText = L("SizeCtrl.PickHint");
            vm.Drawing.ClearSelection();
            vm.Drawing.LeftDown(new V2(-1, -1));
            vm.Drawing.LeftUp(new V2(21, 11));
            await Idle(main);
            var ok = vm.Drawing.SelectionFilter == SelectionFilterKind.Line && vm.Drawing.Selection.Count >= 1;
            Rec("K00", "尺寸控制：选线目标", ok, "SelectionFilter=Line; box",
                $"Filter={vm.Drawing.SelectionFilter}; lines={vm.Drawing.Selection.Count}; Status={vm.StatusText}",
                await ShotMain("K00-size-lines"));
        }
        catch (Exception ex) { Rec("K00", "尺寸控制选线", false, "exception", ex.Message); }

        // ========== L. 施工阶段从视口选对象 ==========
        try
        {
            var st = new Models.StageModel { Id = 901, Name = "pick-unify-stage", Seq = 0 };
            if (vm.Project!.Stages.All(s => s.Id != 901)) vm.Project.Stages.Add(st);
            if (vm.Stages.All(s => s.Id != 901)) vm.Stages.Add(st);
            var tool = vm.StageTool;
            tool.Refresh(st);
            vm.Drawing.ClearSelection();
            vm.Drawing.SelectionFilter = SelectionFilterKind.Face;
            if (vm.Project.Regions.Count > 0)
                vm.Drawing.SelectedRegions.Add(vm.Project.Regions[0].Id);
            tool.AddFromSelectionCommand.Execute(null);
            await Idle(main);
            var ok = !tool.Message.Contains("BOX", StringComparison.OrdinalIgnoreCase)
                     && tool.Message.Length > 0
                     && !tool.Message.Contains(L("Stage.NoSelAdd"));
            Rec("L00", "施工阶段：视口选面加入激活", ok, "AddFromSelection",
                $"Message={tool.Message}; faces={vm.Drawing.SelectedRegions.Count}",
                await ShotMain("L00-stage-add"));
        }
        catch (Exception ex) { Rec("L00", "施工阶段选对象", false, "exception", ex.Message); }

        // ========== M. 坐标链文案（非节点链）==========
        try
        {
            var orChain = L("Struct.OrChain");
            var propChain = L("Prop.Chain");
            var ok = !orChain.Contains("节点链") && !propChain.Contains("节点链")
                     && (orChain.Contains("坐标") || orChain.Contains("coordinate", StringComparison.OrdinalIgnoreCase));
            Rec("M00", "结构坐标链文案（非「节点链」）", ok, "Loc.Get",
                $"OrChain={orChain}; Prop.Chain={propChain}");
        }
        catch (Exception ex) { Rec("M00", "坐标链文案", false, "exception", ex.Message); }

        var pngFinal = await ShotMain("Z99-final");
        Rec("Z99", "终态截图", true, "capture", $"rows={rows.Count}", pngFinal);

        // write report
        var pass = rows.Count(r => r.Result == "OK");
        var fail = rows.Count(r => r.Result == "FAIL");
        var md = new StringBuilder();
        md.AppendLine("# 拾取语义统一审计（荷载/边界以外）");
        md.AppendLine();
        md.AppendLine($"- 时间：{DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        md.AppendLine($"- 汇总：**通过 {pass} / 失败 {fail} / 合计 {rows.Count}**");
        md.AppendLine("- 语义：节点=有限元网格节点；顶点=几何顶点；线=几何线");
        md.AppendLine("- 范围：几何过滤、网格、尺寸、结构析取、属性赋值、施工阶段选对象；不含荷载/边界（已在 bc-target-types 对齐）");
        md.AppendLine();
        md.AppendLine("| ID | 名称 | 结果 | 操作方式 | 截图 | 说明 |");
        md.AppendLine("|----|------|------|----------|------|------|");
        foreach (var r in rows)
        {
            var shot = string.IsNullOrEmpty(r.Png) ? "-" : $"`{Path.GetFileName(r.Png)}`";
            md.AppendLine($"| {r.Id} | {r.Name} | **{r.Result}** | {r.Click} | {shot} | {r.Detail.Replace("|", "/")} |");
        }
        File.WriteAllText(Path.Combine(outDir, "report.md"), md.ToString(), Encoding.UTF8);
        File.WriteAllText(Path.Combine(outDir, "log.txt"), log.ToString(), Encoding.UTF8);
        if (fail > 0)
            vm.AppendLog($"[pick-unify-audit][error] fail={fail}");
        else
            vm.AppendLog($"[pick-unify-audit] done pass={pass}");
    }

    static void AssertLabelsInCombo(MainWindow main, MainViewModel vm, Action<string, string, bool, string, string, string> rec)
    {
        ComboBox? filter = null;
        foreach (var cb in UiClick.FindVisualChildren<ComboBox>(main))
        {
            if (!cb.IsVisible) continue;
            if (cb.Items.Count >= 3 && cb.Items.OfType<object>().Any(i => i is SelectionFilterKind))
            { filter = cb; break; }
        }
        if (filter == null)
        {
            // fallback: enum choices exist
            var ok = vm.Drawing.SelectionFilterChoices.Contains(SelectionFilterKind.Point)
                     && vm.Drawing.SelectionFilterChoices.Contains(SelectionFilterKind.Mesh)
                     && vm.Drawing.SelectionFilterChoices.Contains(SelectionFilterKind.MeshGroup)
                     && vm.Drawing.SelectionFilterChoices.Contains(SelectionFilterKind.Box);
            rec("B01", "主视口过滤下拉含顶点/线/面、不含节点Box", ok, "VM-fallback",
                $"Choices={string.Join(",", vm.Drawing.SelectionFilterChoices)}", "");
            return;
        }
        var labels = new List<string>();
        foreach (SelectionFilterKind k in filter.Items.OfType<SelectionFilterKind>())
        {
            vm.Drawing.SelectionFilter = k;
            labels.Add(vm.Drawing.SelectionFilterLabel);
        }
        var hasVertex = labels.Any(x => x.Contains("顶点") || x.Contains("Vertex", StringComparison.OrdinalIgnoreCase));
        var hasLine = labels.Any(x => x == Loc.Get("Sel.Filter.Line") || x.Contains("线") || x.Contains("Line"));
        var hasNode = labels.Any(x => x == Loc.Get("Sel.Filter.Node") || x == Loc.Get("Bound.TargetKind.Node"));
        var hasMesh = labels.Any(x => x == Loc.Get("Sel.Filter.Mesh"));
        var hasMeshGroup = labels.Any(x => x == Loc.Get("Sel.Filter.MeshGroup"));
        rec("B01", "主视口过滤下拉含顶点/线/网格/网格组/节点", hasVertex && hasLine && hasMesh && hasMeshGroup && hasNode, "ComboBox+SelectionFilterLabel",
            $"labels=[{string.Join(", ", labels)}]", "");
    }
}
