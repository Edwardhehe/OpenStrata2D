using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// 分析工况下拉四类型实机冒烟：在「分析」窗口真实下拉选择 静力 / 施工阶段(K0 + 阶段末 SRM) / 边坡稳定(SRM) / 特征值 / 稳态渗流，
/// 点击「求解」按钮（UI Automation Invoke），等待 OpenSees 求解结束，校核 result.json 与结果摘要并截图。
/// 用法：OpenStrata2D.exe --analysis-types-smoke &lt;outdir&gt; --lang zh-CN --exit
/// </summary>
public static class UiAnalysisTypesSmoke
{
    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var log = new StringBuilder();
        int nPass = 0, nFail = 0;
        void L(string s) { log.AppendLine(s); try { vm.AppendLog("[analysis-types-smoke] " + s); } catch { } }
        void Chk(string id, bool ok, string detail = "") { if (ok) nPass++; else nFail++; L((ok ? "[PASS] " : "[FAIL] ") + id + (detail.Length > 0 ? "  " + detail : "")); }
        async Task Idle() => await main.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        async Task Shot(Window? w, string name)
        {
            if (w == null) return;
            try { await WindowCapture.SaveAsync(w, Path.Combine(outDir, name + ".png")); } catch (Exception ex) { L("shot " + name + " " + ex.Message); }
        }
        void Flush() => File.WriteAllText(Path.Combine(outDir, "report.txt"), log.ToString() + $"\nPASS={nPass} FAIL={nFail}\n", new UTF8Encoding(false));

