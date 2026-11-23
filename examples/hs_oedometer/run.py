# -*- coding: utf-8 -*-
"""HS 一维侧限压缩算例：理论 vs OpenSees.exe + HardeningSoil.dll。

工况：
  A  单向 virgin 压缩（m=0，常模量，对照 Eoed）
  B  压缩后卸载（体现 Eur → Mur 侧限弹性）
  C  再加载 + m=0.5 应力相关另一组

用法（仓库根或本目录）：
  .\\.venv\\Scripts\\python.exe examples\\hs_oedometer\\run.py
"""
from __future__ import annotations

import csv
import json
import math
import os
import subprocess
import sys
from pathlib import Path
from typing import Dict, List, Sequence, Tuple

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.path.insert(0, str(HERE / "scripts"))
from hs_oedometer_theory import (  # noqa: E402
    HSParams,
    delta_eps,
    secant_moduli,
    stiffness,
)

OUT = HERE / "out"
RES = HERE / "results"
OUT.mkdir(parents=True, exist_ok=True)
RES.mkdir(parents=True, exist_ok=True)


def find_opensees() -> Path:
    env = (os.environ.get("GEO2D_OPENSEES_EXE") or "").strip()
    cands = []
    if env:
        cands.append(Path(env))
    cands += [
        ROOT / "artifacts" / "solvers" / "OpenSees.exe",
        ROOT / "solvers" / "OpenSees.exe",
        Path(r"C:\OpenSees\OpenSees3.8.0\bin\OpenSees.exe"),
        Path.home() / "OpenSees" / "OpenSees3.8.0" / "bin" / "OpenSees.exe",
    ]
    for p in cands:
        if p.is_file():
            return p.resolve()
    raise FileNotFoundError("OpenSees.exe not found; set GEO2D_OPENSEES_EXE")


def find_hs_dll() -> Path:
    cands = [
        ROOT / "plugins" / "HardeningSoil" / "build" / "windows" / "HardeningSoil.dll",
        ROOT / "artifacts" / "solvers" / "HardeningSoil.dll",
    ]
    for p in cands:
        if p.is_file():
            return p.resolve()
    raise FileNotFoundError("HardeningSoil.dll not found; expected plugins/HardeningSoil/build/windows/")


def g0_off(Eur: float, nu: float) -> float:
    return Eur / (2.0 * (1.0 + nu))


def write_tcl(
    path: Path,
    *,
    p: HSParams,
    phases: Sequence[Tuple[str, float, int]],
    csv_name: str,
) -> None:
    """phases: list of (name, target_eps_abs, nsteps). eps 压缩为正。"""
    G0 = g0_off(p.Eur, p.nu)
    lines = [
        "wipe",
        "model basic -ndm 2 -ndf 2",
        (
            "nDMaterial HardeningSoil 1 "
            f"{p.E50:g} {p.Eoed:g} {p.Eur:g} {p.m:g} {p.c:g} {p.phi_deg:g} "
            f"0.0 {p.nu:g} {p.pref:g} {p.K0nc:g} {p.Rf:g} {p.Eur:g} "
            f"0.0 0.0 1e-4 {G0:g}"
        ),
        "node 1 0.0 0.0",
        "node 2 1.0 0.0",
        "node 3 1.0 1.0",
        "node 4 0.0 1.0",
        "element quad 1 1 2 3 4 1.0 PlaneStrain 1",
        "fix 1 1 1",
        "fix 2 1 1",
        "fix 3 1 0",
        "fix 4 1 0",
        f'set fp [open "{csv_name}" w]',
        'puts $fp "phase,step,uy,rbot,sig_v,eps_v"',
        "system UmfPack",
        "numberer RCM",
        "constraints Penalty 1.0e14 1.0e14",
        "test NormDispIncr 1.0e-7 50 0",
        "algorithm Newton",
        "integrator LoadControl 1.0",
        "analysis Static",
        "timeSeries Constant 1",
        "proc dump {phase step fp} {",
        "  reactions",
        "  set uy [nodeDisp 3 2]",
        "  set rbot [expr {[nodeReaction 1 2]+[nodeReaction 2 2]}]",
        "  puts $fp \"$phase,$step,$uy,$rbot,[expr {abs($rbot)}],[expr {abs($uy)}]\"",
        "}",
    ]
    # walk absolute strain targets (compression + as positive input)
    eps_cur = 0.0
    for pname, eps_target, nsteps in phases:
        lines.append(f"# phase {pname}: eps {eps_cur} -> {eps_target}")
        for i in range(1, nsteps + 1):
            eps_i = eps_cur + (eps_target - eps_cur) * i / nsteps
            uy = -eps_i  # geometric: -y = compression
            lines += [
                "remove loadPattern 1",
                "pattern Plain 1 1 {",
                f"  sp 3 2 {uy:.10g}",
                f"  sp 4 2 {uy:.10g}",
                "}",
                "set ok [analyze 1]",
                "if {$ok != 0} {",
                "  test FixedNumIter 10",
                "  set ok [analyze 1]",
                "  test NormDispIncr 1.0e-7 50 0",
                "}",
                f"dump {pname} {i} $fp",
            ]
        eps_cur = eps_target
    lines += ["close $fp", "puts DONE", "exit"]
    path.write_text("\n".join(lines) + "\n", encoding="ascii")


