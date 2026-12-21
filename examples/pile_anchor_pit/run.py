# -*- coding: utf-8 -*-
"""桩锚支护基坑施工阶段验证算例 — 当前程序（OpenStrata2D.exe 剖分 + C# Tcl + OpenSees.exe）。

工程背景（多层土深基坑，两道预应力锚杆）：
  - 计算域：宽 30 m (x∈[0,30]) × 深 20 m (y∈[-20,0])；基坑半宽 8 m，开挖深 6 m（三层：-2/-4/-6 m）
  - 四层土：杂填土(0~-3 m) / 粉质黏土(-3~-8 m) / 中砂(-8~-14 m) / 强风化岩(-14~-20 m)
  - 支护桩：x=8 m，桩长 14 m（嵌固 8 m），C30 灌注桩 D=0.8 m @ 1.2 m
  - 预应力锚杆：2 道（标高 -1.5 m / -3.5 m），倾角 15°，总长 15 m（自由段 5 m + 锚固段 10 m），
    钢绞线 E=195 GPa、A=5.6e-4 m²、间距 1.5 m，锁定预拉力 75 kN/根（50 kN/m）
  - 坑外超载：q = 20 kPa（x∈[9,19], y=0）
  - 施工阶段（8 步，K0 初始地应力）：
    0 初始地应力 → 1 激活围护桩 → 2 坑外超载 → 3 开挖-2m → 4 第一道锚杆+预加力
    → 5 开挖-4m → 6 第二道锚杆+预加力 → 7 开挖-6m

对照验证体系：
  1. pile_anchor_mc     : MC 摩尔-库仑多层土 + 桩锚支护（主算例）
  2. cantilever_mc_ref  : MC 同条件无锚杆悬臂桩对照（检验锚杆限位与减弯效应）
  3. pile_anchor_hs     : HS 硬化土多层土 + 桩锚支护（检验卸载回弹与沉降槽差异）

运行：
  .\\.venv\\Scripts\\python.exe examples\\pile_anchor_pit\\run.py
"""
from __future__ import annotations

import argparse
import json
import math
import shutil
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "examples"))
from product_solve import solve_params  # noqa: E402

HERE = Path(__file__).resolve().parent
OUT = HERE / "out"
G = 9.81

# 几何与结构参数
X_WALL = 8.0
X_RIGHT = 30.0
Y_BOT = -20.0
H_EXC = 6.0

# 灌注桩 D=0.8 m @ 1.2 m（平面应变每延米等效）
PILE_D = 0.8
PILE_SPACING = 1.2
E_PILE = 30.0e9
A_PILE = math.pi * (PILE_D / 2.0) ** 2 / PILE_SPACING
I_PILE = math.pi * PILE_D ** 4 / 64.0 / PILE_SPACING

# 预应力锚杆：倾角 15°，总长 15 m，自由段 5 m，间距 1.5 m，锁定预拉力 75 kN/根（50 kN/m，契合 6 m 黏土基坑主动土压力量级）
ANCHOR_ANGLE_DEG = 15.0
ANCHOR_TOTAL_L = 15.0
ANCHOR_FREE_L = 5.0
ANCHOR_SPACING = 1.5
E_ANCHOR = 195.0e9
A_ANCHOR_SINGLE = 5.6e-4
PRESTRESS_SINGLE = 75.0e3                 # N / 根
PRESTRESS_PER_M = PRESTRESS_SINGLE / ANCHOR_SPACING  # 50000 N/m

Q_SUR = 20.0e3  # Pa 坑外局部施工条形超载（x∈[9, 19] m，距坑边 1 m、宽 10 m）
X_SUR0, X_SUR1 = 9.0, 19.0


class Geo:
    def __init__(self):
        self.P: dict[int, tuple[float, float]] = {}
        self.E: dict[int, tuple[int, int]] = {}
        self._pk: dict[tuple[float, float], int] = {}
        self._ek: dict[tuple[int, int], int] = {}

    def pt(self, x: float, y: float) -> int:
        k = (round(x, 6), round(y, 6))
        if k not in self._pk:
            i = len(self.P) + 1
            self.P[i] = (round(x, 6), round(y, 6))
            self._pk[k] = i
        return self._pk[k]

    def edge(self, a: tuple[float, float], b: tuple[float, float]) -> int:
        ia, ib = self.pt(*a), self.pt(*b)
        k = (ia, ib) if ia < ib else (ib, ia)
        if k not in self._ek:
            i = len(self.E) + 1
            self.E[i] = (ia, ib)
            self._ek[k] = i
        return self._ek[k]

    def poly(self, pts: list[tuple[float, float]]) -> list[int]:
        return [self.edge(pts[i], pts[(i + 1) % len(pts)]) for i in range(len(pts))]

    def e(self, a: tuple[float, float], b: tuple[float, float]) -> int:
        ia, ib = self.pt(*a), self.pt(*b)
        k = (ia, ib) if ia < ib else (ib, ia)
        return self._ek[k]

    def edges_on(self, x0: float, y0: float, x1: float, y1: float) -> list[int]:
        out = []
        L = math.hypot(x1 - x0, y1 - y0) or 1.0
        for i, (a, b) in self.E.items():
            okk = True
            for q in (a, b):
                x, y = self.P[q]
                cr = (x1 - x0) * (y - y0) - (y1 - y0) * (x - x0)
                tt = ((x - x0) * (x1 - x0) + (y - y0) * (y1 - y0)) / (L * L)
                okk = okk and abs(cr) < 1e-5 * L and -1e-6 <= tt <= 1.0 + 1e-6
            if okk:
                out.append(i)
        # 按从起点到终点的顺序排序
        def mid_t(eid: int) -> float:
            pa, pb = self.P[self.E[eid][0]], self.P[self.E[eid][1]]
            mx, my = 0.5 * (pa[0] + pb[0]), 0.5 * (pa[1] + pb[1])
            return ((mx - x0) * (x1 - x0) + (my - y0) * (y1 - y0)) / (L * L)

        out.sort(key=mid_t)
        return out


