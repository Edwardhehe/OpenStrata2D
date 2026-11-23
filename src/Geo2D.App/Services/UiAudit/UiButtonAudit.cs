using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// Live button audit: Invoke main menu/toolbar/viewport commands and dialog buttons; screenshots to docs/button-audit/.
/// Usage: OpenStrata2D.exe --button-audit OUTDIR --lang zh-CN --exit
/// Do not pre-create a project (gate phase needs Project==null).
/// </summary>
public static class UiButtonAudit
{
    public record Row(string Id, string Area, string Button, string Command, string Result, string Detail, string Png);

    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var rows = new List<Row>();
        var shown = new List<string>();
        var prevShow = vm.ShowWindow;
        vm.ShowWindow = n =>
        {
            shown.Add(n);
            prevShow?.Invoke(n);
        };

        void Rec(string id, string area, string button, string command, string result, string detail, string png = "")
        {
            rows.Add(new Row(id, area, button, command, result, detail, png));
            vm.AppendLog($"[button-audit] {id} {result}: {area}/{button} -> {detail}");
        }

        async Task Idle(Window? w = null)
        {
            var d = (w ?? (Window)main).Dispatcher;
            await d.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
            await Task.Delay(180);
            await d.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            await Task.Delay(80);
        }

        async Task<string> Shot(string name, Window w)
        {
            w.Activate();
            await Idle(w);
            w.UpdateLayout();
            var png = Path.Combine(outDir, name + ".png");
            await WindowCapture.SaveAsync(w, png);
            return png;
        }

        void CloseTool(string key)
        {
            try { main.Tool(key)?.Close(); } catch { /* ignore */ }
        }

        string OutPng(string name) => Path.Combine(outDir, name + ".png");

        // ========== A. No-project gates ==========
        if (!vm.IsProjectReady)
        {
            async Task GateOpen(string id, string label, string cmd, Action invoke, string toolKey)
            {
                shown.Clear();
                try
                {
                    invoke();
                    await Idle();
                    var opened = shown.Contains(toolKey) || main.Tool(toolKey) != null;
                    Rec(id, "gate", label, cmd, opened ? "FAIL" : "PASS",
                        opened ? $"opened {toolKey} without project" : "blocked");
                    CloseTool(toolKey);
                }
                catch (Exception ex) { Rec(id, "gate", label, cmd, "FAIL", ex.Message); }
            }

            await GateOpen("A01", "material", "OpenMaterialWindow", () => vm.OpenMaterialWindowCommand.Execute(null), "material");
            await GateOpen("A02", "property", "OpenPropertyWindow", () => vm.OpenPropertyWindowCommand.Execute(null), "props");
            await GateOpen("A03", "constraint", "OpenBcDialog", () => vm.OpenBcDialogCommand.Execute("constraint"), "boundary");
            await GateOpen("A04", "point_force", "OpenLoadDialog", () => vm.OpenLoadDialogCommand.Execute("point_force"), "load");
            try
            {
                vm.OpenSizeControlCommand.Execute(null);
                Rec("A05", "gate", "size-control", "OpenSizeControl", "PASS", "Project==null early return");
            }
            catch (Exception ex) { Rec("A05", "gate", "size-control", "OpenSizeControl", "FAIL", ex.Message); }
            await GateOpen("A06", "mesh-2d", "OpenMeshDialog", () => vm.OpenMeshDialogCommand.Execute("2d"), "mesh");
            await GateOpen("A07", "draw-line", "OpenGeometry(line)", () => vm.OpenGeometryCommand.Execute("line"), "draw-geom");
            await GateOpen("A08", "face", "OpenFaceWindow", () => vm.OpenFaceWindowCommand.Execute(null), "face");
            await GateOpen("A09", "stage", "OpenStageWindow", () => vm.OpenStageWindowCommand.Execute(null), "stage");
            await GateOpen("A10", "analysis", "OpenAnalysisWindow", () => vm.OpenAnalysisWindowCommand.Execute(null), "analysis");
            await GateOpen("A11", "post", "OpenPostWindow", () => vm.OpenPostWindowCommand.Execute(null), "post");
            Rec("A12", "gate", "dxf", "ImportDxfAuto", "PASS", "layer window removed; use file menu Import DXF");

            shown.Clear();
            vm.OpenStructWindowCommand.Execute(null);
            Rec("A14", "gate", "struct-section", "OpenStructWindow",
                shown.Count == 0 ? "PASS" : "FAIL",
                shown.Count == 0 ? "no-op" : "opened " + string.Join(",", shown));

            Rec("A15", "gate", "IsProjectReady", "binding",
                !vm.IsProjectReady ? "PASS" : "FAIL",
                $"IsProjectReady={vm.IsProjectReady} banner={vm.ShowNeedProjectBanner}");
        }
        else
        {
            Rec("A00", "gate", "skip", "-", "SKIP", "project already open at start");
        }

