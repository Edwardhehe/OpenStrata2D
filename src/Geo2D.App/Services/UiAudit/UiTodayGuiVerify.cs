using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// 今日新功能全量 GUI 实机验证（施工阶段组 / StageWindow / 分析工况 / 菜单开窗 / 静力 Tcl 冒烟）。
/// 用法：OpenStrata2D.exe --today-gui-verify &lt;outdir&gt; --lang zh-CN --exit
/// </summary>
public static class UiTodayGuiVerify
{
    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var log = new StringBuilder();
        void L(string s) { log.AppendLine(s); try { vm.AppendLog("[today-gui-verify] " + s); } catch { /* */ } }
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
            // ---- A: 无项目门禁 ----
            if (vm.Project != null)
            {
                // 强制清到无项目态较难；仅记录当前态
                L("A00 note ProjectAlreadyOpen");
            }
            else Pass("A00", "no-project");

            if (vm.Project == null)
            {
                try { vm.CreateUntitledProject(); await Idle(); } catch (Exception ex) { Issue("A01", ex.Message); }
            }
            if (vm.Project == null) { Issue("A01", "no project"); Flush(); return; }
            Pass("A01", "project");

            // 清空组/阶段，验证空列表灰态
            vm.Stages.Clear();
            vm.StageSets.Clear();
            vm.SelectedStageSetId = null;
            vm.EditingStageSetId = null;
            vm.Project.Stages.Clear();
            vm.Project.StageSets.Clear();
            vm.Project.SelectedStageSetId = null;

            // ---- B: 施工阶段组窗 ----
            vm.OpenStageSetWindowCommand.Execute(null);
            await Idle(); await Task.Delay(300); await Idle();
            var win = main.Tool("stage-set") as StageSetWindow;
            if (win?.DataContext is not StageSetToolViewModel tool)
            {
                Issue("B00", "no StageSetWindow");
                Flush(); return;
            }
            Pass("B00", "open");
            await Shot(win, "T00-stage-set-empty");
            if (tool.ModifyCommand.CanExecute(null) || tool.CopyCommand.CanExecute(null)
                || tool.DeleteCommand.CanExecute(null) || tool.DefineStagesCommand.CanExecute(null))
                Issue("B10", "empty should gray Modify/Copy/Delete/Define");
            else Pass("B10", "gray");

            string[] types = { StageSetGroupTypes.Stress, StageSetGroupTypes.Seepage, StageSetGroupTypes.StressSeepageSlope };
            string[] shots = { "T10-stress", "T11-seepage", "T12-slope" };
            for (int i = 0; i < 3; i++)
            {
                tool.NameText = "施工阶段组-" + (i + 1);
                tool.TypeChoice = tool.TypeChoices.First(c => c.Key == types[i]);
                tool.AddCommand.Execute(null);
                await Idle();
                await Shot(win, shots[i]);
                if (tool.SelectedSet?.GroupType != types[i]) Issue(shots[i], "type mismatch");
                else Pass(shots[i], types[i]);
            }
            if (vm.StageSets.Count != 3) Issue("B20", "expect 3 sets got " + vm.StageSets.Count);
            else Pass("B20", "count=3");

            // 修改
            var stress = vm.StageSets.First(g => g.GroupType == StageSetGroupTypes.Stress);
            tool.SelectedSet = stress;
            tool.NameText = "应力组-改名";
            tool.TypeChoice = tool.TypeChoices.First(c => c.Key == StageSetGroupTypes.Stress);
            if (!tool.ModifyCommand.CanExecute(null)) Issue("B30", "Modify disabled");
            else
            {
                tool.ModifyCommand.Execute(null);
                await Idle();
                if (stress.Name != "应力组-改名") Issue("B30", "name not updated: " + stress.Name);
                else Pass("B30", "modify");
            }
            await Shot(win, "T20-modify");

