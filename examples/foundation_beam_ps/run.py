# -*- coding: utf-8 -*-
"""平面应变顶边条基梁 — 走产品 C# Tcl 生成器（TclElasticStaticWriter）。

对照手写 Tcl：examples/foundation_beam_ps/run_model.tcl
金样：跨中 uy = -5.451 mm，MAX|M| = 403.5 kN·m。

用法（仓库根目录）:
  ./.venv/Scripts/python.exe examples/foundation_beam_ps/run.py
"""
from __future__ import annotations

import json
import shutil
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "examples"))
from product_solve import solve_params  # noqa: E402

HERE = Path(__file__).resolve().parent
OUT = HERE / "out"
RES = HERE / "results"

L, H = 30.0, 12.0
NX, NY = 40, 16
ESOIL, NU = 4.0e7, 0.3
EBEAM = 3.0e10
A = 0.8
IZZ = 1.0 * (0.8 ** 3) / 12.0
P = 300000.0
GOLD_UY_MM = -5.45067780858015955
GOLD_MAX_ABS_M = 403465.3763188405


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


def _con(i, name, target, typ):
    return {
        "id": i, "name": name, "target": target, "type": typ,
        "ux": None, "uy": None, "kx": None, "ky": None,
        "case_id": None, "box": None, "group": None,
    }


def _mat():
    return {
        "id": 1, "name": "soil", "type": "ElasticIsotropic",
        "E": ESOIL, "nu": NU, "rho": 0.0, "c": None, "phi": None, "psi": None,
        "k0": None, "k": None,
    }


def _reg(ed):
    return {
        "id": 1, "name": "soil", "outer": ed, "holes": [], "material_id": 1,
        "geom_type": "polygon", "x0": None, "y0": None, "width": None, "height": None,
        "polygon": None, "water_table_y": None, "water_line": None,
        "mesh_lc": None, "element_type": "quad", "mesh_group": None,
    }


def _member(top_eid):
    return {
        "id": 1, "name": "footing", "type": "beam", "element": "beam",
        "E": EBEAM, "A": A, "I": IZZ, "spacing": 1.0,
        "edges": [top_eid], "chain": None, "prestress": 0.0, "bond": [],
        "k": None, "interface": "bonded",
        "fix_start": "free", "fix_end": "free", "group": None,
    }


def build_params():
    g = Geo()
    # E1 底、E2 右、E3 顶、E4 左
    ed = g.poly([(0.0, 0.0), (L, 0.0), (L, H), (0.0, H)])
    return {
        "g": 9.81,
        "analysis": "static",
        "materials": [_mat()],
        "regions": [_reg(ed)],
        "boundaries": [],
        "loads": [{
            "id": 1, "name": "P_mid", "type": "point_force", "case_id": 1,
            "target": "BOX", "group": None,
            "gx": None, "gy": None, "q1": None, "q2": None, "direction": None,
            "dx": None, "dy": None, "fx": 0.0, "fy": -P,
            "kh": None, "kv": None, "water_y": None, "gamma_w": None, "mz": None,
            "box": [L / 2.0 - 0.05, H - 0.05, L / 2.0 + 0.05, H + 0.05],
        }],
        "constraints": [
            _con(1, "base", "E1", "fixed"),
            _con(2, "right", "E2", "fix_ux"),
            _con(3, "left", "E4", "fix_ux"),
        ],
        "cases": [{"id": 1, "name": "static", "stage": 1}],
        "combos": [],
        "solve_target": "all",
        "mesh": {"lc": L / NX, "nx": NX, "ny": NY, "element_type": "quad"},
        "points": [{"id": i, "x": x, "y": y} for i, (x, y) in g.P.items()],
        "edges": [
            {
                "id": i, "kind": "line", "start": a, "end": b,
                "cx": None, "cy": None, "name": None,
                "seed_count": None, "seed_size": None, "seed_bias": None,
            }
            for i, (a, b) in g.E.items()
        ],
        "structs": [_member(ed[2])],
        "embedded_lines": [],
        "refinements": [],
        "stages": [],
        "init": None,
    }


def max_abs_m(post: dict) -> float:
    """从 post.json 梁 local 内力取 |Mi|、|Mj| 最大。"""
    targets = post.get("targets") or {}
    last = list(targets.values())[-1] if targets else {}
    structs = last.get("structs") or []
    mabs = 0.0
    for s in structs:
        if isinstance(s, dict) and s.get("M_absmax") is not None:
            mabs = max(mabs, abs(float(s["M_absmax"])))
        for pe in (s.get("post_elements") or []) if isinstance(s, dict) else []:
            f = pe.get("local") or []
            if len(f) >= 6:
                mabs = max(mabs, abs(float(f[2])), abs(float(f[5])))
    return mabs


def main() -> int:
    print("=== foundation_beam_ps — TclElasticStaticWriter ===", flush=True)
    d = OUT / "tcl_product"
    if d.exists():
        shutil.rmtree(d)
    P = build_params()
    (HERE / "scripts").mkdir(parents=True, exist_ok=True)
    (HERE / "scripts" / "params_foundation_beam.json").write_text(
        json.dumps(P, indent=2, ensure_ascii=False), encoding="utf-8"
    )
    rc, text, d = solve_params(P, d, timeout=180.0)
    if rc != 0:
        print(text[-3000:])
        return 1
    res_p = d / "results" / "result.json"
    post_p = d / "results" / "post.json"
    if not res_p.is_file():
        print("missing result.json")
        print(text[-2000:])
        return 1
    res = json.loads(res_p.read_text(encoding="utf-8-sig"))
    uy_mm = float(res["uy_surface_mm"])
    post = json.loads(post_p.read_text(encoding="utf-8-sig")) if post_p.is_file() else {}
    mabs = max_abs_m(post)
    err_uy = abs(uy_mm - GOLD_UY_MM) / abs(GOLD_UY_MM) * 100.0
    err_m = abs(mabs - GOLD_MAX_ABS_M) / GOLD_MAX_ABS_M * 100.0 if mabs > 0 else 100.0
    ok = err_uy < 2.0 and mabs > 1.0 and err_m < 5.0
    print(
        f"uy={uy_mm:.4f} mm (gold {GOLD_UY_MM:.4f}, {err_uy:.3f}%)  "
        f"|M|max={mabs/1e3:.2f} kN·m (gold {GOLD_MAX_ABS_M/1e3:.2f}, {err_m:.3f}%)  "
        f"pass={ok}",
        flush=True,
    )
    RES.mkdir(parents=True, exist_ok=True)
    shutil.copy2(res_p, RES / "result.json")
    if post_p.is_file():
        shutil.copy2(post_p, RES / "post.json")
    tcl = d / "results" / "elastic_static.tcl"
    if tcl.is_file():
        shutil.copy2(tcl, RES / "elastic_static.tcl")
    summary = {
        "ok": ok, "uy_surface_mm": uy_mm, "gold_uy_mm": GOLD_UY_MM,
        "err_uy_pct": err_uy, "max_abs_M": mabs, "gold_max_abs_M": GOLD_MAX_ABS_M,
        "err_M_pct": err_m, "solver": res.get("solver"),
        "nnode": res.get("nnode"), "nelem": res.get("nelem"),
    }
    (RES / "compare.json").write_text(
        json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8"
    )
    print(json.dumps(summary, ensure_ascii=False, indent=2))
    return 0 if ok else 2


if __name__ == "__main__":
    raise SystemExit(main())