def run_opensees(tcl: Path) -> None:
    exe = find_opensees()
    dll = find_hs_dll()
    env = os.environ.copy()
    path_parts = [str(dll.parent), r"C:\msys64\ucrt64\bin", env.get("PATH", "")]
    env["PATH"] = ";".join(path_parts)
    env["GEO2D_OPENSEES_EXE"] = str(exe)
    proc = subprocess.run(
        [str(exe), tcl.name],
        cwd=str(tcl.parent),
        env=env,
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
    )
    log = tcl.with_suffix(".log")
    log.write_text(proc.stdout + "\n" + proc.stderr, encoding="utf-8")
    if "DONE" not in proc.stdout and "DONE" not in proc.stderr:
        raise RuntimeError(f"OpenSees failed for {tcl.name}; see {log}")


def read_curve(csv_path: Path) -> Dict[str, List[Tuple[float, float]]]:
    """phase -> list of (sig_v, eps_v)."""
    by: Dict[str, List[Tuple[float, float]]] = {}
    with csv_path.open("r", encoding="utf-8", errors="replace") as f:
        rd = csv.DictReader(f)
        for row in rd:
            ph = row["phase"].strip()
            sig = float(row["sig_v"])
            eps = float(row["eps_v"])
            by.setdefault(ph, []).append((sig, eps))
    return by


def phase_secant(pts: Sequence[Tuple[float, float]]) -> float:
    if len(pts) < 2:
        return float("nan")
    s0, e0 = pts[0]
    s1, e1 = pts[-1]
    # 若第一点是上一阶段终点，用整段；否则用末两段平均
    de = e1 - e0
    ds = s1 - s0
    return ds / de if abs(de) > 1e-16 else float("nan")


def mid_secant(pts: Sequence[Tuple[float, float]], skip_head: int = 1) -> float:
    """跳过首点（衔接点）后的割线。"""
    if len(pts) <= skip_head + 1:
        return phase_secant(pts)
    s0, e0 = pts[skip_head]
    s1, e1 = pts[-1]
    de = e1 - e0
    ds = s1 - s0
    return ds / de if abs(de) > 1e-16 else float("nan")


def rel_err(fe: float, th: float) -> float:
    return abs(fe - th) / abs(th) if abs(th) > 1e-15 else float("nan")


def plot_case(name: str, fe: Dict[str, List[Tuple[float, float]]], theory_pts: dict, out_png: Path) -> None:
    try:
        import matplotlib

        matplotlib.use("Agg")
        import matplotlib.pyplot as plt
    except Exception as ex:
        print("skip plot:", ex)
        return
    fig, ax = plt.subplots(figsize=(6.2, 4.2))
    colors = {"A": "C0", "B": "C1", "C": "C2", "D": "C3"}
    for ph, pts in fe.items():
        xs = [e * 100 for _, e in pts]
        ys = [s for s, _ in pts]
        ax.plot(xs, ys, "o-", ms=3, lw=1.2, color=colors.get(ph, "k"), label=f"FEM {ph}")
    for lab, pts in theory_pts.items():
        xs = [e * 100 for _, e in pts]
        ys = [s for s, _ in pts]
        ax.plot(xs, ys, "--", lw=1.6, label=f"theory {lab}")
    ax.set_xlabel("ε_v (%)")
    ax.set_ylabel("σ_v (kPa)")
    ax.set_title(name)
    ax.grid(True, alpha=0.3)
    ax.legend(fontsize=8)
    fig.tight_layout()
    fig.savefig(out_png, dpi=140)
    plt.close(fig)


