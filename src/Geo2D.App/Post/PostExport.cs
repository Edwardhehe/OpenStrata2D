using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace Geo2D.App.Post;

/// <summary>导出表：表头 + 行（double / string）。</summary>
public sealed record ExportTable(string Name, string[] Headers, List<object[]> Rows);

/// <summary>结果导出：CSV（UTF-8 BOM）、Excel（最小 OpenXML，无第三方依赖）、VTU/PVD 复制。</summary>
public static class PostExport
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static ExportTable Nodes(PostData d, PostTarget t)
    {
        var rows = new List<object[]>();
        foreach (var (n, p) in d.Nodes.OrderBy(kv => kv.Key))
        {
            var u = t.Disp.GetValueOrDefault(n);
            rows.Add(new object[] { (double)n, p.X, p.Y, u.Ux * 1000, u.Uy * 1000, Math.Sqrt(u.Ux * u.Ux + u.Uy * u.Uy) * 1000 });
        }
        return new ExportTable("nodes", new[] { "node", "x_m", "y_m", "ux_mm", "uy_mm", "umag_mm" }, rows);
    }

    public static ExportTable Elements(PostData d, PostTarget t)
    {
        var rows = new List<object[]>();
        var fr = PostPlastic.Fractions(t);
        foreach (var (tag, conn, reg) in d.Cells)
        {
            double V(PostQuantity q) => PostService.ElementValue(d, t, tag, reg, q) * 1e-3;
            double cx = conn.Average(n => d.Nodes[n].X), cy = conn.Average(n => d.Nodes[n].Y);
            rows.Add(new object[] { (double)tag, (double)reg, cx, cy, V(PostQuantity.Sxx), V(PostQuantity.Syy), V(PostQuantity.Txy),
                V(PostQuantity.S1), V(PostQuantity.S3), V(PostQuantity.PorePressure), fr.GetValueOrDefault(tag) });
        }
        return new ExportTable("elements", new[] { "element", "region", "xc_m", "yc_m", "sxx_kPa", "syy_kPa", "txy_kPa", "s1_kPa", "s3_kPa", "pore_kPa", "plastic_fraction" }, rows);
    }

    public static ExportTable Members(PostTarget t)
    {
        var rows = new List<object[]>();
        foreach (var m in t.Members)
            foreach (var e in m.Elements)
                foreach (var (end, x, y, f) in new[] { ("i", e.Xi, e.Yi, e.AtI), ("j", e.Xj, e.Yj, e.AtJ) })
                    rows.Add(new object[] { (double)m.Id, m.Name, m.Type, (double)e.Tag, end, x, y, f.N * 1e-3, f.V * 1e-3, f.M * 1e-3 });
        return new ExportTable("members", new[] { "member", "name", "type", "element", "end", "x_m", "y_m", "N_kN", "V_kN", "M_kNm" }, rows);
    }

    public static ExportTable Section(PostQuantity q, IEnumerable<SectionPoint> pts) =>
        new("section", new[] { "s_m", "x_m", "y_m", PostSection.Column(q) }, pts.Select(p => new object[] { p.S, p.X, p.Y, p.Value }).ToList());

    private static string Cell(object v) => v is double x ? x.ToString("R", Inv) : Quote(v?.ToString() ?? "");
    private static string Quote(string s) => s.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;

    public static string Csv(ExportTable t)
    {
        var sb = new StringBuilder();
        sb.Append(string.Join(",", t.Headers)).Append("\r\n");
        foreach (var r in t.Rows) sb.Append(string.Join(",", r.Select(Cell))).Append("\r\n");
        return sb.ToString();
    }

    public static void WriteCsv(string path, ExportTable t) => File.WriteAllText(path, Csv(t), new UTF8Encoding(true));

    /// <summary>最小 xlsx：每表一个工作表，字符串用 inlineStr。</summary>
    public static void WriteXlsx(string path, IReadOnlyList<ExportTable> tables)
    {
        if (File.Exists(path)) File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Put(string name, string xml)
        {
            var e = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
            w.Write(xml);
        }
        const string ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string rns = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var ct = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
            + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>"
            + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>");
        for (int i = 1; i <= tables.Count; i++)
            ct.Append($"<Override PartName=\"/xl/worksheets/sheet{i}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
        Put("[Content_Types].xml", ct.Append("</Types>").ToString());
        Put("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
        var wb = new StringBuilder($"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"{ns}\" xmlns:r=\"{rns}\"><sheets>");
        var rel = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
        for (int i = 1; i <= tables.Count; i++)
        {
            wb.Append($"<sheet name=\"{SecurityElement.Escape(tables[i - 1].Name)}\" sheetId=\"{i}\" r:id=\"rId{i}\"/>");
            rel.Append($"<Relationship Id=\"rId{i}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i}.xml\"/>");
        }
        Put("xl/workbook.xml", wb.Append("</sheets></workbook>").ToString());
        Put("xl/_rels/workbook.xml.rels", rel.Append("</Relationships>").ToString());
        for (int i = 1; i <= tables.Count; i++)
        {
            var t = tables[i - 1];
            var sb = new StringBuilder($"<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"{ns}\"><sheetData>");
            void Row(int r, IEnumerable<object> cells)
            {
                sb.Append($"<row r=\"{r}\">");
                int c = 0;
                foreach (var v in cells)
                {
                    var refc = Col(c++) + r;
                    if (v is double x && double.IsFinite(x)) sb.Append($"<c r=\"{refc}\"><v>{x.ToString("R", Inv)}</v></c>");
                    else sb.Append($"<c r=\"{refc}\" t=\"inlineStr\"><is><t>{SecurityElement.Escape(v?.ToString() ?? "")}</t></is></c>");
                }
                sb.Append("</row>");
            }
            Row(1, t.Headers);
            for (int r = 0; r < t.Rows.Count; r++) Row(r + 2, t.Rows[r]);
            Put($"xl/worksheets/sheet{i}.xml", sb.Append("</sheetData></worksheet>").ToString());
        }
    }

    private static string Col(int c) { var s = ""; c++; while (c > 0) { var m = (c - 1) % 26; s = (char)('A' + m) + s; c = (c - 1) / 26; } return s; }

    /// <summary>复制 results/ 下的 VTU 与 PVD 到 export/vtu/（PVD 引用为相对路径，复制后仍有效）。</summary>
    public static int CopyVtu(string projectDir, string exportDir)
    {
        var src = Path.Combine(projectDir, "results"); var dst = Path.Combine(exportDir, "vtu");
        if (!Directory.Exists(src)) return 0;
        Directory.CreateDirectory(dst);
        int n = 0;
        foreach (var f in Directory.EnumerateFiles(src).Where(f => f.EndsWith(".vtu", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".pvd", StringComparison.OrdinalIgnoreCase)))
        { File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true); n++; }
        return n;
    }

    /// <summary>全部导出到 &lt;工程&gt;/export/，返回生成的文件列表。</summary>
    public static List<string> ExportAll(string projectDir, PostData d, PostTarget t, ExportTable? section)
    {
        var dir = Path.Combine(projectDir, "export"); Directory.CreateDirectory(dir);
        var tables = new List<ExportTable> { Nodes(d, t), Elements(d, t) };
        if (t.Members.Count > 0) tables.Add(Members(t));
        if (section != null && section.Rows.Count > 0) tables.Add(section);
        var files = new List<string>();
        foreach (var tb in tables)
        {
            var f = Path.Combine(dir, tb.Name + ".csv"); WriteCsv(f, tb); files.Add(f);
        }
        var x = Path.Combine(dir, "results.xlsx"); WriteXlsx(x, tables); files.Add(x);
        var n = CopyVtu(projectDir, dir); files.Add(Path.Combine(dir, $"vtu（{n} 个 VTU-PVD）"));
        return files;
    }
}