def mc_mat(i: int, name: str, E: float, nu: float, rho: float, c: float, phi: float, psi: float = 0.0, k0=None):
    return {
        "id": i, "name": name, "type": "MohrCoulomb",
        "E": E, "nu": nu, "rho": rho, "c": c, "phi": phi, "psi": psi, "k0": k0,
    }


def hs_mat(i: int, name: str, E50: float, nu: float, rho: float, c: float, phi: float, psi: float = 0.0, k0=None):
    Eur = 3.0 * E50
    return {
        "id": i, "name": name, "type": "HardeningSoil",
        "E": Eur, "nu": nu, "rho": rho, "c": c, "phi": phi, "psi": psi, "k0": k0,
        "E50": E50, "Eoed": E50, "Eur": Eur, "m": 0.5,
        "pref": 1.0e5, "K0nc": k0, "Rf": 0.9, "Ei": Eur,
        "alpha": 0.0, "Hpp": 0.0, "gamma07": 1.0e-4,
        "G0": Eur / (2.0 * (1.0 + nu)) * 1.05,
    }


def reg(i: int, name: str, outer: list[int], m: int, group: str | None = None):
    return {
        "id": i, "name": name, "outer": list(outer), "holes": [], "material_id": m,
        "geom_type": "polygon", "x0": None, "y0": None, "width": None, "height": None,
        "polygon": None, "water_table_y": None, "mesh_lc": None, "element_type": None,
        "mesh_group": group,
    }


def load(i: int, name: str, typ: str, case: int = 1, target: str = "*", **kw):
    d = {
        "id": i, "name": name, "type": typ, "case_id": case, "target": target,
        "gx": None, "gy": None, "q1": None, "q2": None, "direction": "normal",
        "dx": None, "dy": None, "fx": None, "fy": None, "kh": None, "kv": None,
        "water_y": None, "gamma_w": None, "mz": None,
    }
    d.update(kw)
    return d


def con(i: int, name: str, target: str, typ: str, box=None):
    return {
        "id": i, "name": name, "target": target, "type": typ,
        "ux": None, "uy": None, "kx": None, "ky": None, "case_id": None, "box": box,
    }


def stage(i: int, name: str, seq: int, items=(), reset: bool = False, steps: int | None = None):
    return {
        "id": i, "name": name, "seq": seq, "reset_disp": reset, "water_y": None, "steps": steps,
        "items": [
            {"kind": k, "target_id": t, "target_name": n, "action": a, "value": v}
            for k, t, n, a, v in items
        ],
    }


