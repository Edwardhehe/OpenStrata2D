# -*- coding: utf-8 -*-
"""多层土分层回填压缩（MMC）— 当前程序（C# 写 Tcl，OpenSees.exe）+ 一维分层总和法。

产品 MohrCoulomb 写自制 nDMaterial MohrCoulomb。
  A) 超载分层总和（ρ=0，仅 q）：δ=Σ q H_i/E_oed,i
  B) 分层回填（激活上层自重）：界面沉降 ≈ Σ (γ_fill H_fill) H_i / E_oed,i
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
G = 9.81

W = 20.0
LAYERS = [
    # 与 M3 金样同量级模量；高黏聚保证 MMC 弹性侧限
    (1, "clay", -15.0, -10.0, 60.0e6, 0.30, 2000.0, 500.0e3, 28.0, 0.0),
    (2, "silt", -10.0, -5.0, 40.0e6, 0.30, 1900.0, 500.0e3, 25.0, 0.0),
    (3, "fill", -5.0, 0.0, 30.0e6, 0.30, 1800.0, 500.0e3, 30.0, 0.0),
]
Q = 50.0e3
NX, NY = 20, 6


def Eoed(E, nu):
    return E * (1 - nu) / ((1 + nu) * (1 - 2 * nu))


def theory_A():
    rows, tot = [], 0.0
    for i, name, y0, y1, E, nu, rho, c, phi, psi in LAYERS:
        H = y1 - y0
        Eo = Eoed(E, nu)
        d = Q * H / Eo
        tot += d
        rows.append({"id": i, "name": name, "H": H, "Eoed": Eo, "d_mm": d * 1000})
    return {"delta_mm": tot * 1000, "rows": rows}


def theory_B():
    *_, y0f, y1f, _, _, rhof, _, _, _ = LAYERS[-1]
    q = rhof * G * (y1f - y0f)
    rows, tot = [], 0.0
    for i, name, y0, y1, E, nu, rho, c, phi, psi in LAYERS[:-1]:
        H = y1 - y0
        Eo = Eoed(E, nu)
        d = q * H / Eo
        tot += d
        rows.append({"id": i, "name": name, "H": H, "Eoed": Eo, "d_mm": d * 1000})
    return {"q": q, "delta_mm": tot * 1000, "rows": rows}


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


def mat(i, name, E, nu, rho, c, phi, psi):
    return {"id": i, "name": name, "type": "MohrCoulomb", "E": E, "nu": nu, "rho": rho,
            "c": c, "phi": phi, "psi": psi, "k0": None}


def reg(i, name, outer, m):
    return {"id": i, "name": name, "outer": list(outer), "holes": [], "material_id": m,
            "geom_type": "polygon", "x0": None, "y0": None, "width": None, "height": None,
            "polygon": None, "water_table_y": None, "mesh_lc": None, "element_type": None, "mesh_group": None}


def load(i, name, typ, case=1, target="*", **kw):
    d = {"id": i, "name": name, "type": typ, "case_id": case, "target": target,
         "gx": None, "gy": None, "q1": None, "q2": None, "direction": "normal",
         "dx": None, "dy": None, "fx": None, "fy": None, "kh": None, "kv": None,
         "water_y": None, "gamma_w": None, "mz": None}
    d.update(kw)
    return d


def con(i, name, target, typ):
    return {"id": i, "name": name, "target": target, "type": typ,
            "ux": None, "uy": None, "kx": None, "ky": None, "case_id": None, "box": None}


def stage(i, name, seq, items=(), reset=False):
    return {"id": i, "name": name, "seq": seq, "reset_disp": reset, "water_y": None, "steps": None,
            "items": [{"kind": k, "target_id": t, "target_name": n, "action": a, "value": v}
                      for k, t, n, a, v in items]}


def base_model(g, regions, mats, loads, cons, ny):
    return {
        "g": G, "materials": mats, "regions": regions, "boundaries": [], "loads": loads,
        "constraints": cons,
        "cases": [{"id": 1, "name": "g", "stage": 1}, {"id": 2, "name": "sur", "stage": 1}],
        "combos": [], "solve_target": "all",
        "mesh": {"lc": 1.0, "nx": NX, "ny": ny, "element_type": "quad"},
        "points": [{"id": i, "x": x, "y": y} for i, (x, y) in g.P.items()],
        "edges": [{"id": i, "kind": "line", "start": a, "end": b, "cx": None, "cy": None,
                   "name": None, "seed_count": None, "seed_size": None, "seed_bias": None}
                  for i, (a, b) in g.E.items()],
        "embedded_lines": [], "structs": [], "refinements": [],
    }


def model_A_surcharge():
    g = Geo()
    regions, mats = [], []
    for i, name, y0, y1, E, nu, rho, c, phi, psi in LAYERS:
        regions.append(reg(i, name, g.poly([(0, y0), (W, y0), (W, y1), (0, y1)]), i))
        mats.append(mat(i, name, E, nu, 0.0, c, phi, psi))
    top = g.e((0, 0), (W, 0))
    base = g.e((0, -15), (W, -15))
    cons = [con(1, "base", f"E{base}", "fixed")]
    for x in (0.0, W):
        for y0, y1 in [(-15, -10), (-10, -5), (-5, 0)]:
            cons.append(con(len(cons) + 1, f"s{len(cons)}", f"E{g.e((x, y0), (x, y1))}", "fix_ux"))
    loads = [load(1, "gravity", "gravity", gy=-G),
             load(2, "sur", "edge_pressure", case=2, target=f"E{top}", q1=Q)]
    P = base_model(g, regions, mats, loads, cons, NY)
    P["analysis"] = "staged"
    P["stages"] = {"init": {"method": "none"}, "list": [
        stage(1, "no_sur", 0, [("load", 2, None, "deactivate", None)], reset=True),
        stage(2, "add_sur", 1, [("load", 2, None, "activate", None)]),
    ]}
    return P


def model_B_backfill():
    g = Geo()
    regions, mats = [], []
    for i, name, y0, y1, E, nu, rho, c, phi, psi in LAYERS:
        regions.append(reg(i, name, g.poly([(0, y0), (W, y0), (W, y1), (0, y1)]), i))
        mats.append(mat(i, name, E, nu, rho, c, phi, psi))
    base = g.e((0, -15), (W, -15))
    cons = [con(1, "base", f"E{base}", "fixed")]
    for x in (0.0, W):
        for y0, y1 in [(-15, -10), (-10, -5), (-5, 0)]:
            cons.append(con(len(cons) + 1, f"s{len(cons)}", f"E{g.e((x, y0), (x, y1))}", "fix_ux"))
    loads = [load(1, "gravity", "gravity", gy=-G)]
    P = base_model(g, regions, mats, loads, cons, NY)
    P["cases"] = [{"id": 1, "name": "g", "stage": 1}]
    P["analysis"] = "staged"
    P["stages"] = {"init": {"method": "none"}, "list": [
        stage(1, "foundation", 0, [("region", 3, "fill", "deactivate", None)], reset=True),
        stage(2, "backfill", 1, [("region", 3, "fill", "activate", None)]),
    ]}
    return P


def run_case(name, P, timeout=300):
    """交给 OpenStrata2D.exe：--params、剖分、C# Tcl 求解。"""
    d = OUT / f"tcl_{name}"
    if d.exists():
        shutil.rmtree(d)
    t0 = time.time()
    rc, text, d = solve_params(P, d, timeout=timeout)
    print(f" -> {name}: rc={rc} {time.time()-t0:.1f}s", flush=True)
    return rc, text, d


