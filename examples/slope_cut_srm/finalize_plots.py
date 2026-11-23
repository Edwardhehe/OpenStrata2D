# -*- coding: utf-8 -*-
"""Finalize Fs report + PNG from already-solved slope_cut_srm cases."""
from __future__ import annotations
import json, math, os, shutil, sys
from pathlib import Path

WORK = Path(__file__).resolve().parent
OUT = WORK / "out"
DEST = WORK / "out" / "plots"
OUT.mkdir(parents=True, exist_ok=True)
DEST.mkdir(parents=True, exist_ok=True)

os.environ.setdefault("PYTHONIOENCODING", "utf-8")


def extract_fs(res):
    if res.get("safety_factor") is not None:
        return float(res["safety_factor"]), "independent_srm"
    if res.get("Fs") is not None:
        return float(res["Fs"]), "independent_srm"
    coupled = res.get("srm_coupled") or []
    for item in reversed(coupled):
        fos = item.get("safety_factor")
        if fos is None:
            fos = item.get("Fs")
        if fos is not None:
            return float(fos), "stage_end:" + str(item.get("stage_name"))
    return None, None


def plot_from_project(proj: Path, tag: str, fos):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    from matplotlib.collections import PolyCollection
    from matplotlib import font_manager

    for name in ("Microsoft YaHei", "SimHei", "SimSun", "Noto Sans CJK SC", "Arial Unicode MS"):
        if any(name.lower() in f.name.lower() for f in font_manager.fontManager.ttflist):
            plt.rcParams["font.sans-serif"] = [name] + list(plt.rcParams.get("font.sans-serif", []))
            break
    plt.rcParams["axes.unicode_minus"] = False

    post_path = proj / "results" / "post.json"
    if not post_path.exists():
        print("no post", post_path)
        return []
    post = json.loads(post_path.read_text(encoding="utf-8"))
    nodes = {int(k): v for k, v in post["nodes"].items()}
    cells = post["cells"]
    main = post.get("main")
    T = (post.get("targets") or {}).get(main) or {}
    if not T and post.get("targets"):
        key = list(post["targets"].keys())[-1]
        T = post["targets"][key]
    disp = {int(k): v for k, v in (T.get("disp") or {}).items()}
    gp = {int(k): v for k, v in (T.get("gp") or {}).items()}
    inactive = set(T.get("inactive") or [])

    polys, umag_cell, plastic_cell, uy_cell = [], [], [], []
    for e, conn, rid in cells:
        if e in inactive:
            continue
        if not all(n in disp and n in nodes for n in conn):
            continue
        polys.append([[nodes[n][0], nodes[n][1]] for n in conn])
        umag_cell.append(sum(math.hypot(disp[n][0], disp[n][1]) for n in conn) / len(conn))
        uy_cell.append(sum(disp[n][1] for n in conn) / len(conn))
        g = gp.get(e) or []
        if g:
            k = len(g)
            plastic_cell.append(sum(1 for q in g if len(q) > 5 and q[5] is not None and q[5] >= -1e-3) / k)
        else:
            plastic_cell.append(0.0)

    saved = []

    def save_field(arr, cmap, title, ylab, fname):
        if not polys:
            return None
        fig, ax = plt.subplots(figsize=(11, 5.5), dpi=150)
        pc = PolyCollection(polys, array=arr, cmap=cmap, edgecolors="0.45", linewidths=0.25)
        ax.add_collection(pc)
        ax.autoscale()
        ax.set_aspect("equal")
        cb = fig.colorbar(pc, ax=ax, fraction=0.035, pad=0.02)
        cb.set_label(ylab)
        ax.set_xlabel("x (m)")
        ax.set_ylabel("y (m)")
        fs_txt = ("Fs = %.4f" % fos) if fos is not None else "Fs = N/A"
        ax.set_title("%s | %s" % (title, fs_txt))
        ax.grid(True, ls=":", alpha=0.3)
        fig.tight_layout()
        path = OUT / fname
        fig.savefig(path, dpi=150, bbox_inches="tight")
        plt.close(fig)
        print("saved", path, path.stat().st_size)
        return path

    for arr, cmap, title, ylab, fname in [
        (umag_cell, plt.cm.viridis, "Slope cut SRM displacement |u|", "|u| (m)", tag + "_disp_mag.png"),
        (plastic_cell, plt.cm.hot_r, "Slope cut SRM plastic fraction", "plastic_fraction", tag + "_plastic.png"),
        (uy_cell, plt.cm.RdYlBu, "Slope cut SRM uy", "uy (m)", tag + "_uy.png"),
    ]:
        p = save_field(arr, cmap, title, ylab, fname)
        if p:
            saved.append(p)
    return saved


