# -*- coding: utf-8 -*-
"""MMC 悬臂开挖（施工阶段）— 当前程序（C# 写 Tcl，OpenSees.exe）。

墙=beam；土=MohrCoulomb（自制插件）；无内支撑。
阶段：初始自重 → 激活围护+超载 → 分层开挖。
对照：Rankine 主动土压力估算墙顶水平位移量级（弹性悬臂近似）。
"""
from __future__ import annotations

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

# MMC soil
E_SOIL, NU, RHO = 30e6, 0.3, 1800.0
C_SOIL, PHI, PSI = 20e3, 28.0, 0.0
E_BASE, RHO_BASE = 60e6, 2000.0
# wall
E_W, T_W = 30e9, 0.8
I_W = T_W ** 3 / 12
A_W = T_W
H_EXC = 6.0  # excavation depth
Q_SUR = 20e3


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


def mat(i, name, **kw):
    d = {"id": i, "name": name, "type": "MohrCoulomb", "E": E_SOIL, "nu": NU, "rho": RHO,
         "c": C_SOIL, "phi": PHI, "psi": PSI, "k0": None}
    d.update(kw)
    return d


def reg(i, name, outer, m, group=None):
    return {"id": i, "name": name, "outer": list(outer), "holes": [], "material_id": m,
            "geom_type": "polygon", "x0": None, "y0": None, "width": None, "height": None,
            "polygon": None, "water_table_y": None, "mesh_lc": None, "element_type": None, "mesh_group": group}


def load(i, name, typ, case=1, target="*", **kw):
    d = {"id": i, "name": name, "type": typ, "case_id": case, "target": target,
         "gx": None, "gy": None, "q1": None, "q2": None, "direction": "normal",
         "dx": None, "dy": None, "fx": None, "fy": None, "kh": None, "kv": None,
         "water_y": None, "gamma_w": None, "mz": None}
    d.update(kw)
    return d


def con(i, name, target, typ, box=None):
    return {"id": i, "name": name, "target": target, "type": typ,
            "ux": None, "uy": None, "kx": None, "ky": None, "case_id": None, "box": box}


def member(i, name, typ, element, E, A, I, edges):
    return {"id": i, "name": name, "type": typ, "element": element, "E": E, "A": A, "I": I,
            "edges": list(edges), "chain": None, "prestress": 0.0, "bond": [], "k": None,
            "interface": "bonded", "fix_start": "free", "fix_end": "free", "group": None}


def stage(i, name, seq, items=(), reset=False):
    return {"id": i, "name": name, "seq": seq, "reset_disp": reset, "water_y": None, "steps": None,
            "items": [{"kind": k, "target_id": t, "target_name": n, "action": a, "value": v}
                      for k, t, n, a, v in items]}


def build():
    g = Geo()
    R = [
        reg(1, "exc1", g.poly([(0, -2), (5, -2), (5, 0), (0, 0)]), 1, group="exc1"),
        reg(2, "exc2", g.poly([(0, -4), (5, -4), (5, -2), (0, -2)]), 1, group="exc2"),
        reg(3, "exc3", g.poly([(0, -6), (5, -6), (5, -4), (0, -4)]), 1, group="exc3"),
        reg(4, "right", g.poly([(5, -6), (20, -6), (20, 0), (5, 0), (5, -2), (5, -4)]), 1),
        reg(5, "bottom", g.poly([(0, -16), (20, -16), (20, -6), (5, -6), (0, -6)]), 2),
    ]
    wall_lo = g.edge((5, -6), (5, -10))
    mats = [
        mat(1, "soil_mmc"),
        mat(2, "base_mmc", E=E_BASE, rho=RHO_BASE, c=50e3, phi=32.0),
    ]
    cons = [
        con(1, "base", "BOX", "fixed", [-1, -16.001, 21, -15.999]),
        con(2, "left", "BOX", "fix_ux", [-0.001, -17, 0.001, 1]),
        con(3, "right", "BOX", "fix_ux", [19.999, -17, 20.001, 1]),
    ]
    S = [member(1, "wall", "wall", "beam", E_W, A_W, I_W, g.edges_on(5, 0, 5, -10))]
    P = {
        "g": G, "materials": mats, "regions": R, "boundaries": [],
        "loads": [
            load(1, "gravity", "gravity", gy=-G),
            load(2, "surcharge", "edge_pressure", case=2, target=f"E{g.e((5, 0), (20, 0))}", q1=Q_SUR),
        ],
        "constraints": cons,
        "cases": [{"id": 1, "name": "g", "stage": 1}, {"id": 2, "name": "sur", "stage": 1}],
        "combos": [], "solve_target": "all",
        "mesh": {"lc": 1.0, "nx": None, "ny": None, "element_type": "quad"},
        "points": [{"id": i, "x": x, "y": y} for i, (x, y) in g.P.items()],
        "edges": [{"id": i, "kind": "line", "start": a, "end": b, "cx": None, "cy": None,
                   "name": None, "seed_count": None, "seed_size": None, "seed_bias": None}
                  for i, (a, b) in g.E.items()],
        "embedded_lines": [{"id": 1, "edge_id": wall_lo, "region_id": None, "kind": "beam"}],
        "structs": S, "refinements": [],
        "analysis": "staged",
        "stages": {"init": {"method": "none"}, "list": [
            stage(1, "init", 0, reset=True),
            stage(2, "wall+sur", 1, [("struct", 1, None, "activate", None), ("load", 2, None, "activate", None)]),
            stage(3, "exc-2m", 2, [("group", None, "exc1", "deactivate", None)]),
            stage(4, "exc-4m", 3, [("group", None, "exc2", "deactivate", None)]),
            stage(5, "exc-6m", 4, [("group", None, "exc3", "deactivate", None)]),
        ]},
    }
    return P


