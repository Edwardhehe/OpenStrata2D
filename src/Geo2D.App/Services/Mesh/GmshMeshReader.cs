using System.IO;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// Minimal Gmsh MSH ASCII reader (formats 2.x and 4.x) for 2D nodes + triangle/quad elements.
/// </summary>
public sealed class GmshMeshReader
{
    public MeshGeometryData? TryFindAndRead(string projectDir)
    {
        foreach (var path in EnumerateCandidateMeshes(projectDir))
        {
            try
            {
                var mesh = Read(path);
                if (mesh.NodeCount > 0 && mesh.EdgeCount > 0)
                    return mesh;
            }
            catch
            {
                // try next candidate
            }
        }
        return null;
    }

    public IEnumerable<string> EnumerateCandidateMeshes(string projectDir)
    {
        var list = new List<string>();
        void Collect(string dir)
        {
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir, "*.msh", SearchOption.TopDirectoryOnly)
                         .OrderBy(f => Path.GetFileName(f).Equals("model.msh", StringComparison.OrdinalIgnoreCase) ? 0 : 1))
                list.Add(f);
        }

        Collect(Path.Combine(projectDir, "mesh"));
        var examples = Path.Combine(projectDir, "examples");
        if (Directory.Exists(examples))
        {
            Collect(Path.Combine(examples, "rect_gravity", "mesh"));
            foreach (var ex in Directory.GetDirectories(examples))
                Collect(Path.Combine(ex, "mesh"));
        }
        Collect(projectDir);
        return list.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    public MeshGeometryData Read(string path)
    {
        var lines = File.ReadAllLines(path);
        var version = DetectVersion(lines);
        var mesh = version >= 4.0
            ? ParseMsh4(lines)
            : ParseMsh2(lines);
        mesh.SourcePath = path;
        BuildUniqueEdges(mesh);
        ReadEntityMap(path, mesh);
        return mesh;
    }

    private static double DetectVersion(string[] lines)
    {
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Trim() == "$MeshFormat" && i + 1 < lines.Length)
            {
                var parts = lines[i + 1].Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0 && double.TryParse(parts[0], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var v))
                    return v;
            }
        }
        return 2.2;
    }

    private static MeshGeometryData ParseMsh4(string[] lines)
    {
        var mesh = new MeshGeometryData();
        int i = 0;
        while (i < lines.Length)
        {
            var t = lines[i].Trim();
            if (t == "$Nodes")
            {
                i++;
                ParseNodes4(lines, ref i, mesh);
            }
            else if (t == "$Elements")
            {
                i++;
                ParseElements4(lines, ref i, mesh);
            }
            else
            {
                i++;
            }
        }
        return mesh;
    }

    private static void ParseNodes4(string[] lines, ref int i, MeshGeometryData mesh)
    {
        // numEntityBlocks numNodes minNodeTag maxNodeTag
        if (i >= lines.Length) return;
        var header = Split(lines[i++]);
        if (header.Length < 2) throw new InvalidDataException("MSH4 $Nodes 表头格式非法。");
        int numBlocks = ParseInt(header[0]);
        if (numBlocks < 0) throw new InvalidDataException($"MSH4 节点块数量非法：{numBlocks}");
        for (int b = 0; b < numBlocks; b++)
        {
            if (i >= lines.Length) throw new InvalidDataException("MSH4 $Nodes 块意外截断。");
            var bh = Split(lines[i++]);
            // entityDim entityTag parametric numNodesInBlock
            if (bh.Length < 4) throw new InvalidDataException("MSH4 节点块表头格式非法。");
            int nInBlock = ParseInt(bh[3]);
            if (nInBlock < 0 || nInBlock > 5_000_000 || 2L * nInBlock > lines.Length - i)
                throw new InvalidDataException($"网格节点块长度非法：{nInBlock}");
            var tags = new int[nInBlock];
            for (int n = 0; n < nInBlock; n++)
            {
                var tp = Split(lines[i++]);
                if (tp.Length < 1) throw new InvalidDataException("MSH4 节点编号行为空。");
                tags[n] = ParseInt(tp[0]);
            }
            for (int n = 0; n < nInBlock; n++)
            {
                var c = Split(lines[i++]);
                if (c.Length < 2) throw new InvalidDataException("MSH4 节点坐标行格式非法。");
                double x = ParseDouble(c[0]);
                double y = ParseDouble(c[1]);
                double z = c.Length > 2 ? ParseDouble(c[2]) : 0;
                mesh.Nodes[tags[n]] = (x, y, z);
            }
        }
        // skip until end
        while (i < lines.Length && lines[i].Trim() != "$EndNodes") i++;
        if (i < lines.Length) i++;
    }

    private static void ParseElements4(string[] lines, ref int i, MeshGeometryData mesh)
    {
        if (i >= lines.Length) return;
        var header = Split(lines[i++]);
        if (header.Length < 1) throw new InvalidDataException("MSH4 $Elements 表头格式非法。");
        int numBlocks = ParseInt(header[0]);
        if (numBlocks < 0) throw new InvalidDataException($"MSH4 单元块数量非法：{numBlocks}");
        for (int b = 0; b < numBlocks; b++)
        {
            if (i >= lines.Length) throw new InvalidDataException("MSH4 $Elements 块意外截断。");
            var bh = Split(lines[i++]);
            // entityDim entityTag elementType numElementsInBlock
            if (bh.Length < 4) throw new InvalidDataException("MSH4 单元块表头格式非法。");
            int entityDim = ParseInt(bh[0]);
            int entityTag = ParseInt(bh[1]);
            int elemType = ParseInt(bh[2]);
            int nInBlock = ParseInt(bh[3]);
            if (nInBlock < 0 || nInBlock > 5_000_000 || nInBlock > lines.Length - i)
                throw new InvalidDataException($"MSH4 单元块长度非法：{nInBlock}");
            int nodesPer = NodesPerElement(elemType);
            for (int e = 0; e < nInBlock; e++)
            {
                var parts = Split(lines[i++]);
                if (parts.Length < 1 + nodesPer) continue;
                // only surface elements (2D)
                if (entityDim == 2 && (elemType == 2 || elemType == 3 || elemType == 9 || elemType == 10))
                {
                    int corners = CornerCount(elemType);
                    int n0 = ParseInt(parts[1]);
                    int n1 = ParseInt(parts[2]);
                    int n2 = ParseInt(parts[3]);
                    int? n3 = corners >= 4 ? ParseInt(parts[4]) : null;
                    mesh.Elements.Add((n0, n1, n2, n3));
                    mesh.ElementEntities.Add(entityTag);
                }
            }
        }
        while (i < lines.Length && lines[i].Trim() != "$EndElements") i++;
        if (i < lines.Length) i++;
    }

    private static MeshGeometryData ParseMsh2(string[] lines)
    {
        var mesh = new MeshGeometryData();
        int i = 0;
        while (i < lines.Length)
        {
            var t = lines[i].Trim();
            if (t == "$Nodes")
            {
                i++;
                if (i >= lines.Length) break;
                var nh = Split(lines[i++]);
                if (nh.Length < 1) throw new InvalidDataException("MSH2 $Nodes 计数行为空。");
                int nNodes = ParseInt(nh[0]);
                if (nNodes < 0 || nNodes > 5_000_000 || nNodes > lines.Length - i)
                    throw new InvalidDataException($"MSH2 节点数非法：{nNodes}");
                for (int n = 0; n < nNodes; n++)
                {
                    var p = Split(lines[i++]);
                    if (p.Length < 3) throw new InvalidDataException("MSH2 节点行格式非法。");
                    int tag = ParseInt(p[0]);
                    mesh.Nodes[tag] = (ParseDouble(p[1]), ParseDouble(p[2]), p.Length > 3 ? ParseDouble(p[3]) : 0);
                }
                while (i < lines.Length && lines[i].Trim() != "$EndNodes") i++;
                if (i < lines.Length) i++;
            }
            else if (t == "$Elements")
            {
                i++;
                if (i >= lines.Length) break;
                var eh = Split(lines[i++]);
                if (eh.Length < 1) throw new InvalidDataException("MSH2 $Elements 计数行为空。");
                int nElem = ParseInt(eh[0]);
                if (nElem < 0 || nElem > 5_000_000 || nElem > lines.Length - i)
                    throw new InvalidDataException($"MSH2 单元数非法：{nElem}");
                for (int e = 0; e < nElem; e++)
                {
                    var p = Split(lines[i++]);
                    // elm-number elm-type number-of-tags <tags...> node-number-list
                    if (p.Length < 4) continue;
                    int elemType = ParseInt(p[1]);
                    int nTags = ParseInt(p[2]);
                    if (nTags < 0) throw new InvalidDataException($"MSH2 单元标签数非法：{nTags}");
                    int nodesPer = NodesPerElement(elemType);
                    int baseIdx = 3 + nTags;
                    if (p.Length < baseIdx + nodesPer) continue;
                    if (elemType == 2 || elemType == 3 || elemType == 9 || elemType == 10)
                    {
                        int corners = CornerCount(elemType);
                        int a = ParseInt(p[baseIdx]);
                        int b = ParseInt(p[baseIdx + 1]);
                        int c = ParseInt(p[baseIdx + 2]);
                        int? d = corners >= 4 ? ParseInt(p[baseIdx + 3]) : null;
                        mesh.Elements.Add((a, b, c, d));
                        mesh.ElementEntities.Add(nTags > 0 ? ParseInt(p[3]) : 0);
                    }
                }
                while (i < lines.Length && lines[i].Trim() != "$EndElements") i++;
                if (i < lines.Length) i++;
            }
            else
            {
                i++;
            }
        }
        return mesh;
    }

    /// <summary>读取同目录 entity_map.json（脚本剖分时写出）：面实体→区域、几何点/边→网格节点。</summary>
    public static Dictionary<string, Dictionary<string, List<int>>>? ReadEntityMapRaw(string mshPath)
    {
        var f = Path.Combine(Path.GetDirectoryName(mshPath) ?? "", "entity_map.json");
        if (!File.Exists(f)) return null;
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(f));
        var res = new Dictionary<string, Dictionary<string, List<int>>>();
        foreach (var key in new[] { "points", "edges", "regions" })
        {
            var d = new Dictionary<string, List<int>>();
            if (doc.RootElement.TryGetProperty(key, out var el))
                foreach (var kv in el.EnumerateObject())
                    d[kv.Name] = kv.Value.EnumerateArray().Select(v => v.GetInt32()).ToList();
            res[key] = d;
        }
        var sr = new Dictionary<string, List<int>>();
        if (doc.RootElement.TryGetProperty("surface_region", out var s))
            foreach (var kv in s.EnumerateObject()) sr[kv.Name] = new List<int> { kv.Value.GetInt32() };
        res["surface_region"] = sr;
        return res;
    }

    private static void ReadEntityMap(string path, MeshGeometryData mesh)
    {
        try
        {
            var raw = ReadEntityMapRaw(path);
            if (raw == null) return;
            foreach (var kv in raw["surface_region"])
                mesh.SurfaceRegion[int.Parse(kv.Key, System.Globalization.CultureInfo.InvariantCulture)] = kv.Value[0];
        }
        catch { }
    }

    private static void BuildUniqueEdges(MeshGeometryData mesh)
    {
        var set = new HashSet<(int, int)>();
        void AddEdge(int a, int b)
        {
            if (a > b) (a, b) = (b, a);
            if (a == b) return;
            if (set.Add((a, b)))
                mesh.Edges.Add((a, b));
        }

        foreach (var el in mesh.Elements)
        {
            if (el.D is int d)
            {
                AddEdge(el.A, el.B);
                AddEdge(el.B, el.C);
                AddEdge(el.C, d);
                AddEdge(d, el.A);
            }
            else
            {
                AddEdge(el.A, el.B);
                AddEdge(el.B, el.C);
                AddEdge(el.C, el.A);
            }
        }
    }

    private static int NodesPerElement(int type) => type switch
    {
        1 => 2,
        2 => 3,
        3 => 4,
        9 => 6,
        10 => 9,
        15 => 1,
        _ => 0
    };

    private static int CornerCount(int type) => type switch
    {
        2 or 9 => 3,
        3 or 10 => 4,
        _ => 0
    };

    private static string[] Split(string line) =>
        line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static int ParseInt(string s) =>
        int.Parse(s, System.Globalization.CultureInfo.InvariantCulture);

    private static double ParseDouble(string s) =>
        double.Parse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture);
}
