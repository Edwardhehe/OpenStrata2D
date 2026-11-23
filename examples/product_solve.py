# -*- coding: utf-8 -*-
"""算例入口：调用 OpenStrata2D.exe，走界面同一条剖分和 C# Tcl 求解。"""
from __future__ import annotations

import json
import os
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


def app_exe() -> Path:
    """优先 Release，其次 Debug。也可设 GEO2D_APP。"""
    env = os.environ.get("GEO2D_APP")
    cands = []
    if env:
        cands.append(Path(env))
    cands.extend([
        ROOT / "src" / "Geo2D.App" / "bin" / "Release" / "net8.0-windows" / "OpenStrata2D.exe",
        ROOT / "src" / "Geo2D.App" / "bin" / "Debug" / "net8.0-windows" / "OpenStrata2D.exe",
    ])
    for c in cands:
        if c.is_file():
            return c
    raise FileNotFoundError(
        "未找到 OpenStrata2D.exe。请先 dotnet build OpenStrata2D.sln -c Release，或设置 GEO2D_APP。"
    )


def find_opensees_exe() -> Path:
    """与 OpenSeesRunner 相同的查找顺序。"""
    env = os.environ.get("GEO2D_OPENSEES_EXE")
    if env and Path(env).is_file():
        return Path(env).resolve()
    cands = [
        ROOT / "artifacts" / "solvers" / "OpenSees.exe",
        ROOT / "solvers" / "OpenSees.exe",
        ROOT / "tools" / "OpenSees" / "OpenSees.exe",
        Path.home() / "OpenSees" / "OpenSees3.8.0" / "bin" / "OpenSees.exe",
        Path(r"C:\OpenSees\OpenSees3.8.0\bin\OpenSees.exe"),
    ]
    for c in cands:
        if c.is_file():
            return c.resolve()
    for d in os.environ.get("PATH", "").split(os.pathsep):
        if not d:
            continue
        p = Path(d) / "OpenSees.exe"
        if p.is_file():
            return p.resolve()
    raise FileNotFoundError("未找到 OpenSees.exe。请设置 GEO2D_OPENSEES_EXE。")


def run_opensees_tcl(tcl_path: Path, require_markers: list[str] | None = None, timeout: float = 120.0) -> str:
    """在脚本目录里跑 OpenSees.exe。挡墙等自写 Tcl 用这个，不经过已删除的 tcl_mech。"""
    exe = find_opensees_exe()
    env = dict(os.environ)
    tcl_lib = exe.parent.parent / "lib" / "tcl8.6"
    if (tcl_lib / "init.tcl").is_file() and not env.get("TCL_LIBRARY"):
        env["TCL_LIBRARY"] = str(tcl_lib)
    env["PATH"] = str(exe.parent) + os.pathsep + env.get("PATH", "")
    proc = subprocess.run(
        [str(exe), tcl_path.name],
        cwd=str(tcl_path.parent),
        capture_output=True, text=True, encoding="utf-8", errors="replace",
        timeout=float(os.environ.get("GEO2D_OPENSEES_TIMEOUT", timeout)),
        env=env,
    )
    out = (proc.stdout or "") + "\n" + (proc.stderr or "")
    (tcl_path.parent / "opensees.log").write_text(out, encoding="utf-8")
    missing = [m for m in (require_markers or []) if m not in out]
    if missing or proc.returncode != 0:
        raise RuntimeError(f"OpenSees 失败 rc={proc.returncode}，缺少 {missing}")
    return out


def solve_params(params: dict, work: Path, timeout: float = 900) -> tuple[int, str, Path]:
    """把参数写入 work，再 --params --mesh --solve --exit。返回 (退出码, 日志, 工程目录)。"""
    work = Path(work)
    work.mkdir(parents=True, exist_ok=True)
    jp = work / "example_params.json"
    jp.write_text(json.dumps(params, ensure_ascii=False), encoding="utf-8")
    log = work / "run.log"
    env = dict(os.environ)
    env["GEO2D_ROOT"] = str(ROOT)
    env["PYTHONUTF8"] = "1"
    exe = ROOT / "artifacts" / "solvers" / "OpenSees.exe"
    if exe.is_file():
        env.setdefault("GEO2D_OPENSEES_EXE", str(exe))
    r = subprocess.run(
        [str(app_exe()), "--params", str(jp), str(work), "--mesh", "--solve", "--exit", "--log", str(log)],
        capture_output=True, text=True, encoding="utf-8", errors="replace",
        timeout=timeout, env=env, cwd=str(ROOT),
    )
    text = log.read_text(encoding="utf-8", errors="replace") if log.is_file() else ""
    text += (r.stdout or "") + (r.stderr or "")
    return r.returncode, text, work
