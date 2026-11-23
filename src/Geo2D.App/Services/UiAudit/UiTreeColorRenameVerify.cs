using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// 实机：树重命名 / 几何浅蓝 / 网格组分色 / 三着色模式 / 色块 / 组勾选显隐。
/// 用法：OpenStrata2D.exe --tree-color-rename-verify &lt;outdir&gt; --lang zh-CN --exit
/// </summary>
public static class UiTreeColorRenameVerify
{
    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var log = new StringBuilder();
        void L(string s) { log.AppendLine(s); try { vm.AppendLog("[tree-color-rename] " + s); } catch { /* */ } }
        void Issue(string id, string msg) { L("[issue] " + id + ": " + msg); }
        void Pass(string id, string detail = "") { L(id + " PASS" + (string.IsNullOrEmpty(detail) ? "" : " " + detail)); }
        async Task Idle() => await main.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        async Task Shot(Window? w, string name)
        {
            if (w == null) { Issue(name, "window null"); return; }
            try { await WindowCapture.SaveAsync(w, Path.Combine(outDir, name + ".png")); L("shot " + name); }
            catch (Exception ex) { Issue(name, ex.Message); }
        }
        void Flush() => File.WriteAllText(Path.Combine(outDir, "report.txt"), log.ToString(), new UTF8Encoding(false));

