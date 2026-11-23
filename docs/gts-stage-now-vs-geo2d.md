# GTS「施工阶段」本机实勘 vs Geo2D 现阶段能力

> 日期：2026-10-20（Asia/Shanghai）  
> 范围：2D；组/阶段类型本期关注 **应力 / 渗流 / 应力-渗流-边坡**。  
> 本回合：**只写评估、不改业务代码**；未改 `tcl_mech`（并行 Tcl 补齐）。  
> GTS 工程保持打开，仅截图/UIA 只读探查。

---

## 1. 本机 GTS 实勘摘要

进程：`NXGTmain`（PID 见当时会话），主窗标题 `GTS NX - [NXGT1]`。  
入口：功能区 **静力/边坡分析 → 施工阶段 → 施工阶段管理**（另有「施工阶段助手」等）。

已打开并捕获的对话框：

| 窗体 | 关键控件（UIA 名） | 本机当前值 |
|------|-------------------|------------|
| **施工阶段组** | 名称、阶段类型、添加/修改/删除/复制、定义施工阶段、关闭；列表列「号/名称」 | 名称=`施工阶段组-1`；**阶段类型=`应力-渗流-边坡`** |
| **定义施工阶段** | 施工阶段组名称、阶段号、阶段名称、阶段类型、移动到上一个/下一个、新建/插入/删除、分析控制…、输出控制…、组数据/激活数据/钝化数据、LDF…、位移清零、边坡稳定(SRM)、边坡稳定(SAM)、子步骤…、排列/显示数据、保存/关闭 | 组=`施工阶段组-1`；阶段=`1: 施工阶段-1`；**子阶段类型=`应力`**；分析控制/输出控制/LDF/子步骤 **灰显(en=False)** |

数据模型（与参考稿一致，本机已确认组类型文案）：

```
阶段组(1..N, 带组类型) → 有序阶段(N) → 分析工况绑「整套组」（非单阶段）
```

组数据树分类：**网格 / 边界条件 / 静力荷载 / 接触**（拖入激活或钝化）。

截图目录（用户机）：

仓库外的 GTS 扫描目录（本地对照用，不随仓库分发）

| 文件 | 内容 |
|------|------|
| `W00_定义施工阶段.png` / `S00_define-stage-screen.png` | 定义施工阶段整窗 |
| `W01_施工阶段组.png` / `S10_stageset-maybe-obscured.png` | 施工阶段组 |
| `W02_GTS NX - [NXGT1].png` / `S20_main-overview.png` | 主界面+功能区 |
| `S01_define-header.png` | 定义窗顶栏字段 |
| `S02_define-right-opts.png` / `W13_right-panel-options.png` | 右侧 LDF/清零/SRM/SAM/子步骤 |
| `S03_define-act-cols.png` | 组数据/激活/钝化列 |
| `uia-tree.txt` | 两窗完整 UIA 树 |
| `windows.txt` | 顶层 HWND 列表 |

参考稿为内部对照清单（未逐点点验）；Geo2D 己方 GUI 点查记录未纳入本仓库。

---

## 2. Geo2D 现状（本仓库）

### 2.1 数据 / 持久化

| 实体 | 现状 | 对照 GTS |
|------|------|----------|
| **StageSet / 阶段组** | **无**；仅扁平 `ProjectData.Stages` | GTS 多套组+组类型 |
| **Stage** | `StageModel`：`Name, Seq, ResetDisp, WaterY, Steps, Seepage, Srm, Notes, Items` | 有清零/水位/分步/渗流开关/阶段末 SRM；**无**子类型枚举、瞬态时间步、LDF、SAM |
| **stage_items** | `kind`∈ region/group/struct/constraint/load/case/water/change_mat；`activate\|deactivate` | 对齐 Mesh/BC/Load 组；**无 Contact** |
| **累计激活** | `StageService.States` 按 seq 累积 | 与 GTS「增量激活/钝化、跨阶段保持」一致 |
| **分析工况** | `AnalysisMode`=`static\|staged\|srm`（meta）；`InitMethod`=`k0\|gravity\|none`；SRM 四参数；`SolveTarget` 绑 **荷载工况/组合** | **不是**「SolutionType=施工阶段 + 绑 StageSet」；`LoadCaseModel` 与施工阶段组无关 |
| **schema.sql** | `stages` 仅占位列；真实列由 `ProjectDbService` 迁移加 `reset_disp/water_y/steps/seepage/srm` | 文档 schema 偏旧，以 DbService 为准 |

### 2.2 GUI

| 窗 | 已有 | 相对 GTS 缺口 |
|----|------|----------------|
| **StageWindow** | 阶段列表（含 ResetDisp/Seepage/Srm/WaterY/Steps 列）；拖拽组→激活/钝化；编组；校核/保存/求解；初始方法 | 无「阶段组」管理窗；无三栏「组数据\|激活\|钝化」树分类（接触）；无右侧 LDF/分析控制/SAM；无子类型下拉 |
| **AnalysisWindow** | 勾选施工阶段分析、勾选全局 SRM、SRM 参数、初始方法、求解目标 | 无「分析类型=施工阶段」+「选择施工阶段组」；无按阶段分析/输出控制 |

