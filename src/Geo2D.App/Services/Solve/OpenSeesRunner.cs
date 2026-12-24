using System.Diagnostics;
using System.IO;
using System.Text;

namespace Geo2D.App.Services;

/// <summary>
/// 查找并调用 OpenSees.exe 跑 Tcl（对齐 Scripts/tcl_mech/runner.py）。
/// 禁止 OpenSeesPy / 纯 Python 回退。下一步 SolveAsync（ElasticStatic）可接本类。
/// </summary>
public sealed class OpenSeesRunner
{
    /// <summary>查找 OpenSees.exe：GEO2D_OPENSEES_EXE → 程序目录上溯 → GEO2D_ROOT → PATH → 常见安装路径。不搜索工程目录。</summary>
    public static string? FindExe(string? hintDir = null)
    {
        var env = Environment.GetEnvironmentVariable("GEO2D_OPENSEES_EXE");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env))
            return Path.GetFullPath(env);

        var cands = new List<string>();
        void Add(params string[] parts) => cands.Add(Path.Combine(parts));

        var root = Environment.GetEnvironmentVariable("GEO2D_ROOT");
        if (!string.IsNullOrWhiteSpace(root))
        {
            Add(root, "solvers", "OpenSees.exe");
            Add(root, "artifacts", "solvers", "OpenSees.exe");
            Add(root, "tools", "OpenSees", "OpenSees.exe");
        }

        // 不从 hintDir（工程目录 / Tcl 所在目录）向上找。否则打开外来工程即可执行其中的 OpenSees.exe。
        _ = hintDir;
        foreach (var start in new[] { AppContext.BaseDirectory })
        {
            if (string.IsNullOrWhiteSpace(start)) continue;
            var dir = new DirectoryInfo(start);
            for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
            {
                Add(dir.FullName, "solvers", "OpenSees.exe");
                Add(dir.FullName, "artifacts", "solvers", "OpenSees.exe");
                Add(dir.FullName, "tools", "OpenSees", "OpenSees.exe");
            }
        }

        Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OpenSees", "OpenSees3.8.0", "bin", "OpenSees.exe");
        cands.Add(@"C:\OpenSees\OpenSees3.8.0\bin\OpenSees.exe");

        foreach (var c in cands)
        {
            try { if (File.Exists(c)) return Path.GetFullPath(c); } catch { /* ignore */ }
        }

        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(d)) continue;
            var p = Path.Combine(d.Trim(), "OpenSees.exe");
            try { if (File.Exists(p)) return Path.GetFullPath(p); } catch { /* ignore */ }
        }

        return null;
    }

    public sealed class RunResult
    {
        public int ExitCode { get; init; }
        public string Output { get; init; } = "";
        public string ExePath { get; init; } = "";
        public string TclPath { get; init; } = "";
        public bool Ok => ExitCode == 0 && HasMarker("ANALYZE_RC=0");

        /// <summary>成功标记独占一行，不能让阶段名称或错误消息中的同名文字通过校验。</summary>
        public bool HasMarker(string marker)
        {
            using var lines = new StringReader(Output);
            while (lines.ReadLine() is { } line)
            {
                if (marker.EndsWith('=') ? line.StartsWith(marker, StringComparison.Ordinal) : line == marker)
                    return true;
            }
            return false;
        }
    }

    /// <summary>
    /// 运行 Tcl；cwd = 脚本目录，argv 仅 basename（避免 OpenSees 中文绝对路径问题）。
    /// requireMarkers 默认 ANALYZE_RC=0 与 DISP_FILE_OK。
    /// </summary>
    public async Task<RunResult> RunTclAsync(
        string tclPath,
        Action<string>? onLine = null,
        IEnumerable<string>? requireMarkers = null,
        CancellationToken ct = default,
        string? hintDir = null,
        IEnumerable<string>? extraPathDirs = null)
    {
        if (!File.Exists(tclPath))
            throw new FileNotFoundException("Tcl 脚本不存在: " + tclPath, tclPath);

        var exe = FindExe(hintDir ?? Path.GetDirectoryName(tclPath))
                  ?? throw new FileNotFoundException(
                      "未找到 OpenSees.exe。请安装 OpenStrata2D（自带 solvers\\OpenSees.exe）或设置 GEO2D_OPENSEES_EXE。禁止 OpenSeesPy 回退。");

        var markers = (requireMarkers ?? new[] { "ANALYZE_RC=0", "DISP_FILE_OK" }).ToList();
        var cwd = Path.GetDirectoryName(Path.GetFullPath(tclPath))!;
        var psi = new ProcessStartInfo
        {
            FileName = exe,
            Arguments = $"\"{Path.GetFileName(tclPath)}\"",
            WorkingDirectory = cwd,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        var solversDir = Path.GetDirectoryName(exe)!;
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        var beside = Path.Combine(solversDir, OpenMpRuntime.DllFileName);
        if (File.Exists(beside) && !OpenMpRuntime.SupportsOpenSees(beside))
            throw new InvalidOperationException(
                "OpenSees.exe 同目录的 libiomp5md.dll 过旧，缺少 __kmpc_masked：" + beside +
                "。Windows 会优先加载这一份，进程以 rc=-1073741511 退出且没有日志。请换成 OpenSees 3.8 配套的运行库。");
        var openMpDir = OpenMpRuntime.FindDirectory(exe)
            ?? throw new FileNotFoundException(
                "未找到与 OpenSees 3.8 配套的 libiomp5md.dll（需要导出 __kmpc_masked）。" +
                "OpenSees.exe 同目录没有这份运行库时，Windows 会加载 PATH 上其他软件的旧版 Intel OpenMP" +
                "（例如 Midas GTS NX），进程以 rc=-1073741511 退出且没有任何日志。" +
                "请把配套的 libiomp5md.dll 放在 OpenSees.exe 同一目录。");
        // 可执行文件目录优先于 PATH。目录里没有 DLL 时，必须把配套目录排在系统 PATH 之前，
        // 否则会先命中 GTS NX 等旧版 libiomp5md.dll。
        var pathPrefix = openMpDir;
        if (!string.Equals(openMpDir, solversDir, StringComparison.OrdinalIgnoreCase))
            pathPrefix = pathPrefix + Path.PathSeparator + solversDir;
        // HardeningSoil.dll 由 MinGW gfortran 构建，LoadLibrary 需 libgfortran 等在 PATH 上
        foreach (var d in HsDllLocator.MingwRuntimeDirs().Reverse())
            pathPrefix = d + Path.PathSeparator + pathPrefix;
        if (extraPathDirs != null)
        {
            foreach (var d in extraPathDirs)
            {
                if (string.IsNullOrWhiteSpace(d)) continue;
                try
                {
                    var full = Path.GetFullPath(d);
                    if (Directory.Exists(full))
                        pathPrefix = full + Path.PathSeparator + pathPrefix;
                }
                catch { /* ignore */ }
            }
        }
        // openMpDir 必须排在 PATH 最前。extra / MinGW 目录里没有这份 DLL，但系统 PATH 上有旧版。
        if (!pathPrefix.StartsWith(openMpDir + Path.PathSeparator, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(pathPrefix, openMpDir, StringComparison.OrdinalIgnoreCase))
            pathPrefix = openMpDir + Path.PathSeparator + pathPrefix;
        psi.Environment["PATH"] = pathPrefix + Path.PathSeparator + path;
        var tclLib = ResolveTclLibrary(solversDir, openMpDir);
        if (tclLib != null
            && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TCL_LIBRARY")))
            psi.Environment["TCL_LIBRARY"] = tclLib;

        onLine?.Invoke($"[tcl-mech] OpenSees.exe={exe}");
        onLine?.Invoke($"[tcl-mech] libiomp={openMpDir}");
        if (tclLib != null)
            onLine?.Invoke($"[tcl-mech] TCL_LIBRARY={tclLib}");
        onLine?.Invoke($"[tcl-mech] tcl={tclPath}");
        foreach (var d in HsDllLocator.MingwRuntimeDirs())
            onLine?.Invoke($"[tcl-mech] mingw={d}");

        var sb = new StringBuilder();
        var outDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var errDone = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        void Append(string? line)
        {
            if (line == null) return;
            lock (sb)
            {
                sb.AppendLine(line);
                onLine?.Invoke(line);
            }
        }
        proc.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) outDone.TrySetResult();
            else Append(e.Data);
        };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) errDone.TrySetResult();
            else Append(e.Data);
        };
        ct.ThrowIfCancellationRequested();
        proc.Start();
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();

        await using var reg = ct.Register(() =>
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch { /* ignore */ }
        });
        try
        {
            await proc.WaitForExitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            try { if (!proc.HasExited) proc.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            try { await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false); }
            catch (TimeoutException) { }
            throw;
        }
        ct.ThrowIfCancellationRequested();
        try
        {
            await Task.WhenAll(outDone.Task, errDone.Task)
                .WaitAsync(TimeSpan.FromSeconds(5), ct)
                .ConfigureAwait(false);
        }
        catch (TimeoutException) { }

        string output;
        lock (sb)
        {
            output = sb.ToString();
        }
        var result = new RunResult { ExitCode = proc.ExitCode, Output = output, ExePath = exe, TclPath = tclPath };
        var missing = markers.Where(m => !result.HasMarker(m)).ToList();
        if (missing.Count > 0)
        {
            var hint = proc.ExitCode == unchecked((int)0xC0000139) && string.IsNullOrWhiteSpace(output)
                ? "OpenSees 在写出日志之前就退出了（0xC0000139，动态库入口不存在）。通常是加载了不配套的 libiomp5md.dll。\n"
                : "";
            throw new InvalidOperationException(
                $"OpenSees Tcl 失败 (rc={proc.ExitCode})；缺少标记 {string.Join(", ", missing)}。{hint}日志末尾：\n" +
                (output.Length > 2000 ? output[^2000..] : output));
        }

        return result;
    }

    /// <summary>
    /// 定位可用的 tcl8.6。先看 OpenSees.exe 上一级的 lib\tcl8.6，
    /// 开发输出和安装目录经常只有 exe、没有这份库，再改用配套运行库旁边的安装目录。
    /// </summary>
    public static string? ResolveTclLibrary(string solversDir, string? openMpDir)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<string>();
        void Add(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            try
            {
                var full = Path.GetFullPath(dir);
                if (!seen.Add(full)) return;
                candidates.Add(full);
            }
            catch { /* ignore */ }
        }

        var parent = Directory.GetParent(solversDir)?.FullName ?? solversDir;
        Add(Path.Combine(parent, "lib", "tcl8.6"));
        if (!string.IsNullOrWhiteSpace(openMpDir))
            Add(Path.Combine(Directory.GetParent(openMpDir)?.FullName ?? openMpDir, "lib", "tcl8.6"));

        foreach (var dir in OpenMpRuntime.CandidateDirectories(Path.Combine(solversDir, "OpenSees.exe")))
            Add(Path.Combine(Directory.GetParent(dir)?.FullName ?? dir, "lib", "tcl8.6"));

        foreach (var dir in candidates)
        {
            try
            {
                if (File.Exists(Path.Combine(dir, "init.tcl")))
                    return dir;
            }
            catch { /* ignore */ }
        }
        return null;
    }

    /// <summary>同步包装。取消令牌会结束整个进程树；产品链路不要传 <see cref="CancellationToken.None"/>。</summary>
    public RunResult RunTcl(string tclPath, Action<string>? onLine = null, IEnumerable<string>? requireMarkers = null, string? hintDir = null, IEnumerable<string>? extraPathDirs = null, CancellationToken ct = default)
        => RunTclAsync(tclPath, onLine, requireMarkers, ct, hintDir, extraPathDirs).GetAwaiter().GetResult();
}
