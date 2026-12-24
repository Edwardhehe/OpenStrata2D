using System.Diagnostics;
using System.IO;
using System.Text;

namespace Geo2D.App.Services;

/// <summary>调用便携 Python（Geo2D\.venv）运行脚本。</summary>
public sealed class PythonRunner
{
    public static string? FindPython(string? projectDir = null)
    {
        _ = projectDir; // 安全边界：不信任工程目录及其父链，禁止执行外部工程携带的 .venv\Scripts\python.exe
        var env = Environment.GetEnvironmentVariable("GEO2D_PYTHON");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
            return env;

        var roots = new List<string>();
        var envRoot = Environment.GetEnvironmentVariable("GEO2D_ROOT");
        if (!string.IsNullOrWhiteSpace(envRoot))
            roots.Add(envRoot);
        if (!string.IsNullOrWhiteSpace(AppContext.BaseDirectory))
            roots.Add(AppContext.BaseDirectory);

        foreach (var start in roots)
        {
            DirectoryInfo? dir;
            try { dir = new DirectoryInfo(start); }
            catch { continue; }
            for (int i = 0; i < 10 && dir != null; i++, dir = dir.Parent)
            {
                var cand = Path.Combine(dir.FullName, ".venv", "Scripts", "python.exe");
                if (File.Exists(cand))
                    return cand;
            }
        }
        return null;
    }

    /// <summary>运行脚本；ct 取消时结束进程树并抛出 <see cref="OperationCanceledException"/>。</summary>
    public async Task<int> RunAsync(string python, string script, string args, string workDir, Action<string> onLine,
        CancellationToken ct = default)
    {
        var psi = new ProcessStartInfo
        {
            FileName = python,
            Arguments = $"\"{script}\" {args}",
            WorkingDirectory = workDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";

        var outDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var errDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) outDone.TrySetResult();
            else onLine(e.Data);
        };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) errDone.TrySetResult();
            else onLine(e.Data);
        };
        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        void KillTree()
        {
            try
            {
                if (!proc.HasExited)
                    proc.Kill(entireProcessTree: true);
            }
            catch { /* 进程可能已退出 */ }
        }

        await using var reg = ct.Register(KillTree);
        try
        {
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            KillTree();
            try { await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); }
            catch { /* 忽略收尾超时 */ }
            throw;
        }
        try
        {
            await Task.WhenAll(outDone.Task, errDone.Task)
                .WaitAsync(TimeSpan.FromSeconds(5), ct)
                .ConfigureAwait(false);
        }
        catch (TimeoutException) { }

        return proc.ExitCode;
    }
}