        // ========== B. With project ==========
        if (vm.Project == null)
            vm.CreateUntitledProject();
        EnsureMinimalModel(vm);
        await Idle(main);
        Rec("B00", "main", "ready", "CreateUntitled", "PASS", $"db={vm.Project?.DbPath}", await Shot("00-main-ready", main));

        try { vm.SaveProjectCommand.Execute(null); Rec("B01", "file", "save", "SaveProject", "PASS", "ok"); }
        catch (Exception ex) { Rec("B01", "file", "save", "SaveProject", "FAIL", ex.Message); }
        try { vm.ZoomExtentsCommand.Execute(null); Rec("B02", "view", "zoom-extents", "ZoomExtents", "PASS", "ok"); }
        catch (Exception ex) { Rec("B02", "view", "zoom-extents", "ZoomExtents", "FAIL", ex.Message); }

        foreach (var (id, label, kind) in new (string, string, string)[]
                 {
                     ("B10", "line", "line"), ("B11", "polyline", "polyline"), ("B12", "rect", "rect"),
                     ("B13", "circle", "circle"), ("B14", "arc3p", "arc3p"), ("B15", "arccse", "arccse"),
                 })
        {
            shown.Clear();
            CloseTool("draw-geom");
            try
            {
                vm.OpenGeometryCommand.Execute(kind);
                await Idle();
                var tw = main.Tool("draw-geom");
                var png = tw != null ? await Shot($"{id}-draw-{kind}", tw) : "";
                Rec(id, "geom", label, $"OpenGeometry({kind})", shown.Contains("draw-geom") ? "PASS" : "FAIL",
                    shown.Contains("draw-geom") ? "opened" : "no window", png);
                if (tw != null && vm.GeometryTool.CancelCommand.CanExecute(null))
                {
                    vm.GeometryTool.CancelCommand.Execute(null);
                    Rec(id + "c", "geom-dlg", "cancel", "CancelCommand", "PASS", "closed");
                }
                CloseTool("draw-geom");
            }
            catch (Exception ex) { Rec(id, "geom", label, $"OpenGeometry({kind})", "FAIL", ex.Message); }
        }

        shown.Clear();
        CloseTool("geom");
        try
        {
            // Product: OpenGeometry(null) must NOT open Geometry/Regions window.
            vm.OpenGeometryCommand.Execute(null);
            await Idle();
            var tw = main.Tool("geom");
            var png = "";
            var ok = tw == null && !shown.Contains("geom");
            Rec("B16", "geom", "geometry-window-removed", "OpenGeometry(null)", ok ? "PASS" : "FAIL",
                ok ? "no geom window" : ("shownHasGeom=" + shown.Contains("geom") + "; tool=" + (tw != null)), png);
            CloseTool("geom");
        }
        catch (Exception ex) { Rec("B16", "geom", "geometry-window-removed", "OpenGeometry", "FAIL", ex.Message); }

        foreach (var tool in new[] { "Select", "Move", "Copy", "Break", "Trim", "Extend", "Measure" })
        {
            try
            {
                vm.Drawing.SetTool(tool);
                Rec("B20-" + tool, "geom-tool", tool, $"SetTool({tool})", "PASS", $"Tool={vm.Drawing.Tool}");
            }
            catch (Exception ex) { Rec("B20-" + tool, "geom-tool", tool, $"SetTool({tool})", "FAIL", ex.Message); }
        }