### 2.3 求解承接（只读确认，未改 tcl_mech）

`ScriptGenerator.StagesJson` 已下发：`reset_disp, water_y, steps, seepage, srm, items[]`。  
staged / 稳态渗流 / 阶段末 SRM / K0·gravity 初应力路径在现有后端有承接；**LDF、瞬态渗流、SAM、接触阶段开关**无/弱。

---

## 3. 三栏清单：现阶段可加进 Geo2D / GUI 仿 GTS

图例：GTS 控件 → Geo2D 落点。

### 【立即可加（有求解承接）】

| # | 项 | GTS 控件/语义 | Geo2D 落点 | 说明 |
|---|----|---------------|------------|------|
| A1 | **阶段组容器 + 组类型** | 窗「施工阶段组」：名称、阶段类型=`应力\|渗流\|应力-渗流-边坡`、添加/修改/删除/复制 | 新 `StageSetModel` + 表 `stage_sets`；`stages.stage_set_id`；默认迁移现有 Stages→一组 | 求解仍消费「当前选中组的有序 Stages」；组类型先做灰态/校验，不必新内核 |
| A2 | **工况绑整套组** | 分析工况：类型=施工阶段 → 选施工阶段组 | `AnalysisWindow`：`AnalysisMode=staged` + `SelectedStageSetId`；去掉「只有勾选」的隐式单列表歧义 | 与 `SolveTarget`（荷载）并存：staged 时以 StageSet 为准 |
| A3 | **子阶段类型 ↔ Seepage** | 「定义施工阶段」→阶段类型（本机应力组内见 `应力`；半耦合组可交错渗流/应力） | `StageModel` 增 `SubType` 或 UI 下拉映射：`stress`→`Seepage=false`；`seepage_steady`→`Seepage=true` | 稳态渗流已有 `seepage` 求解标志 |
| A4 | **组类型×子类型灰态** | 渗流阶段：LDF/位移清零/SRM 无意义；应力阶段无「瞬态时间步」 | `StageWindow`/`StageToolViewModel` 按 `StageSet.GroupType`×`SubType` Enable | 纯 UI；规则见参考稿 §7 |
| A5 | **位移清零** | 勾选「位移清零」 | 已有 `ResetDisp` → 列/侧栏对齐 GTS 文案即可 | 已有求解字段 |
| A6 | **阶段末 SRM** | 「边坡稳定(SRM)」 | 已有 `Stage.Srm`；半耦合组内仅应力子阶段可勾 | 已有 `srm` 下发；勿与全局 `AnalysisMode=srm` 互抢（现有互斥逻辑保持） |
| A7 | **水位 / 分步** | 水位；子步骤/荷载步 | 已有 `WaterY`+water 条目、`Steps` | GUI 可把 Steps 标成「子步骤」占位文案 |
| A8 | **激活/钝化 Mesh·BC·Load 组** | 组数据 → 激活数据 / 钝化数据 | 已有 `DragTargets`+Activate/Deactivate + `StageService` | 布局改为 GTS 三栏+分类树标题即可 |
| A9 | **初始方法 K0/重力/无** | 分析控制「K0 条件」等 | 已有 `InitMethod` / `InitChoice` | 放进「分析控制」入口或工况窗更贴 GTS |
| A10 | **复制阶段组 / 调序 / 插入** | 复制；移动到上一个/下一个；插入 | `StageService` 深拷贝 Set；已有 Up/Down；`AddStage` 已 Insert(at) | 补「复制组」按钮与 GTS 同名 |
| A11 | **Change Property** | 边界「改变属性」进阶段 | 已有 `change_mat` item | 拖入「组数据」分类即可 |

### 【可先做 GUI 占位】

| # | 项 | GTS 控件 | Geo2D 落点 | 占位行为 |
|---|----|----------|------------|----------|
| B1 | **LDF…** | 按钮（本机应力阶段灰显，半耦合开挖常用） | Stage 侧栏按钮 + `StageModel.LdfJson?` | 对话框可编辑但不下发 / 或存库不求解；文档已定「本版不做 LDF 内核」 |
| B2 | **边坡稳定(SAM)** | 勾选（仅 2D） | `Stage.Sam` bool + 警告「需滑面边界」 | 存库；求解忽略并日志 |
| B3 | **分析控制… / 输出控制…** | 定义窗右侧按钮（本机灰显） | 打开简易窗：初始阶段索引、最终阶段、负孔压限值开关等 | 能映射的写 meta；其余 Disabled+Tooltip「待内核」 |
| B4 | **瞬态渗流 + 时间步** | 阶段类型瞬态；时间步 | `SubType=seepage_transient` + `TimeSteps` | UI 可填；求解拒绝或回退稳态并提示 |
| B5 | **接触** | 组数据「接触」 | 分类空节点 | 列表占位，不可拖或拖入提示未支持 |
| B6 | **施工阶段助手/向导** | 功能区「施工阶段助手」 | 向导窗：按网格组后缀批量填激活表 | 生成 `stage_items` 后仍回 StageWindow 精修 |
| B7 | **水位函数 / 按 Mesh Set 优先** | 全局水位×函数；Mesh Set 水位优先 | water 条目已支持分区；函数下拉空 | 下拉 Disabled |
| B8 | **结果按阶段滑条** | 后处理阶段/步 | Post 已有阶段信息则强化滑条 UI | 不新增求解 |

