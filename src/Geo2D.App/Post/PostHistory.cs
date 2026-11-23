using System.Globalization;
using System.IO;
using System.Text;
using Geo2D.App.Services;

namespace Geo2D.App.Post;

/// <summary>阶段历史曲线的一条序列（显示单位：mm / kN/m / kN·m/m）。</summary>
public sealed record HistorySeries(string Key, string Label, string Unit, Func<StageHistory, double?> Value)
{
    public override string ToString() => $"{Label} ({Unit})";
}

public sealed record HistoryRow(int Index, string Stage, double? Value)
{
    public string Text => Value is double v ? v.ToString("G6", CultureInfo.InvariantCulture) : "—";
}

/// <summary>施工阶段历史：墙顶/最大水平位移、支撑/锚杆轴力、弯矩、关键点位移随阶段变化。</summary>
public static class PostHistory
{
    private static double? Mm(double? v) => v * 1000.0;
    private static double? Kn(double? v) => v / 1000.0;

    /// <summary>取绝对值最大的轴力（压为负）。</summary>
    private static double ExtremeN(MemberHistory m) => Math.Abs(m.NMin) >= Math.Abs(m.NMax) ? m.NMin : m.NMax;

    public static List<HistorySeries> Series(PostData d)
    {
        var list = new List<HistorySeries>
        {
            new("max_u", Loc.Get("Post.Hist.MaxU"), "mm", h => h.MaxDisp * 1000.0)
        };
        var members = d.History.SelectMany(h => h.Members).GroupBy(kv => kv.Key).OrderBy(g => g.Key)
            .Select(g => (Id: g.Key, M: g.Last().Value)).ToList();
        foreach (var (id, m) in members)
        {
            var nm = $"{m.Name}";
            if (m.Type is "wall" or "pile" or "beam")
            {
                list.Add(new($"m{id}.head_ux", Loc.Get("Post.Hist.HeadUx", nm), "mm", h => Mm(h.Members.GetValueOrDefault(id)?.HeadUx)));
                list.Add(new($"m{id}.max_ux", Loc.Get("Post.Hist.MaxUx", nm), "mm", h => Mm(h.Members.GetValueOrDefault(id)?.MaxUx)));
                list.Add(new($"m{id}.M", Loc.Get("Post.Hist.MAbs", nm), "kN·m/m", h => Kn(h.Members.GetValueOrDefault(id)?.MAbsMax)));
            }
            list.Add(new($"m{id}.N", Loc.Get("Post.Hist.N", nm), "kN/m", h => h.Members.GetValueOrDefault(id) is { } x ? ExtremeN(x) / 1000.0 : null));
        }
        foreach (var pid in d.History.SelectMany(h => h.Points.Keys).Distinct().OrderBy(x => x))
        {
            list.Add(new($"P{pid}.ux", Loc.Get("Post.Hist.PtUx", pid), "mm", h => h.Points.TryGetValue(pid, out var u) ? u.Ux * 1000.0 : null));
            list.Add(new($"P{pid}.uy", Loc.Get("Post.Hist.PtUy", pid), "mm", h => h.Points.TryGetValue(pid, out var u) ? u.Uy * 1000.0 : null));
        }
        return list;
    }

    /// <summary>导出 export/stage_history.csv（每阶段一行，全部序列一列）。</summary>
    public static string WriteCsv(string projectDir, PostData d)
    {
        var dir = Path.Combine(projectDir, "export"); Directory.CreateDirectory(dir);
        var f = Path.Combine(dir, "stage_history.csv");
        var ser = Series(d);
        var sb = new StringBuilder();
        sb.AppendLine("index,seq,stage,n_active," + string.Join(",", ser.Select(s => $"\"{s.Label} ({s.Unit})\"")));
        foreach (var h in d.History)
            sb.AppendLine($"{h.Index},{h.Seq},\"{h.Name}\",{h.NActive}," +
                          string.Join(",", ser.Select(s => s.Value(h) is double v ? v.ToString("G8", CultureInfo.InvariantCulture) : "")));
        File.WriteAllText(f, sb.ToString(), new UTF8Encoding(true));
        return f;
    }
}
