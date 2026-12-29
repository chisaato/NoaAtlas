# UI 视觉打磨、统一 Slot Markdown 编辑器与可复用组件审查

> 线上任务：`ATLAS-40`（Active）→ blocks → `ATLAS-41`（Open）

## 1. 背景与目标

### Ticket A：视觉打磨与统一 Slot Markdown 编辑器
1. **根治边角圆角渗色 bug**：
   - 原因：`LiveMarkdownEditor.vue` 外层 `overflow-hidden rounded-none` 裁切内层外扩 1px 的 `ring-1 ring-primary/35`，导致四条直边被裁掉、仅四个圆角露出蓝色弧线。
   - 修法：编辑器 `document` / `compact` 外层不加 `overflow-hidden`；编辑态、评论卡片、评论输入框统一使用实线 `border`（聚焦 `focus-within:border-primary/60`），不再依赖外扩 `ring-1`。
2. **拉开深色模式表面分层**：
   - `.dark` 明确 4 层表面明度差（画布 `#111520` → 侧栏/次级 `#171d2c` → 卡片/抬升 `#1e263a` → 悬浮/激活 `#28334d`），边框透明度略微提清（`0.16 / 0.10 / 0.28`）。
   - 同步 `frontend/nuxt.config.ts` 暗色 `theme-color` 为 `#111520`。
3. **统一微圆角尺度**：
   - 主卡片/编辑器/评论框从 `rounded-2xl`（16px）/`rounded-xl`（12px）收紧至 `rounded-lg`（8px）；内部控件/悬浮行/代码块保持 `rounded-md`（6px）；头像与纯图标发送按钮保持 `rounded-full`。
4. **Skill 与协作文档增加 Markdown 换行规范**：
   - 在 `.agents/skills/atlas-dogfooding/SKILL.md` 与 `docs/agents/issue-tracker.md` 明确 AI 使用 `atlas create --body` / `atlas comment` / `atlas patch` 时必须输出真实多行 Markdown（空行分段、逐行 `- ` 列表、三反引号围栏，在 bash 中用 heredoc 或 `$'...'`）。
5. **统一 Slot 驱动 Markdown 编辑器（`LiveMarkdownEditor.vue`）**：
   - 扩展 `variant?: 'default' | 'document' | 'compact'`，以及 `disabled`、`uploadDisabled`、`submitOnModEnter`、`autoGrow` props。
   - 提供具名插槽 `#actions-left`（例如正文区插入「子任务」「关联」）与 `#actions-right`（例如评论区插入「发送 ↑」按钮）。
   - 内部统一托管附件选择、粘贴图片上传、`ATTACHMENT_ACCEPT`、`resolveUrl`、光标插入、并发防重入、未同步 `local-*` 拦截、错误提示、自动增高与预览切换（复用 `MarkdownContent.vue`）。
   - `TaskDetailView.vue` 正文与评论框均接入统一编辑器，删除详情页内重复的评论上传/粘贴/预览逻辑。

### Ticket B：前端可复用组件全面扫描、抽离与架构审查（blocked by Ticket A）
1. 系统扫描 `frontend/app/components/` 与 `frontend/app/pages/` 的高体积组件与重复 UI 模式，输出 `.scratch/ui-polish-slot-editor-and-reuse-audit/component-reuse-audit.md`。
2. 落地高价值抽离：
   - `MarkdownInlineSegments.vue`（消除 `MarkdownContent.vue` 中重复 6 遍的行内片段模板）
   - `CoAuthorBadge.vue`（统一 `Co-authored by <Name>` 徽章）
   - `TaskPriorityIcon.vue`（统一优先级图标与四档语义色）
   - `TaskDetailRelations.vue`（拆分「子任务与关联」紧凑可折叠区）
   - `TaskActivityFeed.vue`（拆分动态过滤、评论卡片/时间线与底部 `compact` Slot 评论编辑器）
   - 统一 `TaskDetailView.vue` 窄屏药丸与右侧属性栏的数据/回调。
3. 补齐对应单测，确保 `api:check`、`vitest`、`typecheck`、`build` 全绿。

## 2. 验收要求
- 顺序严格遵循：**完成 Ticket A → 关闭 Ticket A → 启动并完成 Ticket B → 关闭 Ticket B → 运行并行双轴 Code Review（Standards + Spec）**。
- 本轮完成代码审查后停下等待用户确认，暂不 commit / 部署。
