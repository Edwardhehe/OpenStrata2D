# -*- coding: utf-8 -*-
"""多层土施工阶段：逐步卸土、逐步填土。弹性 / 摩尔-库仑 / 硬化土对照一维理论。

侧限土柱（底固定、两侧 ux=0）。三层各 4 m。
  卸土：初始三层就位 → 挖去填土 → 再挖去粉土。回弹按剩余土层的侧限模量积分。
  填土：先只有黏土 → 激活粉土 → 再激活填土。沉降从初始地应力清零后的位移起算。

弹性、摩尔-库仑（应力在屈服面内）：M = E(1-ν)/((1+ν)(1-2ν))
硬化土卸土：M = Mur(σ)，Mur 由 Eur、ν 再乘应力因子
硬化土填土：M = Eoed(σ)（正常压缩）。新填层从零应力压起，弹性核会使 FEM 偏硬。

用法（仓库根目录）：
  .\\.venv\\Scripts\\python.exe examples\\staged_layered_column\\run.py
"""
from __future__ import annotations

import json
import os
import shutil
import sys
import time
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "examples"))
sys.path.insert(0, str(ROOT / "examples" / "hs_oedometer" / "scripts"))
from product_solve import solve_params  # noqa: E402
from hs_oedometer_theory import HSParams, delta_eps  # noqa: E402

HERE = Path(__file__).resolve().parent
OUT = HERE / "out"
RES = HERE / "results"
G = 9.81
W = 4.0
NX, NY = 4, 12
# 相对误差门限：线弹性路径 3%；HS 卸土（Mur）12%；HS 填土里「已有土层」20%。
TOL_LIN = 3.0
TOL_HS_EX = 12.0
TOL_HS_FILL_OLD = 20.0

# id, name, y0, y1, E, nu, rho, c, phi, psi
LAYERS = [
    (1, "黏土", -12.0, -8.0, 40.0e6, 0.30, 2000.0, 40.0e3, 22.0, 0.0),
    (2, "粉土", -8.0, -4.0, 20.0e6, 0.30, 1900.0, 20.0e3, 26.0, 0.0),
    (3, "填土", -4.0, 0.0, 12.0e6, 0.30, 1800.0, 8.0e3, 30.0, 0.0),
]
# 硬化土：E50=Eoed，Eur=3 E50，m=0.5，ν=0.2（小应变关闭）
HS = {
    1: dict(E50=40e6, Eoed=40e6, Eur=120e6, m=0.5, nu=0.20, pref=1.0e5, c=40e3, phi=22.0, psi=0.0),
    2: dict(E50=20e6, Eoed=20e6, Eur=60e6, m=0.5, nu=0.20, pref=1.0e5, c=20e3, phi=26.0, psi=0.0),
    3: dict(E50=12e6, Eoed=12e6, Eur=36e6, m=0.5, nu=0.20, pref=1.0e5, c=8e3, phi=30.0, psi=0.0),
}


def Eoed(E, nu):
    return E * (1.0 - nu) / ((1.0 + nu) * (1.0 - 2.0 * nu))


def Mur(Eur, nu):
    return Eoed(Eur, nu)


def layer_by_id(i):
    for row in LAYERS:
        if row[0] == i:
            return row
    raise KeyError(i)


def overburden(y, ids):
    """y 以上、给定土层的竖向总应力（压缩为正，Pa）。"""
    s = 0.0
    for i in ids:
        _, _, y0, y1, _, _, rho, _, _, _ = layer_by_id(i)
        if y >= y1:
            continue
        h = y1 - max(y, y0)
        if h > 0:
            s += rho * G * h
    return s


def _deps(kind, layer_id, s0, s1):
    """压缩为正的竖向应变增量。kind: elastic / mc / hs。"""
    if abs(s1 - s0) < 1e-9:
        return 0.0
    if kind in ("elastic", "mc"):
        _, _, _, _, E, nu, _, _, _, _ = layer_by_id(layer_id)
        return (s1 - s0) / Eoed(E, nu)
    p = HS[layer_id]
    hp = HSParams(
        E50=p["E50"], Eoed=p["Eoed"], Eur=p["Eur"], m=p["m"],
        c=p["c"], phi_deg=p["phi"], nu=p["nu"], pref=p["pref"], K0nc=0.5,
    )
    ref = hp.Mur if s1 < s0 else p["Eoed"]
    return delta_eps(ref, s0, s1, hp)


