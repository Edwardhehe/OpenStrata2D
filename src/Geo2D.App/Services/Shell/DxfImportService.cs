using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Geo2D.App.Geometry;
using Geo2D.App.Models;
using netDxf;
using netDxf.Header;

namespace Geo2D.App.Services;

public sealed class DxfLayerInfo
{
    public string Name { get; set; } = "";
    public int ClosedPolylines { get; set; }
    public int OpenPolylines { get; set; }
    public int Lines { get; set; }
    public int Arcs { get; set; }
}

/// <summary>DXF 导入：列出图层；按用户指定的图层用途生成土体/水位线。</summary>
public sealed class DxfImportService
{
    public const string RoleIgnore = "ignore";
    public const string RoleSoil = "soil";
    public const string RoleWater = "water";
    /// <summary>导入为可编辑线（进入模型，可用修剪/编辑等修改）。</summary>
    public const string RoleLines = "lines";

    static int _encodingsRegistered;

    /// <summary>Ensure code-page encodings (e.g. ANSI_936) for DXF text. Idempotent.</summary>
    public static void EnsureEncodings()
    {
        if (Interlocked.Exchange(ref _encodingsRegistered, 1) != 0) return;
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>Normalize role id (accept legacy Chinese labels).</summary>
    public static string NormalizeRole(string? role)
    {
        var r = (role ?? "").Trim();
        return r switch
        {
            "忽略" or "ignore" => RoleIgnore,
            "土体区域" or "soil" => RoleSoil,
            "水位线" or "water" => RoleWater,
            "线(可编辑)" or "lines" => RoleLines,
            _ => r
        };
    }

    /// <summary>Localized label for a role id.</summary>
    public static string RoleLabel(string? role) => NormalizeRole(role) switch
    {
        RoleIgnore => Loc.Get("Dxf.Role.Ignore"),
        RoleSoil => Loc.Get("Dxf.Role.Soil"),
        RoleWater => Loc.Get("Dxf.Role.Water"),
        RoleLines => Loc.Get("Dxf.Role.Lines"),
        _ => role ?? ""
    };

    private DxfDocument? _doc;

    /// <summary>最近一次成功 Load 的源路径。</summary>
    public string? LastLoadedPath { get; private set; }

    /// <summary>最近一次 Load 是否因 $LTSCALE≤0 做了文本预处理。</summary>
    public bool LastLoadRewroteLtScale { get; private set; }

    public List<DxfLayerInfo> Load(string path)
    {
        EnsureEncodings();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            throw new FileNotFoundException(FormatErr("Dxf.Err.NotFound", path ?? ""), path);

        bool isBinary;
        DxfVersion version;
        try
        {
            version = DxfDocument.CheckDxfFileVersion(path, out isBinary);
        }
        catch (Exception ex)
        {
            throw new InvalidDataException(FormatErr("Dxf.Err.Parse", ex.Message), ex);
        }

        if (version < DxfVersion.AutoCad2000)
            throw new InvalidDataException(FormatErr("Dxf.Err.VersionLow", version.ToString()));

        string loadPath = path;
        string? tempPath = null;
        LastLoadRewroteLtScale = false;
        try
        {
            if (!isBinary)
            {
                tempPath = MaybeRewriteLtScaleToTemp(path);
                if (tempPath != null)
                {
                    loadPath = tempPath;
                    LastLoadRewroteLtScale = true;
                }
            }

            DxfDocument? doc = null;
            Exception? loadEx = null;
            try
            {
                doc = DxfDocument.Load(loadPath);
            }
            catch (Exception ex)
            {
                loadEx = ex;
            }

            if (doc == null)
            {
                var detail = loadEx?.GetBaseException().Message ?? "";
                if (isBinary)
                    throw new InvalidDataException(FormatErr("Dxf.Err.BinaryParse", detail));
                throw new InvalidDataException(string.IsNullOrWhiteSpace(detail)
                    ? FormatErr("Dxf.Err.ParseUnknown")
                    : FormatErr("Dxf.Err.Parse", detail));
            }

            _doc = doc;
            LastLoadedPath = path;
            return SummarizeLayers(doc);
        }
        finally
        {
            if (tempPath != null)
            {
                try { File.Delete(tempPath); } catch { /* ignore */ }
            }
        }
    }

    static List<DxfLayerInfo> SummarizeLayers(DxfDocument doc)
    {
        var map = new Dictionary<string, DxfLayerInfo>();
        DxfLayerInfo L(string n) => map.TryGetValue(n, out var v) ? v : map[n] = new DxfLayerInfo { Name = n };
        foreach (var pl in doc.Entities.Polylines2D)
        {
            if (pl.IsClosed) L(pl.Layer.Name).ClosedPolylines++;
            else L(pl.Layer.Name).OpenPolylines++;
        }
        foreach (var ln in doc.Entities.Lines)
            L(ln.Layer.Name).Lines++;
        foreach (var a in doc.Entities.Arcs) L(a.Layer.Name).Arcs++;
        foreach (var c in doc.Entities.Circles) L(c.Layer.Name).Arcs++;
        return map.Values.OrderBy(v => v.Name).ToList();
    }

    /// <summary>
    /// 若文本 DXF 的 $LTSCALE ≤ 0，写到临时文件并把值改为 1.0（netDxf HeaderVariables.LtScale 要求 &gt;0）。
    /// 用 Latin1 往返以保留 ANSI_936 等非 UTF-8 字节。返回临时路径；无需改写则返回 null。
    /// </summary>
    public static string? MaybeRewriteLtScaleToTemp(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (LooksLikeBinaryDxf(bytes)) return null;
        var text = Encoding.Latin1.GetString(bytes);
        if (!TryRewriteLtScale(ref text, out _)) return null;
        var tmp = Path.Combine(Path.GetTempPath(), "geo2d_dxf_" + Guid.NewGuid().ToString("N") + ".dxf");
        File.WriteAllBytes(tmp, Encoding.Latin1.GetBytes(text));
        return tmp;
    }

    /// <summary>检测 AutoCAD Binary DXF 哨兵。</summary>
    public static bool LooksLikeBinaryDxf(ReadOnlySpan<byte> bytes)
    {
        ReadOnlySpan<byte> sig = "AutoCAD Binary DXF"u8;
        return bytes.Length >= sig.Length && bytes[..sig.Length].SequenceEqual(sig);
    }

    /// <summary>把文本中 $LTSCALE 组码 40 的值若 ≤0 则改为 1.0。返回是否改写。</summary>
    public static bool TryRewriteLtScale(ref string text, out double oldValue)
    {
        oldValue = double.NaN;
        var re = new Regex(
            @"(\$LTSCALE\s*\r?\n\s*40\s*\r?\n)([^\r\n]+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var m = re.Match(text);
        if (!m.Success) return false;
        var raw = m.Groups[2].Value.Trim();
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var val))
            return false;
        if (val > 0) return false;
        oldValue = val;
        text = re.Replace(text, m2 => m2.Groups[1].Value + "1.0", 1);
        return true;
    }

