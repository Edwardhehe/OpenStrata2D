using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Geo2D.App.Models;
using Geo2D.App.Services;
using Geo2D.App.ViewModels;
using Xunit;

namespace Geo2D.Tests;

/// <summary>Drucker-Prager 已移除：界面不能新建，旧工程能打开，求解拒绝且不改类型。</summary>
public class RemovedDruckerPragerTests
{
    /// <summary>匹配已移除的建模语法：addmat &lt;名&gt; dp|druckerprager|drucker-prager。</summary>
    static readonly Regex LegacyAddMatDp = new(
        @"addmat\s+\S+\s+(dp|druckerprager|drucker-prager)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>从测试输出目录回溯到含 OpenStrata2D.sln 的仓库根。</summary>
    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpenStrata2D.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException(AppContext.BaseDirectory);
    }

    /// <summary>收集算例与 e2e 画线脚本，供静态扫描。</summary>
    static IEnumerable<string> DrawScriptFiles(string root)
    {
        var exDir = Path.Combine(root, "examples");
        if (Directory.Exists(exDir))
            foreach (var f in Directory.EnumerateFiles(exDir, "*.txt", SearchOption.AllDirectories))
                yield return f;
        var e2eDir = Path.Combine(root, "tests", "e2e");
        if (Directory.Exists(e2eDir))
            foreach (var f in Directory.EnumerateFiles(e2eDir, "*.txt", SearchOption.TopDirectoryOnly))
                yield return f;
    }
    [Fact]
    public void Editor_Dropdown_Has_No_DruckerPrager()
    {
        var vm = MaterialEditorViewModel.Create(false, 1);
        Assert.DoesNotContain(vm.ModelTypes, t =>
            t.TypeKey.Contains("Drucker", StringComparison.OrdinalIgnoreCase)
            || t.Label.Contains("Drucker", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(MainViewModel.MaterialTypes, t =>
            t.Contains("Drucker", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void OldProject_Load_KeepsType_SolveWriter_Rejects()
    {
        var dir = Path.Combine(Path.GetTempPath(), "geo2d_removed_dp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var db = new ProjectDbService();
            var p = db.CreateNew(dir);
            p.Materials.Add(new MaterialModel
            {
                Id = 1, Name = "old-dp", Type = "DruckerPrager",
                E = 30e6, Nu = 0.3, Rho = 1800, C = 10e3, Phi = 30, Psi = 0
            });
            p.Regions.Add(new RegionModel { Id = 1, Name = "soil", MaterialId = 1 });
            db.Save(p);
            var loaded = db.Load(p.DbPath);
            var mat = Assert.Single(loaded.Materials, m => m.Name == "old-dp");
            Assert.Equal("DruckerPrager", mat.Type);
            Assert.Equal(10e3, mat.C);
            Assert.Equal(30, mat.Phi);

            var mesh = new MeshTablesData
            {
                Nodes =
                {
                    new MeshNodeRow { Id = 1, X = 0, Y = 0 },
                    new MeshNodeRow { Id = 2, X = 1, Y = 0 },
                    new MeshNodeRow { Id = 3, X = 1, Y = 1 },
                    new MeshNodeRow { Id = 4, X = 0, Y = 1 },
                },
                Elements =
                {
                    new MeshElementRow { Id = 1, ElemType = "quad", N1 = 1, N2 = 2, N3 = 3, N4 = 4, RegionId = 1 },
                },
            };
            var ex = Assert.Throws<InvalidOperationException>(() =>
                TclDpStaticWriter.BuildFromProject(loaded, mesh));
            Assert.Contains("old-dp", ex.Message);
            Assert.Contains("已移除", ex.Message);
            Assert.Contains("不会把它自动换成", ex.Message);
            Assert.Equal("DruckerPrager", loaded.Materials.Single(m => m.Name == "old-dp").Type);
            Assert.False(File.Exists(Path.Combine(dir, "results", "dp_static.tcl")));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* 临时目录 */ }
        }
    }

    [Fact]
    public void SampleAndE2e_Scripts_Do_Not_Use_Removed_AddMat_Dp()
    {
        var root = RepoRoot();
        var files = DrawScriptFiles(root).ToList();
        Assert.True(files.Count > 10, $"未找到算例脚本，仅 {files.Count} 个；根目录={root}");

        var hits = new List<string>();
        foreach (var f in files)
        {
            var text = File.ReadAllText(f);
            if (!LegacyAddMatDp.IsMatch(text)) continue;
            var line = 0;
            foreach (var l in File.ReadLines(f))
            {
                line++;
                if (LegacyAddMatDp.IsMatch(l))
                    hits.Add($"{Path.GetRelativePath(root, f)}:{line}: {l.Trim()}");
            }
        }

        Assert.True(hits.Count == 0,
            "以下算例/测试脚本仍使用已移除的 addmat … dp（应改为 addmat … mc）：\n" + string.Join("\n", hits));
    }

    [Fact]
    public void Embedded_Demo_Scripts_Do_Not_Use_Removed_AddMat_Dp()
    {
        // UiAudit 的演示/录屏脚本把画线命令内嵌在 C# 字符串里，同样是可执行入口，一并扫描。
        var root = RepoRoot();
        var srcDir = Path.Combine(root, "src", "Geo2D.App");
        Assert.True(Directory.Exists(srcDir), "未找到 src/Geo2D.App：" + srcDir);

        var hits = new List<string>();
        foreach (var f in Directory.EnumerateFiles(srcDir, "*.cs", SearchOption.AllDirectories))
        {
            if (f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")) continue;
            if (f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;
            var line = 0;
            foreach (var l in File.ReadLines(f))
            {
                line++;
                if (LegacyAddMatDp.IsMatch(l))
                    hits.Add($"{Path.GetRelativePath(root, f)}:{line}: {l.Trim()}");
            }
        }

        Assert.True(hits.Count == 0,
            "以下内嵌演示脚本仍使用已移除的 addmat … dp（应改为 addmat … mc）：\n" + string.Join("\n", hits));
    }
}