def build(*, soil: str = "mc", with_anchors: bool = True, lc: float = 1.5) -> dict:
    """组装 4 层土 + 围护桩 + 两道预应力锚杆的 8 阶段施工参数。"""
    g = Geo()
    xw, xr = X_WALL, X_RIGHT
    rad = math.radians(ANCHOR_ANGLE_DEG)
    ca, sa = math.cos(rad), math.sin(rad)

    # 两道锚杆关键点：锚头(H)、自由段端(F)、锚固段端(T)
    h1 = (xw, -1.5)
    f1 = (xw + ANCHOR_FREE_L * ca, -1.5 - ANCHOR_FREE_L * sa)
    # 锚杆 1 锚固段穿过 y=-3.0 分层界面的交点
    x1_cross = (xw + 1.5 / math.tan(rad), -3.0)
    t1 = (xw + ANCHOR_TOTAL_L * ca, -1.5 - ANCHOR_TOTAL_L * sa)

    h2 = (xw, -3.5)
    f2 = (xw + ANCHOR_FREE_L * ca, -3.5 - ANCHOR_FREE_L * sa)
    t2 = (xw + ANCHOR_TOTAL_L * ca, -3.5 - ANCHOR_TOTAL_L * sa)

    # 先按从上到下、从锚头到锚底的顺序登记关键点，使每条桩边与锚杆边方向严格一致、无折返
    for py in (0.0, -1.5, -2.0, -3.0, -3.5, -4.0, -6.0, -8.0, -14.0):
        g.pt(xw, py)
    for qp in (f1, x1_cross, t1, f2, t2):
        g.pt(*qp)

    # 10 个共点无重叠区域（保证与桩线、土层界面、锚杆穿层点完全共节点）
    R = [
        # 坑内开挖区（x∈[0,8]）
        reg(1, "exc1", g.poly([(0, -2), (xw, -2), h1, (xw, 0), (0, 0)]), 1, group="exc1"),
        reg(2, "exc2_fill", g.poly([(0, -3), (xw, -3), (xw, -2), (0, -2)]), 1, group="exc2"),
        reg(3, "exc2_clay", g.poly([(0, -4), (xw, -4), h2, (xw, -3), (0, -3)]), 2, group="exc2"),
        reg(4, "exc3", g.poly([(0, -6), (xw, -6), (xw, -4), (0, -4)]), 2, group="exc3"),
        # 坑内保留土
        reg(5, "pit_clay_keep", g.poly([(0, -8), (xw, -8), (xw, -6), (0, -6)]), 2),
        reg(6, "pit_sand_keep", g.poly([(0, -14), (xw, -14), (xw, -8), (0, -8)]), 3),
        # 坑外保留土（x∈[8,30]）；地表在 x=9、x=19 分段以便施加局部施工超载
        reg(7, "right_fill", g.poly([(xw, -3), x1_cross, (xr, -3), (xr, 0), (X_SUR1, 0), (X_SUR0, 0), (xw, 0), h1, (xw, -2)]), 1),
        reg(8, "right_clay", g.poly([(xw, -8), (xr, -8), (xr, -3), x1_cross, (xw, -3), h2, (xw, -4), (xw, -6)]), 2),
        reg(9, "right_sand", g.poly([(xw, -14), (xr, -14), (xr, -8), (xw, -8)]), 3),
        # 底部持力层（强风化岩，全宽连续）
        reg(10, "rock_base", g.poly([(0, Y_BOT), (xr, Y_BOT), (xr, -14), (xw, -14), (0, -14)]), 4),
    ]

    # 锚杆边：自由段只连端点，锚固段作为嵌入线与土体共节点
    e_a1_free = g.edge(h1, f1)
    e_a1_bond_a = g.edge(f1, x1_cross)
    e_a1_bond_b = g.edge(x1_cross, t1)
    e_a2_free = g.edge(h2, f2)
    e_a2_bond = g.edge(f2, t2)

    if soil == "hs":
        mats = [
            hs_mat(1, "杂填土-HS", E50=8e6, nu=0.32, rho=1800.0, c=10e3, phi=15.0),
            hs_mat(2, "粉质黏土-HS", E50=20e6, nu=0.33, rho=1900.0, c=25e3, phi=20.0),
            hs_mat(3, "中砂-HS", E50=40e6, nu=0.30, rho=2000.0, c=2e3, phi=32.0),
            hs_mat(4, "强风化岩-HS", E50=120e6, nu=0.26, rho=2200.0, c=80e3, phi=35.0, k0=0.45),
        ]
    else:
        mats = [
            mc_mat(1, "杂填土-MC", E=8e6, nu=0.32, rho=1800.0, c=10e3, phi=15.0),
            mc_mat(2, "粉质黏土-MC", E=20e6, nu=0.33, rho=1900.0, c=25e3, phi=20.0),
            mc_mat(3, "中砂-MC", E=40e6, nu=0.30, rho=2000.0, c=2e3, phi=32.0),
            mc_mat(4, "强风化岩-MC", E=120e6, nu=0.26, rho=2200.0, c=80e3, phi=35.0, k0=0.45),
        ]

    cons = [
        con(1, "底边固定", "BOX", "fixed", [-1.0, Y_BOT - 0.01, xr + 1.0, Y_BOT + 0.01]),
        con(2, "左边法向约束", "BOX", "fix_ux", [-0.01, Y_BOT - 1.0, 0.01, 1.0]),
        con(3, "右边法向约束", "BOX", "fix_ux", [xr - 0.01, Y_BOT - 1.0, xr + 0.01, 1.0]),
    ]

    pile_edges = g.edges_on(xw, 0.0, xw, -14.0)
    structs = [
        {
            "id": 1, "name": "支护桩_D0.8@1.2", "type": "pile", "element": "beam",
            "E": E_PILE, "D": PILE_D, "A": A_PILE, "I": I_PILE, "spacing": PILE_SPACING,
            "edges": pile_edges, "chain": None, "prestress": 0.0, "bond": [], "k": None,
            "interface": "bonded", "fix_start": "free", "fix_end": "free", "group": None,
        },
    ]
    embedded = []
    if with_anchors:
        structs.extend([
            {
                "id": 2, "name": "锚杆1(-1.5m)", "type": "anchor", "element": "truss",
                "E": E_ANCHOR, "A": A_ANCHOR_SINGLE, "I": 0.0, "spacing": ANCHOR_SPACING,
                "free_length": ANCHOR_FREE_L, "prestress": PRESTRESS_SINGLE,
                "edges": [e_a1_free], "bond": [e_a1_bond_a, e_a1_bond_b],
                "chain": None, "k": None, "interface": "bonded",
                "fix_start": "free", "fix_end": "free", "group": None,
            },
            {
                "id": 3, "name": "锚杆2(-3.5m)", "type": "anchor", "element": "truss",
                "E": E_ANCHOR, "A": A_ANCHOR_SINGLE, "I": 0.0, "spacing": ANCHOR_SPACING,
                "free_length": ANCHOR_FREE_L, "prestress": PRESTRESS_SINGLE,
                "edges": [e_a2_free], "bond": [e_a2_bond],
                "chain": None, "k": None, "interface": "bonded",
                "fix_start": "free", "fix_end": "free", "group": None,
            },
        ])
        embedded.extend([
            {"id": 1, "edge_id": e_a1_bond_a, "region_id": 7, "kind": "anchor"},
            {"id": 2, "edge_id": e_a1_bond_b, "region_id": 8, "kind": "anchor"},
            {"id": 3, "edge_id": e_a2_bond, "region_id": 8, "kind": "anchor"},
        ])

    # HS 子步数：适当加密以保持 Newton 稳健收敛；MC 使用默认 50 或显式 20 步
    st_exc = 6 if soil == "hs" else 20
    st_act = 4 if soil == "hs" else 10

    stage_list = [
        stage(1, "初始地应力", 0, reset=True, steps=1),
        stage(2, "激活围护桩", 1, [("struct", 1, None, "activate", None)], steps=st_act),
        stage(3, "坑外超载", 2, [("load", 2, None, "activate", None)], steps=st_act),
        stage(4, "第一层开挖至-2m", 3, [("region", 1, None, "deactivate", None)], steps=st_exc),
    ]
    if with_anchors:
        stage_list.append(
            stage(5, "第一道锚杆+预加力", 4, [("struct", 2, None, "activate", PRESTRESS_PER_M)], steps=st_act)
        )
        stage_list.append(
            stage(6, "第二层开挖至-4m", 5, [
                ("region", 2, None, "deactivate", None),
                ("region", 3, None, "deactivate", None),
            ], steps=st_exc)
        )
        stage_list.append(
            stage(7, "第二道锚杆+预加力", 6, [("struct", 3, None, "activate", PRESTRESS_PER_M)], steps=st_act)
        )
        stage_list.append(
            stage(8, "第三层开挖至-6m", 7, [("region", 4, None, "deactivate", None)], steps=st_exc)
        )
    else:
        stage_list.append(
            stage(5, "第二层开挖至-4m", 4, [
                ("region", 2, None, "deactivate", None),
                ("region", 3, None, "deactivate", None),
            ], steps=st_exc)
        )
        stage_list.append(
            stage(6, "第三层开挖至-6m", 5, [("region", 4, None, "deactivate", None)], steps=st_exc)
        )

    top_edges = {
        g.e((0, 0), (xw, 0)),
        g.e((xw, 0), (X_SUR0, 0)),
        g.e((X_SUR0, 0), (X_SUR1, 0)),
        g.e((X_SUR1, 0), (xr, 0)),
    }
    return {
        "g": G,
        "materials": mats,
        "regions": R,
        "boundaries": [],
        "loads": [
            load(1, "自重", "gravity", case=1, target="*", gy=-G),
            load(2, "坑外条形超载20kPa", "edge_pressure", case=2, target=f"E{g.e((X_SUR0, 0), (X_SUR1, 0))}", q1=Q_SUR, q2=Q_SUR),
        ],
        "constraints": cons,
        "cases": [{"id": 1, "name": "自重", "stage": 1}, {"id": 2, "name": "超载", "stage": 1}],
        "combos": [],
        "solve_target": "all",
        "mesh": {"lc": lc, "nx": None, "ny": None, "element_type": "quad"},
        "points": [{"id": i, "x": x, "y": y} for i, (x, y) in g.P.items()],
        "edges": [
            {
                "id": i, "kind": "line", "start": a, "end": b,
                "cx": None, "cy": None, "name": None,
                "seed_count": None,
                "seed_size": 0.7 if i in top_edges else None,
                "seed_bias": None,
            }
            for i, (a, b) in g.E.items()
        ],
        "embedded_lines": embedded,
        "structs": structs,
        "refinements": [],
        "analysis": "staged",
        "stages": {"init": {"method": "k0"}, "list": stage_list},
    }


