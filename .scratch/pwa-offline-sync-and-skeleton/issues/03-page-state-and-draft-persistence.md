---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-29"
blocked_by:
  - "ATLAS-28"
---

# 实现分层页面状态与未提交草稿持久化（防切页/杀后台丢失与 SWR 冲刷）

## 目标

确保用户在页面间频繁切换、刷新或手机 PWA 后台被系统回收重开后，工作台上下文、滚动位置与所有未提交草稿均不丢失，且后台 SWR 回源绝不冲刷正在编辑中的内容。详细规格见 [spec.md](../spec.md)。

## 改动范围

1. **跨重启持久层（IndexedDB / `localStorage`，按 `userId + workspaceId` 隔离）**
   - `useAtlasWorkspace.ts`：持久化并恢复 `scopeKind`、`scopeId`、`displayMode`、`groupBy`、`columnAxis`、`compactDensity`、`sortField`、`sortDir`、`quickFilter`、`readyOnly`、`activeViewId`、`appliedJql`。
   - `useTaskComposer.ts` 与 `pages/tasks/new.vue` / `CreateTaskModal.vue`：持久化新建任务草稿；非空时再次打开（返回页面、点新建或按 `C`）静默恢复，顶部展示轻量条「已恢复未提交草稿 · 清空重写」，仅在成功提交或点击清空时重置。
   - `TaskDetailView.vue`：按 `taskId` 持久化未保存的标题、描述、评论、子任务输入草稿，并维护字段级 `dirty` 状态；重构 `watch(() => props.task)`，SWR 新数据到来时仅同步非 `dirty` 字段。
   - 设置页（工作区/项目设置）：持久化未保存表单草稿，保存成功后清除。
2. **会话内持久层（内存 + `sessionStorage`）**
   - `pages/index.vue`：保持 `searchText`、`mobileSearchOpen`、`showJqlEditor`、`jqlInput`。
   - 滚动位置恢复：记录工作台列表纵向、看板横/纵向、详情页纵向 `scrollTop`/`scrollLeft`，返回时在缓存数据渲染完成后恢复。
   - `LiveMarkdownEditor.vue`：记忆编辑模式（`live`/`split`/`source`）。
3. **测试**
   - 新增 Vitest 单元测试覆盖跨重启工作台偏好恢复、新建任务草稿静默恢复与清空、以及 SWR 更新不覆盖 dirty 字段保护逻辑。

## 验收标准

- 切去详情页或刷新后返回工作台，范围、筛选、搜索词、视图模式与滚动位置完整保留。
- 在 `/tasks/new` 或任务详情中输入半截内容后切走再回来，草稿自动恢复且不被后台回刷覆盖。
- 登出后跨重启草稿与页面状态均被清理。
