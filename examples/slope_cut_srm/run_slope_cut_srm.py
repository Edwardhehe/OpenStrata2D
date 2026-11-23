# -*- coding: utf-8 -*-
"""放坡开挖 + 阶段末 SRM / 独立 SRM。写出 Fs 与位移/塑性云图 PNG。求解走当前程序（C# 写 Tcl）。"""
from __future__ import annotations
import json
import math
import shutil
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "examples"))
from product_solve import solve_params  # noqa: E402

WORK = Path(__file__).resolve().parent
OUT = WORK / "out"
G = 9.81


def build_params_staged():
    """矩形原地面开挖左上楔体形成 45 度放坡；阶段末 SRM。"""
    pts = [
        {"id": 1, "x": 0.0, "y": -10.0},
        {"id": 2, "x": 50.0, "y": -10.0},
        {"id": 3, "x": 50.0, "y": 10.0},
        {"id": 4, "x": 30.0, "y": 10.0},
        {"id": 5, "x": 20.0, "y": 0.0},
        {"id": 6, "x": 0.0, "y": 0.0},
        {"id": 7, "x": 0.0, "y": 10.0},
    ]
    edges = [
        {"id": 1, "kind": "line", "start": 1, "end": 2, "cx": None, "cy": None, "name": None,
         "seed_count": None, "seed_size": None, "seed_bias": None},
        {"id": 2, "kind": "line", "start": 2, "end": 3, "cx": None, "cy": None, "name": None,
         "seed_count": None, "seed_size": None, "seed_bias": None},
        {"id": 3, "kind": "line", "start": 3, "end": 4, "cx": None, "cy": None, "name": None,
         "seed_count": None, "seed_size": None, "seed_bias": None},
        {"id": 4, "kind": "line", "start": 4, "end": 5, "cx": None, "cy": None, "name": None,
         "seed_count": None, "seed_size": None, "seed_bias": None},
        {"id": 5, "kind": "line", "start": 5, "end": 6, "cx": None, "cy": None, "name": None,
         "seed_count": None, "seed_size": None, "seed_bias": None},
        {"id": 6, "kind": "line", "start": 6, "end": 1, "cx": None, "cy": None, "name": None,
         "seed_count": None, "seed_size": None, "seed_bias": None},
        {"id": 7, "kind": "line", "start": 4, "end": 7, "cx": None, "cy": None, "name": None,
         "seed_count": None, "seed_size": None, "seed_bias": None},
        {"id": 8, "kind": "line", "start": 7, "end": 6, "cx": None, "cy": None, "name": None,
         "seed_count": None, "seed_size": None, "seed_bias": None},
    ]
    mats = [{
        "id": 1, "name": "mc_soil", "type": "MohrCoulomb",
        "E": 1e8, "nu": 0.3, "rho": 2000.0,
        "c": 12380.0, "phi": 20.0, "psi": 0.0, "k0": 0.65, "k": None,
    }]

    def region(i, name, outer, group=None):
        return {
            "id": i, "name": name, "outer": outer, "holes": [], "material_id": 1,
            "geom_type": "polygon", "x0": None, "y0": None, "width": None, "height": None,
            "polygon": None, "water_table_y": None, "water_line": None,
            "mesh_lc": 2.5, "element_type": "quad", "mesh_group": group,
        }

    regions = [
        region(1, "remain", [1, 2, 3, 4, 5, 6]),
        region(2, "cut", [5, 4, 7, 8], group="cut"),
    ]
    constraints = [
        {"id": 1, "name": "base", "target": "E1", "type": "fixed",
         "ux": None, "uy": None, "kx": None, "ky": None, "case_id": None, "box": None, "group": None},
        {"id": 2, "name": "right", "target": "E2", "type": "fix_ux",
         "ux": None, "uy": None, "kx": None, "ky": None, "case_id": None, "box": None, "group": None},
        {"id": 3, "name": "left_lo", "target": "E6", "type": "fix_ux",
         "ux": None, "uy": None, "kx": None, "ky": None, "case_id": None, "box": None, "group": None},
        {"id": 4, "name": "left_hi", "target": "E8", "type": "fix_ux",
         "ux": None, "uy": None, "kx": None, "ky": None, "case_id": None, "box": None, "group": None},
    ]
    loads = [{
        "id": 1, "name": "gravity", "type": "gravity", "case_id": 1, "target": "*", "group": None,
        "gx": 0.0, "gy": -G, "q1": None, "q2": None, "direction": None, "dx": None, "dy": None,
        "fx": None, "fy": None, "kh": None, "kv": None, "water_y": None, "gamma_w": None, "mz": None,
    }]
    st1 = {
        "id": 1, "name": "初始地应力", "seq": 0, "reset_disp": False, "water_y": None, "steps": None,
        "items": [], "srm": 0,
    }
    st2 = {
        "id": 2, "name": "放坡开挖", "seq": 1, "reset_disp": False, "water_y": None, "steps": None,
        "items": [{"kind": "region", "target_id": 2, "target_name": None, "action": "deactivate", "value": None}],
        "srm": 1,
    }
    return {
        "g": G,
        "materials": mats,
        "regions": regions,
        "boundaries": [],
        "constraints": constraints,
        "cases": [{"id": 1, "name": "gravity", "stage": 1}],
        "loads": loads,
        "combos": [],
        "solve_target": "all",
        "analysis": "staged",
        "srm": {"initial_factor": 0.8, "factor_increment": 0.1, "resolution": 0.05, "max_factor": 1.6,
                "u_limit_ratio": 0.05},
        "stages": {"init": {"method": "none"}, "list": [st1, st2]},
        "mesh": {"lc": 2.5, "nx": None, "ny": None, "element_type": "quad"},
        "points": pts, "edges": edges, "embedded_lines": [], "structs": [], "refinements": [],
    }


