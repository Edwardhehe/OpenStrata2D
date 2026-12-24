using System.Globalization;
using System.IO;
using System.Text;
using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 施工阶段 Tcl 组装骨架（对齐 Scripts/tcl_mech/staged.py 最小集）。
/// 弹性或 MC/DP 土体、多阶段、网格组/区域激活与钝化（remove element）、
/// 开挖后删除不再连接任何单元的节点；简单 bonded 结构与锚杆（可含预应力 InitStress；TclStructElems）；
/// 稳态/瞬态渗流半耦合（对齐胖脚本 steady）；阶段末 SRM 标记（试算由 StagedCsharpSolve 编排）。
/// 开挖靠单元体力：自重写在单元行 <c>b1 b2</c> 上（对齐 OpenSees 官方 excavation 算例），
/// 单元 <c>remove</c> 时重量与刚度同时精确消失，被挖部分的自重自动成为剩余体系的不平衡力，
/// 因此不需要节点力补偿，也不需要释放力坡道。
/// 激活组 JSON 约定同 AnalysisCase：null=全部，"[]"=空。
/// </summary>
public sealed class TclStagedWriter
{
    public const string ScriptFileName = "staged.tcl";

    /// <summary>单阶段位移文件名（与 StagedCsharpSolve 读入一致）。</summary>
    public static string DispOutName(int stageIndex) =>
        string.Create(CultureInfo.InvariantCulture, $"stage_{stageIndex}_disp.out");

    /// <summary>单阶段土体应力（积分点平均 sxx syy sxy）。</summary>
    public static string StressOutName(int stageIndex) =>
        string.Create(CultureInfo.InvariantCulture, $"stage_{stageIndex}_stress.out");

    /// <summary>单阶段结构局部内力（localForce）。</summary>
    public static string ForceOutName(int stageIndex) =>
        string.Create(CultureInfo.InvariantCulture, $"stage_{stageIndex}_force.out");

    /// <summary>单阶段 DP 积分点状态（etag g sxx syy sxy I1 ns）。</summary>
    public static string PlasticOutName(int stageIndex) =>
        string.Create(CultureInfo.InvariantCulture, $"stage_{stageIndex}_plastic.out");

    /// <summary>单阶段累计激活规格（由 StageService.States 映射）。</summary>
    public sealed class StageSpec
    {
        public long StageId { get; init; }
        public string Name { get; init; } = "";
        public int Seq { get; init; }
        public int NSteps { get; set; } = 1;
        /// <summary>本阶段激活的土体单元 tag。</summary>
        public HashSet<int> ActiveElements { get; } = new();
        /// <summary>本阶段激活的结构构件 Id。</summary>
        public HashSet<long> ActiveStructs { get; } = new();
        /// <summary>本阶段激活的非自重荷载 Id。</summary>
        public HashSet<long> ActiveLoads { get; } = new();
        /// <summary>本阶段激活构件的预加力覆盖（N/m，拉为正）。</summary>
        public Dictionary<long, double> Preload { get; } = new();
        /// <summary>本阶段仍激活的边界约束 Id。fix / 弹簧 / 强制位移按此集合写出，包围盒不参与钝化。</summary>
        public HashSet<long> ActiveConstraints { get; } = new();
        /// <summary>本阶段生效的节点固定（包围盒 ∪ 激活约束）。</summary>
        public Dictionary<int, (int FixUx, int FixUy)> Fix { get; } = new();
        /// <summary>本阶段生效的地面弹簧。</summary>
        public List<(int Node, double Kx, double Ky)> Springs { get; } = new();
        /// <summary>本阶段生效的强制位移。</summary>
        public Dictionary<(int Node, int Dof), double> Disps { get; } = new();
        /// <summary>本阶段开始时把位移参考清零（结果文件减去该时刻位移，应力保留）。</summary>
        public bool ResetDisp { get; set; }
        public Dictionary<int, double> LoadsFx { get; } = new();
        public Dictionary<int, double> LoadsFy { get; } = new();
        /// <summary>集中力矩 Mz（梁 ndf=3）。</summary>
        public Dictionary<int, double> LoadsMz { get; } = new();
        /// <summary>
        /// 单元体力（单位体积力，kN/m³）：单元 tag → (b1, b2)。自重写在此处而非节点力，
        /// 单元 <c>remove</c> 时重量与刚度一并消失，开挖无需释放力坡道。
        /// </summary>
        public Dictionary<int, (double Bx, double By)> Body { get; } = new();
        /// <summary>重力加速度（Build 时记录，供体力计算与自检）。</summary>
        public double Gravity { get; set; } = 9.81;
        /// <summary>本阶段为稳态渗流耦合（半耦合载荷）。</summary>
        public bool Seepage { get; set; }
        /// <summary>本阶段结束后做强度折减 SRM。</summary>
        public bool Srm { get; set; }
        /// <summary>阶段累计区域水位（浮重度/孔压跳跃）。</summary>
        public Dictionary<long, RegionWater> WaterReg { get; } = new();
        /// <summary>可选：本阶段渗流总水头（节点→h）；空则静水退化。</summary>
        public Dictionary<int, double>? SeepHeads { get; set; }
    }

    public sealed class MatRec
    {
        public bool IsDp { get; init; }
        public bool IsHs { get; init; }
        /// <summary>界面 MohrCoulomb → 自制 MohrCoulomb.dll。</summary>
        public bool UseTrueMc { get; init; }
        public double[] HsProps16 { get; init; } = Array.Empty<double>();
        public double E { get; init; }
        public double Nu { get; init; }
        public double Density { get; init; }
        public double K { get; init; }
        public double G { get; init; }
        public double SigY { get; init; }
        public double Rho { get; init; }
        public double RhoBar { get; init; }
        public double Kinf { get; init; }
        public double Ko { get; init; }
        public double Delta1 { get; init; }
        public double Delta2 { get; init; }
        public double H { get; init; }
        public double Theta { get; init; }
        public double C { get; init; }
        public double PhiDeg { get; init; }
        public double PsiDeg { get; init; }
        /// <summary>材料表手填 K0；空则 Jaky 或 ν/(1−ν)。</summary>
        public double? K0User { get; init; }
    }

