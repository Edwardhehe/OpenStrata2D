#!/usr/bin/env python3
"""Plot deformation, soil stress, and beam moment for foundation_beam_ps."""
from __future__ import annotations

import os
from pathlib import Path

import matplotlib.pyplot as plt
import matplotlib.tri as mtri
import numpy as np
from matplotlib.patches import FancyBboxPatch

HERE = Path(__file__).resolve().parent
OUT = HERE / "out"
FIGS = HERE / "figs"

plt.rcParams.update({
    "font.size": 11,
    "axes.labelsize": 12,
    "axes.titlesize": 13,
    "figure.dpi": 140,
    "savefig.dpi": 160,
    "axes.grid": False,
})


def load_summary() -> dict[str, str]:
    d: dict[str, str] = {}
    p = OUT / "summary.txt"
    if not p.exists():
        return d
    for line in p.read_text(encoding="utf-8").splitlines():
        if "=" in line:
            k, v = line.split("=", 1)
            d[k.strip()] = v.strip()
    return d


def plot_deformation(summary: dict[str, str]) -> Path:
    nodes = np.genfromtxt(OUT / "nodes_disp.csv", delimiter=",", names=True)
    x, y = nodes["x"], nodes["y"]
    uy = nodes["uy"]
    umag = nodes["umag"]
    L = float(summary.get("L", x.max()))
    H = float(summary.get("H", y.max()))
    nx = int(float(summary.get("nx", 40)))
    ny = int(float(summary.get("ny", 16)))

    # structured quad triangulation via corners
    # build triangles from grid
    def nid(i, j):
        return j * (nx + 1) + i

    tris = []
    for j in range(ny):
        for i in range(nx):
            n0 = nid(i, j)
            n1 = nid(i + 1, j)
            n2 = nid(i + 1, j + 1)
            n3 = nid(i, j + 1)
            tris.append([n0, n1, n2])
            tris.append([n0, n2, n3])
    triang = mtri.Triangulation(x, y, np.array(tris))

    fig, ax = plt.subplots(figsize=(11, 4.8))
    # plot uy (settlement, negative downward) — show magnitude of uy with sign
    tcf = ax.tricontourf(triang, uy * 1000.0, levels=24, cmap="RdYlBu_r")
    cb = fig.colorbar(tcf, ax=ax, fraction=0.046, pad=0.02)
    cb.set_label(r"$u_y$ (mm)")
    # deformed outline exaggeration
    scale = 200.0
    # top surface deformed
    top = nodes[np.isclose(y, H)]
    order = np.argsort(top["x"])
    ax.plot(top["x"][order] + scale * top["ux"][order],
            top["y"][order] + scale * top["uy"][order],
            "k-", lw=1.8, label=f"top surface ×{scale:.0f}")
    ax.plot([0, L, L, 0, 0], [0, 0, H, H, 0], "k--", lw=0.8, alpha=0.5, label="undeformed")
    mid_uy = float(summary.get("MID_UY_SOIL", uy[np.argmin(np.abs(x - L/2) + np.abs(y - H))]))
    ax.set_aspect("equal")
    ax.set_xlabel("x (m)")
    ax.set_ylabel("y (m)")
    ax.set_title(f"Soil deformation contour $u_y$  |  midspan $u_y$={mid_uy*1000:.3f} mm")
    ax.legend(loc="lower right", fontsize=9)
    ax.set_xlim(-0.5, L + 0.5)
    ax.set_ylim(-0.5, H + 1.0)
    fig.tight_layout()
    out = FIGS / "01_deformation_uy.png"
    fig.savefig(out)
    plt.close(fig)
    return out


def plot_stress(summary: dict[str, str]) -> Path:
    ele = np.genfromtxt(OUT / "ele_stress.csv", delimiter=",", names=True)
    nodes = np.genfromtxt(OUT / "nodes_disp.csv", delimiter=",", names=True)
    L = float(summary.get("L", 30))
    H = float(summary.get("H", 12))
    nx = int(float(summary.get("nx", 40)))
    ny = int(float(summary.get("ny", 16)))

    x = nodes["x"]
    y = nodes["y"]

    def nid(i, j):
        return j * (nx + 1) + i

    tris = []
    # map each triangle to element stress (same ele for both tris)
    syy_t = []
    vm_t = []
    for j in range(ny):
        for i in range(nx):
            e = j * nx + i  # 0-based index into ele array (etag = e+1)
            n0 = nid(i, j)
            n1 = nid(i + 1, j)
            n2 = nid(i + 1, j + 1)
            n3 = nid(i, j + 1)
            tris.append([n0, n1, n2])
            tris.append([n0, n2, n3])
            syy_t.extend([ele["syy"][e], ele["syy"][e]])
            vm_t.extend([ele["vmises"][e], ele["vmises"][e]])
    triang = mtri.Triangulation(x, y, np.array(tris))

    fig, axes = plt.subplots(1, 2, figsize=(13.5, 4.6))

    # sigma_yy in kPa (compression negative typically)
    ax = axes[0]
    tcf = ax.tripcolor(triang, np.array(syy_t) / 1000.0, shading="flat", cmap="coolwarm")
    cb = fig.colorbar(tcf, ax=ax, fraction=0.046, pad=0.02)
    cb.set_label(r"$\sigma_{yy}$ (kPa)")
    ax.plot([0, L, L, 0, 0], [0, 0, H, H, 0], "k-", lw=0.7, alpha=0.4)
    ax.axvline(L / 2, color="k", ls=":", lw=0.9, alpha=0.6)
    ax.set_aspect("equal")
    ax.set_xlabel("x (m)")
    ax.set_ylabel("y (m)")
    bot = float(summary.get("BOT_MID_SYY", 0.0))
    ax.set_title(rf"$\sigma_{{yy}}$  |  bottom-mid $\sigma_{{yy}}$={bot/1000:.2f} kPa")
    ax.set_xlim(-0.5, L + 0.5)
    ax.set_ylim(-0.5, H + 0.8)

    ax = axes[1]
    tcf = ax.tripcolor(triang, np.array(vm_t) / 1000.0, shading="flat", cmap="inferno")
    cb = fig.colorbar(tcf, ax=ax, fraction=0.046, pad=0.02)
    cb.set_label(r"$\sigma_{{vm}}$ (kPa)")
    ax.plot([0, L, L, 0, 0], [0, 0, H, H, 0], "k-", lw=0.7, alpha=0.4)
    ax.axvline(L / 2, color="w", ls=":", lw=0.9, alpha=0.6)
    ax.set_aspect("equal")
    ax.set_xlabel("x (m)")
    ax.set_ylabel("y (m)")
    ax.set_title("von Mises stress")
    ax.set_xlim(-0.5, L + 0.5)
    ax.set_ylim(-0.5, H + 0.8)

    fig.suptitle("Soil stress under midspan foundation load", y=1.02, fontsize=13)
    fig.tight_layout()
    out = FIGS / "02_soil_stress.png"
    fig.savefig(out, bbox_inches="tight")
    plt.close(fig)
    return out