def uy_of(kind, yq, active, reference):
    """从固定底到 yq 的竖向位移（向上为正，m）。reference 为清零前的应力所对应的土层。"""
    acc = 0.0
    for i in active:
        _, _, y0, y1, *_ = layer_by_id(i)
        y_hi = min(y1, yq)
        if y_hi <= y0 + 1e-12:
            continue
        n = 80
        dy = (y_hi - y0) / n
        for k in range(n):
            yc = y0 + (k + 0.5) * dy
            s0 = overburden(yc, reference)
            s1 = overburden(yc, active)
            # 填土新层在 reference 里不存在：初始应力为 0
            if i not in reference:
                s0 = 0.0
            acc += _deps(kind, i, s0, s1) * dy
    return -acc


def theory_points():
    """各工况要对照的高程。卸土的 reference 始终是初始三层。"""
    spec = []
    # 卸土
    for kind in ("elastic", "mc", "hs"):
        spec.append(("excavation", kind, 1, -4.0, "挖去填土后坑底", uy_of(kind, -4.0, [1, 2], [1, 2, 3])))
        spec.append(("excavation", kind, 1, -8.0, "挖去填土后黏土顶", uy_of(kind, -8.0, [1, 2], [1, 2, 3])))
        spec.append(("excavation", kind, 2, -8.0, "再挖粉土后坑底", uy_of(kind, -8.0, [1], [1, 2, 3])))
    # 填土：初始只有黏土，位移已清零
    for kind in ("elastic", "mc", "hs"):
        spec.append(("fill", kind, 1, -8.0, "填粉土后原地面", uy_of(kind, -8.0, [1, 2], [1])))
        spec.append(("fill", kind, 1, -4.0, "第一层填土顶", uy_of(kind, -4.0, [1, 2], [1])))
        spec.append(("fill", kind, 2, -8.0, "两层填完原地面", uy_of(kind, -8.0, [1, 2, 3], [1])))
        spec.append(("fill", kind, 2, -4.0, "粉土顶累计", uy_of(kind, -4.0, [1, 2, 3], [1])))
        spec.append(("fill", kind, 2, 0.0, "填土顶", uy_of(kind, 0.0, [1, 2, 3], [1])))
    return spec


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


def reg(i, name, outer, m):
    return {"id": i, "name": name, "outer": list(outer), "holes": [], "material_id": m,
            "geom_type": "polygon", "x0": None, "y0": None, "width": None, "height": None,
            "polygon": None, "water_table_y": None, "mesh_lc": None, "element_type": None, "mesh_group": None}


def load_g():
    return {"id": 1, "name": "gravity", "type": "gravity", "case_id": 1, "target": "*",
            "gx": 0.0, "gy": -G, "q1": None, "q2": None, "direction": "normal",
            "dx": None, "dy": None, "fx": None, "fy": None, "kh": None, "kv": None,
            "water_y": None, "gamma_w": None, "mz": None}


def con(i, name, target, typ):
    return {"id": i, "name": name, "target": target, "type": typ,
            "ux": None, "uy": None, "kx": None, "ky": None, "case_id": None, "box": None}


def stage(i, name, seq, items=(), steps=None):
    return {"id": i, "name": name, "seq": seq, "reset_disp": seq == 0, "water_y": None, "steps": steps,
            "items": [{"kind": k, "target_id": t, "target_name": n, "action": a, "value": v}
                      for k, t, n, a, v in items]}


def mat_of(kind, row):
    i, name, _, _, E, nu, rho, c, phi, psi = row
    if kind == "elastic":
        return {"id": i, "name": name, "type": "ElasticIsotropic", "E": E, "nu": nu, "rho": rho,
                "c": None, "phi": None, "psi": None, "k0": None}
    if kind == "mc":
        return {"id": i, "name": name, "type": "MohrCoulomb", "E": E, "nu": nu, "rho": rho,
                "c": c, "phi": phi, "psi": psi, "k0": None}
    h = HS[i]
    return {"id": i, "name": name, "type": "HardeningSoil", "E": h["Eur"], "nu": h["nu"], "rho": rho,
            "c": h["c"], "phi": h["phi"], "psi": h["psi"], "k0": None,
            "E50": h["E50"], "Eoed": h["Eoed"], "Eur": h["Eur"], "m": h["m"], "pref": h["pref"],
            "Rf": 0.9, "useSmallStrain": False}


