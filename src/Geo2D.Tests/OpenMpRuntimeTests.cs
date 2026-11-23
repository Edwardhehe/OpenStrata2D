using System.IO;
using Geo2D.App.Services;
using Xunit;

namespace Geo2D.Tests;

/// <summary>
/// OpenSees 3.8 必须加载带 __kmpc_masked 的 libiomp5md.dll。
/// 本机 PATH 上 Midas GTS NX 的旧版没有这个入口，进程会以 0xC0000139 空日志退出。
/// </summary>
public class OpenMpRuntimeTests
{
    private static string? ArtifactsDll()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            var dll = Path.Combine(dir.FullName, "artifacts", "solvers", OpenMpRuntime.DllFileName);
            if (File.Exists(dll)) return dll;
        }
        return null;
    }

    [Fact]
    public void ArtifactsOpenMp_ExportsMaskedEntryPoints()
    {
        var dll = ArtifactsDll();
        if (dll == null) return;
        Assert.True(OpenMpRuntime.SupportsOpenSees(dll));
    }

    [Fact]
    public void GtsNxOpenMp_MissingMaskedEntry_IsRejected()
    {
        var gts = Path.Combine(@"C:\Program Files\midas\GTS NX\iop\code\bin", OpenMpRuntime.DllFileName);
        if (!File.Exists(gts)) return;
        Assert.False(OpenMpRuntime.SupportsOpenSees(gts));
    }

    [Fact]
    public void FindDirectory_BareExe_DoesNotSelectGtsNx()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_iomp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var exe = Path.Combine(dir, "OpenSees.exe");
        File.WriteAllBytes(exe, new byte[] { 0x4D, 0x5A });
        try
        {
            var found = OpenMpRuntime.FindDirectory(exe);
            var artifacts = ArtifactsDll();
            if (artifacts == null && found == null) return;
            Assert.False(string.IsNullOrWhiteSpace(found));
            Assert.NotEqual(
                @"C:\Program Files\midas\GTS NX\iop\code\bin",
                found,
                StringComparer.OrdinalIgnoreCase);
            Assert.True(File.Exists(Path.Combine(found!, "OpenSees.exe")));
            Assert.True(OpenMpRuntime.SupportsOpenSees(Path.Combine(found, OpenMpRuntime.DllFileName)));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }

    [Fact]
    public void ResolveTclLibrary_BareSolversDir_FindsInitTcl()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_tcl_" + Guid.NewGuid().ToString("N"));
        var solvers = Path.Combine(dir, "solvers");
        Directory.CreateDirectory(solvers);
        try
        {
            var openMp = OpenMpRuntime.FindDirectory(Path.Combine(solvers, "OpenSees.exe"));
            var tcl = OpenSeesRunner.ResolveTclLibrary(solvers, openMp);
            if (tcl == null && ArtifactsDll() == null) return;
            Assert.False(string.IsNullOrWhiteSpace(tcl));
            Assert.True(File.Exists(Path.Combine(tcl!, "init.tcl")));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }
    }
}