def post(d):
    return json.loads((d / "results" / "post.json").read_text(encoding="utf-8-sig"))


def _uy(disp, n):
    v = disp.get(n) or disp.get(str(n)) or disp.get(int(n))
    return v[1]


def mean_duy(po, st0, st1, y_ref):
    t0, t1 = po["targets"][st0]["disp"], po["targets"][st1]["disp"]
    vals = []
    for n, (x, y) in po["nodes"].items():
        if abs(y - y_ref) < 1e-6:
            vals.append(_uy(t1, n) - _uy(t0, n))
    return (sum(vals) / len(vals), min(vals), max(vals)) if vals else (float("nan"), None, None)


def main():
    HERE.joinpath("results").mkdir(parents=True, exist_ok=True)
    HERE.joinpath("scripts").mkdir(parents=True, exist_ok=True)
    if OUT.exists():
        shutil.rmtree(OUT)
    OUT.mkdir(parents=True)

    thA, thB = theory_A(), theory_B()
    print(f"theory A={thA['delta_mm']:.4f} mm; B={thB['delta_mm']:.4f} mm", flush=True)
    PA, PB = model_A_surcharge(), model_B_backfill()
    (HERE / "scripts" / "params_A_surcharge.json").write_text(json.dumps(PA, indent=2, ensure_ascii=False), encoding="utf-8")
    (HERE / "scripts" / "params_B_backfill.json").write_text(json.dumps(PB, indent=2, ensure_ascii=False), encoding="utf-8")

    rcA, outA, dA = run_case("A_surcharge", PA)
    rcB, outB, dB = run_case("B_backfill", PB)
    if rcA or rcB:
        if rcA:
            print(outA[-2000:])
        if rcB:
            print(outB[-2000:])
        raise SystemExit(1)

    poA, poB = post(dA), post(dB)
    meanA, mnA, mxA = mean_duy(poA, "stage:0", "stage:1", 0.0)
    meanB, mnB, mxB = mean_duy(poB, "stage:0", "stage:1", -5.0)
    errA = abs(abs(meanA) * 1000 - thA["delta_mm"]) / thA["delta_mm"] * 100
    errB = abs(abs(meanB) * 1000 - thB["delta_mm"]) / thB["delta_mm"] * 100
    okA, okB = errA < 5.0, errB < 5.0
    print(f"A: th={thA['delta_mm']:.4f} fe={meanA*1000:.4f} err={errA:.3f}% pass={okA}")
    print(f"B: th={thB['delta_mm']:.4f} fe={meanB*1000:.4f} err={errB:.3f}% pass={okB}")

    cmp = {
        "A_surcharge": {"theory_mm": thA["delta_mm"], "fe_mean_mm": meanA * 1000,
                        "fe_min_mm": mnA * 1000, "fe_max_mm": mxA * 1000,
                        "rel_err_pct": errA, "pass": okA, "theory": thA},
        "B_backfill": {"theory_mm": thB["delta_mm"], "fe_mean_mm": meanB * 1000,
                       "fe_min_mm": mnB * 1000, "fe_max_mm": mxB * 1000,
                       "rel_err_pct": errB, "pass": okB, "theory": thB},
        "pass": okA and okB,
    }
    (HERE / "results" / "compare.json").write_text(json.dumps(cmp, indent=2, ensure_ascii=False), encoding="utf-8")

    lines = [
        "# 多层土分层回填压缩（MMC）— 理论 vs OpenSees", "",
        f"- 工作副本：`{ROOT}`",
        "- 内核：**OpenSees 3.8.0 Tcl**（GEO2D_MECH_BACKEND=tcl）",
        "- 产品材料：`MohrCoulomb`（MMC/修正摩尔-库仑路径）",
        "- OpenSees：`nDMaterial MohrCoulomb`",
        "- 边界：底固定、两侧 fix_ux（侧限）", "",
        "## 分层参数", "",
        "| 层 | 名称 | y (m) | H | E (MPa) | ν | ρ | c (kPa) | φ | ψ | Eoed (MPa) |",
        "|---|---|---|---:|---:|---:|---:|---:|---:|---:|---:|",
    ]
    for i, name, y0, y1, E, nu, rho, c, phi, psi in LAYERS:
        lines.append(
            f"| {i} | {name} | [{y0},{y1}] | {y1-y0:.0f} | {E/1e6:.0f} | {nu} | {rho:.0f} | {c/1e3:.0f} | {phi:.0f} | {psi:.0f} | {Eoed(E,nu)/1e6:.2f} |"
        )
    lines += [
        "", "## 工况 A：超载分层总和（ρ=0）", "",
        f"q={Q/1e3:.0f} kPa。δ=Σ q H_i/E_oed,i = **{thA['delta_mm']:.4f} mm**",
        f"FE 地表 Δuy = **{meanA*1000:.4f} mm**，误差 **{errA:.3f}%** → {'通过' if okA else '未通过'}", "",
        "## 工况 B：分层回填", "",
        f"Δσ≈γ_fill H_fill={thB['q']/1e3:.1f} kPa。δ=**{thB['delta_mm']:.4f} mm**",
        f"FE 界面 y=-5 Δuy = **{meanB*1000:.4f} mm**，误差 **{errB:.3f}%** → {'通过' if okB else '未通过'}", "",
        "通过标准：相对误差 < 5%。", "",
        "## MMC ↔ OpenSees", "",
        "| 产品 UI | type | OpenSees | 说明 |",
        "|---|---|---|---|",
        "| 摩尔-库仑 | MohrCoulomb | nDMaterial MohrCoulomb | 自制插件 |",
        "| HardeningSoil | HardeningSoil | nDMaterial HardeningSoil | 插件，非本算例 |", "",
        "局限：施工阶段无 InitStressNDMaterial 时，K0 请求会改走重力加载。", "",
    ]
    text = "\n".join(lines)
    (HERE / "results" / "theory_vs_fe.md").write_text(text, encoding="utf-8")

    try:
        import matplotlib
        matplotlib.use("Agg")
        import matplotlib.pyplot as plt
        fig, ax = plt.subplots(figsize=(7, 4))
        labs = ["A 超载", "B 回填"]
        thv = [thA["delta_mm"], thB["delta_mm"]]
        fev = [abs(meanA) * 1000, abs(meanB) * 1000]
        x = range(2)
        ax.bar([i - 0.2 for i in x], thv, 0.4, label="理论")
        ax.bar([i + 0.2 for i in x], fev, 0.4, label="OpenSees FE")
        ax.set_xticks(list(x)); ax.set_xticklabels(labs)
        ax.set_ylabel("沉降 (mm)"); ax.set_title("MMC 分层压缩：理论 vs FE")
        ax.legend(); ax.grid(True, axis="y", alpha=0.3)
        fig.tight_layout()
        fig.savefig(HERE / "results" / "theory_vs_fe.png", dpi=140)
        plt.close()
    except Exception as e:
        print("plot skip", e)

    (HERE / "results" / ("PASS" if cmp["pass"] else "FAIL")).write_text(
        "ok\n" if cmp["pass"] else "fail\n", encoding="utf-8")
    raise SystemExit(0 if cmp["pass"] else 2)


if __name__ == "__main__":
    main()