### 【暂缓（缺内核 / 3D / 明确不做）】

| # | 项 | 原因 |
|---|----|------|
| C1 | **LDF 开挖释放内核** | 文档「对照GTS改进意见」明确本版不做；需跨阶段内力跟踪 |
| C2 | **瞬态渗流 / 固结 / 完全耦合** | 缺时间域渗流与耦合求解；M4 偏稳态 |
| C3 | **SAM 滑面强度折减求解** | 需虚拟滑面边界+专用算法 |
| C4 | **接触（接触对）阶段激活** | 无接触单元内核 |
| C5 | **3D / 体数据输出** | Geo2D 仅 2D |
| C6 | **勾 SRM 自动另建分析用例** | GTS 手册行为；Geo2D 用阶段末 `Srm` 更合适，避免双路径 |
| C7 | **Stress-Seepage 简化同窗类型、动力施工阶段等** | 超出本期三类型 |

---

## 4. 可加项优先列表（建议实现序）

1. **A1+A2 阶段组 + 工况绑组**（数据模型骨架，对齐 GTS 心智）  
2. **A3+A4 子阶段类型下拉与灰态**（半耦合组可交错应力/稳态渗流）  
3. **A8 StageWindow 三栏仿 GTS + A5/A6/A7 侧栏开关归位**（纯 GUI 亲和）  
4. A10 复制组；A9 分析控制入口收纳 InitMethod  
5. B1–B4 占位按钮（LDF/SAM/分析控制/瞬态）  
6. B6 向导（体验）；C* 等内核就绪再做  

**不要做：** 改 `tcl_mech`（本回合/并行约束）；上 LDF 内核；大拆 StageService 累计语义。

---

## 5. 前三项实现建议（可直接开工的切片）

### 建议 1 — StageSet 表 + 默认组迁移 + 工况下拉

- 模型：`StageSetModel { Id, Name, GroupType }`，`GroupType`∈`stress|seepage|stress_seepage_slope`（中文：应力 / 渗流 / 应力-渗流-边坡）。  
- DB：`stage_sets`；`stages` 增 `stage_set_id`；打开旧库时若无组则插入「施工阶段组-1」并挂上全部 stages。  
- UI：小窗「施工阶段组」仿 GTS（名称、类型、添加/复制/删除、打开「定义施工阶段」）；`StageWindow` 顶栏显示当前组名。  
- `AnalysisWindow`：施工阶段分析开启时 **ComboBox 选 StageSet**；求解前 `EnsureStaged` 且 `Project.Stages = 该组有序阶段`（或 ScriptGenerator 只序列化选中组）。  
- 测试：迁移往返、复制组深拷贝 items、无组不可 staged 求解。

### 建议 2 — 子阶段类型下拉映射 Seepage

- UI：DataGrid 列「阶段类型」或侧栏 Combo：`应力` / `稳态渗流`（半耦合组可见二者；纯应力组仅应力；纯渗流组仅渗流类）。  
- 写入：选渗流 → `Seepage=true`；选应力 → `Seepage=false`（保留现有列可隐藏为高级）。  
- 灰态：渗流子类型禁用 ResetDisp、Srm、（占位）LDF/SAM；应力子类型禁用时间步。  
- 求解：不改 Tcl 合同，继续用已有 `seepage`/`srm`/`reset_disp` JSON 键。

### 建议 3 — StageWindow 布局仿「定义施工阶段」

- 左：**组数据** List/Tree（网格组、边界组、荷载组；接触占位节点）。  
- 中/右：**激活数据** | **钝化数据**（现有两 ListBox + Drop）。  
- 最右栏：位移清零、边坡稳定(SRM)、（灰）LDF…/SAM/子步骤…/分析控制…。  
- 顶栏：阶段号浏览、新建/插入/删除、上移下移（已有命令改名对齐）。  
- **本回合不要求做完**；与建议 1 的组选择器可同一 PR 或紧随其后。

---

## 6. 协调说明

- 仓库内未见进行中的「gts-stage-group」UI 大改分支文件；近期提交含 `stage-case-gui-audit` 与 Tcl M3b 等。  
- `_patch/fix_staged_struct.py` 指向 `tcl_mech/staged.py`——**本评估未应用、未改 Tcl**。  
- 若并行代理已动 StageWindow，以本文件为产品对照，避免重复发明 StageSet 语义。

---

## 7. 一句话

**GTS：组定路线类型，阶段定增量激活+物理开关，工况绑整组。**  
**Geo2D：已有单链阶段+激活引擎+清零/渗流/SRM 求解字段；缺的是 StageSet 外壳、工况绑组、子类型/灰态与三栏 GUI 外壳——这些即可优先加；LDF/瞬态/SAM/接触暂缓。**