def nearest_node(nodes: dict[int, list[float]], disp: dict[int, list[float]], x: float, y: float) -> int:
    return min(
        (nid for nid in disp if nid in nodes),
        key=lambda nid: (nodes[nid][0] - x) ** 2 + (nodes[nid][1] - y) ** 2,
    )


def theory_sigma_v(y: float) -> float:
    """给定标高 y (<=0) 处的理论竖向有效自重应力（Pa，压为正）。"""
    layers = [
        (0.0, -3.0, 1800.0),
        (-3.0, -8.0, 1900.0),
        (-8.0, -14.0, 2000.0),
        (-14.0, -20.0, 2200.0),
    ]
    sv = 0.0
    for y_top, y_bot, rho in layers:
        if y >= y_top:
            continue
        dz = y_top - max(y, y_bot)
        if dz > 0:
            sv += rho * G * dz
    return sv


def summarize_case(work_dir: Path) -> dict:
    """解析 post.json，提取各阶段位移、沉降、隆起、桩内力、锚杆轴力与 K0 应力校核。"""
    po = json.loads((work_dir / "results" / "post.json").read_text(encoding="utf-8-sig"))
    nodes = {int(k): v for k, v in po["nodes"].items()}
    elements = {int(c[0]): c[1] for c in (po.get("cells") or [])}
    stages_meta = sorted(po.get("stages") or [], key=lambda s: s["index"])

    # 阶段 0 K0 应力校核
    k0_check = {}
    if stages_meta:
        t0 = po["targets"][stages_meta[0]["target"]]
        disp0 = {int(k): v for k, v in t0["disp"].items()}
        max_u0 = max((math.hypot(v[0], v[1]) for v in disp0.values()), default=0.0) * 1000.0
        rel_errs = []
        for eid_str, gps in (t0.get("gp") or {}).items():
            eid = int(eid_str)
            if eid not in elements or not gps:
                continue
            conn = elements[eid]
            cy = sum(nodes[n][1] for n in conn if n in nodes) / len(conn)
            sv_th = theory_sigma_v(cy)
            if sv_th < 1e3:
                continue
            # post.json gp 条目格式为 [x, y, sxx, syy, sxy, ...]（拉正，故竖向压应力为 -pt[3]）
            syy_fe = -sum(pt[3] for pt in gps if len(pt) >= 4) / len(gps)
            rel_errs.append(abs(syy_fe - sv_th) / sv_th)
        k0_check = {
            "stage0_max_disp_mm": round(max_u0, 6),
            "k0_sv_max_rel_err": round(max(rel_errs), 4) if rel_errs else None,
            "k0_sv_mean_rel_err": round(sum(rel_errs) / len(rel_errs), 4) if rel_errs else None,
        }

    rows = []
    for st in stages_meta:
        idx = st["index"]
        name = st["name"]
        tgt = po["targets"][st["target"]]
        disp = {int(k): v for k, v in tgt["disp"].items()}

        n_top = nearest_node(nodes, disp, X_WALL, 0.0)
        n_h1 = nearest_node(nodes, disp, X_WALL, -1.5)
        n_h2 = nearest_node(nodes, disp, X_WALL, -3.5)
        n_mid = nearest_node(nodes, disp, X_WALL, -6.0)
        n_tip = nearest_node(nodes, disp, X_WALL, -14.0)

        # 整根桩身节点（x≈8, y∈[-14,0]）最大向坑内（-x）位移
        pile_nodes = [
            nid for nid in disp
            if nid in nodes and abs(nodes[nid][0] - X_WALL) < 0.05 and -14.05 <= nodes[nid][1] <= 0.05
        ]
        pile_ux_min_mm = min((disp[nid][0] * 1000.0 for nid in pile_nodes), default=0.0)
        pile_ux_max_abs_mm = max((abs(disp[nid][0]) * 1000.0 for nid in pile_nodes), default=0.0)

        # 坑外地表沉降（y≈0, x>8）
        surf = [
            (nodes[nid][0], disp[nid][1] * 1000.0)
            for nid in disp
            if nid in nodes and abs(nodes[nid][1]) < 0.05 and nodes[nid][0] > X_WALL + 0.05
        ]
        surf_min = min(surf, key=lambda kv: kv[1]) if surf else (None, 0.0)

        # 坑底隆起（y≈-6, x<8）
        pit_bot = [
            disp[nid][1] * 1000.0
            for nid in disp
            if nid in nodes and abs(nodes[nid][1] + 6.0) < 0.05 and nodes[nid][0] < X_WALL - 0.05
        ]
        pit_heave_mm = max(pit_bot) if pit_bot else 0.0

        # 结构内力：桩最大弯矩 |M|max (kN·m/m)、桩顶自由端弯矩 |M(0)|、锚杆自由段/锚固段轴力 (kN/m)
        pile_m_max = 0.0
        pile_top_m = 0.0
        anchor_n: dict[str, float] = {}
        anchor_bond_tip: dict[str, float] = {}
        for m in tgt.get("structs") or []:
            mtype = (m.get("type") or "").lower()
            mname = m.get("name") or f"S{m.get('id')}"
            if mtype in ("pile", "wall", "beam"):
                for pe in m.get("post_elements") or []:
                    loc = pe.get("local") or []
                    if len(loc) >= 6:
                        pile_m_max = max(pile_m_max, abs(loc[2]) / 1e3, abs(loc[5]) / 1e3)
                        if abs(pe.get("yi", -999.0)) < 1e-3:
                            pile_top_m = max(pile_top_m, abs(loc[2]) / 1e3)
                        if abs(pe.get("yj", -999.0)) < 1e-3:
                            pile_top_m = max(pile_top_m, abs(loc[5]) / 1e3)
            elif mtype == "anchor":
                # 首个单元是锚杆自由段；OpenSees Truss localForce = [-N, 0, +N, 0]（拉为正）
                bond_tags = {pe.get("tag") for pe in (m.get("post_elements") or []) if pe.get("bond")}
                free_forces = []
                bond_forces = []
                for pe in m.get("post_elements") or []:
                    loc = pe.get("local") or []
                    if len(loc) < 3:
                        continue
                    if pe.get("bond"):
                        bond_forces.append(loc[2] / 1e3)
                    elif pe.get("tag") not in bond_tags:
                        free_forces.append(loc[2] / 1e3)
                if free_forces:
                    anchor_n[mname] = round(free_forces[0], 2)
                if bond_forces:
                    anchor_bond_tip[mname] = round(bond_forces[-1], 2)

        rows.append({
            "index": idx,
            "name": name,
            "pile_top_ux_mm": round(disp[n_top][0] * 1000.0, 2),
            "pile_h1_ux_mm": round(disp[n_h1][0] * 1000.0, 2),
            "pile_h2_ux_mm": round(disp[n_h2][0] * 1000.0, 2),
            "pile_exc6_ux_mm": round(disp[n_mid][0] * 1000.0, 2),
            "pile_tip_ux_mm": round(disp[n_tip][0] * 1000.0, 2),
            "pile_inward_max_mm": round(-pile_ux_min_mm, 2),
            "pile_abs_ux_max_mm": round(pile_ux_max_abs_mm, 2),
            "surf_settle_max_mm": round(surf_min[1], 2),
            "surf_settle_x_m": round(surf_min[0], 2) if surf_min[0] is not None else None,
            "pit_heave_mm": round(pit_heave_mm, 2),
            "pile_M_max_kNm_m": round(pile_m_max, 2),
            "pile_top_M_kNm_m": round(pile_top_m, 3),
            "anchor_N_kN_m": anchor_n,
            "anchor_bond_tip_N_kN_m": anchor_bond_tip,
        })

    return {
        "n_nodes": len(nodes),
        "n_elements": len(elements),
        "k0_check": k0_check,
        "stages": rows,
    }


