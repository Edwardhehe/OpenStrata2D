using System.Globalization;
using System.IO;
using System.Text;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// HS 施工阶段 Tcl 组装，对齐 hs_opensees_nd.write_staged_quad_tcl：
/// 全土 HS、K0 IC + loadConst（ResetDisp 只改位移文件参考零点，不调用 Domain::reset）、
/// 阶段循环、自重用单元体力（开挖 remove 或填土新生后，按 eleForce 把不平衡力从 1 坡到 0）、
/// 开挖阶段只施加非自重荷载增量、orphan remove node、简单 bonded 结构（TclStructElems）。
/// 产品路径由 HsStagedCsharpSolve 调用。
/// </summary>
public sealed class TclHsStagedWriter
{
    public const string ScriptFileName = "hs_staged.tcl";
    public const double DefaultG = 9.81;

    public sealed class HsMat
    {
        public double[] Props16 { get; init; } = Array.Empty<double>();
        public double Rho { get; init; }
        public double K0nc { get; init; }
        public double Density => Rho;
    }

    public sealed class StageSpec
    {
        public long StageId { get; init; }
        public string Name { get; init; } = "";
        public int Seq { get; init; }
        public int NSteps { get; set; } = 8;
        public HashSet<int> ActiveElements { get; } = new();
        public HashSet<long> ActiveStructs { get; } = new();
        public HashSet<long> ActiveLoads { get; } = new();
        public HashSet<long> ActiveConstraints { get; } = new();
        public Dictionary<int, double> LoadsFx { get; } = new();
        public Dictionary<int, double> LoadsFy { get; } = new();
        /// <summary>集中力矩 Mz（梁 ndf=3）。</summary>
        public Dictionary<int, double> LoadsMz { get; } = new();
        /// <summary>非自重外荷载 Fx（边压/静水/点力/渗流半耦合），与 LoadsFx 中自重分量分离。</summary>
        public Dictionary<int, double> ExtLoadsFx { get; } = new();
        /// <summary>非自重外荷载 Fy。</summary>
        public Dictionary<int, double> ExtLoadsFy { get; } = new();
        /// <summary>非自重外荷载 Mz。</summary>
        public Dictionary<int, double> ExtLoadsMz { get; } = new();
        /// <summary>本阶段激活构件的预加力覆盖（N/m，拉为正）。</summary>
        public Dictionary<long, double> Preload { get; } = new();
        /// <summary>本阶段开始时记下位移，写出的位移文件减去该参考。不调用 Domain::reset。</summary>
        public bool ResetDisp { get; set; }
        /// <summary>本阶段为稳态渗流耦合（半耦合载荷）。</summary>
        public bool Seepage { get; set; }
        /// <summary>本阶段结束后做强度折减 SRM。</summary>
        public bool Srm { get; set; }
        /// <summary>阶段累计区域水位（浮重度/孔压跳跃）。</summary>
        public Dictionary<long, RegionWater> WaterReg { get; } = new();
        /// <summary>可选：本阶段渗流总水头（节点→h）；空则静水退化。</summary>
        public Dictionary<int, double>? SeepHeads { get; set; }
        /// <summary>本阶段生效的节点固定（包围盒 ∪ 激活约束）。</summary>
        public Dictionary<int, (int FixUx, int FixUy)> Fix { get; } = new();
        /// <summary>本阶段生效的地面弹簧。</summary>
        public List<(int Node, double Kx, double Ky)> Springs { get; } = new();
        /// <summary>本阶段生效的强制位移。</summary>
        public Dictionary<(int Node, int Dof), double> Disps { get; } = new();
        /// <summary>
        /// 单元体力（单位体积力，kN/m³）：单元 tag → (b1, b2)。自重写在此处而非节点力，
        /// 单元 <c>remove</c> 时重量与刚度一并消失；随后用 eleForce 把出现的不平衡力从 1 坡到 0。
        /// </summary>
        public Dictionary<int, (double Bx, double By)> Body { get; } = new();
    }

    public sealed class Input
    {
        public Dictionary<int, (double X, double Y)> Points { get; } = new();
        public List<(int Tag, IReadOnlyList<int> Conn, long RegionId)> Cells { get; } = new();
        public Dictionary<long, HsMat> Materials { get; } = new();
        public Dictionary<long, long> RegionMaterialId { get; } = new();
        public Dictionary<int, (int FixUx, int FixUy)> Fix { get; } = new();
        /// <summary>边界弹簧，施工阶段按初始施加。</summary>
        public List<(int Node, double Kx, double Ky)> Springs { get; } = new();
        /// <summary>强制位移，施工阶段按初始 sp 施加。</summary>
        public Dictionary<(int Node, int Dof), double> Disps { get; } = new();
        public List<StageSpec> Stages { get; } = new();
        public double Thickness { get; set; } = 1.0;
        /// <summary>与 fix 同向被跳过的弹簧说明，写出时 puts 到求解日志。</summary>
        public List<string> BoundaryWarnings { get; } = new();
        public double G { get; set; } = DefaultG;
        public bool K0Ic { get; set; } = true;
        /// <summary>用户选择的初始地应力，以及材料/坡面不允许 K0 时的实际方法。</summary>
        public TclGeostatic.Choice? Geostatic { get; set; }
        /// <summary>K0 过程的单元应力（压缩为正，与 HardeningSoil 初应力约定一致）。</summary>
        public Dictionary<int, TclGeostatic.CellStress> K0Field { get; } = new();
        public TclStructElems.Plan? Structs { get; set; }
        /// <summary>零厚度接触。无接触或墙从未激活时为 null。</summary>
        public ContactModel? Contact { get; set; }
        /// <summary>分析工况上的绝对收敛准则。K0、重力、开挖和混自由度都用这一条；混自由度且未显式指定时改用不平衡力。</summary>
        public string ConvTest { get; set; } = TclConvergence.DefaultTest;
        public double ConvTol { get; set; } = TclConvergence.DefaultTol;
        public int ConvIter { get; set; } = TclConvergence.DefaultIter;
        /// <summary>工况准则偏离默认三元组时为真。</summary>
        public bool ConvExplicit { get; set; }
    }

    public static string DispOutName(int stageIndex) =>
        string.Create(CultureInfo.InvariantCulture, $"hs_stage_{stageIndex}_disp.out");

    /// <summary>单阶段土体应力（积分点平均 sxx syy sxy）。</summary>
    public static string StressOutName(int stageIndex) =>
        string.Create(CultureInfo.InvariantCulture, $"hs_stage_{stageIndex}_stress.out");

    /// <summary>单阶段结构局部内力（localForce）。</summary>
    public static string ForceOutName(int stageIndex) =>
        string.Create(CultureInfo.InvariantCulture, $"hs_stage_{stageIndex}_force.out");

