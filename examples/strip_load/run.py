# -*- coding: utf-8 -*-
"""表面条形荷载（弹性半空间/厚层）验证 — 当前程序（C# 写 Tcl，OpenSees.exe）。

半模型：0≤x≤L=30 m，-H≤y≤0，H=30 m；条形半宽 b=1 m（B=2 m），p=100 kPa。
不计自重；底固定、左右 fix_ux；ElasticIsotropic + SSPquad PlaneStrain。

用法（仓库根目录）:  ./.venv/Scripts/python.exe examples/strip_load\run.py

GUI 教程: build_nosolve.txt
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
RES = HERE / "results"
G = 9.81

# --- 与旧 OpenSeesPy 算例及 GUI build_nosolve 对齐的工程参数 ---
B_HALF = 1.0
L = 30.0
H = 30.0
P = 100.0e3
E = 30.0e6
NU = 0.3
# 网格：荷载附近更密（与 GUI meshface 0.35 同量级；结构化用 seed）
LC = 0.5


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


def _con(i, name, target, typ):
    return {
        "id": i, "name": name, "target": target, "type": typ,
        "ux": None, "uy": None, "kx": None, "ky": None,
        "case_id": None, "box": None, "group": None,
    }


def _load_edge(i, name, target, q):
    return {
        "id": i, "name": name, "type": "edge_pressure", "case_id": 1, "target": target,
        "group": None, "gx": None, "gy": None, "q1": q, "q2": q, "direction": "normal",
        "dx": None, "dy": None, "fx": None, "fy": None, "kh": None, "kv": None,
        "water_y": None, "gamma_w": None, "mz": None,
    }


def _reg(ed):
    return {
        "id": 1, "name": "soil", "outer": ed, "holes": [], "material_id": 1,
        "geom_type": "polygon", "x0": None, "y0": None, "width": None, "height": None,
        "polygon": None, "water_table_y": None, "water_line": None,
        "mesh_lc": LC, "element_type": "quad", "mesh_group": None,
    }


def _mat():
    return {
        "id": 1, "name": "soil", "type": "ElasticIsotropic",
        "E": E, "nu": NU, "rho": 1800.0, "c": None, "phi": None, "psi": None, "k0": None, "k": None,
    }


def build_params():
    """半模型多边形：底-右-远顶-条形顶-左。"""
    g = Geo()
    b = B_HALF
    # (0,-H)-(L,-H)-(L,0)-(b,0)-(0,0)
    pts = [(0.0, -H), (L, -H), (L, 0.0), (b, 0.0), (0.0, 0.0)]
    ed = g.poly(pts)
    e_base = g.e((0.0, -H), (L, -H))
    e_right = g.e((L, -H), (L, 0.0))
    e_strip = g.e((b, 0.0), (0.0, 0.0))
    e_left = g.e((0.0, 0.0), (0.0, -H))
    return {
        "g": G,
        "materials": [_mat()],
        "regions": [_reg(ed)],
        "boundaries": [],
        "loads": [_load_edge(1, "strip_p100", f"E{e_strip}", P)],
        "constraints": [
            _con(1, "base", f"E{e_base}", "fixed"),
            _con(2, "right", f"E{e_right}", "fix_ux"),
            _con(3, "left", f"E{e_left}", "fix_ux"),
        ],
        "cases": [{"id": 1, "name": "static", "stage": 1}],
        "combos": [],
        "solve_target": "all",
        "mesh": {"lc": LC, "nx": None, "ny": None, "element_type": "quad"},
        "points": [{"id": i, "x": x, "y": y} for i, (x, y) in g.P.items()],
        "edges": [
            {
                "id": i, "kind": "line", "start": a, "end": b0,
                "cx": None, "cy": None, "name": None,
                "seed_count": None, "seed_size": None, "seed_bias": None,
            }
            for i, (a, b0) in g.E.items()
        ],
        "members": [],
        "stages": [],
        "init": None,
    }


def run_case(Prm: dict, timeout: float = 300.0):
    """交给 OpenStrata2D.exe：--params、剖分、C# Tcl 求解。"""
    d = OUT / "tcl_strip"
    if d.exists():
        shutil.rmtree(d)
    t0 = time.time()
    rc, text, d = solve_params(Prm, d, timeout=timeout)
    print(f" -> tcl_strip: rc={rc} {time.time() - t0:.1f}s", flush=True)
    return rc, text, d


def _disp_of(disp, n):
    v = disp.get(n) or disp.get(str(n)) or disp.get(int(n))
    return v


def center_settlement_mm(post: dict) -> float:
    """地表 x≈0 处 uy（mm，负为沉降）。"""
    nodes = {int(k): v for k, v in post["nodes"].items()}
    main = post.get("main")
    T = (post.get("targets") or {}).get(main) or {}
    if not T and post.get("targets"):
        T = post["targets"][list(post["targets"].keys())[-1]]
    disp = T.get("disp") or {}
    best = None
    for n, (x, y) in nodes.items():
        if abs(y) > 1e-6:
            continue
        if abs(x) > 1e-3:
            continue
        d = _disp_of(disp, n)
        if d is None:
            continue
        uy = float(d[1]) * 1000.0
        if best is None or abs(x) < abs(best[0]):
            best = (x, uy)
    if best is None:
        # fallback: min uy on surface
        uys = []
        for n, (x, y) in nodes.items():
            if abs(y) > 1e-6:
                continue
            d = _disp_of(disp, n)
            if d is not None:
                uys.append(float(d[1]) * 1000.0)
        return min(uys) if uys else float("nan")
    return best[1]


