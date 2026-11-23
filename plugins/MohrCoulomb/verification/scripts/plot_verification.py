# -*- coding: utf-8 -*-
"""Plot MohrCoulomb verification figures into verification/figures/."""
from pathlib import Path
import csv
import math

try:
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
except Exception as e:
    raise SystemExit(f"matplotlib required: {e}")

VER = Path(__file__).resolve().parents[1]
MP = VER / "results" / "mp"
FE = VER / "results" / "fe"
FIG = VER / "figures"
FIG.mkdir(parents=True, exist_ok=True)

# Chinese font fallback
plt.rcParams["font.sans-serif"] = ["Microsoft YaHei", "SimHei", "DejaVu Sans"]
plt.rcParams["axes.unicode_minus"] = False


def read_csv(path):
    with open(path, newline="", encoding="utf-8") as f:
        return list(csv.DictReader(f))


def plot_uniaxial():
    rows = read_csv(MP / "uniaxial.csv")
    ea = [abs(float(r["eps_a"])) * 100 for r in rows]
    q = [float(r["q_kPa"]) for r in rows]
    theory = 69.282032
    fig, ax = plt.subplots(figsize=(7, 4.5))
    ax.plot(ea, q, "b-", lw=1.5, label="MP 数值")
    ax.axhline(theory, color="r", ls="--", label=f"理论 qu={theory:.3f} kPa")
    ax.set_xlabel("|εa| (%)")
    ax.set_ylabel("q = |σ1| (kPa)")
    ax.set_title("单轴压缩材料点 (σ2=σ3=0)")
    ax.grid(True, alpha=0.3)
    ax.legend()
    fig.tight_layout()
    fig.savefig(FIG / "uniaxial_ss.png", dpi=140)
    plt.close()


def plot_triax():
    rows = read_csv(MP / "triax_cd.csv")
    ea = [abs(float(r["eps_a"])) * 1000 for r in rows]
    q = [float(r["q_kPa"]) for r in rows]
    theory = 269.282032
    fig, ax = plt.subplots(figsize=(7, 4.5))
    ax.plot(ea, q, "b-", lw=1.5, label="真三轴 MP")
    ax.axhline(theory, color="r", ls="--", label=f"理论 qf={theory:.3f} kPa")
    ax.set_xlabel("|εa| (×10⁻³)")
    ax.set_ylabel("q = σ1−σ3 (kPa)")
    ax.set_title("真三轴 CD 材料点 (σ2=σ3=100 kPa)")
    ax.grid(True, alpha=0.3)
    ax.legend()
    fig.tight_layout()
    fig.savefig(FIG / "triax_cd_q.png", dpi=140)
    plt.close()


def plot_ps_mp():
    rows = read_csv(MP / "ps_mp_cd.csv")
    ea = [abs(float(r["eps_a"])) * 1000 for r in rows]
    q = [float(r["q_kPa"]) for r in rows]
    theory = 269.282032
    fig, ax = plt.subplots(figsize=(7, 4.5))
    ax.plot(ea, q, "g-", lw=1.5, label="平面应变 MP")
    ax.axhline(theory, color="r", ls="--", label=f"理论 qf={theory:.3f} kPa")
    ax.set_xlabel("|εa| (×10⁻³)")
    ax.set_ylabel("q (kPa)")
    ax.set_title("平面应变材料点 CD")
    ax.grid(True, alpha=0.3)
    ax.legend()
    fig.tight_layout()
    fig.savefig(FIG / "ps_mp_cd_q.png", dpi=140)
    plt.close()


def plot_pure_shear():
    rows = read_csv(MP / "pure_shear.csv")
    g = [float(r["gxy"]) * 1000 for r in rows]
    t = [abs(float(r["tau_kPa"])) for r in rows]
    theory = 67.320508
    fig, ax = plt.subplots(figsize=(7, 4.5))
    ax.plot(g, t, "m-", lw=1.5, label="纯剪 MP")
    ax.axhline(theory, color="r", ls="--", label=f"理论 τy={theory:.3f} kPa")
    ax.set_xlabel("γxy (×10⁻³)")
    ax.set_ylabel("|τ| (kPa)")
    ax.set_title("平面应变纯剪 (p0=100 kPa)")
    ax.grid(True, alpha=0.3)
    ax.legend()
    fig.tight_layout()
    fig.savefig(FIG / "pure_shear.png", dpi=140)
    plt.close()


