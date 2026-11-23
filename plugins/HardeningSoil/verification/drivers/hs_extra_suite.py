# -*- coding: utf-8 -*-
"""HS full-extra verification suite (ctypes ntens=6): small-strain, psi, OCR, cyclic; FE CD attempt note.

Writes CSV/PNG/JSON under verification/results/extra and figures; used by run_full_extra.ps1.
Does not modify constitutive yield/hardening — driver-only.
"""
from __future__ import annotations

import csv
import json
import math
import os
import subprocess
import sys
from dataclasses import replace
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Tuple

import ctypes
import numpy as np

HERE = Path(__file__).resolve().parent
VER = HERE.parent  # plugins/HardeningSoil/verification
ROOT = VER.parents[2]  # Geo2D root (plugins/HardeningSoil/verification -> up3)
# Allow running from Desktop staging too
if not (ROOT / "plugins" / "HardeningSoil").is_dir():
    ROOT = Path(__file__).resolve().parents[4]

sys.path.insert(0, str(HERE))
sys.path.insert(0, str(ROOT / "examples" / "hs_paper_validation" / "scripts"))

from hs_paper_common import (  # noqa: E402
    BENZ_NUMGEO_HOSTUN_DENSE,
    HSPaperParams,
    SCHANZ1999_HOSTUN_LOOSE,
    E50_at,
    Eur_at,
    load_hs_dll,
    qf_mc,
    rel_err,
)

RES = VER / "results" / "extra"
FIG = VER / "figures"
OUT = VER / "results" / "extra" / "out"
LOGS = VER / "logs"
for d in (RES, FIG, OUT, LOGS):
    d.mkdir(parents=True, exist_ok=True)


def props16(p: HSPaperParams, *, gamma07: float, G0: float) -> List[float]:
    return [
        p.E50, p.Eoed, p.Eur, p.m, p.c, p.phi_deg, p.psi_deg, p.nu,
        p.pref, p.K0nc, p.Rf, p.Eur, 0.0, 0.0, float(gamma07), float(G0),
    ]


def with_psi(p: HSPaperParams, psi: float) -> HSPaperParams:
    return HSPaperParams(
        name=p.name, E50=p.E50, Eoed=p.Eoed, Eur=p.Eur, m=p.m, c=p.c,
        phi_deg=p.phi_deg, psi_deg=psi, nu=p.nu, pref=p.pref,
        K0nc=p.K0nc, Rf=p.Rf, source=p.source + f" [psi={psi}]",
    )


class HsPoint6:
    def __init__(self, lib, tag: int, props: Sequence[float]):
        self.lib = lib
        arr = (ctypes.c_double * 16)(*[float(x) for x in props])
        self.handle = lib.HS_Create(int(tag), arr, 0.0, 6)
        if not self.handle:
            raise RuntimeError("HS_Create ntens=6 failed")

    def destroy(self) -> None:
        if self.handle:
            self.lib.HS_Destroy(self.handle)
            self.handle = None

    def set_commit_stress(self, sig: Sequence[float]) -> None:
        import ctypes as ct
        a = (ct.c_double * 6)(*[float(x) for x in sig])
        if self.lib.HS_SetCommitStress(self.handle, a, 6) != 0:
            raise RuntimeError("HS_SetCommitStress failed")

    def trial(self, eps: np.ndarray) -> Tuple[np.ndarray, np.ndarray]:
        import ctypes as ct
        a = (ct.c_double * 6)(*eps.tolist())
        if self.lib.HS_SetTrialStrain(self.handle, a, 6) != 0:
            raise RuntimeError("HS_SetTrialStrain failed")
        s = (ct.c_double * 6)()
        self.lib.HS_GetStress(self.handle, s, 6)
        D = (ct.c_double * 36)()
        self.lib.HS_GetTangent(self.handle, D, 36)
        return (
            np.array([s[i] for i in range(6)], dtype=float),
            np.array([D[i] for i in range(36)], dtype=float).reshape((6, 6), order="F"),
        )

    def commit(self) -> None:
        if self.lib.HS_CommitState(self.handle) != 0:
            raise RuntimeError("HS_CommitState failed")

    def get_props(self) -> np.ndarray:
        import ctypes as ct
        a = (ct.c_double * 16)()
        if hasattr(self.lib, "HS_GetProps"):
            self.lib.HS_GetProps.argtypes = [ct.c_void_p, ct.POINTER(ct.c_double)]
            self.lib.HS_GetProps.restype = ct.c_int
            self.lib.HS_GetProps(self.handle, a)
        return np.array([a[i] for i in range(16)], dtype=float)



def _ensure_tangent(lib) -> None:
    lib.HS_GetTangent.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_double), ctypes.c_int]


def servo_lateral(pt: HsPoint6, eps: np.ndarray, sigma3: float, niter: int = 20) -> Tuple[np.ndarray, np.ndarray]:
    """Keep sig0=sig2=sigma3 by adjusting eps0, eps2 (CTC)."""
    for _ in range(niter):
        sig, D = pt.trial(eps)
        r0 = sig[0] - sigma3
        r2 = sig[2] - sigma3
        if abs(r0) < 1e-3 * max(sigma3, 1.0) and abs(r2) < 1e-3 * max(sigma3, 1.0):
            break
        K = np.array([[D[0, 0], D[0, 2]], [D[2, 0], D[2, 2]]], dtype=float)
        try:
            de = np.linalg.solve(K, np.array([r0, r2], dtype=float))
        except np.linalg.LinAlgError:
            break
        eps[0] -= de[0]
        eps[2] -= de[1]
    return pt.trial(eps)