    /// <summary>单阶段积分点状态（HS 状态向量不按 DP 解；C# 用 Mohr-Coulomb 补屈服）。</summary>
    public static string PlasticOutName(int stageIndex) =>
        string.Create(CultureInfo.InvariantCulture, $"hs_stage_{stageIndex}_plastic.out");

    /// <summary>
    /// 阶段 0 已经激活的单元。K0 的地表和上覆土重只看这些单元，后面才填筑的路堤不参与。
    /// </summary>
    private static List<(int Tag, IReadOnlyList<int> Conn, long RegionId)> Stage0Cells(Input input)
    {
        var list = new List<(int Tag, IReadOnlyList<int> Conn, long RegionId)>();
        if (input.Stages.Count == 0)
            return list;
        var active = input.Stages[0].ActiveElements;
        foreach (var cell in input.Cells)
        {
            if (active.Contains(cell.Tag))
                list.Add(cell);
        }
        return list;
    }

    /// <summary>给定单元用到的节点坐标。</summary>
    private static Dictionary<int, (double X, double Y)> PointsOf(
        IReadOnlyList<(int Tag, IReadOnlyList<int> Conn, long RegionId)> cells,
        IReadOnlyDictionary<int, (double X, double Y)> points)
    {
        var subset = new Dictionary<int, (double X, double Y)>();
        foreach (var (_, conn, _) in cells)
        {
            foreach (var n in conn)
            {
                if (points.TryGetValue(n, out var xy))
                    subset[n] = xy;
            }
        }
        return subset;
    }

    /// <summary>
    /// 阶段 0 有节点外力或强制位移。此时走 NilStep：初应力留在材料上，外荷载用 Linear 坡道，不写 reset。
    /// </summary>
    private static bool Stage0HasExternalAction(StageSpec stage) =>
        stage.LoadsFx.Count > 0
        || stage.LoadsFy.Count > 0
        || stage.LoadsMz.Count > 0
        || stage.Disps.Count > 0;

    public static Input BuildFromProject(
        ProjectData project,
        MeshTablesData mesh,
        string? meshGroupsJson = null,
        double g = DefaultG,
        IReadOnlyDictionary<int, IReadOnlyDictionary<int, double>>? stageSeepHeads = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        g = TclMech.ResolveGravity(project, g, DefaultG);
        RemovedDruckerPrager.ThrowIfPresent(project);
        TclMesh.RequireNonEmpty(mesh, "写 HS staged Tcl。");
        var solveStages = StageSetService.ActiveStages(project).ToList();
        if (solveStages.Count == 0)
            throw new InvalidOperationException("工程无施工阶段，无法组装 HS staged Tcl。");

        // 瞬态渗流对齐胖脚本：IsCoupledSeepage 含 seepage_transient → 稳态半耦合

        var mats = project.Materials.ToDictionary(m => m.Id);
        var regions = project.Regions.ToDictionary(r => r.Id);
        var catalog = AnalysisCaseService.MeshNames(project);
        var allowedGroups = TclStagedWriter.ResolveMeshGroups(meshGroupsJson, catalog);
        var regionAllowed = new HashSet<long>(
            project.Regions
                .Where(r => allowedGroups.Contains(AnalysisCaseService.MeshKey(r)))
                .Select(r => r.Id));

        var input = new Input { G = g };
        input.Thickness = TclMech.ReadThickness(project);
        (input.ConvTest, input.ConvTol, input.ConvIter) = TclConvergence.Read(project);
        input.ConvExplicit = TclConvergence.IsExplicit(project);
        ContactGuard.ThrowIfStagedBlocked(project, solveStages);
        var states = StageService.States(project, solveStages);
        var contactEver = new HashSet<long>();
        foreach (var stEarly in states)
            foreach (var sid in stEarly.Structs) contactEver.Add(sid);
        var preparedContact = ContactMesh.Prepare(project, mesh, contactEver);
        mesh = preparedContact.Mesh;
        input.Contact = preparedContact.Model.HasGeometry ? preparedContact.Model : null;
        TclMesh.FillPoints(input.Points, mesh);

        foreach (var e in mesh.Elements)
        {
            if (e.RegionId is not long rid || !regions.TryGetValue(rid, out var region))
                throw new InvalidOperationException($"单元 {e.Id} 缺少 region_id 或区域不存在。");
            if (!regionAllowed.Contains(rid))
                continue;
            if (region.MaterialId is not long mid || !mats.TryGetValue(mid, out var mat))
                throw new InvalidOperationException($"区域 R{rid} 未赋材料。");
            if (!HardeningSoilProps.IsHs(mat.Type))
                throw new InvalidOperationException(
                    $"材料 {mat.Name}（type={mat.Type}）非 HardeningSoil；HS staged 要求全土 HS。");

            input.RegionMaterialId[rid] = mid;
            if (!input.Materials.ContainsKey(mid))
            {
                var props = HardeningSoilProps.Props16(mat);
                input.Materials[mid] = new HsMat
                {
                    Props16 = props,
                    Rho = mat.Rho ?? 0.0,
                    K0nc = props[9],
                };
            }

            input.Cells.Add((e.Id, TclMesh.Conn(e, input.Points), rid));
        }

        var boxFix = new Dictionary<int, (int FixUx, int FixUy)>();
        TclConstraints.ApplyBoxFixes(boxFix, input.Points, project.Boundaries);
        TclMech.ApplyBoundaries(
            input.Fix, input.Springs, input.Disps, project, mesh, input.Points, input.Thickness, input.BoundaryWarnings);

        var ordered = StageService.Ordered(solveStages).ToList();
        if (states.Count != ordered.Count)
            throw new InvalidOperationException("StageService.States 与阶段列表长度不一致。");

        if (project.StructMembers.Count > 0)
        {
            if (!TclStructElems.IsSimpleSupported(project))
                throw new InvalidOperationException(
                    "结构含不支持的界面/缺模板或无可提取边，本步 HS staged Tcl 不支持；请走胖脚本。");
            input.Structs = TclStructElems.BuildFromProject(project, mesh);
            // no_rot 落在梁孪生上时锁孪生 rz（土体节点无转角自由度，由 Apply 按约定跳过）。
            TclConstraints.ApplyNoRotToPlan(project, mesh, input.Points, input.Structs);
        }

        Dictionary<int, double>? carriedHeads = null;
        var stagedBody = new TclStageBody();
        for (var i = 0; i < ordered.Count; i++)
        {
            var stg = ordered[i];
            var st = states[i];
            var spec = new StageSpec
            {
                StageId = stg.Id,
                Name = string.IsNullOrWhiteSpace(stg.Name) ? $"stage{i}" : stg.Name,
                Seq = stg.Seq,
                NSteps = stg.Steps ?? 8,
                ResetDisp = stg.ResetDisp,
                Seepage = StagedSeepageCoupling.IsCoupledSeepage(stg),
                Srm = StagedSrmCoupling.IsStageEndSrm(stg)
            };
            var activeRegs = st.Regions.Where(regionAllowed.Contains).ToHashSet();
            foreach (var (etag, _, rid) in input.Cells)
            {
                if (activeRegs.Contains(rid))
                    spec.ActiveElements.Add(etag);
            }
            foreach (var sid in st.Structs) spec.ActiveStructs.Add(sid);
            foreach (var lid in st.Loads) spec.ActiveLoads.Add(lid);
            foreach (var cid in st.Constraints) spec.ActiveConstraints.Add(cid);
            TclStageBoundary.CopyActive(
                spec.Fix, spec.Springs, spec.Disps, boxFix, project, mesh, input.Points, input.Thickness,
                spec.ActiveConstraints, input.BoundaryWarnings);
            if (input.Contact != null)
                ContactMesh.CopySupports(input.Contact, spec.Fix, spec.Springs, spec.Disps);
            foreach (var (id, preload) in st.Preload) spec.Preload[id] = preload;
            foreach (var (rid, rw) in st.WaterReg)
                spec.WaterReg[rid] = rw;
            IReadOnlyDictionary<int, double>? freshHeads = null;
            if (stageSeepHeads is not null && stageSeepHeads.TryGetValue(i, out var heads))
                freshHeads = heads;
            carriedHeads = StagedSeepageCoupling.CarryHeads(carriedHeads, freshHeads);
            if (carriedHeads is { Count: > 0 })
                spec.SeepHeads = new Dictionary<int, double>(carriedHeads);
            // 自重：写在单元体力（b1 b2）上，与 OpenSees 官方开挖算例一致。
            // 单元 remove 或新生时重量与刚度立即变化；分析前再用 eleForce 把残差从 1 坡到 0。
            ApplyBodyForce(input, spec, project.Loads, g);
            // 边压等外荷载写入 ExtLoads，再合并进 Loads（开挖阶段只施加 Ext 增量，跳过自重增量）
            TclNodalLoads.ApplyEdgeHydroPoint(
                spec.ExtLoadsFx, spec.ExtLoadsFy, project, mesh, input.Points, input.Cells, input.Thickness,
                activeElementTags: spec.ActiveElements,
                onlyLoadIds: spec.ActiveLoads,
                includePointForces: input.Contact == null);
            if (input.Contact != null)
                TclMech.ApplyContactPointLoads(
                    input.Contact, mesh, project, input.Points, spec.ExtLoadsFx, spec.ExtLoadsFy, spec.ActiveLoads);
            TclNodalLoads.ApplyPointMoments(
                spec.ExtLoadsMz, project, mesh, input.Points, input.Structs,
                onlyLoadIds: spec.ActiveLoads,
                activeStructIds: spec.ActiveStructs);
            // 浮力已折算进单元体力，这里只留水位差造成的界面孔压跳跃。
            if (spec.Seepage || spec.WaterReg.Values.Any(w => !w.IsDry))
            {
                StagedSeepageCoupling.ApplyWaterJumps(
                    input.Points, input.Cells, spec.ActiveElements,
                    spec.ExtLoadsFx, spec.ExtLoadsFy, spec.WaterReg,
                    input.Thickness, g);
            }
            stagedBody.AddCorrections(input.Cells, input.Points, input.Thickness, spec.ActiveElements,
                spec.Body, spec.ExtLoadsFx, spec.ExtLoadsFy);
            MergeExtIntoTotal(spec);
            input.Stages.Add(spec);
        }

        var stage0Cells = Stage0Cells(input);
        var requested = project.InitMethod;
        input.Geostatic = TclGeostatic.Resolve(
            requested, soilsSupportK0: true, TclGeostatic.SurfaceIsLevel(PointsOf(stage0Cells, input.Points)));
        input.K0Ic = input.Geostatic.Effective == TclGeostatic.Kind.K0;
        if (input.K0Ic)
        {
            var field = TclGeostatic.StressByElement(stage0Cells, input.Points, (rid, x) =>
            {
                var mat = input.Materials[input.RegionMaterialId[rid]];
                double? water = null;
                if (input.Stages.Count > 0 && input.Stages[0].WaterReg.TryGetValue(rid, out var rw) && !rw.IsDry)
                    water = rw.HeadAt(x);
                else if (regions.TryGetValue(rid, out var reg))
                    water = reg.WaterTableY;
                var c = mat.Props16.Length > 4 ? mat.Props16[4] : 0;
                var phi = mat.Props16.Length > 5 ? mat.Props16[5] : 0;
                return (mat.Rho, mat.K0nc, c, phi, water);
            }, input.G);
            foreach (var kv in field)
                input.K0Field[kv.Key] = kv.Value;
        }

        ContactLife.NoteUserFrictionInInitial(
            input.Contact,
            input.Stages.Count > 0 && TclGeostatic.IsContactInitialStep(input.Geostatic.Effective),
            input.Stages.Count > 0 ? input.Stages[0].ActiveStructs : null);
        return input;
    }

