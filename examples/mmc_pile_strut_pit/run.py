# -*- coding: utf-8 -*-
"""MMC 排桩+内支撑基坑（施工阶段）— 当前程序（C# 写 Tcl，OpenSees.exe）。

土 MohrCoulomb（真摩尔-库仑插件）；墙 beam；内支撑 truss 分阶段激活。
阶段：init → wall+sur → 挖 2m → 撑 → 挖 4m → 挖 6m。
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

E_SOIL, NU, RHO = 30e6, 0.3, 1800.0
C_SOIL, PHI, PSI = 20e3, 28.0, 0.0
E_BASE, RHO_BASE = 60e6, 2000.0
E_W, T_W = 30e9, 0.8
I_W, A_W = T_W ** 3 / 12, T_W
E_S, A_S = 206e9, 0.0298 / 6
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
    s1 = g.edge((0, -1), (5, -1))
    mats = [mat(1, "soil_mmc"), mat(2, "base_mmc", E=E_BASE, rho=RHO_BASE, c=50e3, phi=32.0)]
    cons = [
        con(1, "base", "BOX", "fixed", [-1, -16.001, 21, -15.999]),
        con(2, "left", "BOX", "fix_ux", [-0.001, -17, 0.001, 1]),
        con(3, "right", "BOX", "fix_ux", [19.999, -17, 20.001, 1]),
    ]
    S = [
        member(1, "wall", "wall", "beam", E_W, A_W, I_W, g.edges_on(5, 0, 5, -10)),
        member(2, "strut1", "strut", "truss", E_S, A_S, 0.0, [s1]),
    ]
    return {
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
        "embedded_lines": [
            {"id": 1, "edge_id": wall_lo, "region_id": None, "kind": "beam"},
            {"id": 2, "edge_id": s1, "region_id": None, "kind": "beam"},
        ],
        "structs": S, "refinements": [],
        "analysis": "staged",
        "stages": {"init": {"method": "none"}, "list": [
            stage(1, "init", 0, reset=True),
            stage(2, "wall+sur", 1, [("struct", 1, None, "activate", None), ("load", 2, None, "activate", None)]),
            stage(3, "exc-2m", 2, [("group", None, "exc1", "deactivate", None)]),
            stage(4, "strut1", 3, [("struct", 2, None, "activate", None)]),
            stage(5, "exc-4m", 4, [("group", None, "exc2", "deactivate", None)]),
            stage(6, "exc-6m", 5, [("group", None, "exc3", "deactivate", None)]),
        ]},
    }


def run(P):
    """交给 OpenStrata2D.exe：--params、剖分、C# Tcl 求解。"""
    if OUT.exists():
        shutil.rmtree(OUT)
    d = OUT / "tcl_pile_strut"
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
    rc, out, d = run(P)
    if rc:
        print(out[-2500:])
        raise SystemExit(1)
    po = json.loads((d / "results" / "post.json").read_text(encoding="utf-8-sig"))
    rows = []
    for k in sorted(po["targets"].keys()):
        ux = wall_top_ux(po, k)
        rows.append({
            "stage": k,
            "wall_top_ux_mm": (sum(ux) / len(ux) * 1000 if ux else None),
            "max_|u|_mm": max(math.hypot(*v) for v in po["targets"][k]["disp"].values()) * 1000,
        })
        print(rows[-1])
    # Expect: after strut, further excavation should not explode; |ux| finite
    final = rows[-1]
    ok = final["wall_top_ux_mm"] is not None and abs(final["wall_top_ux_mm"]) < 500
    # strut stage should exist
    ok2 = any("strut" in str(r["stage"]) or r["stage"].endswith(":3") for r in rows) or len(rows) >= 6
    cmp = {"stages": rows, "pass": ok and ok2, "n_stages": len(rows)}
    (HERE / "results" / "compare.json").write_text(json.dumps(cmp, indent=2, ensure_ascii=False), encoding="utf-8")
    md = ["# MMC 排桩+内支撑基坑（施工阶段）", "",
          "- 内核 OpenSees Tcl；土 MohrCoulomb；墙 beam；支撑 truss",
          "- 阶段：init → wall+sur → exc-2m → **strut1 激活** → exc-4m → exc-6m", "",
          "| 阶段 | 墙顶 ux (mm) | max|u| (mm) |", "|---|---:|---:|"]
    for r in rows:
        if r["wall_top_ux_mm"] is None:
            continue
        md.append(f"| {r['stage']} | {r['wall_top_ux_mm']:.3f} | {r['max_|u|_mm']:.3f} |")
    md += ["", f"判定：求解完成且 |墙顶 ux|={abs(final['wall_top_ux_mm']):.2f} mm < 500 mm → {'通过' if ok else '未通过'}", ""]
    (HERE / "results" / "theory_vs_fe.md").write_text("\n".join(md), encoding="utf-8")
    (HERE / "results" / ("PASS" if cmp["pass"] else "FAIL")).write_text("ok\n" if cmp["pass"] else "fail\n", encoding="utf-8")
    raise SystemExit(0 if cmp["pass"] else 2)


if __name__ == "__main__":
    main()