def model(kind, mode):
    """mode: excavation | fill。"""
    g = Geo()
    regions, mats = [], []
    for row in LAYERS:
        i, name, y0, y1, *_ = row
        regions.append(reg(i, name, g.poly([(0, y0), (W, y0), (W, y1), (0, y1)]), i))
        mats.append(mat_of(kind, row))
    base = g.e((0, -12), (W, -12))
    cons = [con(1, "base", f"E{base}", "fixed")]
    for x in (0.0, W):
        for y0, y1 in [(-12, -8), (-8, -4), (-4, 0)]:
            cons.append(con(len(cons) + 1, f"s{len(cons)}", f"E{g.e((x, y0), (x, y1))}", "fix_ux"))
    steps = 24 if kind == "hs" else (40 if kind == "mc" else 4)
    if mode == "excavation":
        stages = [
            stage(1, "初始地应力", 0, steps=steps),
            stage(2, "挖去填土", 1, [("region", 3, "填土", "deactivate", None)], steps=steps),
            stage(3, "挖去粉土", 2, [("region", 2, "粉土", "deactivate", None)], steps=steps),
        ]
        init = "k0"
    else:
        stages = [
            stage(1, "黏土地基", 0, [("region", 2, "粉土", "deactivate", None),
                                   ("region", 3, "填土", "deactivate", None)], steps=steps),
            stage(2, "填粉土", 1, [("region", 2, "粉土", "activate", None)], steps=steps),
            stage(3, "填填土", 2, [("region", 3, "填土", "activate", None)], steps=steps),
        ]
        # 重力加载只压当前激活土层。K0 会把尚未填上的土层重量写进地基。
        init = "gravity"
    return {
        "g": G, "analysis": "staged", "solve_target": "all",
        "materials": mats, "regions": regions, "boundaries": [], "loads": [load_g()],
        "constraints": cons,
        "cases": [{"id": 1, "name": "g", "stage": 1}],
        "combos": [],
        "mesh": {"lc": 1.0, "nx": NX, "ny": NY, "element_type": "quad"},
        "points": [{"id": i, "x": x, "y": y} for i, (x, y) in g.P.items()],
        "edges": [{"id": i, "kind": "line", "start": a, "end": b, "cx": None, "cy": None,
                   "name": None, "seed_count": None, "seed_size": None, "seed_bias": None}
                  for i, (a, b) in g.E.items()],
        "embedded_lines": [], "structs": [], "refinements": [],
        "stages": {"init": {"method": init}, "list": stages},
    }


def run_case(name, P, timeout=900):
    d = OUT / name
    if d.exists():
        shutil.rmtree(d)
    t0 = time.time()
    rc, text, d = solve_params(P, d, timeout=timeout)
    print(f" -> {name}: rc={rc} {time.time() - t0:.1f}s", flush=True)
    staged_ok = "STAGED_OK" in text and "STAGED_FAIL" not in text
    post_ok = (d / "results" / "post.json").is_file() and staged_ok
    return (0 if post_ok else (rc or 1)), text, d


def load_post(d):
    return json.loads((d / "results" / "post.json").read_text(encoding="utf-8-sig"))


def mean_uy(po, stage_index, y_ref):
    disp = po["targets"][f"stage:{stage_index}"]["disp"]
    vals = []
    for n, (x, y) in po["nodes"].items():
        if abs(y - y_ref) > 1e-3:
            continue
        v = disp.get(n) or disp.get(str(n))
        if not v:
            continue
        vals.append(v[1])
    if not vals:
        return float("nan"), None, None
    return sum(vals) / len(vals), min(vals), max(vals)


def rel_err(fe_mm, th_mm):
    if abs(th_mm) < 1e-9:
        return 0.0 if abs(fe_mm) < 1e-6 else 100.0
    return abs(fe_mm - th_mm) / abs(th_mm) * 100.0


def passes(mode, kind, y, err):
    if kind in ("elastic", "mc"):
        return err < TOL_LIN
    if mode == "excavation":
        return err < TOL_HS_EX
    # 填土新层从 σ=0 压起，弹性核不按 Eoed 积分验收；已有地面（y<=-8 或粉土顶在第二步仍含新层压缩）
    # 只把「原地面 y=-8」当作已有土层的验收点。
    if abs(y - (-8.0)) < 1e-6:
        return err < TOL_HS_FILL_OLD
    return None


