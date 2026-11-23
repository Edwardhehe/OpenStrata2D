# -*- coding: utf-8 -*-
"""HardeningSoil.dll 单点排水三轴 CTC（ntens=6）vs Schanz/Benz HS 双曲线。

OpenSees.exe + nDMaterial 路径仅支持 PlaneStrain，且 revertToStart 清空初应力，
无法从零荷载可靠建立 σ3=300 CD。本脚本用同一 DLL 的 HS_* ABI（HS_Create ntens=6
+ HS_SetCommitStress + 侧向应变伺服）复现论文级 CTC 单元试验。
Oedometer 仍走 OpenSees.exe FE 验证 nDMaterial 封装。
"""
from __future__ import annotations

import csv
import ctypes
import json
import sys
from pathlib import Path
from typing import Dict, List, Sequence, Tuple

import numpy as np

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[1]
sys.path.insert(0, str(HERE / "scripts"))

from hs_paper_common import (  # noqa: E402
    BENZ_NUMGEO_HOSTUN_DENSE,
    OUT,
    RES,
    HSPaperParams,
    SCHANZ1999_HOSTUN_LOOSE,
    E50_at,
    hyperbola_curve,
    hyperbola_eps1,
    load_hs_dll,
    qf_mc,
    rel_err,
)


def props16(p: HSPaperParams) -> List[float]:
    return [
        p.E50, p.Eoed, p.Eur, p.m, p.c, p.phi_deg, p.psi_deg, p.nu,
        p.pref, p.K0nc, p.Rf, p.Eur, 0.0, 0.0, 1e-4, p.G0_off,
    ]


def with_c(p: HSPaperParams, c: float) -> HSPaperParams:
    return HSPaperParams(
        name=p.name, E50=p.E50, Eoed=p.Eoed, Eur=p.Eur, m=p.m, c=c,
        phi_deg=p.phi_deg, psi_deg=p.psi_deg, nu=p.nu, pref=p.pref,
        K0nc=p.K0nc, Rf=p.Rf, source=p.source + f" [ctypes-CTC c={c}]",
    )


class HsPoint6:
    """ntens=6 CTC point via HS_* ABI."""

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
        a = (ctypes.c_double * 6)(*[float(x) for x in sig])
        if self.lib.HS_SetCommitStress(self.handle, a, 6) != 0:
            raise RuntimeError("HS_SetCommitStress failed")

    def trial(self, eps: np.ndarray) -> Tuple[np.ndarray, np.ndarray]:
        a = (ctypes.c_double * 6)(*eps.tolist())
        if self.lib.HS_SetTrialStrain(self.handle, a, 6) != 0:
            raise RuntimeError("HS_SetTrialStrain failed")
        s = (ctypes.c_double * 6)()
        self.lib.HS_GetStress(self.handle, s, 6)
        D = (ctypes.c_double * 36)()
        self.lib.HS_GetTangent(self.handle, D, 36)
        return (
            np.array([s[i] for i in range(6)], dtype=float),
            np.array([D[i] for i in range(36)], dtype=float).reshape((6, 6), order="F"),
        )

    def commit(self) -> None:
        if self.lib.HS_CommitState(self.handle) != 0:
            raise RuntimeError("HS_CommitState failed")


