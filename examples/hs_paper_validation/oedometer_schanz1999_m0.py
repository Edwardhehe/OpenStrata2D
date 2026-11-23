# -*- coding: utf-8 -*-
"""Schanz 1999 Tab.1 Hostun loose oedometer validation.

FE pattern identical to examples/hs_oedometer (displacement control).
Paper c=0; FE uses c=80 kPa regularization (same as hs_oedometer) so
zero-stress start is stable. Stiffness E50/Eoed/Eur/m/phi from Tab.1.
Strong check: unload secant vs Mur. Virgin tail vs Eoed (known bias).
"""
from __future__ import annotations

import csv
import json
import sys
from pathlib import Path
from typing import Dict, List, Sequence, Tuple

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE / "scripts"))
from hs_paper_common import (  # noqa: E402
    OUT, RES, HSPaperParams, SCHANZ1999_HOSTUN_LOOSE,
    find_hs_dll, find_opensees, oed_delta_eps, oed_stiffness, rel_err, run_opensees,
)


def paper_params() -> HSPaperParams:
    p = SCHANZ1999_HOSTUN_LOOSE
    return HSPaperParams(
        name=p.name, E50=p.E50, Eoed=p.Eoed, Eur=p.Eur, m=0.0,  # control: Mur strong check
        c=80.0,  # numerical; paper c=0
        phi_deg=p.phi_deg, psi_deg=p.psi_deg, nu=p.nu, pref=p.pref,
        K0nc=p.K0nc, Rf=p.Rf,
        source=p.source + " [m=0 control; c=80 numerical]",
    )


def mat_line(p: HSPaperParams) -> str:
    G0 = p.Eur / (2.0 * (1.0 + p.nu))
    Ei = p.Eur  # hs_oedometer convention
    return (
        f"nDMaterial HardeningSoil 1 {p.E50:g} {p.Eoed:g} {p.Eur:g} {p.m:g} {p.c:g} "
        f"{p.phi_deg:g} {p.psi_deg:g} {p.nu:g} {p.pref:g} {p.K0nc:g} {p.Rf:g} "
        f"{Ei:g} 0.0 0.0 1e-4 {G0:g}"
    )


def write_tcl(path: Path, csv_name: str, p: HSPaperParams, phases) -> None:
    lines = [
        "wipe",
        "model basic -ndm 2 -ndf 2",
        mat_line(p),
        "node 1 0.0 0.0", "node 2 1.0 0.0", "node 3 1.0 1.0", "node 4 0.0 1.0",
        "element quad 1 1 2 3 4 1.0 PlaneStrain 1",
        "fix 1 1 1", "fix 2 1 1", "fix 3 1 0", "fix 4 1 0",
        f'set fp [open "{csv_name}" w]',
        'puts $fp "phase,step,uy,rbot,sig_v,eps_v"',
        "system UmfPack", "numberer RCM",
        "constraints Penalty 1.0e14 1.0e14",
        "test NormDispIncr 1.0e-7 50 0",
        "algorithm Newton", "integrator LoadControl 1.0", "analysis Static",
        "timeSeries Constant 1",
        "proc dump {phase step fp} {",
        "  reactions",
        "  set uy [nodeDisp 3 2]",
        "  set rbot [expr {[nodeReaction 1 2]+[nodeReaction 2 2]}]",
        '  puts $fp "$phase,$step,$uy,$rbot,[expr {abs($rbot)}],[expr {abs($uy)}]"',
        "}",
    ]
    eps_cur = 0.0
    for pname, eps_target, nsteps in phases:
        for i in range(1, nsteps + 1):
            eps_i = eps_cur + (eps_target - eps_cur) * i / nsteps
            uy = -eps_i
            lines += [
                "remove loadPattern 1",
                "pattern Plain 1 1 {",
                f"  sp 3 2 {uy:.12g}",
                f"  sp 4 2 {uy:.12g}",
                "}",
                "set ok [analyze 1]",
                "if {$ok != 0} {",
                "  test FixedNumIter 12",
                "  set ok [analyze 1]",
                "  test NormDispIncr 1.0e-7 50 0",
                "}",
                f"dump {pname} {i} $fp",
            ]
        eps_cur = eps_target
    lines += ["close $fp", "puts DONE", "exit"]
    path.write_text("\n".join(lines) + "\n", encoding="utf-8")


def read_curve(csv_path: Path):
    by = {}
    with csv_path.open("r", encoding="utf-8", errors="replace") as f:
        rd = csv.DictReader(f)
        for row in rd:
            by.setdefault(row["phase"].strip(), []).append(
                (float(row["sig_v"]), float(row["eps_v"]))
            )
    return by


