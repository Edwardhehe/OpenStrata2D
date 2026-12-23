using System.Globalization;
using System.IO;
using System.Text;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 稳态渗流 Tcl 组装（对齐 Scripts/tcl_mech/seepage_steady.py）。
/// 热/渗流比拟：三角单元导水矩阵 Ke 拆成标量弹簧（twoNodeLink，DOF1=水头，uy 固定），
/// Static 求解；禁纯 Python 渗流回退。本步不接 Solve（见 SeepageCsharpSolve 后续）。
/// 特征/模态见 EigenCsharpSolve / TclEigenModalWriter。
/// </summary>
public sealed class TclSeepageSteadyWriter
{
    public const string ScriptFileName = "seepage.tcl";
    public const string HeadOutName = "seepage_head.out";
    /// <summary>材料未填渗透系数时的默认 k（m/s），与 seepage_steady.K_SEEP_DEFAULT 一致。</summary>
    public const double KDefault = 1e-5;

    public sealed class Input
    {
        public Dictionary<int, (double X, double Y)> Points { get; } = new();
        public List<(int Tag, IReadOnlyList<int> Conn, long RegionId)> Cells { get; } = new();
        /// <summary>区域 → 渗透系数 k（m/s）。</summary>
        public Dictionary<long, double> RegionK { get; } = new();
        /// <summary>Dirichlet 总水头（m）：节点 → h。</summary>
        public Dictionary<int, double> Heads { get; } = new();
        public bool UsedDefaultK { get; set; }
        /// <summary>分析工况上的收敛准则。稳态渗流一次 Newton 使用，不另放宽。</summary>
        public string ConvTest { get; set; } = TclConvergence.DefaultTest;
        public double ConvTol { get; set; } = TclConvergence.DefaultTol;
        public int ConvIter { get; set; } = TclConvergence.DefaultIter;
    }

    /// <summary>
    /// 从工程 + mesh_* + 渗流 BC 组装 Input。
    /// 显式 SeepageBcs（nodal_head / seepage_face）覆盖区域水位自由边界；
    /// bcs 为 null 时用 project.SeepageBcs 全部。
    /// </summary>
    public static Input BuildFromProject(
        ProjectData project,
        MeshTablesData mesh,
        IEnumerable<SeepageBcModel>? bcs = null,
        double kDefault = KDefault)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        RemovedDruckerPrager.ThrowIfPresent(project);
        TclMesh.RequireNonEmpty(mesh, "写稳态渗流 Tcl。");

        var mats = project.Materials.ToDictionary(m => m.Id);
        var regions = project.Regions.ToDictionary(r => r.Id);
        var input = new Input();
        (input.ConvTest, input.ConvTol, input.ConvIter) = TclConvergence.Read(project);
        TclMesh.FillPoints(input.Points, mesh);

        var usedDefault = false;
        foreach (var e in mesh.Elements)
        {
            if (e.RegionId is not long rid || !regions.TryGetValue(rid, out var region))
                throw new InvalidOperationException($"单元 {e.Id} 缺少 region_id 或区域不存在。");
            if (region.MaterialId is not long mid || !mats.TryGetValue(mid, out var mat))
                throw new InvalidOperationException($"区域 R{rid} 未赋材料。");

            var conn = TclMesh.Conn(e, input.Points);
            if (conn.Any(c => c <= 0) || conn.Distinct().Count() < 3)
                throw new InvalidOperationException($"单元 {e.Id} 节点连接无效。");
            input.Cells.Add((e.Id, conn, rid));

            if (!input.RegionK.ContainsKey(rid))
            {
                var k = mat.Permeability;
                if (k is null or <= 0)
                {
                    input.RegionK[rid] = kDefault;
                    usedDefault = true;
                }
                else
                    input.RegionK[rid] = k.Value;
            }
        }
        input.UsedDefaultK = usedDefault;

        // 自由边界：区域水位 → 外边界节点 Dirichlet（显式 BC 再覆盖）
        var freeBc = BuildFreeBoundaryHeads(input, project);
        foreach (var (n, h) in freeBc)
            input.Heads[n] = h;

        var bcList = (bcs ?? project.SeepageBcs).ToList();
        ApplyExplicitBcs(input, project, mesh, bcList);