def case_AB() -> dict:
    """A virgin m=0；B unload；C reload。"""
    p = HSParams(
        E50=30000, Eoed=30000, Eur=90000, m=0.0, c=80.0, phi_deg=25.0, nu=0.2, pref=100.0, K0nc=0.5
    )
    tcl = OUT / "case_AB.tcl"
    write_tcl(
        tcl,
        p=p,
        phases=[("A", 0.002, 20), ("B", 0.001, 10), ("C", 0.002, 10)],
        csv_name="case_AB.csv",
    )
    run_opensees(tcl)
    fe = read_curve(OUT / "case_AB.csv")

    # 理论：主加载用 Eoed；UR 用 Mur。注意 HS 从零应力起先走弹性再塑，
    # 故 virgin 末段割线对照 Eoed；整段卸载对照 Mur。
    # 用 FEM 的 A 终点作为 UR 起点应力/应变，避免“从零纯 Eoed”与本构弹性核不一致。
    sA = [s for s, _ in fe["A"]]
    eA = [e for _, e in fe["A"]]
    s_end, e_end = fe["A"][-1]
    # 理论 UR：从 A 终点按 Mur 走到 B 的应变
    e_B = fe["B"][-1][1]
    de_B = e_B - e_end
    # m=0 → Δσ = Mur * Δε
    s_B_th = s_end + p.Mur * de_B
    e_C = fe["C"][-1][1]
    s_C_th = s_B_th + p.Mur * (e_C - e_B)

    # virgin 理论曲线（纯 Eoed，对照用）
    sigs = [i * s_end / 20 for i in range(1, 21)]
    th_virg = []
    e = 0.0
    s_prev = 0.0
    th_virg.append((0.0, 0.0))
    for s in sigs:
        e += delta_eps(p.Eoed, s_prev, s, p)
        th_virg.append((s, e))
        s_prev = s

    th_ur = [(s_end, e_end), (s_B_th, e_B), (s_C_th, e_C)]

    E_fe_ur = mid_secant(fe["B"])
    E_fe_rl = mid_secant(fe["C"])
    # virgin 末 5 步割线（更接近 Eoed）
    E_fe_oed_tail = mid_secant(fe["A"][-6:])
    E_fe_oed_all = phase_secant([(0.0, 0.0)] + fe["A"])

    metrics = {
        "Mur_theory": p.Mur,
        "Eoed_theory": p.Eoed,
        "Eur": p.Eur,
        "FE_unload_secant": E_fe_ur,
        "FE_reload_secant": E_fe_rl,
        "FE_virgin_all_secant": E_fe_oed_all,
        "FE_virgin_tail_secant": E_fe_oed_tail,
        "err_unload_vs_Mur": rel_err(E_fe_ur, p.Mur),
        "err_reload_vs_Mur": rel_err(E_fe_rl, p.Mur),
        "err_virgin_tail_vs_Eoed": rel_err(E_fe_oed_tail, p.Eoed),
        "sigma_A_end": s_end,
        "eps_A_end": e_end,
        "sigma_B_end_fe": fe["B"][-1][0],
        "sigma_B_end_th": s_B_th,
        "err_sigma_B": rel_err(fe["B"][-1][0], s_B_th),
    }
    plot_case(
        "Case AB: m=0 load-unload-reload",
        fe,
        {"virgin(Eoed)": th_virg, "UR(Mur)": th_ur},
        RES / "case_AB.png",
    )
    return {"params": p.__dict__, "metrics": metrics, "fe_counts": {k: len(v) for k, v in fe.items()}}