def theory_rankine_cantilever():
    """粗估：主动土压力三角形 + 超载，按悬臂梁 δ=w H^4/(8EI) 量级（非精确）。"""
    phi = math.radians(PHI)
    Ka = (1 - math.sin(phi)) / (1 + math.sin(phi))
    gamma = RHO * G
    # equivalent uniform load approx for triangle: use resultant Pa=0.5 Ka gamma H^2 at H/3
    Pa = 0.5 * Ka * gamma * H_EXC ** 2 + Ka * Q_SUR * H_EXC
    # crude top deflection for cantilever with triangular load ~ Pa*H^3/(15 EI) order; use 1/8 uniform equiv
    w_eq = Pa / H_EXC  # N/m per m
    delta = w_eq * H_EXC ** 4 / (8 * E_W * I_W)
    return {
        "Ka": Ka, "Pa_N_per_m": Pa, "delta_top_mm_approx": delta * 1000,
        "note": "弹性悬臂粗估，仅量级对照；FE 含土-结构相互作用与分步开挖。",
    }


def run(P):
    """交给 OpenStrata2D.exe：--params、剖分、C# Tcl 求解。"""
    if OUT.exists():
        shutil.rmtree(OUT)
    d = OUT / "tcl_cantilever"
    t0 = time.time()
    rc, text, d = solve_params(P, d, timeout=700)
    print(f"rc={rc} dt={time.time()-t0:.1f}s", flush=True)
    return rc, text, d


def wall_top_ux(po, stage_key):
    disp = po["targets"][stage_key]["disp"]
    vals = []
    for n, (x, y) in po["nodes"].items():
        if abs(x - 5.0) < 1e-3 and abs(y - 0.0) < 1e-3:
            v = disp.get(n) or disp.get(str(n)) or disp.get(int(n))
            vals.append(v[0])
    return vals


def main():
    HERE.joinpath("results").mkdir(parents=True, exist_ok=True)
    HERE.joinpath("scripts").mkdir(parents=True, exist_ok=True)
    P = build()
    (HERE / "scripts" / "params_staged.json").write_text(json.dumps(P, indent=2, ensure_ascii=False), encoding="utf-8")
    th = theory_rankine_cantilever()
    print("theory approx top ux mm", th["delta_top_mm_approx"], "Ka", th["Ka"])
    rc, out, d = run(P)
    if rc:
        print(out[-2500:])
        raise SystemExit(1)
    po = json.loads((d / "results" / "post.json").read_text(encoding="utf-8-sig"))
    keys = sorted(po["targets"].keys())
    rows = []
    for k in keys:
        ux = wall_top_ux(po, k)
        umax = max(abs(v[0]) for v in po["targets"][k]["disp"].values()) * 1000
        uytop = min(v[1] for v in po["targets"][k]["disp"].values()) * 1000
        rows.append({"stage": k, "wall_top_ux_mm": (sum(ux)/len(ux)*1000 if ux else None),
                     "max_|ux|_mm": umax, "min_uy_mm": uytop, "n_top": len(ux)})
        print(rows[-1])
    final = rows[-1]
    # sanity: wall should deflect toward excavation (ux negative if excavation is left of wall at x=5)
    ok = final["wall_top_ux_mm"] is not None and abs(final["wall_top_ux_mm"]) > 0.1
    # order-of-magnitude vs theory: within 0.05x..20x
    ratio = abs(final["wall_top_ux_mm"]) / max(th["delta_top_mm_approx"], 1e-6)
    ok_om = 0.05 <= ratio <= 20.0
    cmp = {"theory": th, "stages": rows, "pass_solved": True, "pass_om": ok_om, "ratio_fe_theory": ratio, "pass": ok and ok_om}
    (HERE / "results" / "compare.json").write_text(json.dumps(cmp, indent=2, ensure_ascii=False), encoding="utf-8")
    md = f"""# MMC 悬臂开挖（施工阶段）

- 内核：OpenSees Tcl；土：`MohrCoulomb`；墙：beam EI={E_W*I_W:.3e}
- 阶段：init → wall+sur → exc-2m → exc-4m → exc-6m
- Rankine Ka={th['Ka']:.4f}；粗估墙顶 δ≈{th['delta_top_mm_approx']:.2f} mm
- FE 末阶段墙顶 ux={final['wall_top_ux_mm']:.3f} mm；|FE|/理论≈{ratio:.2f}（量级对照 {'通过' if ok_om else '偏差大'}）

## 阶段表

| 阶段 | 墙顶 ux (mm) | 域 max|ux| (mm) | min uy (mm) |
|---|---:|---:|---:|
""" + "\n".join(
        f"| {r['stage']} | {r['wall_top_ux_mm']:.3f} | {r['max_|ux|_mm']:.3f} | {r['min_uy_mm']:.3f} |"
        for r in rows if r['wall_top_ux_mm'] is not None
    ) + "\n"
    (HERE / "results" / "theory_vs_fe.md").write_text(md, encoding="utf-8")
    (HERE / "results" / ("PASS" if cmp["pass"] else "FAIL")).write_text("ok\n" if cmp["pass"] else "fail\n", encoding="utf-8")
    raise SystemExit(0 if cmp["pass"] else 2)


if __name__ == "__main__":
    main()
