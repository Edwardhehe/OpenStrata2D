# -*- coding: utf-8 -*-
"""HS 原论文复现公共工具：路径、参数、双曲线理论、OpenSees 调用。"""
from __future__ import annotations

import ctypes
import math
import os
import subprocess
from dataclasses import dataclass, asdict
from pathlib import Path
from typing import Dict, List, Optional, Sequence, Tuple

HERE = Path(__file__).resolve().parent
ROOT_EX = HERE.parent  # examples/hs_paper_validation
ROOT = ROOT_EX.parents[1]  # repository root
OUT = ROOT_EX / "out"
RES = ROOT_EX / "results"
OUT.mkdir(parents=True, exist_ok=True)
RES.mkdir(parents=True, exist_ok=True)


@dataclass
class HSPaperParams:
    """与 nDMaterial HardeningSoil 参数顺序一致的子集。"""

    name: str
    E50: float
    Eoed: float
    Eur: float
    m: float
    c: float
    phi_deg: float
    psi_deg: float
    nu: float
    pref: float
    K0nc: float
    Rf: float = 0.9
    source: str = ""

    @property
    def phi(self) -> float:
        return math.radians(self.phi_deg)

    @property
    def Ei(self) -> float:
        # PLAXIS 常用：Ei = 2 E50 / (2 - Rf)
        return 2.0 * self.E50 / (2.0 - self.Rf)

    @property
    def G0_off(self) -> float:
        # 关闭小应变：G0 = Eur / (2(1+nu))
        return self.Eur / (2.0 * (1.0 + self.nu))

    @property
    def Mur(self) -> float:
        n = self.nu
        return self.Eur * (1.0 - n) / ((1.0 + n) * (1.0 - 2.0 * n))

    def to_dict(self) -> dict:
        d = asdict(self)
        d["Ei"] = self.Ei
        d["G0_off"] = self.G0_off
        d["Mur"] = self.Mur
        return d


# Schanz, Vermeer, Bonnier (1999) Tab.1 — loose Hostun sand
# Eoed/E50=0.8, Eur/E50=3.0, E50=20 MPa; pref 取常规范 100 kPa
SCHANZ1999_HOSTUN_LOOSE = HSPaperParams(
    name="Schanz1999_Hostun_loose",
    E50=20000.0,
    Eoed=16000.0,
    Eur=60000.0,
    m=0.65,
    c=0.1,  # 论文砂 c=0；数值上用极小粘聚力避免零应力奇异
    phi_deg=34.0,
    psi_deg=0.0,
    nu=0.20,
    pref=100.0,
    K0nc=1.0 - math.sin(math.radians(34.0)),
    Rf=0.9,
    source="Schanz, Vermeer, Bonnier (1999) Beyond 2000..., Tab.1; Figs.5–6",
)

# Benz (2007) / numgeo HS-MN benchmark — dense Hostun sand
BENZ_NUMGEO_HOSTUN_DENSE = HSPaperParams(
    name="Benz_numgeo_Hostun_dense",
    E50=30000.0,
    Eoed=30000.0,
    Eur=90000.0,
    m=0.55,
    c=0.1,
    phi_deg=42.0,
    psi_deg=16.0,
    nu=0.25,
    pref=100.0,
    K0nc=0.4,
    Rf=0.9,
    source="numgeo Hardening-Soil-MN drained triaxial benchmark (Benz 2007 Hostun dense)",
)


def find_opensees() -> Path:
    env = (os.environ.get("GEO2D_OPENSEES_EXE") or "").strip()
    cands = []
    if env:
        cands.append(Path(env))
    cands += [
        ROOT / "artifacts" / "solvers" / "OpenSees.exe",
        ROOT / "solvers" / "OpenSees.exe",
    ]
    for p in cands:
        if p.is_file():
            return p.resolve()
    raise FileNotFoundError("OpenSees.exe not found")