def mid_secant(pts, skip_head=1):
    if len(pts) < 2:
        return float("nan")
    i0 = min(skip_head, len(pts) - 2)
    s0, e0 = pts[i0]
    s1, e1 = pts[-1]
    de = e1 - e0
    return (s1 - s0) / de if abs(de) > 1e-16 else float("nan")


def plot_oed(fe, th_virg, th_ur, png, title):
    try:
        import matplotlib
        matplotlib.use("Agg")
        import matplotlib.pyplot as plt
    except Exception as ex:
        print("skip plot", ex)
        return
    fig, ax = plt.subplots(figsize=(6.5, 4.4))
    for ph, pts in fe.items():
        ax.plot([e * 100 for _, e in pts], [s for s, _ in pts], "o-", ms=3, lw=1.2, label=f"FEM {ph}")
    if th_virg:
        ax.plot([e * 100 for _, e in th_virg], [s for s, _ in th_virg], "k--", lw=1.6, label="theory virgin(Eoed)")
    if th_ur:
        ax.plot([e * 100 for _, e in th_ur], [s for s, _ in th_ur], "r--", lw=1.6, label="theory UR(Mur)")
    ax.set_xlabel("eps_v (%)")
    ax.set_ylabel("sig_v (kPa)")
    ax.set_title(title)
    ax.grid(True, alpha=0.3)
    ax.legend(fontsize=8)
    fig.tight_layout()
    fig.savefig(png, dpi=140)
    plt.close(fig)


def run():
    p = paper_params()
    tcl = OUT / "oedometer_schanz1999_m0.tcl"
    write_tcl(tcl, "oedometer_schanz1999_m0.csv", p, [("A", 0.003, 30), ("B", 0.0015, 20)])
    print("OpenSees=", find_opensees())
    print("DLL=", find_hs_dll())
    run_opensees(tcl)
    fe = read_curve(OUT / "oedometer_schanz1999_m0.csv")
    s_end, e_end = fe["A"][-1]
    s_B, e_B = fe["B"][-1]
    sA0, eA0 = fe["A"][0]
    th_virg = [(sA0, eA0)]
    s_prev, e_prev = sA0, eA0
    for s, _e in fe["A"][1:]:
        if s > s_prev:
            e_prev = e_prev + oed_delta_eps(p.Eoed, s_prev, s, p)
            s_prev = s
            th_virg.append((s_prev, e_prev))
    de_B = e_B - e_end
    lo, hi = 1.0, max(s_end, 2.0)
    for _ in range(80):
        mid = 0.5 * (lo + hi)
        de = oed_delta_eps(p.Mur, s_end, mid, p)
        if de > de_B:
            hi = mid
        else:
            lo = mid
    s_B_th = 0.5 * (lo + hi)
    th_ur = [(s_end, e_end), (s_B_th, e_B)]
    E_fe_ur = mid_secant(fe["B"], skip_head=2)
    E_fe_tail = mid_secant(fe["A"][-8:], skip_head=0)
    Eoed_at = oed_stiffness(p.Eoed, max(s_end, 1.0), p)
    Mur_mid = oed_stiffness(p.Mur, max(0.5 * (s_end + s_B), 1.0), p)
    metrics = {
        "c_fe": p.c,
        "sigma_A_end": s_end,
        "eps_A_end": e_end,
        "Eoed_at_sigmaA": Eoed_at,
        "FE_virgin_tail_secant": E_fe_tail,
        "err_virgin_tail_vs_Eoed": rel_err(abs(E_fe_tail), Eoed_at),
        "Mur_mid_unload": Mur_mid,
        "FE_unload_secant": E_fe_ur,
        "err_unload_vs_Mur_mid": rel_err(abs(E_fe_ur), Mur_mid),
        "sigma_B_end_fe": s_B,
        "sigma_B_end_th": s_B_th,
        "err_sigma_B": rel_err(s_B, s_B_th),
    }
    with (RES / "oedometer_schanz1999_m0_fe.csv").open("w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["phase", "sig_v_kPa", "eps_v"])
        for ph, pts in fe.items():
            for s, e in pts:
                w.writerow([ph, s, e])
    plot_oed(fe, th_virg, th_ur, RES / "oedometer_schanz1999_m0.png",
             "Oedometer Schanz1999 Hostun loose (Tab.1)")
    return {"params": p.to_dict(), "metrics": metrics, "fe_counts": {k: len(v) for k, v in fe.items()}}


if __name__ == "__main__":
    r = run()
    print(json.dumps(r["metrics"], indent=2, ensure_ascii=False))