        return input;
    }

    /// <summary>组装节点对弹簧刚度 pair_ks[(i,j)] = −Ke_ij（与 Python assemble_pair_springs 一致）。</summary>
    public static Dictionary<(int A, int B), double> AssemblePairSprings(Input input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var pair = new Dictionary<(int, int), double>();
        foreach (var (_, conn, rid) in input.Cells)
        {
            var k = input.RegionK.GetValueOrDefault(rid, KDefault);
            var pts = conn.Select(c => input.Points[c]).ToList();
            foreach (var (ia, ib, ic) in CellTris(conn.Count))
            {
                var ke = TriKe(pts[ia].X, pts[ia].Y, pts[ib].X, pts[ib].Y, pts[ic].X, pts[ic].Y, k);
                if (ke == null) continue;
                var tri = new[] { conn[ia], conn[ib], conn[ic] };
                for (var a = 0; a < 3; a++)
                for (var b = a + 1; b < 3; b++)
                {
                    var key = tri[a] < tri[b] ? (tri[a], tri[b]) : (tri[b], tri[a]);
                    pair[key] = pair.GetValueOrDefault(key) + (-ke[a][b]);
                }
            }
        }
        return pair;
    }

    /// <summary>写出 seepage.tcl（twoNodeLink 弹簧网 + sp 水头 + Static）。</summary>
    public string Write(Input input, string tclPath, string? headOutName = null)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Points.Count == 0 || input.Cells.Count == 0)
            throw new InvalidOperationException("Input 无节点或单元。");
        var nodeIds = input.Cells.SelectMany(c => c.Conn).Distinct().OrderBy(x => x).ToList();
        if (nodeIds.Count < 3)
            throw new InvalidOperationException("激活网格节点少于 3，无法组装渗流弹簧网。");
        var nodeIdSet = nodeIds.ToHashSet();
        var headNodes = input.Heads.Where(kv => nodeIdSet.Contains(kv.Key)).ToList();
        if (headNodes.Count < 2)
            throw new InvalidOperationException(
                "稳态渗流 Dirichlet 水头节点少于 2（请设置渗流边界或区域水位）。");

        var pairKs = AssemblePairSprings(input);
        headOutName ??= HeadOutName;
        var dir = Path.GetDirectoryName(Path.GetFullPath(tclPath))!;
        Directory.CreateDirectory(dir);

        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("wipe");
        sb.AppendLine("model basic -ndm 2 -ndf 2");
        foreach (var tag in nodeIds)
        {
            var (x, y) = input.Points[tag];
            sb.AppendLine(string.Create(inv, $"node {tag} {x:G8} {y:G8}"));
            sb.AppendLine($"fix {tag} 0 1");
        }

        var mid = 1;
        foreach (var ((i, j), ks) in pairKs.OrderBy(kv => kv.Key.A).ThenBy(kv => kv.Key.B))
        {
            if (Math.Abs(ks) < 1e-30) continue;
            if (!input.Points.ContainsKey(i) || !input.Points.ContainsKey(j)) continue;
            sb.AppendLine(string.Create(inv, $"uniaxialMaterial Elastic {mid} {ks:G8}"));
            // -orient 锁定局部 dir1 到全局 X，使相对 DOF1 = head_i - head_j。
            // 注意：OpenSees twoNodeLink 的 -orient 需要 3 或 6 个值，2 个值会报 insufficient arguments，
            // 故此处固定写 6 值形式。
            sb.AppendLine($"element twoNodeLink {mid} {i} {j} -mat {mid} -dir 1 -orient 1 0 0 0 1 0");
            mid++;
        }

        sb.AppendLine("timeSeries Constant 1");
        sb.AppendLine("pattern Plain 1 1 {");
        foreach (var (n, h) in headNodes.OrderBy(kv => kv.Key))
        {
            if (!input.Points.ContainsKey(n)) continue;
            sb.AppendLine(string.Create(inv, $"  sp {n} 1 {h:G8}"));
        }
        sb.AppendLine("}");
        sb.AppendLine("system UmfPack");
        sb.AppendLine("numberer RCM");
        sb.AppendLine("constraints Transformation");
        sb.AppendLine("integrator LoadControl 1.0");
        sb.AppendLine(TclConvergence.Line(input.ConvTest, input.ConvTol, input.ConvIter));
        sb.AppendLine("algorithm Newton");
        sb.AppendLine("analysis Static");
        sb.AppendLine("set ok [analyze 1]");
        TclConvergence.EmitStopUnlessConverged(sb);
        sb.AppendLine($"set f [open \"{headOutName}\" \"w\"]");
        sb.AppendLine("foreach n [getNodeTags] {");
        sb.AppendLine("  puts $f \"$n [nodeDisp $n 1]\"");
        sb.AppendLine("}");
        sb.AppendLine("close $f");
        sb.AppendLine("puts HEAD_FILE_OK");
        sb.AppendLine("exit");
        File.WriteAllText(tclPath, sb.ToString(), new UTF8Encoding(false));
        return tclPath;
    }

    /// <summary>从工程路径读 mesh_* 写出 results/seepage.tcl。不接 Solve。</summary>
    public string WriteFromProject(ProjectData project, ProjectDbService? db = null,
        string? outDir = null, IEnumerable<SeepageBcModel>? bcs = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (string.IsNullOrWhiteSpace(project.DbPath) && string.IsNullOrWhiteSpace(project.ProjectPath))
            throw new InvalidOperationException("工程路径未知，无法读取 mesh_* 表。");
        db ??= new ProjectDbService();
        var mesh = db.LoadMeshTables(project.DbPath ?? project.ProjectPath);
        var input = BuildFromProject(project, mesh, bcs);
        var dir = outDir ?? Path.Combine(project.ProjectPath, "results");
        Directory.CreateDirectory(dir);
        return Write(input, Path.Combine(dir, ScriptFileName));
    }

    // --- BC 映射 ---

    internal static void ApplyExplicitBcs(
        Input input, ProjectData project, MeshTablesData mesh, IReadOnlyList<SeepageBcModel> bcs,
        IReadOnlySet<int>? allowedNodes = null)
    {
        foreach (var c in bcs)
        {
            var kind = (c.Kind ?? "nodal_head").Trim();
            var nodes = ResolveBcNodes(project, mesh, input, c);
            var q0 = c.QZeroWhenBelow;
            if (kind.Equals("seepage_face", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var n in nodes)
                {
                    if (allowedNodes != null && !allowedNodes.Contains(n)) continue;
                    if (!input.Points.TryGetValue(n, out var pt)) continue;
                    var h = pt.Y; // 压力水头=0 → h=y
                    if (q0 && h < pt.Y - 1e-12) continue;
                    input.Heads[n] = h;
                }
            }
            else if (kind.Equals("nodal_head", StringComparison.OrdinalIgnoreCase))
            {
                if (c.Value is not double val)
                    throw new InvalidOperationException($"渗流边界 {c.Name}：节点水头缺少值。");
                var ht = (c.HeadType ?? "total").Trim();
                foreach (var n in nodes)
                {
                    if (allowedNodes != null && !allowedNodes.Contains(n)) continue;
                    if (!input.Points.TryGetValue(n, out var pt)) continue;
                    var h = ht.Equals("pressure", StringComparison.OrdinalIgnoreCase) ? val + pt.Y : val;
                    if (q0 && h < pt.Y - 1e-12) continue;
                    input.Heads[n] = h;
                }
            }
            else
                throw new InvalidOperationException($"渗流边界 {c.Name}：未知类型 {c.Kind}。");
        }
    }

    /// <summary>解析渗流 BC 目标节点：E→mesh_edge_segs.GeoEdgeId；P→最近网格点；BOX→包围盒。</summary>
    internal static List<int> ResolveBcNodes(
        ProjectData project, MeshTablesData mesh, Input input, SeepageBcModel c)
    {
        var parts = ProjectDbService.ParseTargets(c.Target);
        if (parts.Count == 0 && c.BoxX0 is not null)
            parts = new[] { ("box", (long?)null) };

        var ns = new List<int>();
        foreach (var (kind, tid) in parts)
        {
            if (kind.Equals("edge", StringComparison.OrdinalIgnoreCase) && tid is long eid)
            {
                var fromSeg = mesh.EdgeSegs
                    .Where(s => s.GeoEdgeId == eid)
                    .SelectMany(s => new[] { s.N1, s.N2 })
                    .Where(n => input.Points.ContainsKey(n))
                    .Distinct();
                var list = fromSeg.ToList();
                if (list.Count == 0)
                    throw new InvalidOperationException(
                        $"渗流边界 {c.Name}：几何边 E{eid} 无对应网格边段（请先剖分入库）。");
                ns.AddRange(list);
            }
            else if (kind.Equals("node", StringComparison.OrdinalIgnoreCase) && tid is long meshId)
            {
                if (input.Points.ContainsKey((int)meshId))
                    ns.Add((int)meshId);
            }
            else if (kind.Equals("point", StringComparison.OrdinalIgnoreCase) && tid is long pid)
            {
                var gp = project.Points.FirstOrDefault(p => p.Id == pid)
                         ?? throw new InvalidOperationException($"渗流边界 {c.Name}：几何点 P{pid} 不存在。");
                var best = input.Points
                    .OrderBy(kv => Dist2(kv.Value.X, kv.Value.Y, gp.X, gp.Y))
                    .Select(kv => kv.Key)
                    .First();
                ns.Add(best);
            }
            else if (kind.Equals("box", StringComparison.OrdinalIgnoreCase)
                     || string.Equals(c.Target, "BOX", StringComparison.OrdinalIgnoreCase))
            {
                if (c.BoxX0 is not double x0 || c.BoxY0 is not double y0
                    || c.BoxX1 is not double x1 || c.BoxY1 is not double y1)
                    throw new InvalidOperationException($"渗流边界 {c.Name}：BOX 缺少包围盒坐标。");
                var xa = Math.Min(x0, x1); var xb = Math.Max(x0, x1);
                var ya = Math.Min(y0, y1); var yb = Math.Max(y0, y1);
                var tol = 1e-9 * Math.Max(Math.Max(xb - xa, yb - ya), 1.0);
                foreach (var (n, (x, y)) in input.Points)
                {
                    if (x >= xa - tol && x <= xb + tol && y >= ya - tol && y <= yb + tol)
                        ns.Add(n);
                }
            }
            else if (kind is "all" or "?")
                throw new InvalidOperationException($"渗流边界 {c.Name}：目标 {c.Target} 无效。");
        }
        return ns.Distinct().ToList();
    }

    /// <summary>
    /// 稳态自由边界水头。与施工阶段、视口同一规则：测压线优先，否则用水平水位
    /// （<see cref="WaterService.Of"/> 的 <c>HeadAt</c>）。仅处理激活外边界边。
    /// </summary>
    public static Dictionary<int, double> BuildFreeBoundaryHeads(Input input, ProjectData project)
    {
        var wreg = new Dictionary<long, RegionWater>();
        foreach (var r in project.Regions)
        {
            var w = WaterService.Of(r);
            if (!w.IsDry) wreg[r.Id] = w;
        }
        if (wreg.Count == 0) return new Dictionary<int, double>();
        return StagedSeepageCoupling.BuildFreeBoundaryHeads(input, wreg);
    }

    // --- 几何 / Ke ---

    internal static IEnumerable<(int Ia, int Ib, int Ic)> CellTris(int nnode)
    {
        if (nnode == 3) { yield return (0, 1, 2); yield break; }
        if (nnode == 4)
        {
            yield return (0, 1, 2);
            yield return (0, 2, 3);
            yield break;
        }
        for (var i = 1; i < nnode - 1; i++)
            yield return (0, i, i + 1);
    }

    /// <summary>返回 3×3 Ke，面积过小则 null。</summary>
    internal static double[][]? TriKe(double xa, double ya, double xb, double yb, double xc, double yc, double k)
    {
        var a2 = (xb - xa) * (yc - ya) - (xc - xa) * (yb - ya);
        var a = 0.5 * a2;
        if (Math.Abs(a) < 1e-30) return null;
        var b = new[] { yb - yc, yc - ya, ya - yb };
        var c = new[] { xc - xb, xa - xc, xb - xa };
        var f = k / (4.0 * Math.Abs(a));
        var ke = new double[3][];
        for (var i = 0; i < 3; i++)
        {
            ke[i] = new double[3];
            for (var j = 0; j < 3; j++)
                ke[i][j] = f * (b[i] * b[j] + c[i] * c[j]);
        }
        return ke;
    }

    static double Dist2(double x0, double y0, double x1, double y1)
    {
        var dx = x0 - x1; var dy = y0 - y1;
        return dx * dx + dy * dy;
    }
}
