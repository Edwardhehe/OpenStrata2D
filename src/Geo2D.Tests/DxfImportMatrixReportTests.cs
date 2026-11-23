using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Geo2D.App.Services;
using netDxf;
using netDxf.Entities;
using netDxf.Tables;
using Xunit;

namespace Geo2D.Tests;

/// <summary>生成 docs/dxf-import-matrix.md 实机测试矩阵报告。</summary>
public class DxfImportMatrixReportTests
{
    static DxfImportMatrixReportTests() => DxfImportService.EnsureEncodings();

    [Fact]
    public void WriteMatrixReport()
    {
        var root = FindRepoRoot();
        var outDir = Path.Combine(root, "docs");
        Directory.CreateDirectory(outDir);
        var fixtureDir = Path.Combine(outDir, "dxf-fixtures");
        Directory.CreateDirectory(fixtureDir);

        var rows = new List<string>
        {
            "| 用例 | 版本 | LTSCALE | 导入成功 | 图层数 | 实体计数 | 备注 |",
            "|---|---|---|---|---|---|---|"
        };

        void Add(string name, string ver, string lt, bool ok, int layers, string ents, string note) =>
            rows.Add($"| {name} | {ver} | {lt} | {(ok ? "是" : "否")} | {layers} | {ents} | {note} |");

        // 1) 用户样例 LTSCALE=0 AC1024
        {
            var user = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp", "os2d_check.dxf");
            if (File.Exists(user))
            {
                var dest = Path.Combine(fixtureDir, "user_ltscale0_ac1024.dxf");
                File.Copy(user, dest, true);
                RunCase("LTSCALE=0 + AC1024（用户样例）", dest, Add);
            }
            else Add("LTSCALE=0 + AC1024（用户样例）", "AC1024", "0.0", false, 0, "-", "样例文件缺失");
        }

        // 2) 合成 LTSCALE=0
        {
            var p = Path.Combine(fixtureDir, "synth_lts0_ac1024.dxf");
            SaveLine(p);
            Patch(p, "ACADVER", "1", "AC1024");
            Patch(p, "LTSCALE", "40", "0.0");
            RunCase("LTSCALE=0 + AC1024（合成）", p, Add);
        }

        // 3) 正常 LTSCALE=1 多版本
        foreach (var (tag, ver) in new[] { ("2000", "AC1015"), ("2010", "AC1024"), ("2018", "AC1032") })
        {
            var p = Path.Combine(fixtureDir, $"ok_lts1_{tag}.dxf");
            SaveLine(p);
            Patch(p, "ACADVER", "1", ver);
            Patch(p, "LTSCALE", "40", "1.0");
            RunCase($"LTSCALE=1 正常 {tag}", p, Add);
        }

        // 4) 仅 LINE
        {
            var p = Path.Combine(fixtureDir, "only_lines.dxf");
            SaveLine(p);
            RunCase("仅 LINE", p, Add);
        }

        // 5) 闭合 LwPolyline
        {
            var p = Path.Combine(fixtureDir, "closed_lwpoly.dxf");
            var doc = new DxfDocument();
            var soil = new Layer("SOIL");
            doc.Entities.Add(new Polyline2D(new[] { new Vector2(0, 0), new Vector2(20, 0), new Vector2(20, -10), new Vector2(0, -10) }, true) { Layer = soil });
            doc.Save(p);
            RunCase("闭合 LwPolyline（土层）", p, Add);
        }

        // 6) 开多段线+圆弧
        {
            var p = Path.Combine(fixtureDir, "open_bulge_arc.dxf");
            DxfImportService.WriteLineSample(p);
            RunCase("开多段线+圆弧（WriteLineSample）", p, Add);
        }

        // 7) R12 过低版本
        {
            var p = Path.Combine(fixtureDir, "r12_ac1009.dxf");
            SaveLine(p);
            Patch(p, "ACADVER", "1", "AC1009");
            RunCase("R12/AC1009 过低版本", p, Add);
        }

        // 8) 中文图层 ANSI_936
        {
            var p = Path.Combine(fixtureDir, "cn_layer.dxf");
            SaveLine(p, "土层");
            Patch(p, "LTSCALE", "40", "0.0");
            RunCase("中文图层名 + LTSCALE=0", p, Add);
        }

        // 9) 空 ENTITIES
        {
            var p = Path.Combine(fixtureDir, "empty_entities.dxf");
            new DxfDocument().Save(p);
            RunCase("空 ENTITIES", p, Add);
        }

        var md = new StringBuilder();
        md.AppendLine("# DXF 导入测试矩阵");
        md.AppendLine();
        md.AppendLine($"生成时间（Asia/Shanghai）：{DateTime.Now:yyyy-MM-dd HH:mm:ss} UTC+8");
        md.AppendLine();
        md.AppendLine("通过 `DxfImportService.Load` 实机验证（含 `$LTSCALE≤0` 文本预处理）。");
        md.AppendLine();
        md.AppendLine(string.Join("\n", rows));
        md.AppendLine();
        md.AppendLine("## 复验");
        md.AppendLine();
        md.AppendLine("```bash");
        md.AppendLine("dotnet test src/Geo2D.Tests/Geo2D.Tests.csproj --filter FullyQualifiedName~DxfImport");
        md.AppendLine("```");
        md.AppendLine();
        md.AppendLine("样例夹具目录：`docs/dxf-fixtures/`。用户原始样例：`%LOCALAPPDATA%\\Temp\\os2d_check.dxf`。");

        var reportPath = Path.Combine(outDir, "dxf-import-matrix.md");
        File.WriteAllText(reportPath, md.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        Assert.True(File.Exists(reportPath));
    }

    static void RunCase(string name, string path, Action<string, string, string, bool, int, string, string> add)
    {
        var (ver, lt) = ReadHeader(path);
        try
        {
            var svc = new DxfImportService();
            var layers = svc.Load(path);
            var ents = $"closed={layers.Sum(l => l.ClosedPolylines)} open={layers.Sum(l => l.OpenPolylines)} lines={layers.Sum(l => l.Lines)} arcs={layers.Sum(l => l.Arcs)}";
            var note = svc.LastLoadRewroteLtScale ? "已预处理 LTSCALE→1.0" : "直接加载";
            add(name, ver, lt, true, layers.Count, ents, note);
        }
        catch (Exception ex)
        {
            add(name, ver, lt, false, 0, "-", ex.Message.Replace("|", "/").Replace("\n", " "));
        }
    }

    static (string ver, string lt) ReadHeader(string path)
    {
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(path));
        string Grab(string varName, string code)
        {
            var m = Regex.Match(text, @"\$" + Regex.Escape(varName) + @"\s*\r?\n\s*" + Regex.Escape(code) + @"\s*\r?\n([^\r\n]+)", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.Trim() : "?";
        }
        return (Grab("ACADVER", "1"), Grab("LTSCALE", "40"));
    }

    static void SaveLine(string path, string? layerName = null)
    {
        var doc = new DxfDocument();
        var line = new Line(new Vector2(0, 0), new Vector2(10, 0));
        if (layerName != null) line.Layer = new Layer(layerName);
        doc.Entities.Add(line);
        doc.Save(path);
    }

    static void Patch(string path, string varName, string groupCode, string newValue)
    {
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(path));
        var re = new Regex(
            @"(\$" + Regex.Escape(varName) + @"\s*\r?\n\s*" + Regex.Escape(groupCode) + @"\s*\r?\n)([^\r\n]+)",
            RegexOptions.IgnoreCase);
        text = re.Replace(text, m => m.Groups[1].Value + newValue, 1);
        File.WriteAllBytes(path, Encoding.Latin1.GetBytes(text));
    }

    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "OpenStrata2D.sln")) ||
                File.Exists(Path.Combine(dir.FullName, "src", "Geo2D.App", "Geo2D.App.csproj")))
                return dir.FullName;
            // bin/Debug/net8.0-windows -> climb
            dir = dir.Parent;
        }
        // fallback: relative from tests output
        var guess = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        if (Directory.Exists(Path.Combine(guess, "docs"))) return guess;
        guess = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        return guess;
    }
}