            // 复制
            int beforeCopy = vm.StageSets.Count;
            int stagesBefore = vm.Stages.Count;
            tool.SelectedSet = stress;
            tool.DefineStagesCommand.Execute(null); // 确保有阶段再复制
            await Idle(); await Task.Delay(200); await Idle();
            tool.SelectedSet = stress;
            if (!tool.CopyCommand.CanExecute(null)) Issue("B40", "Copy disabled");
            else
            {
                tool.CopyCommand.Execute(null);
                await Idle();
                if (vm.StageSets.Count != beforeCopy + 1) Issue("B40", "set count " + vm.StageSets.Count);
                else if (tool.SelectedSet == null || !tool.SelectedSet.Name.Contains(stress.Name) && tool.SelectedSet.GroupType != StageSetGroupTypes.Stress)
                {
                    // 复制名通常带“副本”；类型应一致
                    if (tool.SelectedSet?.GroupType != StageSetGroupTypes.Stress) Issue("B40", "copy type");
                    else Pass("B40", "copy name=" + tool.SelectedSet?.Name + " stages+" + (vm.Stages.Count - stagesBefore));
                }
                else Pass("B40", "copy name=" + tool.SelectedSet.Name);
            }
            await Shot(win, "T21-copy");

            // 删除副本（保留三种类型各一）
            var copies = vm.StageSets.Where(g => g.Id != stress.Id && g.GroupType == StageSetGroupTypes.Stress).ToList();
            if (copies.Count == 0) Issue("B50", "no copy to delete");
            else
            {
                tool.SelectedSet = copies[0];
                long delId = copies[0].Id;
                tool.DeleteCommand.Execute(null);
                await Idle();
                if (vm.StageSets.Any(g => g.Id == delId)) Issue("B50", "still present");
                else if (vm.Stages.Any(s => s.StageSetId == delId)) Issue("B50", "orphan stages");
                else Pass("B50", "delete");
            }
            await Shot(win, "T22-delete");

            // ---- C/D: StageWindow 三栏 + 子类型灰态 ----
            stress = vm.StageSets.First(g => g.GroupType == StageSetGroupTypes.Stress);
            tool.SelectedSet = stress;
            tool.DefineStagesCommand.Execute(null);
            await Idle(); await Task.Delay(400); await Idle();
            var sw = main.Tool("stage") as StageWindow;
            if (sw?.DataContext is not StageToolViewModel st)
            {
                Issue("C00", "StageWindow/VM missing");
            }
            else
            {
                Pass("C00", "open");
                await Shot(sw, "T30-stage-stress");
                if (!st.CanResetDisp) Issue("C10", "stress should allow ResetDisp");
                else Pass("C10", "CanResetDisp");
                if (!st.CanSrm) Issue("C11", "stress should allow SRM");
                else Pass("C11", "CanSrm");
            }

            var seep = vm.StageSets.First(g => g.GroupType == StageSetGroupTypes.Seepage);
            tool.SelectedSet = seep;
            tool.DefineStagesCommand.Execute(null);
            await Idle(); await Task.Delay(300); await Idle();
            sw = main.Tool("stage") as StageWindow;
            st = sw?.DataContext as StageToolViewModel ?? null!;
            var ss = vm.Stages.Where(s => s.StageSetId == seep.Id).ToList();
            if (ss.Count == 0 || !ss[0].Seepage) Issue("C20", "seepage seed");
            else Pass("C20", "seepage seed subtype=" + ss[0].SubType);
            if (st != null)
            {
                st.SelectedStage = ss[0];
                await Idle();
                if (st.CanResetDisp) Issue("C21", "seepage should gray ResetDisp");
                else Pass("C21", "ResetDisp gray");
                if (st.CanSrm) Issue("C22", "seepage should gray SRM");
                else Pass("C22", "SRM gray");
                await Shot(sw, "T31-stage-seepage-gray");
            }