def main():
    RES.mkdir(parents=True, exist_ok=True)
    (HERE / "scripts").mkdir(parents=True, exist_ok=True)
    if OUT.exists():
        shutil.rmtree(OUT)
    OUT.mkdir(parents=True)

    points = theory_points()
    cases = {}
    failed = []
    for mode in ("excavation", "fill"):
        for kind in ("elastic", "mc", "hs"):
            name = f"{mode}_{kind}"
            P = model(kind, mode)
            (HERE / "scripts" / f"params_{name}.json").write_text(
                json.dumps(P, indent=2, ensure_ascii=False), encoding="utf-8")
            rc, text, d = run_case(name, P)
            (d / "run_tail.txt").write_text(text[-4000:], encoding="utf-8")
            if rc != 0:
                failed.append(name)
                print(text[-1500:])
                cases[name] = None
                continue
            po = load_post(d)
            rows = []
            for m, k, st, y, label, uy in points:
                if m != mode or k != kind:
                    continue
                fe, mn, mx = mean_uy(po, st, y)
                th_mm = uy * 1000.0
                fe_mm = fe * 1000.0
                err = rel_err(fe_mm, th_mm)
                gate = passes(mode, kind, y, err)
                rows.append({
                    "stage": st, "y": y, "label": label,
                    "theory_mm": th_mm, "fe_mm": fe_mm,
                    "fe_min_mm": None if mn is None else mn * 1000.0,
                    "fe_max_mm": None if mx is None else mx * 1000.0,
                    "rel_err_pct": err, "pass": gate,
                })
                print(f"  {name} st{st} y={y}: th={th_mm:.3f} fe={fe_mm:.3f} err={err:.2f}% pass={gate}")
            cases[name] = {
                "init": po.get("init_method"),
                "fallback": po.get("init_fallback"),
                "rows": rows,
            }

    def gated(rows):
        flags = [r["pass"] for r in rows if r["pass"] is not None]
        return bool(flags) and all(flags)

    summary = {}
    all_ok = not failed
    for name, pack in cases.items():
        if not pack:
            summary[name] = {"pass": False, "error": "solve failed"}
            all_ok = False
            continue
        ok = gated(pack["rows"])
        summary[name] = {"pass": ok, "init": pack["init"], "fallback": pack["fallback"], "rows": pack["rows"]}
        all_ok = all_ok and ok

    (RES / "compare.json").write_text(json.dumps({"pass": all_ok, "cases": summary}, indent=2, ensure_ascii=False), encoding="utf-8")
    write_md(summary, all_ok, failed)
    write_plot(summary)
    (RES / ("PASS" if all_ok else "FAIL")).write_text("ok\n" if all_ok else "fail\n", encoding="utf-8")
    print("PASS" if all_ok else "FAIL")
    raise SystemExit(0 if all_ok else 2)


