using System.IO;
using System.Text;

namespace Geo2D.App.Services;

/// <summary>
/// OpenSees 3.8 启动时要加载的 Intel OpenMP 运行库。
/// 可执行文件旁边没有配套的 libiomp5md.dll 时，Windows 会按 PATH 找到其他软件自带的旧版
/// （本机上是 Midas GTS NX）。旧版没有 <c>__kmpc_masked</c> / <c>__kmpc_end_masked</c>，
/// 进程以 0xC0000139 退出，标准输出和标准错误都是空的。
/// </summary>
public static class OpenMpRuntime
{
    public const string DllFileName = "libiomp5md.dll";

    /// <summary>OpenSees 3.8 导入、而旧版 Intel OpenMP 没有的入口。</summary>
    public static readonly string[] RequiredSymbols = ["__kmpc_masked", "__kmpc_end_masked"];

    /// <summary>这份 DLL 是否导出 OpenSees 3.8 需要的入口。读导出表，不把它载入当前进程。</summary>
    public static bool SupportsOpenSees(string dllPath)
    {
        if (string.IsNullOrWhiteSpace(dllPath) || !File.Exists(dllPath))
            return false;
        try
        {
            var bytes = File.ReadAllBytes(dllPath);
            foreach (var name in RequiredSymbols)
            {
                if (!Exports(bytes, name))
                    return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 找一份能给指定 OpenSees.exe 用的 libiomp5md.dll 所在目录。
    /// 只接受「目录里同时有 OpenSees.exe」的那一份，因此不会选中只有旧版运行库的 GTS NX。
    /// 找不到则返回 null。
    /// </summary>
    public static string? FindDirectory(string exePath)
    {
        foreach (var dir in CandidateDirectories(exePath))
        {
            var dll = Path.Combine(dir, DllFileName);
            if (File.Exists(Path.Combine(dir, "OpenSees.exe")) && SupportsOpenSees(dll))
                return dir;
        }
        return null;
    }

    /// <summary>按启动 OpenSees 的优先顺序枚举可能放有配套运行库的目录。</summary>
    public static IEnumerable<string> CandidateDirectories(string exePath)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var yielded = new List<string>();

        void Add(string? dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            string full;
            try { full = Path.GetFullPath(dir.Trim()); }
            catch { return; }
            if (!seen.Add(full)) return;
            if (!Directory.Exists(full)) return;
            yielded.Add(full);
        }

        string? exeDir = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(exePath))
                exeDir = Path.GetDirectoryName(Path.GetFullPath(exePath));
        }
        catch { /* ignore */ }

        Add(exeDir);

        void AddRoots(string? root)
        {
            if (string.IsNullOrWhiteSpace(root)) return;
            Add(Path.Combine(root, "solvers"));
            Add(Path.Combine(root, "artifacts", "solvers"));
            Add(Path.Combine(root, "tools", "OpenSees"));
        }

        AddRoots(Environment.GetEnvironmentVariable("GEO2D_ROOT"));

        foreach (var start in new[] { exeDir, AppContext.BaseDirectory })
        {
            if (string.IsNullOrWhiteSpace(start)) continue;
            var dir = new DirectoryInfo(start);
            for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
                AddRoots(dir.FullName);
        }

        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OpenSees", "OpenSees3.8.0", "bin"));
        Add(@"C:\OpenSees\OpenSees3.8.0\bin");

        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(d)) continue;
            Add(d.Trim());
        }

        return yielded;
    }

    /// <summary>导出表里是否有这个 ASCII 符号名。</summary>
    internal static bool Exports(byte[] bytes, string symbol)
    {
        if (bytes.Length < 0x40 || bytes[0] != (byte)'M' || bytes[1] != (byte)'Z')
            return false;
        int pe = ReadI32(bytes, 0x3C);
        if (pe <= 0 || pe + 24 >= bytes.Length)
            return false;
        if (bytes[pe] != (byte)'P' || bytes[pe + 1] != (byte)'E' || bytes[pe + 2] != 0 || bytes[pe + 3] != 0)
            return false;

        int coff = pe + 4;
        int sections = ReadU16(bytes, coff + 2);
        int optionalSize = ReadU16(bytes, coff + 16);
        int optional = coff + 20;
        if (sections <= 0 || sections > 96 || optionalSize < 96 || optional + optionalSize > bytes.Length)
            return false;

        int magic = ReadU16(bytes, optional);
        int dataDir = magic switch
        {
            0x10B => optional + 96,
            0x20B => optional + 112,
            _ => -1,
        };
        if (dataDir < 0 || dataDir + 8 > bytes.Length)
            return false;

        int exportRva = ReadI32(bytes, dataDir);
        int exportSize = ReadI32(bytes, dataDir + 4);
        if (exportRva <= 0 || exportSize <= 0)
            return false;

        int sectionTable = optional + optionalSize;
        int RvaToOffset(int rva)
        {
            if (rva <= 0) return -1;
            for (int i = 0; i < sections; i++)
            {
                int s = sectionTable + i * 40;
                if (s + 40 > bytes.Length) return -1;
                int virtualSize = ReadI32(bytes, s + 8);
                int virtualAddress = ReadI32(bytes, s + 12);
                int rawSize = ReadI32(bytes, s + 16);
                int rawPointer = ReadI32(bytes, s + 20);
                int span = Math.Max(virtualSize, rawSize);
                if (span <= 0 || rva < virtualAddress || rva >= virtualAddress + span)
                    continue;
                long offset = (long)rawPointer + (rva - virtualAddress);
                if (offset < 0 || offset >= bytes.Length) return -1;
                return (int)offset;
            }
            return -1;
        }

        int exportOffset = RvaToOffset(exportRva);
        if (exportOffset < 0 || exportOffset + 40 > bytes.Length)
            return false;

        int nameCount = ReadI32(bytes, exportOffset + 24);
        int namesRva = ReadI32(bytes, exportOffset + 32);
        if (nameCount <= 0 || nameCount > 200_000)
            return false;
        int namesOffset = RvaToOffset(namesRva);
        if (namesOffset < 0)
            return false;

        var needle = Encoding.ASCII.GetBytes(symbol);
        for (int i = 0; i < nameCount; i++)
        {
            int entry = namesOffset + i * 4;
            if (entry + 4 > bytes.Length) return false;
            int nameOffset = RvaToOffset(ReadI32(bytes, entry));
            if (nameOffset < 0) continue;
            if (EqualsCString(bytes, nameOffset, needle))
                return true;
        }
        return false;
    }

    private static bool EqualsCString(byte[] bytes, int offset, byte[] needle)
    {
        if (offset < 0 || offset + needle.Length >= bytes.Length)
            return false;
        for (int i = 0; i < needle.Length; i++)
        {
            if (bytes[offset + i] != needle[i])
                return false;
        }
        return bytes[offset + needle.Length] == 0;
    }

    private static int ReadU16(byte[] bytes, int offset) => bytes[offset] | (bytes[offset + 1] << 8);

    private static int ReadI32(byte[] bytes, int offset) =>
        bytes[offset]
        | (bytes[offset + 1] << 8)
        | (bytes[offset + 2] << 16)
        | (bytes[offset + 3] << 24);
}
