"""后处理校核：post.json / 导出表 与 OpenSees 原始输出（result.json、VTU）及理论解对比。
用法：python verify_post.py <工程目录>...   （按工程名选择专项理论检查）"""
import csv, json, math, sys, xml.etree.ElementTree as ET
from pathlib import Path

def load(p): return json.loads(Path(p).read_text(encoding="utf-8"))

def principal(a, b, c):
    r = math.hypot((a - b) / 2, c); return (a + b) / 2 + r, (a + b) / 2 - r

def vtu_arrays(path):
    root = ET.parse(path).getroot(); pc = root.find(".//Piece")
    arrs = {da.get("Name"): [float(x) for x in (da.text or "").split()] for da in root.iter("DataArray") if da.get("Name")}
    return int(pc.get("NumberOfPoints")), int(pc.get("NumberOfCells")), arrs

def verify(proj: Path):
    out = []
    def chk(n, ok, d=""): out.append((n, bool(ok), d))
    R = proj / "results"
    post = load(R / "post.json"); res = load(R / "result.json")
    T = post["targets"][post["main"]]
    nodes = {int(k): v for k, v in post["nodes"].items()}
    cells = post["cells"]
    # 1. 原始输出一致：位移 / 积分点数 / 主应力 = VTU
    ys = [p[1] for p in nodes.values()]; ymax = max(ys)
    surf = [T["disp"][str(n)][1] for n, p in nodes.items() if abs(p[1] - ymax) < 1e-6 * max(1, ymax - min(ys))]
    chk("post.地表 uy = result.json", abs(min(surf) - res["uy_surface_m"]) < 1e-12, f"{min(surf)*1000:.4f} mm")
    chk("post.节点/单元数 = result.json", len(nodes) == res["nnode"] and len(cells) == res["nelem"], f"{len(nodes)}/{len(cells)}")
    npt, nc, A = vtu_arrays(R / "model.vtu")
    chk("VTU 节点/单元数", npt == len(nodes) and nc == len(cells), f"{npt}/{nc}")
    bad = 0
    for k, (e, conn, rid) in enumerate(cells):
        g = T["gp"][str(e)]; m = len(g)
        a = sum(q[2] for q in g) / m; b = sum(q[3] for q in g) / m; c = sum(q[4] for q in g) / m
        s1, s3 = principal(a, b, c)
        if abs(A["sigma_yy"][k] - b) > 1e-6 * (abs(b) + 1) or abs(A["sigma_1"][k] - s1) > 1e-6 * (abs(s1) + 1) or abs(A["sigma_3"][k] - s3) > 1e-6 * (abs(s3) + 1):
            bad += 1
    chk("VTU σyy/σ1/σ3 = 积分点平均（独立复算）", bad == 0, f"不符 {bad}")
    pvd = ET.parse(R / "model.pvd").getroot()
    files = [d.get("file") for d in pvd.iter("DataSet")]
    chk("PVD 集合文件引用的 VTU 均存在且合法", files and all((R / f).exists() and vtu_arrays(R / f)[0] == len(nodes) for f in files), f"{len(files)} 个：{files}")
    name = proj.name
    # 2. 理论：矩形自重 σyy = −γz（单元积分点）
    if name in ("rect", "rect5"):
        g = 9.81 * 1800
        err = max(abs(q[3] - (-g * (ymax - q[1]))) for gl in T["gp"].values() for q in gl)
        chk("理论.矩形自重 σyy = −γz（积分点）", err < 0.01 * g * (ymax - min(ys)), f"最大偏差 {err/1000:.4f} kPa（γH = {g*(ymax-min(ys))/1000:.1f} kPa）")
        chk("理论.矩形自重地表沉降 21.8623 mm", abs(min(surf) * 1000 + 21.8623) < 5e-5, f"{min(surf)*1000:.4f} mm")
    # 3. 理论：悬臂梁 M = PL（底端）且 M 图线性 M(s) = P(L − s)；与 result.json 原始 M_absmax 一致
    if name == "struct_cantilever":
        P, L = 10e3, 10.0
        beams = [m for m in T.get("structs", []) if m.get("element") == "beam" and m.get("post_elements")]
        ends = []
        for e in beams[0]["post_elements"]:
            lf = e["local"]
            ends.append((e["xi"], e["yi"], -lf[2])); ends.append((e["xj"], e["yj"], lf[5]))
        base = max(ends, key=lambda q: abs(q[2]))
        chk("理论.悬臂梁 底端 |M| = PL（后处理端力）", abs(abs(base[2]) - P * L) / (P * L) < 1e-3, f"{abs(base[2])/1e3:.3f} kN·m/m，理论 {P*L/1e3:.3f}")
        err = max(abs(abs(m) - P * (L - math.hypot(x - base[0], y - base[1]))) for x, y, m in ends)
        chk("理论.悬臂梁 M 图线性 M(s)=P(L−s)", err < 1e-3 * P * L, f"{len(ends)} 个端点，最大偏差 {err:.3e} N·m")
        jump = max(abs(ends[2 * k + 1][2] - ends[2 * k + 2][2]) for k in range(len(ends) // 2 - 1))
        chk("内力图.相邻单元节点处 M 连续（i/j 端符号约定）", jump < 1e-6 * P * L, f"最大跳跃 {jump:.3e}")
        rm = [m for m in res.get("structs", []) if m.get("element") == "beam"][0]["M_absmax"]
        chk("内力图.|M|max = result.json 原始 M_absmax", abs(abs(base[2]) - rm) < 1e-6 * rm, f"{rm:.3f}")
    # 4. 剖面线：section_Syy.csv = 原始积分点 → 节点平均 → 线性插值（独立复算）；条形荷载轴线 σz vs 弹性解
    sec = proj / "export" / "section_Syy.csv"
    if sec.exists():
        rows = list(csv.DictReader(open(sec, encoding="utf-8-sig")))
        nod = {}; cnt = {}
        for e, conn, rid in cells:
            g = T["gp"][str(e)]; v = sum(q[3] for q in g) / len(g)
            for n in conn: nod[n] = nod.get(n, 0) + v; cnt[n] = cnt.get(n, 0) + 1
        nod = {n: nod[n] / cnt[n] for n in nod}
        def interp(x, y):
            for e, conn, rid in cells:
                for k in range(1, len(conn) - 1):
                    (ax, ay), (bx, by), (cx, cy) = nodes[conn[0]], nodes[conn[k]], nodes[conn[k + 1]]
                    det = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay)
                    l1 = ((x - ax) * (cy - ay) - (cx - ax) * (y - ay)) / det; l2 = ((bx - ax) * (y - ay) - (x - ax) * (by - ay)) / det
                    if min(1 - l1 - l2, l1, l2) >= -1e-9: return (1 - l1 - l2) * nod[conn[0]] + l1 * nod[conn[k]] + l2 * nod[conn[k + 1]]
        bad = sum(abs(float(r["Syy_kPa"]) - interp(float(r["x_m"]), float(r["y_m"])) / 1000) > 1e-6 * (abs(float(r["Syy_kPa"])) + 1) for r in rows)
        chk("剖面.section_Syy.csv = 原始积分点独立复算插值", rows and bad == 0, f"{len(rows)} 点，不符 {bad}")
        if name == "strip":
            p0, b = 100e3, 1.0
            def bous(x, z):
                t1 = math.atan2(x - b, z); t2 = math.atan2(x + b, z); a = t2 - t1
                return p0 / math.pi * (a + math.sin(a) * math.cos(t1 + t2))
            errs = []
            for r in rows:
                x, z = float(r["x_m"]), -float(r["y_m"])
                if z >= 1.0 * b and z <= 10 * b:
                    th = bous(x, z); errs.append((z, abs(-float(r["Syy_kPa"]) * 1000 - th) / th))
            worst = max(errs, key=lambda q: q[1])
            chk("理论.条形荷载剖面 σz vs Boussinesq（z = 1b~10b）", worst[1] < 0.10, f"{len(errs)} 点，最大误差 {worst[1]*100:.2f}% @ z={worst[0]:.2f} m")
    # 5. 塑性区：post.json 积分点屈服判别 = VTU plastic_fraction；DP 超屈服工况出现塑性区，弹性工况无
    dp = [q for gl in T["gp"].values() for q in gl if q[5] is not None]
    yielded = sum(q[5] >= -1e-3 for q in dp)
    if dp:
        badf = sum(abs(A["plastic_fraction"][k] - sum(q[5] is not None and q[5] >= -1e-3 for q in T["gp"][str(e)]) / len(T["gp"][str(e)])) > 1e-12
                   for k, (e, conn, rid) in enumerate(cells))
        chk("塑性区.VTU plastic_fraction = 积分点屈服判别", badf == 0, f"不符 {badf}")
    if name == "strip_dp":
        chk("塑性区.DP 荷载边缘局部屈服（c=10 kPa, φ=30°, q=100 kPa ≈ 0.33 qu）出现塑性区", yielded > 0, f"{yielded}/{len(dp)} 积分点屈服，单元 {sum(any(q[5] is not None and q[5] >= -1e-3 for q in g) for g in T['gp'].values())}")
    if name == "strip_dp_el":
        chk("塑性区.DP 高强度（c=1 MPa）保持弹性：无塑性区", dp and yielded == 0, f"{yielded}/{len(dp)}，f max = {max(q[5] for q in dp):.3f}")
    if name == "strip":
        chk("塑性区.弹性材料无 DP 积分点（不显示塑性区）", not dp and max(A["plastic_fraction"]) == 0, f"DP 点 {len(dp)}")
    # 导出表（若存在）：与 post.json 原始值一致
    ex = proj / "export"
    if (ex / "nodes.csv").exists():
        rows = list(csv.DictReader(open(ex / "nodes.csv", encoding="utf-8-sig")))
        bad = [r for r in rows if abs(float(r["ux_mm"]) - T["disp"][r["node"]][0] * 1000) > 1e-6 or abs(float(r["uy_mm"]) - T["disp"][r["node"]][1] * 1000) > 1e-6]
        chk("导出.nodes.csv 位移 = post.json", len(rows) == len(nodes) and not bad, f"{len(rows)} 行")
    if (ex / "elements.csv").exists():
        rows = list(csv.DictReader(open(ex / "elements.csv", encoding="utf-8-sig")))
        bad = 0
        for r in rows:
            g = T["gp"][r["element"]]; m = len(g)
            a = sum(q[2] for q in g) / m; b = sum(q[3] for q in g) / m; c = sum(q[4] for q in g) / m
            s1, s3 = principal(a, b, c)
            for key, v in (("sxx_kPa", a), ("syy_kPa", b), ("txy_kPa", c), ("s1_kPa", s1), ("s3_kPa", s3)):
                if abs(float(r[key]) - v / 1000) > 1e-6 * (abs(v / 1000) + 1): bad += 1
        chk("导出.elements.csv σxx/σyy/τxy/σ1/σ3 = 原始积分点复算", len(rows) == len(cells) and bad == 0, f"{len(rows)} 行，不符 {bad}")
    if (ex / "elements.csv").exists():
        rows = list(csv.DictReader(open(ex / "elements.csv", encoding="utf-8-sig")))
        if rows and "plastic_fraction" in rows[0]:
            bad = sum(abs(float(r["plastic_fraction"]) - (sum(q[5] is not None and q[5] >= -1e-3 for q in T["gp"][r["element"]]) / len(T["gp"][r["element"]])
                       if any(q[5] is not None for q in T["gp"][r["element"]]) else 0)) > 1e-12 for r in rows)
            chk("导出.elements.csv plastic_fraction = 积分点屈服判别", bad == 0, f"不符 {bad}")
    if (ex / "members.csv").exists():
        rows = list(csv.DictReader(open(ex / "members.csv", encoding="utf-8-sig")))
        raw = {}
        for m in T.get("structs", []):
            for e in m.get("post_elements", []):
                lf, bs = e["local"], e["basic"]
                if len(lf) >= 6: raw[(str(e["tag"]), "i")] = (-lf[0], lf[1], -lf[2]); raw[(str(e["tag"]), "j")] = (lf[3], -lf[4], lf[5])
                else:
                    n = bs[0] if bs else (-lf[0] if lf else 0)
                    raw[(str(e["tag"]), "i")] = (n, 0, 0); raw[(str(e["tag"]), "j")] = (bs[0] if bs else (lf[1] if len(lf) > 1 else 0), 0, 0)
        bad = 0
        for r in rows:
            n, v, m = raw[(r["element"], r["end"])]
            bad += any(abs(float(r[k]) - x / 1000) > 1e-9 * (abs(x / 1000) + 1) for k, x in (("N_kN", n), ("V_kN", v), ("M_kNm", m)))
        chk("导出.members.csv N/V/M = OpenSees localForce", rows and len(rows) == len(raw) and bad == 0, f"{len(rows)} 行，不符 {bad}")
    if (ex / "results.xlsx").exists():
        import zipfile, re as _re
        z = zipfile.ZipFile(ex / "results.xlsx")
        wb = z.read("xl/workbook.xml").decode("utf-8")
        names = _re.findall(r'<sheet name="([^"]+)"', wb)
        cnt = {nm: z.read(f"xl/worksheets/sheet{i+1}.xml").decode("utf-8").count("<row ") - 1 for i, nm in enumerate(names)}
        ok = z.testzip() is None and cnt.get("nodes") == len(nodes) and cnt.get("elements") == len(cells)
        for nm in names:
            if (ex / f"{nm}.csv").exists(): ok &= cnt[nm] == len(list(csv.DictReader(open(ex / f"{nm}.csv", encoding="utf-8-sig"))))
        chk("导出.results.xlsx 合法（OpenXML zip），各工作表行数 = CSV", ok, str(cnt))
    if (ex / "vtu" / "model.pvd").exists():
        pv = ET.parse(ex / "vtu" / "model.pvd").getroot()
        fl = [d.get("file") for d in pv.iter("DataSet")]
        chk("导出.vtu/model.pvd 合法且引用的 VTU 均存在", pv.tag == "VTKFile" and pv.get("type") == "Collection" and fl and all(vtu_arrays(ex / "vtu" / f)[0] == len(nodes) for f in fl), f"{len(fl)} 个")
    return out

def main():
    ok = True
    for a in sys.argv[1:]:
        p = Path(a).resolve(); r = verify(p)
        print(f"== {p}")
        for n, o, d in r:
            print(f"  [{'PASS' if o else 'FAIL'}] {n}  {d}"); ok &= o
        print(f"  合计 {sum(x[1] for x in r)}/{len(r)} 通过")
    sys.exit(0 if ok else 1)

if __name__ == "__main__":
    main()
