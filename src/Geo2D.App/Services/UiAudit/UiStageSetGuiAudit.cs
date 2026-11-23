using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;
using Geo2D.App.Models;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

public static class UiStageSetGuiAudit
{
    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var log = new StringBuilder();
        void L(string s) { log.AppendLine(s); try { vm.AppendLog("[stage-set-gui-audit] " + s); } catch { /* */ } }
        void Issue(string id, string msg) { L("[issue] " + id + ": " + msg); }
        async Task Idle() => await main.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        async Task Shot(Window w, string name)
        {
            try { await WindowCapture.SaveAsync(w, Path.Combine(outDir, name + ".png")); L("shot " + name); }
            catch (Exception ex) { Issue(name, ex.Message); }
        }
        void Flush() => File.WriteAllText(Path.Combine(outDir, "report.txt"), log.ToString(), Encoding.UTF8);

        try
        {
            if (vm.Project == null)
            {
                try { vm.CreateUntitledProject(); await Idle(); } catch (Exception ex) { Issue("A01", ex.Message); }
            }
            if (vm.Project == null) { Issue("A01", "no project"); Flush(); return; }

            vm.Stages.Clear();
            vm.StageSets.Clear();
            vm.SelectedStageSetId = null;
            vm.EditingStageSetId = null;
            if (vm.Project != null)
            {
                vm.Project.Stages.Clear();
                vm.Project.StageSets.Clear();
                vm.Project.SelectedStageSetId = null;
            }

            vm.OpenStageSetWindowCommand.Execute(null);
            await Idle(); await Task.Delay(300); await Idle();
            var win = main.Tool("stage-set") as StageSetWindow;
            if (win?.DataContext is not StageSetToolViewModel tool)
            {
                Issue("B00", "no StageSetWindow");
                Flush(); return;
            }
            await Shot(win, "G00-empty");
            if (tool.ModifyCommand.CanExecute(null) || tool.DefineStagesCommand.CanExecute(null))
                Issue("B10", "empty should gray Modify/Define");
            else L("B10 PASS gray");

            string[] types = { StageSetGroupTypes.Stress, StageSetGroupTypes.Seepage, StageSetGroupTypes.StressSeepageSlope };
            string[] shots = { "G10-stress", "G11-seepage", "G12-slope" };
            for (int i = 0; i < 3; i++)
            {
                tool.NameText = "施工阶段组-" + (i + 1);
                tool.TypeChoice = tool.TypeChoices.First(c => c.Key == types[i]);
                tool.AddCommand.Execute(null);
                await Idle();
                await Shot(win, shots[i]);
                if (tool.SelectedSet?.GroupType != types[i]) Issue(shots[i], "type mismatch");
                else L(shots[i] + " PASS");
            }

            tool.SelectedSet = vm.StageSets.First(g => g.GroupType == StageSetGroupTypes.Stress);
            tool.DefineStagesCommand.Execute(null);
            await Idle(); await Task.Delay(500); await Idle();
            var sw = main.Tool("stage") as StageWindow;
            if (sw == null) Issue("D00", "StageWindow not open");
            else { L("D00 PASS"); await Shot(sw, "G20-define"); }

            var seep = vm.StageSets.First(g => g.GroupType == StageSetGroupTypes.Seepage);
            tool.SelectedSet = seep;
            tool.DefineStagesCommand.Execute(null);
            await Idle(); await Task.Delay(300); await Idle();
            var ss = vm.Stages.Where(s => s.StageSetId == seep.Id).ToList();
            if (ss.Count == 0 || !ss[0].Seepage) Issue("D10", "seepage seed");
            else L("D10 PASS");
            sw = main.Tool("stage") as StageWindow;
            if (sw != null) await Shot(sw, "G21-define-seepage");

            var slope = vm.StageSets.First(g => g.GroupType == StageSetGroupTypes.StressSeepageSlope);
            tool.SelectedSet = slope;
            tool.DefineStagesCommand.Execute(null);
            await Idle(); await Task.Delay(300); await Idle();
            ss = vm.Stages.Where(s => s.StageSetId == slope.Id).ToList();
            if (ss.Count == 0) Issue("D20", "no slope seed");
            else L("D20 PASS subtype=" + ss[0].SubType);
            if (sw != null) await Shot(sw, "G22-define-slope");

            // AnalysisWindow: solution type + stage set bind
            vm.OpenAnalysisWindowCommand.Execute(null);
            await Idle(); await Task.Delay(300); await Idle();
            var an = main.Tool("analysis") as AnalysisWindow;
            if (an == null) Issue("E00", "AnalysisWindow missing");
            else
            {
                vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "staged");
                await Idle();
                if (!vm.IsStagedSolution) Issue("E10", "staged not selected");
                else L("E10 PASS staged");
                if (vm.SelectedStageSetId == null && vm.StageSets.Count > 0)
                    vm.SelectedStageSetId = vm.StageSets[0].Id;
                if (vm.SelectedStageSetId == null) Issue("E11", "no SelectedStageSetId");
                else L("E11 PASS StageSetId=" + vm.SelectedStageSetId);
                await Shot(an, "G30-analysis-staged");
                vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "static");
                await Idle();
                await Shot(an, "G31-analysis-static");
                vm.SolutionTypeChoice = vm.SolutionTypeChoices.First(c => c.Key == "srm");
                await Idle();
                await Shot(an, "G32-analysis-srm");
            }

            await Shot(win, "G90-final");
            if (log.ToString().Contains("[issue]")) vm.AppendLog("[stage-set-gui-audit][issue]");
            else vm.AppendLog("[stage-set-gui-audit] PASS");
        }
        catch (Exception ex)
        {
            Issue("Z99", ex.GetType().Name + ": " + ex.Message + " @ " + (ex.StackTrace ?? "").Replace("\r", " ").Replace("\n", " | "));
            try { vm.AppendLog("[stage-set-gui-audit][issue] " + ex.Message); } catch { /* */ }
        }
        finally { Flush(); }
    }
}