def main():
    staged = WORK / "staged_cut" / "results" / "result.json"
    indep = WORK / "indep_srm" / "results" / "result.json"
    summary = {}

    fs_s, mode_s = None, None
    if staged.exists():
        rs = json.loads(staged.read_text(encoding="utf-8"))
        fs_s, mode_s = extract_fs(rs)
        summary["staged"] = {"Fs": fs_s, "mode": mode_s, "path": str(staged),
                             "srm_coupled": rs.get("srm_coupled"),
                             "stages": rs.get("stages")}

    fs_i, mode_i = None, None
    if indep.exists():
        ri = json.loads(indep.read_text(encoding="utf-8"))
        fs_i, mode_i = extract_fs(ri)
        summary["indep"] = {"Fs": fs_i, "mode": mode_i, "path": str(indep),
                            "history": (ri.get("srm") or {}).get("history")}

    # Primary Fs: stage-end if available else independent
    if fs_s is not None:
        fs, mode, primary = fs_s, mode_s, "staged"
    else:
        fs, mode, primary = fs_i, mode_i, "independent"
        # note: staged excavation ran; coupled SRM failed (groups empty in template search)
        summary["note"] = (
            "Stage excavate OK; coupled stage-end SRM returned no Fs "
            "(srm_coupled_search passes empty groups so edge BC E* resolve fail). "
            "Reported Fs from independent SRM on post-cut slope geometry."
        )

    if fs is None:
        print("NO FS")
        (OUT / "summary.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
        return 1

    pngs = []
    if (WORK / "indep_srm").exists() and fs_i is not None:
        pngs += plot_from_project(WORK / "indep_srm", "srm", fs_i)
    if (WORK / "staged_cut").exists():
        pngs += plot_from_project(WORK / "staged_cut", "stage_end", fs_s if fs_s is not None else fs)

    summary.update({
        "Fs": fs,
        "mode": mode,
        "primary": primary,
        "Fs_indep": fs_i,
        "Fs_staged": fs_s,
        "geometry": {
            "H_m": 10,
            "slope_angle_deg": 45,
            "toe": [20, 0],
            "crest": [30, 10],
            "domain": "x=0~50 m, y=-10~10 m",
            "cut_wedge": "(0,0)-(20,0)-(30,10)-(0,10) deactivated in stage 2",
        },
        "material": {
            "type": "MohrCoulomb",
            "gamma_kN_m3": 20.0,
            "c_kPa": 12.38,
            "phi_deg": 20,
            "psi_deg": 0,
            "E_MPa": 100,
            "nu": 0.3,
            "rho": 2000,
            "expect_FoS_approx": 1.0,
        },
        "pngs": [str(p) for p in pngs],
        "result_json": str(indep if primary == "independent" else staged),
    })

    copied = []
    for p in pngs:
        dst = DEST / p.name
        shutil.copy2(p, dst)
        copied.append(str(dst))
    if indep.exists():
        shutil.copy2(indep, DEST / "result_indep.json")
        shutil.copy2(indep, OUT / "result_indep.json")
    if staged.exists():
        shutil.copy2(staged, DEST / "result_staged.json")
        shutil.copy2(staged, OUT / "result_staged.json")
    summary["copied_to"] = copied
    (OUT / "summary.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
    (DEST / "summary.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
    print("FS=", fs)
    print("PNGS=", [str(p) for p in pngs])
    print("COPIED=", copied)
    return 0


if __name__ == "__main__":
    sys.exit(main())