    static string FormatErr(string key, params object[] args)
    {
        var s = args.Length == 0 ? Loc.Get(key) : Loc.Get(key, args);
        // 单测无 WPF Application 时 Loc 可能原样返回 key，给可读回退
        if (string.Equals(s, key, StringComparison.Ordinal) ||
            (s.StartsWith("Dxf.Err.", StringComparison.Ordinal) && !s.Contains(' ')))
        {
            return key switch
            {
                "Dxf.Err.VersionLow" => args.Length > 0
                    ? $"DXF 版本过低（{args[0]}），需要 AutoCAD 2000 及以上。"
                    : "DXF 版本过低，需要 AutoCAD 2000 及以上。",
                "Dxf.Err.Parse" => args.Length > 0
                    ? $"DXF 解析失败：{args[0]}"
                    : "DXF 解析失败。",
                "Dxf.Err.ParseUnknown" =>
                    "DXF 解析失败（版本已符合，但 netDxf 未能加载；常见原因包括 $LTSCALE≤0 等非法头变量）。",
                "Dxf.Err.BinaryParse" => args.Length > 0 && !string.IsNullOrWhiteSpace(Convert.ToString(args[0]))
                    ? $"二进制 DXF 解析失败：{args[0]}。若 $LTSCALE≤0，请另存为 ASCII DXF 或将 LTSCALE 设为大于 0。"
                    : "二进制 DXF 解析失败。若 $LTSCALE≤0，请另存为 ASCII DXF 或将 LTSCALE 设为大于 0。",
                "Dxf.Err.NotFound" => args.Length > 0 ? $"找不到 DXF 文件：{args[0]}" : "找不到 DXF 文件。",
                "Dxf.Err.Read" => "无法读取 DXF。",
                _ => s
            };
        }
        return s;
    }