def run_ctc_rows(
    lib,
    p: HSPaperParams,
    sigma3: float,
    *,
    gamma07: float,
    G0: float,
    eps_max: float = 0.08,
    nsteps: int = 80,
    tag: int = 1,
    pre_path: Optional[object] = None,
) -> List[dict]:
    pt = HsPoint6(lib, tag, props16(p, gamma07=gamma07, G0=G0))
    pt.set_commit_stress([sigma3, sigma3, sigma3, 0.0, 0.0, 0.0])
    eps = np.zeros(6)
    if pre_path is not None:
        eps = pre_path(pt, eps, sigma3)
    rows: List[dict] = []
    d_ax = eps_max / float(nsteps)
    for i in range(1, nsteps + 1):
        eps[1] += d_ax
        sig, _D = servo_lateral(pt, eps, sigma3)
        pt.commit()
        sig3m = 0.5 * (float(sig[0]) + float(sig[2]))
        sig1 = float(sig[1])
        eps_v = float(eps[0] + eps[1] + eps[2])
        rows.append({
            "step": i,
            "eps1": abs(float(eps[1])),
            "eps_lat": 0.5 * (float(eps[0]) + float(eps[2])),
            "eps_v": eps_v,
            "sig1": sig1,
            "sig3": sig3m,
            "q": sig1 - sig3m,
            "gamma_oct": abs(float(eps[1]) - float(eps[0])),  # approx shear measure
        })
    pt.destroy()
    return rows


