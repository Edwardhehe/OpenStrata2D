using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// 实机开窗截图审计：逐个 Show 建模相关窗口，保存 PNG 并记录 ActualWidth×ActualHeight。
/// 启动：Geo2D.App.exe --new-empty &lt;dir&gt; --ui-audit &lt;outdir&gt; --lang zh-CN --exit
/// </summary>
public static class UiWindowAudit
{
    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        report.AppendLine("# UI window size audit (live Show + screenshot)");
        report.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        report.AppendLine("# name\tActualWxH\tDeclaredW\tpng");

        EnsureSampleModel(vm);
        vm.ShowWindow = n => main.ShowTool(n);

        async Task ShotOwned(string name, Window w, int? tabIndex = null)
        {
            try
            {
                w.Owner = main;
                w.WindowStartupLocation = WindowStartupLocation.Manual;
                w.Left = 48;
                w.Top = 72;
                w.Show();
                w.Activate();
                await Idle(w);
                if (tabIndex is int ti) SelectTab(w, ti);
                await Idle(w);
                w.UpdateLayout();
                var png = Path.Combine(outDir, name + ".png");
                await WindowCapture.SaveAsync(w, png);
                WriteRow(report, vm, name, w, png);
                w.Close();
            }
            catch (Exception ex)
            {
                report.AppendLine($"{name}\tFAIL\t-\t{ex.GetType().Name}: {ex.Message}");
                vm.AppendLog($"[ui-audit][error] {name}: {ex.Message}");
                try { w.Close(); } catch { }
            }
            await Task.Delay(80);
        }

        async Task ShotTool(string name, string toolKey, Action? prepare = null, int? tabIndex = null)
        {
            try
            {
                main.Tool(toolKey)?.Close();
                prepare?.Invoke();
                var tw = main.ShowTool(toolKey);
                if (tw == null)
                {
                    report.AppendLine($"{name}\tSKIP\t-\t(removed tool {toolKey})");
                    vm.AppendLog($"[ui-audit] {name} SKIP (removed tool {toolKey})");
                    return;
                }
                await Idle(tw);
                if (tabIndex is int ti) SelectTab(tw, ti);
                await Idle(tw);
                tw.UpdateLayout();
                var png = Path.Combine(outDir, name + ".png");
                await WindowCapture.SaveAsync(tw, png);
                WriteRow(report, vm, name, tw, png);
                tw.Close();
            }
            catch (Exception ex)
            {
                report.AppendLine($"{name}\tFAIL\t-\t{ex.GetType().Name}: {ex.Message}");
                vm.AppendLog($"[ui-audit][error] {name}: {ex.Message}");
                try { main.Tool(toolKey)?.Close(); } catch { }
            }
            await Task.Delay(80);
        }

        // 1 New project
        await ShotOwned("01-new-project", new NewProjectWindow { DataContext = NewProjectViewModel.Create() });

        // 2–3 Material
        await ShotTool("02-material-list", "material");
        await ShotOwned("03-material-editor-elastic", new MaterialEditorWindow
        {
            DataContext = MaterialEditorViewModel.Create(plastic: false, ordinal: 1)
        });
        try {
            await ShotOwned("03b-material-editor-hs", new MaterialEditorWindow
            {
                DataContext = MaterialEditorViewModel.CreateHs(1)
            });
        } catch (Exception ex) {
            report.AppendLine($"03b-material-editor-hs\tFAIL\t-\t{ex.Message}");
            vm.AppendLog($"[ui-audit][error] 03b: {ex.Message}");
        }

        // 4–7 Property / editors
        vm.RefreshPropItems();
        await ShotTool("04-property-list", "props");
        await ShotOwned("05-face-prop", new FacePropWindow
        {
            DataContext = FacePropEditorViewModel.Create(vm.Materials.ToList(), 1)
        });
        await ShotOwned("06-line-prop", new LinePropWindow
        {
            DataContext = LinePropEditorViewModel.Create(vm.Materials.ToList())
        });
        await ShotOwned("07-section-editor", new SectionEditorWindow
        {
            DataContext = SectionEditorViewModel.Create(1)
        });

        // 8 Size control
        await ShotOwned("08-size-control", new SizeControlWindow
        {
            DataContext = SizeControlEditorViewModel.Create()
        });

        // 9–10 Mesh 1D / 2D
        await ShotTool("09-mesh-1d", "mesh", () => vm.MeshTool.PrepareOpen("1d", locked: true));
        await ShotTool("10-mesh-2d", "mesh", () => vm.MeshTool.PrepareOpen("2d", locked: true));

        // 11–12 Boundary tabs
        await ShotTool("11-boundary-basic", "boundary",
            () => { vm.BoundDialogMode = "constraint"; vm.AddBoundaryCommand.Execute("fixed"); },
            tabIndex: 0);
        await ShotTool("12-boundary-advanced", "boundary",
            () => { vm.BoundDialogMode = "constraint"; vm.AddBoundaryCommand.Execute("fixed"); },
            tabIndex: 1);
        await ShotTool("12b-boundary-auto", "boundary",
            () => { vm.BoundDialogMode = "constraint"; vm.AddBoundaryCommand.Execute("fixed"); },
            tabIndex: 2);

        // 12c-12d Seepage BC (nodal head / seepage face)
        await ShotTool("12c-boundary-seepage-head", "boundary",
            () => { vm.BoundDialogMode = "nodal_head"; vm.AddSeepageBcCommand.Execute("nodal_head"); },
            tabIndex: 3);
        await ShotTool("12d-boundary-seepage-face", "boundary",
            () => { vm.BoundDialogMode = "seepage_face"; vm.AddSeepageBcCommand.Execute("seepage_face"); },
            tabIndex: 3);