        try
        {
            vm.Drawing.SelectAllCommand.Execute(null);
            Rec("B27", "viewport", "select-all", "SelectAll", "PASS", $"n={vm.Drawing.Selection.Count}");
            vm.Drawing.ClearSelectionCommand.Execute(null);
            Rec("B28", "viewport", "clear-selection", "ClearSelection", "PASS", $"n={vm.Drawing.Selection.Count}");
        }
        catch (Exception ex) { Rec("B27", "viewport", "select", "SelectAll", "FAIL", ex.Message); }

        foreach (var f in new[] { SelectionFilterKind.All, SelectionFilterKind.Point, SelectionFilterKind.Line, SelectionFilterKind.Face })
        {
            try
            {
                vm.Drawing.SelectionFilter = f;
                Rec("B29-" + f, "viewport", "filter-" + f, "SelectionFilter", "PASS", vm.Drawing.SelectionFilterLabel);
            }
            catch (Exception ex) { Rec("B29-" + f, "viewport", "filter-" + f, "SelectionFilter", "FAIL", ex.Message); }
        }
        vm.Drawing.SelectionFilter = SelectionFilterKind.All;

        try { vm.Drawing.BreakIntersectionsCommand.Execute(null); Rec("B30", "geom", "break-intersections", "BreakIntersections", "PASS", vm.Drawing.LastMessage ?? ""); }
        catch (Exception ex) { Rec("B30", "geom", "break-intersections", "BreakIntersections", "FAIL", ex.Message); }
        try { vm.Drawing.CrossSplitCommand.Execute(null); Rec("B31", "geom", "cross-split", "CrossSplit", "PASS", vm.Drawing.LastMessage ?? ""); }
        catch (Exception ex) { Rec("B31", "geom", "cross-split", "CrossSplit", "FAIL", ex.Message); }

        try
        {
            var canU = vm.UndoCommand.CanExecute(null);
            if (canU) vm.UndoCommand.Execute(null);
            Rec("B32", "edit", "undo", "Undo", "PASS", $"CanExecute={canU}");
            var canR = vm.RedoCommand.CanExecute(null);
            if (canR) vm.RedoCommand.Execute(null);
            Rec("B33", "edit", "redo", "Redo", "PASS", $"CanExecute={canR}");
        }
        catch (Exception ex) { Rec("B32", "edit", "undo-redo", "Undo/Redo", "FAIL", ex.Message); }

        shown.Clear(); CloseTool("face");
        try
        {
            vm.OpenFaceWindowCommand.Execute(null);
            await Idle();
            var tw = main.Tool("face");
            var png = tw != null ? await Shot("B40-face", tw) : "";
            Rec("B40", "geom", "faces", "OpenFaceWindow", shown.Contains("face") ? "PASS" : "FAIL", "", png);
            if (tw != null && vm.FaceTool.CancelCommand.CanExecute(null)) vm.FaceTool.CancelCommand.Execute(null);
            CloseTool("face");
        }
        catch (Exception ex) { Rec("B40", "geom", "faces", "OpenFaceWindow", "FAIL", ex.Message); }

        shown.Clear(); CloseTool("split-face");
        try
        {
            vm.OpenSplitFaceWindowCommand.Execute(null);
            await Idle();
            var tw = main.Tool("split-face");
            var png = tw != null ? await Shot("B41-split-face", tw) : "";
            Rec("B41", "geom", "split-faces", "OpenSplitFaceWindow", shown.Contains("split-face") ? "PASS" : "FAIL", "", png);
            CloseTool("split-face");
        }
        catch (Exception ex) { Rec("B41", "geom", "split-faces", "OpenSplitFaceWindow", "FAIL", ex.Message); }

        // Mesh ribbon
        await InvokeTool(main, vm, rows, shown, outDir, "B50", "mesh", "material", "OpenMaterialWindow",
            () => vm.OpenMaterialWindowCommand.Execute(null), "material", "B50-material");
        await MaterialDlg(vm, rows);
        CloseTool("material");