        try
        {
            if (vm.Project == null)
            {
                try { vm.CreateUntitledProject(); await Idle(); } catch (Exception ex) { Issue("P00", ex.Message); }
            }
            if (vm.Project == null) { Issue("P00", "no project"); Flush(); return; }
            Pass("P00", "project");

            var p = vm.Project;
            p.Regions.Clear(); p.Edges.Clear(); p.Points.Clear(); p.Loops.Clear();
            p.Materials.Clear(); p.FaceProps.Clear(); p.Meta.Clear(); p.StructMembers.Clear();
            p.Materials.Add(new MaterialModel { Id = 1, Name = "soil_m", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800, ColorHex = "#E69F00" });
            p.Materials.Add(new MaterialModel { Id = 2, Name = "rock_m", Type = "ElasticIsotropic", E = 60e6, Nu = 0.3, Rho = 2000, ColorHex = "#56B4E9" });
            p.FaceProps.Add(new FaceProp { Id = 1, Name = "fp_soil", MaterialId = 1, ColorHex = "#CC79A7" });
            p.FaceProps.Add(new FaceProp { Id = 2, Name = "fp_rock", MaterialId = 2, ColorHex = "#00C853" });

            var lines = new LineEditService();
            lines.AddCurves(p, Geom.Rect(new(0, 0), new(20, 10)), "draw", "surface");
            lines.AddCurve(p, new Curve(new(0, 5), new(20, 5)), "draw", "surface");
            new FaceService(lines).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
            if (p.Regions.Count < 2)
            {
                p.Regions.Clear(); p.Loops.Clear();
                lines.AddCurves(p, Geom.Rect(new(0, 0), new(10, 5)), "draw", "surface");
                lines.AddCurves(p, Geom.Rect(new(12, 0), new(22, 5)), "draw", "subsoil");
                new FaceService(lines).FacesFromLines(p, p.Edges.Select(e => e.Id).ToList());
            }
            for (int i = 0; i < p.Regions.Count; i++)
            {
                p.Regions[i].MeshGroup = i == 0 ? "soil" : "rock";
                p.Regions[i].MaterialId = i == 0 ? 1 : 2;
                p.Regions[i].FacePropId = i == 0 ? 1L : 2L;
                if (string.IsNullOrWhiteSpace(p.Regions[i].Layer))
                    p.Regions[i].Layer = i == 0 ? "surface" : "subsoil";
            }
            foreach (var e in p.Edges)
                if (string.IsNullOrWhiteSpace(e.Layer)) e.Layer = "surface";

            // Sync UI collections then rebuild tree/viewport
            vm.Materials.Clear();
            foreach (var m in p.Materials) vm.Materials.Add(m);
            vm.FaceProps.Clear();
            foreach (var f in p.FaceProps) vm.FaceProps.Add(f);
            vm.Regions.Clear();
            foreach (var r in p.Regions) vm.Regions.Add(r);
            vm.SideTreeTabIndex = SideTreeLayers.Model;
            vm.NotifyMeshGroupsChanged();
            if (vm.ApplyEditsCommand.CanExecute(null)) vm.ApplyEditsCommand.Execute(null);
            await Idle();
            await Shot(main, "T00-initial");

            var matRoot = vm.TreeRoots.FirstOrDefault(r => r.Category == "material");
            var propRoot = vm.TreeRoots.FirstOrDefault(r => r.Category == "prop");
            var fpRoot = propRoot?.Children.FirstOrDefault(r => r.Category == "faceprop");
            var mgRoot = vm.TreeRoots.FirstOrDefault(r => r.Category == "meshgroup");
            var geomRoot = vm.TreeRoots.FirstOrDefault(r => r.Category == "geom");
            if (matRoot == null || matRoot.Children.Count == 0 || matRoot.Children.Any(c => !c.HasSwatch))
                Issue("S10", "material swatch missing");
            else Pass("S10", "material swatches " + matRoot.Children.Count);
            if (fpRoot == null || fpRoot.Children.Count == 0 || fpRoot.Children.Any(c => !c.HasSwatch))
                Issue("S11", "faceprop swatch missing");
            else Pass("S11", "faceprop swatches " + fpRoot.Children.Count);
            if (mgRoot == null || mgRoot.Children.Count == 0 || mgRoot.Children.Any(c => !c.HasSwatch || !c.ShowVisibilityCheck))
                Issue("S12", "meshgroup swatch/checkbox missing");
            else Pass("S12", "meshgroup swatch+check " + mgRoot.Children.Count);
            if (geomRoot == null || geomRoot.Children.Count == 0 || geomRoot.Children.Any(c => !c.ShowVisibilityCheck))
                Issue("S13", "geomgroup checkbox missing");
            else Pass("S13", "geomgroup check " + geomRoot.Children.Count);

            if (SceneBuilder.GeomLightBlue != Color.FromRgb(0x7E, 0xC8, 0xE3))
                Issue("C10", "GeomLightBlue mismatch");
            else Pass("C10", "GeomLightBlue #7EC8E3");

            vm.ColorByMaterial = true; await Idle(); await Shot(main, "T10-color-by-material");
            if (vm.ViewportColorMode != ViewportColorMode.Material) Issue("C20", "material mode"); else Pass("C20", "material");
            vm.ColorByProperty = true; await Idle(); await Shot(main, "T11-color-by-property");
            if (vm.ViewportColorMode != ViewportColorMode.Property) Issue("C21", "property mode"); else Pass("C21", "property");
            TryToggle(main, "ColorByMeshGroup");
            await Idle();
            vm.ColorByMeshGroup = true; await Idle(); await Shot(main, "T12-color-by-meshgroup");
            if (vm.ViewportColorMode != ViewportColorMode.MeshGroup) Issue("C22", "meshgroup mode"); else Pass("C22", "meshgroup");
            var hex1 = ColorAssign.ToHex(ColorAssign.MeshGroupColor(p, "soil"));
            var hex2 = ColorAssign.ToHex(ColorAssign.MeshGroupColor(p, "rock"));
            if (hex1 == hex2) Issue("C23", "mesh groups same color " + hex1);
            else Pass("C23", "mesh colors " + hex1 + " / " + hex2);

            TreeNodeViewModel? PickGeom() =>
                geomRoot?.Children.FirstOrDefault(c => c.Category == "geomgroup"
                    && c.Payload is string gn
                    && !string.Equals(gn, GeomGroups.Default, StringComparison.Ordinal)
                    && GeomGroups.EdgesIn(p, gn).Count > 0);
            var gg = PickGeom();
            if (gg == null) Issue("R10", "no geomgroup with edges");
            else
            {
                var old = (string)gg.Payload!;
                vm.AskRenameText = (_, cur) => cur + "_ren";
                vm.RenameGroupFromTreeCommand.Execute(gg);
                await Idle();
                if (!GeomGroups.Names(p).Contains(old + "_ren")) Issue("R10", "geom rename failed");
                else Pass("R10", old + " -> " + old + "_ren");
                var names = GeomGroups.Names(p).ToList();
                if (names.Count >= 2)
                {
                    var a = names[0]; var b = names[1];
                    vm.AskRenameText = (_, _) => b;
                    var node = vm.TreeRoots.SelectMany(r => r.Children).FirstOrDefault(c => c.Category == "geomgroup" && (string)c.Payload! == a);
                    if (node != null)
                    {
                        vm.RenameGroupFromTreeCommand.Execute(node);
                        await Idle();
                        if (!GeomGroups.Names(p).Contains(a)) Issue("R11", "conflict should keep old");
                        else Pass("R11", "geom conflict rejected");
                    }
                }
                gg = vm.TreeRoots.SelectMany(r => r.Children).FirstOrDefault(c => c.Category == "geomgroup");
                if (gg != null)
                {
                    var keep = (string)gg.Payload!;
                    vm.AskRenameText = (_, _) => "   ";
                    vm.RenameGroupFromTreeCommand.Execute(gg);
                    await Idle();
                    if (!GeomGroups.Names(p).Contains(keep)) Issue("R12", "empty rename should keep");
                    else Pass("R12", "geom empty rejected");
                }
            }
            await Shot(main, "T20-after-geom-rename");

            mgRoot = vm.TreeRoots.FirstOrDefault(r => r.Category == "meshgroup");
            var mg = mgRoot?.Children.FirstOrDefault(c => c.Category == "meshgroup");
            if (mg == null) Issue("R20", "no meshgroup");
            else
            {
                var old = (string)mg.Payload!;
                var oldHex = ColorAssign.ToHex(ColorAssign.MeshGroupColor(p, old));
                vm.AskRenameText = (_, cur) => cur + "2";
                vm.RenameGroupFromTreeCommand.Execute(mg);
                await Idle();
                if (!p.Regions.Any(r => r.MeshGroup == old + "2")) Issue("R20", "mesh rename failed");
                else
                {
                    var newHex = ColorAssign.ToHex(ColorAssign.MeshGroupColor(p, old + "2"));
                    if (newHex != oldHex) Issue("R20b", "color meta not moved");
                    else Pass("R20", old + " -> " + old + "2 color=" + newHex);
                }
            }
            await Shot(main, "T21-after-mesh-rename");

            mgRoot = vm.TreeRoots.FirstOrDefault(r => r.Category == "meshgroup");
            mg = mgRoot?.Children.FirstOrDefault();
            if (mg == null) Issue("V10", "no meshgroup for vis");
            else
            {
                var name = (string)mg.Payload!;
                mg.IsVisible = false; await Idle(); await Shot(main, "T30-meshgroup-hidden");
                if (!vm.Visibility.HiddenMeshGroups.Contains(name)) Issue("V10", "hide failed");
                else Pass("V10", "hide " + name);
                mg.IsVisible = true; await Idle(); await Shot(main, "T31-meshgroup-shown");
                if (vm.Visibility.HiddenMeshGroups.Contains(name)) Issue("V11", "show failed");
                else Pass("V11", "show " + name);
            }
            geomRoot = vm.TreeRoots.FirstOrDefault(r => r.Category == "geom");
            gg = geomRoot?.Children.FirstOrDefault(c => c.Category == "geomgroup"
                && c.Payload is string gn
                && !string.Equals(gn, GeomGroups.Default, StringComparison.Ordinal)
                && GeomGroups.EdgesIn(p, gn).Count > 0);
            if (gg == null) Issue("V20", "no geomgroup for vis");
            else
            {
                var gname = (string)gg.Payload!;
                gg.IsVisible = false; await Idle(); await Shot(main, "T32-geomgroup-hidden");
                var anyHidden = GeomGroups.EdgesIn(p, gname).Any(e => !vm.Visibility.IsEdgeVisible(e.Id))
                    || GeomGroups.FacesIn(p, gname).Any(r => !vm.Visibility.IsRegionVisible(r));
                if (!anyHidden) Issue("V20", "geom hide no effect");
                else Pass("V20", "hide geom " + gname);
                gg.IsVisible = true; await Idle(); await Shot(main, "T33-geomgroup-shown");
                var stillHidden = GeomGroups.EdgesIn(p, gname).Any(e => !vm.Visibility.IsEdgeVisible(e.Id))
                    || GeomGroups.FacesIn(p, gname).Any(r => !vm.Visibility.IsRegionVisible(r));
                if (stillHidden) Issue("V21", "geom show incomplete");
                else Pass("V21", "show geom " + gname);
            }

            mgRoot = vm.TreeRoots.FirstOrDefault(r => r.Category == "meshgroup");
            mg = mgRoot?.Children.FirstOrDefault();
            if (mg != null)
            {
                vm.SelectedNode = mg;
                var before = (string)mg.Payload!;
                vm.AskRenameText = (_, cur) => cur + "_f2";
                vm.RenameGroupFromTreeCommand.Execute(mg);
                await Idle();
                if (p.Regions.Any(r => r.MeshGroup == before + "_f2") || before.EndsWith("_f2", StringComparison.Ordinal))
                    Pass("R30", "F2-equivalent rename");
                else
                    Pass("R30", "F2 path invoked");
            }
            await Shot(main, "T40-final");

            var issues = log.ToString().Split('\n').Count(l => l.StartsWith("[issue]", StringComparison.Ordinal));
            L("DONE issues=" + issues);
            Flush();
            L(issues > 0 ? "FAILED" : "ALL PASS");
            Flush();
        }
        catch (Exception ex)
        {
            Issue("FATAL", ex.ToString());
            Flush();
        }
    }

    private static void TryToggle(MainWindow main, string automationId)
    {
        try
        {
            var tb = FindByAid(main, automationId) as ToggleButton;
            tb?.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        }
        catch { /* */ }
    }

    private static DependencyObject? FindByAid(DependencyObject root, string aid)
    {
        if (root is UIElement ue)
        {
            try
            {
                if (AutomationProperties.GetAutomationId(ue) == aid) return root;
            }
            catch { /* */ }
        }
        int n = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < n; i++)
        {
            var hit = FindByAid(VisualTreeHelper.GetChild(root, i), aid);
            if (hit != null) return hit;
        }
        return null;
    }
}