        // 13–18 Loads (Values tab)
        foreach (var (key, type) in new (string, string)[]
                 {
                     ("13-load-point-force", "point_force"),
                     ("14-load-point-moment", "point_moment"),
                     ("15-load-edge-pressure", "edge_pressure"),
                     ("16-load-gravity", "gravity"),
                     ("17-load-body", "body"),
                     ("18-load-prestress", "prestress"),
                 })
        {
            main.Tool("load")?.Close();
            if (type == "gravity")
            {
                vm.AddGravityCommand.Execute(null);
                vm.SelectedLoad = vm.Loads.FirstOrDefault(l => l.Type == "gravity");
                vm.LoadDialogMode = "gravity";
            }
            else
            {
                vm.AddLoadCommand.Execute(type);
                vm.LoadDialogMode = type;
            }
            if (vm.SelectedLoad == null
                || !string.Equals(vm.SelectedLoad.Type, type, StringComparison.OrdinalIgnoreCase))
            {
                report.AppendLine($"{key}\tSKIP\t-\t(gate blocked)");
                vm.AppendLog($"[ui-audit] {key} SKIP (gate)");
                continue;
            }
            var tw = main.ShowTool("load");
            if (tw == null) continue;
            await Idle(tw);
            SelectTab(tw, 1);
            await Idle(tw);
            tw.UpdateLayout();
            var png = Path.Combine(outDir, key + ".png");
            await WindowCapture.SaveAsync(tw, png);
            WriteRow(report, vm, key, tw, png);
            tw.Close();
            await Task.Delay(80);
        }

        // 19 About
        await ShotOwned("19-about", new AboutWindow(MainViewModel.AppVersion, null));

        // 20–24 Other common
        vm.GeometryTool.Prepare("Line", null);
        await ShotTool("20-draw-geom", "draw-geom");
        await ShotTool("21-face", "face");
        await ShotTool("22-split-face", "split-face");
        await ShotTool("24-analysis", "analysis");
        await ShotTool("25-post", "post");
        await ShotTool("26-stage", "stage");
        try { await ShotTool("27-stage-set", "stage-set"); } catch (Exception ex) { report.AppendLine($"27-stage-set\tFAIL\t-\t{ex.Message}"); }
        try {
            var pngMain = Path.Combine(outDir, "00-main-layout.png");
            await WindowCapture.SaveAsync(main, pngMain);
            WriteRow(report, vm, "00-main-layout", main, pngMain);
        } catch (Exception ex) { report.AppendLine($"00-main-layout\tFAIL\t-\t{ex.Message}"); }

        var reportPath = Path.Combine(outDir, "sizes.tsv");
        await File.WriteAllTextAsync(reportPath, report.ToString(), Encoding.UTF8);
        vm.AppendLog($"[ui-audit] done -> {reportPath}");
        if (report.ToString().Contains("\tFAIL\t", StringComparison.Ordinal))
            vm.AppendLog($"[ui-audit][error] {reportPath}");
    }

    static void WriteRow(StringBuilder report, MainViewModel vm, string name, Window w, string png)
    {
        var aw = (int)Math.Round(w.ActualWidth);
        var ah = (int)Math.Round(w.ActualHeight);
        var dw = double.IsNaN(w.Width) ? 0 : (int)Math.Round(w.Width);
        report.AppendLine($"{name}\t{aw}x{ah}\t{dw}\t{png}");
        vm.AppendLog($"[ui-audit] {name} Actual={aw}x{ah} DeclaredW={dw}");
    }

    static async Task Idle(Window w)
    {
        await w.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.Loaded);
        await Task.Delay(350);
        await w.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        await Task.Delay(150);
    }

    static void EnsureSampleModel(MainViewModel vm)
    {
        if (vm.Project == null) return;
        var p = vm.Project;
        if (p.Edges.Count == 0)
        {
            var id = vm.Drawing.Service.AddCurve(p, new Geometry.Curve(new(0, 0), new(10, 0)));
            vm.Drawing.Selection.Add(id);
        }
        StructService.EnsureTemplates(p);
        foreach (var t in p.StructTemplates)
            if (vm.StructTemplates.All(x => x.Id != t.Id)) vm.StructTemplates.Add(t);
        foreach (var s in p.Sections)
            if (vm.Sections.All(x => x.Id != s.Id)) vm.Sections.Add(s);
        if (!p.StructMembers.Any())
        {
            var strut = p.StructTemplates.FirstOrDefault(t => t.Type == "strut")
                        ?? p.StructTemplates.First();
            p.StructMembers.Add(new StructMember
            {
                Id = 1,
                Name = "S1",
                TemplateId = strut.Id,
                EdgesJson = $"[{p.Edges[0].Id}]",
            });
        }
        if (p.Materials.Count == 0)
        {
            p.Materials.Add(new MaterialModel
            {
                Id = 1, Name = "Soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 18
            });
        }
        // Do NOT ApplyEdits here: SyncBack would wipe StructMembers added only on Project.
        if (vm.Materials.Count == 0)
        {
            foreach (var m in p.Materials)
                if (vm.Materials.All(x => x.Id != m.Id)) vm.Materials.Add(m);
        }
        if (vm.Cases.Count == 0 && p.Cases.Count > 0)
        {
            foreach (var c in p.Cases) vm.Cases.Add(c);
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
}