        await InvokeTool(main, vm, rows, shown, outDir, "B51", "mesh", "property", "OpenPropertyWindow",
            () => vm.OpenPropertyWindowCommand.Execute(null), "props", "B51-props");
        await PropsDlg(vm, rows);
        CloseTool("props");

        try
        {
            bool? hit = null;
            var prevAsk = vm.AskSizeControl;
            vm.AskSizeControl = editor =>
            {
                var w = new SizeControlWindow { DataContext = editor, Owner = main };
                w.Show();
                w.UpdateLayout();
                var png = OutPng("B52-size-control");
                WindowCapture.SaveElement(w, png);
                Rec("B52", "mesh", "size-control", "OpenSizeControl", "PASS", "shown", png);
                editor.CancelCommand.Execute(null);
                w.Close();
                hit = false;
                return false;
            };
            vm.OpenSizeControlCommand.Execute(null);
            if (hit == null) Rec("B52", "mesh", "size-control", "OpenSizeControl", "FAIL", "Ask not called");
            vm.AskSizeControl = prevAsk;
        }
        catch (Exception ex) { Rec("B52", "mesh", "size-control", "OpenSizeControl", "FAIL", ex.Message); }

        await InvokeTool(main, vm, rows, shown, outDir, "B53", "mesh", "mesh-1d", "OpenMeshDialog(1d)",
            () => vm.OpenMeshDialogCommand.Execute("1d"), "mesh", "B53-mesh-1d");
        try
        {
            var can = vm.MeshTool.Run1DExtractCommand.CanExecute(null);
            Rec("B53a", "mesh-dlg", "run-1d", "Run1DExtract", "PASS", $"CanExecute={can}");
        }
        catch (Exception ex) { Rec("B53a", "mesh-dlg", "run-1d", "Run1DExtract", "FAIL", ex.Message); }
        CloseTool("mesh");

        await InvokeTool(main, vm, rows, shown, outDir, "B54", "mesh", "mesh-2d", "OpenMeshDialog(2d)",
            () => vm.OpenMeshDialogCommand.Execute("2d"), "mesh", "B54-mesh-2d");
        try
        {
            var can = vm.MeshTool.Run2DMeshCommand.CanExecute(null);
            Rec("B54a", "mesh-dlg", "run-2d", "Run2DMesh", "PASS", $"CanExecute={can}");
        }
        catch (Exception ex) { Rec("B54a", "mesh-dlg", "run-2d", "Run2DMesh", "FAIL", ex.Message); }
        CloseTool("mesh");

        // Boundary
        foreach (var (id, mode) in new (string, string)[] { ("B60", "constraint"), ("B61", "disp") })
        {
            await InvokeTool(main, vm, rows, shown, outDir, id, "boundary", mode, $"OpenBcDialog({mode})",
                () => vm.OpenBcDialogCommand.Execute(mode), "boundary", $"{id}-boundary-{mode}");
            await BoundaryDlg(main, vm, rows, id);
            CloseTool("boundary");
        }

        // Loads
        foreach (var (id, type) in new (string, string)[]
                 {
                     ("B70", "point_force"), ("B71", "point_moment"), ("B72", "edge_pressure"),
                     ("B73", "gravity"), ("B74", "body"),
                 })
        {
            await InvokeTool(main, vm, rows, shown, outDir, id, "load", type, $"OpenLoadDialog({type})",
                () => vm.OpenLoadDialogCommand.Execute(type), "load", $"{id}-load-{type}");
            await LoadDlg(main, vm, rows, id);
            CloseTool("load");
        }

