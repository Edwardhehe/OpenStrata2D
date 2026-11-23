# OpenSees 稳态渗流调研报告

- **日期**：2026-10-21 Asia/Shanghai
- **范围**：官方文档 / 命令 / 示例 / 论文与论坛 / 与 Geo2D 当前 Tcl 渗流路径对比
- **约束**：只读对照仓库；本报告不改产品求解代码
- **实现位置已变更**（标注于 2026-11-10）：报告里提到的 `src/Geo2D.App/Scripts/tcl_mech/seepage_steady.py` 已删除，现行渗流 Tcl 由 C# 的 `Services/Tcl/TclSeepageSteadyWriter` 写出。调研结论（OpenSees 无独立稳态渗流求解器、采用热传导比拟 + `twoNodeLink`）不受影响。
- **结论一句话**：标准 OpenSees **没有**独立的「稳态渗流」Laplace 求解器；官方渗流相关能力集中在 **Biot u-p 两相耦合单元**（动力/固结）；Geo2D M4 用 **热传导–渗流比拟 + `twoNodeLink` 标量弹簧网** 在 `OpenSees.exe` Static 上求解 ∇·(k∇h)=0，与官方 u-p 路径本质不同。

---

## 1. 要点摘要

| 主题 | 结论 |
|---|---|
| 专用稳态渗流命令 | **无**。无 `seepage` / `heatConduction`（库存 3.8.0 亦无 `HeatTransfer`） |
| 官方孔压/两相 | UCSD / UW 的 **u-p 单元族**（`quadUP`、`9_4_QuadUP`、`SSPquadUP`、`brickUP` 等），基于 Biot，渗透率进**阻尼/耗散项**，面向动力与孔压消散 |
| 水头 / 孔压 BC | `fix` DOF3（或 4）= 排水边界（常压 0）；非零孔压多用 `MultipleSupport` + `imposedMotion`（`-vel`）+ Constant `timeSeries`；`sp` 在位移 DOF 上亦常见于类比法 |
| 稳态工程做法（社区） | ① 超长时步 Transient 伪静力使 u-p 接近静水/渗流平衡；② 热–渗流比拟（他软件或自建弹簧/传导网）；③ STKO 自定义脚本迭代修正负孔压（潜水面） |
| Geo2D 当前路径 | 三角单元 Ke 分解为 `twoNodeLink`（DOF1=水头），Static 一步求解；与 u-p **不共用**单元/DOF/分析类型 |

---

## 2. 官方文档与命令

### 2.1 文档入口

| 资源 | 链接 | 说明 |
|---|---|---|
| Soil Models & Solid-Fluid Coupled Elements（用户手册章） | https://opensees.berkeley.edu/OpenSees/manuals/usermanual/1501.htm | ND 土体模型 + 固液全耦合单元总览；示例指向 http://cyclic.ucsd.edu/opensees |
| FourNodeQuadUP（新文档） | https://opensees.github.io/OpenSeesDocumentation/user/manual/model/elements/FourNodeQuadUP.html | `element quadUP`，`-ndm 2 -ndf 3` |
| Four Node Quad u-p（Wiki） | https://opensees.berkeley.edu/wiki/index.php/Four_Node_Quad_u-p_Element | 参数、渗透率典型范围、recorder 说明 |
| SSPquadUP（Wiki） | https://opensees.berkeley.edu/wiki/index.php/SSPquadUP_Element | **仅动态分析**；`alpha` 稳定参数 |
| SSPquadUP（新文档） | https://opensees.github.io/OpenSeesDocumentation/user/manual/model/elements/SSPquadUP.html | 含可选边孔压 `Pup/Plow/Pleft/Pright` |
| 9_4_QuadUP | https://opensees.github.io/OpenSeesDocumentation/user/manual/model/elements/NineFourNodeQuadUP.html | 角点有 p，边中点仅 u |
| BrickUP / bbarBrickUP / 20_8_BrickUP | https://opensees.github.io/OpenSeesDocumentation/user/manual/model/elements/BrickUP.html 等 | 3D，`-ndm 3 -ndf 4`，p 在 DOF4 |
| TwoNodeLink | https://opensees.github.io/OpenSeesDocumentation/user/manual/model/elements/TwoNodeLink.html | 通用两节点链杆；**非渗流专用**，可作弹簧类比 |
| 孔压排水 BC 示例（旧手册） | https://opensees.berkeley.edu/OpenSees/manuals/usermanual/4195.htm | Constant + MultipleSupport + imposedMotion |
| 底边界（位移固定、孔压自由） | https://opensees.berkeley.edu/OpenSees/manuals/usermanual/4193.htm | `fix` 1/2，放开 3 |
| OpenSeesPy SSPquadUP | https://openseespydoc.readthedocs.io/en/stable/src/SSPquadUP.html | Python API 对照 |
| OpenSees for Fire / HeatTransfer | https://openseesforfire.github.io/Subpages/heattransfer.html | 独立热传导模块；**库存 OpenSees 3.8.0 无此命令**（产品 ADR 已验证） |