    public sealed class Input
    {
        public Dictionary<int, (double X, double Y)> Points { get; } = new();
        public List<(int Tag, IReadOnlyList<int> Conn, long RegionId)> Cells { get; } = new();
        public Dictionary<long, MatRec> Materials { get; } = new();
        public Dictionary<long, long> RegionMaterialId { get; } = new();
        public Dictionary<int, (int FixUx, int FixUy)> Fix { get; } = new();
        /// <summary>全部约束的弹簧（兼容读取）。写出时按各阶段 <see cref="StageSpec.Springs"/>。</summary>
        public List<(int Node, double Kx, double Ky)> Springs { get; } = new();
        /// <summary>强制位移，施工阶段按初始 sp 施加。</summary>
        public Dictionary<(int Node, int Dof), double> Disps { get; } = new();
        public List<StageSpec> Stages { get; } = new();
        public double Thickness { get; set; } = 1.0;
        /// <summary>与 fix 同向被跳过的弹簧说明，写出时 puts 到求解日志。</summary>
        public List<string> BoundaryWarnings { get; } = new();
        public TclStructElems.Plan? Structs { get; set; }
        /// <summary>零厚度接触。无接触或墙从未激活时为 null。</summary>
        public ContactModel? Contact { get; set; }
        /// <summary>当前分析工况的绝对收敛准则。</summary>
        public string ConvTest { get; set; } = TclConvergence.DefaultTest;
        public double ConvTol { get; set; } = TclConvergence.DefaultTol;
        public int ConvIter { get; set; } = TclConvergence.DefaultIter;
        /// <summary>工况准则偏离默认三元组时为真。混自由度仅在此为假时改用不平衡力准则。</summary>
        public bool ConvExplicit { get; set; }
        public bool HasDp => Materials.Values.Any(m => m.IsDp && !m.UseTrueMc);
        public bool HasMc => Materials.Values.Any(m => m.UseTrueMc);
        public bool HasHs => Materials.Values.Any(m => m.IsHs);
        public bool HasElastic => Materials.Values.Any(m => !m.IsDp && !m.IsHs);
        /// <summary>初始地应力：K0 或重力加载（材料或坡面不允许 K0 时回退）。</summary>
        public TclGeostatic.Choice? Geostatic { get; set; }
        /// <summary>K0 单元应力，压缩为正。</summary>
        public Dictionary<int, TclGeostatic.CellStress> K0Field { get; } = new();
    }

    /// <summary>
    /// 网格组激活集：null / 空白 JSON = 目录中全部；"[]" = 空集。
    /// 委托 AnalysisCaseService.Materialize，便于阶段与工况共用约定。
    /// </summary>
    public static HashSet<string> ResolveMeshGroups(string? json, IReadOnlyList<string> catalog) =>
        AnalysisCaseService.Materialize(json, catalog);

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
    /// 从工程 + mesh_* + StageService.States 组装多阶段 Input。
    /// 支持弹性与摩尔-库仑；硬化土可混入。材料库含 Drucker-Prager 时拒绝。可选 meshGroupsJson 过滤初始可见区域（null=全，"[]"=空）。
    /// </summary>
    public static Input BuildFromProject(
        ProjectData project,
        MeshTablesData mesh,
        string? meshGroupsJson = null,
        double g = double.NaN,
        IReadOnlyDictionary<int, IReadOnlyDictionary<int, double>>? stageSeepHeads = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        if (double.IsNaN(g)) g = TclMech.ReadGravity(project);
        RemovedDruckerPrager.ThrowIfPresent(project);
        SoilMaterialMix.ThrowIfMultipleNonlinear(project);
        TclMesh.RequireNonEmpty(mesh, "写施工阶段 Tcl。");
        var solveStages = StageSetService.ActiveStages(project).ToList();
        if (solveStages.Count == 0)
            throw new InvalidOperationException("工程无施工阶段，无法组装 staged Tcl。");

        // HS 混区：ToMat 分材料写 HardeningSoil；纯 HS staged 仍由 HsStagedCsharpSolve 承接
        // 瞬态渗流对齐胖脚本：IsCoupledSeepage 含 seepage_transient → 稳态半耦合

        var mats = project.Materials.ToDictionary(m => m.Id);
        var regions = project.Regions.ToDictionary(r => r.Id);
        var catalog = AnalysisCaseService.MeshNames(project);
        var allowedGroups = ResolveMeshGroups(meshGroupsJson, catalog);
        // null → Materialize 返回全部；"[]" → 空。空集时无区域进入网格过滤白名单。
        var regionAllowed = new HashSet<long>(
            project.Regions
                .Where(r => allowedGroups.Contains(AnalysisCaseService.MeshKey(r)))
                .Select(r => r.Id));

        var input = new Input();
        input.Thickness = TclMech.ReadThickness(project);
        (input.ConvTest, input.ConvTol, input.ConvIter) = TclConvergence.Read(project);
        input.ConvExplicit = TclConvergence.IsExplicit(project);
        ContactGuard.ThrowIfStagedBlocked(project, solveStages);
        var contactEver = new HashSet<long>();
        foreach (var stEarly in StageService.States(project, solveStages))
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
                continue; // 工况网格组过滤：不在激活组内的单元不进入模型
            if (region.MaterialId is not long mid || !mats.TryGetValue(mid, out var mat))
                throw new InvalidOperationException($"区域 R{rid} 未赋材料。");

            input.RegionMaterialId[rid] = mid;
            if (!input.Materials.ContainsKey(mid))
                input.Materials[mid] = ToMat(mat);

            input.Cells.Add((e.Id, TclMesh.Conn(e, input.Points), rid));
        }

        var boxFix = new Dictionary<int, (int FixUx, int FixUy)>();
        TclConstraints.ApplyBoxFixes(boxFix, input.Points, project.Boundaries);
        TclMech.ApplyBoundaries(
            input.Fix, input.Springs, input.Disps, project, mesh, input.Points, input.Thickness, input.BoundaryWarnings);

        var states = StageService.States(project, solveStages);
        var ordered = StageService.Ordered(solveStages).ToList();
        if (states.Count != ordered.Count)
            throw new InvalidOperationException("StageService.States 与阶段列表长度不一致。");

        if (project.StructMembers.Count > 0)
        {
            if (!TclStructElems.IsSimpleSupported(project))
                throw new InvalidOperationException(
                    "结构含不支持界面等，本步 staged Tcl 不支持；请走胖脚本。");
            input.Structs = TclStructElems.BuildFromProject(project, mesh);
            // no_rot 约束落在梁孪生上时锁孪生 rz（土体节点无转角自由度，仍由 Apply 跳过）。
            TclConstraints.ApplyNoRotToPlan(project, mesh, input.Points, input.Structs);
        }

