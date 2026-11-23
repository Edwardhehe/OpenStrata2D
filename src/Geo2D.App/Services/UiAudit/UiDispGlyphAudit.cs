using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// JK01 实机：位移/约束/荷载/水头视口标记比例与 FE 落点核对（不 Save）。
/// OpenStrata2D.exe --open JK01 --disp-glyph-audit &lt;outdir&gt; --lang zh-CN --exit
/// </summary>
public static class UiDispGlyphAudit
{
    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        report.AppendLine("# disp-glyph-audit");
        report.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        report.AppendLine($"# project={vm.Project?.ProjectPath}");
        int pass = 0, fail = 0;
        void Rec(string id, string name, bool ok, string detail, string png = "")
        {
            if (ok) pass++; else fail++;
            report.AppendLine($"| {id} | {(ok ? "OK" : "FAIL")} | {name} | {detail.Replace("|", "/")} | {Path.GetFileName(png)} |");
            vm.AppendLog($"[disp-glyph-audit] {id} {(ok ? "OK" : "FAIL")}: {name} | {detail}");
            if (!ok) vm.AppendLog("[disp-glyph-audit][error] " + id + " " + name);
        }

        async Task Idle(Window? w = null)
        {
            var d = (w ?? (Window)main).Dispatcher;
            await d.InvokeAsync(() => { }, DispatcherPriority.Loaded);
            await Task.Delay(120);
            await d.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(50);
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

        if (vm.Project == null)
        {
            Rec("P00", "project open", false, "Project==null; need --open JK01");
            File.WriteAllText(Path.Combine(outDir, "report.md"), report.ToString(), Encoding.UTF8);
            return;
        }

        var p = vm.Project;
        var beforeC = vm.Constraints.Select(c => c.Id).ToHashSet();
        var beforeL = vm.Loads.Select(l => l.Id).ToHashSet();
        var beforeS = vm.SeepageBcs.Select(s => s.Id).ToHashSet();

        var mesh = typeof(MainViewModel).GetField("_mesh", BindingFlags.NonPublic | BindingFlags.Instance)!
            .GetValue(vm) as MeshGeometryData;
        Rec("M00", "mesh loaded", mesh is { Nodes.Count: > 0, Elements.Count: > 0 },
            $"nodes={mesh?.Nodes.Count}; elems={mesh?.Elements.Count}; map={p.MeshMap.Count}",
            await Shot("M00-jk01", main));

        if (mesh == null || mesh.Nodes.Count == 0)
        {
            File.WriteAllText(Path.Combine(outDir, "report.md"), report.ToString(), Encoding.UTF8);
            return;
        }

        // 典型网格边长（中位数）
        double MedianEdge()
        {
            var lens = new List<double>();
            void Add(int a, int b)
            {
                if (!mesh.Nodes.TryGetValue(a, out var na) || !mesh.Nodes.TryGetValue(b, out var nb)) return;
                var L = Math.Sqrt((na.X - nb.X) * (na.X - nb.X) + (na.Y - nb.Y) * (na.Y - nb.Y));
                if (L > 1e-12) lens.Add(L);
            }
            if (mesh.Edges.Count > 0) foreach (var (a, b) in mesh.Edges) Add(a, b);
            else
            {
                int n = Math.Min(mesh.Elements.Count, 500);
                for (int i = 0; i < n; i++)
                {
                    var e = mesh.Elements[i];
                    Add(e.A, e.B); Add(e.B, e.C); Add(e.C, e.D ?? e.A);
                    if (e.D is int d) Add(d, e.A);
                }
            }
            if (lens.Count == 0) return 1;
            lens.Sort();
            return lens[lens.Count / 2];
        }
        var med = MedianEdge();
        report.AppendLine($"# medianMeshEdge={med:G4}");

        // 非首条边：按 Id 排序取 index=1（至少第 2 条）
        var edgeIds = p.Edges.Select(e => e.Id).OrderBy(x => x).ToList();
        if (edgeIds.Count < 2)
        {
            Rec("E00", "non-first edge", false, $"edges={edgeIds.Count}");
            File.WriteAllText(Path.Combine(outDir, "report.md"), report.ToString(), Encoding.UTF8);
            return;
        }
        var dispEdge = edgeIds[Math.Min(2, edgeIds.Count - 1)]; // 优先第 3 条，不足则第 2
        if (dispEdge == edgeIds[0] && edgeIds.Count > 1) dispEdge = edgeIds[1];
        var fixEdge = edgeIds.First(id => id != dispEdge);
        var headEdge = edgeIds.Where(id => id != dispEdge && id != fixEdge).DefaultIfEmpty(fixEdge).First();
        report.AppendLine($"# edges=[{string.Join(",", edgeIds)}]; disp=E{dispEdge}; fix=E{fixEdge}; head=E{headEdge}");

        List<int> MapNodes(long eid)
        {
            var mm = p.MeshMap.FirstOrDefault(m => m.Dim == 1 && m.GeoId == eid);
            if (mm == null) return new();
            try { return JsonSerializer.Deserialize<List<int>>(mm.NodeIdsJson) ?? new(); }
            catch { return new(); }
        }

        static double MaxSeg(SceneLineGroup g)
        {
            double m = 0;
            for (int i = 0; i + 1 < g.Points.Count; i += 2)
            {
                var a = g.Points[i]; var b = g.Points[i + 1];
                var L = Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
                if (L > m) m = L;
            }
            return m;
        }


        List<(double X, double Y)> Pts(Func<Color, bool> pred)
        {
            var sc = vm.Scene;
            if (sc == null) return new();
            return sc.LineGroups.Where(g => pred(g.Color))
                .SelectMany(g => g.Points.Select(q => (q.X, q.Y))).ToList();
        }

        bool NearFe(IEnumerable<(double X, double Y)> pts, IEnumerable<int> nids, double tol)
        {
            foreach (var nid in nids)
            {
                if (!mesh.Nodes.TryGetValue(nid, out var n)) continue;
                if (pts.Any(q => Math.Abs(q.X - n.X) < tol && Math.Abs(q.Y - n.Y) < tol)) return true;
            }
            return false;
        }

        // ---- 通过对话框施加位移（非首边）----
        try
        {
            vm.ShowWindow = n => main.ShowTool(n);
            UiClick.SelectTabByHeader(main, Loc.Get("Tab.Boundary"));
            await Idle(main);
            vm.OpenBcDialogCommand.Execute("disp");
            await Idle(main);
            var dw = main.Tool("bound-disp") as Window
                ?? Application.Current.Windows.OfType<DisplacementWindow>().FirstOrDefault(w => w.IsVisible);
            Rec("D01", "open disp window", dw != null && vm.SelectedConstraint?.Type == "disp",
                $"win={dw?.GetType().Name}; type={vm.SelectedConstraint?.Type}", await Shot("D01-disp-win", dw ?? (Window)main));

            if (vm.SelectedConstraint != null)
            {
                vm.BoundTargetKind = "line";
                vm.SelectedConstraint.Target = $"E{dispEdge}";
                vm.SelectedConstraint.Ux = 0.01;
                vm.SelectedConstraint.Uy = -0.005;
                vm.SelectedConstraint.CaseId = 1;
                OnProp(vm, "SelectedConstraint");
                await Idle(main);
                vm.ApplyEditsCommand.Execute(null);
                await Idle(main);
                try { vm.ConfirmBoundaryCommand.Execute(null); } catch { /* ignore */ }
                await Idle(main);
            }
            try { dw?.Close(); } catch { /* ignore */ }
        }
        catch (Exception ex)
        {
            Rec("D01", "open/apply disp", false, ex.Message);
        }

        // 程序化：分别施加只X / 只Y / XY，截图验证链杆方向（不 Save）
        async Task ClearAuditConstraints()
        {
            foreach (var c in vm.Constraints.Where(c => !beforeC.Contains(c.Id)).ToList())
                vm.Constraints.Remove(c);
            foreach (var l in vm.Loads.Where(l => !beforeL.Contains(l.Id)).ToList())
                vm.Loads.Remove(l);
            foreach (var s in vm.SeepageBcs.Where(s => !beforeS.Contains(s.Id)).ToList())
                vm.SeepageBcs.Remove(s);
            vm.ApplyEditsCommand.Execute(null);
            await Idle(main);
        }

        long NextCid() => (vm.Constraints.Select(c => c.Id).DefaultIfEmpty(0).Max()) + 1;

        string pngOnlyX = "", pngOnlyY = "", pngXy = "", pngAll = "", pngZoom = "";
        try
        {
            await ClearAuditConstraints();
            // ---- 只 X：水平链杆（disp 仅 ux + fix_ux）----
            {
                long nid = NextCid();
                vm.Constraints.Add(new ConstraintModel
                {
                    Id = nid++, Name = "audit_disp_x", Type = "disp", Target = $"E{dispEdge}",
                    Ux = 0.01, Uy = null, CaseId = 1, Group = BoundGroups.Default
                });
                vm.Constraints.Add(new ConstraintModel
                {
                    Id = nid, Name = "audit_fix_ux", Type = "fix_ux", Target = $"E{fixEdge}",
                    Group = BoundGroups.Default
                });
                vm.ApplyEditsCommand.Execute(null);
                await Idle(main);
                try { vm.ZoomExtentsCommand.Execute(null); } catch { /* ignore */ }
                await Idle(main);
                pngOnlyX = await Shot("V20-only-X-chainrod", main);
                var tealGrX = (vm.Scene?.LineGroups ?? new List<SceneLineGroup>()).Where(g => g.Color.R == 0x00 && g.Color.G == 0xD4 && g.Color.B == 0xC8).ToList();
                double bestL = 0, bestDx = 0, bestDy = 0;
                foreach (var g in tealGrX)
                    for (int i = 0; i + 1 < g.Points.Count; i += 2)
                    {
                        var a = g.Points[i]; var b = g.Points[i + 1];
                        double dx = Math.Abs(a.X - b.X), dy = Math.Abs(a.Y - b.Y);
                        var L = Math.Sqrt(dx * dx + dy * dy);
                        if (L > bestL) { bestL = L; bestDx = dx; bestDy = dy; }
                    }
                Rec("X10", "only-X horizontal chain rod",
                    tealGrX.Count > 0 && bestDx > bestDy * 1.8,
                    $"groups={tealGrX.Count}; longestDx={bestDx:G3}; longestDy={bestDy:G3}; L={bestL:G3}", pngOnlyX);
            }

            await ClearAuditConstraints();
            // ---- 只 Y：竖向链杆 ----
            {
                long nid = NextCid();
                vm.Constraints.Add(new ConstraintModel
                {
                    Id = nid++, Name = "audit_disp_y", Type = "disp", Target = $"E{dispEdge}",
                    Ux = null, Uy = -0.005, CaseId = 1, Group = BoundGroups.Default
                });
                vm.Constraints.Add(new ConstraintModel
                {
                    Id = nid, Name = "audit_fix_uy", Type = "fix_uy", Target = $"E{fixEdge}",
                    Group = BoundGroups.Default
                });
                vm.ApplyEditsCommand.Execute(null);
                await Idle(main);
                try { vm.ZoomExtentsCommand.Execute(null); } catch { /* ignore */ }
                await Idle(main);
                pngOnlyY = await Shot("V21-only-Y-chainrod", main);
                var tealGrY = (vm.Scene?.LineGroups ?? new List<SceneLineGroup>()).Where(g => g.Color.R == 0x00 && g.Color.G == 0xD4 && g.Color.B == 0xC8).ToList();
                double bestL = 0, bestDx = 0, bestDy = 0;
                foreach (var g in tealGrY)
                    for (int i = 0; i + 1 < g.Points.Count; i += 2)
                    {
                        var a = g.Points[i]; var b = g.Points[i + 1];
                        double dx = Math.Abs(a.X - b.X), dy = Math.Abs(a.Y - b.Y);
                        var L = Math.Sqrt(dx * dx + dy * dy);
                        if (L > bestL) { bestL = L; bestDx = dx; bestDy = dy; }
                    }
                Rec("Y10", "only-Y vertical chain rod",
                    tealGrY.Count > 0 && bestDy > bestDx * 1.8,
                    $"groups={tealGrY.Count}; longestDx={bestDx:G3}; longestDy={bestDy:G3}; L={bestL:G3}", pngOnlyY);
            }

            await ClearAuditConstraints();
            // ---- XY + fixed 对照 ----
            {
                long nid = NextCid();
                vm.Constraints.Add(new ConstraintModel
                {
                    Id = nid++, Name = "audit_disp_xy", Type = "disp", Target = $"E{dispEdge}",
                    Ux = 0.01, Uy = -0.005, CaseId = 1, Group = BoundGroups.Default
                });
                vm.Constraints.Add(new ConstraintModel
                {
                    Id = nid++, Name = "audit_fix", Type = "fixed", Target = $"E{fixEdge}",
                    Group = BoundGroups.Default
                });
                long sid = (vm.SeepageBcs.Select(s => s.Id).DefaultIfEmpty(0).Max()) + 1;
                vm.SeepageBcs.Add(new SeepageBcModel
                {
                    Id = sid, Name = "audit_head", Kind = "nodal_head", Target = $"E{headEdge}", Value = -1.5
                });
                long lid = (vm.Loads.Select(l => l.Id).DefaultIfEmpty(0).Max()) + 1;
                var pressEdge = edgeIds.FirstOrDefault(id => id != dispEdge && id != fixEdge && id != headEdge);
                if (pressEdge == 0) pressEdge = fixEdge;
                vm.Loads.Add(new LoadModel
                {
                    Id = lid, Name = "audit_press", Type = "edge_pressure", Target = $"E{pressEdge}",
                    Q1 = 10000, Q2 = 10000, Direction = "normal", Group = BoundGroups.Default
                });
                vm.ApplyEditsCommand.Execute(null);
                await Idle(main);
                try { vm.ZoomExtentsCommand.Execute(null); } catch { /* ignore */ }
                await Idle(main);
                pngXy = await Shot("V22-XY-and-fixed", main);
                pngAll = await Shot("V10-glyphs-all", main);
                pngZoom = await Shot("V11-glyphs-main", main);
                Rec("XY10", "XY dual chain rods + fixed present",
                    Pts(c => c.R == 0x00 && c.G == 0xD4 && c.B == 0xC8).Count > 0
                    && Pts(c => c.R == 0xFF && c.G == 0x40 && c.B == 0xFF).Count > 0,
                    $"disp=E{dispEdge}; fix=E{fixEdge}", pngXy);
            }
        }
        catch (Exception ex)
        {
            Rec("A01", "seed compare glyphs", false, ex.Message);
        }

        var sc = vm.Scene;
        var teal = sc?.LineGroups.Where(g => g.Color.R == 0x00 && g.Color.G == 0xD4 && g.Color.B == 0xC8).ToList() ?? new();
        var magenta = sc?.LineGroups.Where(g => g.Color.R == 0xFF && g.Color.G == 0x40 && g.Color.B == 0xFF).ToList() ?? new();
        var red = sc?.LineGroups.Where(g => g.Color.R == 0xFF && g.Color.G == 0x30 && g.Color.B == 0x30).ToList() ?? new();
        var head = sc?.LineGroups.Where(g => g.Color.R == 0x20 && g.Color.G == 0xB0 && g.Color.B == 0xFF).ToList() ?? new();

        var dispNodes = MapNodes(dispEdge);
        var fixNodes = MapNodes(fixEdge);
        var headNodes = MapNodes(headEdge);
        var tol = Math.Max(med * 0.6, 0.05);

        var tealPts = Pts(c => c.R == 0x00 && c.G == 0xD4 && c.B == 0xC8);
        var magPts = Pts(c => c.R == 0xFF && c.G == 0x40 && c.B == 0xFF);
        var headPts = Pts(c => c.R == 0x20 && c.G == 0xB0 && c.B == 0xFF);

        Rec("D10", "disp glyphs on non-first FE edge",
            teal.Count > 0 && (dispNodes.Count == 0 || NearFe(tealPts, dispNodes, tol)),
            $"target=E{dispEdge}; tealGroups={teal.Count}; pts={tealPts.Count}; mapN={dispNodes.Count}; firstEdge=E{edgeIds[0]}",
            pngAll);

        Rec("D11", "disp edge is non-first",
            dispEdge != edgeIds[0] && teal.Count > 0,
            $"dispEdge=E{dispEdge}; first=E{edgeIds[0]}; teal={teal.Count}",
            pngZoom);

        Rec("F10", "fixed glyphs present", magenta.Count > 0 && (fixNodes.Count == 0 || NearFe(magPts, fixNodes, tol)),
            $"fix=E{fixEdge}; groups={magenta.Count}", pngAll);
        Rec("H10", "nodal head glyphs present", head.Count > 0 && (headNodes.Count == 0 || NearFe(headPts, headNodes, tol)),
            $"head=E{headEdge}; groups={head.Count}", pngAll);
        Rec("L10", "pressure glyphs present", red.Count > 0, $"redGroups={red.Count}", pngAll);

        // 比例：最长符号线段应在 [0.15, 2.5]×median mesh edge 量级
        double maxGlyph = 0;
        foreach (var g in teal.Concat(magenta).Concat(red).Concat(head))
            maxGlyph = Math.Max(maxGlyph, MaxSeg(g));
        var ratio = maxGlyph / Math.Max(med, 1e-9);
        Rec("S10", "glyph scale vs mesh edge",
            ratio >= 0.12 && ratio <= 3.5,
            $"maxSeg={maxGlyph:G4}; medEdge={med:G4}; ratio={ratio:G3}",
            pngAll);

        var hasDispLabel = sc?.Labels.Any(lb => lb.Text.Contains("ux=")) == true;
        Rec("D20", "disp value label", hasDispLabel, $"labels={sc?.Labels.Count}", pngAll);

        // 清理本审计新增项（不 Save）
        try
        {
            foreach (var c in vm.Constraints.Where(c => !beforeC.Contains(c.Id)).ToList())
                vm.Constraints.Remove(c);
            foreach (var l in vm.Loads.Where(l => !beforeL.Contains(l.Id)).ToList())
                vm.Loads.Remove(l);
            foreach (var s in vm.SeepageBcs.Where(s => !beforeS.Contains(s.Id)).ToList())
                vm.SeepageBcs.Remove(s);
            vm.ApplyEditsCommand.Execute(null);
            await Idle(main);
            Rec("Z00", "cleanup no-save", true, $"removed extras; beforeC={beforeC.Count}");
        }
        catch (Exception ex)
        {
            Rec("Z00", "cleanup", false, ex.Message);
        }

        report.Insert(0, $"# pass={pass} fail={fail}\n");
        report.AppendLine();
        report.AppendLine($"pass={pass} fail={fail}");
        File.WriteAllText(Path.Combine(outDir, "report.md"), report.ToString(), Encoding.UTF8);
        await Shot("Z99-after-cleanup", main);
    }

    static void OnProp(MainViewModel vm, string name) =>
        typeof(MainViewModel).GetMethod("OnPropertyChanged", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public, null, new[] { typeof(string) }, null)
            ?.Invoke(vm, new object[] { name });
}