def run_one(tag: str, params: dict, timeout: float = 900) -> dict:
    d = OUT / tag
    if d.exists():
        shutil.rmtree(d)
    t0 = time.time()
    rc, text, d = solve_params(params, d, timeout=timeout)
    dt = round(time.time() - t0, 2)
    print(f"[{tag}] rc={rc} dt={dt}s", flush=True)
    if rc != 0:
        print(text[-2500:], flush=True)
        return {"tag": tag, "ok": False, "rc": rc, "elapsed_s": dt, "tail": text[-1500:]}
    summary = summarize_case(d)
    summary.update({"tag": tag, "ok": True, "rc": rc, "elapsed_s": dt, "dir": str(d)})
    return summary


def write_report(cases: dict[str, dict], checks: dict[str, bool], passed: bool) -> None:
    res_dir = HERE / "results"
    res_dir.mkdir(parents=True, exist_ok=True)
    (res_dir / "compare.json").write_text(
        json.dumps({"pass": passed, "checks": checks, "cases": cases}, indent=2, ensure_ascii=False),
        encoding="utf-8",
    )

    lines = [
        "# 桩锚支护基坑施工阶段验证报告",
        "",
        "## 1. 算例概况",
        "- **求解链路**：`OpenStrata2D.exe --params --mesh --solve`（Gmsh 剖分 + C# Tcl + OpenSees.exe + MohrCoulomb/HardeningSoil 插件）",
        "- **几何与开挖**：计算域 30 m × 20 m，坑半宽 8 m，分 3 层开挖至 -6 m；支护桩 D=0.8 m @ 1.2 m（桩长 14 m，嵌固 8 m）",
        "- **四层土**：杂填土(0~-3 m) / 粉质黏土(-3~-8 m) / 中砂(-8~-14 m) / 强风化岩(-14~-20 m)，K0 初始地应力，坑外条形超载 20 kPa (x∈[9,19] m)",
        "- **两道预应力锚杆**：标高 -1.5 m / -3.5 m，倾角 15°，自由段 5 m + 锚固段 10 m，间距 1.5 m，锁定预拉力 75 kN/根（50.0 kN/m）",
        "",
    ]

    for tag, title in [
        ("pile_anchor_mc", "2.1 桩锚支护（MC 摩尔-库仑）逐阶段结果"),
        ("cantilever_mc_ref", "2.2 无锚杆悬臂桩对照（MC 摩尔-库仑）逐阶段结果"),
        ("pile_anchor_hs", "2.3 桩锚支护（HS 硬化土）逐阶段结果"),
    ]:
        c = cases.get(tag)
        if not c or not c.get("ok"):
            lines.append(f"## {title}\n- 求解失败：rc={c.get('rc') if c else '?'}\n")
            continue
        k0 = c["k0_check"]
        lines.append(f"## {title}")
        lines.append(
            f"- 网格：{c['n_nodes']} 节点，{c['n_elements']} 单元；耗时 {c['elapsed_s']} s；"
            f"阶段0 K0 位移={k0.get('stage0_max_disp_mm')} mm，σv 理论平均误差={(k0.get('k0_sv_mean_rel_err') or 0)*100:.2f}%"
        )
        lines.append("")
        lines.append("| 步 | 阶段 | 桩顶 Ux (mm) | 桩最大向坑内 Ux (mm) | 坑外最大沉降 (mm) | 坑底隆起 (mm) | 桩 |M|max (kN·m/m) | 锚杆自由段轴力 (kN/m) |")
        lines.append("|---:|---|---:|---:|---:|---:|---:|---|")
        for r in c["stages"]:
            an = ", ".join(f"{k}:{v:.1f}" for k, v in r["anchor_N_kN_m"].items()) or "—"
            lines.append(
                f"| {r['index']} | {r['name']} | {r['pile_top_ux_mm']:.2f} | {r['pile_inward_max_mm']:.2f} | "
                f"{r['surf_settle_max_mm']:.2f} (@x={r['surf_settle_x_m']}) | {r['pit_heave_mm']:.2f} | "
                f"{r['pile_M_max_kNm_m']:.1f} | {an} |"
            )
        lines.append("")

    # 末阶段对比汇总
    lines.append("## 3. 末阶段（开挖至 -6 m）关键指标对照")
    lines.append("")
    lines.append("| 工况 | 桩顶 Ux (mm) | 桩最大向坑内 Ux (mm) | 坑外最大沉降 (mm) | 坑底隆起 (mm) | 桩 |M|max (kN·m/m) |")
    lines.append("|---|---:|---:|---:|---:|---:|")
    for tag, label in [
        ("cantilever_mc_ref", "MC 悬臂桩（无锚杆对照）"),
        ("pile_anchor_mc", "MC 桩锚支护（两道预应力锚杆）"),
        ("pile_anchor_hs", "HS 桩锚支护（两道预应力锚杆）"),
    ]:
        c = cases.get(tag)
        if not c or not c.get("ok"):
            continue
        f = c["stages"][-1]
        lines.append(
            f"| {label} | {f['pile_top_ux_mm']:.2f} | {f['pile_inward_max_mm']:.2f} | "
            f"{f['surf_settle_max_mm']:.2f} | {f['pit_heave_mm']:.2f} | {f['pile_M_max_kNm_m']:.1f} |"
        )
    lines.append("")

    lines.append("## 4. 工程力学核验结论")
    for k, v in checks.items():
        lines.append(f"- `{'PASS' if v else 'FAIL'}` {k}")
    lines.append("")
    lines.append(f"**总评：{'通过 (PASS)' if passed else '未通过 (FAIL)'}**")
    (res_dir / "theory_vs_fe.md").write_text("\n".join(lines), encoding="utf-8")
    (res_dir / ("FAIL" if passed else "PASS")).unlink(missing_ok=True)
    (res_dir / ("PASS" if passed else "FAIL")).write_text("ok\n" if passed else "fail\n", encoding="utf-8")


