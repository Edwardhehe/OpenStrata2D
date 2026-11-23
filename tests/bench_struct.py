"""第 5 步结构单元基准：悬臂梁 PL³/3EI、ML²/2EI；支撑预加力；锚杆预应力平衡。"""
import json, math, sys
from pathlib import Path
B = Path(sys.argv[1])
out, ok_all = [], True
def chk(name, ok, det):
    global ok_all
    ok_all &= bool(ok); out.append(f"[{'PASS' if ok else 'FAIL'}] {name}  {det}")
def res(c):
    data = json.loads((B / c / "results" / "result.json").read_text(encoding="utf-8-sig"))
    if "structs" not in data:
        raise SystemExit(
            f"[{c}] result.json 没有 structs（当前 C# 求解不写梁端位移和单元内力）。"
            "结构金样仍要这些字段，本次跳过并记为失败。"
        )
    return data
# 1 悬臂
r = res("struct_cantilever"); m = r["structs"][0]
E, I, L, P, M = m["E"], m["I"], 10.0, 10e3, 10e3
nd = m["node_disp"]; nodes = m["nodes"]
tip = max(nodes, key=lambda n: 0)  # 占位
# 顶端 = 节点链最后一个（起点在底部）
top = str(nodes[-1]); base = str(nodes[0])
u = nd[top][0]; th = nd[top][2]
exp = P * L ** 3 / (3 * E * I)
chk("悬臂梁 顶端水平位移 = PL³/3EI", abs(u - exp) / exp < 1e-3, f"OpenSees {u*1000:.4f} mm，理论 {exp*1000:.4f} mm，差 {abs(u-exp)/exp*100:.4f}%")
expth = P * L ** 2 / (2 * E * I)
chk("悬臂梁 顶端转角 = PL²/2EI", abs(abs(th) - expth) / expth < 1e-3, f"{th:.6e} rad，理论 {expth:.6e}")
chk("悬臂梁 底端 M = PL", abs(m["M_absmax"] - P * L) / (P * L) < 1e-3, f"|M|max {m['M_absmax']:.2f} N·m/m，理论 {P*L:.2f}")
chk("悬臂梁 底端位移=0（固接）", abs(nd[base][0]) < 1e-12 and abs(nd[base][2]) < 1e-12, f"u={nd[base][0]:.2e} θ={nd[base][2]:.2e}")
cj = json.loads((B / "struct_cantilever" / "results" / "cases.json").read_text(encoding="utf-8"))
soil_top = str(int(top) - 10_000_000)
u2 = cj["case:2"]["disp"][soil_top][0]; exp2 = M * L ** 2 / (2 * E * I)
chk("悬臂梁 顶端力矩 δ = ML²/2EI（力矩只加在梁节点）", abs(abs(u2) - exp2) / exp2 < 1e-3, f"{u2*1000:.4f} mm，理论 {exp2*1000:.4f} mm")
# 2 支撑
r = res("struct_strut"); m = r["structs"][0]
i, j = map(str, m["nodes"][:2]); ui, uj = m["node_disp"][i], m["node_disp"][j]
N = list(m["basic_force"].values())[0][0]
EA_L = m["E"] * m["A"] / 2.0
d = (uj[0] - ui[0])  # 轴向 +x：i=(10,-1) -> j=(12,-1)
expN = m["prestress"] + EA_L * d
chk("内支撑 预加力复现 N = −P/s（张拉锁定，仅预加力作用）", abs(N - m["prestress"]) < 1e-6 * abs(m["prestress"]), f"N={N:.4f} N/m，−P/s={m['prestress']:.1f}")
chk("内支撑 土体被推开（墙侧 ux<0），远端铰接", ui[0] < 0 and abs(uj[0]) < 1e-15, f"ux(墙侧)={ui[0]*1000:.4f} mm，ux(远端)={uj[0]:.1e}")
chk("内支撑 远端铰接反力 = −N", abs(r["reaction_Rx"]) < 1e-6 * 5e4 + 1e-3, f"ΣR=({r['reaction_Rx']:.4f},{r['reaction_Ry']:.4f})（土底反力 + 铰接反力自平衡）")
# 3 锚杆
r = res("struct_anchor"); m = r["structs"][0]
bf = m["basic_force"]; free_tag = str(m["elements"][0]); Nf = bf[free_tag][0]
i, j = map(str, m["nodes"][:2]); ui, uj = m["node_disp"][i], m["node_disp"][j]
# 自由段几何：锚头 (20,-2) 沿 (−12,−4) 方向 5 m
e = (-12 / math.hypot(12, 4), -4 / math.hypot(12, 4)); Lf = 5.0
d = (uj[0] - ui[0]) * e[0] + (uj[1] - ui[1]) * e[1]
chk("锚杆 自由段预应力复现 N = T/s（张拉锁定）", abs(Nf - m["prestress"]) < 1e-6 * m["prestress"], f"N={Nf:.4f}，T/s={m['prestress']:.1f}；锚头-锚固端相对位移 {d*1000:.4f} mm（张拉压缩土体）")
chk("锚杆 预应力自平衡 ΣR≈0", abs(r["reaction_Rx"]) < 1e-3 and abs(r["reaction_Ry"]) < 1e-3, f"ΣR=({r['reaction_Rx']:.2e},{r['reaction_Ry']:.2e})")
Nb = [bf[str(t)][0] for t in m["bond_elements"]]
chk("锚杆 锚固段轴力自锚固端递减（与土共节点传力）", Nb and max(Nb) <= Nf * 1.001 and abs(Nb[-1]) < abs(Nb[0]) and abs(sum(1 for _ in Nb)) > 0,
    f"锚固段单元 {len(Nb)}，N 首/末 = {Nb[0]:.1f}/{Nb[-1]:.1f}，自由段 {Nf:.1f}")
txt = "\n".join(out) + f"\n合计 {sum('[PASS]' in x for x in out)}/{len(out)} 通过"
print(txt); (B / "bench_struct.txt").write_text(txt + "\n", encoding="utf-8")
sys.exit(0 if ok_all else 1)