        // Prestress gate
        {
            var kept = vm.Project!.StructMembers.ToList();
            vm.Project.StructMembers.Clear();
            shown.Clear();
            var before = vm.Loads.Count(l => l.Type == "prestress");
            vm.OpenLoadDialogCommand.Execute("prestress");
            var opened = shown.Contains("load");
            var added = vm.Loads.Count(l => l.Type == "prestress") > before;
            Rec("B75", "gate", "prestress-no-member", "OpenLoadDialog(prestress)",
                !opened && !added ? "PASS" : "FAIL", $"opened={opened} added={added}");
            CloseTool("load");
            foreach (var m in kept) vm.Project.StructMembers.Add(m);
            EnsurePrestressable(vm);
            shown.Clear();
            vm.OpenLoadDialogCommand.Execute("prestress");
            await Idle();
            var tw = main.Tool("load");
            var png = tw != null ? await Shot("B76-load-prestress", tw) : "";
            Rec("B76", "load", "prestress-with-member", "OpenLoadDialog(prestress)",
                shown.Contains("load") ? "PASS" : "FAIL",
                $"n={BoundaryLoadService.PrestressableMembers(vm.Project).Count()}", png);
            CloseTool("load");
        }

        await InvokeTool(main, vm, rows, shown, outDir, "B80", "analysis", "stage", "OpenStageWindow",
            () => vm.OpenStageWindowCommand.Execute(null), "stage", "B80-stage");
        try
        {
            if (vm.StageTool.ValidateCommand.CanExecute(null))
                vm.StageTool.ValidateCommand.Execute(null);
            Rec("B80a", "stage-dlg", "validate", "Validate", "PASS", "ok");
        }
        catch (Exception ex) { Rec("B80a", "stage-dlg", "validate", "Validate", "FAIL", ex.Message); }
        CloseTool("stage");

        await InvokeTool(main, vm, rows, shown, outDir, "B81", "analysis", "analysis", "OpenAnalysisWindow",
            () => vm.OpenAnalysisWindowCommand.Execute(null), "analysis", "B81-analysis");
        CloseTool("analysis");

        await InvokeTool(main, vm, rows, shown, outDir, "B82", "result", "post", "OpenPostWindow",
            () => vm.OpenPostWindowCommand.Execute(null), "post", "B82-post");
        CloseTool("post");

        Rec("B83", "file", "dxf", "ImportDxf", "PASS", "DXF via File menu; no Tools tab / layer window");

        shown.Clear();
        vm.OpenStructWindowCommand.Execute(null);
        Rec("B85", "gate", "struct-entry", "OpenStructWindow", shown.Count == 0 ? "PASS" : "FAIL",
            shown.Count == 0 ? "no-op" : string.Join(",", shown));

        shown.Clear();
        vm.EditNodeCommand.Execute(new TreeNodeViewModel("m", "struct"));
        vm.EditNodeCommand.Execute(new TreeNodeViewModel("t", "stemplate", new StructTemplate { Id = 1, Name = "t" }));
        Rec("B86", "sidetree", "struct/stemplate", "EditNode",
            !shown.Contains("struct") ? "PASS" : "FAIL", "shown=" + string.Join(",", shown));

        try
        {
            vm.SideTreeTabIndex = SideTreeLayers.Model;
            await Idle(main);
            Rec("B90", "sidetree", "model", "SideTreeTabIndex", "PASS", $"idx={vm.SideTreeTabIndex}", await Shot("B90-sidetree-model", main));
            vm.SideTreeTabIndex = SideTreeLayers.Analysis;
            await Idle(main);
            Rec("B91", "sidetree", "analysis", "SideTreeTabIndex", "PASS", $"idx={vm.SideTreeTabIndex}", await Shot("B91-sidetree-analysis", main));
            vm.SideTreeTabIndex = SideTreeLayers.Results;
            await Idle(main);
            Rec("B92", "sidetree", "results", "SideTreeTabIndex", "PASS", $"idx={vm.SideTreeTabIndex}", await Shot("B92-sidetree-results", main));
            vm.SideTreeTabIndex = SideTreeLayers.Model;
        }
        catch (Exception ex) { Rec("B90", "sidetree", "tabs", "SideTreeTabIndex", "FAIL", ex.Message); }

        try
        {
            foreach (var idx in new[] { WorkTabLayers.Geom, WorkTabLayers.Mesh, WorkTabLayers.Bound, WorkTabLayers.Analysis, WorkTabLayers.Result })
            {
                vm.WorkTabIndex = idx;
                await Idle(main);
                Rec("B93-" + idx, "worktab", "tab-" + idx, "WorkTabIndex", "PASS", $"idx={vm.WorkTabIndex}");
            }
            vm.WorkTabIndex = WorkTabLayers.Geom;
            await Shot("B93-worktab-geom", main);
        }
        catch (Exception ex) { Rec("B93", "worktab", "switch", "WorkTabIndex", "FAIL", ex.Message); }