### 2.2 u-p 单元命令（可借鉴）

```tcl
# 2D 四节点 u-p（Biot）
model basic -ndm 2 -ndf 3
element quadUP $eleTag $i $j $k $l $thick $matTag $bulk $fmass $hPerm $vPerm <$b1 $b2 $t>

# 2D SSP 稳定 u-p（仅 Transient/动态）
element SSPquadUP $eleTag $i $j $k $l $matTag $thick $fBulk $fDen $k1 $k2 $void $alpha <$b1 $b2>

# 2D 九节点（角点有 p）
element 9_4_QuadUP $eleTag $N1..$N9 $thick $matTag $bulk $fmass $permX $permY <$b1 $b2>

# 3D
model basic -ndm 3 -ndf 4
element brickUP $eleTag $N1..$N8 $matTag $bulk $fmass $permX $permY $permZ <$bX $bY $bZ>
```

要点：

- `$bulk ≈ B_f / n`（水约 2.2e6 kPa / 孔隙率）
- `$hPerm/$vPerm`：渗透系数；Wiki 给土类量级表（砾石 >1e-1 cm/s … 粘土 <1e-7 cm/s）
- 体荷载对 u-p：**用重力加速度分量**，不是重度（与普通 `quad` 不同）
- 记录孔压：`recorder Node ... -dof 3 vel`（2D）或 `-dof 4 vel`（3D）——注意用 **vel** 通道读 p

### 2.3 孔压 / 水头边界命令（可借鉴）

```tcl
# A) 排水边界：孔压固定为 0
fix $node 1 1 1          ;# 2D：ux uy p 全固定 → p=0
# 或不固定位移、只固定 p：
# fix $node 0 0 1

# B) 非零孔压（旧手册 EQ-drain 写法）
set tsTag "Constant -factor $pValue"
timeSeries Constant 1 -factor $pValue
pattern MultipleSupport 3 {
  groundMotion 64 Plain -vel 1
  imposedMotion $nodeTag 3 64
}

# C) 重力阶段提高渗透以快速达静水，再 updateParameter 改回真实 k
parameter 10001 element $eleTag vPerm
parameter 10002 element $eleTag hPerm
updateParameter 10001 1.0e-4
updateParameter 10002 1.0e-4
```

伪静力/「准稳态」重力（UW 边坡算例惯用）：

```tcl
# Transient + 很大 dt，避免 Static/Transient 混用冲突
integrator Newmark 0.5 0.25
analysis Transient
analyze 10 500
analyze 10 5000
```

### 2.4 热–渗流比拟与 `twoNodeLink`（产品采用）

Laplace 渗流 ∇·(k∇h)=0 与稳态热传导同构：

| 渗流 | 热传导类比 |
|---|---|
| 总水头 h | 温度 T |
| 渗透系数 k | 导热系数 λ |
| 流量 q | 热流 |

Geo2D 在库存 OpenSees **无热单元**前提下，把三角传导矩阵 Ke 的非对角项拆成成对弹簧刚度，用 `twoNodeLink` 承载：

