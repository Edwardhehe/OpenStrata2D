using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 一维侧限土柱自重沉降理论值。单层：u = ρ g H² / (2M)，M = E(1-ν)/((1+ν)(1-2ν))。
/// 水平分层（各区域均为同 x 范围的轴对齐矩形、无孔、无水位、弹性）：
///   u_top = Σ_i (q_i h_i + ρ_i g h_i²/2) / M_i，q_i 为第 i 层顶面以上的上覆压力。
/// </summary>
public static class TheoryService
{
    public static double? SurfaceSettlementMm(ProjectData p)
    {
        if (p.Regions.Count == 0) return null;
        if (p.Loads.Count == 0 || p.Loads.Any(l => l.Type != "gravity" || (l.Gx ?? 0) != 0 || l.Gy > 0)
            || p.Constraints.Any(c => c.Type is "spring" or "line_spring" or "disp" or "displacement")
            || p.StructMembers.Count != 0) return null;
        var gravity = p.Loads.Select(l => (Regions: TclNodalLoads.TargetRegions(l), G: -(l.Gy ?? -9.81))).ToArray();
        var layers = new List<(double Yb, double Yt, double UnitWeight, double M)>();
        double? x0 = null, x1 = null;
        foreach (var r in p.Regions)
        {
            if (r.WaterTableY != null || WaterService.ParseLine(r.WaterLineJson) != null) return null;
            var loops = p.Loops.Where(l => l.RegionId == r.Id).ToList();
            List<(double X, double Y)> v;
            if (loops.Count > 0)
            {
                if (loops.Count != 1 || loops[0].Role != "outer") return null;
                v = GeometryService.LoopVertices(p, loops[0]);
                if (GeometryService.ParseEdges(loops[0].EdgesJson).Any(id => p.Edges.FirstOrDefault(e => e.Id == Math.Abs(id))?.Kind != "line")) return null;
            }
            else v = SceneBuilder.Outline(r);
            if (v.Count != 4) return null;
            double a = v.Min(q => q.X), b = v.Max(q => q.X), yb = v.Min(q => q.Y), yt = v.Max(q => q.Y);
            if (Math.Abs(Math.Abs(GeometryService.ShoelaceSigned(v)) - (b - a) * (yt - yb)) > 1e-9 * (b - a) * (yt - yb)) return null;
            if (x0 is double xa && (Math.Abs(xa - a) > 1e-9 || Math.Abs(x1!.Value - b) > 1e-9)) return null;
            x0 = a; x1 = b;
            var m = p.Materials.FirstOrDefault(x => x.Id == r.MaterialId);
            if (m == null || m.Type != "ElasticIsotropic" || m.E is not double e || m.Nu is not double nu || m.Rho is not double rho) return null;
            if (!double.IsFinite(e) || e <= 0 || !double.IsFinite(nu) || nu <= -1.0 || nu >= 0.5) return null;
            var g = gravity.Where(l => l.Regions == null || l.Regions.Contains(r.Id)).Sum(l => l.G);
            layers.Add((yb, yt, rho * g, e * (1 - nu) / ((1 + nu) * (1 - 2 * nu))));
        }
        layers.Sort((u, w) => w.Yt.CompareTo(u.Yt)); // 自上而下
        for (int i = 1; i < layers.Count; i++)
            if (Math.Abs(layers[i].Yt - layers[i - 1].Yb) > 1e-9) return null;
        double q = 0, u = 0;
        foreach (var l in layers)
        {
            var h = l.Yt - l.Yb;
            u += (q * h + l.UnitWeight * h * h / 2) / l.M;
            q += l.UnitWeight * h;
        }
        return u > 0 && double.IsFinite(u * 1000.0) ? u * 1000.0 : null;
    }
}
