# -*- coding: utf-8 -*-
"""入口：排水压缩单元试验（DLL 点积分 PSC）。详见 triaxial_ctypes_cd.py。"""
from triaxial_ctypes_cd import run

if __name__ == "__main__":
    import json
    r = run()
    for k, v in r.items():
        print(k, json.dumps(v["metrics"], ensure_ascii=False, indent=2))