```tcl
model basic -ndm 2 -ndf 2
# 每节点：DOF1=水头，uy 固定
fix $n 0 1
uniaxialMaterial Elastic $mid $kSpring   ;# kSpring = -Ke_ij（成对累加）
element twoNodeLink $mid $i $j -mat $mid -dir 1 -orient 1 0 0 0 1 0
# Dirichlet 水头
timeSeries Constant 1
pattern Plain 1 1 {
  sp $nLeft  1 $hL
  sp $nRight 1 $hR
}
analysis Static
analyze 1
# 读水头
puts $f "$n [nodeDisp $n 1]"
```

他软件先例：ANSYS VM163（Groundwater Seepage，PLANE55 热类比）；MDPI 土坝瞬态热–渗流类比论文 https://www.mdpi.com/2073-4441/15/7/1423 。

---

## 3. 示例

| 示例 | 链接 | 与稳态渗流关系 |
|---|---|---|
| Dynamic 2D Effective Stress Analysis of Slope | https://opensees.berkeley.edu/wiki/index.php/Dynamic_2D_Effective_Stress_Analysis_of_Slope | `9_4_QuadUP`；重力用大时步 Transient 达静水；`fix` 地下水位以上 p=0；震前 `updateParameter` 改渗透率 |
| OpenSees Days 2012 Geotech Examples PDF | https://opensees.berkeley.edu/OpenSees/workshops/OpenSeesDays2012/B2_GeotechExamples.pdf | 1D 固结 `9_4_QuadUP`；SSPquadUP 介绍 |
| Effective Stress Site Response（OpenSeesPy） | https://openseespydoc.readthedocs.io/en/latest/src/freeFieldEffective.html | 层状场地有效应力；孔压 DOF |
| UCSD 示例集 | http://cyclic.ucsd.edu/opensees | 手册指向的饱和土/耦合算例 |
| Geo2D 单元 Tcl 探针 | `tests/_tcl_seepage_m4/unit_seepage.tcl` | 产品 twoNodeLink 水头网完整样例 |
| Geo2D 经典对比 | `docs/seepage-classic-compare/report.md` | 1D / 分层 / 堤坝绕流 / 无水位 |

---

## 4. 论文与论坛

### 4.1 论文 / 技术文献

| 文献 | 用途 |
|---|---|
| McGann, Arduino, Mackenzie-Helnwein (2012). *Stabilized single-point 4-node quadrilateral element for dynamic analysis of fluid saturated porous media.* Acta Geotechnica 7:297–311. DOI: 10.1007/s11440-012-0168-5 | SSPquadUP 理论 |
| Zienkiewicz & Shiomi (1984). Dynamic behavior of saturated porous media; generalized Biot. IJNAMG | u-p 理论基础 |
| Biot 多孔介质理论（经典） | 固液耦合控制方程 |
| MDPI Water 15(7):1423 (2023). Earth Dam Seepage Using Transient Thermal FEA | 热–渗流类比框架（非 OpenSees，可借鉴变量映射） |
| ANSYS VM163 Groundwater Seepage | 工业验证：热分析解 Laplace 渗流 |

### 4.2 论坛 / 社区

| 讨论 | 链接 | 要点 |
|---|---|---|
| STKO「Seepage analysis」：能否用 QuadUP 算边坡稳态测压水头 | https://www.asdeasoft.net/forum/viewtopic.php?t=2278 | 社区用 **u-p + 超长时步伪静力**；负孔压需迭代把 p<0 节点 `fix` 到 0（潜水面）；STKO 提供 customCommand，拟做成内置步 |
| OpenSees Community：边坡稳定 + 渗流 | https://opensees.berkeley.edu/community/viewtopic.php?p=2195 | 确认可用 U-P 耦合单元做土坝类问题 |
| UCSD u-p 全动态 Biot 讨论 | https://opensees.berkeley.edu/community/viewtopic.php?t=72344 | 现有 u-p 多为略去流体惯性的形式；极高速运动需求受限 |
| Geo2D ADR M4 | `docs/adr-tcl-backend.md` §3.7 | 选型：无 HeatTransfer；QuadUP Static 不解稳态渗流 → 采用 twoNodeLink |

**STKO 线程对「官方路径能做什么」的工程含义**：

