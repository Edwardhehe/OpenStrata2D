# -*- coding: utf-8 -*-
"""
Geo2D 薄剖分脚本（仅 Gmsh）：OCC + fragments → mesh/model.msh + mesh/entity_map.json。
由 ScriptGenerator.GenerateMeshOnly 注入 __MESH_PARAMS__。
不读不写 SQLite；不含材料/荷载/阶段/求解。物理组 tag = 几何 id。

用法（工程根目录下 scripts/）:
  python geo2d_mesh.py

下一步：产品主入口 RunScriptAsync 将分流到本脚本做剖分；本步尚未改主入口。
"""
from __future__ import annotations

import json
import math
import sys
from pathlib import Path

# ======================= 剖分参数（由 GUI 生成，非全工程 JSON） =======================
MESH_PARAMS = json.loads(r'''
__MESH_PARAMS__
''')
# 兼容 build_mesh 内对 PARAMS 的引用（键仅为剖分所需）
PARAMS = MESH_PARAMS
# ================================================================================

PROJECT = Path(__file__).resolve().parent.parent
MESH_DIR = PROJECT / 'mesh'

def log(msg: str) -> None:
    try:
        print(msg, flush=True)
    except UnicodeEncodeError:
        enc = getattr(sys.stdout, "encoding", None) or "utf-8"
        print(str(msg).encode(enc, errors="replace").decode(enc, errors="replace"), flush=True)


# ----------------------------------------------------------------- mesh
# 几何内核：点/边(直线、圆弧)/环/区域，Gmsh OCC 建模 + boolean fragments 保证多区域共边共节点。
# Physical group 编号 = 几何稳定 ID：dim0 tag=点ID, dim1 tag=边ID, dim2 tag=区域ID。
GEO_TOL = 1e-7


def _seg_dist(px, py, ax, ay, bx, by):
    dx, dy = bx - ax, by - ay
    L2 = dx * dx + dy * dy
    t = 0.0 if L2 == 0 else max(0.0, min(1.0, ((px - ax) * dx + (py - ay) * dy) / L2))
    return math.hypot(px - ax - t * dx, py - ay - t * dy)


def _arc_dist(px, py, ax, ay, bx, by, cx, cy):
    r = math.hypot(ax - cx, ay - cy)
    t0 = math.atan2(ay - cy, ax - cx)
    d = math.atan2(by - cy, bx - cx) - t0
    while d > math.pi: d -= 2 * math.pi
    while d < -math.pi: d += 2 * math.pi
    t = math.atan2(py - cy, px - cx) - t0
    while t > math.pi: t -= 2 * math.pi
    while t < -math.pi: t += 2 * math.pi
    inside = (0 - 1e-9 <= t <= d + 1e-9) if d >= 0 else (d - 1e-9 <= t <= 0 + 1e-9)
    return abs(math.hypot(px - cx, py - cy) - r) if inside else 1e30