def plot_moment(summary: dict[str, str]) -> Path:
    bm = np.genfromtxt(OUT / "beam_moment_nodes.csv", delimiter=",", names=True)
    x = bm["x"]
    M = bm["M"]  # N·m
    L = float(summary.get("L", x.max()))
    P = float(summary.get("P", 3e5))
    maxM = float(summary.get("MAX_ABS_M", np.max(np.abs(M))))
    M_ss = float(summary.get("M_SS_PURE_BEAM", P * L / 4.0))

    fig, ax = plt.subplots(figsize=(10.5, 4.2))
    # draw beam axis
    ax.axhline(0, color="0.35", lw=1.2)
    ax.fill_between(x, 0, M / 1000.0, alpha=0.35, color="C0", label="M (kN·m)")
    ax.plot(x, M / 1000.0, "C0-", lw=2.0)
    # mark midspan
    imid = np.argmin(np.abs(x - L / 2))
    ax.plot(L / 2, M[imid] / 1000.0, "ro", ms=8, zorder=5)
    ax.annotate(
        f"midspan\nM={M[imid]/1000:.1f} kN·m\nP={P/1000:.0f} kN ↓",
        xy=(L / 2, M[imid] / 1000.0),
        xytext=(L / 2 + 2.5, M[imid] / 1000.0 * 0.55 if M[imid] != 0 else 5),
        arrowprops=dict(arrowstyle="->", color="k"),
        fontsize=10,
        bbox=dict(boxstyle="round,pad=0.3", fc="white", ec="0.6", alpha=0.9),
    )
    ax.axvline(L / 2, color="r", ls="--", lw=0.9, alpha=0.7)
    ax.set_xlabel("x along beam (m)")
    ax.set_ylabel("M (kN·m)")
    ax.set_title(
        f"Foundation beam bending moment  |  MAX|M|={maxM/1000:.1f} kN·m"
        f"  (pure SS ref={M_ss/1000:.0f} kN·m)"
    )
    ax.grid(True, alpha=0.35)
    ax.set_xlim(0, L)
    # note: soil support → M << PL/4
    ax.text(
        0.02,
        0.98,
        "Convention: nodal M from eleResponse localForce\n"
        "(soil support reduces M vs pure simply-supported)",
        transform=ax.transAxes,
        va="top",
        fontsize=8,
        color="0.35",
    )
    fig.tight_layout()
    out = FIGS / "03_beam_moment.png"
    fig.savefig(out)
    plt.close(fig)
    return out


def copy_export(paths: list[Path]) -> None:
    extra = __import__("os").environ.get("GEO2D_PLOT_EXPORT_DIR")
    if not extra:
        return
    dest_dir = Path(extra)
    dest_dir.mkdir(parents=True, exist_ok=True)
    for p in paths:
        dest = dest_dir / f"foundation_beam_ps__{p.name}"
        dest.write_bytes(p.read_bytes())
        print(f"EXPORT_COPY={dest}")


def main() -> None:
    FIGS.mkdir(parents=True, exist_ok=True)
    summary = load_summary()
    p1 = plot_deformation(summary)
    p2 = plot_stress(summary)
    p3 = plot_moment(summary)
    print(f"FIG={p1}")
    print(f"FIG={p2}")
    print(f"FIG={p3}")
    copy_export([p1, p2, p3])
    mid_uy = summary.get("MID_UY_SOIL", "?")
    max_m = summary.get("MAX_ABS_M", "?")
    bot = summary.get("BOT_MID_SYY", "?")
    print(f"KEY MID_UY_SOIL={mid_uy}")
    print(f"KEY MAX_ABS_M={max_m}")
    print(f"KEY BOT_MID_SYY={bot}")


if __name__ == "__main__":
    main()