    /// <summary>按图层用途生成土体区域（闭合多段线）与水位 y（水位线图层的平均 y）。</summary>
    public (List<RegionModel> Regions, double? WaterY) Apply(IReadOnlyDictionary<string, string> roles, long materialId, long startId)
    {
        if (_doc == null) throw new InvalidOperationException(Loc.Get("Dxf.Err.NeedImport"));
        var regions = new List<RegionModel>();
        double? water = null;
        var wys = new List<double>();
        long id = startId;
        int k = 1;
        foreach (var pl in _doc.Entities.Polylines2D)
        {
            roles.TryGetValue(pl.Layer.Name, out var role);
            var pts = pl.Vertexes.Select(v => new[] { v.Position.X, v.Position.Y }).ToList();
            if (NormalizeRole(role) == RoleSoil && pl.IsClosed && pts.Count >= 3)
            {
                regions.Add(new RegionModel
                {
                    Id = id++,
                    Name = NameUtil.UniqueName($"dxf_{pl.Layer.Name}_{k++}", regions.Select(r => r.Name)),
                    MaterialId = materialId,
                    GeomType = "polygon",
                    PolygonJson = JsonSerializer.Serialize(pts)
                });
            }
            else if (NormalizeRole(role) == RoleWater)
                wys.AddRange(pts.Select(p => p[1]));
        }
        foreach (var ln in _doc.Entities.Lines)
        {
            roles.TryGetValue(ln.Layer.Name, out var role);
            if (NormalizeRole(role) == RoleWater) { wys.Add(ln.StartPoint.Y); wys.Add(ln.EndPoint.Y); }
        }
        if (wys.Count > 0) water = wys.Average();
        if (water != null)
            foreach (var r in regions) r.WaterTableY = water;
        return (regions, water);
    }

    /// <summary>
    /// 用途为「线」的图层：直线、多段线（含凸度圆弧）、圆弧、圆 → 曲线段（圆与弧自动为 ≤90° 分段）。
    /// 土体图层上的<b>非闭合</b>实体也一并导入为可编辑线：闭合多段线已由 <see cref="Apply"/> 生成面，
    /// 同层的直线/圆弧/开多段线若不导入就会被静默丢弃。
    /// </summary>
    public List<(Curve Curve, string Layer)> ExtractCurves(IReadOnlyDictionary<string, string> roles)
    {
        if (_doc == null) throw new InvalidOperationException(Loc.Get("Dxf.Err.NeedImport"));
        var res = new List<(Curve, string)>();
        string RoleOf(string layer) => roles.TryGetValue(layer, out var r) ? NormalizeRole(r) : "";
        // 线图层：所有实体都当线；土体图层：只补非闭合实体，闭合多段线留给 Apply 生成面。
        bool Use(string layer) => RoleOf(layer) is RoleLines or RoleSoil;
        bool UseClosedPolyline(string layer) => RoleOf(layer) == RoleLines;
        foreach (var ln in _doc.Entities.Lines)
            if (Use(ln.Layer.Name)) res.Add((new Curve(new V2(ln.StartPoint.X, ln.StartPoint.Y), new V2(ln.EndPoint.X, ln.EndPoint.Y)), ln.Layer.Name));
        foreach (var pl in _doc.Entities.Polylines2D)
        {
            if (!Use(pl.Layer.Name)) continue;
            if (pl.IsClosed && !UseClosedPolyline(pl.Layer.Name)) continue;
            var v = pl.Vertexes;
            int n = pl.IsClosed ? v.Count : v.Count - 1;
            for (int i = 0; i < n; i++)
            {
                var a = new V2(v[i].Position.X, v[i].Position.Y); var b = new V2(v[(i + 1) % v.Count].Position.X, v[(i + 1) % v.Count].Position.Y);
                if (a.Dist(b) < 1e-12) continue;
                var bulge = v[i].Bulge;
                if (Math.Abs(bulge) < 1e-12) { res.Add((new Curve(a, b), pl.Layer.Name)); continue; }
                var th = 4 * Math.Atan(bulge);
                var m = (a + b) * 0.5; var d = b - a; var nrm = new V2(-d.Y, d.X).Unit;
                var c = m + nrm * (d.Len / 2 / Math.Tan(th / 2));
                var pieces = Geom.ArcPieces(c, a.Dist(c), Math.Atan2(a.Y - c.Y, a.X - c.X), th);
                pieces[0] = pieces[0] with { A = a }; pieces[^1] = pieces[^1] with { B = b };
                res.AddRange(pieces.Select(x => (x, pl.Layer.Name)));
            }
        }
        foreach (var ar in _doc.Entities.Arcs)
        {
            if (!Use(ar.Layer.Name)) continue;
            double a0 = ar.StartAngle * Math.PI / 180, a1 = ar.EndAngle * Math.PI / 180, sw = a1 - a0;
            while (sw <= 0) sw += 2 * Math.PI;
            res.AddRange(Geom.ArcPieces(new V2(ar.Center.X, ar.Center.Y), ar.Radius, a0, sw).Select(x => (x, ar.Layer.Name)));
        }
        foreach (var ci in _doc.Entities.Circles)
            if (Use(ci.Layer.Name)) res.AddRange(Geom.Circle(new V2(ci.Center.X, ci.Center.Y), ci.Radius).Select(x => (x, ci.Layer.Name)));
        return res;
    }

