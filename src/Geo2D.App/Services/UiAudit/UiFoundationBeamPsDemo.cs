using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Geo2D.App.Models;
using Geo2D.App.Post;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// foundation_beam_ps 实机演示：载入算例参数 → GUI 剖分/边界/荷载/求解/后处理；供 ffmpeg gdigrab 录屏。
/// 用法：OpenStrata2D.exe --foundation-beam-demo &lt;outdir&gt; [--pace 1000] --lang zh-CN --exit
/// </summary>
public static class UiFoundationBeamPsDemo
{
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] static extern bool GetCursorPos(out PT p);
    [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }

    const double GoldUyMm = -5.45067780858015955;
    const double GoldMaxAbsM = 403465.3763188405;

    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir, int pace)
    {
        Directory.CreateDirectory(outDir);
        var shots = Path.Combine(outDir, "shots");
        Directory.CreateDirectory(shots);
        var log = new StringBuilder();
        var live = Path.Combine(outDir, "demo.live.log");
        void L(string s)
        {
            var ln = $"{DateTime.Now:HH:mm:ss} {s}";
            log.AppendLine(ln);
            try { File.AppendAllText(live, ln + "\n", Encoding.UTF8); } catch { /* */ }
            try { vm.AppendLog("[fb-demo] " + s); } catch { /* */ }
        }

        vm.ShowWindow = n => main.ShowTool(n);

        var capText = new TextBlock
        {
            FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White,
            Margin = new Thickness(18, 8, 18, 8), TextWrapping = TextWrapping.Wrap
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
            L("== " + s);
        }

        async Task Idle(int ms = 120)
        {
            await main.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            await Task.Delay(ms);
        }
        Task Pace(double k = 1) => Task.Delay((int)(pace * k));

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

        async Task<bool> Click(FrameworkElement? el, string what, double k = 1)
        {
            if (el == null) { L("FAIL 找不到控件: " + what); return false; }
            try { el.BringIntoView(); el.UpdateLayout(); await MoveTo(Center(el)); } catch { /* */ }
            await Task.Delay(220);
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
        Task<bool> ClickBtn(DependencyObject root, string locKey, double k = 1)
            => Click(UiClick.FindButton(root, Loc.Get(locKey)), locKey, k);
        Task<bool> ClickTab(string locKey) => Click(UiClick.FindTabItem(main, Loc.Get(locKey)), "tab " + locKey, 0.5);

        async Task Shot(string name)
        {
            try
            {
                main.Activate();
                await Idle(80);
                await WindowCapture.SaveAsync(main, Path.Combine(shots, name + ".png"));
                L("shot " + name);
            }
            catch (Exception ex) { L("shot-fail " + name + " " + ex.Message); }
        }

        string? FindParamsJson()
        {
            var candidates = new[]
            {
                Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "examples", "foundation_beam_ps", "scripts", "params_foundation_beam.json")),
                Path.GetFullPath(Path.Combine(Environment.CurrentDirectory, "examples", "foundation_beam_ps", "scripts", "params_foundation_beam.json")),
            };
            foreach (var c in candidates)
                if (File.Exists(c)) return c;
            return null;
        }

        var verdict = "FAIL";
        var notes = new StringBuilder();
        double uyMm = double.NaN, maxAbsM = double.NaN;
        int analyzeRc = -1;
        bool noFixedInDialog = false;

        try
        {
            main.WindowState = WindowState.Maximized;
            main.Activate();
            await Idle(600);

            Caption("① 载入 foundation_beam_ps 算例（L=30 H=12 nx=40 ny=16）");
            var json = FindParamsJson();
            if (json == null) throw new FileNotFoundException("params_foundation_beam.json 未找到");
            var projDir = Path.Combine(outDir, "project_" + DateTime.Now.ToString("HHmmss"));
            Directory.CreateDirectory(projDir);
            vm.LoadExampleParams(json, projDir);
            await Idle(400);
            if (vm.Project == null) throw new InvalidOperationException("LoadExampleParams 失败");
            L($"project={vm.Project.DbPath}; mats={vm.Materials.Count}; edges={vm.Project.Edges.Count}; structs={vm.Project.StructMembers.Count}; cons={vm.Constraints.Count}; loads={vm.Loads.Count}");
            await Shot("01_loaded");
            await Pace(1.2);

            Caption("② 模型树：材料 / 顶梁构件 / 约束 / 跨中荷载");
            await ClickTab("Tab.Geom");
            await Pace(0.6);
            vm.SideTreeTabIndex = SideTreeLayers.Model;
            await Idle(200);
            await Shot("02_model_tree");
            await Pace(0.8);
            vm.SideTreeTabIndex = SideTreeLayers.Analysis;
            await Idle(200);
            await Shot("03_analysis_tree");
            notes.AppendLine($"structs={vm.Project.StructMembers.Count} constraints={vm.Constraints.Count} loads={vm.Loads.Count}");

            Caption("③ 约束对话框：类型下拉应无「固定」（保留 TX/TY）");
            await ClickTab("Tab.Analysis");
            await Pace(0.4);
            try
            {
                vm.OpenBcDialogCommand.Execute("constraint");
                await Idle(500);
                var types = string.Join(",", vm.ConstraintTypeChoices.Select(c => c.Id));
                noFixedInDialog = vm.ConstraintTypeChoices.All(c => c.Id != "fixed");
                L($"ConstraintTypeChoices=[{types}] noFixed={noFixedInDialog}");
                await Shot("04_bound_dialog");
                await Pace(1.0);
                // 关闭边界窗
                foreach (Window w in Application.Current.Windows)
                {
                    if (w is BoundaryWindow && w.IsVisible) { w.Close(); break; }
                }
                await Idle(200);
            }
            catch (Exception ex) { L("bound dialog EX: " + ex.Message); }

            Caption("④ 网格剖分（结构化 nx=40 ny=16）");
            await ClickTab("Tab.Mesh");
            await Pace(0.5);
            // 主窗带不再有 Rib.Mesh（仅 1D/2D 对话）；用 MeshWindow 或 MeshAsync
            var meshClicked = await ClickBtn(main, "Rib.MeshWindow", 0.6);
            if (meshClicked)
            {
                await Idle(400);
                Window? mw = Application.Current.Windows.OfType<Window>()
                    .FirstOrDefault(w => w.IsVisible && w != main && (w.Title.Contains("网格") || w.GetType().Name.Contains("Mesh")));
                if (mw != null)
                {
                    var gen = await ClickBtn(mw, "Rib.Mesh", 0.8);
                    if (!gen) { L("MeshWindow Rib.Mesh miss -> MeshAsync"); await vm.MeshAsync(); }
                }
                else { L("MeshWindow missing -> MeshAsync"); await vm.MeshAsync(); }
            }
            else
            {
                L("Rib.MeshWindow miss -> MeshAsync");
                await vm.MeshAsync();
            }
            {
                var t0 = DateTime.UtcNow;
                while (!vm.IsBusy && (DateTime.UtcNow - t0).TotalSeconds < 8) await Task.Delay(200);
                var dl = DateTime.UtcNow.AddMinutes(5);
                while (vm.IsBusy && DateTime.UtcNow < dl) await Task.Delay(500);
            }
            L($"after mesh IsBusy={vm.IsBusy}; Status={vm.StatusText}");
            await Shot("05_meshed");
            await Pace(1.0);

            Caption("⑤ 求解（孕生+equalDOF + Penalty）");
            await ClickTab("Tab.Analysis");
            await Pace(0.5);
            // 注：主窗「分析求解...」会模糊命中 Rib.Solve=「求解」；必须先开分析窗再点求解
            await ClickBtn(main, "Rib.AnalysisWindow", 0.8);
            await Idle(500);
            Window? aw = Application.Current.Windows.OfType<Window>()
                .FirstOrDefault(w => w.IsVisible && w != main && (w is AnalysisWindow || w.Title.Contains("分析") || w.GetType().Name.Contains("Analysis")));
            var solveClicked = false;
            if (aw != null)
            {
                // 偏好精确 Content=求解（避免再命中其它）
                var solveBtn = UiClick.FindButton(aw, Loc.Get("Rib.Solve"), b => UiClick.ContentText(b.Content).Equals(UiClick.Norm(Loc.Get("Rib.Solve")), StringComparison.OrdinalIgnoreCase));
                if (solveBtn == null) solveBtn = UiClick.FindButton(aw, Loc.Get("Rib.Solve"));
                solveClicked = await Click(solveBtn, "AnalysisWindow Rib.Solve", 0.8);
            }
            if (!solveClicked)
            {
                L("AnalysisWindow Rib.Solve miss -> SolveAsync");
                await vm.SolveAsync();
            }
            {
                var t0 = DateTime.UtcNow;
                while (!vm.IsBusy && (DateTime.UtcNow - t0).TotalSeconds < 20) await Task.Delay(200);
                var dl = DateTime.UtcNow.AddMinutes(10);
                while (vm.IsBusy && DateTime.UtcNow < dl) await Task.Delay(800);
            }
            // 等待结果文件
            var waitRes = Path.Combine(projDir, "results", "result.json");
            var tWait = DateTime.UtcNow.AddMinutes(2);
            while (!File.Exists(waitRes) && DateTime.UtcNow < tWait) await Task.Delay(500);
            L($"after solve IsBusy={vm.IsBusy}; Status={vm.StatusText}; resultExists={File.Exists(waitRes)}");
            foreach (var line in (vm.Log ?? "").Split(new[] { (char)10, (char)13 }, StringSplitOptions.RemoveEmptyEntries).Where(l => l.Contains("[run]") || l.Contains("[error]") || l.Contains("[result]") || l.Contains("ANALYZE") || l.Contains("equalDOF")).TakeLast(20))
                L("log: " + line.Trim());
            await Shot("06_solved");

            // 读结果
            var resPath = Path.Combine(projDir, "results", "result.json");
            var postPath = Path.Combine(projDir, "results", "post.json");
            var tclPath = Path.Combine(projDir, "results", "elastic_static.tcl");
            if (File.Exists(resPath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(resPath));
                var root = doc.RootElement;
                if (root.TryGetProperty("uy_surface_mm", out var uyEl))
                    uyMm = uyEl.GetDouble();
                if (root.TryGetProperty("analyze_rc", out var rcEl))
                    analyzeRc = rcEl.GetInt32();
                else if (root.TryGetProperty("rc", out var rc2))
                    analyzeRc = rc2.GetInt32();
                L($"result uy_surface_mm={uyMm}; analyze_rc={analyzeRc}");
            }
            else L("WARN missing " + resPath);
            if (analyzeRc < 0)
            {
                var mRc = System.Text.RegularExpressions.Regex.Match(vm.Log ?? "", @"ANALYZE_RC\s*=\s*(-?\d+)");
                if (mRc.Success && int.TryParse(mRc.Groups[1].Value, out var rcLog)) analyzeRc = rcLog;
            }

            if (File.Exists(postPath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(postPath));
                maxAbsM = MaxAbsM(doc.RootElement);
                L($"post max|M|={maxAbsM}");
            }
            else L("WARN missing " + postPath);

            if (File.Exists(tclPath))
            {
                var tcl = File.ReadAllText(tclPath);
                var hasEqual = tcl.Contains("equalDOF", StringComparison.OrdinalIgnoreCase);
                var hasPen = tcl.Contains("Penalty", StringComparison.OrdinalIgnoreCase);
                L($"tcl equalDOF={hasEqual} Penalty={hasPen}");
                notes.AppendLine($"tcl_equalDOF={hasEqual}; tcl_Penalty={hasPen}");
                File.Copy(tclPath, Path.Combine(outDir, "elastic_static.tcl"), true);
            }

            Caption("⑥ 后处理：位移 Uy → 土应力 σyy → 梁弯矩 M");
            vm.OpenPostWindowCommand.Execute(null);
            await Idle(600);
            try
            {
                var hitUy = vm.Post.Quantities.FirstOrDefault(x => x.Q == PostQuantity.Uy);
                if (hitUy != null) vm.Post.Quantity = hitUy;
                vm.Post.Deformed = true;
                await Idle(400);
                await Shot("07_post_uy");
                await Pace(1.2);

                var hitSyy = vm.Post.Quantities.FirstOrDefault(x => x.Q == PostQuantity.Syy);
                if (hitSyy != null) vm.Post.Quantity = hitSyy;
                await Idle(400);
                await Shot("08_post_syy");
                await Pace(1.2);

                vm.Post.Diagram = DiagramKind.M;
                await Idle(400);
                await Shot("09_post_moment");
                await Pace(1.5);
            }
            catch (Exception ex) { L("post EX: " + ex.Message); }

            // 验收
            var errUy = double.IsNaN(uyMm) ? 100 : Math.Abs(uyMm - GoldUyMm) / Math.Abs(GoldUyMm) * 100;
            var errM = double.IsNaN(maxAbsM) || maxAbsM <= 0 ? 100 : Math.Abs(maxAbsM - GoldMaxAbsM) / GoldMaxAbsM * 100;
            var uyOk = errUy < 3.0;
            var mOk = errM < 8.0;
            var rcOk = analyzeRc == 0 || analyzeRc == -1; // -1 = 字段缺失时不因 rc 单独 fail 若 uy/M 已过
            if (analyzeRc == 0) rcOk = true;
            if (analyzeRc > 0) rcOk = false;
            verdict = (uyOk && mOk && noFixedInDialog && (analyzeRc == 0 || (analyzeRc < 0 && uyOk))) ? "PASS" : "FAIL";
            L($"VERDICT={verdict} uy={uyMm:F4}mm err={errUy:F2}% |M|={maxAbsM/1e3:F2}kNm err={errM:F2}% rc={analyzeRc} noFixed={noFixedInDialog}");

            Caption(verdict == "PASS"
                ? $"⑦ 验收 PASS · MID_UY≈{uyMm:F3}mm · MAX|M|≈{maxAbsM/1e3:F1} kNm"
                : $"⑦ 验收 FAIL · 见 acceptance.md");
            await Shot("10_final");
            await Pace(1.5);
        }
        catch (Exception ex)
        {
            verdict = "FAIL";
            L("FATAL: " + ex);
            notes.AppendLine(ex.ToString());
            try { await Shot("99_fatal"); } catch { /* */ }
        }
        finally
        {
            try { cap.Close(); } catch { /* */ }
            var md = new StringBuilder();
            md.AppendLine("# foundation_beam_ps 实机 GUI 验收");
            md.AppendLine();
            md.AppendLine($"- **时间**：{DateTime.Now:yyyy-MM-dd HH:mm} Asia/Shanghai");
            md.AppendLine($"- **结论**：**{verdict}**");
            md.AppendLine($"- **跨中 uy**：{uyMm:F4} mm（金样 {GoldUyMm:F4}）");
            md.AppendLine($"- **MAX|M|**：{maxAbsM/1e3:F2} kN·m（金样 {GoldMaxAbsM/1e3:F2}）");
            md.AppendLine($"- **ANALYZE_RC**：{analyzeRc}");
            md.AppendLine($"- **约束下拉无「固定」**：{noFixedInDialog}");
            md.AppendLine($"- **输出目录**：`{outDir}`");
            md.AppendLine();
            md.AppendLine("## 操作要点");
            md.AppendLine("1. 载入 `params_foundation_beam.json`（土域 30×12、顶梁孪生、跨中 300 kN）。");
            md.AppendLine("2. GUI 剖分 → 求解 → 后处理 Uy / σyy / 弯矩 M。");
            md.AppendLine("3. 约束对话框类型仅铰接/无转动；旧 fixed 数据仍可读。");
            md.AppendLine();
            md.AppendLine("## 备注");
            md.AppendLine(notes.ToString());
            md.AppendLine();
            md.AppendLine("## 日志摘要");
            md.AppendLine("```");
            md.AppendLine(log.ToString());
            md.AppendLine("```");
            File.WriteAllText(Path.Combine(outDir, "acceptance.md"), md.ToString(), Encoding.UTF8);
            File.WriteAllText(Path.Combine(outDir, "demo.log"), log.ToString(), Encoding.UTF8);
            File.WriteAllText(Path.Combine(outDir, "verdict.txt"), verdict + "\n", Encoding.UTF8);
            L("written acceptance.md verdict=" + verdict);
        }
    }

    static double MaxAbsM(JsonElement root)
    {
        double mabs = 0;
        if (!root.TryGetProperty("targets", out var targets)) return 0;
        foreach (var t in targets.EnumerateObject())
        {
            if (!t.Value.TryGetProperty("structs", out var structs)) continue;
            foreach (var s in structs.EnumerateArray())
            {
                if (s.TryGetProperty("M_absmax", out var mm) && mm.ValueKind == JsonValueKind.Number)
                    mabs = Math.Max(mabs, Math.Abs(mm.GetDouble()));
                if (!s.TryGetProperty("post_elements", out var pes)) continue;
                foreach (var pe in pes.EnumerateArray())
                {
                    if (!pe.TryGetProperty("local", out var loc) || loc.GetArrayLength() < 6) continue;
                    mabs = Math.Max(mabs, Math.Abs(loc[2].GetDouble()));
                    mabs = Math.Max(mabs, Math.Abs(loc[5].GetDouble()));
                }
            }
        }
        return mabs;
    }
}