        Dictionary<int, double>? carriedHeads = null;
        var stagedBody = new TclStageBody();
        for (var i = 0; i < ordered.Count; i++)
        {
            var stg = ordered[i];
            var st = states[i];
            // 摩尔-库仑默认 50 子步，避免开挖 LoadControl 1 在面/棱处牛顿振荡。
            var hasDp = input.HasDp;
            var hasMc = input.HasMc;
            var spec = new StageSpec
            {
                StageId = stg.Id,
                Name = string.IsNullOrWhiteSpace(stg.Name) ? $"stage{i}" : stg.Name,
                Seq = stg.Seq,
                NSteps = stg.Steps ?? ((hasMc || hasDp) ? 50 : 1),
                Seepage = StagedSeepageCoupling.IsCoupledSeepage(stg),
                Srm = StagedSrmCoupling.IsStageEndSrm(stg),
                ResetDisp = stg.ResetDisp
            };
            // active regions ∩ allowed（meshGroupsJson 过滤）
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

            // 自重：写在单元行的体力（b1 b2）上，与 OpenSees 官方开挖算例一致。
            // 体力属于单元自身抗力，单元 remove 时重量与刚度同时精确消失，因此开挖
            // 无需节点力补偿、也无需释放力坡道；激活单元天然带自重。
            ApplyBodyForce(input, spec, project.Loads, g);
            TclNodalLoads.ApplyEdgeHydroPoint(
                spec.LoadsFx, spec.LoadsFy, project, mesh, input.Points, input.Cells, input.Thickness,
                activeElementTags: spec.ActiveElements,
                onlyLoadIds: spec.ActiveLoads);
            if (input.Contact != null)
                ContactMesh.HalveBoundaryLoads(input.Contact, mesh, spec.LoadsFx, spec.LoadsFy);
            TclNodalLoads.ApplyPointMoments(
                spec.LoadsMz, project, mesh, input.Points, input.Structs,
                onlyLoadIds: spec.ActiveLoads,
                activeStructIds: spec.ActiveStructs);
            // 半耦合：浮力已折算进单元体力（见 TclStagedWriter.ApplyBodyForce），
            // 这里只处理水位差造成的界面孔压跳跃，避免与体力重复计入。
            if (spec.Seepage || spec.WaterReg.Values.Any(w => !w.IsDry))
            {
                StagedSeepageCoupling.ApplyWaterJumps(
                    input.Points, input.Cells, spec.ActiveElements,
                    spec.LoadsFx, spec.LoadsFy, spec.WaterReg, input.Thickness);
            }
            stagedBody.AddCorrections(input.Cells, input.Points, input.Thickness, spec.ActiveElements,
                spec.Body, spec.LoadsFx, spec.LoadsFy);
            input.Stages.Add(spec);
        }

        var stage0Cells = Stage0Cells(input);
        var supportK0 = input.Materials.Count > 0
            && input.Materials.Values.All(m => m.UseTrueMc || m.IsHs);
        input.Geostatic = TclGeostatic.Resolve(
            project.InitMethod, supportK0, TclGeostatic.SurfaceIsLevel(PointsOf(stage0Cells, input.Points)));
        ContactLife.NoteUserFrictionInInitial(
            input.Contact,
            input.Stages.Count > 0 && TclGeostatic.IsContactInitialStep(input.Geostatic.Effective),
            input.Stages.Count > 0 ? input.Stages[0].ActiveStructs : null);
        if (input.Geostatic.Effective == TclGeostatic.Kind.K0)
        {
            var field = TclGeostatic.StressByElement(stage0Cells, input.Points, (rid, x) =>
            {
                var m = input.Materials[input.RegionMaterialId[rid]];
                double? water = null;
                if (input.Stages.Count > 0 && input.Stages[0].WaterReg.TryGetValue(rid, out var rw) && !rw.IsDry)
                    water = rw.HeadAt(x);
                else if (regions.TryGetValue(rid, out var reg))
                    water = reg.WaterTableY;
                var k0 = m.IsHs && m.K0User is null && m.HsProps16.Length > 9
                    ? m.HsProps16[9]
                    : TclGeostatic.ResolveK0(m.K0User, m.PhiDeg > 0 ? m.PhiDeg : null, m.Nu);
                return (m.Density, k0, m.C, m.PhiDeg, water);
            }, g);
            foreach (var kv in field)
                input.K0Field[kv.Key] = kv.Value;
        }