def main() -> int:
    ap = argparse.ArgumentParser(description="桩锚支护基坑施工阶段验证")
    ap.add_argument("--lc", type=float, default=1.5, help="全局网格尺寸 (m)")
    ap.add_argument("--only", choices=["all", "mc", "hs"], default="all")
    args = ap.parse_args()

    (HERE / "scripts").mkdir(parents=True, exist_ok=True)
    OUT.mkdir(parents=True, exist_ok=True)

    plan = [
        ("pile_anchor_mc", build(soil="mc", with_anchors=True, lc=args.lc)),
        ("cantilever_mc_ref", build(soil="mc", with_anchors=False, lc=args.lc)),
        ("pile_anchor_hs", build(soil="hs", with_anchors=True, lc=args.lc)),
    ]
    if args.only == "mc":
        plan = [x for x in plan if "mc" in x[0]]
    elif args.only == "hs":
        plan = [x for x in plan if "hs" in x[0]]

    cases: dict[str, dict] = {}
    for tag, params in plan:
        (HERE / "scripts" / f"params_{tag}.json").write_text(
            json.dumps(params, indent=2, ensure_ascii=False), encoding="utf-8"
        )
        cases[tag] = run_one(tag, params)

    # 工程物理判据
    checks: dict[str, bool] = {}
    for tag, c in cases.items():
        checks[f"{tag}_solved"] = bool(c.get("ok"))
        if c.get("ok"):
            k0 = c["k0_check"]
            u0 = k0.get("stage0_max_disp_mm")
            sv_err = k0.get("k0_sv_mean_rel_err")
            checks[f"{tag}_k0_zero_disp"] = u0 is not None and u0 < 1e-3
            checks[f"{tag}_k0_sv_within_10pct"] = sv_err is not None and sv_err < 0.10

    mc = cases.get("pile_anchor_mc")
    ref = cases.get("cantilever_mc_ref")
    hs = cases.get("pile_anchor_hs")

    if mc and mc.get("ok"):
        st = mc["stages"]
        # 锚杆 1 预加力（阶段 4）相比开挖 -2 m（阶段 3）在 -1.5 m 处产生回拉
        checks["mc_anchor1_pullback"] = st[4]["pile_h1_ux_mm"] > st[3]["pile_h1_ux_mm"]
        # 锚杆 2 预加力（阶段 6）相比开挖 -4 m（阶段 5）在 -3.5 m 处产生回拉
        checks["mc_anchor2_pullback"] = st[6]["pile_h2_ux_mm"] > st[5]["pile_h2_ux_mm"]
        # 末阶段两道锚杆自由段均处于受拉状态，且锚固段末端轴力显著衰减（< 30% 自由段拉力）
        end_an = st[-1]["anchor_N_kN_m"]
        end_tip = st[-1]["anchor_bond_tip_N_kN_m"]
        checks["mc_anchors_in_tension"] = len(end_an) == 2 and all(v > 30.0 for v in end_an.values())
        checks["mc_anchor_bond_tip_decays"] = (
            len(end_tip) == 2 and all(abs(end_tip[k]) < 0.30 * end_an[k] for k in end_an)
        )
        # 自由桩顶弯矩应归零（无折返重叠梁）
        checks["mc_pile_top_moment_zero"] = st[-1]["pile_top_M_kNm_m"] < 0.5
        # 坑外沉降槽位于桩后合理区间（而非贴在右边界 x=30）
        checks["mc_surface_settlement_down"] = st[-1]["surf_settle_max_mm"] < -1.0
        checks["mc_surface_trough_behind_wall"] = (
            st[-1]["surf_settle_x_m"] is not None and 9.0 <= st[-1]["surf_settle_x_m"] <= 20.0
        )
        checks["mc_pit_bottom_heave_up"] = st[-1]["pit_heave_mm"] > 1.0

    if mc and mc.get("ok") and ref and ref.get("ok"):
        mc_end, ref_end = mc["stages"][-1], ref["stages"][-1]
        # 桩锚支护相比悬臂桩显著减小桩身最大水平位移与最大弯矩
        checks["pile_anchor_reduces_disp_vs_cantilever"] = (
            mc_end["pile_inward_max_mm"] < 0.60 * ref_end["pile_inward_max_mm"]
        )
        checks["pile_anchor_reduces_moment_vs_cantilever"] = (
            mc_end["pile_M_max_kNm_m"] < 0.70 * ref_end["pile_M_max_kNm_m"]
        )

    if hs and hs.get("ok"):
        st = hs["stages"]
        checks["hs_anchor1_pullback"] = st[4]["pile_h1_ux_mm"] > st[3]["pile_h1_ux_mm"]
        checks["hs_anchor2_pullback"] = st[6]["pile_h2_ux_mm"] > st[5]["pile_h2_ux_mm"]
        end_an = st[-1]["anchor_N_kN_m"]
        end_tip = st[-1]["anchor_bond_tip_N_kN_m"]
        checks["hs_anchors_in_tension"] = len(end_an) == 2 and all(v > 30.0 for v in end_an.values())
        checks["hs_anchor_bond_tip_decays"] = (
            len(end_tip) == 2 and all(abs(end_tip[k]) < 0.30 * end_an[k] for k in end_an)
        )
        checks["hs_pile_top_moment_zero"] = st[-1]["pile_top_M_kNm_m"] < 0.5
        if mc and mc.get("ok"):
            # HS 卸载模量 Eur = 3*E50，坑底回弹隆起应明显小于同参数 MC
            checks["hs_heave_less_than_mc"] = st[-1]["pit_heave_mm"] < mc["stages"][-1]["pit_heave_mm"]

    passed = bool(checks) and all(checks.values())
    write_report(cases, checks, passed)
    print(json.dumps({"pass": passed, "checks": checks}, indent=2, ensure_ascii=False), flush=True)
    return 0 if passed else 2


if __name__ == "__main__":
    raise SystemExit(main())