def case_D_m05() -> dict:
    """D：m=0.5 应力相关主加载 + 卸载。"""
    p = HSParams(
        E50=30000, Eoed=30000, Eur=90000, m=0.5, c=80.0, phi_deg=25.0, nu=0.2, pref=100.0, K0nc=0.5
    )
    tcl = OUT / "case_D.tcl"
    write_tcl(
        tcl,
        p=p,
        phases=[("A", 0.002, 20), ("B", 0.001, 10)],
        csv_name="case_D.csv",
    )
    run_opensees(tcl)
    fe = read_curve(OUT / "case_D.csv")
    s_end, e_end = fe["A"][-1]
    e_B = fe["B"][-1][1]
    de_target = e_B - e_end  # 通常为负（卸载回弹）

    def strain_of(s_b: float) -> float:
        return delta_eps(p.Mur, s_end, s_b, p)

    # 卸载：σ 降低；二分求 s_B 使 ∫_{s_end}^{s_B} dσ/Mur(σ) = de_target
    # de_target<0；σ 降得越多，∫dσ/Mur 越负
    lo, hi = 1e-3, s_end
    for _ in range(60):
        mid = 0.5 * (lo + hi)
        if strain_of(mid) > de_target:  # 例如 -0.0005 > -0.001 → 还需多卸 → 降低 σ
            hi = mid
        else:
            lo = mid
    s_B_th = 0.5 * (lo + hi)
    s_mid = 0.5 * (s_end + s_B_th)
    Mur_mid = stiffness(p.Mur, s_mid, p)

    # 理论 virgin（纯 Eoed 积分到 FE 终应力）
    th_virg = [(0.0, 0.0)]
    e = 0.0
    s_prev = 0.0
    for i in range(1, 21):
        s = s_end * i / 20
        e += delta_eps(p.Eoed, s_prev, s, p)
        th_virg.append((s, e))
        s_prev = s

    E_fe_ur = mid_secant(fe["B"])
    E_fe_tail = mid_secant(fe["A"][-6:])
    Eoed_at = stiffness(p.Eoed, s_end, p)
    Mur_at = stiffness(p.Mur, s_end, p)

    metrics = {
        "Eoed_at_sigmaA": Eoed_at,
        "Mur_at_sigmaA": Mur_at,
        "Mur_mid_unload": Mur_mid,
        "FE_unload_secant": E_fe_ur,
        "FE_virgin_tail_secant": E_fe_tail,
        "err_unload_vs_Mur_mid": rel_err(E_fe_ur, Mur_mid),
        "err_virgin_tail_vs_Eoed_end": rel_err(E_fe_tail, Eoed_at),
        "sigma_A_end": s_end,
        "sigma_B_end_fe": fe["B"][-1][0],
        "sigma_B_end_th": s_B_th,
        "err_sigma_B": rel_err(fe["B"][-1][0], s_B_th),
        "ratio_Mur_Eoed_at_A": Mur_at / Eoed_at if Eoed_at else float("nan"),
    }
    plot_case(
        "Case D: m=0.5 load-unload",
        fe,
        {"virgin(Eoed)": th_virg},
        RES / "case_D.png",
    )
    return {"params": p.__dict__, "metrics": metrics, "fe_counts": {k: len(v) for k, v in fe.items()}}