def build_mesh():
    import gmsh

    ms = PARAMS["mesh"]
    lc_global = float(ms.get("lc") or 1.0)
    nx, ny = ms.get("nx"), ms.get("ny")
    tri = str(ms.get("element_type") or "quad").lower().startswith("tri")

    def face_tri(rid):
        """面单元类型：区域设置优先，否则全局。"""
        et = next((r.get("element_type") for r in PARAMS["regions"] if r["id"] == rid), None)
        return str(et).lower().startswith("tri") if et else tri
    refine = PARAMS.get("refinements", [])
    pts_by_id = {p["id"]: p for p in PARAMS.get("points", [])}
    edges_by_id = {e["id"]: e for e in PARAMS.get("edges", [])}
    regions = [r for r in PARAMS["regions"] if r.get("outer")]
    # GTS 分批：mesh_region_ids 非空时仅剖这些面（调用方应传入 选中∪已剖分，保证共享边共节点）
    _mids = PARAMS.get("mesh_region_ids")
    if _mids is not None:
        _idset = {int(x) for x in _mids}
        regions = [r for r in regions if int(r["id"]) in _idset]
        log(f"[mesh] GTS分批剖分：仅区域 {sorted(_idset)}（匹配 {len(regions)} 个）")
        if not regions:
            raise RuntimeError("mesh_region_ids 未匹配到任何可剖分区域")
    if not regions:
        raise RuntimeError("没有可剖分的区域（区域缺少外环）")
    # 只有区域环/嵌入线引用的边参与剖分；独立线（画线/DXF 线，尚未生成面）不进入 Gmsh
    used_e = {abs(v) for r in regions for v in list(r["outer"]) + [x for h in (r.get("holes") or []) for x in h]}
    used_e |= {l["edge_id"] for l in PARAMS.get("embedded_lines", [])}
    edges_by_id = {k: e for k, e in edges_by_id.items() if k in used_e}
    used_p = {e["start"] for e in edges_by_id.values()} | {e["end"] for e in edges_by_id.values()}
    pts_by_id = {k: p for k, p in pts_by_id.items() if k in used_p}

    xs = [p["x"] for p in pts_by_id.values()]
    ys = [p["y"] for p in pts_by_id.values()]
    scale = max(max(xs) - min(xs), max(ys) - min(ys), 1.0)
    tol = GEO_TOL * scale

    gmsh.initialize()
    gmsh.option.setNumber("General.Terminal", 0)
    gmsh.model.add("geo2d")
    occ = gmsh.model.occ

    P = {pid: occ.addPoint(p["x"], p["y"], 0, lc_global) for pid, p in pts_by_id.items()}
    C, centers = {}, []
    for eid, e in edges_by_id.items():
        if e["kind"] == "line":
            C[eid] = occ.addLine(P[e["start"]], P[e["end"]])
        elif e["kind"] == "arc":
            c = occ.addPoint(e["cx"], e["cy"], 0)
            centers.append(c)
            C[eid] = occ.addCircleArc(P[e["start"]], c, P[e["end"]])
        else:
            raise RuntimeError(f"边 {eid} 类型 {e['kind']} 暂不支持剖分")

    inputs = []  # (surface, region id)
    for r in regions:
        loops = [occ.addCurveLoop([C[abs(v)] for v in r["outer"]])]
        for h in r.get("holes") or []:
            loops.append(occ.addCurveLoop([C[abs(v)] for v in h]))
        inputs.append((occ.addPlaneSurface(loops), r["id"]))
    # 嵌入线（预留）：参与 fragment，使线单元节点与土体共用
    emb = [(1, C[l["edge_id"]]) for l in PARAMS.get("embedded_lines", []) if l["edge_id"] in C]
    # 桁架类构件（支撑/锚杆/弹簧）端点：作为点参与 fragment——落在区域边上则切分该边、落在区域内部则嵌入，保证端点处有网格节点。
    # 否则端点只能吸附到最近节点，构件被“扭斜”（如水平支撑一端偏 0.125 m），墙体竖向沉降经倾角耦合成虚假轴力。
    extra_pts, extra_pid = [], {}
    p_all = {p["id"]: p for p in PARAMS.get("points", [])}
    e_all = {e["id"]: e for e in PARAMS.get("edges", [])}
    have = {(round(p["x"] / tol), round(p["y"] / tol)) for p in pts_by_id.values()}
    cand = []
    for m in PARAMS.get("structs") or []:
        if str(m.get("element") or "").lower() == "beam":
            continue
        for eid in list(m.get("edges") or []) + list(m.get("bond_edges") or []):
            e = e_all.get(abs(int(eid)))
            for pid in ((e["start"], e["end"]) if e else ()):
                p = p_all.get(pid)
                if p is None or (round(p["x"] / tol), round(p["y"] / tol)) in have:
                    continue
                have.add((round(p["x"] / tol), round(p["y"] / tol))); cand.append((pid, p["x"], p["y"]))
    if cand:
        occ.synchronize()
        for pid, x, y in cand:
            if any(gmsh.model.isInside(2, s, [x, y, 0.0]) for s, _ in inputs) or \
                    any(_seg_dist(x, y, pts_by_id[e["start"]]["x"], pts_by_id[e["start"]]["y"], pts_by_id[e["end"]]["x"], pts_by_id[e["end"]]["y"]) < tol * 10
                        for e in edges_by_id.values() if e["kind"] == "line"):
                extra_pts.append((0, occ.addPoint(x, y, 0, lc_global))); extra_pid[pid] = p_all[pid]
        if extra_pts:
            log(f"[mesh] 桁架构件端点 {len(extra_pts)} 个并入几何（切分所在边 / 嵌入区域内部）")

    _, outmap = occ.fragment([(2, s) for s, _ in inputs], emb + extra_pts)
    owner = {}
    for (s, rid), pieces in zip(inputs, outmap[:len(inputs)]):
        for d, t in pieces:
            if d == 2:
                owner[t] = rid  # 重叠部分归后定义的区域
    occ.remove([(0, c) for c in centers])
    occ.synchronize()
    # OCC fragment 并不总把“悬空”嵌入线/点（一端或全部位于区域内部）登记为嵌入（实测：区域带孔且含圆弧边的 E2E 模型中，
    # 桩下段 (8,−6)→(8,−10) 未嵌入，节点不属于任何土体单元，桩下段与土体脱开）。此处补做 mesh.embed。
    emb_now = {q for _, s in gmsh.model.getEntities(2) for q in gmsh.model.mesh.getEmbedded(2, s)}
    n_fix = 0
    for dim in (1, 0):
        for _, t in gmsh.model.getEntities(dim):
            if (dim, t) in emb_now or len(gmsh.model.getAdjacencies(dim, t)[0]):
                continue
            if dim == 1:
                lo, hi = gmsh.model.getParametrizationBounds(1, t)
                xyz = list(gmsh.model.getValue(1, t, [(lo[0] + hi[0]) / 2]))
            else:
                xyz = list(gmsh.model.getValue(0, t, []))
            host = [s for _, s in gmsh.model.getEntities(2) if gmsh.model.isInside(2, s, xyz)]
            if host:
                gmsh.model.mesh.embed(dim, [t], 2, host[0]); n_fix += 1
                if dim == 1:
                    emb_now |= {(0, abs(b[1])) for b in gmsh.model.getBoundary([(1, t)], oriented=False)}
    if n_fix:
        log(f"[mesh] 补嵌入 {n_fix} 个悬空线/点（fragment 未登记）")
    surfaces = [t for _, t in gmsh.model.getEntities(2)]
    for t in surfaces:
        if t not in owner:
            owner[t] = regions[-1]["id"]

    # ---- 几何边/点 -> OCC 实体映射（几何判据，fragment 后边可能被切分）
    def on_edge(e, x, y):
        a, b = pts_by_id[e["start"]], pts_by_id[e["end"]]
        if e["kind"] == "arc":
            return _arc_dist(x, y, a["x"], a["y"], b["x"], b["y"], e["cx"], e["cy"]) < tol * 10
        return _seg_dist(x, y, a["x"], a["y"], b["x"], b["y"]) < tol * 10

    curve_samples = {}
    for _, t in gmsh.model.getEntities(1):
        lo, hi = gmsh.model.getParametrizationBounds(1, t)
        smp = [gmsh.model.getValue(1, t, [lo[0] + (hi[0] - lo[0]) * f]) for f in (0.0, 0.37, 0.5, 1.0)]
        curve_samples[t] = smp
    edge_curves = {}
    for eid, e in edges_by_id.items():
        edge_curves[eid] = [t for t, smp in curve_samples.items() if all(on_edge(e, v[0], v[1]) for v in smp)]
    point_ent = {}
    for _, t in gmsh.model.getEntities(0):
        x, y, _z = gmsh.model.getValue(0, t, [])
        for pid, p in list(pts_by_id.items()) + list(extra_pid.items()):
            if abs(p["x"] - x) < tol and abs(p["y"] - y) < tol:
                point_ent[pid] = t

    # ---- 尺寸
    gmsh.model.mesh.setSize(gmsh.model.getEntities(0), lc_global)
    _pt_size = {}
    bx0, bx1, by0, by1 = min(xs), max(xs), min(ys), max(ys)
    bbox_side = {"bottom": lambda x, y: abs(y - by0) < tol, "top": lambda x, y: abs(y - by1) < tol,
                 "left": lambda x, y: abs(x - bx0) < tol, "right": lambda x, y: abs(x - bx1) < tol}
    fields = []
    for rf in refine:
        lc_r = float(rf["lc"])
        if rf["target"] == "region":
            ss = [t for t in surfaces if any(r["name"] == rf["name"] and r["id"] == owner[t] for r in regions)]
            if not ss:
                continue
            fc = gmsh.model.mesh.field.add("Constant")
            gmsh.model.mesh.field.setNumbers(fc, "SurfacesList", ss)
            gmsh.model.mesh.field.setNumber(fc, "VIn", lc_r)
            gmsh.model.mesh.field.setNumber(fc, "VOut", 1e22)
            fields.append(fc)
            bnd = gmsh.model.getBoundary([(2, t) for t in ss], combined=False, oriented=False, recursive=True)
            gmsh.model.mesh.setSize([b for b in bnd if b[0] == 0], lc_r)
            continue
        name = rf["name"]
        if name in bbox_side:
            cs = [t for t, smp in curve_samples.items() if all(bbox_side[name](v[0], v[1]) for v in smp)]
        else:
            ids = [eid for eid, e in edges_by_id.items() if name in (f"E{eid}", str(eid), e.get("name"))]
            cs = sorted({t for eid in ids for t in edge_curves[eid]})
        if not cs:
            continue
        fd = gmsh.model.mesh.field.add("Distance")
        gmsh.model.mesh.field.setNumbers(fd, "CurvesList", cs)
        gmsh.model.mesh.field.setNumber(fd, "Sampling", 100)
        ft = gmsh.model.mesh.field.add("Threshold")
        gmsh.model.mesh.field.setNumber(ft, "InField", fd)
        gmsh.model.mesh.field.setNumber(ft, "SizeMin", lc_r)
        gmsh.model.mesh.field.setNumber(ft, "SizeMax", lc_global)
        gmsh.model.mesh.field.setNumber(ft, "DistMin", lc_r * 2)
        gmsh.model.mesh.field.setNumber(ft, "DistMax", lc_global * 5)
        fields.append(ft)
    if fields:
        fm = gmsh.model.mesh.field.add("Min")
        gmsh.model.mesh.field.setNumbers(fm, "FieldsList", fields)
        gmsh.model.mesh.field.setAsBackgroundMesh(fm)
        gmsh.option.setNumber("Mesh.MeshSizeExtendFromBoundary", 0)
    # ---- 按面网格尺寸（第 4 步）：每个面一个 Constant 场；未设置的面取全局 lc
    face_lc = {r["id"]: float(r["mesh_lc"]) for r in regions if r.get("mesh_lc")}
    lc_max = max([lc_global] + list(face_lc.values()))
    if face_lc:
        for t in surfaces:
            fc = gmsh.model.mesh.field.add("Constant")
            gmsh.model.mesh.field.setNumbers(fc, "SurfacesList", [t])
            gmsh.model.mesh.field.setNumber(fc, "VIn", face_lc.get(owner[t], lc_global))
            gmsh.model.mesh.field.setNumber(fc, "VOut", 1e22)
            fields.append(fc)
        # 面边界点取相邻面中较小的尺寸
        for t in surfaces:
            v = face_lc.get(owner[t], lc_global)
            for b in gmsh.model.getBoundary([(2, t)], combined=False, oriented=False, recursive=True):
                if b[0] == 0:
                    gmsh.model.mesh.setSize([b], min(v, _pt_size.get(b[1], 1e22)))
                    _pt_size[b[1]] = min(v, _pt_size.get(b[1], 1e22))
        if len(fields) > len(face_lc) * 0 + len(surfaces):
            pass
        fm = gmsh.model.mesh.field.add("Min")
        gmsh.model.mesh.field.setNumbers(fm, "FieldsList", fields)
        gmsh.model.mesh.field.setAsBackgroundMesh(fm)
        gmsh.option.setNumber("Mesh.MeshSizeExtendFromBoundary", 0)
    gmsh.option.setNumber("Mesh.MeshSizeMax", lc_max)

    # ---- 结构化（给了 nx/ny 且每个面都是 4 条直边、无孔）：矩形回归、水平分层等。
    #      水平边分段数 = round(nx * 长度 / 总宽)，竖直边 = round(ny * 长度 / 总高)，共边自动一致。
    def _four_lines(r):
        return (not r.get("holes") and len(r["outer"]) == 4
                and all(edges_by_id[abs(v)]["kind"] == "line" for v in r["outer"]))
    # 线上播种（第 4 步）：几何边 -> 若干 OCC 曲线（被嵌入线等切分时按长度分配段数）
    seeded = {}
    for eid, e in edges_by_id.items():
        cnt, size, bias = e.get("seed_count"), e.get("seed_size"), e.get("seed_bias")
        if not (cnt or size) or not edge_curves.get(eid):
            continue
        cl = {t: gmsh.model.occ.getMass(1, t) for t in edge_curves[eid]}
        L = sum(cl.values())
        a = pts_by_id[e["start"]]
        for t, lt in cl.items():
            n = max(1, round(int(cnt) * lt / L)) if cnt else max(1, math.ceil(lt / float(size) - 1e-9))
            coef = float(bias or 1.0)
            x0, y0, _ = curve_samples[t][0]
            x1, y1, _ = curve_samples[t][-1]
            # 曲线方向与几何边相反时公比取倒数，保证“沿几何边起点→终点”的语义
            if math.hypot(x1 - a["x"], y1 - a["y"]) < math.hypot(x0 - a["x"], y0 - a["y"]):
                coef = 1.0 / coef
            seeded[t] = (n, coef)
    seeded_surf = {t for t in surfaces
                   if any(b[1] in seeded for b in gmsh.model.getBoundary([(2, t)], combined=False, oriented=False))}

    if nx and ny and all(_four_lines(r) for r in regions) and len(surfaces) == len(regions) and not emb and not extra_pts:
        W, H = max(bx1 - bx0, 1e-12), max(by1 - by0, 1e-12)
        for _, t in gmsh.model.getEntities(1):
            (x0, y0, _), (x1, y1, _) = curve_samples[t][0], curve_samples[t][-1]
            if abs(x1 - x0) >= abs(y1 - y0):
                n = max(1, round(int(nx) * abs(x1 - x0) / W))
            else:
                n = max(1, round(int(ny) * abs(y1 - y0) / H))
            gmsh.model.mesh.setTransfiniteCurve(t, n + 1)
        for t in surfaces:
            if t not in seeded_surf:
                gmsh.model.mesh.setTransfiniteSurface(t)
    for t, (n, coef) in seeded.items():
        gmsh.model.mesh.setTransfiniteCurve(t, n + 1, "Progression", coef)

    # 按面单元类型（第 4 步）：quad = recombine，tri = 三角形；可混合
    tri_surf = {t for t in surfaces if face_tri(owner[t])}
    if not tri_surf:
        for t in surfaces:
            gmsh.model.mesh.setRecombine(2, t)
        gmsh.option.setNumber("Mesh.RecombineAll", 1)
        gmsh.option.setNumber("Mesh.Algorithm", 8)
    elif len(tri_surf) == len(surfaces):
        gmsh.option.setNumber("Mesh.Algorithm", 6)
    else:
        gmsh.option.setNumber("Mesh.RecombineAll", 0)
        gmsh.option.setNumber("Mesh.Algorithm", 8)
        for t in surfaces:
            if t in tri_surf:
                gmsh.model.mesh.setAlgorithm(2, t, 6)
            else:
                gmsh.model.mesh.setRecombine(2, t)

    # ---- physical groups = 几何稳定 ID
    rnames = {r["id"]: r["name"] for r in regions}
    for rid in sorted(set(owner.values())):
        gmsh.model.addPhysicalGroup(2, [t for t in surfaces if owner[t] == rid], rid, name=f"R{rid}:{rnames[rid]}")
    for eid, cs in edge_curves.items():
        if cs:
            gmsh.model.addPhysicalGroup(1, cs, eid, name=f"E{eid}")
    for pid, t in point_ent.items():
        gmsh.model.addPhysicalGroup(0, [t], pid, name=f"P{pid}")

    gmsh.model.mesh.generate(2)
    gmsh.model.mesh.removeDuplicateNodes()
    gmsh.model.mesh.renumberNodes()
    gmsh.model.mesh.renumberElements()

    MESH_DIR.mkdir(parents=True, exist_ok=True)
    msh = MESH_DIR / "model.msh"
    gmsh.write(str(msh))

    def order_edge_nodes(eid, tags, coord):
        """边上的网格节点按几何起点沿链排序。Gmsh 物理组顺序不能直接当相邻边段。"""
        pts = [(int(tags[i]), float(coord[3 * i]), float(coord[3 * i + 1])) for i in range(len(tags))]
        e = edges_by_id.get(eid)
        if e is None or len(pts) <= 2:
            return [p[0] for p in pts]
        a = pts_by_id[e["start"]]
        sx, sy = float(a["x"]), float(a["y"])
        used = [False] * len(pts)
        cur = min(range(len(pts)), key=lambda i: (pts[i][1] - sx) ** 2 + (pts[i][2] - sy) ** 2)
        order = []
        while len(order) < len(pts):
            order.append(cur)
            used[cur] = True
            cx, cy = pts[cur][1], pts[cur][2]
            best, bestd = None, None
            for i, p in enumerate(pts):
                if used[i]:
                    continue
                d2 = (p[1] - cx) ** 2 + (p[2] - cy) ** 2
                if bestd is None or d2 < bestd:
                    bestd, best = d2, i
            if best is None:
                break
            cur = best
        return [pts[i][0] for i in order]

    emap = {"points": {}, "edges": {}, "regions": {}, "surface_region": {str(t): owner[t] for t in surfaces}}
    for d, tag in gmsh.model.getPhysicalGroups():
        tags, coord = gmsh.model.mesh.getNodesForPhysicalGroup(d, tag)
        if d == 1:
            nodes = order_edge_nodes(int(tag), tags, coord)
        else:
            nodes = [int(v) for v in tags]
        emap[{0: "points", 1: "edges", 2: "regions"}[d]][str(tag)] = nodes
    (MESH_DIR / "entity_map.json").write_text(json.dumps(emap), encoding="utf-8")
    nn = len(gmsh.model.mesh.getNodes()[0])
    gmsh.finalize()
    log(f"[mesh] OCC fragments: regions={len(regions)} surfaces={len(surfaces)} nodes={nn} "
        f"type={'mixed' if 0 < len(tri_surf) < len(surfaces) else ('tri' if tri_surf else 'quad(recombine)')} "
        f"seeded_curves={len(seeded)} embedded={len(emb)} -> {msh}")
    return msh



def main():
    msh = build_mesh()
    print(f'[mesh-only] done -> {msh}', flush=True)


if __name__ == '__main__':
    main()