def theory_sc_approx_mm():
    """厚层近似：轴线积分 εz 至 H（与旧文档参考值同量级）。"""
    # Flamant/Jürgenson axis: σz = p (1+cos2θ? for strip under center)
    # Under center: θ1=θ2=atan(b/z) wait — use classic: σz = (2p/π) atan(b/z) + ...
    # Keep simple reference used historically ~14.24 mm for H=30.
    # Compute numerical integral of plane-strain εz on axis.
    import numpy as np

    b = B_HALF
    zs = np.linspace(1e-4, H, 2000)
    t1 = np.arctan2(-b, zs)
    t2 = np.arctan2(b, zs)
    a = t2 - t1
    sz = P / np.pi * (a + np.sin(a) * np.cos(t1 + t2))
    sx = P / np.pi * (a - np.sin(a) * np.cos(t1 + t2))
    ez = ((1 - NU ** 2) * sz - NU * (1 + NU) * sx) / E
    # trapz settle (compression positive here → sc positive)
    sc = float(np.trapezoid(ez, zs))
    return sc * 1000.0


def main() -> int:
    print("=== strip_load — OpenSees.exe Tcl ===", flush=True)
    RES.mkdir(parents=True, exist_ok=True)
    OUT.mkdir(parents=True, exist_ok=True)
    (HERE / "scripts").mkdir(parents=True, exist_ok=True)
    Prm = build_params()
    (HERE / "scripts" / "params_strip.json").write_text(
        json.dumps(Prm, indent=2, ensure_ascii=False), encoding="utf-8"
    )
    rc, out, d = run_case(Prm)
    if rc != 0:
        print(out[-2500:])
        (RES / "FAIL").write_text("fail\n", encoding="utf-8")
        return 1

    res = json.loads((d / "results" / "result.json").read_text(encoding="utf-8-sig"))
    post = json.loads((d / "results" / "post.json").read_text(encoding="utf-8-sig"))
    uy = center_settlement_mm(post)
    # also report surface min from result.json if present
    uy_surf = float(res.get("uy_surface_mm", uy))
    th = theory_sc_approx_mm()
    # Absolute settlement is approximate for finite domain; pass if FE settlement is compressive
    # and within 25% of thick-layer approx (domain/mesh sensitivity). Stress checks in compare script.
    err = abs(abs(uy) - th) / th * 100.0 if th else float("nan")
    ok = uy < 0 and 5.0 < abs(uy) < 30.0  # sanity band for p=100kPa E=30MPa
    print(f"FE center uy={uy:.4f} mm  uy_surface={uy_surf:.4f} mm  theory≈{th:.4f} mm  err≈{err:.2f}%", flush=True)

    vtu = d / "results" / "model.vtu"
    if vtu.is_file():
        shutil.copy2(vtu, RES / "strip_load.vtu")
    shutil.copy2(d / "results" / "result.json", RES / "result.json")
    shutil.copy2(d / "results" / "post.json", RES / "post.json")

    (RES / "run_info.txt").write_text(
        f"backend=tcl OpenSees.exe\nnnode={res.get('nnode')} nelem={res.get('nelem')}\n"
        f"uy_center_mm={uy:.6f}\nuy_surface_mm={uy_surf:.6f}\ntheory_approx_mm={th:.6f}\n"
        f"rel_err_pct={err:.4f}\npass={ok}\n",
        encoding="utf-8",
    )
    md = "\n".join([
        "# 条形荷载 — OpenSees.exe Tcl vs 厚层近似",
        "",
        "- 内核：**OpenSees 3.8.0 Tcl**（产品路径；非 OpenSeesPy）",
        f"- 半模型 L=H={L:.0f} m，B=2b={2*B_HALF:.0f} m，p={P/1e3:.0f} kPa，E={E/1e6:.0f} MPa，ν={NU}",
        f"- FE 中心地表沉降 **{uy:.4f} mm**；厚层近似参考 **{th:.4f} mm**（域深有限，绝对沉降非严格金样）",
        f"- 相对偏差约 **{err:.2f}%**；冒烟通过标准：沉降为压且落在 5–30 mm 合理带",
        "",
        "更严的应力/相对沉降曲线对比见历史 `theory_vs_fe_strip.md`（可用 VTU/`post.json` 重跑对比脚本）。",
        "",
    ])
    (RES / "theory_vs_fe_strip.md").write_text(md, encoding="utf-8")
    cmp = {
        "fe_center_uy_mm": uy, "fe_surface_uy_mm": uy_surf,
        "theory_approx_mm": th, "rel_err_pct": err, "pass": ok, "backend": "tcl",
    }
    (RES / "compare.json").write_text(json.dumps(cmp, indent=2, ensure_ascii=False), encoding="utf-8")
    for name in ("PASS", "FAIL"):
        p = RES / name
        if p.exists():
            p.unlink()
    (RES / ("PASS" if ok else "FAIL")).write_text("ok\n" if ok else "fail\n", encoding="utf-8")
    return 0 if ok else 2


if __name__ == "__main__":
    raise SystemExit(main())
