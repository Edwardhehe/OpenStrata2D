#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
施工阶段一致性：界面工程库（project.db）与求解结果（post.json）。

  1. 从 project.db 独立推算各阶段累计状态（区域、构件、约束、荷载、水位、分区水位、预加力）。
  2. 若已求解：post.json 阶段数/名称/顺序、各阶段未激活单元 = 钝化区域的单元、各阶段输出构件 = 激活构件。

求解由 C# 写 Tcl，不再生成 scripts/geo2d_model.py。

用法：python tests/verify_stages.py <工程目录> [...]；退出码 0 = 全部通过；报告写 <工程>/results/verify_stages.txt
"""
import json, sqlite3, sys
from pathlib import Path


def _line(v):
    """测压线 JSON / 点表 -> 按 x 升序的 ((x, y), ...)；空 -> None（独立实现，不调用脚本）。"""
    if v is None or v == "":
        return None
    if isinstance(v, str):
        v = json.loads(v)
    pts = tuple(sorted((float(a), float(b)) for a, b in v))
    return pts if len(pts) >= 2 else None


def _wnorm(w):
    """{区域: (水位, 测压线)} 统一为可比较形式。"""
    return {int(k): (None if v[0] is None else round(float(v[0]), 9), _line(v[1])) for k, v in w.items()}


def db_read(db):
    c = sqlite3.connect(str(db)); c.row_factory = sqlite3.Row
    meta = {r["key"]: r["value"] for r in c.execute("SELECT key,value FROM meta")}
    st = [dict(r) for r in c.execute("SELECT * FROM stages ORDER BY seq,id")]
    items = [dict(r) for r in c.execute("SELECT * FROM stage_items ORDER BY stage_id,seq")]
    mats = {r["id"]: dict(r) for r in c.execute("SELECT * FROM materials")}
    regs = [dict(r) for r in c.execute("SELECT * FROM regions")]
    groups = {r["target_id"]: r["mesh_group"] for r in c.execute("SELECT target_id,mesh_group FROM mesh_controls WHERE kind='face'")}
    cons = [r[0] for r in c.execute("SELECT id FROM constraints")]
    loads = [dict(r) for r in c.execute("SELECT id,type,case_id FROM loads")]
    structs = [r[0] for r in c.execute("SELECT id FROM struct_members")] if c.execute(
        "SELECT name FROM sqlite_master WHERE name='struct_members'").fetchone() else []
    c.close()
    return meta, st, items, mats, regs, groups, cons, loads, structs


def verify(proj: Path):
    out, ok_all = [], True

    def chk(name, ok, det=""):
        nonlocal ok_all
        ok_all &= bool(ok); out.append(f"[{'PASS' if ok else 'FAIL'}] {name}  {det}")

    meta, st, items, mats, regs, groups, cons, loads, structs = db_read(proj / "project.db")
    staged = meta.get("analysis_mode") == "staged" and len(st) > 0
    chk("工程含施工阶段", staged, f"analysis_mode={meta.get('analysis_mode')} 阶段 {len(st)}")
    by = {}
    for it in items:
        by.setdefault(it["stage_id"], []).append(it)

    # ---- 累计状态：只由工程库推算
    reg_on = {r["id"]: True for r in regs}; str_on = {i: False for i in structs}; con_on = {i: True for i in cons}
    ld_on = {l["id"]: False for l in loads if l["type"] != "gravity"}; water = None
    wreg = {r["id"]: (r.get("water_table_y"), r.get("water_line")) for r in regs}
    exp = []
    for s in st:
        pre = {}
        for it in by.get(s["id"], []):
            on = it["action"] == "activate"; k = it["kind"]; tid = it["target_id"]
            if k == "region" and tid in reg_on: reg_on[tid] = on
            elif k == "group":
                for r in regs:
                    if (groups.get(r["id"]) or "") == (it["target_name"] or ""): reg_on[r["id"]] = on
            elif k == "struct" and tid in str_on:
                str_on[tid] = on
                if on and it["value"] is not None: pre[tid] = it["value"]
            elif k == "constraint" and tid in con_on: con_on[tid] = on
            elif k == "load" and tid in ld_on: ld_on[tid] = on
            elif k == "water":
                for r in regs:
                    if (tid is not None and r["id"] == tid) or (tid is None and (groups.get(r["id"]) or "") == (it["target_name"] or "")):
                        wreg[r["id"]] = (it["value"], it.get("data"))
            elif k == "case":
                for l in loads:
                    if l["case_id"] == tid and l["id"] in ld_on: ld_on[l["id"]] = on
        if s["water_y"] is not None:
            water = s["water_y"]
            # 阶段全域水位先作用于所有区域，本阶段的分区水位条目再覆盖（与界面 StageService 规则一致）
            wreg = {rid: (water, None) for rid in wreg}
            for it in by.get(s["id"], []):
                if it["kind"] == "water":
                    for r in regs:
                        if (it["target_id"] is not None and r["id"] == it["target_id"]) or (it["target_id"] is None and (groups.get(r["id"]) or "") == (it["target_name"] or "")):
                            wreg[r["id"]] = (it["value"], it.get("data"))
        exp.append({"wreg": _wnorm(wreg), "region": dict(reg_on), "struct": dict(str_on), "constraint": dict(con_on), "load": dict(ld_on), "water": water, "preload": pre})
    # ---- 结果：与工程库推算的累计状态对照
    pj = proj / "results" / "post.json"
    if staged and pj.exists():
        po = json.loads(pj.read_text(encoding="utf-8-sig"))
        ps = po.get("stages") or []
        chk("结果阶段 = 定义阶段（数量/名称/顺序）", [s["name"] for s in ps] == [s["name"] for s in st], f"{len(ps)} 个")
        cell_reg = {e: r for e, _, r in po["cells"]}
        for s, e in zip(ps, exp):
            t = po["targets"][s["target"]]
            ina = set(t.get("inactive") or [])
            want = {c for c, r in cell_reg.items() if not e["region"].get(r, True)}
            mem = sorted(int(m["id"]) for m in t.get("structs") or [])
            chk(f"结果 阶段 {s['index']}：未激活单元 = 钝化区域单元，输出构件 = 激活构件", ina == want and mem == sorted(i for i, v in e["struct"].items() if v),
                f"未激活 {len(ina)}/{len(cell_reg)}，构件 {mem}")
            if "water" in t:
                tw = _wnorm({k: (v.get("level"), v.get("line")) for k, v in t["water"].items()})
                chk(f"结果 阶段 {s['index']}：分区水位 = 定义", tw == e["wreg"], "" if tw == e["wreg"] else f"结果 {tw} ≠ 期望 {e['wreg']}")
        chk("阶段历史条目数", len(po.get("history") or []) == len(st))
        rj = proj / "results" / "result.json"
        if rj.is_file():
            res = json.loads(rj.read_text(encoding="utf-8-sig"))
            chk("result.json 为施工阶段求解", res.get("analysis") == "staged", str(res.get("solver")))
    txt = "\n".join(out) + f"\n合计 {sum('[PASS]' in x for x in out)}/{len(out)} 通过"
    (proj / "results").mkdir(exist_ok=True)
    (proj / "results" / "verify_stages.txt").write_text(txt + "\n", encoding="utf-8")
    print(f"== {proj}\n{txt}")
    return ok_all


if __name__ == "__main__":
    ok = all([verify(Path(a)) for a in sys.argv[1:]])
    sys.exit(0 if ok else 1)
