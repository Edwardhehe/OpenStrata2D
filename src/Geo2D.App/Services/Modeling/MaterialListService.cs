using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Geo2D.App.Models;
using Geo2D.App.Post;

namespace Geo2D.App.Services;

/// <summary>材料列表：重新编号、Excel 导入/导出（对齐列表窗右侧按钮）。</summary>
public static class MaterialListService
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static readonly string[] ExcelHeaders =
    {
        "id", "name", "type", "E", "nu", "rho", "c", "phi", "psi", "k0", "k", "element_family", "notes", "props_json"
    };

    /// <summary>按当前顺序把材料 Id 重排为 1..n，并改写面/属性/模板/施工阶段换材料引用。</summary>
    public static int Renumber(
        IList<MaterialModel> materials,
        IEnumerable<RegionModel>? regions = null,
        IEnumerable<FaceProp>? faceProps = null,
        IEnumerable<StructTemplate>? templates = null,
        IEnumerable<StageModel>? stages = null)
    {
        if (materials.Count == 0) return 0;
        var map = new Dictionary<long, long>();
        for (int i = 0; i < materials.Count; i++)
        {
            long neu = i + 1;
            map[materials[i].Id] = neu;
            materials[i].Id = neu;
        }
        void Remap(ref long? id)
        {
            if (id is long old && map.TryGetValue(old, out var neu)) id = neu;
        }
        if (regions != null)
            foreach (var r in regions) { var id = r.MaterialId; Remap(ref id); r.MaterialId = id; }
        if (faceProps != null)
            foreach (var f in faceProps) { var id = f.MaterialId; Remap(ref id); f.MaterialId = id; }
        if (templates != null)
            foreach (var t in templates) { var id = t.MaterialId; Remap(ref id); t.MaterialId = id; }
        if (stages != null)
        {
            foreach (var s in stages)
            {
                foreach (var it in s.Items)
                {
                    if (it.Kind is "change_mat" or "mat" && it.Value is double mv && map.TryGetValue((long)mv, out var neu))
                        it.Value = neu;
                }
            }
        }
        return materials.Count;
    }

    public static ExportTable ToTable(IEnumerable<MaterialModel> materials)
    {
        var rows = new List<object[]>();
        foreach (var m in materials.OrderBy(x => x.Id))
        {
            static object D(double? v) => v is double x ? x : "";
            rows.Add(new object[]
            {
                (double)m.Id, m.Name, m.Type,
                D(m.E), D(m.Nu), D(m.Rho), D(m.C), D(m.Phi), D(m.Psi),
                D(m.K0), D(m.Permeability),
                m.ElementFamily, m.Notes ?? "", m.PropsJson ?? ""
            });
        }
        return new ExportTable("materials", ExcelHeaders, rows);
    }

    public static void ExportXlsx(string path, IEnumerable<MaterialModel> materials) =>
        PostExport.WriteXlsx(path, new[] { ToTable(materials) });

    public static void ExportCsv(string path, IEnumerable<MaterialModel> materials) =>
        PostExport.WriteCsv(path, ToTable(materials));

    /// <summary>从 CSV 或本程序写出的 xlsx 读入材料行（按 name 合并或追加）。</summary>
    public static List<MaterialModel> ReadExcel(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".csv" or ".txt") return ParseRows(ReadCsvRows(path));
        if (ext is ".xlsx") return ParseRows(ReadXlsxRows(path));
        throw new InvalidOperationException("unsupported material excel: " + ext);
    }

    /// <summary>合并到现有列表：同名覆盖字段，新名追加新 Id。</summary>
    public static int Merge(IList<MaterialModel> target, IEnumerable<MaterialModel> incoming)
    {
        int n = 0;
        long next = target.Count == 0 ? 1 : target.Max(m => m.Id) + 1;
        foreach (var src in incoming)
        {
            var hit = target.FirstOrDefault(m => string.Equals(m.Name, src.Name, StringComparison.OrdinalIgnoreCase));
            if (hit == null)
            {
                src.Id = next++;
                target.Add(src);
            }
            else
            {
                CopyFields(src, hit);
            }
            n++;
        }
        return n;
    }

    /// <summary>从另一工程 project.db 读材料并合并。</summary>
    public static int ImportFromProjectDb(IList<MaterialModel> target, string dbPath)
    {
        var data = new ProjectDbService().Load(dbPath);
        return Merge(target, data.Materials.Select(Clone));
    }

    public static MaterialModel Clone(MaterialModel m) => new()
    {
        Id = m.Id, Name = m.Name, Type = m.Type, E = m.E, Nu = m.Nu, Rho = m.Rho,
        C = m.C, Phi = m.Phi, Psi = m.Psi, K0 = m.K0, Permeability = m.Permeability,
        ElementFamily = m.ElementFamily, Notes = m.Notes, PropsJson = m.PropsJson,
        ColorHex = m.ColorHex
    };

    private static void CopyFields(MaterialModel src, MaterialModel dst)
    {
        dst.Type = src.Type; dst.E = src.E; dst.Nu = src.Nu; dst.Rho = src.Rho;
        dst.C = src.C; dst.Phi = src.Phi; dst.Psi = src.Psi; dst.K0 = src.K0;
        dst.Permeability = src.Permeability; dst.ElementFamily = src.ElementFamily;
        dst.Notes = src.Notes; dst.PropsJson = src.PropsJson;
        if (!string.IsNullOrWhiteSpace(src.ColorHex)) dst.ColorHex = src.ColorHex;
    }

    private static List<MaterialModel> ParseRows(List<string[]> rows)
    {
        if (rows.Count == 0) return new();
        var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToArray();
        int Col(params string[] names)
        {
            for (int i = 0; i < header.Length; i++)
                if (names.Any(n => header[i] == n)) return i;
            return -1;
        }
        int iName = Col("name", "名称");
        int iType = Col("type", "类型");
        if (iName < 0) throw new InvalidOperationException("material excel needs name column");
        var list = new List<MaterialModel>();
        for (int r = 1; r < rows.Count; r++)
        {
            var row = rows[r];
            string Cell(int i) => i >= 0 && i < row.Length ? row[i].Trim() : "";
            var name = Cell(iName);
            if (string.IsNullOrWhiteSpace(name)) continue;
            var m = new MaterialModel
            {
                Name = name,
                Type = string.IsNullOrWhiteSpace(Cell(iType)) ? "ElasticIsotropic" : Cell(iType),
                ElementFamily = "quad"
            };
            SetD(m, Cell(Col("e")), v => m.E = v);
            SetD(m, Cell(Col("nu", "ν")), v => m.Nu = v);
            SetD(m, Cell(Col("rho", "ρ")), v => m.Rho = v);
            SetD(m, Cell(Col("c")), v => m.C = v);
            SetD(m, Cell(Col("phi", "φ")), v => m.Phi = v);
            SetD(m, Cell(Col("psi", "ψ")), v => m.Psi = v);
            SetD(m, Cell(Col("k0")), v => m.K0 = v);
            SetD(m, Cell(Col("k")), v => m.Permeability = v);
            var fam = Cell(Col("element_family", "family"));
            if (!string.IsNullOrWhiteSpace(fam)) m.ElementFamily = fam;
            var notes = Cell(Col("notes"));
            if (!string.IsNullOrWhiteSpace(notes)) m.Notes = notes;
            var pj = Cell(Col("props_json"));
            if (!string.IsNullOrWhiteSpace(pj)) m.PropsJson = pj;
            list.Add(m);
        }
        return list;
    }

    private static void SetD(MaterialModel _, string s, Action<double> set)
    {
        if (string.IsNullOrWhiteSpace(s)) return;
        if (double.TryParse(s, NumberStyles.Float, Inv, out var v) && double.IsFinite(v)) set(v);
    }

    private static List<string[]> ReadCsvRows(string path)
    {
        var lines = File.ReadAllLines(path, new UTF8Encoding(true));
        var rows = new List<string[]>();
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            rows.Add(SplitCsv(line));
        }
        return rows;
    }

    private static string[] SplitCsv(string line)
    {
        var cells = new List<string>();
        var sb = new StringBuilder();
        bool q = false;
        for (int i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (q)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"') { sb.Append('"'); i++; }
                    else q = false;
                }
                else sb.Append(c);
            }
            else if (c == '"') q = true;
            else if (c == ',') { cells.Add(sb.ToString()); sb.Clear(); }
            else sb.Append(c);
        }
        cells.Add(sb.ToString());
        return cells.ToArray();
    }

    /// <summary>读取本程序 WriteXlsx 产出的首表（inlineStr / 数值）。</summary>
    private static List<string[]> ReadXlsxRows(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var entry = zip.GetEntry("xl/worksheets/sheet1.xml")
            ?? throw new InvalidOperationException("xlsx missing sheet1");
        using var stream = entry.Open();
        var doc = XDocument.Load(stream);
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var rows = new List<string[]>();
        foreach (var row in doc.Root!.Element(ns + "sheetData")!.Elements(ns + "row"))
        {
            var cells = new List<string>();
            foreach (var c in row.Elements(ns + "c"))
            {
                var t = (string?)c.Attribute("t");
                if (t == "inlineStr")
                    cells.Add(c.Element(ns + "is")?.Element(ns + "t")?.Value ?? "");
                else
                    cells.Add(c.Element(ns + "v")?.Value ?? "");
            }
            rows.Add(cells.ToArray());
        }
        return rows;
    }
}
