using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Geo2D.App.Services;

/// <summary>
/// 同一工程目录跨进程互斥。崩溃后互斥量会被标记为遗弃，下一个打开者可以接手。
/// 同一线程重复获取是可重入的，因此同一进程里重新打开当前工程不会把自己锁住。
/// </summary>
public sealed class ProjectSessionLock : IDisposable
{
    private readonly Mutex _mutex;
    private bool _held;

    private ProjectSessionLock(Mutex mutex)
    {
        _mutex = mutex;
        _held = true;
    }

    /// <summary>拿不到锁时抛出 <see cref="IOException"/>。</summary>
    public static ProjectSessionLock Acquire(string projectDir)
    {
        var full = Path.GetFullPath(projectDir)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(full.ToUpperInvariant())));
        var mutex = new Mutex(false, @"Local\OpenStrata2D.Project." + hash);
        try
        {
            if (!mutex.WaitOne(0))
            {
                mutex.Dispose();
                throw new IOException("PROJECT_IN_USE");
            }
        }
        catch (AbandonedMutexException)
        {
            // 上一个进程已退出且未释放；当前调用已经拥有该互斥量。
        }
        return new ProjectSessionLock(mutex);
    }

    public void Dispose()
    {
        if (!_held) return;
        _held = false;
        try { _mutex.ReleaseMutex(); }
        catch { /* 非持有线程或已释放 */ }
        _mutex.Dispose();
    }
}
