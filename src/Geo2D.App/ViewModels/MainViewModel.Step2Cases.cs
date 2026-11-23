using Geo2D.App.Models;
using Geo2D.App.Services;

namespace Geo2D.App.ViewModels;

/// <summary>第 2 步验收算例（与界面同一数据路径：几何内核 + 约束/荷载/工况/组合挂几何 ID）。</summary>
public partial class MainViewModel
{
    private static string EdgeRef(ProjectData p, (double X, double Y) a, (double X, double Y) b)
    {
        bool At(GeoPoint q, (double X, double Y) v) => Math.Abs(q.X - v.X) < 1e-9 && Math.Abs(q.Y - v.Y) < 1e-9;
        var e = p.Edges.First(e =>
        {
            var s = p.Points.First(q => q.Id == e.StartId); var t = p.Points.First(q => q.Id == e.EndId);
            return (At(s, a) && At(t, b)) || (At(s, b) && At(t, a));
        });
        return $"E{e.Id}";
    }

    private static string PointRef(ProjectData p, double x, double y) =>
        $"P{p.Points.First(q => Math.Abs(q.X - x) < 1e-9 && Math.Abs(q.Y - y) < 1e-9).Id}";

    /// <summary>strip | hydro | spring | disp | combo</summary>
    public void CreateStep2Case(string name, string folder)
    {
        var p = _db.CreateNew(folder);
        p.Materials.Add(new MaterialModel { Id = 1, Name = "soil", Type = "ElasticIsotropic", E = 30e6, Nu = 0.3, Rho = 1800 });
        var ms = p.MeshSettings.FirstOrDefault() ?? new MeshSettingsModel { Id = 1 };
        if (p.MeshSettings.Count == 0) p.MeshSettings.Add(ms);
        ms.Lc = 1.0; ms.Nx = null; ms.Ny = null; ms.ElementType = "quad";
        long cid = 1;
        void Case(string n) => p.Cases.Add(new LoadCaseModel { Id = p.Cases.Count + 1, Name = n, Stage = p.Cases.Count + 1 });
        void Con(string n, string target, string type, Action<ConstraintModel>? f = null)
        {
            var c = new ConstraintModel { Id = p.Constraints.Count + 1, Name = n, Target = target, Type = type };
            f?.Invoke(c); p.Constraints.Add(c);
        }
        void Load(string n, string type, long caseId, string target, Action<LoadModel> f)
        {
            var l = new LoadModel { Id = p.Loads.Count + 1, Name = n, Type = type, CaseId = caseId, Target = target };
            f(l); p.Loads.Add(l);
        }
        (double, double)[] Rect(double w, double h) => new[] { (0.0, -h), (w, -h), (w, 0.0), (0.0, 0.0) };
        (double, double)[] Rect2(double x0, double y0, double x1, double y1) => new[] { (x0, y0), (x1, y0), (x1, y1), (x0, y1) };
        StructTemplate Tpl(ProjectData q, StructTemplate t) { t.Id = GeometryService.NextId(q.StructTemplates.Select(x => x.Id)); q.StructTemplates.Add(t); return t; }

        switch (name)
        {
            case "strip": // 半模型 30×30，地表 0≤x≤1（b=1, B=2）均布 100 kPa
                _geo.AddLoopRegion(p, "half_space", 1, _geo.BuildLoop(p, new[] { (0.0, -30.0), (30.0, -30.0), (30.0, 0.0), (1.0, 0.0), (0.0, 0.0) }));
                Case("条形荷载");
                Con("base_fixed", EdgeRef(p, (0, -30), (30, -30)), "fixed");
                Con("axis_sym", EdgeRef(p, (0, 0), (0, -30)), "fix_ux");
                Con("far_roller", EdgeRef(p, (30, -30), (30, 0)), "fix_ux");
                var le = EdgeRef(p, (1, 0), (0, 0));
                Load("strip_p100", "edge_pressure", cid, le, l => { l.Q1 = 100e3; l.Q2 = 100e3; l.Direction = "normal"; });
                ms.Lc = 1.5;
                p.Refinements.Add(new MeshRefinementModel { Id = 1, Target = "edge", Name = le, Lc = 0.1 });
                p.Refinements.Add(new MeshRefinementModel { Id = 2, Target = "edge", Name = EdgeRef(p, (0, 0), (0, -30)), Lc = 0.2 });
                break;
            case "hydro": // 10×10，左侧边静水压力（水位 y=0，γw=9810）
                _geo.AddLoopRegion(p, "block", 1, _geo.BuildLoop(p, Rect(10, 10)));
                Case("静水压力");
                Con("base_fixed", EdgeRef(p, (0, -10), (10, -10)), "fixed");
                Con("right_roller", EdgeRef(p, (10, -10), (10, 0)), "fix_ux");
                Load("water_left", "hydrostatic", cid, EdgeRef(p, (0, 0), (0, -10)), l => { l.WaterY = 0; l.GammaW = 9810; });
                ms.Lc = 0.5;
                break;
            case "spring": // 20×10 自重，底部弹簧 kx=ky=1e8 N/m/m，两侧水平滚动
                _geo.AddLoopRegion(p, "soil", 1, _geo.BuildLoop(p, Rect(20, 10)));
                Case("自重");
                Con("base_spring", EdgeRef(p, (0, -10), (20, -10)), "spring", c => { c.Kx = 1e8; c.Ky = 1e8; });
                Con("left_roller", EdgeRef(p, (0, 0), (0, -10)), "fix_ux");
                Con("right_roller", EdgeRef(p, (20, -10), (20, 0)), "fix_ux");
                Load("gravity", "gravity", cid, "*", l => { l.Gx = 0; l.Gy = -9.81; });
                break;
            case "disp": // 20×10，左边强制 ux = 10 mm，底固定，右边水平滚动
                _geo.AddLoopRegion(p, "soil", 1, _geo.BuildLoop(p, Rect(20, 10)));
                Case("强制位移");
                Con("base_fixed", EdgeRef(p, (0, -10), (20, -10)), "fixed");
                Con("left_push", EdgeRef(p, (0, 0), (0, -10)), "disp", c => { c.Ux = 0.01; c.CaseId = cid; });
                Con("right_roller", EdgeRef(p, (20, -10), (20, 0)), "fix_ux");
                Con("box_corner", "BOX", "fixed", c => { c.BoxX0 = 19.5; c.BoxY0 = -10.01; c.BoxX1 = 20.01; c.BoxY1 = -9.5; });
                break;
            case "combo": // 自重 + 地表荷载(梯形/斜向/集中力) + 水平地震 kh；组合
                _geo.AddLoopRegion(p, "soil", 1, _geo.BuildLoop(p, new[] { (0.0, -10.0), (20.0, -10.0), (20.0, 0.0), (15.0, 0.0), (10.0, 0.0), (5.0, 0.0), (0.0, 0.0) }));
                Case("自重"); Case("地表荷载"); Case("水平地震");
                Con("base_fixed", EdgeRef(p, (0, -10), (20, -10)), "fixed");
                Con("left_roller", EdgeRef(p, (0, 0), (0, -10)), "fix_ux");
                Con("right_roller", EdgeRef(p, (20, -10), (20, 0)), "fix_ux");
                Load("gravity", "gravity", 1, "*", l => { l.Gx = 0; l.Gy = -9.81; });
                Load("trapezoid", "edge_pressure", 2, EdgeRef(p, (10, 0), (15, 0)), l => { l.Q1 = 20e3; l.Q2 = 60e3; l.Direction = "normal"; });
                Load("inclined", "edge_pressure", 2, EdgeRef(p, (15, 0), (20, 0)), l => { l.Q1 = 10e3; l.Q2 = 10e3; l.Direction = "global"; l.Dx = 1; l.Dy = -1; });
                Load("point", "point_force", 2, PointRef(p, 5, 0), l => { l.Fx = 10e3; l.Fy = -50e3; });
                Load("kh", "body", 3, "*", l => { l.Kh = 0.1; l.Kv = 0; });
                p.Combos.Add(new LoadComboModel { Id = 1, Name = "G+1.5Q", ItemsText = "C1*1.0 + C2*1.5" });
                p.Combos.Add(new LoadComboModel { Id = 2, Name = "G+E", ItemsText = "C1*1.0 + C3*1.0" });
                p.SolveTarget = "combo:1";
                break;
            // ---------------- 第 5 步：结构单元基准
            case "struct_cantilever": // 软土(E=1kPa) 中嵌入竖直梁，底端固接，顶端水平力 10 kN/m：δ = PL³/3EI；C2 顶端力矩：θ… δ = ML²/2EI
            {
                p.Materials[0].E = 1e3; p.Materials[0].Rho = 0;
                _geo.AddLoopRegion(p, "soft", 1, _geo.BuildLoop(p, Rect2(0, -10, 2, 0)));
                Case("水平力"); Case("力矩");
                Con("base_fixed", EdgeRef(p, (0, -10), (2, -10)), "fixed");
                var t = Tpl(p, new StructTemplate { Name = "基准梁 EI=3e8", Type = "beam", E = 30e9, A = 0.1, I = 0.01, Spacing = 1 });
                var e = _lines.AddCurve(p, new Geometry.Curve(new(1, -10), new(1, 0)));
                StructService.ExtractFromLines(p, _lines, new[] { e }, t.Id, "基准", "fixed", "free");
                Load("P_top", "point_force", 1, PointRef(p, 1, 0), l => { l.Fx = 10e3; l.Fy = 0; });
                Load("M_top", "point_moment", 2, PointRef(p, 1, 0), l => { l.Magnitude = 10e3; });
                ms.Lc = 0.5; p.SolveTarget = "case:1";
                break;
            }
            case "struct_strut": // 土块右侧 y=-1 处水平支撑（远端铰接），预加力 300 kN @6 m
            {
                p.Materials[0].Rho = 0;
                _geo.AddLoopRegion(p, "block", 1, _geo.BuildLoop(p, new[] { (0.0, -5.0), (10.0, -5.0), (10.0, -1.0), (10.0, 0.0), (0.0, 0.0) }));
                Case("预加力");
                Con("base_fixed", EdgeRef(p, (0, -5), (10, -5)), "fixed");
                var t = Tpl(p, new StructTemplate { Name = "钢支撑 Φ609×16@6", Type = "strut", E = 206e9, A = 0.0298, Spacing = 6, Prestress = 300e3, Element = "truss" });
                var e = _lines.AddCurve(p, new Geometry.Curve(new(10, -1), new(12, -1)));
                StructService.ExtractFromLines(p, _lines, new[] { e }, t.Id, "支撑", "free", "pin");
                ms.Lc = 0.5;
                break;
            }
            case "struct_anchor": // 锚头在右侧面 (20,-2)，向左下倾斜入土，自由段 5 m + 锚固段；预应力 200 kN @1.5 m
            {
                p.Materials[0].Rho = 0;
                _geo.AddLoopRegion(p, "block", 1, _geo.BuildLoop(p, new[] { (0.0, -10.0), (20.0, -10.0), (20.0, -2.0), (20.0, 0.0), (0.0, 0.0) }));
                Case("预应力");
                Con("base_fixed", EdgeRef(p, (0, -10), (20, -10)), "fixed");
                Con("left_roller", EdgeRef(p, (0, 0), (0, -10)), "fix_ux");
                var t = Tpl(p, new StructTemplate { Name = "锚索 4Φs15.2@1.5", Type = "anchor", E = 195e9, A = 5.6e-4, Spacing = 1.5, Prestress = 200e3, FreeLength = 5 });
                var e = _lines.AddCurve(p, new Geometry.Curve(new(20, -2), new(8, -6)));
                StructService.ExtractFromLines(p, _lines, new[] { e }, t.Id, "锚杆", "free", "free");
                ms.Lc = 0.5;
                break;
            }
            case "struct_excavation": // 展示：两层土 + 地连墙(跨层) + 内支撑(远端铰) + 锚索 + 自重
            {
                p.Materials.Add(new MaterialModel { Id = 2, Name = "soil_lower", Type = "ElasticIsotropic", E = 60e6, Nu = 0.3, Rho = 2000 });
                _geo.AddLoopRegion(p, "lower", 2, _geo.BuildLoop(p, Rect2(0, -20, 30, -8)));
                _geo.AddLoopRegion(p, "upper", 1, _geo.BuildLoop(p, Rect2(0, -8, 30, 0)));
                Case("自重");
                Con("base_fixed", EdgeRef(p, (0, -20), (30, -20)), "fixed");
                Con("left_roller", EdgeRef(p, (0, -8), (0, -20)), "fix_ux");
                Con("left_roller2", EdgeRef(p, (0, 0), (0, -8)), "fix_ux");
                Con("right_roller", EdgeRef(p, (30, -20), (30, -8)), "fix_ux");
                Con("right_roller2", EdgeRef(p, (30, -8), (30, 0)), "fix_ux");
                Load("gravity", "gravity", cid, "*", l => { l.Gx = 0; l.Gy = -9.81; });
                StructService.EnsureTemplates(p);
                long T(string type) => p.StructTemplates.First(x => x.Type == type).Id;
                var w = new[] { _lines.AddCurve(p, new Geometry.Curve(new(10, 0), new(10, -1))),
                                _lines.AddCurve(p, new Geometry.Curve(new(10, -1), new(10, -4))),
                                _lines.AddCurve(p, new Geometry.Curve(new(10, -4), new(10, -15))) };
                StructService.ExtractFromLines(p, _lines, w, T("wall"), "围护墙");
                var st = _lines.AddCurve(p, new Geometry.Curve(new(10, -1), new(4, -1)));
                StructService.ExtractFromLines(p, _lines, new[] { st }, T("strut"), "内支撑", "free", "pin");
                var an = _lines.AddCurve(p, new Geometry.Curve(new(10, -4), new(22, -9)));
                StructService.ExtractFromLines(p, _lines, new[] { an }, T("anchor"), "锚杆");
                ms.Lc = 1.0;
                break;
            }
            default: throw new ArgumentException($"未知算例 {name}");
        }
        _db.Save(p);
        ApplyProject(_db.Load(p.DbPath));
        AppendLog($"[new] 第 2 步算例 {name}：{folder}");
    }

    public void SetMeshSize(double lc) { MeshSettings.Lc = lc; AppendLog($"[mesh] 全局尺寸改为 {lc}"); }
}