def find_hs_dll() -> Path:
    cands = [
        ROOT / "plugins" / "HardeningSoil" / "build" / "windows" / "HardeningSoil.dll",
        ROOT / "artifacts" / "solvers" / "HardeningSoil.dll",
    ]
    for p in cands:
        if p.is_file():
            return p.resolve()
    raise FileNotFoundError("HardeningSoil.dll not found")


def mat_tcl_args(p: HSPaperParams, rho: float = 0.0, init: Optional[Tuple[float, float, float, float]] = None) -> str:
    """E50 Eoed Eur m c phi psi nu pref K0nc Rf Ei alpha Hpp gamma07 G0 [rho sxx syy s33 sxy]"""
    base = (
        f"{p.E50:g} {p.Eoed:g} {p.Eur:g} {p.m:g} {p.c:g} {p.phi_deg:g} {p.psi_deg:g} "
        f"{p.nu:g} {p.pref:g} {p.K0nc:g} {p.Rf:g} {p.Eur:g} 0.0 0.0 1e-4 {p.G0_off:g}"
    )
    if init is not None:
        sxx, syy, s33, sxy = init
        return f"{base} {rho:g} {sxx:g} {syy:g} {s33:g} {sxy:g}"
    return f"{base} {rho:g}"


def run_opensees(tcl: Path) -> str:
    exe = find_opensees()
    dll = find_hs_dll()
    env = os.environ.copy()
    env["PATH"] = ";".join([str(dll.parent), r"C:\msys64\ucrt64\bin", env.get("PATH", "")])
    env["GEO2D_OPENSEES_EXE"] = str(exe)
    proc = subprocess.run(
        [str(exe), tcl.name],
        cwd=str(tcl.parent),
        env=env,
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
        timeout=120,
    )
    log = tcl.with_suffix(".log")
    text = (proc.stdout or "") + "\n" + (proc.stderr or "")
    log.write_text(text, encoding="utf-8")
    if "DONE" not in text:
        raise RuntimeError(f"OpenSees failed: {tcl.name}; see {log}")
    return text


def stiffness_factor(p: HSPaperParams, sigma3: float) -> float:
    a = p.c * math.cos(p.phi)
    b = math.sin(p.phi)
    num = a + b * max(sigma3, 1e-9)
    den = a + b * p.pref
    return (num / den) ** p.m


def E50_at(p: HSPaperParams, sigma3: float) -> float:
    return p.E50 * stiffness_factor(p, sigma3)


def Eur_at(p: HSPaperParams, sigma3: float) -> float:
    return p.Eur * stiffness_factor(p, sigma3)


def qf_mc(p: HSPaperParams, sigma3: float) -> float:
    sphi = math.sin(p.phi)
    return (2.0 * sphi / (1.0 - sphi)) * (sigma3 + p.c / math.tan(p.phi) if abs(math.tan(p.phi)) > 1e-12 else sigma3)


def hyperbola_eps1(p: HSPaperParams, sigma3: float, q: float) -> float:
    """PLAXIS/Schanz 主加载双曲线：ε1 = ((2-Rf)/(2 E50)) * q / (1 - q/qa)。"""
    E50 = E50_at(p, sigma3)
    qf = qf_mc(p, sigma3)
    qa = qf / p.Rf
    if q <= 0:
        return 0.0
    if q >= 0.999 * qa:
        q = 0.999 * qa
    return ((2.0 - p.Rf) / (2.0 * E50)) * q / (1.0 - q / qa)


def hyperbola_curve(
    p: HSPaperParams, sigma3: float, n: int = 80, q_max_ratio: float = 0.98
) -> List[Tuple[float, float]]:
    """返回 (eps1, q) 列表。"""
    qf = qf_mc(p, sigma3)
    qs = [qf * q_max_ratio * i / n for i in range(0, n + 1)]
    return [(hyperbola_eps1(p, sigma3, q), q) for q in qs]


def oed_stiffness(E_ref: float, sigma: float, p: HSPaperParams) -> float:
    a = p.c * math.cos(p.phi)
    b = math.sin(p.phi)
    num = a + b * max(sigma, 1e-9)
    den = a + b * p.pref
    return E_ref * (num / den) ** p.m


