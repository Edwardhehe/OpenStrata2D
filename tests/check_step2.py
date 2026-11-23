#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""第 2 步验收数值汇总：python tests/check_step2.py <geo2d_step2 根目录>"""
import json, math, re, sqlite3, sys
from pathlib import Path

root = Path(sys.argv[1])
def vtu(p):
    t = (p / "results" / "model.vtu").read_text(encoding="utf-8")
    a = lambda n: [float(v) for v in re.search(r'Name="%s"[^>]*>([^<]*)<' % n, t).group(1).split()]
    pts = re.search(r'<Points><DataArray[^>]*>([^<]*)<', t).group(1).split()
    P = [(float(pts[i]), float(pts[i + 1])) for i in range(0, len(pts), 3)]
    d = a("displacement"); return P, [(d[3 * i], d[3 * i + 1]) for i in range(len(P))]
res = lambda n: json.loads((root / n / "results" / "result.json").read_text(encoding="utf-8"))
out = []
# 静水压力
r = res("hydro"); th = 9810 * 10 ** 2 / 2
out.append(f"静水压力：节点力合力 Fx = {r['applied_Fx']:.3f} N/m，γwH²/2 = {th:.3f}，误差 {abs(r['applied_Fx'] - th) / th * 100:.2e}%；总反力 Rx = {r['reaction_Rx']:.3f}")
# 弹簧
r = res("spring"); P, D = vtu(root / "spring")
bot = [D[i][1] for i, (x, y) in enumerate(P) if abs(y + 10) < 1e-9]
q = 1800 * 9.81 * 10; k = 1e8
out.append(f"弹簧：外荷载 Fy = {r['applied_Fy']:.1f}，弹簧总反力 Ry = {r['spring_Ry']:.1f}（总反力 {r['reaction_Ry']:.1f}），误差 {abs(r['spring_Ry'] + r['applied_Fy']) / abs(r['applied_Fy']) * 100:.2e}%；"
           f"底面节点 uy 平均 {sum(bot) / len(bot) * 1000:.4f} mm（{min(bot) * 1000:.4f}~{max(bot) * 1000:.4f}），理论 −q/k = {-q / k * 1000:.4f} mm（q=ρgH={q:.0f} N/m²，k=1e8 N/m³）")
# 强制位移
P, D = vtu(root / "disp")
left = [D[i][0] for i, (x, y) in enumerate(P) if abs(x) < 1e-9]
out.append(f"强制位移：左边 {len(left)} 个节点 ux ∈ [{min(left) * 1000:.6f}, {max(left) * 1000:.6f}] mm，给定 10 mm，最大偏差 {max(abs(u - 0.01) for u in left):.2e} m")
# kh / 组合
c = json.loads((root / "combo" / "results" / "cases.json").read_text(encoding="utf-8"))
W = 1800 * 9.81 * 200
out.append(f"水平体力 kh=0.1：C3 合力 Fx = {c['case:3']['applied_Fx']:.3f} N/m，kh·W = {0.1 * W:.3f}，误差 {abs(c['case:3']['applied_Fx'] - 0.1 * W) / (0.1 * W) * 100:.2e}%")
for key, items in (("combo:1", {"case:1": 1.0, "case:2": 1.5}), ("combo:2", {"case:1": 1.0, "case:3": 1.0})):
    err = mx = 0
    for n, v in c[key]["disp"].items():
        s = [sum(f * c[k]["disp"][n][j] for k, f in items.items()) for j in (0, 1)]
        err = max(err, abs(s[0] - v[0]), abs(s[1] - v[1])); mx = max(mx, abs(v[0]), abs(v[1]))
    out.append(f"组合 {key}（{items}）：地表 uy = {c[key]['uy_surface_mm']:.4f} mm；与工况线性叠加最大差 {err:.2e} m（最大位移 {mx * 1000:.3f} mm）")
for k in ("case:1", "case:2", "case:3"):
    out.append(f"  {k}: ΣF = ({c[k]['applied_Fx']:.3f}, {c[k]['applied_Fy']:.3f}) N/m, uy_surface = {c[k]['uy_surface_mm']:.4f} mm")
# 重剖
c2 = json.loads((root / "combo_remesh" / "results" / "cases.json").read_text(encoding="utf-8"))
r1, r2 = res("combo"), res("combo_remesh")
def ncon(p):
    con = sqlite3.connect(str(p / "project.db"))
    m = {(a, b): n for a, b, n in con.execute("SELECT dim,geo_id,node_count FROM geo_mesh_map")}
    cs = [(t, ty) for t, ty in con.execute("SELECT target,type FROM constraints")]
    return m, cs
m1, cs1 = ncon(root / "combo"); m2, cs2 = ncon(root / "combo_remesh")
out.append(f"重剖不丢：lc 1.0→0.5，节点 {r1['nnode']}→{r2['nnode']}；约束定义 {cs1 == cs2}（{cs1}）")
for k in ("case:1", "case:2", "case:3"):
    out.append(f"  {k}: ΣF {c[k]['applied_Fx']:.3f},{c[k]['applied_Fy']:.3f} → {c2[k]['applied_Fx']:.3f},{c2[k]['applied_Fy']:.3f}")
out.append(f"  约束边节点数（E1 底/E7 左/E2 右）：{[m1.get((1, e)) for e in (1, 7, 2)]} → {[m2.get((1, e)) for e in (1, 7, 2)]}；目标 combo:1 地表 uy {r1['uy_surface_mm']:.4f} → {r2['uy_surface_mm']:.4f} mm")
txt = "\n".join(out); print(txt); (root / "step2_summary.txt").write_text(txt + "\n", encoding="utf-8")
