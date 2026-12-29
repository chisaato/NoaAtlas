# 前端可复用组件扫描与架构审查报告（ATLAS-41）

> 扫描范围：`frontend/app/components/`（25 个组件）与 `frontend/app/pages/`（10 个核心页面），共约 9,937 行 Vue 源码。

## 1. 体积 Top 组件清单（改造前）

| 行数 | 文件 | 职责评估与结论 |
| ---: | --- | --- |
| 1,507 | `frontend/app/pages/index.vue` | 工作台主控页（列表/看板/星图/JQL/筛选/批量弹窗），体量偏大，建议后续单独建单拆解，不在本轮安全边界内大爆炸改写 |
| 1,357 | `frontend/app/components/TaskDetailView.vue` | **本轮重点拆分**：混杂顶栏、双端属性、正文、合并子任务与关联区、动态评论流与删除弹窗（经 Ticket A + B 重构后降至 907 行） |
| 766 | `frontend/app/pages/tasks/[id].vue` | 详情路由容器与离线/SWR 编排，暂维持稳定 |
| 604 | `frontend/app/components/WorkspaceSidebar.vue` | 侧栏导航，职责清晰，后续按需拆分项目树项 |
| 588 | `frontend/app/components/LiveMarkdownEditor.vue` | 刚完成 `default`/`document`/`compact` 三模式与 Slot 统一，已收口 |
| 453 | `frontend/app/components/AdminLinkTypesSection.vue` | 独立管理区块，后续如需跨端复用再抽离 |
| 405 | `frontend/app/components/StarMapCanvas.vue` | 独立星图画布，内聚度高 |
| 325 | `frontend/app/components/MarkdownContent.vue` | **本轮重点重构**：行内片段模板（粗体/代码/任务引用/受保护链接/受保护图片）在 6 个块类型中完全重复 |

## 2. 扫描发现的重复模式与抽离决策

### 本轮立即抽离（高 ROI、低风险、零破坏）
1. **`MarkdownInlineSegments.vue`**（从 `MarkdownContent.vue` 抽离）
   - 问题：`h1` / `h2` / `h3` / `task` / `bullet` / `p` 六处重复同一段 22 行行内渲染模板，以后加新行内语法（如删除线/提及）必须改 6 次。
   - 决策：抽离为纯展示子组件 `MarkdownInlineSegments.vue`，通过 props 传 `segments`、`resolveImageSrc`、`textClass`，事件转发 `navigateTask` / `openLink`，`MarkdownContent.vue` 体积压缩一半以上。
2. **`CoAuthorBadge.vue`**（从 `TaskDetailView.vue` 抽离）
   - 问题：评论卡片与系统动态单行两处重复渲染 `Co-authored by <Name>` 胶囊。
   - 决策：抽离为低饱和无边框独立徽章组件，供 `TaskActivityFeed.vue` 及未来列表/星图 Tooltip 直接复用。
3. **`TaskPriorityIcon.vue`**（跨 `TaskDetailView.vue`、`TaskListView.vue` 复用）
   - 问题：优先级图标 + 四档颜色映射（`Urgent -> text-error`、`High -> text-warning`、`Medium -> text-info`、`Low/None -> text-muted`）在 `TaskListView.vue`、`TaskDetailView.vue` 窄屏胶囊与右侧属性栏重复 3 处。
   - 决策：抽离为 `TaskPriorityIcon.vue`，统一图标、语义色与可选 `:title`。
4. **`TaskDetailRelations.vue`**（从 `TaskDetailView.vue` 拆分）
   - 问题：合并的「子任务与关联」紧凑可折叠区连同新增子任务/建立关联内联表单占 `TaskDetailView.vue` 近 210 行。
   - 决策：独立为职责单一的 `TaskDetailRelations.vue` 组件（保持空态零占位与 `rounded-lg` 微圆角）。
5. **`TaskActivityFeed.vue`**（从 `TaskDetailView.vue` 拆分）
   - 问题：动态筛选栏、评论/摘要卡片、单行中文时间线与底部 `compact` Slot 评论输入框占 `TaskDetailView.vue` 约 140 行。
   - 决策：独立为 `TaskActivityFeed.vue`，复用 `CoAuthorBadge.vue`、`MarkdownContent.vue` 与 `LiveMarkdownEditor.vue`（`variant="compact"`）。
6. **统一 `TaskDetailView.vue` 双端属性变更处理器**
   - 将窄屏胶囊与右侧属性栏重复的内联更新回调收敛为 `patchState`、`patchPriority`、`patchAssignee`、`patchProject`、`patchResolution` 命名方法，并复用 `TaskPriorityIcon.vue`。

### 记录为后续候选（本轮暂不强改，避免范围蔓延）
1. **`pages/index.vue`（1,507 行）**：可后续拆分 `WorkspaceHeaderBar.vue` 与 `WorkspaceFilterToolbar.vue`。
2. **`TaskListView.vue` / `TaskBoardView.vue` 公共状态圆点与任务编号组件**：当前仅 2 处且风格略异，后续有第 3 个视图时再抽离 `TaskKeyBadge.vue`。
3. **设置页 / 管理页通用区块标题**：`ScopedSettingsLayout.vue` 已承接主要壳层重复，各子页表单结构差异较大，保持现有粒度即可。