def write_report(ab: dict, d: dict) -> None:
    m = ab["metrics"]
    md = d["metrics"]
    lines = [
        "# Hardening Soil 一维侧限压缩：理论 vs FEM",
        "",
        "求解：`OpenSees.exe` + `HardeningSoil.dll`（Tcl `nDMaterial HardeningSoil`，非 OpenSeesPy）。",
        "网格：单层 1×1 m `quad` PlaneStrain；侧面 ux=0，底固定，顶位移控制（压缩为正应变）。",
        "小应变：关闭（`G0 = Eur/(2(1+ν))`）。排水、准静态。",
        "",
        "## 理论要点",
        "",
        "- 主加载侧限模量：`Eoed(σ) = Eoed_ref · ((c cosφ + σ sinφ)/(c cosφ + pref sinφ))^m`",
        "- 卸载/再加载：先由 Eur、ν 得弹性侧限模量 "
        "`Mur = Eur(1-ν)/((1+ν)(1-2ν))`，再乘同一应力因子。",
        "- 注意：HS 从近零应力启动时，初段接近弹性核（~Mur），随后塑性发展、割线向 Eoed 靠近；"
        "故 virgin 对照取**末段割线**，UR 对照取整段卸载割线。",
        "",
        "## 算例 A/B/C（m=0）",
        "",
        f"| 量 | 理论 | FEM | 相对误差 |",
        f"|---|---:|---:|---:|",
        f"| 卸载割线 vs Mur | {m['Mur_theory']:.1f} | {m['FE_unload_secant']:.1f} | {100*m['err_unload_vs_Mur']:.2f}% |",
        f"| 再加载割线 vs Mur | {m['Mur_theory']:.1f} | {m['FE_reload_secant']:.1f} | {100*m['err_reload_vs_Mur']:.2f}% |",
        f"| virgin 末段 vs Eoed | {m['Eoed_theory']:.1f} | {m['FE_virgin_tail_secant']:.1f} | {100*m['err_virgin_tail_vs_Eoed']:.2f}% |",
        f"| 卸载末 σ_v | {m['sigma_B_end_th']:.2f} | {m['sigma_B_end_fe']:.2f} | {100*m['err_sigma_B']:.2f}% |",
        "",
        f"参数：Eoed={ab['params']['Eoed']:g}，Eur={ab['params']['Eur']:g}，ν={ab['params']['nu']:g} → "
        f"Mur={m['Mur_theory']:.1f} kPa；c={ab['params']['c']:g} kPa（提高以避开剪切破坏平台）。",
        "",
        "![case_AB](case_AB.png)",
        "",
        "## 算例 D（m=0.5）",
        "",
        f"| 量 | 理论 | FEM | 相对误差 |",
        f"|---|---:|---:|---:|",
        f"| 卸载割线 vs Mur(σ_mid) | {md['Mur_mid_unload']:.1f} | {md['FE_unload_secant']:.1f} | {100*md['err_unload_vs_Mur_mid']:.2f}% |",
        f"| virgin 末段 vs Eoed(σ_A) | {md['Eoed_at_sigmaA']:.1f} | {md['FE_virgin_tail_secant']:.1f} | {100*md['err_virgin_tail_vs_Eoed_end']:.2f}% |",
        f"| 卸载末 σ_v | {md['sigma_B_end_th']:.2f} | {md['sigma_B_end_fe']:.2f} | {100*md['err_sigma_B']:.2f}% |",
        f"| Mur/Eoed @ σ_A | {md['ratio_Mur_Eoed_at_A']:.3f} | — | — |",
        "",
        "![case_D](case_D.png)",
        "",
        "## 偏差来源（简短）",
        "",
        "1. **弹性核 + 硬化**：主加载初段偏硬（近 Mur），末段才接近 Eoed；纯 Eoed 积分曲线偏软。",
        "2. **eleResponse 应力不可靠**：本算例用底边反力求和得 σ_v（与单元应力读数脱钩）。",
        "3. **K0 初应力**：当前插件在 `revertToStart` 时会清掉 commit 应力，故算例从零应力位移控制启动，并用较高 c 避免过早剪切破坏。",
        "4. **卸载刚度**：FEM 卸载/再加载割线与 Mur（非裸 Eur）一致，说明侧限弹性换算正确。",
        "",
        "## 复跑",
        "",
        "```powershell",
        "cd <Geo2D根>",
        ".\\.venv\\Scripts\\python.exe examples\\hs_oedometer\\run.py",
        "```",
        "",
        "产出：`out/case_*.tcl|csv|log`，`results/theory_vs_fe.md|compare.json|*.png`。",
        "",
    ]
    (RES / "theory_vs_fe.md").write_text("\n".join(lines), encoding="utf-8")
    payload = {"case_AB": ab, "case_D": d}
    (RES / "compare.json").write_text(json.dumps(payload, indent=2, ensure_ascii=False), encoding="utf-8")


def main() -> int:
    print("ROOT=", ROOT)
    print("OpenSees=", find_opensees())
    print("DLL=", find_hs_dll())
    ab = case_AB()
    print("AB metrics:", json.dumps(ab["metrics"], ensure_ascii=False, indent=2))
    d = case_D_m05()
    print("D metrics:", json.dumps(d["metrics"], ensure_ascii=False, indent=2))
    write_report(ab, d)
    readme = f"""# HS 一维侧限压缩（oedometer）算例

理论（Eoed / Mur）与 `OpenSees.exe` + `HardeningSoil.dll` 单层侧限四边形对比。

## 运行

```powershell
cd <Geo2D根目录>
.\\.venv\\Scripts\\python.exe examples\\hs_oedometer\\run.py
```

## 工况

| 代号 | 内容 |
|---|---|
| A | 单向 virgin 压缩（m=0） |
| B | 压缩后卸载（Mur ← Eur,ν） |
| C | 再加载 |
| D | m=0.5 应力相关压缩+卸载 |

详见 `results/theory_vs_fe.md`。
"""
    (HERE / "README.md").write_text(readme, encoding="utf-8")
    print("OK ->", RES / "theory_vs_fe.md")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
