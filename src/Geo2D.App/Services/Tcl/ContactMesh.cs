using Geo2D.App.Models;

namespace Geo2D.App.Services;

/// <summary>
/// 求解前在内存网格上把接触墙线对分成左右重合节点。
/// 墙在整个分析里都不会激活时不对分，土体保持原共节点。
/// 墙会在后面某阶段激活时，一开始就对分，未激活阶段由 <see cref="ContactLife"/> 用平动 equalDOF 捆回。
/// 不在激活那一步改土单元连通性，避免删掉再重建单元把摩尔-库仑 / 硬化土的积分点应力清掉。
/// </summary>
public static class ContactMesh
{
    public readonly record struct Prepared(MeshTablesData Mesh, ContactModel Model);

    /// <summary>静力：全部构件视为在这一步里。特征值 / 强度折减在这里拒绝。</summary>
    public static Prepared PrepareStatic(ProjectData project, MeshTablesData mesh)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        ContactGuard.ThrowIfAnalysisBlocked(project);
        return Prepare(project, mesh, everActive: null);
    }

    /// <summary>
    /// <paramref name="everActive"/> 为 null 时所有接触梁都对分。
    /// 否则只对会在某个阶段激活的接触梁对分；从未激活的墙保持共节点。
    /// </summary>
    public static Prepared Prepare(ProjectData project, MeshTablesData mesh, IReadOnlySet<long>? everActive)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(mesh);
        ContactGuard.ThrowIfUnknown(project);
        var empty = new Prepared(mesh, new ContactModel { Thickness = TclMech.ReadThickness(project) });
        if (project.StructMembers.Count == 0 || mesh.Nodes.Count == 0)
            return empty;

        var plan = TclStructElems.BuildFromProject(project, mesh);
        if (plan == null || plan.ContactChains.Count == 0)
            return empty;

        var chains = plan.ContactChains
            .Where(c => everActive == null || everActive.Contains(c.MemberId))
            .ToList();
        if (chains.Count == 0)
            return empty;

        var model = Split(mesh, chains, TclMech.ReadThickness(project));
        return new Prepared(model.Mesh, model.Model);
    }

    /// <summary>对分之后把 fix、线弹簧、强制位移复制到重合新节点。线弹簧刚度对半，总刚度不变。</summary>
    public static void CopySupports(
        ContactModel model,
        IDictionary<int, (int FixUx, int FixUy)> fix,
        ICollection<(int Node, double Kx, double Ky)> springs,
        IDictionary<(int Node, int Dof), double> disps)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (model.Splits.Count == 0) return;
        foreach (var sp in model.Splits)
        {
            if (fix.TryGetValue(sp.Original, out var f) && !fix.ContainsKey(sp.Duplicate))
                fix[sp.Duplicate] = f;
            foreach (var dof in new[] { 1, 2 })
            {
                if (disps.TryGetValue((sp.Original, dof), out var d) && !disps.ContainsKey((sp.Duplicate, dof)))
                    disps[(sp.Duplicate, dof)] = d;
            }
        }

        if (springs.Count == 0) return;
        var extra = springs.Where(s => model.Splits.Any(sp => sp.Original == s.Node)).ToList();
        foreach (var s in extra)
        {
            springs.Remove(s);
            var sp = model.Splits.First(x => x.Original == s.Node);
            springs.Add((s.Node, s.Kx * 0.5, s.Ky * 0.5));
            springs.Add((sp.Duplicate, s.Kx * 0.5, s.Ky * 0.5));
        }
    }

    /// <summary>
    /// 未指定侧别的点荷载若落在对分裂点上，对半抄到重合节点。
    /// 边压 / 堆载 / 静水已按 <c>EdgeSegs</c> 落到真实侧节点，不再对半。
    /// 自重在单元体力上，对分改连通性后已经落到各自节点。
    /// </summary>
    public static void HalveBoundaryLoads(
        ContactModel model,
        MeshTablesData mesh,
        IDictionary<int, double> fx,
        IDictionary<int, double> fy)
    {
        _ = mesh;
        if (model.Splits.Count == 0) return;
        foreach (var sp in model.Splits)
        {
            if (fx.TryGetValue(sp.Original, out var x) && Math.Abs(x) > 0)
            {
                fx[sp.Original] = x * 0.5;
                fx.TryGetValue(sp.Duplicate, out var xd);
                fx[sp.Duplicate] = xd + x * 0.5;
            }
            if (fy.TryGetValue(sp.Original, out var y) && Math.Abs(y) > 0)
            {
                fy[sp.Original] = y * 0.5;
                fy.TryGetValue(sp.Duplicate, out var yd);
                fy[sp.Duplicate] = yd + y * 0.5;
            }
        }
    }

    /// <summary>把点荷载字典并入总节点力。</summary>
    public static void MergeLoads(
        IDictionary<int, double> fx,
        IDictionary<int, double> fy,
        IReadOnlyDictionary<int, double> addFx,
        IReadOnlyDictionary<int, double> addFy)
    {
        foreach (var (n, v) in addFx)
            fx[n] = fx.TryGetValue(n, out var cur) ? cur + v : v;
        foreach (var (n, v) in addFy)
            fy[n] = fy.TryGetValue(n, out var cur) ? cur + v : v;
    }

    private readonly record struct SplitResult(MeshTablesData Mesh, ContactModel Model);

    private static SplitResult Split(MeshTablesData mesh, IReadOnlyList<TclStructElems.ContactChain> chains, double thickness)
    {
        var maxNode = mesh.Nodes.Max(n => n.Id);
        var maxEle = mesh.Elements.Max(e => e.Id);
        if (maxNode >= ContactIds.SplitNodeBase)
            throw new InvalidOperationException(
                $"网格节点号 {maxNode} 进入接触对分保留段 {ContactIds.SplitNodeBase}，无法对分。");
        if (maxEle >= ContactIds.ContactEleBase)
            throw new InvalidOperationException(
                $"网格单元号 {maxEle} 进入接触单元段 {ContactIds.ContactEleBase}，无法对分。");

        var nodes = mesh.Nodes.ToDictionary(n => n.Id, n => (n.X, n.Y));
        var elements = mesh.Elements.Select(CloneElement).ToList();
        var model = new ContactModel { Thickness = thickness };
        var dupOf = new Dictionary<int, int>();
        var rightOf = new Dictionary<int, HashSet<int>>();
        var seq = 0;

        var wallEdges = new HashSet<(int, int)>();
        var degree = new Dictionary<int, int>();
        foreach (var c in chains)
        {
            for (var i = 0; i < c.Soils.Count - 1; i++)
            {
                var a = c.Soils[i];
                var b = c.Soils[i + 1];
                if (a == b) throw new InvalidOperationException(Loc.Get("Contact.Err.Degenerate", c.Name));
                if (!wallEdges.Add(EdgeKey(a, b)) || degree.GetValueOrDefault(a) >= 2 || degree.GetValueOrDefault(b) >= 2)
                    throw new InvalidOperationException(Loc.Get("Contact.Err.Branch", c.Name));
                degree[a] = degree.GetValueOrDefault(a) + 1;
                degree[b] = degree.GetValueOrDefault(b) + 1;
            }
        }
        var elemsByNode = new Dictionary<int, List<MeshElementRow>>();
        foreach (var e in elements)
        {
            foreach (var n in ElementNodes(e))
            {
                if (!elemsByNode.TryGetValue(n, out var list))
                {
                    list = new List<MeshElementRow>();
                    elemsByNode[n] = list;
                }
                list.Add(e);
            }
        }

        foreach (var chain in chains.OrderBy(c => c.MemberId))
        {
            if (chain.Soils.Count < 2)
                throw new InvalidOperationException(Loc.Get("Contact.Err.NoChain", chain.Name));
            ValidateStiffness(chain, model);

            var member = new ContactMemberSpec
            {
                Id = chain.MemberId,
                Name = chain.Name,
                Mu = chain.Mu,
                Kn = chain.Kn,
                Kt = chain.Kt,
                IgnoreFriction = chain.IgnoreFriction,
                Soils = chain.Soils.ToList()
            };
            model.Members.Add(member);

            var groups = new Dictionary<(int Node, int Side, int Qx, int Qy), (double Trib, double Nx, double Ny, double Tx, double Ty)>();
            var leftSeed = new Dictionary<int, HashSet<int>>();
            var rightSeed = new Dictionary<int, HashSet<int>>();
            var sawSide = false;
            var oneSideOnly = true;
            var leftCount = 0;
            var rightCount = 0;

            for (var i = 0; i < chain.Soils.Count - 1; i++)
            {
                var a = chain.Soils[i];
                var b = chain.Soils[i + 1];
                if (!nodes.TryGetValue(a, out var pa) || !nodes.TryGetValue(b, out var pb))
                    throw new InvalidOperationException(Loc.Get("Contact.Err.NoChain", chain.Name));
                var dx = pb.X - pa.X;
                var dy = pb.Y - pa.Y;
                var len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 1e-9)
                    throw new InvalidOperationException(Loc.Get("Contact.Err.Degenerate", chain.Name));
                var tx = dx / len;
                var ty = dy / len;
                var shared = (elemsByNode.TryGetValue(a, out var aElems) ? aElems : Enumerable.Empty<MeshElementRow>())
                    .Where(e => HasNode(e, b)).ToList();
                var segLeft = 0;
                var segRight = 0;
                foreach (var e in shared)
                {
                    var (cx, cy) = Centroid(e, nodes);
                    var mx = (pa.X + pb.X) * 0.5;
                    var my = (pa.Y + pb.Y) * 0.5;
                    var cross = tx * (cy - my) - ty * (cx - mx);
                    if (Math.Abs(cross) <= 1e-12 * len) continue;
                    sawSide = true;
                    if (cross > 0)
                    {
                        segLeft++;
                        leftCount++;
                        Add(leftSeed, a, e.Id);
                        Add(leftSeed, b, e.Id);
                    }
                    else
                    {
                        segRight++;
                        rightCount++;
                        Add(rightSeed, a, e.Id);
                        Add(rightSeed, b, e.Id);
                    }
                }
                if (segLeft > 0 && segRight > 0) oneSideOnly = false;
                void Acc(int node, int side, double nx, double ny)
                {
                    if ((side > 0 && segLeft == 0) || (side < 0 && segRight == 0)) return;
                    var key = (node, side, Quant(nx), Quant(ny));
                    groups.TryGetValue(key, out var g);
                    groups[key] = (g.Trib + len * 0.5, nx, ny, tx, ty);
                }
                Acc(a, +1, -ty, tx);
                Acc(b, +1, -ty, tx);
                Acc(a, -1, ty, -tx);
                Acc(b, -1, ty, -tx);
            }

            if (!sawSide)
                throw new InvalidOperationException(Loc.Get("Contact.Err.NoSide", chain.Name));
            if (oneSideOnly || leftCount == 0 || rightCount == 0)
                model.Warnings.Add(Loc.Get("Contact.Info.OneSide", chain.Name));

            // 按节点星形邻接判定是否可切开：
            // 1) 从右侧墙段单元出发，只沿非墙段单元边漫延，囊括所有仅顶点相接的右侧非结构单元；
            // 2) 若漫延能绕过节点到达左侧墙段单元，说明土体在墙端连续包绕（如埋入悬臂桩端），
            //    不能把端头撕开，改由梁孪生直接与连续土节点平动耦合承担端承。
            var reversed = new HashSet<int>();
            foreach (var n in chain.Soils.Distinct())
            {
                if (!rightSeed.TryGetValue(n, out var rSeeds) || rSeeds.Count == 0) continue;
                if (!leftSeed.TryGetValue(n, out var lSeeds) || lSeeds.Count == 0) continue;
                var star = elemsByNode.TryGetValue(n, out var sList) ? sList : new List<MeshElementRow>();
                var rightComp = FloodRightComponent(n, star, rSeeds, wallEdges);
                if (rightComp.Any(lSeeds.Contains))
                {
                    member.BondedTips.Add(n);
                    continue;
                }
                // 共享端点只能对分一次。相邻构件反向绘制时，其局部左侧对应已复制的土体。
                if (rightOf.TryGetValue(n, out var existing))
                {
                    if (existing.SetEquals(rightComp)) continue;
                    if (existing.Overlaps(rightComp) || !existing.IsSupersetOf(lSeeds))
                        throw new InvalidOperationException(Loc.Get("Contact.Err.Branch", chain.Name));
                    reversed.Add(n);
                    continue;
                }
                rightOf[n] = rightComp;
                var dup = ContactIds.SplitNode(n);
                dupOf[n] = dup;
                var xy = nodes[n];
                model.Splits.Add(new ContactSplitNode
                {
                    Original = n,
                    Duplicate = dup,
                    MemberId = chain.MemberId,
                    X = xy.X,
                    Y = xy.Y
                });
            }

            foreach (var ((node, side, _, _), g) in groups.OrderBy(kv => kv.Key.Node).ThenBy(kv => kv.Key.Side))
            {
                if (member.BondedTips.Contains(node)) continue;
                var soil = node;
                if ((side < 0) != reversed.Contains(node) && dupOf.TryGetValue(node, out var dup))
                    soil = dup;
                if (side > 0 && leftCount == 0) continue;
                if (side < 0 && rightCount == 0) continue;
                if (!nodes.TryGetValue(node, out var xy)) continue;
                var kn = chain.Kn * thickness * g.Trib;
                var kt = chain.Kt * thickness * g.Trib;
                if (kn >= ContactIds.PenaltyWarn || kt >= ContactIds.PenaltyWarn)
                    model.Warnings.Add(Loc.Get("Contact.Warn.KnHigh", chain.Name, kn.ToString("G4", System.Globalization.CultureInfo.InvariantCulture)));
                seq++;
                model.Pairs.Add(new ContactPair
                {
                    Tag = ContactIds.ContactEleBase + seq,
                    MemberId = chain.MemberId,
                    SoilNode = soil,
                    OriginalSoil = node,
                    Bridge = ContactIds.BridgeNode(node),
                    Twin = ContactIds.TwinNode(node),
                    Nx = g.Nx,
                    Ny = g.Ny,
                    Tx = g.Tx,
                    Ty = g.Ty,
                    KnNode = kn,
                    KtNode = kt,
                    Mu = chain.Mu,
                    Trib = g.Trib,
                    X = xy.X,
                    Y = xy.Y,
                    Side = side
                });
            }
        }

        var originalElems = mesh.Elements.Select(CloneElement).ToList();
        if (dupOf.Count > 0)
        {
            foreach (var e in elements)
            {
                foreach (var (orig, dup) in dupOf)
                {
                    if (!rightOf.TryGetValue(orig, out var rights) || !rights.Contains(e.Id)) continue;
                    Replace(e, orig, dup);
                }
            }
        }

        var outMesh = new MeshTablesData
        {
            Elements = elements,
            EdgeSegs = RemapEdgeSegs(mesh, originalElems, wallEdges, dupOf, rightOf),
            Nodes = mesh.Nodes.Select(n => new MeshNodeRow { Id = n.Id, X = n.X, Y = n.Y }).ToList()
        };
        foreach (var sp in model.Splits)
            outMesh.Nodes.Add(new MeshNodeRow { Id = sp.Duplicate, X = sp.X, Y = sp.Y });
        return new SplitResult(outMesh, model);
    }

    private static void ValidateStiffness(TclStructElems.ContactChain chain, ContactModel model)
    {
        if (double.IsNaN(chain.Mu) || double.IsInfinity(chain.Mu))
            throw new InvalidOperationException(Loc.Get("Contact.Err.MuNum"));
        if (chain.Mu < 0)
            throw new InvalidOperationException(Loc.Get("Contact.Err.MuNeg"));
        if (chain.Kn <= 0 || chain.Kt <= 0 || !double.IsFinite(chain.Kn) || !double.IsFinite(chain.Kt))
            throw new InvalidOperationException(Loc.Get("Contact.Err.KPos"));
        if (chain.Mu > 1.5)
            model.Warnings.Add(Loc.Get("Contact.Warn.MuHigh", chain.Mu.ToString("G4", System.Globalization.CultureInfo.InvariantCulture)));
    }

    private static int Quant(double v) => (int)Math.Round(v * 1_000_000.0);

    private static void Add(Dictionary<int, HashSet<int>> map, int node, int ele)
    {
        if (!map.TryGetValue(node, out var set))
        {
            set = new HashSet<int>();
            map[node] = set;
        }
        set.Add(ele);
    }

    private static (int, int) EdgeKey(int u, int v) => u < v ? (u, v) : (v, u);

    /// <summary>返回单元的有效顶点序列（三角形 3 点，四边形 4 点）。</summary>
    private static IEnumerable<int> ElementNodes(MeshElementRow e)
    {
        yield return e.N1;
        yield return e.N2;
        yield return e.N3;
        if (e.N4 is int n4) yield return n4;
    }

    /// <summary>返回单元多边形边界上与节点 <paramref name="node"/> 相邻的顶点（不含对角线）。</summary>
    private static IEnumerable<int> IncidentNeighbors(MeshElementRow e, int node)
    {
        if (e.N4 is int n4)
        {
            if (e.N1 == node) { yield return e.N2; yield return n4; }
            else if (e.N2 == node) { yield return e.N3; yield return e.N1; }
            else if (e.N3 == node) { yield return n4; yield return e.N2; }
            else if (n4 == node) { yield return e.N1; yield return e.N3; }
        }
        else
        {
            if (e.N1 == node) { yield return e.N2; yield return e.N3; }
            else if (e.N2 == node) { yield return e.N3; yield return e.N1; }
            else if (e.N3 == node) { yield return e.N1; yield return e.N2; }
        }
    }

    /// <summary>
    /// 在围绕节点 <paramref name="node"/> 的星形单元集合里，从右侧种子单元出发，
    /// 仅跨越非墙段单元边做广度优先漫延，返回所有位于右侧连通分量中的单元号。
    /// </summary>
    private static HashSet<int> FloodRightComponent(
        int node,
        IReadOnlyList<MeshElementRow> star,
        HashSet<int> rightSeeds,
        HashSet<(int, int)> wallEdges)
    {
        var byEdge = new Dictionary<int, List<int>>();
        var byId = new Dictionary<int, MeshElementRow>();
        foreach (var e in star)
        {
            byId[e.Id] = e;
            foreach (var v in IncidentNeighbors(e, node))
            {
                if (v == node || wallEdges.Contains(EdgeKey(node, v))) continue;
                if (!byEdge.TryGetValue(v, out var list))
                {
                    list = new List<int>();
                    byEdge[v] = list;
                }
                list.Add(e.Id);
            }
        }

        var visited = new HashSet<int>();
        var queue = new Queue<int>();
        foreach (var sid in rightSeeds)
        {
            if (visited.Add(sid))
                queue.Enqueue(sid);
        }
        while (queue.Count > 0)
        {
            var cur = queue.Dequeue();
            if (!byId.TryGetValue(cur, out var elem)) continue;
            foreach (var v in IncidentNeighbors(elem, node))
            {
                if (v == node || wallEdges.Contains(EdgeKey(node, v))) continue;
                if (!byEdge.TryGetValue(v, out var adj)) continue;
                foreach (var next in adj)
                {
                    if (visited.Add(next))
                        queue.Enqueue(next);
                }
            }
        }
        return visited;
    }

    private static bool HasNode(MeshElementRow e, int n) =>
        e.N1 == n || e.N2 == n || e.N3 == n || (e.N4 is int n4 && n4 == n);

    private static void Replace(MeshElementRow e, int from, int to)
    {
        if (e.N1 == from) e.N1 = to;
        if (e.N2 == from) e.N2 = to;
        if (e.N3 == from) e.N3 = to;
        if (e.N4 == from) e.N4 = to;
    }

    private static (double X, double Y) Centroid(MeshElementRow e, Dictionary<int, (double X, double Y)> nodes)
    {
        double sx = 0, sy = 0;
        var n = 0;
        foreach (var id in new int?[] { e.N1, e.N2, e.N3, e.N4 })
        {
            if (id is not int k || !nodes.TryGetValue(k, out var p)) continue;
            sx += p.X;
            sy += p.Y;
            n++;
        }
        return n > 0 ? (sx / n, sy / n) : (0, 0);
    }

    /// <summary>
    /// 对分后把边段改到真实侧节点。墙身边段保留左侧原节点，右侧重合点另补一段。
    /// </summary>
    private static List<MeshEdgeSegRow> RemapEdgeSegs(
        MeshTablesData mesh,
        IReadOnlyList<MeshElementRow> originalElems,
        HashSet<(int, int)> wallEdges,
        Dictionary<int, int> dupOf,
        Dictionary<int, HashSet<int>> rightOf)
    {
        var owners = new Dictionary<(int, int), List<int>>();
        foreach (var e in originalElems)
        {
            var ns = ElementNodes(e).ToList();
            for (var i = 0; i < ns.Count; i++)
            {
                var key = EdgeKey(ns[i], ns[(i + 1) % ns.Count]);
                if (!owners.TryGetValue(key, out var list))
                    owners[key] = list = new List<int>();
                list.Add(e.Id);
            }
        }

        int MapEnd(int node, IReadOnlyList<int> host)
        {
            if (!dupOf.TryGetValue(node, out var dup)) return node;
            if (!rightOf.TryGetValue(node, out var rights) || host.Count == 0) return node;
            return host.All(rights.Contains) ? dup : node;
        }

        var segs = new List<MeshEdgeSegRow>();
        var nextId = mesh.EdgeSegs.Count == 0 ? 1 : mesh.EdgeSegs.Max(s => s.Id) + 1;
        foreach (var s in mesh.EdgeSegs)
        {
            var key = EdgeKey(s.N1, s.N2);
            owners.TryGetValue(key, out var host);
            host ??= new List<int>();
            if (wallEdges.Contains(key))
            {
                segs.Add(new MeshEdgeSegRow { Id = s.Id, N1 = s.N1, N2 = s.N2, GeoEdgeId = s.GeoEdgeId, Seq = s.Seq });
                if (dupOf.TryGetValue(s.N1, out var d1) && dupOf.TryGetValue(s.N2, out var d2))
                {
                    segs.Add(new MeshEdgeSegRow
                    {
                        Id = nextId++, N1 = d1, N2 = d2, GeoEdgeId = s.GeoEdgeId, Seq = s.Seq
                    });
                }
                continue;
            }

            segs.Add(new MeshEdgeSegRow
            {
                Id = s.Id,
                N1 = MapEnd(s.N1, host),
                N2 = MapEnd(s.N2, host),
                GeoEdgeId = s.GeoEdgeId,
                Seq = s.Seq
            });
        }
        return segs;
    }

    private static MeshElementRow CloneElement(MeshElementRow e) => new()
    {
        Id = e.Id,
        ElemType = e.ElemType,
        N1 = e.N1,
        N2 = e.N2,
        N3 = e.N3,
        N4 = e.N4,
        EntityTag = e.EntityTag,
        RegionId = e.RegionId,
        MeshGroup = e.MeshGroup
    };
}
