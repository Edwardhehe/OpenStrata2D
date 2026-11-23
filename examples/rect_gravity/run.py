# -*- coding: utf-8 -*-
"""矩形土体自重静力验收算例 — 当前程序（C# 写 Tcl，OpenSees.exe）。

几何 20×10 m，E=30 MPa，ν=0.3，ρ=1800；底固定、两侧 fix_ux。
理论地表沉降 δ = γ H² / (2 Eoed) = 21.8623 mm。

用法（仓库根目录）:  ./.venv/Scripts/python.exe examples/rect_gravity\run.py

GUI 教程（只建模不求解）: build_nosolve.txt
"""
from __future__ import annotations

import json
import shutil
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "examples"))
from product_solve import solve_params  # noqa: E402

HERE = Path(__file__).resolve().parent
OUT = HERE / "out"
RES = HERE / "results"
G = 9.81

WIDTH, DEPTH = 20.0, 10.0
NX, NY = 20, 10
E, NU, RHO = 30.0e6, 0.3, 1800.0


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


def _load_g():
    return {
        "id": 1, "name": "gravity", "type": "gravity", "case_id": 1, "target": "*",
        "group": None, "gx": 0.0, "gy": -G, "q1": None, "q2": None, "direction": None,
        "dx": None, "dy": None, "fx": None, "fy": None, "kh": None, "kv": None,
        "water_y": None, "gamma_w": None, "mz": None,
    }


def _reg(ed):
    return {
        "id": 1, "name": "soil", "outer": ed, "holes": [], "material_id": 1,
        "geom_type": "polygon", "x0": None, "y0": None, "width": None, "height": None,
        "polygon": None, "water_table_y": None, "water_line": None,
        "mesh_lc": None, "element_type": "quad", "mesh_group": None,
    }


def _mat():
    return {
        "id": 1, "name": "soil", "type": "ElasticIsotropic",
        "E": E, "nu": NU, "rho": RHO, "c": None, "phi": None, "psi": None, "k0": None, "k": None,
    }


def build_params():
    g = Geo()
    ed = g.poly([(0.0, -DEPTH), (WIDTH, -DEPTH), (WIDTH, 0.0), (0.0, 0.0)])
    return {
        "g": G,
        "materials": [_mat()],
        "regions": [_reg(ed)],
        "boundaries": [],
        "loads": [_load_g()],
        "constraints": [
            _con(1, "base", "E1", "fixed"),
            _con(2, "right", "E2", "fix_ux"),
            _con(3, "left", "E4", "fix_ux"),
        ],
        "cases": [{"id": 1, "name": "static", "stage": 1}],
        "combos": [],
        "solve_target": "all",
        "mesh": {"lc": 1.0, "nx": NX, "ny": NY, "element_type": "quad"},
        "points": [{"id": i, "x": x, "y": y} for i, (x, y) in g.P.items()],
        "edges": [
            {
                "id": i, "kind": "line", "start": a, "end": b,
                "cx": None, "cy": None, "name": None,
                "seed_count": None, "seed_size": None, "seed_bias": None,
            }
            for i, (a, b) in g.E.items()
        ],
        "members": [],
        "stages": [],
        "init": None,
    }


def Eoed(e, nu):
    return e * (1 - nu) / ((1 + nu) * (1 - 2 * nu))


def theory_delta_mm():
    gamma = RHO * G
    return gamma * DEPTH ** 2 / (2 * Eoed(E, NU)) * 1000.0


def run_case(P: dict, timeout: float = 180.0):
    """交给 OpenStrata2D.exe：--params、剖分、C# Tcl 求解。"""
    d = OUT / "tcl_rect"
    if d.exists():
        shutil.rmtree(d)
    t0 = time.time()
    rc, text, d = solve_params(P, d, timeout=timeout)
    print(f" -> tcl_rect: rc={rc} {time.time() - t0:.1f}s", flush=True)
    return rc, text, d


