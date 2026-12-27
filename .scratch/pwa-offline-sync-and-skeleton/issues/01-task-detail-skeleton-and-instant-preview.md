---
status: done
labels:
  - ready-for-agent
  - bug
  - enhancement
atlas_key: "ATLAS-27"
blocked_by: []
---

# 重构任务详情响应式骨架屏并支持列表缓存秒开过渡

## 目标

修复移动端与桌面端任务详情页骨架屏因缺失 `w-full` 塌缩为 `160px` 居中块的问题，解耦关联候选请求对详情首屏的阻塞，并支持用列表实体数据秒开预览核心内容。详细规格见 [spec.md](../spec.md)。

## 改动范围

1. **响应式全宽详情骨架组件**
   - 新增 `frontend/app/components/TaskDetailSkeleton.vue`，对齐 `TaskDetailView.vue` 的真实尺寸与结构（`h-12` + `pt-safe` 顶栏、`w-full max-w-5xl` 主画布、标题与多行正文、子任务/关联/动态评论区块、右侧/移动端底部 `w-full lg:w-64` 属性列）。
   - 添加 `aria-busy="true"`、独立 `role="status"` 状态文本，遵守 `@media (prefers-reduced-motion: reduce)`。
   - 在 `frontend/app/pages/tasks/[id].vue` 替换现有 `p-8 max-w-4xl mx-auto space-y-4` 占位。
2. **解耦非关键请求与列表实体秒开**
   - `frontend/app/pages/tasks/[id].vue`：详情 `getTask()` 返回后立即结束整页 loading，`linkCandidates` 改为后台异步加载（不阻塞首屏）。
   - `TaskDetailView.vue` 支持局部加载态 prop（如 `detailPending?: boolean`）：当仅命中 `TaskItem` 列表实体数据、尚在拉取完整 `TaskDetail` 时，先渲染顶部栏、编号、标题、Markdown 正文与属性区，仅对子任务、依赖关联与动态评论三块显示紧凑局部骨架；冷启动深链无缓存时展示全宽 `TaskDetailSkeleton`。
3. **测试**
   - 新增 Vitest 测试校验骨架组件包含全宽响应类与 `aria-busy`，以及详情局部加载态渲染逻辑。

## 验收标准

- 移动端与桌面端冷加载 `/tasks/[id]` 骨架屏全宽贴合布局，不再收缩为窄居中块。
- `linkCandidates` 慢响应或失败不再拖慢/阻塞任务详情正文展示。
- 命中列表实体缓存时点击进入详情可立即阅读标题、正文与属性。