def plot_dilatancy():
    p1d = MP / "dilatancy_1d.csv"
    if not p1d.exists():
        return
    rows = read_csv(p1d)
    ea = [abs(float(r["eps_a"])) * 100 for r in rows]
    fig, ax = plt.subplots(figsize=(7, 4.5))
    ax.plot(ea, [float(r["sxx_psi0_kPa"]) for r in rows], "b-", label="ψ=0° σxx")
    ax.plot(ea, [float(r["sxx_psi30_kPa"]) for r in rows], "r--", label="ψ=φ=30° σxx")
    ax.set_xlabel("|εa| (%)")
    ax.set_ylabel("σxx (kPa, 拉正)")
    ax.set_title("一维压缩剪胀：侧向应力 ψ=0 vs ψ=φ")
    ax.grid(True, alpha=0.3)
    ax.legend()
    fig.tight_layout()
    fig.savefig(FIG / "dilatancy_1d_sxx.png", dpi=140)
    plt.close()

    face = MP / "dilatancy_face_return.csv"
    if face.exists():
        fr = read_csv(face)
        labs = [f"ψ={r['psi_deg']}°" for r in fr]
        vals = [float(r["tr_eps_p"]) for r in fr]
        fig, ax = plt.subplots(figsize=(5.5, 4))
        ax.bar(labs, vals, color=["#4C72B0", "#C44E52"])
        ax.set_ylabel("tr(εp) 回映单步")
        ax.set_title("规则面回映塑性体应变（ψ 对比）")
        ax.grid(True, axis="y", alpha=0.3)
        fig.tight_layout()
        fig.savefig(FIG / "dilatancy_face_tr_epsp.png", dpi=140)
        plt.close()


def plot_peak_bars():
    # collect peaks from summary log-like values
    items = [
        ("单轴 qu", 69.282032, None),
        ("真三轴 qf", 269.282032, None),
        ("平面应变MP qf", 269.282032, None),
        ("纯剪 τy", 67.320508, None),
    ]
    # read last peaks from CSVs
    def last_q(path, key="q_kPa"):
        rows = read_csv(path)
        return max(float(r[key]) for r in rows)

    def last_tau(path):
        rows = read_csv(path)
        return max(abs(float(r["tau_kPa"])) for r in rows)

    nums = [
        last_q(MP / "uniaxial.csv"),
        last_q(MP / "triax_cd.csv"),
        last_q(MP / "ps_mp_cd.csv"),
        last_tau(MP / "pure_shear.csv"),
    ]
    theories = [x[1] for x in items]
    labels = [x[0] for x in items]

    # FE if present
    fe_csv = FE / "ps_fe_cd_curve.csv"
    if fe_csv.exists():
        rows = read_csv(fe_csv)
        fe_q = max(float(r["q_kPa"]) for r in rows)
        labels.append("PS-FE CD")
        theories.append(269.282032)
        nums.append(fe_q)

    import numpy as np
    x = np.arange(len(labels))
    w = 0.35
    fig, ax = plt.subplots(figsize=(9, 4.8))
    ax.bar(x - w/2, theories, w, label="理论", color="#4C72B0")
    ax.bar(x + w/2, nums, w, label="数值", color="#55A868")
    ax.set_xticks(x)
    ax.set_xticklabels(labels, rotation=15, ha="right")
    ax.set_ylabel("峰值强度 (kPa)")
    ax.set_title("MohrCoulomb 峰值：理论 vs 数值")
    ax.legend()
    ax.grid(True, axis="y", alpha=0.3)
    fig.tight_layout()
    fig.savefig(FIG / "peak_compare_bar.png", dpi=140)
    plt.close()

    # write summary table csv
    out = VER / "results" / "peak_summary.csv"
    with open(out, "w", encoding="utf-8", newline="") as f:
        wri = csv.writer(f)
        wri.writerow(["case", "theory_kPa", "numerical_kPa", "rel_err_pct"])
        for lab, th, nu in zip(labels, theories, nums):
            err = 100.0 * (nu - th) / th if th else 0.0
            wri.writerow([lab, f"{th:.6f}", f"{nu:.6f}", f"{err:.6f}"])
    print("wrote", out)


def plot_fe():
    fe_csv = FE / "ps_fe_cd_curve.csv"
    if not fe_csv.exists():
        print("skip FE plot")
        return
    rows = read_csv(fe_csv)
    uy = [abs(float(r["uy_mm"])) for r in rows]
    q = [float(r["q_kPa"]) for r in rows]
    theory = 269.282032
    fig, ax = plt.subplots(figsize=(7, 4.5))
    ax.plot(uy, q, "c-", lw=1.5, label="PS-FE 单单元")
    ax.axhline(theory, color="r", ls="--", label=f"理论 qf={theory:.3f} kPa")
    ax.set_xlabel("|uy| (mm)")
    ax.set_ylabel("q (kPa)")
    ax.set_title("单单元平面应变 FE CD")
    ax.grid(True, alpha=0.3)
    ax.legend()
    fig.tight_layout()
    fig.savefig(FIG / "ps_fe_cd_q.png", dpi=140)
    plt.close()


def main():
    plot_uniaxial()
    plot_triax()
    plot_ps_mp()
    plot_pure_shear()
    plot_dilatancy()
    plot_fe()
    plot_peak_bars()
    print("figures ->", FIG)


if __name__ == "__main__":
    main()