def main() -> int:
    print("=== rect_gravity — OpenSees.exe Tcl ===", flush=True)
    RES.mkdir(parents=True, exist_ok=True)
    OUT.mkdir(parents=True, exist_ok=True)
    P = build_params()
    (HERE / "scripts").mkdir(parents=True, exist_ok=True)
    (HERE / "scripts" / "params_rect.json").write_text(
        json.dumps(P, indent=2, ensure_ascii=False), encoding="utf-8"
    )
    rc, out, d = run_case(P)
    if rc != 0:
        print(out[-2000:])
        (RES / "FAIL").write_text("fail\n", encoding="utf-8")
        return 1
    res = json.loads((d / "results" / "result.json").read_text(encoding="utf-8-sig"))
    uy = float(res["uy_surface_mm"])
    th = theory_delta_mm()
    err = abs(abs(uy) - th) / th * 100.0
    ok = abs(uy + 21.8623) < 5e-3 and err < 0.1
    print(f"theory={th:.4f} mm  FE={uy:.4f} mm  err={err:.4f}%  pass={ok}", flush=True)

    vtu_src = d / "results" / "model.vtu"
    if vtu_src.is_file():
        shutil.copy2(vtu_src, RES / "rect_gravity.vtu")
    shutil.copy2(d / "results" / "result.json", RES / "result.json")
    if (d / "results" / "post.json").is_file():
        shutil.copy2(d / "results" / "post.json", RES / "post.json")

    info = (
        f"backend=tcl OpenSees.exe\n"
        f"nnode={res.get('nnode')} nelem={res.get('nelem')}\n"
        f"uy_surface_mm={uy:.6f}\n"
        f"theory_mm={th:.6f}\n"
        f"rel_err_pct={err:.6f}\n"
        f"pass={ok}\n"
    )
    (RES / "run_info.txt").write_text(info, encoding="utf-8")

    md = "\n".join([
        "# 矩形土体自重 — 理论 vs OpenSees.exe Tcl",
        "",
        "- 内核：**OpenSees 3.8.0 Tcl**（产品路径；非 OpenSeesPy）",
        f"- 几何：{WIDTH:.0f}×{DEPTH:.0f} m，网格 nx={NX} ny={NY} SSPquad PlaneStrain",
        f"- 材料：E={E/1e6:.0f} MPa，ν={NU}，ρ={RHO:.0f}",
        f"- 理论 δ = γH²/(2Eoed) = **{th:.4f} mm**",
        f"- FE 地表 uy = **{uy:.4f} mm**，相对误差 **{err:.4f}%** → {'通过' if ok else '未通过'}",
        "",
        "通过标准：|uy + 21.8623| < 0.005 mm（一维侧限理论）。",
        "",
    ])
    (RES / "theory_vs_fe_gravity.md").write_text(md, encoding="utf-8")
    cmp = {
        "theory_mm": th, "fe_uy_mm": uy, "rel_err_pct": err, "pass": ok,
        "backend": "tcl", "gold_mm": -21.8623,
    }
    (RES / "compare.json").write_text(json.dumps(cmp, indent=2, ensure_ascii=False), encoding="utf-8")
    for name in ("PASS", "FAIL"):
        p = RES / name
        if p.exists():
            p.unlink()
    (RES / ("PASS" if ok else "FAIL")).write_text("ok\n" if ok else "fail\n", encoding="utf-8")

    try:
        import matplotlib
        matplotlib.use("Agg")
        import matplotlib.pyplot as plt
        fig, ax = plt.subplots(figsize=(5, 3.5))
        ax.bar([0], [th], 0.4, label="理论")
        ax.bar([0.5], [abs(uy)], 0.4, label="OpenSees Tcl")
        ax.set_xticks([0.25])
        ax.set_xticklabels(["地表沉降"])
        ax.set_ylabel("mm")
        ax.set_title("rect_gravity：理论 vs FE")
        ax.legend()
        ax.grid(True, axis="y", alpha=0.3)
        fig.tight_layout()
        fig.savefig(RES / "theory_vs_fe_gravity.png", dpi=140)
        plt.close()
    except Exception as e:
        print("plot skip:", e, flush=True)

    return 0 if ok else 2


if __name__ == "__main__":
    raise SystemExit(main())
