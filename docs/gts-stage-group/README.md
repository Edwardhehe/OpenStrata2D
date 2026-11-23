# 施工阶段组 / 分析工况（GTS 对齐）实机截图

- 标签：`ui-stage-group-gts`
- 审计：`--stage-set-gui-audit <dir>`
- 本目录为仓库内文档副本

## 已实现
1. **施工阶段组**窗：名称、阶段类型（应力/渗流/应力-渗流-边坡）、添加/修改/复制/删除/定义施工阶段；空列表按钮灰态
2. **StageSet** 表 `stage_sets` + `stages.stage_set_id`；旧库有阶段无组时迁移默认组；求解用选中组有序阶段
3. **子类型** stress / seepage_steady → `Seepage`；组×子类型灰态（渗流禁清零/SRM；LDF/SAM/分析控制占位灰）
4. **StageWindow** 三栏：组数据（网格/边界/荷载；接触占位）| 激活 | 钝化；侧栏清零/SRM
5. **分析工况**：求解类型仅静力 / 施工阶段 / 边坡SRM；选施工阶段时启用阶段组下拉

## 与 GTS 差异（摘要）
- 无 LDF 内核、SAM 求解、瞬态渗流、接触阶段（占位/暂缓，见 `docs/gts-stage-now-vs-geo2d.md`）
- 分析工况为工程级求解类型，非多条「分析用例」列表窗（可后续加）

## 截图
见本目录 `G*.png` 与 `report.txt`。
