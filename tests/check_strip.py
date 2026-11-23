#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""strip_load 对标：读 <工程>/results/model.vtu，轴线 σz 与地表相对沉降 vs 弹性半空间条形荷载解。
用法：python tests/check_strip.py <工程目录>
结果写 <工程>/results/strip_check.md
"""
import math, re, sys
try:
    sys.stdout.reconfigure(encoding="utf-8")
except Exception:
    pass
from pathlib import Path

proj = Path(sys.argv[1]); p, b, E, nu = 100e3, 1.0, 30e6, 0.3
txt = (proj / "results" / "model.vtu").read_text(encoding="utf-8")
def arr(name):
    m = re.search(r'Name="%s"[^>]*>([^<]*)<' % name, txt); return [float(v) for v in m.group(1).split()]
pts = re.search(r'<Points><DataArray[^>]*>([^<]*)<', txt).group(1).split()
P = [(float(pts[i]), float(pts[i + 1])) for i in range(0, len(pts), 3)]
conn = [int(v) for v in arr("connectivity")]; offs = [int(v) for v in arr("offsets")]
syy = arr("sigma_yy"); disp = arr("displacement")
cells, o = [], 0
for k in offs: cells.append(conn[o:k]); o = k

def theory(x, z):
    t1 = math.atan2(x - b, z); t2 = math.atan2(x + b, z); a = t2 - t1
    return p / math.pi * (a + math.sin(a) * math.cos(t1 + t2))

out = [
    "# strip_load 对标（Geo2D 几何边局部均布荷载 p=100 kPa，B=2 m，半模型）",
    "",
    "## 轴线 σz（取形心 x 最小的单元，理论按单元形心计算）",
    "",
    "| z/b | 形心 x (m) | z (m) | σz 理论 (kPa) | σz FE (kPa) | |Δ| (kPa) | 相对误差 % |",
    "|---|---|---|---|---|---|---|",
]
errs = []
for zb in (0.5, 1.0, 2.0, 4.0, 6.0, 10.0):
    z = zb * b
    best = None
    for c, s in zip(cells, syy):
        cx = sum(P[i][0] for i in c) / len(c); cy = sum(P[i][1] for i in c) / len(c)
        inside = min(P[i][1] for i in c) <= -z <= max(P[i][1] for i in c)
        if inside and (best is None or cx < best[0]): best = (cx, -cy, -s)
    cx, zz, sfe = best; st = theory(cx, zz); e = abs(sfe - st) / st * 100; errs.append((zb, e))
    out.append(f"| {zb} | {cx:.3f} | {zz:.3f} | {st/1e3:.3f} | {sfe/1e3:.3f} | {abs(sfe-st)/1e3:.3f} | **{e:.2f}** |")
surf = sorted((x, disp[3 * i + 1]) for i, (x, y) in enumerate(P) if abs(y) < 1e-9)
f = lambda x: (x + b) * math.log(abs(x + b)) - ((x - b) * math.log(abs(x - b)) if abs(x - b) > 1e-12 else 0)
s0 = surf[0][1]
out += [
    "",
    "## 地表相对沉降 s(0)-s(x)",
    "",
    "| x (m) | 理论 (mm) | FE (mm) | |Δ| (mm) | 相对误差 % |",
    "|---|---|---|---|---|",
]
for xt in (0.5, 1.0, 2.0, 3.0, 5.0):
    x, u = min(surf, key=lambda t: abs(t[0] - xt))
    th = 2 * (1 - nu ** 2) * p / (math.pi * E) * (f(x) - f(0)) * 1000
    fe = (u - s0) * 1000  # s向下: s(0)-s(x)=(-uy0)-(-uyx)=uyx-uy0
    out.append(f"| {x:.3f} | {th:.4f} | {fe:.4f} | {abs(fe-th):.4f} | **{abs(fe - th) / max(abs(th),1e-12) * 100:.2f}** |")
out += ["", f"中心地表沉降 FE = {-s0 * 1000:.4f} mm（参考 examples/strip_load：14.8384 mm，结构化网格）"]
# thick-layer approx note
out += ["", f"浅层 σz 相对误差：z/b=0.5..4 最大 {max(e for zb,e in errs if zb<=4):.2f}% ；z/b=10 为 {dict(errs)[10.0]:.2f}%（有限域边界效应）"]
(proj / "results" / "strip_check.md").write_text("\n".join(out) + "\n", encoding="utf-8")
print("\n".join(out))