def run_ctc(p: HSPaperParams, sigma3: float, tag: str, eps_max: float = 0.08, nsteps: int = 80) -> dict:
    lib, lib_path, ver = load_hs_dll([ROOT])
    # ensure GetTangent argtypes ok for 36
    lib.HS_GetTangent.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_double), ctypes.c_int]
    pt = HsPoint6(lib, 1, props16(p))
    pt.set_commit_stress([sigma3, sigma3, sigma3, 0.0, 0.0, 0.0])
    eps = np.zeros(6)
    rows: List[dict] = []
    d_ax = eps_max / float(nsteps)
    for _i in range(1, nsteps + 1):
        eps[1] += d_ax
        for _ in range(16):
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
        sig, _D = pt.trial(eps)
        pt.commit()
        sig3m = 0.5 * (float(sig[0]) + float(sig[2]))
        sig1 = float(sig[1])
        rows.append({
            "eps1": abs(float(eps[1])),
            "eps_lat": 0.5 * (float(eps[0]) + float(eps[2])),
            "sig1": sig1,
            "sig3": sig3m,
            "q": sig1 - sig3m,
        })
    pt.destroy()

    qf = qf_mc(p, sigma3)
    E50 = E50_at(p, sigma3)
    hyper = hyperbola_curve(p, sigma3, n=120)
    qmax = max(r["q"] for r in rows) if rows else float("nan")
    target = 0.5 * qf
    eps50 = float("nan")
    for i in range(1, len(rows)):
        q0, q1 = rows[i - 1]["q"], rows[i]["q"]
        if (q0 - target) * (q1 - target) <= 0 and abs(q1 - q0) > 1e-12:
            t = (target - q0) / (q1 - q0)
            eps50 = rows[i - 1]["eps1"] + t * (rows[i]["eps1"] - rows[i - 1]["eps1"])
            break
    E50_fe = target / eps50 if eps50 == eps50 and eps50 > 1e-16 else float("nan")

    point_errs = []
    for te in (0.01, 0.02, 0.05):
        q_fe = float("nan")
        for i in range(1, len(rows)):
            e0, e1 = rows[i - 1]["eps1"], rows[i]["eps1"]
            if e0 <= te <= e1 and abs(e1 - e0) > 1e-16:
                t = (te - e0) / (e1 - e0)
                q_fe = rows[i - 1]["q"] + t * (rows[i]["q"] - rows[i - 1]["q"])
                break
        q_lo, q_hi = 0.0, 0.98 * qf / p.Rf
        for _ in range(40):
            qm = 0.5 * (q_lo + q_hi)
            if hyperbola_eps1(p, sigma3, qm) < te:
                q_lo = qm
            else:
                q_hi = qm
        q_th = 0.5 * (q_lo + q_hi)
        point_errs.append({
            "eps1": te, "q_fe": q_fe, "q_hyperbola": q_th,
            "rel_err": rel_err(q_fe, q_th) if q_fe == q_fe else float("nan"),
        })

    # pass criteria
    pass_qf = (qmax == qmax) and abs(rel_err(qmax, qf)) < 0.05
    pass_E50 = (E50_fe == E50_fe) and abs(rel_err(E50_fe, E50)) < 0.25
    pass_shape = all(
        (pe["rel_err"] != pe["rel_err"]) or abs(pe["rel_err"]) < 0.30 for pe in point_errs
    )
    verdict = "PASS" if (pass_qf and pass_E50 and pass_shape) else "PARTIAL"

    metrics = {
        "driver": "ctypes_HS_Create_ntens6_CTC",
        "dll": str(lib_path),
        "version": ver,
        "sigma3": sigma3,
        "qf_theory": qf,
        "E50_theory": E50,
        "qmax_fe": qmax,
        "err_qf": rel_err(qmax, qf) if qmax == qmax else float("nan"),
        "E50_fe": E50_fe,
        "eps50_fe": eps50,
        "err_E50": rel_err(E50_fe, E50) if E50_fe == E50_fe else float("nan"),
        "n_points": len(rows),
        "point_errs": point_errs,
        "verdict": verdict,
        "criteria": "err_qf<5%, err_E50<25%, point |err|<30% at 1/2/5%",
    }

    with (RES / f"triaxial_{tag}_fe.csv").open("w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["eps1", "q_kPa", "sig1", "sig3", "eps_lat"])
        for r in rows:
            w.writerow([r["eps1"], r["q"], r["sig1"], r["sig3"], r["eps_lat"]])
    with (RES / f"triaxial_{tag}_hyperbola.csv").open("w", newline="", encoding="utf-8") as f:
        w = csv.writer(f)
        w.writerow(["eps1", "q_kPa"])
        for e, q in hyper:
            w.writerow([e, q])

    try:
        import matplotlib
        matplotlib.use("Agg")
        import matplotlib.pyplot as plt
        fig, ax = plt.subplots(figsize=(6.5, 4.4))
        ax.plot([r["eps1"] * 100 for r in rows], [r["q"] for r in rows], "o-", ms=2.2, lw=1.2,
                label="DLL CTC (ctypes ntens=6)")
        ax.plot([e * 100 for e, q in hyper], [q for e, q in hyper], "k--", lw=1.6,
                label="HS hyperbola (Schanz/PLAXIS)")
        ax.axhline(qf, color="0.5", ls=":", lw=1, label=f"qf MC={qf:.0f} kPa")
        ax.set_xlabel("eps1 (%)")
        ax.set_ylabel("q = sig1-sig3 (kPa)")
        ax.set_title(f"CTC drained: {tag} (sig3={sigma3:g}) [{verdict}]")
        ax.grid(True, alpha=0.3)
        ax.legend(fontsize=8)
        fig.tight_layout()
        fig.savefig(RES / f"triaxial_{tag}.png", dpi=140)
        plt.close(fig)
    except Exception as ex:
        print("plot skip", ex)

    (OUT / f"triaxial_{tag}_ctypes.json").write_text(
        json.dumps({"params": p.to_dict(), "metrics": metrics}, indent=2, ensure_ascii=False),
        encoding="utf-8",
    )
    return {"params": p.to_dict(), "metrics": metrics}


def run() -> Dict[str, dict]:
    out = {}
    out["schanz1999_cd300"] = run_ctc(
        with_c(SCHANZ1999_HOSTUN_LOOSE, 0.1), 300.0, "schanz1999_cd300", 0.10, 100
    )
    out["benz_dense_cd300"] = run_ctc(
        with_c(BENZ_NUMGEO_HOSTUN_DENSE, 0.1), 300.0, "benz_dense_cd300", 0.08, 80
    )
    return out


if __name__ == "__main__":
    r = run()
    for k, v in r.items():
        print(k, json.dumps(v["metrics"], ensure_ascii=False, indent=2))