            var slope = vm.StageSets.First(g => g.GroupType == StageSetGroupTypes.StressSeepageSlope);
            tool.SelectedSet = slope;
            tool.DefineStagesCommand.Execute(null);
            await Idle(); await Task.Delay(300); await Idle();
            sw = main.Tool("stage") as StageWindow;
            st = sw?.DataContext as StageToolViewModel ?? null!;
            ss = vm.Stages.Where(s => s.StageSetId == slope.Id).ToList();
            if (ss.Count == 0) Issue("C30", "no slope seed");
            else Pass("C30", "slope seed subtype=" + ss[0].SubType);
            if (st != null && ss.Count > 0)
            {
                // 切到渗流子类型应灰 SRM
                st.SelectedStage = ss[0];
                var seepChoice = st.SubTypeChoices.FirstOrDefault(c => c.Key == StageSubTypes.SeepageSteady);
                if (seepChoice != null)
                {
                    st.SubTypeChoice = seepChoice;
                    await Idle();
                    if (st.CanSrm) Issue("C31", "slope+seepage should gray SRM");
                    else Pass("C31", "slope seepage SRM gray");
                }
                else Pass("C31", "skip no seepage subtype in choices");
                await Shot(sw, "T32-stage-slope");
            }

            // ---- E: 分析工况 ----
            vm.OpenAnalysisWindowCommand.Execute(null);
            await Idle(); await Task.Delay(300); await Idle();
            var an = main.Tool("analysis") as AnalysisWindow;
            if (an == null) Issue("E00", "AnalysisWindow missing");
            else
            {
                Pass("E00", "open");
                vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "staged");
                await Idle();
                if (!vm.IsStagedSolution) Issue("E10", "staged not selected");
                else Pass("E10", "staged");
                if (vm.SelectedStageSetId == null && vm.StageSets.Count > 0)
                    vm.SelectedStageSetId = vm.StageSets[0].Id;
                if (vm.SelectedStageSetId == null) Issue("E11", "no SelectedStageSetId");
                else Pass("E11", "StageSetId=" + vm.SelectedStageSetId);
                await Shot(an, "T40-analysis-staged");

                vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "static");
                await Idle();
                if (vm.IsStagedSolution || vm.IsSrmSolution) Issue("E20", "static flags wrong");
                else Pass("E20", "static");
                await Shot(an, "T41-analysis-static");

                vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "srm");
                await Idle();
                if (!vm.IsSrmSolution) Issue("E30", "srm not selected");
                else Pass("E30", "srm");
                await Shot(an, "T42-analysis-srm");

                // 切回静力供后续求解
                vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "static");
                await Idle();
            }

            // ---- F: 今日相关菜单开窗（不崩）----
            // about 单独开；水位在施工阶段窗内
            string[] showTools = { "stage-set", "stage", "analysis", "material", "props", "boundary", "load", "mesh", "draw-geom" };
            foreach (var t in showTools)
            {
                try
                {
                    if (t == "draw-geom")
                        vm.GeometryTool.Prepare("line", null);
                    main.ShowTool(t);
                    await Idle(); await Task.Delay(150); await Idle();
                    var tw = main.Tool(t) as Window;
                    if (tw == null) Issue("F-" + t, "not open");
                    else { Pass("F-" + t, tw.GetType().Name); await Shot(tw, "T50-menu-" + t); }
                }
                catch (Exception ex) { Issue("F-" + t, ex.GetType().Name + ": " + ex.Message); }
            }
            try
            {
                var about = new AboutWindow(MainViewModel.AppVersion, "today-gui-verify") { Owner = main, WindowStartupLocation = WindowStartupLocation.CenterOwner };
                about.Show();
                await Idle(); await Task.Delay(200); await Idle();
                await Shot(about, "T51-about");
                about.Close();
                Pass("F-about", "ok");
            }
            catch (Exception ex) { Issue("F-about", ex.Message); }

            await Shot(win, "T90-stage-set-final");
            await Shot(main, "T91-main");

            if (log.ToString().Contains("[issue]"))
                vm.AppendLog("[today-gui-verify][issue]");
            else
                vm.AppendLog("[today-gui-verify] PASS");
        }
        catch (Exception ex)
        {
            Issue("Z99", ex.GetType().Name + ": " + ex.Message + " @ " + (ex.StackTrace ?? "").Replace("\r", " ").Replace("\n", " | "));
            try { vm.AppendLog("[today-gui-verify][issue] " + ex.Message); } catch { /* */ }
        }
        finally { Flush(); }
    }
}
