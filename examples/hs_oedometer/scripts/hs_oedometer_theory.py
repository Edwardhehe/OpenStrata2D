# -*- coding: utf-8 -*-
"""Hardening Soil 侧限压缩（oedometer）半解析理论。

假设（与 FEM 算例一致）：
- 一维应变：ε_h = ε_x = ε_z = 0，仅 ε_v = ε_y ≠ 0
- 排水、准静态；小应变扩展关闭（G0 = Eur/(2(1+ν))）
- 应力以土力学压缩为正（kPa）
- 主加载（virgin / NC 侧限）：采用 HS 定义的侧限模量 Eoed(σ)
- 卸载/再加载：弹性侧限模量由 Eur、ν 换算
      M_ur = Eur*(1-ν)/((1+ν)*(1-2ν))
  再乘应力水平因子（与 PLAXIS/Schanz HS 常用写法一致）

Eoed / Eur 的应力相关：
  E(σ) = E_ref * ((c*cosφ + σ*sinφ)/(c*cosφ + pref*sinφ))^m

积分：ε(σ2) - ε(σ1) = ∫_{σ1}^{σ2} dσ / E(σ)
"""
from __future__ import annotations

import math
from dataclasses import dataclass
from typing import List, Sequence, Tuple


@dataclass
class HSParams:
    E50: float
    Eoed: float
    Eur: float
    m: float
    c: float
    phi_deg: float
    nu: float
    pref: float
    K0nc: float
    Rf: float = 0.9

    @property
    def phi(self) -> float:
        return math.radians(self.phi_deg)

    @property
    def Mur(self) -> float:
        """弹性侧限模量（由 Eur、ν）。"""
        n = self.nu
        return self.Eur * (1.0 - n) / ((1.0 + n) * (1.0 - 2.0 * n))


def _alpha_beta(p: HSParams) -> Tuple[float, float]:
    return p.c * math.cos(p.phi), math.sin(p.phi)


def stiffness(E_ref: float, sigma: float, p: HSParams) -> float:
    """应力相关刚度；sigma 为压缩正。"""
    a, b = _alpha_beta(p)
    num = a + b * max(sigma, 1e-9)
    den = a + b * p.pref
    if den <= 0:
        return E_ref
    return E_ref * (num / den) ** p.m


def delta_eps(E_ref: float, s1: float, s2: float, p: HSParams, nsub: int = 800) -> float:
    """∫_{s1}^{s2} dσ / E(σ)。"""
    if abs(s2 - s1) < 1e-15:
        return 0.0
    a, b = _alpha_beta(p)
    if abs(p.m - 1.0) > 1e-12 and abs(b) > 1e-15:
        pref_fac = (a + b * p.pref) ** p.m

        def F(s: float) -> float:
            return (a + b * max(s, 1e-12)) ** (1.0 - p.m) / (b * (1.0 - p.m))

        return (pref_fac / E_ref) * (F(s2) - F(s1))
    hs = (s2 - s1) / nsub
    acc = 0.0
    for i in range(nsub):
        sa = s1 + i * hs
        sb = sa + hs
        ea = stiffness(E_ref, 0.5 * (sa + sb), p)
        acc += hs / ea
    return acc


def virgin_curve(
    p: HSParams, sigmas: Sequence[float], eps0: float = 0.0, s0: float = 0.0
) -> List[Tuple[float, float]]:
    out = [(s0, eps0)]
    s_prev, e_prev = s0, eps0
    for s in sigmas:
        de = delta_eps(p.Eoed, s_prev, s, p)
        e_prev = e_prev + de
        s_prev = s
        out.append((s_prev, e_prev))
    return out


def ur_curve(
    p: HSParams, s_start: float, e_start: float, sigmas: Sequence[float]
) -> List[Tuple[float, float]]:
    out = [(s_start, e_start)]
    s_prev, e_prev = s_start, e_start
    for s in sigmas:
        de = delta_eps(p.Mur, s_prev, s, p)
        e_prev = e_prev + de
        s_prev = s
        out.append((s_prev, e_prev))
    return out


def secant_moduli(sigmas: Sequence[float], epss: Sequence[float]) -> List[float]:
    out = []
    for i in range(1, len(sigmas)):
        de = epss[i] - epss[i - 1]
        ds = sigmas[i] - sigmas[i - 1]
        out.append(ds / de if abs(de) > 1e-16 else float("nan"))
    return out
