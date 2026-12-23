# -*- coding: utf-8 -*-
"""GTS 分批剖分：两相邻面先后剖分，共享边节点须一致、无双节点缝。"""
from __future__ import annotations
import json
import math
import sys
from pathlib import Path

OUT = Path(__import__("tempfile").gettempdir()) / "openstrata2d-batch-mesh-pytest"
OUT.mkdir(parents=True, exist_ok=True)

def build_two_layer_params(region_ids, face_lc):
    # 矩形 0..20 x -10..0，水平线 y=-4 分成两面
    # 点: 1(0,0) 2(20,0) 3(20,-4) 4(0,-4) 5(20,-10) 6(0,-10)
    points = [
        {"id": 1, "x": 0, "y": 0},
        {"id": 2, "x": 20, "y": 0},
        {"id": 3, "x": 20, "y": -4},
        {"id": 4, "x": 0, "y": -4},
        {"id": 5, "x": 20, "y": -10},
        {"id": 6, "x": 0, "y": -10},
    ]
    edges = [
        {"id": 1, "kind": "line", "start": 1, "end": 2},  # top
        {"id": 2, "kind": "line", "start": 2, "end": 3},
        {"id": 3, "kind": "line", "start": 3, "end": 4},  # shared
        {"id": 4, "kind": "line", "start": 4, "end": 1},
        {"id": 5, "kind": "line", "start": 3, "end": 5},
        {"id": 6, "kind": "line", "start": 5, "end": 6},
        {"id": 7, "kind": "line", "start": 6, "end": 4},
    ]
    regions = [
        {"id": 1, "name": "upper", "outer": [1, 2, 3, 4], "holes": [], "mesh_lc": face_lc.get(1), "element_type": "quad"},
        {"id": 2, "name": "lower", "outer": [-3, 5, 6, 7], "holes": [], "mesh_lc": face_lc.get(2), "element_type": "quad"},
    ]
    return {
        "g": 9.81,
        "mesh_region_ids": region_ids,
        "materials": [{"id": 1, "name": "soil", "type": "ElasticIsotropic", "E": 3e7, "nu": 0.3, "rho": 2000}],
        "mesh": {"lc": 2.0, "element_type": "quad", "nx": None, "ny": None},
        "points": points,
        "edges": edges,
        "regions": regions,
        "embedded_lines": [],
        "refinements": [],
        "structs": [],
    }

def run_build_mesh(params, work: Path):
    """用当前薄剖分脚本（只 import gmsh）剖分。"""
    work.mkdir(parents=True, exist_ok=True)
    root = Path(__file__).resolve().parents[1]
    template = (root / "src" / "Geo2D.App" / "Scripts" / "mesh_only_template.py").read_text(encoding="utf-8")
    scripts = work / "scripts"
    scripts.mkdir(exist_ok=True)
    (scripts / "mesh_params.json").write_text(json.dumps(params, ensure_ascii=False), encoding="utf-8")
    (scripts / "geo2d_mesh.py").write_text(template, encoding="utf-8")
    import subprocess
    py = sys.executable
    r = subprocess.run([py, str(scripts / "geo2d_mesh.py")], cwd=str(work), capture_output=True, text=True, encoding="utf-8", errors="replace")
    (work / "run_stdout.txt").write_text(r.stdout or "", encoding="utf-8")
    (work / "run_stderr.txt").write_text(r.stderr or "", encoding="utf-8")
    if r.returncode != 0:
        raise RuntimeError(f"mesh failed code={r.returncode}\n{r.stdout}\n{r.stderr}")
    emap = json.loads((work / "mesh" / "entity_map.json").read_text(encoding="utf-8"))
    return emap

def edge_node_coords(work: Path, edge_id: int, emap):
    """从 msh 读节点坐标（简易 MSH4/2 解析用 gmsh）。"""
    import gmsh
    msh = work / "mesh" / "model.msh"
    gmsh.initialize()
    gmsh.option.setNumber("General.Terminal", 0)
    gmsh.open(str(msh))
    tags = emap["edges"].get(str(edge_id), [])
    coords = {}
    for nid in tags:
        # getNode
        try:
            c, _, _, _ = gmsh.model.mesh.getNode(nid)
            coords[nid] = (c[0], c[1])
        except Exception:
            pass
    gmsh.finalize()
    return coords

def main():
    report = []
    # Batch1: only region 1, size 2.0
    w1 = OUT / "batch1"
    if w1.exists():
        import shutil
        shutil.rmtree(w1)
    p1 = build_two_layer_params([1], {1: 2.0, 2: 0.8})
    emap1 = run_build_mesh(p1, w1)
    report.append(f"batch1 regions={list(emap1['regions'].keys())} edges={list(emap1['edges'].keys())}")
    assert "1" in emap1["regions"], emap1
    assert "2" not in emap1["regions"]
    shared = 3
    nodes1 = set(emap1["edges"].get(str(shared), []))
    report.append(f"batch1 shared edge {shared} nodes={sorted(nodes1)}")

    # Batch2: region 1+2 (union), sizes differ
    w2 = OUT / "batch2"
    if w2.exists():
        import shutil
        shutil.rmtree(w2)
    p2 = build_two_layer_params([1, 2], {1: 2.0, 2: 0.8})
    emap2 = run_build_mesh(p2, w2)
    report.append(f"batch2 regions={list(emap2['regions'].keys())}")
    assert "1" in emap2["regions"] and "2" in emap2["regions"]
    nodes2 = set(emap2["edges"].get(str(shared), []))
    report.append(f"batch2 shared edge {shared} nodes={sorted(nodes2)}")

    # 两面区域节点都应包含共享边全部节点
    r1 = set(emap2["regions"]["1"])
    r2 = set(emap2["regions"]["2"])
    in_both = nodes2 <= (r1 & r2) or nodes2.issubset(r1 | r2)
    # 更严：共享边每个节点应同时属于两面的节点集（边界节点在 getNodesForPhysicalGroup 通常两边都有）
    missing_r1 = nodes2 - r1
    missing_r2 = nodes2 - r2
    report.append(f"shared in region1 missing={sorted(missing_r1)} region2 missing={sorted(missing_r2)}")

    coords = edge_node_coords(w2, shared, emap2)
    # 双节点缝：同坐标不同 id
    buckets = {}
    for nid, xy in coords.items():
        key = (round(xy[0], 6), round(xy[1], 6))
        buckets.setdefault(key, []).append(nid)
    dups = {k: v for k, v in buckets.items() if len(set(v)) > 1}
    report.append(f"coord buckets={len(buckets)} dups={dups}")

    ok = (not missing_r1) and (not missing_r2) and (not dups) and len(nodes2) >= 2
    (OUT / "REPORT.txt").write_text("\n".join(report) + f"\nRESULT={'PASS' if ok else 'FAIL'}\n", encoding="utf-8")
    print("\n".join(report))
    print("RESULT", "PASS" if ok else "FAIL")
    return 0 if ok else 1

if __name__ == "__main__":
    sys.exit(main())
