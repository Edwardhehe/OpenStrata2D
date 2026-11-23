using System.Diagnostics;
using System.IO;
using System.Text;

namespace Geo2D.App.Services;

/// <summary>调用便携 Python（Geo2D\.venv）运行脚本。</summary>
public sealed class PythonRunner
{
    public static string? FindPython(string projectDir)
    {
        var env = Environment.GetEnvironmentVariable("GEO2D_PYTHON");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
            return env;

        foreach (var start in new[] { projectDir, AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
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

        using var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.OutputDataReceived += (_, e) => { if (e.Data != null) onLine(e.Data); };
        proc.ErrorDataReceived += (_, e) => { if (e.Data != null) onLine(e.Data); };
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

        return proc.ExitCode;
    }
}