    public string Write(Input input, string tclPath)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Points.Count == 0 || input.Cells.Count == 0)
            throw new InvalidOperationException("Input 无节点或单元。");
        if (input.Stages.Count == 0)
            throw new InvalidOperationException("Input 无施工阶段。");

        var dir = Path.GetDirectoryName(Path.GetFullPath(tclPath))!;
        Directory.CreateDirectory(dir);
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        void L(string s) => sb.AppendLine(s);

        var cellMap = input.Cells.ToDictionary(c => c.Tag, c => (c.Conn, c.RegionId));
        var stage0Pts = PointsOf(Stage0Cells(input), input.Points);
        // K0 回退深度只量到阶段 0 已激活单元的地表，不含尚未填筑的路堤。
        var yTop = stage0Pts.Count > 0 ? stage0Pts.Values.Max(p => p.Y) : 0.0;
        var k0Ic = input.K0Ic;
        // 斜坡 K0，或 K0 阶段 0 已有节点外力、强制位移时走 NilStep，避免随后的 reset 清掉这些作用。
        // 重力初应力没有这次 reset，不标 K0_NIL_STEP。
        var nilStep = k0Ic && (
            input.Geostatic?.NilStep == true
            || (input.Stages.Count > 0 && Stage0HasExternalAction(input.Stages[0])));

        L("wipe");
        L("fconfigure stdout -buffering line");
        L("fconfigure stderr -buffering line");
        L("model basic -ndm 2 -ndf 2");
        TclConstraints.EmitWarnings(sb, input.BoundaryWarnings);
        ContactLife.EmitWarnings(sb, input.Contact);
        var geoName = input.Geostatic?.TclName ?? (k0Ic ? "k0" : "gravity");
        var geoFb = input.Geostatic?.Fallback ?? "";
        L($"puts \"{TclGeostatic.Banner} {geoName} fallback={geoFb}\"");

        // base HS materials (no init stress)
        foreach (var mid in input.Materials.Keys.OrderBy(x => x))
            EmitHsMaterial(sb, (int)mid, input.Materials[mid], null, inv);

        var eleMid = new Dictionary<int, int>();
        var nextMid = 100000;
        var stage0Active = input.Stages[0].ActiveElements;

        foreach (var (etag, conn, rid) in input.Cells)
        {
            var baseMid = input.RegionMaterialId[rid];
            if (k0Ic && stage0Active.Contains(etag))
            {
                var mat = input.Materials[baseMid];
                (double Sxx, double Syy, double S33, double Sxy) sig;
                if (input.K0Field.TryGetValue(etag, out var preset))
                    sig = (preset.Sxx, preset.Syy, preset.Szz, preset.Sxy);
                else
                    sig = TclHsStaticWriter.K0StressForCell(input.Points, conn, new TclHsStaticWriter.HsMat
                    {
                        Props16 = mat.Props16,
                        Rho = mat.Rho,
                        K0nc = mat.K0nc,
                    }, input.G, yTop);
                var mid = nextMid++;
                EmitHsMaterial(sb, mid, mat, sig, inv);
                eleMid[etag] = mid;
            }
            else
            {
                eleMid[etag] = (int)baseMid;
            }
        }

        // 节点随单元出现。fix/弹簧按阶段激活集 Sync（对齐 TclStagedWriter + TclStageBoundary.Runtime）。
        var nodesCreated = new HashSet<int>();
        // 跨阶段累计已删除节点：强制位移的 sp 与荷载不能再为这些节点重写（指向不存在节点会 FATAL）。
        var droppedAll = new HashSet<int>();
        var bc = new TclStageBoundary.Runtime();
        void EnsureNode(int n, StageSpec stage)
        {
            if (!nodesCreated.Add(n)) return;
            droppedAll.Remove(n);
            if (!input.Points.TryGetValue(n, out var xy)) return;
            TclMesh.EmitNode(sb, n, xy.X, xy.Y, inv);
            if (stage.Fix.TryGetValue(n, out var fx) && (fx.FixUx != 0 || fx.FixUy != 0))
            {
                L($"fix {n} {fx.FixUx} {fx.FixUy}");
                bc.NoteFix(n, fx.FixUx, fx.FixUy);
            }
        }

        /// <summary>
        /// 激活构件引用的土节点若已被上一阶段开挖钝化删除（<c>remove node</c>），先补建再写 truss/构件。
        /// 与 <see cref="TclStagedWriter"/> 同语义：开挖允许删孤儿，激活时再建。
        /// </summary>
        void EnsureStructEndNodes(TclStructElems.Plan sub, StageSpec stage)
        {
            void One(int n)
            {
                var soil = n >= TclStructElems.StructNodeBase && n < TclStructElems.GenNodeBase
                    ? n - TclStructElems.StructNodeBase
                    : n;
                if (soil >= TclStructElems.StructNodeBase) return; // GEN 节点不在网格里
                EnsureNode(soil, stage);
            }
            foreach (var tr in sub.Trusses) { One(tr.I); One(tr.J); }
            foreach (var bm in sub.Beams) { One(bm.I); One(bm.J); }
        }

        L(k0Ic ? "timeSeries Constant 1" : "timeSeries Linear 1");
        TclStageRamp.EmitProcs(sb);
        if (TclElementLife.LaterStageActivates(input.Stages.Select(s => (IReadOnlyCollection<int>)s.ActiveElements)))
            TclElementLife.AppendStrainFreeProc(sb);

        var prevActive = new HashSet<int>();
        var prevLoadsFy = new Dictionary<int, double>();
        var prevLoadsFx = new Dictionary<int, double>();
        var prevLoadsMz = new Dictionary<int, double>();
        var created = new HashSet<int>();
        var prevStruct = new HashSet<long>();
        var structMatTag = 1_000_000;
        var pat = 0;
        var patternTags = new List<int>();
        var hasReset = false;
        // 上阶段已施加的 imposed disp（pattern 内 sp）。无孤儿时 loadConst 不拆 pattern，须按阶段 remove/重写。
        var prevImposedDisp = new Dictionary<(int Node, int Dof), double>();
        var contactLife = ContactLife.Create(input.Contact);
        var contactInitial0 = TclGeostatic.IsContactInitialStep(input.Geostatic?.Effective ?? TclGeostatic.Kind.Gravity);
        var contactStages = input.Stages.Select((s, i) =>
            (i == 0 && contactInitial0, s.ActiveStructs)).ToList();
        var contactUmf = input.Contact?.NeedsUmfPack(contactStages) == true;

        for (var si = 0; si < input.Stages.Count; si++)
        {
            var spec = input.Stages[si];
            var nameEsc = TclResultDump.EscapeLabel(spec.Name);
            // STAGE_BEGIN 仍写在本阶段求解之后（测试用它切开阶段体）。失败时进程已 exit，
            // 所以在 analyze 之前另打 STAGE_SOLVE，带上阶段名和收敛准则。
            var mixedNdf = input.Structs is { HasTwins: true } && spec.ActiveStructs.Count > 0;
            var convLine = TclMixedDof.SolveTestLine(mixedNdf, input.ConvExplicit,
                input.ConvTest, input.ConvTol, input.ConvIter);
            var fields = convLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var criterion = $"test={fields[1]} tol={fields[2]} iter={fields[3]}";
            L($"puts \"STAGE_SOLVE={si}:{nameEsc} {criterion}\"");
            var active = spec.ActiveElements;
            var loadsFy = spec.LoadsFy;
            var loadsFx = spec.LoadsFx;
            var removed = prevActive.Except(active).OrderBy(x => x).ToList();
            var born = active.Except(prevActive).OrderBy(x => x).ToList();
            var stillUsed = new HashSet<int>();
            foreach (var etag in active)
                foreach (var n in cellMap[etag].Conn)
                    stillUsed.Add(n);
            // 弹簧 zeroLength 与激活构件的孪生仍引用土节点：并入存活集，
            // 否则 remove node 后引用悬空，重建分析时 FATAL FE_Element（GEN 节点不在单元里，无此风险）。
            foreach (var (n, _, _) in spec.Springs)
                stillUsed.Add(n);
            if (input.Structs is { HasMembers: true } stagePlan)
            {
                foreach (var rec in stagePlan.Members)
                {
                    if (!spec.ActiveStructs.Contains(rec.Id)) continue;
                    foreach (var n in rec.Nodes)
                    {
                        if (n >= TclStructElems.StructNodeBase && n < TclStructElems.GenNodeBase)
                        {
                            var soil = n - TclStructElems.StructNodeBase;
                            if (input.Contact != null && input.Contact.IsContactSoil(soil))
                                continue;
                            if (stagePlan.Twins.ContainsKey(soil))
                                stillUsed.Add(soil);
                        }
                        else if (n < TclStructElems.StructNodeBase)
                        {
                            stillUsed.Add(n);
                        }
                    }
                }
            }
            var droppedNodes = new HashSet<int>();
            // 第 0 步仍按初应力捆绑；之后建接触直接按用户 μ。
            var tieInitial = si == 0 && contactInitial0;
            contactLife?.Retire(sb, stillUsed, spec.ActiveStructs, tieInitial);
            var contactTouched = contactLife?.LastRetireChanged == true;

            if (removed.Count > 0 || (born.Count > 0 && prevActive.Count > 0))
                TclStageRamp.EmitClear(sb);

            if (removed.Count > 0)
            {
                // 自重仍写在单元体力上，remove 时重量与刚度一并消失。
                // 在拆除之前记下 eleForce，后面用反向节点力把卸载残差从 1 坡到 0。
                TclStageRamp.EmitCapture(sb, removed, 1.0, $"CAPTURE_EXC={si}");
                // 钝化：单元退出计算；孤立节点先重写荷载模式再删除（否则 analyze 会访问已释放节点）。
                TclElementLife.Deactivate(
                    sb,
                    removed,
                    etag => cellMap.TryGetValue(etag, out var c) ? c.Conn : null,
                    stillUsed,
                    orphans =>
                    {
                        droppedNodes = orphans.ToHashSet();
                        droppedAll.UnionWith(droppedNodes);
                        // 摘掉全部荷载模式并删除孤立节点。不在回调里重建 Constant 或归零时间。
                        foreach (var ptag in patternTags)
                            L($"catch {{remove loadPattern {ptag}}}");
                        patternTags.Clear();
                        foreach (var n in orphans)
                        {
                            bc.DetachNode(sb, n);
                            nodesCreated.Remove(n);
                            L($"catch {{remove sp {n} 1}}");
                            L($"catch {{remove sp {n} 2}}");
                            L($"catch {{remove node {n}}}");
                        }
                    });
                foreach (var etag in removed) created.Remove(etag);
            }

            // 激活：单元按本阶段体力写出（体重写在单元行，无需另加节点力）。
            TclElementLife.Activate(active, etag =>
            {
                if (!cellMap.ContainsKey(etag)) return false;
                var (conn, rid) = cellMap[etag];
                foreach (var n in conn)
                    EnsureNode(n, spec);
                // 阶段 0 用带 K0 初应力的材料。之后再次激活（回填）用基础材料，不把旧初应力重新播种。
                var mid = si == 0 ? eleMid[etag] : (int)input.RegionMaterialId[rid];
                if (created.Contains(etag)) return false;
                (double Bx, double By)? body =
                    spec.Body.TryGetValue(etag, out var b) ? b : null;
                EmitQuad(sb, etag, conn, input.Thickness, mid, inv, body);
                created.Add(etag);
                return true;
            });

            if (born.Count > 0 && prevActive.Count > 0)
            {
                var known = new HashSet<int>();
                foreach (var etag in prevActive.Except(removed))
                {
                    if (!cellMap.TryGetValue(etag, out var cell)) continue;
                    foreach (var n in cell.Conn)
                        known.Add(n);
                }
                TclElementLife.AppendStrainFreeCall(
                    sb, born, etag => cellMap.TryGetValue(etag, out var c) ? c.Conn : null, known);
                // 新生单元已带全部体力。捕获其 eleForce（因子 −1），坡道在 λ=0 抵消自重并逐渐施加。
                TclStageRamp.EmitCapture(sb, born, -1.0, $"CAPTURE_BORN={si}");
            }

            var structChanged = false;

            // simple bonded structs（对齐 TclStagedWriter）
            if (input.Structs is { HasMembers: true } plan)
            {
                var structOn = spec.ActiveStructs;
                var goneS = prevStruct.Except(structOn).OrderBy(x => x).ToList();
                var bornS = structOn.Except(prevStruct).OrderBy(x => x).ToList();
                structChanged = goneS.Count != 0 || bornS.Count != 0;
                if (goneS.Count > 0)
                {
                    if (si > 0 && patternTags.Count > 0)
                    {
                        foreach (var ptag in patternTags)
                            L($"catch {{remove loadPattern {ptag}}}");
                        patternTags.Clear();
                    }
                    TclStructElems.EmitDeactivate(sb, plan, goneS, spec.ActiveStructs);
                }
                if (bornS.Count > 0)
                {
                    var sub = FilterPlan(plan, bornS.ToHashSet());
                    if (sub.HasMembers)
                    {
                        TclStageRamp.ApplyStagePreload(sub, spec.Preload, input.Thickness);
                        // 上一阶段开挖删掉的土节点（构件端点）必须先补建，再写 truss/构件。
                        EnsureStructEndNodes(sub, spec);
                        foreach (var rec in sub.Members)
                            foreach (var mn in rec.Nodes)
                                droppedAll.Remove(mn);
                        var mark = sb.Length;
                        structMatTag = TclStructElems.Emit(sb, sub, input.Points, emitEqualDof: true, matTag0: structMatTag);
                        // model basic 清空 TimeSeries。阶段 0 的 pattern Plain … 1 依赖 tag 1，必须在重建后再声明一次。
                        if (sb.ToString(mark, sb.Length - mark).Contains("model basic", StringComparison.Ordinal))
                            L(k0Ic ? "timeSeries Constant 1" : "timeSeries Linear 1");
                    }
                }
                prevStruct = new HashSet<long>(structOn);
            }

            // 梁单元已经 remove element。这里再删悬空中介点和孪生，Engage 才能在再次出生时重建并 setNodeDisp。
            // 若旧 loadPattern 仍引用被删孪生节点（如集中力矩），须先拆旧 pattern 再 remove node。
            var dropSb = new StringBuilder();
            var droppedContact = new List<int>();
            contactLife?.DropUnusedNodes(
                dropSb,
                ContactLife.ActiveMemberNodes(input.Structs, spec.ActiveStructs),
                n =>
                {
                    nodesCreated.Remove(n);
                    droppedAll.Add(n);
                    droppedContact.Add(n);
                });
            if (droppedContact.Count > 0)
            {
                if (si > 0 && droppedNodes.Count == 0 && patternTags.Count > 0)
                {
                    foreach (var ptag in patternTags)
                        L($"catch {{remove loadPattern {ptag}}}");
                    patternTags.Clear();
                }
                droppedNodes.UnionWith(droppedContact);
                sb.Append(dropSb);
            }
            contactLife?.Engage(sb, stillUsed, spec.ActiveStructs, tieInitial, spec.Fix);
            if (contactLife?.LastEngageChanged == true)
                contactTouched = true;

            foreach (var (n, _, _) in spec.Springs)
                EnsureNode(n, spec);
            foreach (var (n, _) in spec.Disps.Keys)
                EnsureNode(n, spec);
            var supportsChanged = bc.Sync(sb, spec.Fix, spec.Springs, input.Points, nodesCreated);
            var gravityRef = input.Geostatic?.Effective == TclGeostatic.Kind.Gravity;
            if (spec.ResetDisp)
            {
                hasReset = true;
                TclStageBoundary.EmitResetBaseline(sb, subtractGeo: gravityRef && si > 0);
            }

            if (si == 0)
            {
                if (nilStep)
                {
                    // 斜坡 K0：初应力由材料自带，外力（不含自重——自重已在单元体力里）从 0 坡道到本阶段值。
                    pat++;
                    patternTags.Add(pat);
                    L($"pattern Plain {pat} 1 {{");
                    if (spec.Disps.Count > 0)
                        TclConstraints.EmitImposedDisp(sb, TclStageRamp.LiveDisps(spec.Disps, droppedAll));
                    L("}");
                    L("catch {remove timeSeries 2}");
                    L("timeSeries Linear 2");
                    pat++;
                    patternTags.Add(pat);
                    L($"pattern Plain {pat} 2 {{");
                    TclNodalLoads.AppendNodalLoadLines(sb, loadsFx, loadsFy, spec.LoadsMz, inv);
                    L("}");
                    L("puts {K0_NIL_STEP slope}");
                    L("flush stdout");
                    L("wipeAnalysis");
                    EmitAnalysisBlock(sb, spec.NSteps, false, mixedNdf, convLine, criterion, contactUmf);
                }
                else
                {
                    pat++;
                    patternTags.Add(pat);
                    L($"pattern Plain {pat} 1 {{");
                    TclNodalLoads.AppendNodalLoadLines(sb, loadsFx, loadsFy, spec.LoadsMz, inv);
                    if (spec.Disps.Count > 0)
                        TclConstraints.EmitImposedDisp(sb, TclStageRamp.LiveDisps(spec.Disps, droppedAll));
                    L("}");
                    L("wipeAnalysis");
                    EmitAnalysisBlock(sb, spec.NSteps, k0Ic, mixedNdf, convLine, criterion, contactUmf);
                }
                prevImposedDisp.Clear();
                foreach (var kv in TclStageRamp.LiveDisps(spec.Disps, droppedAll))
                    prevImposedDisp[kv.Key] = kv.Value;
            }
            else
            {
                // 有孤儿时回调只拆了荷载模式和节点，外层再 setTime 并写 Constant+Path，此时不能 loadConst。
                // 无孤儿时 loadConst 冻结上一阶段已 analyze 的 pattern，并把时间归零。
                if (droppedNodes.Count == 0)
                    L("loadConst -time 0.0");
                L("catch {remove timeSeries 2}");
                L("timeSeries Linear 2");

                var deltaFy = new Dictionary<int, double>();
                var deltaFx = new Dictionary<int, double>();
                var deltaMz = new Dictionary<int, double>();
                var loadsMz = spec.LoadsMz;
                foreach (var n in loadsFy.Keys.Union(loadsFx.Keys).Union(loadsMz.Keys)
                             .Union(prevLoadsFy.Keys).Union(prevLoadsFx.Keys).Union(prevLoadsMz.Keys))
                {
                    // 已删节点不再进入增量：对齐弹性 TclStagedWriter，避免对不存在节点写 load。
                    if (droppedAll.Contains(n)) continue;
                    var dfy = loadsFy.GetValueOrDefault(n) - prevLoadsFy.GetValueOrDefault(n);
                    var dfx = loadsFx.GetValueOrDefault(n) - prevLoadsFx.GetValueOrDefault(n);
                    var dmz = loadsMz.GetValueOrDefault(n) - prevLoadsMz.GetValueOrDefault(n);
                    if (Math.Abs(dfy) > 0 || Math.Abs(dfx) > 0 || Math.Abs(dmz) > 0)
                    {
                        deltaFy[n] = dfy;
                        deltaFx[n] = dfx;
                        if (Math.Abs(dmz) > 0) deltaMz[n] = dmz;
                    }
                }
                // ExtLoads 已由 MergeExtIntoTotal 加进 Loads，节点力增量即外载增量。
                // 二者同源，hasExtDelta 不会单独改变是否 analyze，故不再另算 extDelta。
                var hasDelta = deltaFy.Count > 0 || deltaFx.Count > 0 || deltaMz.Count > 0;
                var meshChanged = !active.SetEquals(prevActive);

                if (removed.Count > 0)
                {
                    // 自重写在单元体力上：remove element 时重量与刚度一并消失。
                    // 无孤儿时基线未重建，外载增量仍走下面的 Linear series。
                    L("puts {EXC_DEACTIVATE}");
                    L("flush stdout");
                }

                // 无孤儿：外载增量写到 Linear series（已修主路径，保持不变）。
                if (droppedNodes.Count == 0 && hasDelta)
                {
                    pat++;
                    patternTags.Add(pat);
                    L($"pattern Plain {pat} 2 {{");
                    TclNodalLoads.AppendNodalLoadLines(sb, deltaFx, deltaFy, deltaMz, inv);
                    L("}");
                }

                // 无孤儿时 loadConst 不 remove loadPattern，阶段0 的 sp 会一直挂着。
                // 对齐弹性语义：按阶段拆掉旧 sp，再按 LiveDisps(spec.Disps) 写入 Constant pattern。
                // 有孤儿时回调已 remove loadPattern，这里补 Constant(上一阶段) + Path(增量)，不写当前总外载。
                var imposedDispTouched = false;
                if (droppedNodes.Count == 0)
                {
                    foreach (var (n, d) in prevImposedDisp.Keys.OrderBy(k => k.Node).ThenBy(k => k.Dof))
                    {
                        if (droppedAll.Contains(n)) continue;
                        L($"catch {{remove sp {n} {d}}}");
                        imposedDispTouched = true;
                    }
                    prevImposedDisp.Clear();
                    var liveDisps = TclStageRamp.LiveDisps(spec.Disps, droppedAll);
                    if (liveDisps.Count > 0)
                    {
                        pat++;
                        patternTags.Add(pat);
                        var dispSeries = 350 + si;
                        L($"timeSeries Constant {dispSeries}");
                        L($"pattern Plain {pat} {dispSeries} {{");
                        TclConstraints.EmitImposedDisp(sb, liveDisps);
                        L("}");
                        foreach (var kv in liveDisps)
                            prevImposedDisp[kv.Key] = kv.Value;
                        imposedDispTouched = true;
                    }
                }
                else
                {
                    Dictionary<int, double> LiveLoads(Dictionary<int, double> src)
                    {
                        var d = new Dictionary<int, double>();
                        foreach (var kv in src)
                            if (!droppedAll.Contains(kv.Key)) d[kv.Key] = kv.Value;
                        return d;
                    }
                    L("setTime 0.0");
                    pat++;
                    patternTags.Add(pat);
                    var baseSeries = 2200 + si;
                    L($"timeSeries Constant {baseSeries}");
                    L($"pattern Plain {pat} {baseSeries} {{");
                    TclNodalLoads.AppendNodalLoadLines(sb, LiveLoads(prevLoadsFx), LiveLoads(prevLoadsFy), LiveLoads(prevLoadsMz), inv);
                    var orphanDisps = TclStageRamp.LiveDisps(spec.Disps, droppedAll);
                    if (orphanDisps.Count > 0)
                        TclConstraints.EmitImposedDisp(sb, orphanDisps);
                    L("}");
                    pat++;
                    patternTags.Add(pat);
                    L($"timeSeries Path {2300 + si} -time 0.0 1.0 1.0e12 -values 0.0 1.0 1.0");
                    L($"pattern Plain {pat} {2300 + si} {{");
                    TclNodalLoads.AppendNodalLoadLines(sb, deltaFx, deltaFy, deltaMz, inv);
                    L("puts {[staged] ext load delta applied}");
                    L("}");
                    prevImposedDisp.Clear();
                    foreach (var kv in orphanDisps)
                        prevImposedDisp[kv.Key] = kv.Value;
                    imposedDispTouched = true;
                }

                // 拆撑和约束变化也要重新平衡，即使外载与土单元均未改变。
                if (hasDelta || meshChanged || imposedDispTouched || structChanged || supportsChanged || contactTouched)
                {
                    if (meshChanged)
                        TclStageRamp.EmitCancelRamp(sb, 9100 + si, 9100 + si);
                    EmitAnalysisBlock(sb, spec.NSteps, false, mixedNdf, convLine, criterion, contactUmf);
                    if (meshChanged)
                        TclStageRamp.EmitDropRamp(sb, 9100 + si, 9100 + si);
                }
            }

            var od = DispOutName(si).Replace("\\", "/");
            L(string.Create(inv, $"puts \"STAGE_BEGIN={si}:{nameEsc}\""));
            if (spec.Seepage)
                L(string.Create(inv, $"puts \"STAGE_SEEPAGE={si}\""));
            if (spec.Srm)
                L(string.Create(inv, $"puts \"STAGE_SRM={si}\""));
            var gravityBaseline = gravityRef;
            if (si == 0 && k0Ic && input.K0Field.Count > 0 && !nilStep)
            {
                // 材料行仍写压为正。结果文件与后续 eleResponse 同为拉为正。
                var prescribed = input.K0Field.ToDictionary(
                    kv => kv.Key,
                    kv =>
                    {
                        var tp = TclGeostatic.TensionPositive(kv.Value);
                        return (tp.Sxx, tp.Syy, tp.Sxy);
                    });
                TclGeostatic.EmitClearDisp(sb, od, StressOutName(si).Replace("\\", "/"), prescribed);
            }
            else
            {
                L($"set fp [open \"{od}\" w]");
                L("foreach n [getNodeTags] {");
                if (gravityBaseline && si > 0)
                {
                    L("  set _ux [expr {[info exists _geoUx($n)] ? [nodeDisp $n 1] - $_geoUx($n) : [nodeDisp $n 1]}]");
                    L("  set _uy [expr {[info exists _geoUy($n)] ? [nodeDisp $n 2] - $_geoUy($n) : [nodeDisp $n 2]}]");
                }
                else
                {
                    L("  set _ux [nodeDisp $n 1]");
                    L("  set _uy [nodeDisp $n 2]");
                }
                if (hasReset)
                    TclStageBoundary.EmitResetSubtract(sb);
                L("  puts $fp \"$n $_ux $_uy\"");
                L("}");
                L("close $fp");
                L("puts DISP_FILE_OK");
                TclResultDump.EmitAveragedStress(sb, StressOutName(si));
            }
            ContactLife.EmitDump(sb, $"contact_{si}.out", input.Contact);
            TclResultDump.EmitLocalForces(sb, ForceOutName(si));
            TclResultDump.EmitPlastic(sb, PlasticOutName(si));
            L(string.Create(inv, $"puts \"STAGE_END={si}\""));

            if (si == 0 && gravityBaseline)
            {
                L("foreach n [getNodeTags] { set _geoUx($n) [nodeDisp $n 1]; set _geoUy($n) [nodeDisp $n 2] }");
                L("puts {GRAVITY_DISP_BASELINE}");
            }
            prevActive = new HashSet<int>(active);
            prevLoadsFy = new Dictionary<int, double>(loadsFy);
            prevLoadsFx = new Dictionary<int, double>(loadsFx);
            prevLoadsMz = new Dictionary<int, double>(spec.LoadsMz);
        }

        TclReactions.Emit(sb, input.Stages[^1].Springs);
        L("puts STAGED_OK");
        L("exit 0");

        File.WriteAllText(tclPath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return tclPath;
    }

    /// <summary>写出一个土体单元；<paramref name="body"/> 非空时把自重写成单元体力。</summary>
    private static void EmitQuad(
        StringBuilder sb, int etag, IReadOnlyList<int> conn, double thickness, int mid, CultureInfo inv,
        (double Bx, double By)? body = null)
        => TclMesh.EmitSolidElement(sb, etag, conn, thickness, mid, TclMesh.QuadKind.Quad, inv,
            body?.Bx ?? 0.0, body?.By ?? 0.0);

    private static void EmitHsMaterial(
        StringBuilder sb, int mid, HsMat mat,
        (double Sxx, double Syy, double S33, double Sxy)? init,
        CultureInfo inv)
    {
        var args = string.Join(" ", mat.Props16.Select(x => x.ToString("G17", inv)));
        var rho = mat.Rho.ToString("G8", inv);
        if (init is { } s && (Math.Abs(s.Sxx) > 0 || Math.Abs(s.Syy) > 0 || Math.Abs(s.S33) > 0 || Math.Abs(s.Sxy) > 0))
        {
            sb.AppendLine(
                $"nDMaterial HardeningSoil {mid} {args} {rho} " +
                $"{s.Sxx.ToString("G8", inv)} {s.Syy.ToString("G8", inv)} " +
                $"{s.S33.ToString("G8", inv)} {s.Sxy.ToString("G8", inv)}");
        }
        else
            sb.AppendLine($"nDMaterial HardeningSoil {mid} {args} {rho}");
    }

    /// <summary>每个分析块只调用一次 Newton 分析，失败时保留原始返回码并立即退出。</summary>
    private static void EmitAnalysisBlock(StringBuilder sb, int nsteps, bool k0Ic, bool mixedNdf,
        string convLine, string criterion, bool asymmetricContact)
    {
        void L(string s) => sb.AppendLine(s);
        var n = k0Ic ? 1 : Math.Max(nsteps, 1);
        if (!k0Ic) L("wipeAnalysis");
        L(asymmetricContact || !mixedNdf ? "system UmfPack" : TclMixedDof.MixedSystemLine);
        L(mixedNdf ? TclMixedDof.MixedNumbererLine : "numberer RCM");
        L(mixedNdf ? TclMixedDof.PenaltyLine : TclMixedDof.TransformationLine);
        L(n == 1 ? "integrator LoadControl 1.0" : $"integrator LoadControl [expr {{1.0 / {n}}}]");
        L(convLine);
        L("algorithm Newton");
        L("analysis Static");
        L($"set ok [analyze {n}]");
        L($"if {{$ok != 0}} {{ puts \"ANALYZE_FAIL {criterion} rc=$ok\" }}");
        TclConvergence.EmitStopUnlessConverged(sb);
        if (k0Ic)
        {
            L("puts {K0_AFTER_NEWTON}");
            L("loadConst -time 0.0");
            L("puts {K0_EQUILIBRATED_LOADCONST}");
            L("flush stdout");
        }
    }

    private static TclStructElems.Plan FilterPlan(TclStructElems.Plan full, HashSet<long> memberIds)
    {
        var sub = new TclStructElems.Plan();
        var wantTags = new HashSet<int>();
        var wantNodes = new HashSet<int>();
        foreach (var m in full.Members.Where(m => memberIds.Contains(m.Id)))
        {
            sub.Members.Add(m);
            foreach (var tag in m.ElementTags) wantTags.Add(tag);
            foreach (var n in m.Nodes) wantNodes.Add(n);
        }
        foreach (var b in full.Beams.Where(b => wantTags.Contains(b.Tag)))
        {
            sub.Beams.Add(b);
            wantNodes.Add(b.I); wantNodes.Add(b.J);
        }
        foreach (var tr in full.Trusses.Where(tr => wantTags.Contains(tr.Tag)))
        {
            sub.Trusses.Add(tr);
            wantNodes.Add(tr.I); wantNodes.Add(tr.J);
        }
        foreach (var (soil, tw) in full.Twins)
        {
            // 孪生只在本阶段单元端点真正用到该孪生号时才纳入（与 TclStagedWriter.FilterPlan 同语义）。
            if (wantNodes.Contains(tw))
            {
                sub.Twins[soil] = tw;
                if (full.PyK.TryGetValue(soil, out var kn))
                    sub.PyK[soil] = kn;
                if (full.ContactSoils.Contains(soil))
                    sub.ContactSoils.Add(soil);
            }
        }
        foreach (var (gn, g) in full.Gen)
        {
            if (wantNodes.Contains(gn))
                sub.Gen[gn] = g;
        }
        foreach (var n in full.Pins)
        {
            if (n < TclStructElems.StructNodeBase && sub.Twins.ContainsKey(n))
                sub.Pins.Add(n);
            else if (n >= TclStructElems.GenNodeBase && sub.Gen.ContainsKey(n))
                sub.Pins.Add(n);
            else if (wantNodes.Contains(n))
                sub.Pins.Add(n);
        }
        foreach (var n in full.RotFix)
        {
            if (sub.Twins.ContainsValue(n) || sub.Gen.ContainsKey(n) || wantNodes.Contains(n))
                sub.RotFix.Add(n);
        }
        foreach (var (pid, bn) in full.PtBeam)
        {
            if (wantNodes.Contains(bn))
                sub.PtBeam[pid] = bn;
        }
        return sub;
    }

    /// <summary>将 ExtLoads 累加进 Loads（总荷载 = 外载；自重已在单元体力里）。</summary>
    private static void MergeExtIntoTotal(StageSpec spec)
    {
        foreach (var (n, v) in spec.ExtLoadsFx)
            spec.LoadsFx[n] = spec.LoadsFx.GetValueOrDefault(n) + v;
        foreach (var (n, v) in spec.ExtLoadsFy)
            spec.LoadsFy[n] = spec.LoadsFy.GetValueOrDefault(n) + v;
        foreach (var (n, v) in spec.ExtLoadsMz)
            spec.LoadsMz[n] = spec.LoadsMz.GetValueOrDefault(n) + v;
    }

    /// <summary>
    /// 自重改为单元体力（对齐 OpenSees 官方开挖算例 <c>element quad ... 0.0 0.0 b1 b2</c>）。
    /// 体力写在单元自身抗力里，单元 <c>remove</c> 时重量与刚度同时精确消失，
    /// 被挖土体的自重成为剩余体系的不平衡力；写出器再按 eleForce 把该残差从 1 坡到 0。
    /// </summary>
    /// <param name="input">模型（提供节点、单元、材料重度、区域）。</param>
    /// <param name="spec">本阶段规格，写出 <see cref="StageSpec.Body"/>。</param>
    /// <param name="loads">工程荷载表（取 gravity / body 类型的分量）。</param>
    /// <param name="g">重力加速度。</param>
    private static void ApplyBodyForce(Input input, StageSpec spec, IEnumerable<LoadModel>? loads, double g)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(spec);

        var gravity = new List<(LoadModel Load, HashSet<long>? Regions)>();
        foreach (var ld in loads ?? Array.Empty<LoadModel>())
        {
            if (string.Equals(ld.Type, "gravity", StringComparison.OrdinalIgnoreCase)
                || (spec.ActiveLoads.Contains(ld.Id) && string.Equals(ld.Type, "body", StringComparison.OrdinalIgnoreCase)))
                gravity.Add((ld, TclNodalLoads.TargetRegions(ld)));
        }
        if (gravity.Count == 0) return;

        var wetActive = spec.SeepHeads is { Count: > 0 } || spec.Seepage || spec.WaterReg.Values.Any(w => !w.IsDry);
        var activeList = input.Cells
            .Where(c => spec.ActiveElements.Contains(c.Tag))
            .OrderBy(c => c.Tag)
            .ToList();

        foreach (var (etag, conn, rid) in input.Cells)
        {
            if (!spec.ActiveElements.Contains(etag)) continue;
            if (!input.RegionMaterialId.TryGetValue(rid, out var mid)) continue;
            if (!input.Materials.TryGetValue(mid, out var mat)) continue;

            var rho = mat.Density;
            double bx = 0, by = 0;
            foreach (var (ld, regions) in gravity)
            {
                if (regions != null && !regions.Contains(rid)) continue;
                if (string.Equals(ld.Type, "gravity", StringComparison.OrdinalIgnoreCase))
                {
                    bx += rho * (ld.Gx ?? 0.0);
                    by += rho * (ld.Gy ?? -g);
                }
                else
                {
                    bx += rho * g * (ld.Kh ?? 0.0);
                    by += -rho * g * (ld.Kv ?? 0.0);
                }
            }

            if (wetActive)
            {
                by += StagedSeepageCoupling.BuoyancyBodyAdjust(
                    input.Points, conn, rid, spec.SeepHeads, spec.WaterReg, activeList, g);
            }

            if (bx == 0.0 && by == 0.0) continue;
            spec.Body[etag] = (bx, by);
        }
    }
}