        return input;
    }

    public string Write(Input input, string tclPath)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (input.Stages.Count == 0)
            throw new InvalidOperationException("Input 无阶段。");
        // 允许 Cells 为空（meshGroupsJson="[]"）；阶段循环仍写出标记

        var dir = Path.GetDirectoryName(Path.GetFullPath(tclPath))!;
        Directory.CreateDirectory(dir);
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.AppendLine("wipe");
        sb.AppendLine("model basic -ndm 2 -ndf 2");
        TclConstraints.EmitWarnings(sb, input.BoundaryWarnings);
        ContactLife.EmitWarnings(sb, input.Contact);
        var geo = input.Geostatic?.Effective ?? TclGeostatic.Kind.Gravity;
        var contactInitial0 = TclGeostatic.IsContactInitialStep(geo);
        var contactLife = ContactLife.Create(input.Contact);
        var contactStages = input.Stages.Select(s =>
            (InitialStress: false, Structs: s.ActiveStructs)).ToList();
        if (contactStages.Count > 0)
            contactStages[0] = (contactInitial0, input.Stages[0].ActiveStructs);
        var contactUmf = input.Contact?.NeedsUmfPack(contactStages) == true;
        var nilStep = geo == TclGeostatic.Kind.K0
            && (input.Geostatic?.NilStep == true
                || (input.Stages.Count > 0 && Stage0HasExternalAction(input.Stages[0])));
        // 重力初始化保留单元的提交状态，仅从后续阶段的输出位移中扣除阶段 0 位移。
        // OpenSees 3.8 的 InitialStateAnalysis on 在退出时可能触发访问冲突。
        var gravityBaseline = geo == TclGeostatic.Kind.Gravity;
        sb.AppendLine($"puts \"{TclGeostatic.Banner} {input.Geostatic?.TclName ?? "gravity"} fallback={input.Geostatic?.Fallback ?? ""}\"");

        // K0：阶段 0 单元按单元写入初始应力，不用这层包装。后面才激活的单元引用区域材料号，
        // 这里同时写出不带初应力的基础材料，避免材料号未定义。弹性土走不到 K0。
        var k0Mat = new Dictionary<int, int>();
        if (geo == TclGeostatic.Kind.K0)
        {
            var nextMid = 100_000;
            foreach (var (etag, _, rid) in input.Cells)
            {
                if (!input.K0Field.TryGetValue(etag, out var sig)) continue;
                var m = input.Materials[input.RegionMaterialId[rid]];
                var tag = nextMid++;
                k0Mat[etag] = tag;
                if (m.IsHs)
                {
                    var args = string.Join(" ", m.HsProps16.Select(x => x.ToString("G17", inv)));
                    sb.AppendLine(string.Create(inv,
                        $"nDMaterial HardeningSoil {tag} {args} {m.Density:G8} {sig.Sxx:G8} {sig.Syy:G8} {sig.Szz:G8} {sig.Sxy:G8}"));
                }
                else
                {
                    var tp = TclGeostatic.TensionPositive(sig);
                    sb.AppendLine(TclDpStaticWriter.FormatMcNdmLine(
                        tag, m.C, m.PhiDeg, m.PsiDeg, m.E, m.Nu, m.Density, tp));
                }
            }
        }
        foreach (var mid in input.Materials.Keys.OrderBy(x => x))
            AppendUnstressedBaseMaterial(sb, mid, input.Materials[mid], inv);

        sb.AppendLine("timeSeries Linear 1");
        if (TclElementLife.LaterStageActivates(input.Stages.Select(s => (IReadOnlyCollection<int>)s.ActiveElements)))
            TclElementLife.AppendStrainFreeProc(sb);

        var cellMap = input.Cells.ToDictionary(c => c.Tag, c => c);
        var created = new HashSet<int>();
        var nodesCreated = new HashSet<int>();
        var prevActive = new HashSet<int>();
        var prevStruct = new HashSet<long>();
        var prevLoadsFy = new Dictionary<int, double>();
        var prevLoadsFx = new Dictionary<int, double>();
        var prevLoadsMz = new Dictionary<int, double>();
        // 跨阶段累计已删除节点：强制位移的 sp 不能再为这些节点重写（sp 指向不存在节点会 FATAL）。
        var droppedAll = new HashSet<int>();
        var pat = 0;
        var patternTags = new List<int>();
        var structMatTag = 1_000_000;
        var bc = new TclStageBoundary.Runtime();
        var hasReset = false;

        void EnsureNodes(int etag, StageSpec spec)
        {
            var (_, conn, _) = cellMap[etag];
            foreach (var n in conn)
            {
                if (!nodesCreated.Add(n)) continue;
                droppedAll.Remove(n);
                var (x, y) = input.Points[n];
                TclMesh.EmitNode(sb, n, x, y, inv);
                if (spec.Fix.TryGetValue(n, out var fx) && (fx.FixUx != 0 || fx.FixUy != 0))
                {
                    sb.AppendLine($"fix {n} {fx.FixUx} {fx.FixUy}");
                    bc.NoteFix(n, fx.FixUx, fx.FixUy);
                }
            }
        }

        void EnsureLooseNode(int n, StageSpec spec)
        {
            if (!nodesCreated.Add(n)) return;
            droppedAll.Remove(n);
            if (!input.Points.TryGetValue(n, out var xy)) return;
            TclMesh.EmitNode(sb, n, xy.X, xy.Y, inv);
            if (spec.Fix.TryGetValue(n, out var ff) && (ff.FixUx != 0 || ff.FixUy != 0))
            {
                sb.AppendLine($"fix {n} {ff.FixUx} {ff.FixUy}");
                bc.NoteFix(n, ff.FixUx, ff.FixUy);
            }
        }

        /// <summary>
        /// 激活构件引用的土节点若已被上一阶段开挖钝化删除（<c>remove node</c>），先补建再写 truss/构件。
        /// 语义是「开挖时允许删孤儿，激活时再建」：只在开挖阶段保住节点、不建单元，会让该节点
        /// 无单元支撑又只有单侧约束，阶段直接 matrix singular。
        /// 孪生号（≥ <see cref="TclStructElems.StructNodeBase"/>）本身由 <see cref="TclStructElems.Emit"/>
        /// 按 <c>getNodeTags</c> 守卫写出；这里补建它们的土侧源点，否则 <c>equalDOF</c> 会踩空。
        /// </summary>
        void EnsureStructEndNodes(TclStructElems.Plan sub, StageSpec spec)
        {
            void One(int n)
            {
                var soil = n >= TclStructElems.StructNodeBase && n < TclStructElems.GenNodeBase
                    ? n - TclStructElems.StructNodeBase
                    : n;
                if (soil >= TclStructElems.StructNodeBase) return; // GEN 节点不在网格里
                if (nodesCreated.Contains(soil)) return;
                if (!input.Points.ContainsKey(soil)) return;
                EnsureLooseNode(soil, spec);
            }
            foreach (var tr in sub.Trusses) { One(tr.I); One(tr.J); }
            foreach (var bm in sub.Beams) { One(bm.I); One(bm.J); }
        }

        void EmitElement(int etag, StageSpec stageSpec, int stageIndex)
        {
            var (_, conn, rid) = cellMap[etag];
            // 阶段 0 用带 K0 初应力的材料；后续阶段回填重新激活使用无初应力基础材料，避免旧初应力复现。
            var mid = stageIndex == 0 && k0Mat.TryGetValue(etag, out var k0tag)
                ? k0tag
                : (int)input.RegionMaterialId[rid];
            var m = input.Materials[input.RegionMaterialId[rid]];
            EnsureNodes(etag, stageSpec);
            var quad = (m.IsDp || m.IsHs) ? TclMesh.QuadKind.Quad : TclMesh.QuadKind.SspQuad;
            var (bx, by) = stageSpec is not null && stageSpec.Body.TryGetValue(etag, out var b)
                ? b
                : (0.0, 0.0);
            TclMesh.EmitSolidElement(sb, etag, conn, input.Thickness, (int)mid, quad, inv, bx, by);
            created.Add(etag);
        }

        for (var si = 0; si < input.Stages.Count; si++)
        {
            var spec = input.Stages[si];
            var active = spec.ActiveElements;
            var removed = prevActive.Except(active).OrderBy(x => x).ToList();
            var born = active.Except(prevActive).OrderBy(x => x).ToList();
            var nameEsc = TclResultDump.EscapeLabel(spec.Name);

            sb.AppendLine(string.Create(inv, $"puts \"STAGE_BEGIN={si}:{nameEsc}\""));
            if (spec.Seepage)
                sb.AppendLine(string.Create(inv, $"puts \"STAGE_SEEPAGE={si}\""));
            if (spec.Srm)
                sb.AppendLine(string.Create(inv, $"puts \"STAGE_SRM={si}\""));

            // 钝化：单元退出计算；孤立节点先重写荷载模式再删除（否则 analyze 会访问已释放节点）。
            var aliveNodes = new HashSet<int>();
            var droppedNodes = new HashSet<int>();
            foreach (var etag in active)
                foreach (var n in cellMap[etag].Conn)
                    aliveNodes.Add(n);
            // 弹簧 zeroLength 与激活构件的孪生仍引用土节点：并入存活集，
            // 否则 remove node 后引用悬空，重建分析时 FATAL FE_Element（GEN 节点不在单元里，无此风险）。
            foreach (var (n, _, _) in spec.Springs)
                aliveNodes.Add(n);
            if (input.Structs is { HasMembers: true } stagePlan)
            {
                foreach (var rec in stagePlan.Members)
                {
                    if (!spec.ActiveStructs.Contains(rec.Id)) continue;
                    foreach (var n in rec.Nodes)
                    {
                        if (n >= TclStructElems.StructNodeBase && n < TclStructElems.GenNodeBase)
                        {
                            // 接触土节点不因孪生而留下。挖掉的一侧必须能删节点，接触单元已在 Retire 里先拆掉。
                            var soil = n - TclStructElems.StructNodeBase;
                            if (input.Contact != null && input.Contact.IsContactSoil(soil))
                                continue;
                            if (stagePlan.Twins.ContainsKey(soil))
                                aliveNodes.Add(soil);
                        }
                        else if (n < TclStructElems.StructNodeBase)
                        {
                            aliveNodes.Add(n);
                        }
                    }
                }
            }
            // 第 0 步仍按初应力捆绑；之后建接触直接按用户 μ。
            var tieInitial = si == 0 && contactInitial0;
            contactLife?.Retire(sb, aliveNodes, spec.ActiveStructs, tieInitial);
            if (removed.Count > 0)
            {
                // 自重写在单元体力上：remove element 时重量与刚度一并精确消失，
                // 被挖土体的自重自动成为剩余体系的不平衡力，无需再发释放力节点力/坡道。
                sb.AppendLine("puts {EXC_DEACTIVATE}");
                TclElementLife.Deactivate(
                    sb,
                    removed,
                    etag => cellMap.TryGetValue(etag, out var c) ? c.Conn : null,
                    aliveNodes,
                    orphans =>
                    {
                        var drop = orphans.ToHashSet();
                        droppedNodes = drop;
                        droppedAll.UnionWith(drop);
                        // pattern 的节点荷载/sp 仍引用将被删的节点 → 先移除 pattern 再 remove node。
                        // 基线 pattern 由后续统一的 si>0 分支重建（Constant 基线 + Path 增量）；
                        // 不再用 loadConst：它会把未 analyze 的新 pattern 冻结在因子 0，基线荷载全丢。
                        foreach (var ptag in patternTags)
                            sb.AppendLine($"remove loadPattern {ptag}");
                        patternTags.Clear();
                        foreach (var n in orphans)
                        {
                            bc.DetachNode(sb, n);
                            sb.AppendLine($"catch {{remove sp {n} 1}}");
                            sb.AppendLine($"catch {{remove sp {n} 2}}");
                            sb.AppendLine($"catch {{remove node {n}}}");
                            nodesCreated.Remove(n);
                        }
                    });
                foreach (var etag in removed) created.Remove(etag);
            }

            // 激活：单元按本阶段体力写出（体重写在单元行，无需另加节点力）。
            foreach (var etag in TclElementLife.Activate(born, etag =>
                     {
                         if (!cellMap.ContainsKey(etag)) return false;
                         EmitElement(etag, spec, si);
                         return true;
                     }))
            {
                // 已在 EmitElement 内完成写出。
            }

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
            }

            // 结构：钝化 remove（含孤立非接触孪生/p-y/GEN 清理）；激活时 Emit 过滤子集
            var structOn = spec.ActiveStructs;
            var goneS = prevStruct.Except(structOn).OrderBy(x => x).ToList();
            var bornS = structOn.Except(prevStruct).OrderBy(x => x).ToList();
            var dropSb = new StringBuilder();
            var droppedStructNodes = false;
            if (input.Structs is { HasMembers: true } plan)
            {
                TclStructElems.EmitDeactivate(sb, dropSb, plan, goneS, structOn, n =>
                {
                    nodesCreated.Remove(n);
                    droppedAll.Add(n);
                    droppedStructNodes = true;
                });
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
                        // model basic 会清空 TimeSeries。阶段 0 的 pattern Plain … 1 必须在这次重建之后仍能找到 tag 1。
                        if (sb.ToString(mark, sb.Length - mark).Contains("model basic", StringComparison.Ordinal))
                            sb.AppendLine("timeSeries Linear 1");
                    }
                }
            }

            // 梁单元已经 remove element。这里再删悬空中介点和孪生，Engage 才能在再次出生时重建并 setNodeDisp。
            // 若旧 loadPattern 仍引用被删孪生节点（如集中力矩），须先拆旧 pattern 再 remove node。
            contactLife?.DropUnusedNodes(
                dropSb,
                ContactLife.ActiveMemberNodes(input.Structs, spec.ActiveStructs),
                n =>
                {
                    nodesCreated.Remove(n);
                    droppedAll.Add(n);
                    droppedStructNodes = true;
                });
            if (droppedStructNodes)
            {
                if (si > 0 && patternTags.Count > 0)
                {
                    foreach (var ptag in patternTags)
                        sb.AppendLine($"catch {{remove loadPattern {ptag}}}");
                    patternTags.Clear();
                }
                sb.Append(dropSb);
            }
            contactLife?.Engage(sb, aliveNodes, spec.ActiveStructs, tieInitial, spec.Fix);

            // 钝化时已在 TclElementLife.Deactivate 里重写 pattern 并删孤立节点，这里不再重复。

            foreach (var (n, _, _) in spec.Springs)
                EnsureLooseNode(n, spec);
            foreach (var (n, _) in spec.Disps.Keys)
                EnsureLooseNode(n, spec);
            bc.Sync(sb, spec.Fix, spec.Springs, input.Points, nodesCreated);
            if (spec.ResetDisp)
            {
                hasReset = true;
                TclStageBoundary.EmitResetBaseline(sb, subtractGeo: gravityBaseline && si > 0);
            }

            // 荷载：阶段 0 全量；之后按增量重建 pattern。
            var nsteps = Math.Max(spec.NSteps, 1);
            if (si == 0)
            {
                sb.AppendLine("setTime 0.0");
                sb.AppendLine(TclMixedDof.SystemLine(contactUmf));
                sb.AppendLine("numberer RCM");
                sb.AppendLine(TclMixedDof.ConstraintsLine(
                    input.Structs, springsOrDisps: input.Springs.Count > 0 || input.Disps.Count > 0));
                if (nilStep)
                {
                    // 斜坡 K0：地面不水平时按初应力（K0 法材料自带 σ）起算，
                    // 外力（不含自重——自重已在单元体力里）从 0 坡道到本阶段值。
                    pat++;
                    patternTags.Add(pat);
                    sb.AppendLine($"timeSeries Constant {400 + si}");
                    sb.AppendLine($"pattern Plain {pat} {400 + si} {{");
                    if (spec.Disps.Count > 0)
                        TclConstraints.EmitImposedDisp(sb, spec.Disps);
                    sb.AppendLine("}");
                    pat++;
                    patternTags.Add(pat);
                    sb.AppendLine("timeSeries Path 401 -time 0.0 1.0 1.0e12 -values 0.0 1.0 1.0");
                    sb.AppendLine($"pattern Plain {pat} 401 {{");
                    TclNodalLoads.AppendNodalLoadLines(sb, spec.LoadsFx, spec.LoadsFy, spec.LoadsMz, inv);
                    sb.AppendLine("}");
                    sb.AppendLine("puts {K0_NIL_STEP slope}");
                    EmitStageNewton(sb, nsteps, MixedNow(input, spec), input.ConvExplicit, input.ConvTest, input.ConvTol, input.ConvIter);
                }
                else
                {
                    pat++;
                    patternTags.Add(pat);
                    sb.AppendLine($"pattern Plain {pat} 1 {{");
                    TclNodalLoads.AppendNodalLoadLines(sb, spec.LoadsFx, spec.LoadsFy, spec.LoadsMz, inv);
                    if (spec.Disps.Count > 0)
                        TclConstraints.EmitImposedDisp(sb, spec.Disps);
                    sb.AppendLine("}");
                    if (geo == TclGeostatic.Kind.K0)
                    {
                        var convLine = TclMixedDof.SolveTestLine(
                            MixedNow(input, spec), input.ConvExplicit, input.ConvTest, input.ConvTol, input.ConvIter);
                        sb.AppendLine("integrator LoadControl 1.0");
                        sb.AppendLine(convLine);
                        sb.AppendLine("algorithm Newton");
                        sb.AppendLine("analysis Static");
                        sb.AppendLine("set ok [analyze 1]");
                        sb.AppendLine("puts \"K0_SEAT=$ok\"");
                        TclConvergence.EmitStopUnlessConverged(sb);
                        sb.AppendLine("loadConst -time 0.0");
                    }
                    else
                        EmitStageNewton(sb, nsteps, MixedNow(input, spec), input.ConvExplicit, input.ConvTest, input.ConvTol, input.ConvIter);
                }
            }
            else
            {
                var t0 = (double)si;

                // si>0 统一重建荷载模式：移除旧 pattern，再按「上一阶段节点力」为基线、
                // 「本阶段增量」为坡道写出。自重不在此列——它写在单元体力上，随单元生死自动加减，
                // 因此开挖时无需任何释放力补偿（对齐官方 excavation.tcl）。
                // 未经分析的新荷载模式不能用 loadConst 冻结，否则会把基线因子固定为 0。
                if (patternTags.Count > 0)
                {
                    foreach (var ptag in patternTags)
                        sb.AppendLine($"remove loadPattern {ptag}");
                    patternTags.Clear();
                }

                var deltaFy = new Dictionary<int, double>();
                var deltaFx = new Dictionary<int, double>();
                var deltaMz = new Dictionary<int, double>();
                foreach (var n in spec.LoadsFy.Keys.Union(spec.LoadsFx.Keys).Union(spec.LoadsMz.Keys)
                             .Union(prevLoadsFy.Keys).Union(prevLoadsFx.Keys).Union(prevLoadsMz.Keys))
                {
                    var dfy = spec.LoadsFy.GetValueOrDefault(n) - prevLoadsFy.GetValueOrDefault(n);
                    var dfx = spec.LoadsFx.GetValueOrDefault(n) - prevLoadsFx.GetValueOrDefault(n);
                    var dmz = spec.LoadsMz.GetValueOrDefault(n) - prevLoadsMz.GetValueOrDefault(n);
                    if (droppedAll.Contains(n)) continue;
                    if (Math.Abs(dfy) > 0 || Math.Abs(dfx) > 0 || Math.Abs(dmz) > 0)
                    {
                        deltaFy[n] = dfy;
                        deltaFx[n] = dfx;
                        if (Math.Abs(dmz) > 0) deltaMz[n] = dmz;
                    }
                }

                // Constant 基线：上一阶段（与已提交状态平衡）的节点外力，首个子步残差≈0；
                // 自重不在节点力里，故开挖后基线天然只剩存活单元承受的外载。
                // 已经删掉的节点（含上一阶段挖掉的对分节点）不能再出现在 pattern 里：OpenSees 会报
                // «no node with tag … exists» 并拒绝整个 pattern 块，后续荷载与 sp 全部丢失。
                pat++;
                patternTags.Add(pat);
                sb.AppendLine($"timeSeries Constant {2200 + si}");
                sb.AppendLine($"pattern Plain {pat} {2200 + si} {{");
                TclNodalLoads.AppendNodalLoadLines(sb,
                    WithoutDropped(prevLoadsFx, droppedAll), WithoutDropped(prevLoadsFy, droppedAll),
                    WithoutDropped(prevLoadsMz, droppedAll), inv);
                if (spec.Disps.Count > 0)
                    TclConstraints.EmitImposedDisp(sb, TclStageRamp.LiveDisps(spec.Disps, droppedAll));
                sb.AppendLine("}");

                sb.AppendLine(string.Create(inv, $"setTime {t0:G8}"));

                pat++;
                patternTags.Add(pat);
                sb.AppendLine(string.Create(inv,
                    $"timeSeries Path {2300 + si} -time {t0:G8} {t0 + 1.0:G8} 1.0e12 -values 0.0 1.0 1.0"));
                sb.AppendLine($"pattern Plain {pat} {2300 + si} {{");
                TclNodalLoads.AppendNodalLoadLines(sb, deltaFx, deltaFy, deltaMz, inv);
                sb.AppendLine("puts {[staged] ext load delta applied}");
                sb.AppendLine("}");

                sb.AppendLine("wipeAnalysis");
                sb.AppendLine(TclMixedDof.SystemLine(contactUmf));
                sb.AppendLine("numberer RCM");
                sb.AppendLine(TclMixedDof.ConstraintsLine(
                    input.Structs, springsOrDisps: input.Springs.Count > 0 || input.Disps.Count > 0));
                EmitStageNewton(sb, nsteps, MixedNow(input, spec), input.ConvExplicit, input.ConvTest, input.ConvTol, input.ConvIter);
            }

            var dispOut = DispOutName(si);
            if (si == 0 && geo == TclGeostatic.Kind.K0 && !nilStep)
            {
                var prescribed = new Dictionary<int, (double Sxx, double Syy, double Sxy)>();
                foreach (var (etag, _, _) in input.Cells)
                {
                    if (!input.K0Field.TryGetValue(etag, out var s)) continue;
                    var tp = TclGeostatic.TensionPositive(s);
                    prescribed[etag] = (tp.Sxx, tp.Syy, tp.Sxy);
                }
                TclGeostatic.EmitClearDisp(sb, dispOut, StressOutName(si), prescribed);
            }
            else
            {
                sb.AppendLine($"set fp [open \"{dispOut}\" w]");
                sb.AppendLine("foreach n [getNodeTags] {");
                if (gravityBaseline && si > 0)
                {
                    sb.AppendLine("  set _ux [expr {[info exists _geoUx($n)] ? [nodeDisp $n 1] - $_geoUx($n) : [nodeDisp $n 1]}]");
                    sb.AppendLine("  set _uy [expr {[info exists _geoUy($n)] ? [nodeDisp $n 2] - $_geoUy($n) : [nodeDisp $n 2]}]");
                }
                else
                {
                    sb.AppendLine("  set _ux [nodeDisp $n 1]");
                    sb.AppendLine("  set _uy [nodeDisp $n 2]");
                }
                if (hasReset)
                    TclStageBoundary.EmitResetSubtract(sb);
                sb.AppendLine("  puts $fp \"$n $_ux $_uy\"");
                sb.AppendLine("}");
                sb.AppendLine("close $fp");
                // 后处理云图读 gp：必须在 STAGE_END 前写出应力，否则应力/主应力全是 0
                TclResultDump.EmitAveragedStress(sb, StressOutName(si));
            }
            TclResultDump.EmitLocalForces(sb, ForceOutName(si));
            TclResultDump.EmitPlastic(sb, PlasticOutName(si));
            ContactLife.EmitDump(sb, $"contact_{si}.out", input.Contact);
            if (si == 0 && gravityBaseline)
            {
                sb.AppendLine("foreach n [getNodeTags] { set _geoUx($n) [nodeDisp $n 1]; set _geoUy($n) [nodeDisp $n 2] }");
                sb.AppendLine("puts {GRAVITY_DISP_BASELINE}");
            }
            sb.AppendLine($"puts STAGE_END={si}");

            prevActive = new HashSet<int>(active);
            prevStruct = new HashSet<long>(structOn);
            prevLoadsFy = new Dictionary<int, double>(spec.LoadsFy);
            prevLoadsFx = new Dictionary<int, double>(spec.LoadsFx);
            prevLoadsMz = new Dictionary<int, double>(spec.LoadsMz);
        }

        TclReactions.Emit(sb, input.Stages[^1].Springs);
        sb.AppendLine("puts STAGED_OK");
        // 不调用 wipe/exit 强制拆域：真 MC DLL 析构可能 AV；进程结束即可。
        sb.AppendLine("exit 0");
        File.WriteAllText(tclPath, sb.ToString(), new UTF8Encoding(false));
        return tclPath;
    }

    /// <summary>
    /// 自重改为单元体力（对齐 OpenSees 官方开挖算例 <c>element quad ... 0.0 0.0 b1 b2</c>）。
    /// <para>
    /// 体力写在单元自身抗力里，因此：单元 <c>remove</c> 时重量与刚度同时精确消失，
    /// 被挖土体的自重自动成为剩余体系的不平衡力——无需节点力补偿，也无需释放力坡道；
    /// 后置激活的单元自带自重，不必另加节点力。
    /// </para>
    /// <para>
    /// 渗流半耦合的浮力按单元折减（<c>b2 += −ρw·g</c>），水位差引起的界面孔压跳跃仍走节点力。
    /// </para>
    /// </summary>
    /// <param name="input">模型（提供节点、单元、材料重度、区域）。</param>
    /// <param name="spec">本阶段规格，写出 <see cref="StageSpec.Body"/>。</param>
    /// <param name="loads">工程荷载表（取 gravity / body 类型的分量）。</param>
    /// <param name="g">重力加速度。</param>
    /// <exception cref="InvalidOperationException">自重落在不支持体力的单元（enhancedQuad）上。</exception>
    private static void ApplyBodyForce(Input input, StageSpec spec, IEnumerable<LoadModel>? loads, double g)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(spec);
        spec.Gravity = g;

        var gravity = new List<(LoadModel Load, HashSet<long>? Regions)>();
        foreach (var ld in loads ?? Array.Empty<LoadModel>())
        {
            if (string.Equals(ld.Type, "gravity", StringComparison.OrdinalIgnoreCase)
                || (spec.ActiveLoads.Contains(ld.Id) && string.Equals(ld.Type, "body", StringComparison.OrdinalIgnoreCase)))
                gravity.Add((ld, TclNodalLoads.TargetRegions(ld)));
        }
        if (gravity.Count == 0) return;

        // 渗流/水位只在确有时才参与，避免给每个单元做无谓的插值。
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
                    // body：Kh 为 +X 系数，Kv 向下为正；空 Kv 按 0（与静力一致），不默认 1。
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

    /// <summary>
    /// 写出不带初应力的基础材料。K0 场只覆盖阶段 0 已激活单元；
    /// 后填单元回落到区域材料号，这个号必须在脚本里有定义，且不能播种 K0。
    /// </summary>
    private static void AppendUnstressedBaseMaterial(StringBuilder sb, long mid, MatRec m, CultureInfo inv)
    {
        if (m.IsHs)
        {
            var args = string.Join(" ", m.HsProps16.Select(x => x.ToString("G17", inv)));
            sb.AppendLine($"nDMaterial HardeningSoil {mid} {args} {m.Density.ToString("G8", inv)}");
            return;
        }
        if (m.UseTrueMc)
        {
            sb.AppendLine(TclDpStaticWriter.FormatMcNdmLine(
                mid, m.C, m.PhiDeg, m.PsiDeg, m.E, m.Nu, m.Density));
            return;
        }
        if (m.IsDp)
            throw new InvalidOperationException(
                "求解记录要求写出 Drucker-Prager，产品已移除该本构，无法求解，也不会改为摩尔-库仑或弹性。");
        sb.AppendLine(string.Create(inv,
            $"nDMaterial ElasticIsotropic {mid} {m.E:G8} {m.Nu:G8} {m.Density:G8}"));
    }

    /// <summary>从工程路径读 mesh_* 写出 results/staged.tcl。不接 Solve。</summary>
    public string WriteFromProject(ProjectData project, ProjectDbService? db = null,
        string? outDir = null, string? meshGroupsJson = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        if (string.IsNullOrWhiteSpace(project.DbPath) && string.IsNullOrWhiteSpace(project.ProjectPath))
            throw new InvalidOperationException("工程路径未知，无法读取 mesh_* 表。");
        db ??= new ProjectDbService();
        var mesh = db.LoadMeshTables(project.DbPath ?? project.ProjectPath);
        var input = BuildFromProject(project, mesh, meshGroupsJson);
        var dir = outDir ?? Path.Combine(project.ProjectPath, "results");
        Directory.CreateDirectory(dir);
        return Write(input, Path.Combine(dir, ScriptFileName));
    }

    private static MatRec ToMat(MaterialModel mat)
    {
        if (TclDpStaticWriter.IsExplicitDruckerPrager(mat))
            RemovedDruckerPrager.ThrowIfPresent(new[] { mat });
        if (TclDpStaticWriter.IsMohrCoulomb(mat))
        {
            if (mat.E is not double E || mat.Nu is not double nu)
                throw new InvalidOperationException($"材料 {mat.Name} 缺少 E/ν。");
            var c = mat.C ?? 0;
            var phi = mat.Phi ?? 30;
            var psi = mat.Psi ?? 0;
            return new MatRec
            {
                IsDp = true, UseTrueMc = true,
                C = c, PhiDeg = phi, PsiDeg = psi, K0User = mat.K0,
                E = E, Nu = nu, Density = mat.Rho ?? 0
            };
        }
        if (TclDpStaticWriter.IsElastic(mat))
        {
            if (mat.E is not double E || mat.Nu is not double nu)
                throw new InvalidOperationException($"材料 {mat.Name} 缺少 E/ν。");
            return new MatRec { IsDp = false, E = E, Nu = nu, Density = mat.Rho ?? 0 };
        }
        if (HardeningSoilProps.IsHs(mat.Type))
        {
            var props = HardeningSoilProps.Props16(mat);
            return new MatRec
            {
                IsHs = true,
                HsProps16 = props,
                Density = mat.Rho ?? 0.0,
                Rho = mat.Rho ?? 0.0,
                C = props.Length > 4 ? props[4] : 0,
                PhiDeg = props.Length > 5 ? props[5] : 0,
                Nu = props.Length > 7 ? props[7] : 0.2,
                K0User = mat.K0,
            };
        }
        throw new InvalidOperationException(
            $"材料 {mat.Name}（type={mat.Type}）不是弹性、摩尔-库仑或硬化土。");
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
            // 孪生只在本阶段单元端点真正用到该孪生号时才纳入。
            // 仅因为新桁架端点落在某土节点上（wantNodes 含 soil）就把已有梁的孪生抄进子集，
            // 会让下一阶段再写一次 `node 10000013`，与已建节点冲突。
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

    /// <summary>去掉指向已删除节点的节点力（<c>load</c> 引用不存在节点会让 OpenSees 拒绝整个 pattern）。</summary>
    private static Dictionary<int, double> WithoutDropped(Dictionary<int, double> loads, IReadOnlySet<int> dropped)
    {
        ArgumentNullException.ThrowIfNull(loads);
        ArgumentNullException.ThrowIfNull(dropped);
        if (dropped.Count == 0 || loads.Count == 0) return loads;
        var outl = new Dictionary<int, double>(loads.Count);
        foreach (var (n, v) in loads)
            if (!dropped.Contains(n)) outl[n] = v;
        return outl;
    }

    /// <summary>
    /// 写出一步静力。混自由度且没有显式工况准则时用不平衡力准则，其余用工况准则。失败则 <c>exit $ok</c>。
    /// </summary>
    private static void EmitStageNewton(StringBuilder sb, int nsteps, bool mixedNdf, bool explicitConv,
        string convTest = TclConvergence.DefaultTest, double convTol = TclConvergence.DefaultTol, int convIter = TclConvergence.DefaultIter)
    {
        ArgumentNullException.ThrowIfNull(sb);
        var n = Math.Max(nsteps, 1);
        var inv = CultureInfo.InvariantCulture;
        var convLine = TclMixedDof.SolveTestLine(mixedNdf, explicitConv, convTest, convTol, convIter);
        sb.AppendLine(string.Create(inv, $"integrator LoadControl {1.0 / n:G8}"));
        sb.AppendLine(convLine);
        sb.AppendLine("algorithm Newton");
        sb.AppendLine("analysis Static");
        sb.AppendLine($"set ok [analyze {n}]");
        sb.AppendLine("if {$ok != 0} { puts \"ANALYZE_FAILED=$ok\" }");
        string failTest;
        double failTol;
        int failIter;
        if (mixedNdf && !explicitConv)
        {
            failTest = TclConvergence.Unbalance;
            failTol = 1.0e3;
            failIter = 200;
        }
        else
        {
            failTest = TclConvergence.Normalize(convTest);
            failTol = convTol > 0 && !double.IsNaN(convTol) && !double.IsInfinity(convTol) ? convTol : TclConvergence.DefaultTol;
            failIter = convIter > 0 ? convIter : TclConvergence.DefaultIter;
        }
        sb.AppendLine(string.Create(inv,
            $"if {{$ok != 0}} {{ puts \"ANALYZE_FAIL test={failTest} tol={failTol:G8} iter={failIter} rc=$ok\" }}"));
        TclConvergence.EmitStopUnlessConverged(sb);
    }

    /// <summary>本阶段有梁孪生时，收敛准则才按混自由度处理。</summary>
    private static bool MixedNow(Input input, StageSpec spec) =>
        input.Structs is { HasTwins: true } && spec.ActiveStructs.Count > 0;

    /// <summary>阶段 0 的节点外力或强制位移。此时不能把位移文件写成全零。</summary>
    private static bool Stage0HasExternalAction(StageSpec stage) =>
        stage.LoadsFx.Count > 0
        || stage.LoadsFy.Count > 0
        || stage.LoadsMz.Count > 0
        || stage.Disps.Count > 0;
}