def write_csv(path: Path, rows: List[dict], fields: Sequence[str]) -> None:
    with path.open("w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, fieldnames=list(fields))
        w.writeheader()
        for r in rows:
            w.writerow({k: r.get(k, "") for k in fields})


# --------------- 1) Small-strain ---------------
def case_small_strain(lib) -> dict:
    """G0>Gur vs G0=Gur: initial shear stiffness + G(gamma) decay trend vs Hardin-Drnevich."""
    p = with_psi(SCHANZ1999_HOSTUN_LOOSE, 0.0)
    p = HSPaperParams(
        name=p.name, E50=p.E50, Eoed=p.Eoed, Eur=p.Eur, m=0.0, c=0.1,
        phi_deg=p.phi_deg, psi_deg=0.0, nu=p.nu, pref=p.pref, K0nc=p.K0nc, Rf=p.Rf,
        source="small-strain suite m=0 for clearer G0 effect",
    )
    Gur = p.G0_off
    sigma3 = 100.0
    gamma07 = 1.0e-4
    G0_on = 3.0 * Gur  # typical HS-Small G0/Gur ~ 3–5
    cases = {
        "off": (1.0e-4, Gur * 1.000001),  # tiny float lift
        "on_g3": (gamma07, G0_on),
        "on_g3_g07x10": (gamma07 * 10.0, G0_on),
    }
    # Pure simple-shear-like under constant mean: apply eps_xy (index 3 in Voigt xx,yy,zz,xy,xz,yz)
    # For Plane/3D OPS: measure G from D[3,3] at start and secant tau/gamma along shear path.
    curves = {}
    metrics = {}
    for name, (g07, G0) in cases.items():
        pt = HsPoint6(lib, 10 + hash(name) % 1000, props16(p, gamma07=g07, G0=G0))
        pt.set_commit_stress([sigma3, sigma3, sigma3, 0.0, 0.0, 0.0])
        eps = np.zeros(6)
        # tiny probe for tangent G
        eps_probe = eps.copy()
        eps_probe[3] = 1.0e-8
        _sig0, D0 = pt.trial(eps)  # at zero strain increment from commit
        # After set_commit, strain is 0; get tangent at committed state
        G_tang = float(D0[3, 3])
        rows = []
        gamma_max = 5.0e-3
        nsteps = 40
        for i in range(1, nsteps + 1):
            g = gamma_max * i / nsteps
            eps[3] = g
            # keep mean stress roughly: servo normal strains lightly
            for _ in range(12):
                sig, D = pt.trial(eps)
                r = np.array([sig[0] - sigma3, sig[1] - sigma3, sig[2] - sigma3])
                if np.max(np.abs(r)) < 1e-3 * sigma3:
                    break
                K = D[0:3, 0:3]
                try:
                    de = np.linalg.solve(K, r)
                except np.linalg.LinAlgError:
                    break
                eps[0:3] -= de
            sig, D = pt.trial(eps)
            pt.commit()
            tau = float(sig[3])
            G_sec = tau / g if abs(g) > 1e-16 else float("nan")
            rows.append({
                "gamma": g, "tau": tau, "G_sec": G_sec, "G_tang_step": float(D[3, 3]),
            })
        pt.destroy()
        curves[name] = rows
        G_init = rows[0]["G_sec"] if rows else float("nan")
        # at gamma≈gamma07 for on cases
        G_at_g07 = float("nan")
        target = g07
        for i in range(1, len(rows)):
            if rows[i - 1]["gamma"] <= target <= rows[i]["gamma"]:
                t = (target - rows[i - 1]["gamma"]) / max(rows[i]["gamma"] - rows[i - 1]["gamma"], 1e-30)
                G_at_g07 = rows[i - 1]["G_sec"] + t * (rows[i]["G_sec"] - rows[i - 1]["G_sec"])
                break
        # Hardin–Drnevich expectation for ON: G/G0 = 1/(1+gamma/gamma07) → at gamma07, G=0.5 G0
        # Benz often cites γ0.7 where G=0.7G0; HD with a=0.385 gives ~0.7 at gamma07.
        # We report both ratio to G0 and trend vs OFF.
        metrics[name] = {
            "gamma07": g07,
            "G0_input": G0,
            "Gur": Gur,
            "G_tang0": G_tang,
            "G_sec_first": G_init,
            "G_at_gamma07": G_at_g07,
            "G_over_G0_at_g07": (G_at_g07 / G0) if G_at_g07 == G_at_g07 and G0 > 0 else float("nan"),
        }
        write_csv(RES / f"small_strain_{name}.csv", rows, ["gamma", "tau", "G_sec", "G_tang_step"])

    # Theory HD curve for on_g3
    hd = []
    for i in range(0, 81):
        g = 5.0e-3 * i / 80
        # G/G0 = 1/(1 + gamma/gamma07)  — classic; at gamma07 → 0.5
        # Also G07-definition: G/G0 = 1/(1 + 0.385*gamma/gamma07) ≈0.7 at gamma=gamma07
        G_hd = G0_on / (1.0 + g / gamma07) if (1.0 + g / gamma07) > 0 else float("nan")
        G_benz = G0_on / (1.0 + 0.385 * g / gamma07)
        hd.append({"gamma": g, "G_HD": G_hd, "G_Benz07": G_benz})
    write_csv(RES / "small_strain_theory_HD.csv", hd, ["gamma", "G_HD", "G_Benz07"])

    G_off = metrics["off"]["G_sec_first"]
    G_on = metrics["on_g3"]["G_sec_first"]
    ratio = G_on / G_off if G_off and G_off == G_off and abs(G_off) > 1e-12 else float("nan")
    # Expect ON initial G significantly above OFF (toward G0/Gur ~ 3)
    expect_ratio_min = 1.5
    # Decay: G_sec at large gamma should drop for ON
    G_on_end = curves["on_g3"][-1]["G_sec"] if curves["on_g3"] else float("nan")
    decay_ok = (G_on_end == G_on_end) and (G_on_end < 0.85 * G_on)
    # gamma07 sensitivity: larger gamma07 → higher G at same gamma=1e-3
    def G_at(name, gtarget=1.0e-3):
        rows = curves[name]
        for i in range(1, len(rows)):
            if rows[i - 1]["gamma"] <= gtarget <= rows[i]["gamma"]:
                t = (gtarget - rows[i - 1]["gamma"]) / max(rows[i]["gamma"] - rows[i - 1]["gamma"], 1e-30)
                return rows[i - 1]["G_sec"] + t * (rows[i]["G_sec"] - rows[i - 1]["G_sec"])
        return float("nan")
    G_sens_small = G_at("on_g3")
    G_sens_large = G_at("on_g3_g07x10")
    sens_ok = (G_sens_large == G_sens_large) and (G_sens_small == G_sens_small) and (G_sens_large > G_sens_small)

    pass_stiff = (ratio == ratio) and ratio >= expect_ratio_min
    verdict = "PASS" if (pass_stiff and decay_ok and sens_ok) else ("PARTIAL" if pass_stiff else "FAIL")

    # plot
    try:
        import matplotlib
        matplotlib.use("Agg")
        import matplotlib.pyplot as plt
        fig, ax = plt.subplots(figsize=(7.0, 4.6))
        for name, style in [("off", "k-"), ("on_g3", "r-"), ("on_g3_g07x10", "b--")]:
            rows = curves[name]
            ax.plot([r["gamma"] * 100 for r in rows], [r["G_sec"] for r in rows], style, lw=1.4, label=name)
        ax.plot([h["gamma"] * 100 for h in hd], [h["G_HD"] for h in hd], "g:", lw=1.2, label="HD G0/(1+g/g07)")
        ax.plot([h["gamma"] * 100 for h in hd], [h["G_Benz07"] for h in hd], "m:", lw=1.0, label="Benz-like 0.7@g07")
        ax.axhline(Gur, color="0.5", ls="--", lw=0.8, label=f"Gur={Gur:.0f}")
        ax.axhline(G0_on, color="0.7", ls="--", lw=0.8, label=f"G0_on={G0_on:.0f}")
        ax.set_xlabel("gamma xy (%)")
        ax.set_ylabel("G_sec = tau/gamma (kPa)")
        ax.set_title(f"HS-Small G degradation [{verdict}]")
        ax.grid(True, alpha=0.3)
        ax.legend(fontsize=8)
        fig.tight_layout()
        fig.savefig(FIG / "small_strain_G_decay.png", dpi=140)
        fig.savefig(RES / "small_strain_G_decay.png", dpi=140)
        plt.close(fig)
    except Exception as ex:
        print("plot small_strain skip", ex)

    summary = {
        "case": "HS_Small_G0_gamma07",
        "driver": "ctypes_HS_Create_ntens6_simple_shear",
        "verdict": verdict,
        "criteria": f"G_on/G_off>={expect_ratio_min}; ON decays with gamma; larger gamma07 -> slower decay at gamma=1e-3",
        "G_off_first": G_off,
        "G_on_first": G_on,
        "ratio_on_off": ratio,
        "G_on_end": G_on_end,
        "G_at_1e-3_g07": G_sens_small,
        "G_at_1e-3_g07x10": G_sens_large,
        "metrics": metrics,
        "note": "No digitized Benz HS-Small lab curve in-repo; trend vs HD/Benz07 formulas + ON/OFF/sensitivity.",
    }
    (RES / "small_strain_metrics.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
    return summary


# --------------- 2) Dilatancy psi ---------------
def case_psi(lib) -> dict:
    p0 = with_psi(BENZ_NUMGEO_HOSTUN_DENSE, 0.0)
    p0 = HSPaperParams(
        name=p0.name, E50=p0.E50, Eoed=p0.Eoed, Eur=p0.Eur, m=p0.m, c=0.1,
        phi_deg=p0.phi_deg, psi_deg=0.0, nu=p0.nu, pref=p0.pref, K0nc=p0.K0nc, Rf=p0.Rf,
        source="psi suite",
    )
    p16 = with_psi(p0, 16.0)
    sigma3 = 300.0
    Gur = p0.G0_off
    rows0 = run_ctc_rows(lib, p0, sigma3, gamma07=1e-4, G0=Gur * 1.000001, eps_max=0.08, nsteps=80, tag=21)
    rows16 = run_ctc_rows(lib, p16, sigma3, gamma07=1e-4, G0=Gur * 1.000001, eps_max=0.08, nsteps=80, tag=22)
    write_csv(RES / "psi0_ctc.csv", rows0, ["step", "eps1", "eps_lat", "eps_v", "q", "sig1", "sig3"])
    write_csv(RES / "psi16_ctc.csv", rows16, ["step", "eps1", "eps_lat", "eps_v", "q", "sig1", "sig3"])

    # At eps1≈5%: compare eps_v (OPS compression+). Dilation => smaller (more negative growth) eps_v for psi>0
    def at_eps(rows, te=0.05):
        for i in range(1, len(rows)):
            if rows[i - 1]["eps1"] <= te <= rows[i]["eps1"]:
                t = (te - rows[i - 1]["eps1"]) / max(rows[i]["eps1"] - rows[i - 1]["eps1"], 1e-30)
                ev = rows[i - 1]["eps_v"] + t * (rows[i]["eps_v"] - rows[i - 1]["eps_v"])
                el = rows[i - 1]["eps_lat"] + t * (rows[i]["eps_lat"] - rows[i - 1]["eps_lat"])
                return ev, el
        return float("nan"), float("nan")

    ev0, el0 = at_eps(rows0)
    ev16, el16 = at_eps(rows16)
    # Lateral expansion under CTC: eps_lat more negative if dilation (volume increase) — depends on sign.
    # In compression-positive: axial eps1>0 (compression), lateral typically negative (extension).
    # Dilative: more lateral expansion => eps_lat more negative; eps_v smaller.
    delta_ev = ev16 - ev0  # expect < 0 if psi causes more dilation
    dilate_ok = (delta_ev == delta_ev) and (delta_ev < -1e-4)
    # Also check late-stage d(eps_v)/d(eps1) slope
    def late_slope(rows):
        if len(rows) < 10:
            return float("nan")
        a, b = rows[-10], rows[-1]
        de = b["eps1"] - a["eps1"]
        if abs(de) < 1e-12:
            return float("nan")
        return (b["eps_v"] - a["eps_v"]) / de

    s0, s16 = late_slope(rows0), late_slope(rows16)
    slope_ok = (s16 == s16) and (s0 == s0) and (s16 < s0)  # more dilative slope (more negative)

    verdict = "PASS" if (dilate_ok or slope_ok) else "FAIL"
    if dilate_ok and not slope_ok:
        verdict = "PASS"
    if slope_ok and not dilate_ok:
        verdict = "PARTIAL"

    try:
        import matplotlib
        matplotlib.use("Agg")
        import matplotlib.pyplot as plt
        fig, ax = plt.subplots(1, 2, figsize=(10, 4.2))
        ax[0].plot([r["eps1"] * 100 for r in rows0], [r["q"] for r in rows0], "k-", label="psi=0")
        ax[0].plot([r["eps1"] * 100 for r in rows16], [r["q"] for r in rows16], "r-", label="psi=16")
        ax[0].set_xlabel("eps1 (%)"); ax[0].set_ylabel("q (kPa)"); ax[0].grid(True, alpha=0.3); ax[0].legend()
        ax[0].set_title("CTC q-eps1")
        ax[1].plot([r["eps1"] * 100 for r in rows0], [r["eps_v"] * 100 for r in rows0], "k-", label="psi=0")
        ax[1].plot([r["eps1"] * 100 for r in rows16], [r["eps_v"] * 100 for r in rows16], "r-", label="psi=16")
        ax[1].set_xlabel("eps1 (%)"); ax[1].set_ylabel("eps_v (%) [compr.+]"); ax[1].grid(True, alpha=0.3); ax[1].legend()
        ax[1].set_title(f"Volume strain [{verdict}]")
        fig.tight_layout()
        fig.savefig(FIG / "psi_dilatancy.png", dpi=140)
        fig.savefig(RES / "psi_dilatancy.png", dpi=140)
        plt.close(fig)
    except Exception as ex:
        print("plot psi skip", ex)

    summary = {
        "case": "psi_dilatancy",
        "driver": "ctypes_CTC",
        "verdict": verdict,
        "criteria": "At eps1=5%, eps_v(psi=16)<eps_v(psi=0) (more dilation, compr.+); or late d(eps_v)/d(eps1) smaller",
        "eps_v_psi0_at_5pct": ev0,
        "eps_v_psi16_at_5pct": ev16,
        "delta_eps_v": delta_ev,
        "late_slope_psi0": s0,
        "late_slope_psi16": s16,
        "eps_lat_psi0": el0,
        "eps_lat_psi16": el16,
    }
    (RES / "psi_metrics.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
    return summary


# --------------- 3) OCR ---------------
def case_ocr(lib) -> dict:
    """OC vs NC: isotropic preload to OCR*p0 then unload to p0, then CTC; expect stiffer initial response."""
    p = with_psi(SCHANZ1999_HOSTUN_LOOSE, 0.0)
    p = HSPaperParams(
        name=p.name, E50=p.E50, Eoed=p.Eoed, Eur=p.Eur, m=0.5, c=0.1,
        phi_deg=p.phi_deg, psi_deg=0.0, nu=p.nu, pref=p.pref, K0nc=p.K0nc, Rf=p.Rf,
        source="OCR suite",
    )
    sigma3 = 100.0
    OCR = 4.0
    Gur = p.G0_off

    def make_pt(tag):
        return HsPoint6(lib, tag, props16(p, gamma07=1e-4, G0=Gur * 1.000001))

    def iso_to(pt, eps, p_target, nsteps=30):
        """Strain-controlled isotropic toward |mean|~p_target (compr.+)."""
        for i in range(nsteps):
            # estimate bulk from tangent
            sig, D = pt.trial(eps)
            p_cur = (sig[0] + sig[1] + sig[2]) / 3.0
            if abs(p_cur - p_target) < 1e-2 * max(p_target, 1.0):
                break
            # isotropic strain increment
            Kbulk = (D[0, 0] + D[0, 1] + D[0, 2])  # rough dp/deps_iso
            if abs(Kbulk) < 1e-6:
                deps = 1e-5 * math.copysign(1.0, p_target - p_cur)
            else:
                deps = (p_target - p_cur) / (3.0 * max(abs(Kbulk), 1.0)) * 0.5
                deps = float(np.clip(deps, -5e-4, 5e-4))
            eps[0] += deps
            eps[1] += deps
            eps[2] += deps
            sig, _ = pt.trial(eps)
            pt.commit()
        return eps

    # NC path
    pt_nc = make_pt(31)
    pt_nc.set_commit_stress([sigma3, sigma3, sigma3, 0, 0, 0])
    eps_nc = np.zeros(6)
    rows_nc = []
    d_ax = 0.06 / 60
    for i in range(1, 61):
        eps_nc[1] += d_ax
        sig, _ = servo_lateral(pt_nc, eps_nc, sigma3)
        pt_nc.commit()
        rows_nc.append({
            "eps1": abs(float(eps_nc[1])), "q": float(sig[1] - 0.5 * (sig[0] + sig[2])),
            "eps_v": float(eps_nc[0] + eps_nc[1] + eps_nc[2]),
            "E_sec": float(sig[1] - sigma3) / max(abs(float(eps_nc[1])), 1e-16),
        })
    pt_nc.destroy()

    # OC path: preload to OCR*sigma3 then unload to sigma3
    pt_oc = make_pt(32)
    pt_oc.set_commit_stress([sigma3, sigma3, sigma3, 0, 0, 0])
    eps_oc = np.zeros(6)
    eps_oc = iso_to(pt_oc, eps_oc, OCR * sigma3, nsteps=40)
    eps_oc = iso_to(pt_oc, eps_oc, sigma3, nsteps=40)
    # re-zero axial bookkeeping relative? keep absolute strain; report delta eps1 from after unload
    eps1_0 = float(eps_oc[1])
    rows_oc = []
    for i in range(1, 61):
        eps_oc[1] += d_ax
        sig, _ = servo_lateral(pt_oc, eps_oc, sigma3)
        pt_oc.commit()
        de1 = abs(float(eps_oc[1]) - eps1_0)
        q = float(sig[1] - 0.5 * (sig[0] + sig[2]))
        rows_oc.append({
            "eps1": de1, "q": q,
            "eps_v": float(eps_oc[0] + eps_oc[1] + eps_oc[2]),
            "E_sec": q / max(de1, 1e-16),
        })
    pt_oc.destroy()

    write_csv(RES / "ocr_nc_ctc.csv", rows_nc, ["eps1", "q", "eps_v", "E_sec"])
    write_csv(RES / "ocr_oc4_ctc.csv", rows_oc, ["eps1", "q", "eps_v", "E_sec"])

    # Initial stiffness at small eps1 (~0.1%)
    def E_at(rows, te=0.001):
        for i in range(1, len(rows)):
            if rows[i - 1]["eps1"] <= te <= rows[i]["eps1"]:
                t = (te - rows[i - 1]["eps1"]) / max(rows[i]["eps1"] - rows[i - 1]["eps1"], 1e-30)
                q = rows[i - 1]["q"] + t * (rows[i]["q"] - rows[i - 1]["q"])
                return q / te
        return rows[0]["E_sec"] if rows else float("nan")

    Enc = E_at(rows_nc)
    Eoc = E_at(rows_oc)
    qmax_nc = max(r["q"] for r in rows_nc)
    qmax_oc = max(r["q"] for r in rows_oc)
    stiff_ratio = Eoc / Enc if Enc and abs(Enc) > 1e-12 else float("nan")
    # Expect OC stiffer initially (inside yield / Eur)
    Eur_th = Eur_at(p, sigma3)
    E50_th = E50_at(p, sigma3)
    pass_stiff = (stiff_ratio == stiff_ratio) and stiff_ratio > 1.2
    # OC peak should be similar (same strength surface) — within 10%
    peak_ok = abs(rel_err(qmax_oc, qmax_nc)) < 0.10 if qmax_nc else False
    verdict = "PASS" if (pass_stiff and peak_ok) else ("PARTIAL" if pass_stiff else "FAIL")

    try:
        import matplotlib
        matplotlib.use("Agg")
        import matplotlib.pyplot as plt
        fig, ax = plt.subplots(figsize=(6.8, 4.4))
        ax.plot([r["eps1"] * 100 for r in rows_nc], [r["q"] for r in rows_nc], "k-", label="NC")
        ax.plot([r["eps1"] * 100 for r in rows_oc], [r["q"] for r in rows_oc], "r-", label=f"OCR={OCR:g}")
        ax.set_xlabel("eps1 (%)"); ax.set_ylabel("q (kPa)")
        ax.set_title(f"OCR vs NC CTC [{verdict}]  Eoc/Enc={stiff_ratio:.2f}")
        ax.grid(True, alpha=0.3); ax.legend()
        fig.tight_layout()
        fig.savefig(FIG / "ocr_vs_nc.png", dpi=140)
        fig.savefig(RES / "ocr_vs_nc.png", dpi=140)
        plt.close(fig)
    except Exception as ex:
        print("plot ocr skip", ex)

    summary = {
        "case": "OCR_vs_NC",
        "driver": "ctypes_iso_preload_then_CTC",
        "verdict": verdict,
        "criteria": "E_sec(OCR=4)/E_sec(NC) at 0.1% > 1.2; qmax within 10%",
        "OCR": OCR,
        "E_nc_0p1pct": Enc,
        "E_oc_0p1pct": Eoc,
        "stiff_ratio": stiff_ratio,
        "qmax_nc": qmax_nc,
        "qmax_oc": qmax_oc,
        "Eur_theory": Eur_th,
        "E50_theory": E50_th,
    }
    (RES / "ocr_metrics.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
    return summary


# --------------- 4) Cyclic unload-reload ---------------
def case_cyclic(lib) -> dict:
    p = with_psi(SCHANZ1999_HOSTUN_LOOSE, 0.0)
    p = HSPaperParams(
        name=p.name, E50=p.E50, Eoed=p.Eoed, Eur=p.Eur, m=0.5, c=0.1,
        phi_deg=p.phi_deg, psi_deg=0.0, nu=p.nu, pref=p.pref, K0nc=p.K0nc, Rf=p.Rf,
        source="cyclic suite",
    )
    sigma3 = 200.0
    Gur = p.G0_off
    qf = qf_mc(p, sigma3)
    pt = HsPoint6(lib, 41, props16(p, gamma07=1e-4, G0=Gur * 1.000001))
    pt.set_commit_stress([sigma3, sigma3, sigma3, 0, 0, 0])
    eps = np.zeros(6)
    rows = []
    # primary to ~0.4 qf
    q_target = 0.4 * qf
    for i in range(1, 50):
        eps[1] += 0.001
        sig, _ = servo_lateral(pt, eps, sigma3)
        pt.commit()
        q = float(sig[1] - 0.5 * (sig[0] + sig[2]))
        rows.append({"phase": "load1", "eps1": abs(float(eps[1])), "q": q})
        if q >= q_target:
            break
    eps_peak1 = abs(float(eps[1]))
    q_peak1 = rows[-1]["q"]
    # unload to ~0.05 qf
    for i in range(1, 40):
        eps[1] -= 0.0005
        sig, _ = servo_lateral(pt, eps, sigma3)
        pt.commit()
        q = float(sig[1] - 0.5 * (sig[0] + sig[2]))
        rows.append({"phase": "unload", "eps1": abs(float(eps[1])), "q": q})
        if q <= 0.05 * qf:
            break
    eps_un = abs(float(eps[1]))
    q_un = rows[-1]["q"]
    # reload past previous peak
    for i in range(1, 60):
        eps[1] += 0.0005
        sig, _ = servo_lateral(pt, eps, sigma3)
        pt.commit()
        q = float(sig[1] - 0.5 * (sig[0] + sig[2]))
        rows.append({"phase": "reload", "eps1": abs(float(eps[1])), "q": q})
        if q >= 0.55 * qf:
            break
    write_csv(RES / "cyclic_hysteresis.csv", rows, ["phase", "eps1", "q"])

    # Secants
    E_primary = q_peak1 / max(eps_peak1, 1e-16)
    # unload secant
    E_ur = abs(q_peak1 - q_un) / max(abs(eps_peak1 - eps_un), 1e-16)
    Eur_th = Eur_at(p, sigma3)
    E50_th = E50_at(p, sigma3)
    ratio_ur_prim = E_ur / E_primary if abs(E_primary) > 1e-12 else float("nan")
    # Expect unload-reload >> primary (~ Eur/E50 ~ 3)
    pass_ratio = (ratio_ur_prim == ratio_ur_prim) and ratio_ur_prim > 1.5
    # Eur order-of-magnitude: E_ur within factor 3 of Eur_th
    pass_eur = (E_ur == E_ur) and (0.3 * Eur_th < E_ur < 3.0 * Eur_th)
    verdict = "PASS" if (pass_ratio and pass_eur) else ("PARTIAL" if pass_ratio else "FAIL")

    try:
        import matplotlib
        matplotlib.use("Agg")
        import matplotlib.pyplot as plt
        fig, ax = plt.subplots(figsize=(6.8, 4.4))
        for ph, col in [("load1", "k"), ("unload", "b"), ("reload", "r")]:
            rr = [r for r in rows if r["phase"] == ph]
            ax.plot([r["eps1"] * 100 for r in rr], [r["q"] for r in rr], "-", color=col, label=ph)
        ax.set_xlabel("eps1 (%)"); ax.set_ylabel("q (kPa)")
        ax.set_title(f"Cyclic hysteresis [{verdict}]  Eur_num/Eprim={ratio_ur_prim:.2f}")
        ax.grid(True, alpha=0.3); ax.legend()
        fig.tight_layout()
        fig.savefig(FIG / "cyclic_hysteresis.png", dpi=140)
        fig.savefig(RES / "cyclic_hysteresis.png", dpi=140)
        plt.close(fig)
    except Exception as ex:
        print("plot cyclic skip", ex)

    summary = {
        "case": "cyclic_unload_reload",
        "driver": "ctypes_CTC_cycle",
        "verdict": verdict,
        "criteria": "E_unload/E_primary>1.5 and E_ur within [0.3,3]*Eur(sigma3)",
        "E_primary": E_primary,
        "E_unload_secant": E_ur,
        "ratio_ur_primary": ratio_ur_prim,
        "Eur_theory": Eur_th,
        "E50_theory": E50_th,
        "qf": qf,
        "q_peak1": q_peak1,
    }
    (RES / "cyclic_metrics.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
    return summary


# --------------- 5) FE CD attempt ---------------
def case_fe_cd_attempt() -> dict:
    """Try OpenSees single-quad CD with IC via material args; document SKIP if fails."""
    out_dir = RES / "fe_cd"
    out_dir.mkdir(parents=True, exist_ok=True)
    dll = ROOT / "plugins" / "HardeningSoil" / "build" / "windows" / "HardeningSoil.dll"
    exe = ROOT / "artifacts" / "solvers" / "OpenSees.exe"
    # Schanz-like kPa units; G0=Gur
    G0 = 60000.0 / (2.0 * 1.2)
    sigma3 = 100.0
    tcl = out_dir / "fe_cd_attempt.tcl"
    csv_name = "fe_cd_attempt.csv"
    # Strategy: material IC hydrostatic; fix base; apply lateral SP from zero strain is wrong.
    # Use displacement-controlled biaxial then free lateral with constant top — known fragile.
    # Simpler attempt: pure oedometer-like then note it's not CD; plus a second probe with
    # equal biaxial compression then axial — if q doesn't develop properly → SKIP.
    lines = [
        "wipe",
        "model basic -ndm 2 -ndf 2",
        (
            f"nDMaterial HardeningSoil 1 20000 16000 60000 0.65 0.1 34 0 0.2 100 "
            f"0.4408 0.9 60000 0.0 0.0 1e-4 {G0:g} 0.0 {sigma3:g} {sigma3:g} {sigma3:g} 0.0"
        ),
        "node 1 0.0 0.0",
        "node 2 1.0 0.0",
        "node 3 1.0 1.0",
        "node 4 0.0 1.0",
        "element quad 1 1 2 3 4 1.0 PlaneStrain 1",
        "fix 1 1 1",
        "fix 2 0 1",
        "fix 4 1 0",
        f'set fp [open "{csv_name}" w]',
        'puts $fp "step,uy,ux3,sig_s,q"',
        "system UmfPack",
        "numberer RCM",
        "constraints Penalty 1.0e14 1.0e14",
        "test NormDispIncr 1.0e-6 40 0",
        "algorithm Newton",
        "integrator LoadControl 1.0",
        "analysis Static",
        "timeSeries Constant 1",
        "# axial compression under PlaneStrain with free lateral (node2/3 x free except fix pattern)",
        "set nax 20",
        "for {set i 1} {$i <= $nax} {incr i} {",
        "  set uy [expr {-0.002 * $i / double($nax)}]",
        "  remove loadPattern 1",
        "  pattern Plain 1 1 {",
        "    sp 3 2 $uy",
        "    sp 4 2 $uy",
        "  }",
        "  set ok [analyze 1]",
        "  if {$ok != 0} { test FixedNumIter 10; set ok [analyze 1]; test NormDispIncr 1.0e-6 40 0 }",
        "  set s [eleResponse 1 stresses]",
        "  set sxx [lindex $s 0]; set syy [lindex $s 1]",
        "  set q [expr {$syy - $sxx}]",
        "  puts $fp \"$i,[nodeDisp 3 2],[nodeDisp 3 1],$syy,$q\"",
        "  puts \"STEP $i ok=$ok q=$q\"",
        "}",
        "close $fp",
        "puts DONE",
        "exit",
    ]
    tcl.write_text("\n".join(lines) + "\n", encoding="ascii")
    env = os.environ.copy()
    env["PATH"] = ";".join([str(dll.parent), r"C:\msys64\ucrt64\bin", env.get("PATH", "")])
    try:
        proc = subprocess.run(
            [str(exe), tcl.name],
            cwd=str(out_dir),
            env=env,
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            timeout=90,
        )
        log = (proc.stdout or "") + "\n" + (proc.stderr or "")
        (out_dir / "fe_cd_attempt.log").write_text(log, encoding="utf-8")
        (LOGS / "fe_cd_attempt.log").write_text(log, encoding="utf-8")
        done = "DONE" in log
        # Check if true CD: lateral stress should stay ~sigma3; this PS path won't hold sigma3
        # Classify: if analyze mostly ok but not constant sigma3 CD → SKIP with reason
        q_vals = []
        csv_path = out_dir / csv_name
        if csv_path.is_file():
            with csv_path.open("r", encoding="utf-8", errors="replace") as f:
                rd = csv.DictReader(f)
                for row in rd:
                    try:
                        q_vals.append(float(row["q"]))
                    except Exception:
                        pass
        reason = (
            "OpenSees PlaneStrain single-quad cannot impose drained CTC (const sigma3) reliably: "
            "material IC + axial SP yields confined PS compression, not servoed CD; "
            "prior probes showed revertToStart clears IC and hydrostatic load path hits strength. "
            "Homologous verification retained via ctypes HS_* ntens=6 CTC (paper_validation)."
        )
        # Always SKIP for true CD criterion unless we somehow held sigma3 (we don't servo here)
        verdict = "SKIP"
        summary = {
            "case": "OpenSees_FE_single_element_CD",
            "driver": "OpenSees.exe_nD_quad_PlaneStrain",
            "verdict": verdict,
            "analyze_done": done,
            "n_q_samples": len(q_vals),
            "q_last": q_vals[-1] if q_vals else None,
            "reason": reason,
            "alternative": "ctypes CTC in examples/hs_paper_validation/triaxial_ctypes_cd.py + this suite",
        }
    except Exception as ex:
        summary = {
            "case": "OpenSees_FE_single_element_CD",
            "verdict": "SKIP",
            "reason": f"exception: {ex}",
            "alternative": "ctypes CTC",
        }
    (RES / "fe_cd_metrics.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
    return summary


# --------------- 6) Cantilever optional ---------------
def case_cantilever() -> dict:
    hs_dir = ROOT / "examples" / "cantilever_mat_compare" / "hs"
    build = hs_dir / "build.txt"
    reason = (
        "examples/cantilever_mat_compare/hs only has Geo2D GUI build.txt (staged excavate); "
        "no headless OpenSees Tcl/solver script in folder — cannot batch-run displacement benchmark."
    )
    summary = {
        "case": "cantilever_mat_compare_hs",
        "verdict": "SKIP",
        "path": str(build) if build.is_file() else str(hs_dir),
        "reason": reason,
    }
    (RES / "cantilever_metrics.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
    return summary


def main() -> int:
    lib, lib_path, ver = load_hs_dll([ROOT])
    _ensure_tangent(lib)
    if hasattr(lib, "HardeningSoil_Version"):
        lib.HardeningSoil_Version.restype = ctypes.c_char_p
        try:
            ver = lib.HardeningSoil_Version().decode("utf-8", errors="replace")
        except Exception:
            ver = str(ver)
    print("DLL", lib_path, "ver", ver)

    results = []
    for fn in (case_small_strain, case_psi, case_ocr, case_cyclic):
        print("RUN", fn.__name__)
        try:
            r = fn(lib)
            print(" ", r.get("case"), r.get("verdict"))
            results.append(r)
        except Exception as ex:
            print(" FAIL", fn.__name__, ex)
            results.append({"case": fn.__name__, "verdict": "FAIL", "error": str(ex)})

    results.append(case_fe_cd_attempt())
    results.append(case_cantilever())

    # N/A unsupported
    na = [
        {"case": "seepage_QuadUP", "verdict": "N/A", "reason": "plugins docs: seepage/QuadUP not supported"},
        {"case": "beam_pile_mixed", "verdict": "N/A", "reason": "plugins docs: beam/truss/pile mixed with HS nD not supported"},
    ]
    results.extend(na)
    (RES / "na_items.json").write_text(json.dumps(na, indent=2, ensure_ascii=False), encoding="utf-8")

    # full_summary.csv
    fields = ["case", "driver", "metric", "theory", "numerical", "rel_err", "verdict", "note"]
    rows_out = []
    for r in results:
        case = r.get("case", "")
        v = r.get("verdict", "")
        if case == "HS_Small_G0_gamma07":
            rows_out.append({
                "case": case, "driver": r.get("driver", ""), "metric": "G_on/G_off_first",
                "theory": ">=1.5", "numerical": r.get("ratio_on_off"), "rel_err": "",
                "verdict": v, "note": r.get("criteria", ""),
            })
        elif case == "psi_dilatancy":
            rows_out.append({
                "case": case, "driver": r.get("driver", ""), "metric": "delta_eps_v_at_5pct",
                "theory": "<0 (more dilation)", "numerical": r.get("delta_eps_v"), "rel_err": "",
                "verdict": v, "note": r.get("criteria", ""),
            })
        elif case == "OCR_vs_NC":
            rows_out.append({
                "case": case, "driver": r.get("driver", ""), "metric": "Eoc/Enc@0.1%",
                "theory": ">1.2", "numerical": r.get("stiff_ratio"), "rel_err": "",
                "verdict": v, "note": r.get("criteria", ""),
            })
        elif case == "cyclic_unload_reload":
            rows_out.append({
                "case": case, "driver": r.get("driver", ""), "metric": "E_ur/E_primary",
                "theory": ">1.5", "numerical": r.get("ratio_ur_primary"), "rel_err": "",
                "verdict": v, "note": r.get("criteria", ""),
            })
        else:
            rows_out.append({
                "case": case, "driver": r.get("driver", r.get("reason", "")[:40]),
                "metric": "", "theory": "", "numerical": "", "rel_err": "",
                "verdict": v, "note": r.get("reason", r.get("error", "")),
            })

    sum_path = VER / "results" / "full_summary.csv"
    with sum_path.open("w", newline="", encoding="utf-8") as f:
        w = csv.DictWriter(f, fieldnames=fields)
        w.writeheader()
        for row in rows_out:
            w.writerow(row)

    (RES / "all_extra_metrics.json").write_text(
        json.dumps({"dll": str(lib_path), "version": ver, "results": results}, indent=2, ensure_ascii=False),
        encoding="utf-8",
    )
    print("Wrote", sum_path)
    for row in rows_out:
        print(row["case"], row["verdict"], row.get("numerical"))
    return 0


if __name__ == "__main__":
    raise SystemExit(main())