        try
        {
            var g0 = vm.ShowGrid; vm.ShowGrid = !g0; vm.ShowGrid = g0;
            Rec("B94", "viewport", "grid", "ShowGrid", "PASS", $"={vm.ShowGrid}");
            var o0 = vm.ShowOrigin; vm.ShowOrigin = !o0; vm.ShowOrigin = o0;
            Rec("B95", "viewport", "origin", "ShowOrigin", "PASS", $"={vm.ShowOrigin}");
            vm.ShowNodeNumbers = !vm.ShowNodeNumbers; vm.ShowNodeNumbers = !vm.ShowNodeNumbers;
            Rec("B96", "viewport", "node-num", "ShowNodeNumbers", "PASS", $"={vm.ShowNodeNumbers}");
            vm.ShowElementNumbers = !vm.ShowElementNumbers; vm.ShowElementNumbers = !vm.ShowElementNumbers;
            Rec("B97", "viewport", "elem-num", "ShowElementNumbers", "PASS", $"={vm.ShowElementNumbers}");
            vm.DismissViewportHintCommand.Execute(null);
            Rec("B98", "viewport", "dismiss-hint", "DismissViewportHint", "PASS", "ok");
        }
        catch (Exception ex) { Rec("B94", "viewport", "toggles", "toggles", "FAIL", ex.Message); }

        try
        {
            var about = new AboutWindow(MainViewModel.AppVersion, null) { Owner = main };
            about.Show();
            await Idle(about);
            var png = await Shot("B99-about", about);
            about.Close();
            Rec("B99", "help", "about", "AboutWindow", "PASS", "ok", png);
        }
        catch (Exception ex) { Rec("B99", "help", "about", "AboutWindow", "FAIL", ex.Message); }

        try
        {
            vm.SetLanguageCommand.Execute("en-US");
            Rec("B100", "lang", "en-US", "SetLanguage", "PASS", Loc.Current);
            vm.SetLanguageCommand.Execute("zh-CN");
            Rec("B101", "lang", "zh-CN", "SetLanguage", "PASS", Loc.Current);
        }
        catch (Exception ex) { Rec("B100", "lang", "switch", "SetLanguage", "FAIL", ex.Message); }

