using System.IO;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Geo2D.Tests;

/// <summary>界面复核后补上的守卫：非有限数、外来库、工程锁、求解器不从工程目录加载。</summary>
public class GuiHardeningTests
{
    [Fact]
    public void UndoCapture_DoesNotThrow_OnNonFinite()
    {
        var p = new ProjectData();
        p.Materials.Add(new MaterialModel { Id = 1, Name = "soil", E = double.NaN });
        var json = UndoService.Capture(p);
        Assert.Contains("NaN", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Load_Rejects_ForeignSqlite()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_foreign_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var dbPath = Path.Combine(dir, "project.db");
        try
        {
            using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath }.ToString()))
            {
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "CREATE TABLE users(id INTEGER)";
                cmd.ExecuteNonQuery();
            }
            var db = new ProjectDbService();
            var ex = Assert.Throws<InvalidDataException>(() => db.Load(dir));
            Assert.Contains("meta", ex.Message, StringComparison.Ordinal);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void CreateNew_Allows_Semicolon_In_DirectoryName()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d;semi_" + Guid.NewGuid().ToString("N"));
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            Assert.True(File.Exists(p.DbPath));
            Assert.Contains(";", p.DbPath, StringComparison.Ordinal);
            var again = db.Load(dir);
            Assert.Equal(p.DbPath, again.DbPath);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void ProjectLock_Blocks_OtherThread_Then_Releases()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_lock_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            using var held = ProjectSessionLock.Acquire(dir);
            Exception? ex = null;
            var t = new Thread(() =>
            {
                try { using var other = ProjectSessionLock.Acquire(dir); }
                catch (Exception e) { ex = e; }
            });
            t.Start();
            t.Join();
            Assert.IsType<IOException>(ex);
        }
        finally
        {
            using var again = ProjectSessionLock.Acquire(dir);
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void FindDll_Ignores_Project_Directory()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "geo2d_untrusted_" + Guid.NewGuid().ToString("N"));
        var planted = Path.Combine(tmp, "solvers", "MohrCoulomb.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(planted)!);
        File.WriteAllBytes(planted, new byte[] { 0x4D, 0x5A });
        var prev = Environment.GetEnvironmentVariable("GEO2D_MC_PLUGIN");
        try
        {
            Environment.SetEnvironmentVariable("GEO2D_MC_PLUGIN", null);
            var found = McDllLocator.FindDll(tmp);
            Assert.NotEqual(Path.GetFullPath(planted), found);
        }
        finally
        {
            Environment.SetEnvironmentVariable("GEO2D_MC_PLUGIN", prev);
            try { Directory.Delete(tmp, true); } catch { }
        }
    }
}