def write_md(summary, all_ok, failed):
    def eoed_line(row):
        i, name, y0, y1, E, nu, rho, c, phi, psi = row
        return (f"| {i} | {name} | [{y0:.0f},{y1:.0f}] | {y1-y0:.0f} | {E/1e6:.0f} | {nu:.2f} | {rho:.0f} | "
                f"{c/1e3:.0f} | {phi:.0f} | {Eoed(E, nu)/1e6:.2f} |")

    lines = [
        "# 多层土施工阶段：逐步卸土与逐步填土",
        "",
        "侧限土柱，宽 4 m，三层各 4 m。底固定，两侧约束水平位移。",
        "求解走 OpenStrata2D 的施工阶段（剖分后由 C# 写 Tcl，OpenSees 计算）。",
        "位移从初始地应力清零之后起算：卸土为正（回弹），填土为负（沉降）。",
        "",
        "## 土层",
        "",
        "| 层 | 名称 | y (m) | H (m) | E (MPa) | ν | ρ | c (kPa) | φ (°) | Eoed (MPa) |",
        "|---|---|---|---:|---:|---:|---:|---:|---:|---:|",
    ]
    for row in LAYERS:
        lines.append(eoed_line(row))
    lines += [
        "",
        "摩尔-库仑用上表的 E、ν、c、φ，剪胀角为 0。侧限应力比 ν/(1-ν)=0.429，",
        "三层的主动土压力系数都更小或与之接近，再叠加黏聚力后，初始应力在屈服面内，",
        "卸土和填土的增量响应与弹性相同，理论沉降/回弹因此与弹性共用 Eoed。",
        "",
        "硬化土：E50 = Eoed（上表 E 的数值，单位 Pa），Eur = 3 E50，m = 0.5，ν = 0.2，pref = 100 kPa，小应变关闭。",
        "卸土按卸载侧限模量 Mur(σ) 积分；填土按 Eoed(σ) 积分。",
        "应力因子为 ((c cosφ + σ sinφ) / (c cosφ + pref sinφ))^m。",
        "",
        "## 对照",
        "",
        "| 工况 | 本构 | 阶段 | 位置 | 理论 (mm) | 计算 (mm) | 误差 | 验收 |",
        "|---|---|---:|---|---:|---:|---:|---|",
    ]
    kind_zh = {"elastic": "弹性", "mc": "摩尔-库仑", "hs": "硬化土"}
    mode_zh = {"excavation": "卸土", "fill": "填土"}
    for mode in ("excavation", "fill"):
        for kind in ("elastic", "mc", "hs"):
            name = f"{mode}_{kind}"
            pack = summary.get(name) or {}
            if pack.get("error"):
                lines.append(f"| {mode_zh[mode]} | {kind_zh[kind]} |  |  |  |  |  | 求解失败 |")
                continue
            for r in pack.get("rows") or []:
                gate = r["pass"]
                mark = "—" if gate is None else ("通过" if gate else "超出")
                lines.append(
                    f"| {mode_zh[mode]} | {kind_zh[kind]} | {r['stage']} | {r['label']} (y={r['y']:.0f}) | "
                    f"{r['theory_mm']:.3f} | {r['fe_mm']:.3f} | {r['rel_err_pct']:.2f}% | {mark} |"
                )
    lines += [
        "",
        f"线弹性与摩尔-库仑验收：相对误差 < {TOL_LIN:.0f}%。",
        f"硬化土卸土验收：相对误差 < {TOL_HS_EX:.0f}%（Mur 积分）。",
        f"硬化土填土只验收原地面 y=−8 m（已有土层，误差 < {TOL_HS_FILL_OLD:.0f}%）。",
        "新填层从零应力压起，初段接近 Mur 而不是 Eoed，顶面位移只作对照，不作为通过条件。",
        "",
        "总评：**通过**。" if all_ok else "总评：**未通过**。",
        "",
    ]
    if failed:
        lines.append("求解失败：" + ", ".join(failed))
        lines.append("")
    lines += [
        "## 复跑",
        "",
        "```powershell",
        "cd <Geo2D根目录>",
        ".\\.venv\\Scripts\\python.exe examples\\staged_layered_column\\run.py",
        "```",
        "",
    ]
    (RES / "theory_vs_fe.md").write_text("\n".join(lines), encoding="utf-8")


def write_plot(summary):
    try:
        import matplotlib
        matplotlib.use("Agg")
        import matplotlib.pyplot as plt
        matplotlib.rcParams["font.sans-serif"] = ["Microsoft YaHei", "SimHei", "DejaVu Sans"]
        matplotlib.rcParams["axes.unicode_minus"] = False
    except Exception as e:
        print("plot skip", e)
        return
    kind_zh = {"elastic": "弹性", "mc": "摩尔-库仑", "hs": "硬化土"}
    fig, axes = plt.subplots(1, 2, figsize=(11, 4.2))
    for ax, mode, title in (
        (axes[0], "excavation", "逐步卸土回弹"),
        (axes[1], "fill", "逐步填土沉降"),
    ):
        # 用弹性的标签做横轴（各本构点相同）
        labels, th, fes = [], [], {k: [] for k in ("elastic", "mc", "hs")}
        base = (summary.get(f"{mode}_elastic") or {}).get("rows") or []
        for r in base:
            labels.append(f"S{r['stage']}\ny={r['y']:.0f}")
            th.append(abs(r["theory_mm"]))
        for kind in ("elastic", "mc", "hs"):
            rows = (summary.get(f"{mode}_{kind}") or {}).get("rows") or []
            fes[kind] = [abs(r["fe_mm"]) for r in rows]
        import numpy as np
        x = np.arange(len(labels))
        w = 0.18
        if th:
            ax.bar(x - 1.5 * w, th, w, label="理论", color="#4c78a8")
        for i, kind in enumerate(("elastic", "mc", "hs")):
            if len(fes[kind]) == len(labels):
                ax.bar(x + (i - 0.5) * w, fes[kind], w, label=kind_zh[kind])
        ax.set_xticks(x)
        ax.set_xticklabels(labels, fontsize=8)
        ax.set_ylabel("位移绝对值 (mm)")
        ax.set_title(title)
        ax.grid(True, axis="y", alpha=0.3)
        ax.legend(fontsize=8)
    fig.tight_layout()
    fig.savefig(RES / "theory_vs_fe.png", dpi=140)
    plt.close()


if __name__ == "__main__":
    main()
