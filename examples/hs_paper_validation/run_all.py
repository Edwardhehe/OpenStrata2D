# -*- coding: utf-8 -*-
"""一键跑 HS 原论文复现：oedometer FE + CTC ctypes。"""
from __future__ import annotations
import importlib.util
import json
from pathlib import Path

HERE = Path(__file__).resolve().parent

def load(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    m = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(m)
    return m

def main():
    oed = load("oed065", HERE / "oedometer_schanz1999.py")
    oed0 = load("oed0", HERE / "oedometer_schanz1999_m0.py")
    tx = load("tx", HERE / "triaxial_ctypes_cd.py")
    print("=== oedometer m=0.65 ===")
    m1 = oed.run()
    print(json.dumps(m1.get("metrics", m1), indent=2, ensure_ascii=False))
    print("=== oedometer m=0 ===")
    m0 = oed0.run()
    print(json.dumps(m0.get("metrics", m0), indent=2, ensure_ascii=False))
    print("=== CTC ctypes ===")
    mt = tx.run()
    for k, v in mt.items():
        print(k, v["metrics"]["verdict"], "err_qf=", round(v["metrics"]["err_qf"], 5))
    print("DONE — see results/error_summary.md")

if __name__ == "__main__":
    main()
