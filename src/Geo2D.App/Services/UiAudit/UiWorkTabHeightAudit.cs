using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Geo2D.App.ViewModels;
using Geo2D.App.Views;

namespace Geo2D.App.Services;

/// <summary>
/// 切换顶部 WorkTab 时测量 Ribbon TabControl.ActualHeight，确认高度恒定。
/// 用法：OpenStrata2D.exe --new-empty &lt;dir&gt; --worktab-height-audit &lt;outdir&gt; --lang en-US --exit
/// </summary>
public static class UiWorkTabHeightAudit
{
    public static async Task RunAsync(MainWindow main, MainViewModel vm, string outDir)
    {
        Directory.CreateDirectory(outDir);
        var report = new StringBuilder();
        report.AppendLine("# worktab ribbon height audit");
        report.AppendLine($"# time={DateTime.Now:yyyy-MM-dd HH:mm:ss} Asia/Shanghai");
        report.AppendLine("# lang\ttab\tTabControlH\tpng");

        if (vm.Project == null)
            vm.CreateUntitledProject();

        main.UpdateLayout();
        await Idle(main);

        var tab = FindVisualChild<TabControl>(main)
                  ?? throw new InvalidOperationException("WorkTab TabControl not found");

        var names = new[] { "geom", "mesh", "bound", "analysis", "result" };
        var idxs = new[]
        {
            WorkTabLayers.Geom, WorkTabLayers.Mesh, WorkTabLayers.Bound,
            WorkTabLayers.Analysis, WorkTabLayers.Result
        };

        var heights = new List<int>();
        for (var i = 0; i < idxs.Length; i++)
        {
            vm.WorkTabIndex = idxs[i];
            await Idle(main);
            tab.UpdateLayout();
            main.UpdateLayout();
            var h = (int)Math.Round(tab.ActualHeight);
            heights.Add(h);
            var png = Path.Combine(outDir, $"tab-{i}-{names[i]}.png");
            await WindowCapture.SaveAsync(main, png);
            report.AppendLine($"{Loc.Current}\t{names[i]}\t{h}\t{png}");
            vm.AppendLog($"[worktab-height-audit] tab={names[i]} H={h}");
        }

        var distinct = heights.Distinct().ToList();
        var ok = distinct.Count == 1 && distinct[0] > 0;
        report.AppendLine(ok
            ? $"# RESULT PASS constant_height={distinct[0]}"
            : $"# RESULT FAIL heights={string.Join(",", heights)}");
        File.WriteAllText(Path.Combine(outDir, "heights.tsv"), report.ToString(), Encoding.UTF8);

        if (!ok)
        {
            vm.AppendLog($"[worktab-height-audit][error] heights differ: {string.Join(",", heights)}");
            throw new InvalidOperationException("WorkTab TabControl height jumped: " + string.Join(",", heights));
        }

        vm.AppendLog($"[worktab-height-audit] PASS H={distinct[0]}");
        vm.WorkTabIndex = WorkTabLayers.Geom;
    }

    static async Task Idle(FrameworkElement fe)
    {
        fe.Dispatcher.Invoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, () => { });
        await Task.Delay(120);
    }

    static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
    {
        var n = VisualTreeHelper.GetChildrenCount(parent);
        for (var i = 0; i < n; i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T match) return match;
            var nested = FindVisualChild<T>(child);
            if (nested != null) return nested;
        }
        return null;
    }
}
