# -*- coding: utf-8 -*-
"""HS 悬臂桩基坑（施工阶段）— 当前程序（C# 写 Tcl，OpenSees.exe + HardeningSoil.dll）。

用户指定几何（交付 / 端到端视频复用）：
  - 桩：直径 D=1.0 m，间距 s=1.2 m（平面应变等效板）
  - 开挖深度 H_exc=4.0 m，嵌固 H_emb=8.0 m（桩长 L=12.0 m）
  - 土层：上层砂 + 下层粉质黏土，均为 HardeningSoil
  - 结构：桩 = elasticBeamColumn（线弹性一维），无支撑（悬臂）

渗流复用预留（本脚本默认只跑力学 staged；渗流由后续代理/视频录制启用）：
  - 材料字段 k = 渗透系数 (m/s)：砂 1e-4，粉质黏土 5e-8
  - 区域 water_table_y：初始水位 -2.0 m（地面 y=0）
  - 桩身按一维梁理想化 → 不参与渗流连续体（等价“桩身不透水”）；
    后续渗流分析勿给桩线赋透水材料，坑内外水位/水头 BC 挂在土体边上即可。

运行：
  .\\.venv\\Scripts\\python.exe examples\\hs_cantilever_pile\\run.py
  .\\.venv\\Scripts\\python.exe examples\\hs_cantilever_pile\\run.py --no-solve   # 只写出工程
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

# ---------- 用户指定几何 / 结构（勿改名：视频脚本与渗流复用依赖） ----------
PILE_D = 1.0          # m 桩径
PILE_SPACING = 1.2    # m 桩间距
H_EXC = 4.0           # m 开挖深度
H_EMB = 8.0           # m 嵌固深度
PILE_L = H_EXC + H_EMB  # 12 m
X_WALL = 10.0         # m 桩墙线 x
X_RIGHT = 30.0        # m 右边界
Y_TOP = 0.0           # m 地面
Y_BOT = -20.0         # m 底边界（嵌固底以下再留 8 m）
Y_LAYER = -6.0        # m 砂/粉质黏土分界面（上层砂 6 m，下层粉黏至底）
WATER_Y0 = -2.0       # m 初始水位（渗流复用）

# 平面应变等效板（每延米）
A_PILE = math.pi * (PILE_D / 2.0) ** 2 / PILE_SPACING
I_PILE = math.pi * PILE_D ** 4 / 64.0 / PILE_SPACING
E_PILE = 30.0e9  # Pa 混凝土

CASE_META = {
    "name": "hs_cantilever_pile",
    "title_zh": "HS悬臂桩多层土基坑",
    "pile_D_m": PILE_D,
    "pile_spacing_m": PILE_SPACING,
    "H_excavation_m": H_EXC,
    "H_embedment_m": H_EMB,
    "pile_length_m": PILE_L,
    "A_eq_m2_per_m": A_PILE,
    "I_eq_m4_per_m": I_PILE,
    "E_pile_Pa": E_PILE,
    "layers": [
        {"name": "砂", "type": "HardeningSoil", "y_top": Y_TOP, "y_bot": Y_LAYER, "k_m_s": 1.0e-4},
        {"name": "粉质黏土", "type": "HardeningSoil", "y_top": Y_LAYER, "y_bot": Y_BOT, "k_m_s": 5.0e-8},
    ],
    "water_table_y0_m": WATER_Y0,
    "pile_seepage": "impermeable_1d_beam",
    "note_zh": "桩为一维梁，不参与渗流连续体（桩身不透水）；k/水位已写入材料与区域供渗流复用。",
}


class Geo:
    def __init__(self):
        self.P, self.E, self._pk, self._ek = {}, {}, {}, {}

    def pt(self, x, y):
        k = (round(x, 9), round(y, 9))
        if k not in self._pk:
            i = len(self.P) + 1
            self.P[i] = (x, y)
            self._pk[k] = i
        return self._pk[k]

    def edge(self, a, b):
        ia, ib = self.pt(*a), self.pt(*b)
        k = tuple(sorted((ia, ib)))
        if k not in self._ek:
            i = len(self.E) + 1
            self.E[i] = (ia, ib)
            self._ek[k] = i
        return self._ek[k]

    def poly(self, pts):
        return [self.edge(pts[i], pts[(i + 1) % len(pts)]) for i in range(len(pts))]

    def e(self, a, b):
        return self._ek[tuple(sorted((self.pt(*a), self.pt(*b))))]

    def edges_on(self, x0, y0, x1, y1):
        out = []
        for i, (a, b) in self.E.items():
            okk = True
            for q in (a, b):
                x, y = self.P[q]
                L = math.hypot(x1 - x0, y1 - y0) or 1.0
                cr = (x1 - x0) * (y - y0) - (y1 - y0) * (x - x0)
                tt = ((x - x0) * (x1 - x0) + (y - y0) * (y1 - y0)) / L / L
                okk = okk and abs(cr) < 1e-9 and -1e-9 <= tt <= 1 + 1e-9
            if okk:
                out.append(i)
        return out


def hs_mat(i, name, *, E50, Eur, c, phi, psi, rho, nu, k, **extra):
    """HardeningSoil material dict；k=渗透系数 m/s（渗流复用）。"""
    d = {
        "id": i, "name": name, "type": "HardeningSoil",
        "E": Eur, "nu": nu, "rho": rho, "c": c, "phi": phi, "psi": psi,
        "k0": None, "k": k,
        "E50": E50, "Eoed": E50, "Eur": Eur, "m": 0.5,
        "pref": 1.0e5, "K0nc": None, "Rf": 0.9, "Ei": Eur,
        "alpha": 0.0, "Hpp": 0.0, "gamma07": 1.0e-4,
        "G0": Eur / (2.0 * (1.0 + nu)) * 1.05,  # >= Gur = Eur/(2(1+nu))
    }
    d.update(extra)
    return d


def reg(i, name, outer, m, group=None, water_y=WATER_Y0):
    return {
        "id": i, "name": name, "outer": list(outer), "holes": [],
        "material_id": m, "geom_type": "polygon",
        "x0": None, "y0": None, "width": None, "height": None,
        "polygon": None, "water_table_y": water_y, "water_line": None,
        "mesh_lc": None, "element_type": None, "mesh_group": group,
    }


def load(i, name, typ, case=1, target="*", **kw):
    d = {
        "id": i, "name": name, "type": typ, "case_id": case, "target": target,
        "gx": None, "gy": None, "q1": None, "q2": None, "direction": "normal",
        "dx": None, "dy": None, "fx": None, "fy": None, "kh": None, "kv": None,
        "water_y": None, "gamma_w": None, "mz": None,
    }
    d.update(kw)
    return d


def con(i, name, target, typ, box=None):
    return {
        "id": i, "name": name, "target": target, "type": typ,
        "ux": None, "uy": None, "kx": None, "ky": None, "case_id": None, "box": box,
    }


def member(i, name, typ, element, E, A, I, edges):
    return {
        "id": i, "name": name, "type": typ, "element": element,
        "E": E, "A": A, "I": I, "edges": list(edges), "chain": None,
        "prestress": 0.0, "bond": [], "k": None,
        "interface": "bonded", "fix_start": "free", "fix_end": "free", "group": None,
    }


def stage(i, name, seq, items=(), reset=False, steps=None, srm=False):
    return {
        "id": i, "name": name, "seq": seq, "reset_disp": reset,
        "water_y": None, "steps": steps, "seepage": False, "srm": srm,
        "items": [
            {"kind": k, "target_id": t, "target_name": n, "action": a, "value": v, "line": None}
            for k, t, n, a, v in items
        ],
    }


def build():
    """两层土 + 悬臂桩 + 分层开挖（2 m 步）。"""
    g = Geo()
    xw, xr = X_WALL, X_RIGHT
    # 开挖区（桩左）按 2 m 分层；砂层内 0~-4，下层粉黏保留
    R = [
        # 开挖层（砂）
        reg(1, "exc1_sand", g.poly([(0, -2), (xw, -2), (xw, 0), (0, 0)]), 1, group="exc1"),
        reg(2, "exc2_sand", g.poly([(0, -4), (xw, -4), (xw, -2), (0, -2)]), 1, group="exc2"),
        # 桩左嵌固段上方剩余砂（-4 ~ Y_LAYER）— 不挖
        reg(3, "left_sand_keep", g.poly([(0, Y_LAYER), (xw, Y_LAYER), (xw, -4), (0, -4)]), 1, group="left_keep"),
        # 桩右上层砂
        reg(4, "right_sand", g.poly([(xw, Y_LAYER), (xr, Y_LAYER), (xr, 0), (xw, 0)]), 1, group="right_sand"),
        # 下层粉质黏土（左右连通）
        reg(5, "clay", g.poly([(0, Y_BOT), (xr, Y_BOT), (xr, Y_LAYER), (0, Y_LAYER)]), 2, group="clay"),
    ]
    # 嵌入桩线下延至嵌固底（穿过砂底进入黏土）
    wall_lo = g.edge((xw, Y_LAYER), (xw, -PILE_L))
    mats = [
        hs_mat(1, "砂-HS", E50=40e6, Eur=120e6, c=1.0e3, phi=32.0, psi=2.0,
               rho=1900.0, nu=0.25, k=1.0e-4),
        hs_mat(2, "粉质黏土-HS", E50=15e6, Eur=45e6, c=25.0e3, phi=22.0, psi=0.0,
               rho=1850.0, nu=0.30, k=5.0e-8),
    ]
    cons = [
        con(1, "base", "BOX", "fixed", [-1, Y_BOT - 0.001, xr + 1, Y_BOT + 0.001]),
        con(2, "left", "BOX", "fix_ux", [-0.001, Y_BOT - 1, 0.001, 1]),
        con(3, "right", "BOX", "fix_ux", [xr - 0.001, Y_BOT - 1, xr + 0.001, 1]),
    ]
    pile_edges = g.edges_on(xw, Y_TOP, xw, -PILE_L)
    S = [member(1, "悬臂桩_1m@1.2m", "pile", "beam", E_PILE, A_PILE, I_PILE, pile_edges)]
    P = {
        "g": G,
        "materials": mats,
        "regions": R,
        "boundaries": [],
        "loads": [load(1, "gravity", "gravity", gy=-G)],
        "constraints": cons,
        "cases": [{"id": 1, "name": "g", "stage": 1}],
        "combos": [],
        "solve_target": "all",
        "mesh": {"lc": 2.0, "nx": None, "ny": None, "element_type": "quad"},
        "points": [{"id": i, "x": x, "y": y} for i, (x, y) in g.P.items()],
        "edges": [
            {
                "id": i, "kind": "line", "start": a, "end": b,
                "cx": None, "cy": None, "name": None,
                "seed_count": None, "seed_size": None, "seed_bias": None,
            }
            for i, (a, b) in g.E.items()
        ],
        "embedded_lines": [{"id": 1, "edge_id": wall_lo, "region_id": None, "kind": "beam"}],
        "structs": S,
        "refinements": [],
        "seepage_bcs": [],  # 渗流 BC 留给后续视频/代理；材料 k 与水位已就绪
        "analysis": "staged",
        "stages": {
            "init": {"method": "gravity"},
            "list": [
                stage(1, "初始地应力", 0, reset=True, steps=4),
                stage(2, "激活悬臂桩", 1, [("struct", 1, None, "activate", None)], steps=3),
                stage(3, "开挖-2m", 2, [("group", None, "exc1", "deactivate", None)], steps=4),
                stage(4, "开挖-4m", 3, [("group", None, "exc2", "deactivate", None)], steps=4),
            ],
        },
        "case_meta": CASE_META,
    }
    return P


def write_project(P, dest: Path):
    """只落盘参数，供 --no-solve 查看。求解由 OpenStrata2D.exe 读这份 JSON。"""
    dest.mkdir(parents=True, exist_ok=True)
    (dest / "case_meta.json").write_text(
        json.dumps(CASE_META, indent=2, ensure_ascii=False), encoding="utf-8"
    )
    (dest / "params.json").write_text(
        json.dumps(P, indent=2, ensure_ascii=False), encoding="utf-8"
    )


def run(P, timeout=900):
    """交给 OpenStrata2D.exe：--params、剖分、C# Tcl 求解。"""
    if OUT.exists():
        shutil.rmtree(OUT)
    d = OUT / "tcl_hs_cantilever"
    write_project(P, d)
    t0 = time.time()
    rc, text, d = solve_params(P, d, timeout=timeout)
    ok = rc == 0 and (d / "results" / "result.json").is_file()
    summary = {
        "ok": ok, "returncode": rc, "elapsed_s": round(time.time() - t0, 2),
        "out": str(d), "case_meta": CASE_META,
    }
    if ok:
        res = json.loads((d / "results" / "result.json").read_text(encoding="utf-8-sig"))
        summary["solver"] = res.get("solver")
        summary["uy_surface_mm"] = res.get("uy_surface_mm")
        summary["n_stages"] = len(res.get("stages") or [])
        # 桩顶水平位移：取墙线附近地面节点
        post = json.loads((d / "results" / "post.json").read_text(encoding="utf-8-sig"))
        last = list((post.get("targets") or {}).values())[-1] if post.get("targets") else {}
        disp = {int(k): v for k, v in (last.get("disp") or {}).items()}
        nodes = {int(k): v for k, v in (post.get("nodes") or {}).items()}
        cand = [
            (abs(disp[n][0]), disp[n][0], n)
            for n, (x, y) in nodes.items()
            if abs(x - X_WALL) < 0.6 and abs(y - Y_TOP) < 0.6 and n in disp
        ]
        if cand:
            cand.sort(reverse=True)
            summary["pile_top_ux_mm"] = cand[0][1] * 1000.0
    (d / "summary.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
    print(json.dumps(summary, ensure_ascii=False, indent=2))
    return 0 if ok else 1


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--no-solve", action="store_true", help="只写出工程参数，不求解")
    args = ap.parse_args()
    P = build()
    if args.no_solve:
        dest = OUT / "tcl_hs_cantilever"
        if dest.exists():
            shutil.rmtree(dest)
        write_project(P, dest)
        print("wrote", dest)
        print(json.dumps(CASE_META, ensure_ascii=False, indent=2))
        return 0
    return run(P)


if __name__ == "__main__":
    raise SystemExit(main())