1. QuadUP **可以**在 Transient 大时步下得到看似合理的头/压分布，但本质是耦合力学–孔压，不是纯渗流 Laplace。
2. 未知潜水面时需 **迭代**：已知井/库水位 Dirichlet → 算 → 负压节点改零压 → 重算。
3. 伪静力必须用 **很大 duration/dt**，否则自重瞬时施加产生虚假惯性。

---

## 5. 与 Geo2D 当前 Tcl 渗流路径的差异

### 5.1 产品路径（现状）

实现：`src/Geo2D.App/Scripts/tcl_mech/seepage_steady.py`

| 项 | Geo2D M4 |
|---|---|
| 方程 | ∇·(k∇h)=0（标量水头） |
| 离散 | 与自研 FEM 相同的三角 Ke；四边形剖成两三角 |
| OpenSees 表达 | `twoNodeLink` + `Elastic` 弹簧；`-orient 1 0 0 0 1 0` 锁局部轴 1 → 全局 X |
| DOF | `-ndm 2 -ndf 2`；DOF1=h，uy `fix` |
| BC | 自由边 Dirichlet 水头（区域水位 / `head_of`）；`sp $n 1 $h` |
| 分析 | **Static** 一步 |
| 输出 | `seepage_head.out` → `{node: h}`；上层再算孔压、梯度、Darcy 流速与 VTU |
| 后端 | 已收敛到仅 OpenSees.exe Tcl（python 自研路径已移除，见 `tests/_tcl_seepage_m4/report.txt`） |
| 验证 | M4 清单 PASS；经典案例 C1–C4 全过（`docs/seepage-classic-compare`） |

### 5.2 对照表

| 维度 | 官方 u-p / 社区伪稳态 | Geo2D twoNodeLink |
|---|---|---|
| 物理 | 固液耦合（Biot）；可含骨架变形 | 纯渗流（刚性骨架假设） |
| 未知量 | u_x, u_y, p | 仅 h |
| 渗透项位置 | 阻尼/耦合矩阵 | 刚度矩阵（弹簧） |
| Static | **不能**直接解稳态渗流 | **可以** |
| Transient 大步 | 可逼近静水/渗流头 | 不需要 |
| 非饱和 / 逸出面 | 需脚本迭代负压截断 | **未做** |
| 各向异性 k | 单元 `hPerm/vPerm` 原生支持 | 当前各向同性标量 k（材料 `Permeability`） |
| 与力学同模型 | 同一 mesh/同一分析序列可接力动力 | 渗流与力学 analyze **分离**；孔压经 `resolve_seepage` 折入荷载 |
| 库存 3.8.0 依赖 | 标准 u-p 命令可用 | 仅用 `twoNodeLink`/`sp`/`Static`（稳健） |
| `-orient` 警告 | — | 有 WARNING（忽略节点局部轴），结果与 FEM 一致 |

### 5.3 选型再确认（与 ADR / checklist 一致）

1. **HeatTransfer**：OpenSees-for-Fire 有；本机 `OpenSees.exe` 3.8.0 **无** → 否。
2. **QuadUP / SSPquadUP Static**：渗透在阻尼 → Static 不组装稳态渗流方程；Transient 探针未可靠填满内部水头 → 否（作产品默认）。
3. **twoNodeLink 比拟** → 是：与自研 Ke 等价、Static 可解、经典案例误差 < 容差。

### 5.4 若未来要「更官方」可借鉴方向（仅调研，未改代码）

| 方向 | 价值 | 风险 / 成本 |
|---|---|---|
| u-p + 超长 Transient 作施工前静水 | 与动力液化/有效应力流程统一 | 非纯渗流；负压/逸出面需 STKO 式迭代；网格需 ndf=3 |
| 自编译带 HeatTransfer 的 OpenSees | 真正热–渗流类比单元 | 分发/版本负担大 |
| 扩展 twoNodeLink：各向异性、非饱和 van Genuchten | 保持 Static 简洁 | 需改组装与材料 UI |
| 逸出面迭代（p≤0 截断） | 大坝下游坡更真实 | 算法与收敛控制 |

---

## 6. 可借鉴命令速查（复制用）

### 6.1 产品风格稳态渗流（已采用）

