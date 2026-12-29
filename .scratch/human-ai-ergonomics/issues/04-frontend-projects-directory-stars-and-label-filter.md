# 04 — 前端：项目目录页 `/projects`、侧栏星标与工作台 Tag 筛选器

- 状态：已完成
- 对应需求：ATLAS-85、侧栏项目星标与目录页

## 目标
- `useAtlasWorkspace.ts` 支持 `toggleProjectStar` 乐观更新与 `selectedLabelIds` 持久化状态。
- 新增 `labelFilterJql.ts`、`WorkspaceLabelFilter.vue` 与 `TaskLabelPicker.vue` 多选开关，在不污染 `appliedJql` 的前提下叠加标签筛选。
- 侧栏 `WorkspaceSidebar.vue` 仅显示已星标正式项目 + 速记本，含未星标当前项目兜底和零星标引导。
- 新建 `frontend/app/pages/projects/index.vue` 项目目录页（搜索、全部/已星标/顶层筛选、树形缩进、星标切换、设置入口）。

## 验收记录
- 已新增 `label-filter-jql.test.ts` 并通过 `bun run typecheck` 与 `bun run build`。