def oed_delta_eps(E_ref: float, s1: float, s2: float, p: HSPaperParams, nsub: int = 600) -> float:
    if abs(s2 - s1) < 1e-15:
        return 0.0
    hs = (s2 - s1) / nsub
    acc = 0.0
    for i in range(nsub):
        sa = s1 + i * hs
        sb = sa + hs
        ea = oed_stiffness(E_ref, 0.5 * (sa + sb), p)
        acc += hs / ea
    return acc


def rel_err(fe: float, ref: float) -> float:
    if abs(ref) < 1e-15:
        return float("nan")
    return (fe - ref) / ref


def load_hs_dll(extra_bases: Sequence[Path] | None = None):
    """加载 HardeningSoil.dll 的 HS_* ABI，供论文三轴单点试验。"""
    cands: list[Path] = []
    env = os.environ.get("GEO2D_HS_PLUGIN") or os.environ.get("GEO2D_HS_DLL")
    if env:
        p = Path(env)
        cands += [p / "HardeningSoil.dll", p] if p.is_dir() else [p]
    bases = [ROOT, Path.cwd()]
    if extra_bases:
        bases = list(extra_bases) + bases
    for b in bases:
        cands.append(b / "plugins" / "HardeningSoil" / "build" / "windows" / "HardeningSoil.dll")
        cands.append(b / "artifacts" / "solvers" / "HardeningSoil.dll")
    lib_path = next((c.resolve() for c in cands if c.is_file()), None)
    if lib_path is None:
        raise FileNotFoundError("未找到 HardeningSoil.dll。请放到 plugins/HardeningSoil/build/windows/，或设置 GEO2D_HS_PLUGIN。")
    # MinGW/gfortran runtime (libgfortran, libgcc, libwinpthread, libquadmath)
    runtime_dirs = [lib_path.parent, Path(r"C:\msys64\ucrt64\bin")]
    for d in runtime_dirs:
        if d.is_dir() and hasattr(os, "add_dll_directory"):
            try:
                os.add_dll_directory(str(d))
            except OSError:
                pass
    os.environ["PATH"] = os.pathsep.join(str(d) for d in runtime_dirs if d.is_dir()) + os.pathsep + os.environ.get("PATH", "")
    lib = ctypes.CDLL(str(lib_path))
    if not hasattr(lib, "HS_Create"):
        raise RuntimeError(f"HS_* ABI missing in {lib_path}")
    lib.HS_Create.restype = ctypes.c_void_p
    lib.HS_Create.argtypes = [ctypes.c_int, ctypes.POINTER(ctypes.c_double), ctypes.c_double, ctypes.c_int]
    lib.HS_Destroy.argtypes = [ctypes.c_void_p]
    lib.HS_SetCommitStress.restype = ctypes.c_int
    lib.HS_SetCommitStress.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_double), ctypes.c_int]
    lib.HS_SetTrialStrain.restype = ctypes.c_int
    lib.HS_SetTrialStrain.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_double), ctypes.c_int]
    lib.HS_GetStress.restype = ctypes.c_int
    lib.HS_GetStress.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_double), ctypes.c_int]
    lib.HS_GetTangent.restype = ctypes.c_int
    lib.HS_GetTangent.argtypes = [ctypes.c_void_p, ctypes.POINTER(ctypes.c_double), ctypes.c_int]
    lib.HS_CommitState.restype = ctypes.c_int
    lib.HS_CommitState.argtypes = [ctypes.c_void_p]
    lib.HS_RevertToLastCommit.restype = ctypes.c_int
    lib.HS_RevertToLastCommit.argtypes = [ctypes.c_void_p]
    if hasattr(lib, "localInit"):
        lib.localInit.restype = ctypes.c_int
        rc = lib.localInit()
        if rc != 0:
            raise RuntimeError(f"HardeningSoil localInit failed rc={rc}")
    return lib, lib_path, ""
    return abs(fe - ref) / abs(ref)