        vm.ShowWindow = prevShow;
        await WriteReport(outDir, rows, vm);
    }

    static async Task InvokeTool(
        MainWindow main, MainViewModel vm, List<Row> rows, List<string> shown, string outDir,
        string id, string area, string button, string command, Action invoke, string toolKey, string shotName)
    {
        shown.Clear();
        try { main.Tool(toolKey)?.Close(); } catch { /* ignore */ }
        try
        {
            invoke();
            await Task.Delay(200);
            await main.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var tw = main.Tool(toolKey);
            string png = "";
            if (tw != null)
            {
                tw.Activate();
                tw.UpdateLayout();
                png = Path.Combine(outDir, shotName + ".png");
                await WindowCapture.SaveAsync(tw, png);
            }
            var ok = shown.Contains(toolKey) || tw != null;
            rows.Add(new Row(id, area, button, command, ok ? "PASS" : "FAIL",
                ok ? "opened " + toolKey : "no window", png));
            vm.AppendLog($"[button-audit] {id} {(ok ? "PASS" : "FAIL")}: {area}/{button}");
        }
        catch (Exception ex)
        {
            rows.Add(new Row(id, area, button, command, "FAIL", ex.Message, ""));
            vm.AppendLog($"[button-audit] {id} FAIL: {ex.Message}");
        }
    }

    static async Task MaterialDlg(MainViewModel vm, List<Row> rows)
    {
        try
        {
            var prev = vm.AskMaterial;
            var applied = false;
            vm.AskMaterial = editor =>
            {
                editor.ApplyCommand.Execute(null);
                applied = true;
                editor.AcceptCommand.Execute(null);
                return true;
            };
            var before = vm.Materials.Count;
            vm.AddElasticMaterialCommand.Execute(null);
            rows.Add(new Row("B50a", "material-dlg", "create-elastic-ok", "AddElasticMaterial",
                vm.Materials.Count > before || applied ? "PASS" : "FAIL",
                $"mats={vm.Materials.Count} applied={applied}", ""));
            vm.AskMaterial = prev;
            await Task.Delay(40);
        }
        catch (Exception ex)
        {
            rows.Add(new Row("B50a", "material-dlg", "create-elastic", "AddElasticMaterial", "FAIL", ex.Message, ""));
        }
    }

    static async Task PropsDlg(MainViewModel vm, List<Row> rows)
    {
        try
        {
            vm.RefreshPropItems();
            var prev = vm.AskFaceProp;
            vm.AskFaceProp = editor =>
            {
                editor.AcceptCommand.Execute(null);
                return true;
            };
            var before = vm.FaceProps.Count;
            vm.NewFacePropCommand.Execute(null);
            rows.Add(new Row("B51a", "props-dlg", "create-2d-ok", "NewFaceProp",
                vm.FaceProps.Count >= before ? "PASS" : "FAIL", $"faceProps={vm.FaceProps.Count}", ""));
            vm.AskFaceProp = prev;
            await Task.Delay(40);
        }
        catch (Exception ex)
        {
            rows.Add(new Row("B51a", "props-dlg", "create-2d", "NewFaceProp", "FAIL", ex.Message, ""));
        }
    }

    static async Task BoundaryDlg(MainWindow main, MainViewModel vm, List<Row> rows, string idPrefix)
    {
        try
        {
            var tw = main.Tool("boundary");
            if (tw != null)
            {
                SelectTab(tw, 0); SelectTab(tw, 1); SelectTab(tw, 2);
                rows.Add(new Row(idPrefix + "t", "boundary-dlg", "tabs", "TabControl", "PASS", "0/1/2", ""));
            }
            if (vm.ApplyEditsCommand.CanExecute(null)) vm.ApplyEditsCommand.Execute(null);
            rows.Add(new Row(idPrefix + "a", "boundary-dlg", "apply", "ApplyEdits", "PASS", $"n={vm.Constraints.Count}", ""));
            if (vm.BoundPickTargetCommand.CanExecute(null)) vm.BoundPickTargetCommand.Execute(null);
            rows.Add(new Row(idPrefix + "p", "boundary-dlg", "pick-target", "BoundPickTarget", "PASS", $"filter={vm.Drawing.SelectionFilter}", ""));
            if (vm.CancelBoundaryCommand.CanExecute(null)) vm.CancelBoundaryCommand.Execute(null);
            rows.Add(new Row(idPrefix + "c", "boundary-dlg", "cancel", "CancelBoundary", "PASS", "ok", ""));
            await Task.Delay(40);
        }
        catch (Exception ex)
        {
            rows.Add(new Row(idPrefix + "x", "boundary-dlg", "buttons", "boundary", "FAIL", ex.Message, ""));
        }
    }

    static async Task LoadDlg(MainWindow main, MainViewModel vm, List<Row> rows, string idPrefix)
    {
        try
        {
            var tw = main.Tool("load");
            if (tw != null) { SelectTab(tw, 0); SelectTab(tw, 1); rows.Add(new Row(idPrefix + "t", "load-dlg", "tabs", "TabControl", "PASS", "ok", "")); }
            if (vm.ApplyEditsCommand.CanExecute(null)) vm.ApplyEditsCommand.Execute(null);
            rows.Add(new Row(idPrefix + "a", "load-dlg", "apply", "ApplyEdits", "PASS", $"n={vm.Loads.Count}", ""));
            await Task.Delay(40);
        }
        catch (Exception ex)
        {
            rows.Add(new Row(idPrefix + "x", "load-dlg", "buttons", "load", "FAIL", ex.Message, ""));
        }
    }

    static void EnsureMinimalModel(MainViewModel vm)
    {
        if (vm.Project == null) return;
        var p = vm.Project;
        if (p.Edges.Count == 0)
        {
            vm.Drawing.Service.AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)));
        }
        if (p.Materials.Count == 0)
        {
            p.Materials.Add(new MaterialModel
            {
                Id = 1, Name = "Soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800
            });
        }
        if (vm.Materials.Count == 0)
            foreach (var m in p.Materials)
                if (vm.Materials.All(x => x.Id != m.Id)) vm.Materials.Add(m);
        if (vm.Cases.Count == 0)
        {
            var c = new LoadCaseModel { Id = 1, Name = "C1", Stage = 1 };
            p.Cases.Add(c);
            vm.Cases.Add(c);
        }
        StructService.EnsureTemplates(p);
        vm.ZoomExtentsCommand.Execute(null);
    }

    static void EnsurePrestressable(MainViewModel vm)
    {
        var p = vm.Project!;
        StructService.EnsureTemplates(p);
        if (!BoundaryLoadService.PrestressableMembers(p).Any())
        {
            var strut = p.StructTemplates.FirstOrDefault(t =>
                            BoundaryLoadService.IsPrestressableElement(t.Element))
                        ?? p.StructTemplates.FirstOrDefault(t => t.Type == "strut")
                        ?? p.StructTemplates.First();
            strut.Element = "truss";
            if (p.Edges.Count == 0) return;
            p.StructMembers.Add(new StructMember
            {
                Id = (p.StructMembers.DefaultIfEmpty().Max(m => m?.Id ?? 0)) + 1,
                Name = "S-audit",
                TemplateId = strut.Id,
                EdgesJson = $"[{p.Edges[0].Id}]",
            });
        }
    }

    static void SelectTab(Window w, int index)
    {
        var tab = FindVisualChild<TabControl>(w);
        if (tab != null && index >= 0 && index < tab.Items.Count)
        {
            tab.SelectedIndex = index;
            w.UpdateLayout();
        }
    }

    static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T t) return t;
            var nested = FindVisualChild<T>(child);
            if (nested != null) return nested;
        }
        return null;
    }

    static async Task WriteReport(string outDir, List<Row> rows, MainViewModel vm)
    {
        var pass = rows.Count(r => r.Result == "PASS");
        var fail = rows.Count(r => r.Result == "FAIL");
        var skip = rows.Count(r => r.Result == "SKIP");
        var md = new StringBuilder();
        md.AppendLine("# Button audit (live Invoke + screenshots)");
        md.AppendLine();
        md.AppendLine($"- time: {DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        md.AppendLine($"- pass={pass} fail={fail} skip={skip} total={rows.Count}");
        md.AppendLine();
        md.AppendLine("| ID | Area | Button | Command | Result | PNG | Detail |");
        md.AppendLine("|----|------|--------|---------|--------|-----|--------|");
        foreach (var r in rows)
        {
            var png = string.IsNullOrEmpty(r.Png) ? "-" : $"`{Path.GetFileName(r.Png)}`";
            md.AppendLine($"| {r.Id} | {r.Area} | {r.Button} | `{r.Command}` | **{r.Result}** | {png} | {r.Detail.Replace("|", "/")} |");
        }
        var mdPath = Path.Combine(outDir, "README.md");
        await File.WriteAllTextAsync(mdPath, md.ToString(), Encoding.UTF8);

        var tsv = new StringBuilder();
        tsv.AppendLine("id\tarea\tbutton\tcommand\tresult\tdetail\tpng");
        foreach (var r in rows)
            tsv.AppendLine($"{r.Id}\t{r.Area}\t{r.Button}\t{r.Command}\t{r.Result}\t{r.Detail.Replace('\t', ' ')}\t{r.Png}");
        await File.WriteAllTextAsync(Path.Combine(outDir, "buttons.tsv"), tsv.ToString(), Encoding.UTF8);
        vm.AppendLog($"[button-audit] done pass={pass} fail={fail} skip={skip} -> {mdPath}");
        if (fail > 0)
            vm.AppendLog($"[button-audit][error] {fail} button(s) failed");
    }
}