def build_params_independent():
    """开挖完成后的边坡几何，独立 SRM。"""
    pts = [
        {"id": 1, "x": 0.0, "y": -10.0},
        {"id": 2, "x": 50.0, "y": -10.0},
        {"id": 3, "x": 50.0, "y": 10.0},
        {"id": 4, "x": 30.0, "y": 10.0},
        {"id": 5, "x": 20.0, "y": 0.0},
        {"id": 6, "x": 0.0, "y": 0.0},
    ]
    edges = [
        {"id": i, "kind": "line", "start": a, "end": b, "cx": None, "cy": None, "name": None,
         "seed_count": None, "seed_size": None, "seed_bias": None}
        for i, (a, b) in enumerate([(1, 2), (2, 3), (3, 4), (4, 5), (5, 6), (6, 1)], 1)
    ]
    return {
        "g": G,
        "materials": [{
            "id": 1, "name": "mc_soil", "type": "MohrCoulomb",
            "E": 1e8, "nu": 0.3, "rho": 2000.0,
            "c": 12380.0, "phi": 20.0, "psi": 0.0, "k0": 0.65, "k": None,
        }],
        "regions": [{
            "id": 1, "name": "slope", "outer": [1, 2, 3, 4, 5, 6], "holes": [],
            "material_id": 1, "geom_type": "polygon",
            "x0": None, "y0": None, "width": None, "height": None,
            "polygon": None, "water_table_y": None, "water_line": None,
            "mesh_lc": 2.0, "element_type": "quad", "mesh_group": None,
        }],
        "boundaries": [],
        "constraints": [
            {"id": 1, "name": "base", "target": "E1", "type": "fixed",
             "ux": None, "uy": None, "kx": None, "ky": None, "case_id": None, "box": None, "group": None},
            {"id": 2, "name": "left", "target": "E6", "type": "fix_ux",
             "ux": None, "uy": None, "kx": None, "ky": None, "case_id": None, "box": None, "group": None},
            {"id": 3, "name": "right", "target": "E2", "type": "fix_ux",
             "ux": None, "uy": None, "kx": None, "ky": None, "case_id": None, "box": None, "group": None},
        ],
        "cases": [{"id": 1, "name": "gravity", "stage": 1}],
        "loads": [{
            "id": 1, "name": "gravity", "type": "gravity", "case_id": 1, "target": "*", "group": None,
            "gx": 0.0, "gy": -G, "q1": None, "q2": None, "direction": None, "dx": None, "dy": None,
            "fx": None, "fy": None, "kh": None, "kv": None, "water_y": None, "gamma_w": None, "mz": None,
        }],
        "combos": [],
        "solve_target": "all",
        "analysis": "srm",
        "srm": {"initial_factor": 0.8, "factor_increment": 0.1, "resolution": 0.05, "max_factor": 1.6,
                "u_limit_ratio": 0.05},
        "stages": {"init": {"method": "none"}, "list": []},
        "mesh": {"lc": 2.0, "nx": None, "ny": None, "element_type": "quad"},
        "points": pts, "edges": edges, "embedded_lines": [], "structs": [], "refinements": [],
    }