    /// <summary>写线编辑示例 DXF：GEO 层 = 闭合外框 + 水平分层 + 一条竖线 + 一段圆弧（全部作为可编辑线导入）。</summary>
    public static void WriteLineSample(string path)
    {
        EnsureEncodings();
        var doc = new DxfDocument();
        var geo = new netDxf.Tables.Layer("GEO");
        doc.Entities.Add(new netDxf.Entities.Polyline2D(new[] { new Vector2(0, -10), new Vector2(20, -10), new Vector2(20, 0), new Vector2(0, 0) }, true) { Layer = geo });
        doc.Entities.Add(new netDxf.Entities.Line(new Vector2(-2, -4), new Vector2(22, -4)) { Layer = geo });
        doc.Entities.Add(new netDxf.Entities.Line(new Vector2(0, -7), new Vector2(15, -7)) { Layer = geo });
        doc.Entities.Add(new netDxf.Entities.Line(new Vector2(10, 2), new Vector2(10, -12)) { Layer = geo });
        doc.Entities.Add(new netDxf.Entities.Arc(new Vector2(14, 0), 3, 180, 360) { Layer = geo });
        doc.Save(path);
    }

    /// <summary>闭合矩形（SOIL）被一条横线（CUT）贯穿，用于导入后交点打断。</summary>
    public static void WriteCrossSample(string path)
    {
        EnsureEncodings();
        var doc = new DxfDocument();
        var soil = new netDxf.Tables.Layer("SOIL");
        var cut = new netDxf.Tables.Layer("CUT");
        doc.Entities.Add(new netDxf.Entities.Polyline2D(new[] { new Vector2(0, -10), new Vector2(20, -10), new Vector2(20, 0), new Vector2(0, 0) }, true) { Layer = soil });
        doc.Entities.Add(new netDxf.Entities.Line(new Vector2(-2, -5), new Vector2(22, -5)) { Layer = cut });
        doc.Save(path);
    }

    /// <summary>生成测试 DXF：SOIL 闭合矩形 + WATER 水平线。</summary>
    public static void WriteSample(string path)
    {
        EnsureEncodings();
        var doc = new DxfDocument();
        var soil = new netDxf.Tables.Layer("SOIL");
        var water = new netDxf.Tables.Layer("WATER");
        var pl = new netDxf.Entities.Polyline2D(new[] { new Vector2(0, -10), new Vector2(20, -10), new Vector2(20, 0), new Vector2(0, 0) }, true) { Layer = soil };
        doc.Entities.Add(pl);
        doc.Entities.Add(new netDxf.Entities.Line(new Vector2(0, -3), new Vector2(20, -3)) { Layer = water });
        doc.Save(path);
    }
}