        static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var c = VisualTreeHelper.GetChild(root, i);
                if (c is T t) yield return t;
                foreach (var x in Find<T>(c)) yield return x;
            }
        }

        async Task<JsonElement?> RunCase(string key, string tag, Action<ProjectData> prep, Action? afterSelect = null)
        {
            var dir = Path.Combine(outDir, "proj_" + tag);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            prep(null!);
            await Idle();
            var aw = main.ShowTool("analysis") as AnalysisWindow;
            await Idle(); await Task.Delay(200); await Idle();
            Chk(tag + " analysis window open", aw != null);
            if (aw == null) return null;
            var combo = Find<ComboBox>(aw).FirstOrDefault(c => c.ItemsSource == vm.SolutionTypeChoices);
            Chk(tag + " solution-type combo found", combo != null);
            if (combo == null) return null;
            var item = vm.SolutionTypeChoices.First(c => c.Key == key);
            combo.IsDropDownOpen = true; await Idle();
            combo.SelectedItem = item; combo.IsDropDownOpen = false; await Idle();
            Chk(tag + " combo -> " + key, vm.SolutionTypeChoice.Key == key, vm.SolutionTypeChoice.Key);
            afterSelect?.Invoke();
            await Idle();
            await Shot(aw, tag + "-01-analysis");
            var solveText = Loc.Get("Rib.Solve");
            var btn = Find<Button>(aw).FirstOrDefault(b => (b.Content as string) == solveText);
            Chk(tag + " solve button enabled", btn != null && btn.IsEnabled);
            if (btn == null) return null;
            var t0 = DateTime.Now;
            (new ButtonAutomationPeer(btn).GetPattern(PatternInterface.Invoke) as IInvokeProvider)!.Invoke();
            await Task.Delay(300);
            while (vm.IsBusy && (DateTime.Now - t0).TotalSeconds < 600) { await Task.Delay(250); }
            await Idle(); await Task.Delay(300); await Idle();
            L($"{tag} solved in {(DateTime.Now - t0).TotalSeconds:F1}s; status={vm.StatusText}; result={vm.ResultText.Replace("\n", " | ")}");
            await Shot(aw, tag + "-02-after");
            await Shot(main, tag + "-03-main");
            var rj = Path.Combine(vm.Project!.ProjectPath, "results", "result.json");
            Chk(tag + " result.json", File.Exists(rj) && File.GetLastWriteTime(rj) >= t0.AddSeconds(-1));
            if (!File.Exists(rj)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(rj));
            return doc.RootElement.Clone();
        }

        try
        {
            // A 静力
            var r = await RunCase("static", "A-static", _ => vm.CreateRectGravityProject(Path.Combine(outDir, "proj_A-static")));
            Chk("A static: uy summary", r != null && r.Value.TryGetProperty("uy_surface_mm", out _) && vm.ResultText.Length > 0, vm.ResultText.Split('\n')[0]);

            // B 施工阶段：K0 + 阶段末 SRM
            r = await RunCase("staged", "B-staged-k0-srm", _ =>
            {
                vm.CreateRectGravityProject(Path.Combine(outDir, "proj_B-staged-k0-srm"));
                var m = vm.Project!.Materials[0];
                m.Type = "MohrCoulomb"; m.C = 20e3; m.Phi = 30; m.Psi = 0; m.K0 = 0.6;
            }, () =>
            {
                vm.StageInitMethod = "k0";
                vm.Stages.Add(new StageModel { Id = vm.NextStageId(), Name = "init+SRM", Seq = 0, Srm = true, StageSetId = vm.SelectedStageSetId });
                vm.SrmResolution = "0.05"; vm.SrmFactorIncrement = "0.5";
            });
            if (r is JsonElement b)
            {
                Chk("B analysis=staged", b.GetProperty("analysis").GetString() == "staged");
                Chk("B init_impl=k0-initstrain", b.TryGetProperty("init_impl", out var ii) && ii.GetString() == "k0-initstrain", b.TryGetProperty("init_impl", out var i2) ? i2.GetString() ?? "" : "-");
                var sc = b.TryGetProperty("srm_coupled", out var s) ? s : default;
                Chk("B stage-end SRM Fs written", sc.ValueKind == JsonValueKind.Array && sc.GetArrayLength() == 1 && sc[0].TryGetProperty("Fs", out var f) && f.ValueKind == JsonValueKind.Number);
                Chk("B summary shows K0 InitStrain + Fs", vm.ResultText.Contains("InitStrain") && vm.ResultText.Contains("Fs"), "");
            }

            // C 边坡稳定 SRM（产品 Tcl 后端）
            r = await RunCase("srm", "C-srm", _ =>
            {
                vm.CreateCaseProject("layered_slope", Path.Combine(outDir, "proj_C-srm"));
                foreach (var m in vm.Project!.Materials) { m.Type = "MohrCoulomb"; m.C = 15e3; m.Phi = 25; m.Psi = 0; }
            }, () => { vm.SrmResolution = "0.05"; vm.SrmFactorIncrement = "0.1"; vm.SrmInitialFactor = "1"; });
            if (r is JsonElement c)
            {
                Chk("C analysis=srm", c.GetProperty("analysis").GetString() == "srm");
                Chk("C backend=tcl", c.TryGetProperty("backend", out var bk) && bk.GetString() == "tcl");
                Chk("C Fs number", c.TryGetProperty("Fs", out var fs) && fs.ValueKind == JsonValueKind.Number, c.TryGetProperty("Fs", out var fs2) ? fs2.ToString() : "-");
            }

            // D 稳态渗流（无施工阶段组）
            r = await RunCase("seepage", "D-seepage", _ =>
            {
                vm.CreateCaseProject("layered_flat_diff", Path.Combine(outDir, "proj_D-seepage"));
                foreach (var m in vm.Project!.Materials) m.Permeability = 1e-5;
                var regs = vm.Project.Regions.OrderBy(x => x.Id).ToList();
                regs[0].WaterTableY = -3.0; regs[^1].WaterTableY = -1.0;
            });
            if (r is JsonElement d)
            {
                Chk("D analysis=seepage", d.GetProperty("analysis").GetString() == "seepage");
                Chk("D no stage group needed", vm.Project!.Stages.Count == 0, "stages=" + vm.Project.Stages.Count);
                Chk("D converged + backend opensees", d.TryGetProperty("converged", out var cv) && cv.ValueKind == JsonValueKind.True && d.GetProperty("backend").GetString() == "opensees");
                var hmin = d.GetProperty("h_min_m").GetDouble(); var hmax = d.GetProperty("h_max_m").GetDouble();
                Chk("D head range [-3,-1]", Math.Abs(hmin + 3) < 1e-6 && Math.Abs(hmax + 1) < 1e-6, $"[{hmin},{hmax}]");
                Chk("D summary text", vm.ResultText.Contains("OpenSees"), vm.ResultText.Split('\n')[0]);
                Chk("D mode persisted", vm.Project.AnalysisMode == "seepage", vm.Project.AnalysisMode);
            }

            // E/F 含结构单元（摩尔-库仑土 + 层间钢筋土钉 Truss）：SRM 与施工阶段末 SRM 均应走 Tcl（不回退 OpenSeesPy）
            void PrepStruct(string dir)
            {
                vm.CreateCaseProject("layered_slope", dir);
                foreach (var m in vm.Project!.Materials) { m.Type = "MohrCoulomb"; m.C = 15e3; m.Phi = 25; m.Psi = 0; }
                var pts = vm.Project.Points.ToDictionary(q => q.Id);
                var e0 = vm.Project.Edges.First(e => e.Kind == "line" && pts.ContainsKey(e.StartId) && pts.ContainsKey(e.EndId)
                    && Math.Abs(pts[e.StartId].Y + 10) < 1e-9 && Math.Abs(pts[e.EndId].Y + 10) < 1e-9
                    && Math.Abs(pts[e.StartId].X - pts[e.EndId].X) > 1e-6
                    && Math.Min(pts[e.StartId].X, pts[e.EndId].X) > -1e-9 && Math.Max(pts[e.StartId].X, pts[e.EndId].X) < 40 + 1e-9).Id;
                var tpl = new StructTemplate { Id = 901, Name = "nail_smoke", Type = "strut", Element = "truss", E = 200e9, A = 4.9e-4, Spacing = 1.0 };
                if (vm.StructTemplates.All(x => x.Id != tpl.Id)) vm.StructTemplates.Add(tpl);
                if (vm.Project.StructTemplates.All(x => x.Id != tpl.Id)) vm.Project.StructTemplates.Add(tpl);
                vm.Project.StructMembers.Add(new StructMember { Id = 901, Name = "nail1", TemplateId = tpl.Id, EdgesJson = $"[{e0}]" });
                L($"struct member nail1 on edge {e0}");
            }
            r = await RunCase("srm", "E-srm-struct", _ => PrepStruct(Path.Combine(outDir, "proj_E-srm-struct")),
                () => { vm.SrmResolution = "0.05"; vm.SrmFactorIncrement = "0.1"; vm.SrmInitialFactor = "1"; });
            if (r is JsonElement e1)
            {
                Chk("E analysis=srm", e1.GetProperty("analysis").GetString() == "srm");
                Chk("E backend=tcl (struct)", e1.TryGetProperty("backend", out var bk) && bk.GetString() == "tcl", e1.TryGetProperty("backend", out var bk2) ? bk2.GetString() ?? "" : "-");
                Chk("E Fs number", e1.TryGetProperty("Fs", out var fs) && fs.ValueKind == JsonValueKind.Number, e1.TryGetProperty("Fs", out var fs2) ? fs2.ToString() : "-");
                var logp = Path.Combine(vm.Project!.ProjectPath, "results");
                Chk("E struct in model", vm.Project.StructMembers.Count == 1, "members=" + vm.Project.StructMembers.Count);
            }
            r = await RunCase("staged", "F-staged-srm-struct", _ => PrepStruct(Path.Combine(outDir, "proj_F-staged-srm-struct")), () =>
            {
                vm.StageInitMethod = "gravity";
                var s0 = new StageModel { Id = vm.NextStageId(), Name = "init", Seq = 0, StageSetId = vm.SelectedStageSetId };
                vm.Stages.Add(s0);
                var s1 = new StageModel { Id = vm.NextStageId(), Name = "nail+SRM", Seq = 1, Srm = true, StageSetId = vm.SelectedStageSetId };
                s1.Items.Add(new StageItemModel { StageId = s1.Id, Kind = "struct", TargetId = 901, TargetName = "nail1", Action = "activate" });
                vm.Stages.Add(s1);
                vm.SrmResolution = "0.05"; vm.SrmFactorIncrement = "0.1"; vm.SrmInitialFactor = "1";
            });
            if (r is JsonElement f1)
            {
                Chk("F analysis=staged", f1.GetProperty("analysis").GetString() == "staged");
                var sc = f1.TryGetProperty("srm_coupled", out var s) ? s : default;
                bool okFs = sc.ValueKind == JsonValueKind.Array && sc.GetArrayLength() == 1 && sc[0].TryGetProperty("Fs", out var f) && f.ValueKind == JsonValueKind.Number;
                Chk("F stage-end SRM Fs written (struct)", okFs, sc.ValueKind == JsonValueKind.Array && sc.GetArrayLength() > 0 ? sc[0].ToString() : "-");
                Chk("F stage-end SRM backend=tcl", sc.ValueKind == JsonValueKind.Array && sc.GetArrayLength() == 1 && sc[0].TryGetProperty("backend", out var b2) && b2.GetString() == "tcl");
                Chk("F summary shows Fs", vm.ResultText.Contains("Fs"), "");
            }

            // G eigen
            r = await RunCase("eigen", "G-eigen", _ =>
            {
                vm.CreateRectGravityProject(Path.Combine(outDir, "proj_G-eigen"));
            }, () => { vm.EigenNumModes = "3"; });
            if (r != null)
            {
                var g = r.Value;
                Chk("G analysis=eigen", g.GetProperty("analysis").GetString() == "eigen");
                Chk("G converged", !g.TryGetProperty("converged", out var cv) || cv.ValueKind != JsonValueKind.False);
                Chk("G modes array", g.TryGetProperty("modes", out var md) && md.ValueKind == JsonValueKind.Array && md.GetArrayLength() >= 1,
                    g.TryGetProperty("modes", out var md2) ? md2.GetArrayLength().ToString() : "missing");
                Chk("G mode persisted", vm.Project?.AnalysisMode == "eigen", vm.Project?.AnalysisMode ?? "");
            }
        }
        catch (Exception ex) { Chk("Z99", false, ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace); }
        finally { Flush(); vm.AppendLog($"[analysis-types-smoke] PASS={nPass} FAIL={nFail}"); }
    }
}