def run_case(name, params, timeout=900):
    """交给 OpenStrata2D.exe：--params、剖分、C# Tcl 求解。"""
    d = WORK / name
    if d.exists():
        shutil.rmtree(d)
    (OUT / f"params_{name}.json").write_text(json.dumps(params, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"[run] {name} ...", flush=True)
    rc, text, d = solve_params(params, d, timeout=timeout)
    log_path = OUT / f"run_{name}.log"
    log_path.write_text(text, encoding="utf-8")
    print(f"[run] {name} rc={rc} log={log_path}", flush=True)
    if text:
        print(text[-2500:], flush=True)
    return rc, d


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
            return float(fos), f"stage_end:{item.get('stage_name')}"
    return None, None


def plot_from_project(proj: Path, tag: str, fos):
    import matplotlib
    matplotlib.use("Agg")
    import matplotlib.pyplot as plt
    from matplotlib.collections import PolyCollection
    from matplotlib import font_manager

    for name in ("Microsoft YaHei", "SimHei", "SimSun", "Noto Sans CJK SC", "Arial Unicode MS"):
        if any(name.lower() in f.name.lower() for f in font_manager.fontManager.ttflist):
            plt.rcParams["font.sans-serif"] = [name] + plt.rcParams.get("font.sans-serif", [])
            break
    plt.rcParams["axes.unicode_minus"] = False

    OUT.mkdir(parents=True, exist_ok=True)
    saved = []
    post_path = proj / "results" / "post.json"
    if not post_path.exists():
        print("[plot] no post.json", post_path)
        return saved

    post = json.loads(post_path.read_text(encoding="utf-8-sig"))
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
        if not all(n in disp for n in conn):
            continue
        if not all(n in nodes for n in conn):
            continue
        xy = [[nodes[n][0], nodes[n][1]] for n in conn]
        polys.append(xy)
        um = [math.hypot(disp[n][0], disp[n][1]) for n in conn]
        umag_cell.append(sum(um) / len(um))
        uy_cell.append(sum(disp[n][1] for n in conn) / len(conn))
        g = gp.get(e) or []
        if g:
            k = len(g)
            plastic_cell.append(sum(1 for q in g if len(q) > 5 and q[5] is not None and q[5] >= -1e-3) / k)
        else:
            plastic_cell.append(0.0)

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
        fs_txt = f"Fs = {fos:.4f}" if fos is not None else "Fs = N/A"
        ax.set_title(f"{title}  |  {fs_txt}")
        ax.grid(True, ls=":", alpha=0.3)
        fig.tight_layout()
        path = OUT / fname
        fig.savefig(path, dpi=150, bbox_inches="tight")
        plt.close(fig)
        print("saved", path, path.stat().st_size)
        return path

    p1 = save_field(umag_cell, plt.cm.viridis, "Slope cut SRM - |u|", "|u| (m)", f"{tag}_disp_mag.png")
    if p1:
        saved.append(p1)
    p2 = save_field(plastic_cell, plt.cm.hot_r, "Slope cut SRM - plastic fraction", "plastic_fraction", f"{tag}_plastic.png")
    if p2:
        saved.append(p2)
    p3 = save_field(uy_cell, plt.cm.RdYlBu, "Slope cut SRM - uy", "uy (m)", f"{tag}_uy.png")
    if p3:
        saved.append(p3)
    return saved


def _finalize(summary):
    summary["geometry"] = {
        "H_m": 10,
        "slope_angle_deg": 45,
        "toe": [20, 0],
        "crest": [30, 10],
        "domain": "x=0~50 m, y=-10~10 m",
        "cut_wedge": "left-upper (0,0)-(20,0)-(30,10)-(0,10) deactivated in stage 2",
    }
    summary["material"] = {
        "type": "MohrCoulomb",
        "gamma_kN_m3": 20.0,
        "rho": 2000,
        "c_kPa": 12.38,
        "phi_deg": 20,
        "psi_deg": 0,
        "E_MPa": 100,
        "nu": 0.3,
        "note": "Dawson/Griffiths-like FoS~1.0 reference",
    }
    dest = Path(__file__).resolve().parent / "out" / "plots"
    dest.mkdir(parents=True, exist_ok=True)
    copied = []
    for p in summary.get("pngs") or []:
        src = Path(p)
        if src.exists():
            dst = dest / src.name
            shutil.copy2(src, dst)
            copied.append(str(dst))
    if summary.get("result_json") and Path(summary["result_json"]).exists():
        shutil.copy2(summary["result_json"], dest / "result.json")
    summary["copied_to"] = copied
    (OUT / "summary.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
    (dest / "summary.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
    print("SUMMARY", json.dumps(summary, indent=2, ensure_ascii=False), flush=True)


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    summary = {"geometry": {}, "material": {}, "Fs": None, "mode": None, "pngs": [], "result_json": None}

    fs, mode, proj = None, None, None
    try:
        rc, d = run_case("staged_cut", build_params_staged(), timeout=1200)
        res_path = d / "results" / "result.json"
        if res_path.exists():
            res = json.loads(res_path.read_text(encoding="utf-8-sig"))
            fs, mode = extract_fs(res)
            proj = d
            summary["staged_result"] = {"rc": rc, "Fs": fs, "mode": mode, "path": str(res_path)}
            print(f"[staged] Fs={fs} mode={mode}", flush=True)
    except Exception as e:
        print(f"[staged] failed: {e}", flush=True)
        summary["staged_error"] = str(e)

    fs2, mode2, d2 = None, None, None
    try:
        rc2, d2 = run_case("indep_srm", build_params_independent(), timeout=1200)
        res_path2 = d2 / "results" / "result.json"
        if res_path2.exists():
            res2 = json.loads(res_path2.read_text(encoding="utf-8-sig"))
            fs2, mode2 = extract_fs(res2)
            summary["indep_result"] = {"rc": rc2, "Fs": fs2, "mode": mode2, "path": str(res_path2)}
            print(f"[indep] Fs={fs2} mode={mode2}", flush=True)
    except Exception as e:
        print(f"[indep] failed: {e}", flush=True)
        summary["indep_error"] = str(e)

    pngs = []
    # Prefer stage-end Fs as primary; plot critical-state fields from independent SRM when available
    if fs is not None and fs2 is not None and d2 is not None:
        summary["Fs"] = fs
        summary["mode"] = mode
        summary["Fs_indep"] = fs2
        summary["result_json"] = summary["staged_result"]["path"]
        pngs += plot_from_project(d2, "srm", fs2)
        pngs += plot_from_project(proj, "stage_end", fs)
    elif fs is not None:
        summary["Fs"] = fs
        summary["mode"] = mode
        summary["result_json"] = summary.get("staged_result", {}).get("path")
        pngs += plot_from_project(proj, "stage_end", fs)
    elif fs2 is not None:
        summary["Fs"] = fs2
        summary["mode"] = mode2
        summary["result_json"] = summary.get("indep_result", {}).get("path")
        pngs += plot_from_project(d2, "srm", fs2)
    else:
        (OUT / "summary.json").write_text(json.dumps(summary, indent=2, ensure_ascii=False), encoding="utf-8")
        print("FAILED: no Fs", flush=True)
        return 1

    summary["pngs"] = [str(p) for p in pngs]
    _finalize(summary)
    return 0 if summary.get("Fs") is not None else 1


if __name__ == "__main__":
    sys.exit(main())