见 `tests/_tcl_seepage_m4/unit_seepage.tcl` 与 `write_seepage_tcl()`：节点 + `fix * 0 1` + `twoNodeLink` + `sp` 水头 + `analysis Static`。

### 6.2 官方风格孔压耦合（动力/固结，非产品默认）

```tcl
wipe
model basic -ndm 2 -ndf 3
# ... nodes with 3 dofs; mid-side of 9_4 may need ndf switch ...
nDMaterial PressureDependMultiYield02 1 ...
element quadUP 1 1 2 3 4 1.0 1 2.2e6 1.0 1.0e-4 1.0e-4 0.0 -9.81
# 地表排水
fix $surfaceNode 0 0 1
# 重力：弹性阶段 + 大时步 Transient
updateMaterialStage -material 1 -stage 0
constraints Transformation
test NormDispIncr 1e-4 35 1
algorithm Newton
numberer RCM
system ProfileSPD
integrator Newmark 0.5 0.25
analysis Transient
analyze 10 500
analyze 10 5000
recorder Node -file pore.out -time -nodeRange 1 $nNode -dof 3 vel
```

### 6.3 非零孔压 Dirichlet（手册）

```tcl
timeSeries Constant 1 -factor 0.4495
pattern MultipleSupport 3 {
  groundMotion 64 Plain -vel 1
  imposedMotion 64 3 64
}
```

---

## 7. 参考链接汇总

**官方 / Wiki**

- https://opensees.berkeley.edu/OpenSees/manuals/usermanual/1501.htm
- https://opensees.berkeley.edu/wiki/index.php/Four_Node_Quad_u-p_Element
- https://opensees.berkeley.edu/wiki/index.php/SSPquadUP_Element
- https://opensees.berkeley.edu/wiki/index.php/Dynamic_2D_Effective_Stress_Analysis_of_Slope
- https://opensees.github.io/OpenSeesDocumentation/user/manual/model/elements/FourNodeQuadUP.html
- https://opensees.github.io/OpenSeesDocumentation/user/manual/model/elements/SSPquadUP.html
- https://opensees.github.io/OpenSeesDocumentation/user/manual/model/elements/NineFourNodeQuadUP.html
- https://opensees.github.io/OpenSeesDocumentation/user/manual/model/elements/TwoNodeLink.html
- https://opensees.berkeley.edu/OpenSees/manuals/usermanual/4195.htm
- https://opensees.berkeley.edu/OpenSees/workshops/OpenSeesDays2012/B2_GeotechExamples.pdf

**OpenSeesPy / Fire**

- https://openseespydoc.readthedocs.io/en/stable/src/SSPquadUP.html
- https://openseesforfire.github.io/Subpages/heattransfer.html

**论坛 / 类比**

- https://www.asdeasoft.net/forum/viewtopic.php?t=2278
- https://opensees.berkeley.edu/community/viewtopic.php?p=2195
- https://opensees.berkeley.edu/community/viewtopic.php?t=72344
- https://www.mdpi.com/2073-4441/15/7/1423

**仓库内对照**

- `docs/adr-tcl-backend.md` §3.7
- `docs/tcl-seepage-m4-checklist.md`
- `docs/seepage-classic-compare/report.md`
- `src/Geo2D.App/Scripts/tcl_mech/seepage_steady.py`
- `tests/_tcl_seepage_m4/`

---

## 8. 调研结论（给后续产品决策）

1. **不要**期待库存 OpenSees 提供 PLAXIS/GTS 式「稳态渗流」菜单命令；官方能力是 **有效应力/液化/固结** 的 u-p 耦合。
2. Geo2D 现用 **twoNodeLink 水头网** 在数学上正确、工程上已用经典案例验证，且避开了 u-p 对 Static 的结构性限制——**继续作为稳态渗流默认路径合理**。
3. 若要做「渗流面 / 非饱和 / 与动力同模型」，应单独立项：优先评估 STKO 式负压迭代或真正的非饱和本构，而不是简单换成 `quadUP` Static。
4. `twoNodeLink -orient` 警告可忽略；钝角三角可能出现负弹簧刚度，线弹性 Static 下与 Ke 仍等价（产品已斜网格验证）。
